# Windows PowerShell 5.1. Solo -Preparar permite a Cargo descargar dependencias.
[CmdletBinding()]
param([switch]$Preparar, [switch]$SoloAuditar)
if ($Preparar -and $SoloAuditar) { throw 'Elige una sola fase.' }
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/deepfilternet'
$source = Join-Path $work 'source'
$target = 'x86_64-pc-windows-msvc'
$tools = Join-Path $HOME ".rustup/toolchains/stable-$target/bin"
$revision = '978576aa8400552a4ce9730838c635aa30db5e61'
$model = Join-Path $source 'models/DeepFilterNet3_onnx.tar.gz'
$expected = 'C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616'

function Invoke-Checked([string]$program, [string[]]$options) {
    & $program @options
    if ($LASTEXITCODE) { throw "$program $($options[0]) fallo ($LASTEXITCODE)." }
}

Push-Location -LiteralPath $source
$previous = $env:Path, $env:CARGO_HOME, $env:CARGO_TARGET_DIR
try {
    if ((Invoke-Checked git @('rev-parse','HEAD')) -cne $revision -or
        (Invoke-Checked git @('status','--porcelain','--untracked-files=all'))) {
        throw 'Se requiere una copia limpia de DeepFilterNet v0.5.6.'
    }
    if ((Get-FileHash -LiteralPath $model -Algorithm SHA256).Hash -cne $expected) {
        throw 'SHA-256 del modelo incorrecto.'
    }

    $env:Path = "$tools;$env:Path"
    $env:CARGO_HOME = Join-Path $work 'cargo-home'
    $env:CARGO_TARGET_DIR = Join-Path $work 'target'
    $version = Invoke-Checked rustc @('-Vv')
    if ($version -notcontains 'release: 1.100.1' -or $version -notcontains "host: $target" -or
        (Invoke-Checked cargo @('-V')) -notlike 'cargo 1.100.1 *') {
        throw 'Se requiere Rust y Cargo 1.100.1 MSVC x64.'
    }
    Write-Host "DeepFilterNet $revision | Rust 1.100.1 | $target | modelo $expected"
    $options = @('--locked','--manifest-path','libDF/Cargo.toml','--package','deep_filter',
        '--target',$target,'--no-default-features','--features','capi')
    if (!$Preparar) {
        $options += '--offline'
        # Check the prepared archives against the clean upstream lock before building.
        $hashes = @{}
        foreach ($block in ([IO.File]::ReadAllText((Join-Path $source 'Cargo.lock')) -split '\[\[package\]\]')) {
            if ($block -match '(?s)name = "([^"]+)"\s+version = "([^"]+)".*?checksum = "([a-f0-9]{64})"') {
                $hashes["$($Matches[1])-$($Matches[2])"] = $Matches[3]
            }
        }
        $archives = Get-ChildItem (Join-Path $env:CARGO_HOME 'registry/cache') -Recurse -Filter '*.crate'
        $verified = @{}
        foreach ($file in $archives) {
            if (!$hashes.ContainsKey($file.BaseName)) { continue }
            if ((Get-FileHash $file.FullName).Hash -ne $hashes[$file.BaseName]) {
                throw "SHA-256 incorrecto: $($file.Name)"
            }
            $verified[$file.BaseName] = $file
        }

    }
    if (!$Preparar -and !$SoloAuditar) {
        # Rust 1.100.1 reports E0282 on time 0.3.28. Use an isolated path override
        # of the pinned archive, never edit the registry, checkout or Cargo.lock.
        $time = @($archives | Where-Object Name -eq 'time-0.3.28.crate')
        if ($time.Count -ne 1 -or !$hashes.ContainsKey('time-0.3.28')) { throw 'Falta time 0.3.28.' }
        $compat = Join-Path $work 'compat'
        $null = [IO.Directory]::CreateDirectory($compat)
        Invoke-Checked tar.exe @('-xf',$time[0].FullName,'-C',$compat)
        $path = Join-Path $compat 'time-0.3.28'
        $module = Join-Path $path 'src/format_description/parse/mod.rs'
        if ((Get-FileHash $module).Hash -ne '210CD68A37B5CBBC6A6E3B3D5161F03AD94B2902BB01899D0C02D0278F420C8C') {
            throw 'Fuente time inesperada.'
        }
        $code = [IO.File]::ReadAllText($module).Replace('let items = format_items', "let items: Box<[format_item::Item<'_>]> = format_items")
        [IO.File]::WriteAllText($module, $code)
        $options += @('--config',"paths=['$($path.Replace('\','/'))']")
    }
    $tree = Invoke-Checked cargo (@('tree','--charset','ascii','--edges','normal,build','--format','{p} | {l} | {f}') + $options)
    $inventory = Join-Path $work $(if ($SoloAuditar) { 'capi-audit-tree.txt' } else { 'capi-dependencies.txt' })
    [IO.File]::WriteAllLines($inventory, [string[]]$tree)
    Write-Host "Revisar licencias, componentes nativos y avisos en $inventory"
    if ($Preparar) { return }

    # Reconcile the actual target graph (including build dependencies) with the lock.
    $normal = @{}
    $packages = Invoke-Checked cargo (@('tree','--edges','normal,no-proc-macro','--prefix','none','--format','{p}') + $options)
    foreach ($package in $packages) {
        if ($package -match '^deep_filter ') { continue }
        if ($package -notmatch '^([\w-]+) v(\d\S*)') { throw "Paquete inesperado: $package" }
        $normal["$($Matches[1])-$($Matches[2])"] = $true
    }
    $licenses = @{}
    foreach ($line in $tree) {
        if ($line -match '\[build-dependencies\]$' -or $line -match '^deep_filter ') { continue }
        if ($line -notmatch '([\w-]+) v(\d\S*).*?\| ([^|]+) \|') { throw "Entrada inesperada: $line" }
        $id = "$($Matches[1])-$($Matches[2])"
        if ($licenses.ContainsKey($id)) { continue }
        if (!$verified.ContainsKey($id)) { throw "Archivo sin verificar: $id" }
        $license = $Matches[3].Trim()
        $registry = $verified[$id].Directory.Name
        $dir = Join-Path $env:CARGO_HOME "registry/src/$registry/$id"
        $notices = Get-ChildItem -LiteralPath $dir -File |
            Where-Object Name -Match '^(COPYING|UNLICENSE|LICENSE|NOTICE)' | Sort-Object Name
        $licenses[$id] = [pscustomobject]@{
            Package = $id
            Graph = if ($normal.ContainsKey($id)) { 'normal' } else { 'build/proc-macro' }
            License = $license
            ArchiveSHA256 = $hashes[$id]
            Notices = $notices.Name -join ';'
        }
    }
    if (!$normal.Count -or @($normal.Keys | Where-Object { !$licenses.ContainsKey($_) }).Count) {
        throw 'Grafo normal incompleto.'
    }
    $licenses.Values | Sort-Object Package | Export-Csv -NoTypeInformation -Encoding UTF8 -LiteralPath (Join-Path $work 'capi-licenses.csv')
    Write-Host "$($licenses.Count) archivos verificados. Revisar capi-licenses.csv antes de distribuir."

    Write-Host "$($normal.Count) dependencias normales. Revisar textos ausentes:"
    $licenses.Values | Where-Object { !$_.Notices } | Sort-Object Package | Format-Table Package,Graph,License
    if ($SoloAuditar) { return }

    Invoke-Checked cargo (@('rustc','--release','--lib','--crate-type','cdylib') + $options)
    $dll = Join-Path $env:CARGO_TARGET_DIR "$target/release/df.dll"
    $hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
    [IO.File]::WriteAllText("$dll.sha256", "$hash  df.dll" + [Environment]::NewLine)
    Write-Host "$dll SHA256 $hash"
}
finally {
    $env:Path, $env:CARGO_HOME, $env:CARGO_TARGET_DIR = $previous
    Pop-Location
}
