# Prepare a disposable candidate only. Do not build, replace the tested DLL or edit upstream.
[CmdletBinding()]
param([switch]$ConRed)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/deepfilternet'
$repo = Join-Path $work 'source'
$rev = '978576aa8400552a4ce9730838c635aa30db5e61'
if ((git -C $repo rev-parse HEAD) -cne $rev) { throw 'Revision inesperada.' }
$stage = Join-Path $work ('candidate-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($stage)
Write-Host "Candidato aislado: $stage"
$previous = $env:Path,$env:CARGO_HOME,$env:CARGO_NET_OFFLINE
Push-Location -LiteralPath $stage
try {
    $env:Path = "$HOME/.rustup/toolchains/stable-x86_64-pc-windows-msvc/bin;$HOME/.cargo/bin;$env:Path"
    $env:CARGO_HOME = Join-Path $work 'cargo-home'
    $env:CARGO_NET_OFFLINE = if ($ConRed) { 'false' } else { 'true' }
    git -C $repo archive --format=tar "--output=$stage/source.tar" $rev Cargo.toml Cargo.lock libDF pyDF pyDF-data demo ladspa models/DeepFilterNet3_onnx.tar.gz LICENSE-MIT LICENSE-APACHE
    if ($LASTEXITCODE) { throw 'No se pudo exportar la fuente.' }
    tar.exe -xf source.tar
    if ($LASTEXITCODE) { throw 'No se pudo extraer la fuente.' }
    foreach ($pair in @(
        'bytes@1.4.0:1.11.1','transpose@0.2.2:0.2.3','anyhow@1.0.75:1.0.103',
        'rand@0.8.5:0.8.6','ahash@0.7.6:0.7.8'
    )) {
        $package,$version = $pair.Split(':')
        cargo update -p $package --precise $version
        if ($LASTEXITCODE) { throw "No se pudo fijar $pair" }
    }
    # The 0.21 line caps time below 0.3.42. 0.22.2 fixes NNEF and allows time 0.3.47.
    # ndarray must match the type exposed by tract. Do not activate Unix xattrs on Windows.
    $manifest = Join-Path $stage 'libDF/Cargo.toml'
    $spec = [IO.File]::ReadAllText($manifest)
    $spec = $spec.Replace('version = "^0.19.4"', 'version = "=0.22.2"').
        Replace('ndarray = { version = "^0.15"', 'ndarray = { version = "^0.16"').
        Replace('tar = { version = "0.4.38"', 'tar = { default-features = false, version = "=0.4.45"')
    [IO.File]::WriteAllText($manifest, $spec)
    cargo update -p time@0.3.28 --precise 0.3.47
    if ($LASTEXITCODE) { throw 'No se resolvio el candidato. Revisar acceso al indice y requisitos de Cargo.' }
    $options = @('--locked','--target','x86_64-pc-windows-msvc','--package','deep_filter','--no-default-features','--features','capi')
    $tree = cargo tree @options --edges normal,build --charset ascii --format '{p} | {l} | {f}'
    if ($LASTEXITCODE) { throw 'No se obtuvo el grafo nuevo.' }
    [IO.File]::WriteAllLines("$stage/capi-dependencies.txt", [string[]]$tree)
    git diff --no-index -- "$repo/Cargo.lock" "$stage/Cargo.lock" | Out-File -Encoding utf8 "$stage/lock.diff"
    if ($LASTEXITCODE -gt 1) { throw 'Fallo al comparar los bloqueos.' }
    $audit = cargo-audit.exe audit --no-fetch --db "$work/advisory-db" --file "$stage/Cargo.lock" --target-os windows --target-arch x86_64 --json
    $status = $LASTEXITCODE
    [IO.File]::WriteAllText("$stage/rustsec.json", ($audit -join [Environment]::NewLine))
    Write-Host "Revisar lock.diff, capi-dependencies.txt y rustsec.json antes de compilar."
    if ($status) { throw "cargo-audit: $status. No se autoriza la distribucion." }
}
finally {
    $env:Path,$env:CARGO_HOME,$env:CARGO_NET_OFFLINE = $previous
    Pop-Location
}
