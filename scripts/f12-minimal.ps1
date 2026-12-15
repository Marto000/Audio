[CmdletBinding()]
param([switch]$ResolveLock,[switch]$Build)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/deepfilternet'
$candidate = Join-Path $work 'candidate-433af066ba3a428588a8644bc141a9be'
$inputs = Join-Path $PSScriptRoot 'f12-minimal'
$stage = Join-Path $work 'minimal'
$registry = 'index.crates.io-1949cf8c6b5b557f'
$tools = Join-Path $HOME '.rustup/toolchains/stable-x86_64-pc-windows-msvc'
$old = $env:Path,$env:CARGO_HOME,$env:CARGO_NET_OFFLINE,$env:CARGO_TARGET_DIR
function Check-File([string]$path,[string]$hash) {
    if ((Get-FileHash -LiteralPath $path).Hash -ne $hash) { throw "SHA-256 incorrecto: $path" }
}
function Edit-Input([string]$path,[string]$from,[string]$to) {
    $s = [IO.File]::ReadAllText($path)
    if (!$s.Contains($from)) { throw "Fuente incompatible: $path" }
    [IO.File]::WriteAllText($path,$s.Replace($from,$to))
}
function Get-Archive([string]$id,[string]$sha) {
    $cache = Join-Path $env:CARGO_HOME "registry/cache/$registry/$id.crate"
    if (!(Test-Path -LiteralPath $cache)) {
        $local = Join-Path $HOME ".cargo/registry/cache/$registry/$id.crate"
        Check-File $local $sha
        Copy-Item -LiteralPath $local -Destination $cache
    }
    Check-File $cache $sha
    return $cache
}

