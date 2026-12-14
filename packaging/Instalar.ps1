[CmdletBinding()]
param(
    [switch]$Instalar,
    [string]$RaizInstalacion = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs')
)

$ErrorActionPreference = 'Stop'

function Get-PackageFiles([string]$Root) {
    $rootItem = Get-Item -LiteralPath $Root -Force
    if (!$rootItem.PSIsContainer -or ($rootItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'La raiz del paquete debe ser un directorio ordinario.'
    }

    $files = @{}
    foreach ($item in Get-ChildItem -LiteralPath $rootItem.FullName -Recurse -Force) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw 'El paquete contiene un enlace o punto de reanalisis.'
        }
        if (!$item.PSIsContainer) {
            $name = $item.FullName.Substring($rootItem.FullName.Length + 1).Replace('\', '/')
            if ($name -ne 'MANIFEST.sha256') { $files.Add($name, $item.FullName) }
        }
    }
    return $files
}

function Confirm-Package([string]$Root) {
    $files = Get-PackageFiles $Root
    $manifest = Join-Path $Root 'MANIFEST.sha256'
    $seen = @{}
    foreach ($line in [IO.File]::ReadAllLines($manifest)) {
        if ($line -notmatch '^([0-9A-Fa-f]{64})  ([A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)*)$') {
            throw 'Formato de manifiesto incorrecto.'
        }
        $digest = $Matches[1]
        $name = $Matches[2]
        if ($seen.ContainsKey($name) -or !$files.ContainsKey($name)) {
            throw "Archivo inesperado, duplicado o ausente: $name"
        }
        $seen.Add($name, $true)
        if ((Get-FileHash -LiteralPath $files[$name] -Algorithm SHA256).Hash -ne $digest) {
            throw "SHA-256 incorrecto: $name"
        }
    }
    if ($seen.Count -ne $files.Count -or !$seen.ContainsKey('app/AudioControl.App.exe')) {
        throw 'El manifiesto no coincide con el contenido del paquete.'
    }
}

function Complete-PackageUpdate([string]$Staging, [string]$Destination, [string]$Previous, [bool]$Updating) {
    if ($Updating) { [IO.Directory]::Move($Destination, $Previous) }
    try {
        [IO.Directory]::Move($Staging, $Destination)
    }
    catch {
        if ($Updating -and !(Test-Path -LiteralPath $Destination)) {
            [IO.Directory]::Move($Previous, $Destination)
        }
        throw
    }
}

Confirm-Package $PSScriptRoot
Write-Host 'Integridad del paquete verificada.'
if (!$Instalar) { return }

if (!$PSBoundParameters.ContainsKey('RaizInstalacion') -and
    (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'app/AudioControl.RoutingProbe.exe'))) {
    $RaizInstalacion = Join-Path $RaizInstalacion 'AudioControl.Validation'
}
$parent = [IO.Path]::GetFullPath($RaizInstalacion)
for ($ancestor = [IO.DirectoryInfo]::new($parent); $ancestor; $ancestor = $ancestor.Parent) {
    if (Test-Path -LiteralPath $ancestor.FullName) {
        $item = Get-Item -LiteralPath $ancestor.FullName -Force
        if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'La ruta de instalacion contiene un archivo, enlace o punto de reanalisis.'
        }
    }
}
$target = Join-Path $parent 'AudioControl'
$source = (Get-Item -LiteralPath $PSScriptRoot).FullName
if ($source -ieq $target -or $source.StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $target.StartsWith($source + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Extrae el paquete fuera del destino de instalacion.'
}

$null = [IO.Directory]::CreateDirectory($parent)
$existing = Test-Path -LiteralPath $target
if ($existing) {
    Confirm-Package $target
}
$token = [Guid]::NewGuid().ToString('N')
$stage = Join-Path $parent "AudioControl-stage-$token"
$backup = Join-Path $parent "AudioControl-backup-$token"
$null = [IO.Directory]::CreateDirectory($stage)
try {
    foreach ($item in Get-ChildItem -LiteralPath $source -Force) {
        Copy-Item -LiteralPath $item.FullName -Destination $stage -Recurse
    }
    Confirm-Package $stage
    Complete-PackageUpdate $stage $target $backup $existing
}
finally {
    if (Test-Path -LiteralPath $stage) {
        $path = (Resolve-Path -LiteralPath $stage).Path
        if ((Split-Path -Parent $path) -eq (Get-Item -LiteralPath $parent).FullName -and
            (Split-Path -Leaf $path) -ceq "AudioControl-stage-$token") {
            $null = Get-PackageFiles $path
            Remove-Item -LiteralPath $path -Recurse -Force
        }
    }
}
Write-Host "Instalado en $target"
if ($existing) { Write-Host "Copia anterior: $backup" }