$null = [IO.Directory]::CreateDirectory($stage)
Push-Location -LiteralPath $stage
try {
    $env:Path = "$tools/bin;$HOME/.cargo/bin;$env:Path"
    $env:CARGO_HOME = Join-Path $work 'cargo-home'
    $env:CARGO_NET_OFFLINE = 'true'
    $env:CARGO_TARGET_DIR = Join-Path $work 'minimal-target'
    if ((rustc -Vv) -notcontains 'release: 1.100.1' -or (cargo -V) -notlike 'cargo 1.100.1 *') { throw 'Se requiere Rust 1.100.1.' }
    Check-File "$candidate/Cargo.lock" '7A3A7383DEF68B88DB33A833D5C5D9FA2F1705A65CDA4AC7F7C3A1A66411A3C1'
    Check-File "$candidate/models/DeepFilterNet3_onnx.tar.gz" 'C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616'
    $null = [IO.Directory]::CreateDirectory("$stage/src")
    $null = [IO.Directory]::CreateDirectory("$stage/vendor")
    Copy-Item "$inputs/Cargo.toml" "$stage/Cargo.toml"
    if ($ResolveLock) { Copy-Item "$candidate/Cargo.lock" "$stage/Cargo.lock" }
    else { Copy-Item "$inputs/Cargo.lock" "$stage/Cargo.lock" }
    $sources = @{
        'lib.rs' = 'A8A2FDA9E9C1F9E0B5DF7E19E9261C8920E376E73E71D06EB0A17A79F17F52D2'
        'capi.rs' = 'A3371CA3B952D3B1EDA9A004B26F887B1B03029421BD33F35A4204DFDAE31086'
        'tract.rs' = '9406D307D17C115EE11A125407D32C2CCD375B617EBE4219EEBDE683E02D892A'
    }
    foreach ($name in $sources.Keys) {
        Check-File "$candidate/libDF/src/$name" $sources[$name]
        Copy-Item "$candidate/libDF/src/$name" "$stage/src"
    }
    # Cargo also resolves metadata for the optional, inactive zlib backend.
    $index = "registry/index/$registry/.cache/zl/ib/zlib-rs"
    if (!(Test-Path "$env:CARGO_HOME/$index")) {
        $null = [IO.Directory]::CreateDirectory((Split-Path "$env:CARGO_HOME/$index"))
        Copy-Item "$HOME/.cargo/$index" "$env:CARGO_HOME/$index"
    }
    $extras = @{
        'zlib-rs-0.6.8' = 'b268e58e7c693d7c271f93ffc4ba3b380412554231c85bf61ca7af91042a4112'
        'flate2-1.1.10' = '6e634e2e0ebac1ee034020da1ca582e17ffe4e0f5e985823721e168928136dcb'
        'miniz_oxide-0.9.1' = 'b63fbc4a50860e98e7b2aa7804ded1db5cbc3aff9193adaff57a6931bf7c4b4c'
        'adler2-2.0.1' = '320119579fcad9c21884f5c4861d16174d0e06250625266f50fe6898340abefa'
        'simd-adler32-0.3.10' = '3A219298AC11A56EA9A6D2120044824D6F01AEB034955E7AF7BC16858527DEEA'
    }
    foreach ($id in $extras.Keys) { $null = Get-Archive $id $extras[$id] }
    $patches = @{
        'tract-nnef-0.22.2' = 'd0ba114f3d3a336df89e07fad7afff23bcbbf21807eeb4ba3993146474b1cab5'
        'liquid-core-0.26.11' = 'fc623edee8a618b4543e8e8505584f4847a4e51b805db1af6d9af0a3395d0d57'
    }
    foreach ($id in $patches.Keys) {
        $archive = Get-Archive $id $patches[$id]
        tar.exe -xf $archive -C "$stage/vendor"
        if ($LASTEXITCODE) { throw "No se pudo extraer $id" }
    }
    $nnef = "$stage/vendor/tract-nnef-0.22.2"
    Edit-Input "$nnef/Cargo.toml" "[dependencies.safetensors]`nversion = `"0.6`"`n`n[dependencies.serde_json]`nversion = `"1.0`"" ''
    Edit-Input "$nnef/src/framework.rs" '{GraphNnef, SafeTensorsLoader}' 'GraphNnef'
    Edit-Input "$nnef/src/framework.rs" 'SafeTensorsLoader.into_boxed(),' ''
    $resource = "$nnef/src/resource.rs"
    Edit-Input $resource 'use safetensors::SafeTensors;' ''
    Edit-Input $resource 'use tract_core::tract_data::itertools::Itertools;' ''
    $code = [IO.File]::ReadAllText($resource)
    $start = $code.IndexOf('pub struct SafeTensorsLoader;')
    $end = $code.IndexOf('impl Resource for Vec<')
    [IO.File]::WriteAllText($resource, $code.Remove($start,$end-$start))
    $liquid = "$stage/vendor/liquid-core-0.26.11"
    Edit-Input "$liquid/Cargo.toml" "[dependencies.anymap2]`nversion = `"0.13`"" "[dependencies.anymap3]`nversion = `"=1.1.0`""
    Edit-Input "$liquid/src/runtime/runtime.rs" 'anymap2::' 'anymap3::'
    Edit-Input "$stage/src/tract.rs" 'tract_core::internal::tract_itertools::izip' 'itertools::izip'
    Edit-Input "$stage/src/tract.rs" 'tract_core::internal::tract_smallvec::alloc::collections::VecDeque' 'std::collections::VecDeque'
    Edit-Input "$stage/src/tract.rs" 'm.symbol_table.sym(' 'm.symbols.sym('
    # Avoid mutable access through shared pointers and views with unbounded lifetimes.
    $tract = "$stage/src/tract.rs"
    $code = [IO.File]::ReadAllText($tract)
    $code = $code.Substring(0,$code.IndexOf('pub fn as_slice_mut_real')).TrimEnd()
    $code = $code.Substring(0,$code.LastIndexOf('#[allow('))
    $code = $code.Replace('buffer.as_ptr() as *mut Complex32','buffer.as_mut_ptr() as *mut Complex32')
    $code = $code.Replace('let len = buffer.len();','let len = buffer.len(); assert_eq!(len % 2, 0);')
    $code = $code -replace 'unsafe \{\s*Tensor::uninitialized_dt\(f32::datum_type\(\), ([^;]+?)\)\?\s*\}', 'Tensor::zero::<f32>($1)?'
    if ($code.Contains('uninitialized_dt')) { throw 'Revisar inicializacion de tensores.' }
    $code += @"
pub fn as_arrayview_complex<'a>(buffer: ArrayViewD<'a, f32>, shape: &[usize]) -> ArrayViewD<'a, Complex32> {
    ArrayViewD::from_shape(shape, as_slice_complex(buffer.to_slice().unwrap())).unwrap()
}
pub fn as_arrayview_mut_complex<'a>(buffer: ArrayViewMutD<'a, f32>, shape: &[usize]) -> ArrayViewMutD<'a, Complex32> {
    ArrayViewMutD::from_shape(shape, as_slice_mut_complex(buffer.into_slice().unwrap())).unwrap()
}
fn tvalue_to_array_view_mut(x: &mut TValue) -> ArrayViewMutD<'_, f32> {
    match x {
        TValue::Var(t) => std::rc::Rc::make_mut(t).to_array_view_mut().unwrap(),
        TValue::Const(t) => std::sync::Arc::make_mut(t).to_array_view_mut().unwrap(),
    }
}
"@
    [IO.File]::WriteAllText($tract,$code)
    $api = [IO.File]::ReadAllText("$stage/src/capi.rs")
    $api = $api.Remove($api.IndexOf('/// Processes a filter bank'),$api.IndexOf('/// Free a DeepFilterNet Model')-$api.IndexOf('/// Processes a filter bank'))
    [IO.File]::WriteAllText("$stage/src/capi.rs",$api.Replace('c_float, c_uint,','c_float,'))
    $opts = @('--target','x86_64-pc-windows-msvc','--no-default-features','--features','capi','--offline')
    if ($ResolveLock) {
        cargo update --offline -p flate2 --precise 1.1.10
        if ($LASTEXITCODE) { throw 'No se pudo resolver flate2.' }
        cargo update --offline -p zlib-rs --precise 0.6.8
        if ($LASTEXITCODE) { throw 'No se pudo fijar zlib-rs.' }
    }
    $opts += '--locked'
    $tree = cargo tree @opts --edges normal,build --charset ascii --format '{p} | {l} | {f}'
    if ($LASTEXITCODE) { throw 'Grafo minimo no resuelto.' }
    [IO.File]::WriteAllLines("$stage/tree.txt",[string[]]$tree)
    $db = Join-Path $work 'advisory-db'
    $revision = git -C $db rev-parse HEAD
    if ($LASTEXITCODE -or (git -C $db status --porcelain) -or $LASTEXITCODE) { throw 'Revisar base RustSec.' }
    $json = cargo-audit.exe audit --no-fetch --db $db --file Cargo.lock --target-arch x86_64 --target-os windows --json
    $status = $LASTEXITCODE
    [IO.File]::WriteAllLines("$stage/rustsec.json",[string[]]$json)
    $audit = $json | ConvertFrom-Json
    if ($status -or !$audit.database -or !$audit.vulnerabilities -or $audit.vulnerabilities.count -ne 0 -or
        $audit.settings.ignore -or $audit.warnings.PSObject.Properties.Name -or $audit.settings.severity -or
        (Compare-Object @('notice','unsound','unmaintained') $audit.settings.informational_warnings)) {
        throw 'Auditoria incompleta o con hallazgos. Revisar minimal/rustsec.json.'
    }
    $checksums = @{}
    $lock = [IO.File]::ReadAllText("$stage/Cargo.lock")
    foreach ($match in [regex]::Matches($lock,'name = "([^"]+)"\s+version = "([^"]+)"\s+source = "registry\+https://github.com/rust-lang/crates.io-index"\s+checksum = "([a-f0-9]{64})"')) {
        $checksums["$($match.Groups[1].Value)-$($match.Groups[2].Value)"] = $match.Groups[3].Value
    }
    $crates = "$env:CARGO_HOME/registry/src/$registry"
    $normal = cargo tree @opts --edges normal,no-proc-macro --prefix none --format '{p}'
    if ($LASTEXITCODE) { throw 'No se pudo identificar el grafo normal.' }
    $runtime = @{}
    foreach ($line in $normal) {
        if ($line -match '^([\w-]+) v(\d\S+)') { $runtime["$($Matches[1])-$($Matches[2])"] = $true }
    }
    $seen = @{}
    $graph = foreach ($line in $tree) {
        if ($line -notmatch '([a-zA-Z0-9_][\w-]*) v(\d\S+).*? \| ([^|]+) \|') {
            if ($line -match ' v\d') { throw "Entrada no reconocida: $line" }
            continue
        }
        $id = "$($Matches[1])-$($Matches[2])"
        $license = $Matches[3]
        if ($seen[$id] -or $id -eq 'deep_filter-0.5.6') { continue }
        $seen[$id] = $true
        $dir = "$crates/$id"
        if ($patches.ContainsKey($id)) { $dir = "$stage/vendor/$id" }
        else { $null = Get-Archive $id $checksums[$id] }
        $files = Get-ChildItem -LiteralPath $dir -File | Where-Object Name -Match '^(COPYING|COPYRIGHT|UNLICENSE|LICENSE|NOTICE)'
        [pscustomobject]@{Package=$id; Graph=if ($runtime[$id]) { 'normal' } else { 'build/proc-macro' }; License=$license; Notices=$files.Name -join ';'}
    }
    if (!$graph -or ($seen.Keys -match '^(serde_json|safetensors|anymap2|adler)-')) { throw 'Grafo inesperado.' }
    $graph | Export-Csv "$stage/licenses.csv" -NoTypeInformation -Encoding UTF8
    Check-File "$candidate/LICENSE-MIT" 'D38482491663EE5C55BB9FD4A7A193F1652157BA85A4BE5D4E8A50649B2CBC3D'
    $out = "$stage/notices"
    $null = [IO.Directory]::CreateDirectory($out)
    $text = [Text.StringBuilder]::new()
    $mit = [IO.File]::ReadAllText("$candidate/LICENSE-MIT")
    $null = $text.AppendLine('DeepFilterNet 0.5.6 and DeepFilterNet3 model').AppendLine($mit)
    $null = $text.AppendLine('Local changes: DeepFilter C API and tensor access adapted for tract 0.22.2, tract-nnef without SafeTensors, liquid-core with anymap3.')
    foreach ($row in $graph) {
        $null = $text.AppendLine().AppendLine("=== $($row.Package) | $($row.Graph) | $($row.License) ===")
        $dir = Join-Path $crates $row.Package
        if ($patches.ContainsKey($row.Package)) { $dir = "$stage/vendor/$($row.Package)" }
        switch ($row.Package) {
            'realfft-3.3.0' {
                $null = $text.AppendLine('https://github.com/HEnquist/realfft/blob/master/LICENSE')
                $null = $text.AppendLine($mit.Replace('Copyright (c) 2021 Hendrik Schr' + [char]0xf6 + 'ter','Copyright (c) 2020 Henrik Enquist and RealFFT contributors'))
            }
            'crunchy-0.2.2' {
                $null = $text.AppendLine('https://github.com/eira-fransham/crunchy/blob/master/LICENSE')
                $null = $text.AppendLine($mit.Replace('Copyright (c) 2021 Hendrik Schr' + [char]0xf6 + 'ter','Copyright 2017-2023 Eira Fransham.'))
            }
            'anymap3-1.1.0' {
                $copying = [IO.File]::ReadAllText("$dir/COPYING")
                $null = $text.AppendLine($copying)
                $null = $text.AppendLine($mit.Replace('Copyright (c) 2021 Hendrik Schr' + [char]0xf6 + 'ter', $copying.Split([char]10)[0]))
            }
            'nom-language-0.1.0' {
                # Both crates come from the same commit of rust-bakery/nom.
                $null = $text.AppendLine([IO.File]::ReadAllText("$crates/nom-8.0.0/LICENSE"))
            }
            default {
                if (!$row.Notices) { throw "Faltan avisos de $($row.Package)" }
                foreach ($name in $row.Notices.Split(';')) {
                    $null = $text.AppendLine([IO.File]::ReadAllText((Join-Path $dir $name)))
                }
            }
        }
    }
    [IO.File]::WriteAllText("$out/THIRD-PARTY.txt",$text.ToString())
    Copy-Item -LiteralPath "$tools/share/doc/rust/COPYRIGHT-library.html" -Destination $out
    Copy-Item -LiteralPath "$tools/share/doc/rust/licenses" -Destination $out -Recurse -Force
    Write-Output "RustSec $revision OK. Dependencias x64: $($graph.Count)"
    if ($Build) {
        cargo build @opts --release --lib
        if ($LASTEXITCODE) { throw 'Error de compilacion.' }
        (Get-FileHash "$env:CARGO_TARGET_DIR/x86_64-pc-windows-msvc/release/df.dll").Hash
    }
}
finally {
    $env:Path,$env:CARGO_HOME,$env:CARGO_NET_OFFLINE,$env:CARGO_TARGET_DIR = $old
    Pop-Location
}
