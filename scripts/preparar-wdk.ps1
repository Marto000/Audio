<#
.SYNOPSIS
Inventario y preparacion reproducible del banco SysVAD RC8C-D3.
.DESCRIPTION
Por defecto solo consulta archivos y registros. -FetchSource descarga exclusivamente
las revisiones oficiales fijadas. -BuildBaseline compila en ese arbol si dispone
de los requisitos; el binario resultante es un artefacto de compilacion sin firma.
#>
[CmdletBinding()]
param(
    [switch]$FetchSource,
    [switch]$BuildBaseline,
    [string]$SourceDirectory = (Join-Path (Get-Location).Path 'artifacts\rc8c-d3\sysvad'),
    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
$sysvadRevision = '1fd430c78971c31b624b0773bbea825d8b480d55'
$wilRevision = '3c00e7f1d8cf9930bbb8e5be3ef0df65c84e8928'
$sysvadRemote = 'https://github.com/microsoft/Windows-driver-samples.git'
$wilRemote = 'https://github.com/microsoft/wil.git'
$kitBuild = '10.0.26100.0'
$wdkVersion = '10.0.26100.6584'
$msvcVersion = '14.44.35207'
$programFilesX86 = ${env:ProgramFiles(x86)}
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
$kitRoot = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue).KitsRoot10
if (-not $kitRoot) { $kitRoot = Join-Path $programFilesX86 'Windows Kits\10' }

$vs = $null
if (Test-Path -LiteralPath $vswhere) {
    $vs = @(& $vswhere -latest -products '*' -version '[17.0,18.0)' -format json | ConvertFrom-Json)[0]
}
$vsPath = if ($vs) { $vs.installationPath } else { $null }
$components = @(
    'Microsoft.VisualStudio.Workload.NativeDesktop'
    'Microsoft.VisualStudio.Component.VC.Tools.x86.x64'
    'Microsoft.VisualStudio.Component.VC.ATL'
    'Microsoft.VisualStudio.Component.VC.14.44.17.14.ATL.Spectre'
    'Microsoft.VisualStudio.Component.VC.14.44.17.14.x86.x64.Spectre'
    'Component.Microsoft.Windows.DriverKit'
    'Microsoft.VisualStudio.Component.VC.14.29.16.11.x86.x64'
    'Microsoft.VisualStudio.Component.VC.14.29.16.11.ATL'
    'Microsoft.VisualStudio.Component.VC.14.29.16.11.ATL.Spectre'
    'Microsoft.VisualStudio.Component.VC.14.29.16.11.x86.x64.Spectre'
)
$componentInventory = foreach ($component in $components) {
    $installed = $false
    if ($vsPath) {
        $paths = & $vswhere -products '*' -version '[17.0,18.0)' -requires $component -property installationPath
        $installed = $paths -contains $vsPath
    }
    [pscustomobject]@{ Id = $component; Installed = $installed }
}

$requiredFiles = [ordered]@{
    'SDK Windows.h' = Join-Path $kitRoot "Include\$kitBuild\um\Windows.h"
    'SDK kernel32.lib' = Join-Path $kitRoot "Lib\$kitBuild\um\x64\kernel32.lib"
    'SDK rc.exe' = Join-Path $kitRoot "bin\$kitBuild\x64\rc.exe"
    'WDK ntddk.h' = Join-Path $kitRoot "Include\$kitBuild\km\ntddk.h"
    'WDK portcls.h' = Join-Path $kitRoot "Include\$kitBuild\km\portcls.h"
    'WDK portcls.lib' = Join-Path $kitRoot "Lib\$kitBuild\km\x64\portcls.lib"
    'WDK stdunk.lib' = Join-Path $kitRoot "Lib\$kitBuild\km\x64\stdunk.lib"
    'WDK libcntpr.lib' = Join-Path $kitRoot "Lib\$kitBuild\km\x64\libcntpr.lib"
    'WDK MSBuild targets' = Join-Path $kitRoot "build\$kitBuild\WindowsDriver.Common.targets"
}
if ($vsPath) {
    $compilerRoot = Join-Path $vsPath "VC\Tools\MSVC\$msvcVersion"
    $requiredFiles['MSBuild x64'] = Join-Path $vsPath 'MSBuild\Current\Bin\amd64\MSBuild.exe'
    $requiredFiles['MSVC cl.exe'] = Join-Path $compilerRoot 'bin\Hostx64\x64\cl.exe'
    $requiredFiles['MSVC link.exe'] = Join-Path $compilerRoot 'bin\Hostx64\x64\link.exe'
    $requiredFiles['MSVC Spectre x64'] = Join-Path $compilerRoot 'lib\spectre\x64\libcmt.lib'
    $requiredFiles['ATL header'] = Join-Path $compilerRoot 'atlmfc\include\atlbase.h'
    $requiredFiles['ATL library x64'] = Join-Path $compilerRoot 'atlmfc\lib\x64\atls.lib'
    $requiredFiles['ATL Spectre x64'] = Join-Path $compilerRoot 'atlmfc\lib\spectre\x64\atls.lib'
}

$fileInventory = foreach ($entry in $requiredFiles.GetEnumerator()) {
    $exists = Test-Path -LiteralPath $entry.Value -PathType Leaf
    $version = if ($exists -and $entry.Value.EndsWith('.exe')) {
        (Get-Item -LiteralPath $entry.Value).VersionInfo.FileVersion
    } else { $null }
    [pscustomobject]@{ Name = $entry.Key; Path = $entry.Value; Present = $exists; Version = $version }
}
$kitProducts = @(
    foreach ($registryPath in @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall'
    )) {
        Get-ChildItem -LiteralPath $registryPath -ErrorAction SilentlyContinue |
            ForEach-Object { Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue } |
            Where-Object { $_.DisplayName -match '^Windows (Software Development Kit|Driver Kit)' } |
            Select-Object DisplayName, DisplayVersion
    }
)
$sdkVersions = @(Get-ChildItem -LiteralPath (Join-Path $kitRoot 'Include') -Directory -ErrorAction SilentlyContinue |
    Select-Object -ExpandProperty Name)
$tools = foreach ($tool in @('InfVerif.exe','Inf2Cat.exe','Stampinf.exe','signtool.exe')) {
    $locations = @(foreach ($architecture in @('x64','x86')) {
        foreach ($directory in @("Tools\$kitBuild\$architecture", "bin\$kitBuild\$architecture")) {
            $path = Join-Path $kitRoot "$directory\$tool"
            if (Test-Path -LiteralPath $path -PathType Leaf) { $path }
        }
    })
    [pscustomobject]@{ Name = $tool; Locations = $locations }
}

$missing = @($fileInventory | Where-Object { -not $_.Present } | Select-Object -ExpandProperty Name)
if (-not $vsPath -or $vs.installationVersion -notlike '17.14.*' -or -not $vs.isComplete) {
    $missing += 'Visual Studio 2022 17.14 completo'
}
if (-not ($componentInventory | Where-Object { $_.Id -eq 'Component.Microsoft.Windows.DriverKit' -and $_.Installed })) {
    $missing += 'Integracion WDK de Visual Studio'
}
if (-not ($kitProducts | Where-Object {
    $_.DisplayName -match '^Windows Driver Kit' -and
    ("$($_.DisplayName) $($_.DisplayVersion)" -match '26100\.6584\b')
})) { $missing += "Registro de WDK $wdkVersion" }

$report = [ordered]@{
    VisualStudio = if ($vs) { $vs.installationVersion } else { $null }
    VisualStudioPath = $vsPath
    SelectedMSVC = $msvcVersion
    SelectedWDK = $wdkVersion
    SelectedSDKBuild = $kitBuild
    InstalledKitProducts = $kitProducts
    SDKDirectories = $sdkVersions
    VisualStudioComponents = @($componentInventory)
    Files = @($fileInventory)
    WdkTools = @($tools)
    SysVAD = $sysvadRevision
    WIL = $wilRevision
    Missing = $missing
    ReadyForBaseline = ($missing.Count -eq 0)
}
$json = $report | ConvertTo-Json -Depth 6
Write-Output $json
if ($ReportPath) { $json | Set-Content -LiteralPath $ReportPath -Encoding utf8 }

if (-not ($FetchSource -or $BuildBaseline)) { return }
if ($BuildBaseline -and $missing.Count -ne 0) {
    throw "Compilacion bloqueada. Requisitos pendientes: $($missing -join ', ')"
}

function Invoke-CheckedGit {
    param([string[]]$Arguments)
    & git @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Git termino con codigo $LASTEXITCODE" }
}

$SourceDirectory = [IO.Path]::GetFullPath($SourceDirectory)
if ($FetchSource -and -not (Test-Path -LiteralPath $SourceDirectory)) {
    New-Item -ItemType Directory -Path $SourceDirectory | Out-Null
    Invoke-CheckedGit @('-C',$SourceDirectory,'init')
    Invoke-CheckedGit @('-C',$SourceDirectory,'remote','add','origin',$sysvadRemote)
    Invoke-CheckedGit @('-C',$SourceDirectory,'fetch','--depth','1','origin',$sysvadRevision)
    Invoke-CheckedGit @('-C',$SourceDirectory,'checkout','--detach',$sysvadRevision)
    Invoke-CheckedGit @('-C',$SourceDirectory,'-c',"submodule.wil.url=$wilRemote",'submodule','update','--init','--depth','1','--','wil')
}
if (-not (Test-Path -LiteralPath (Join-Path $SourceDirectory '.git'))) {
    throw 'Falta el checkout oficial. Ejecuta primero -FetchSource.'
}
if ((Invoke-CheckedGit @('-C',$SourceDirectory,'rev-parse','HEAD')) -ne $sysvadRevision -or
    (Invoke-CheckedGit @('-C',$SourceDirectory,'remote','get-url','origin')) -ne $sysvadRemote) {
    throw 'Revision u origen SysVAD incorrectos.'
}
$wilPath = Join-Path $SourceDirectory 'wil'
if ((Invoke-CheckedGit @('-C',$wilPath,'rev-parse','HEAD')) -ne $wilRevision -or
    (Invoke-CheckedGit @('-C',$wilPath,'remote','get-url','origin')) -ne $wilRemote) {
    throw 'Revision u origen WIL incorrectos.'
}
if ((Invoke-CheckedGit @('-C',$SourceDirectory,'status','--porcelain','--untracked-files=no')) -or
    (Invoke-CheckedGit @('-C',$wilPath,'status','--porcelain','--untracked-files=no'))) {
    throw 'El arbol oficial contiene modificaciones.'
}
Get-FileHash -LiteralPath (Join-Path $SourceDirectory 'LICENSE'),(Join-Path $wilPath 'LICENSE') | Format-Table -AutoSize
if (-not $BuildBaseline) { return }

$sample = Join-Path $SourceDirectory 'audio\sysvad'
$projects = @('EndpointsCommon\EndpointsCommon.vcxproj','TabletAudioSample\TabletAudioSample.vcxproj')
$logs = Join-Path (Split-Path -Parent $SourceDirectory) ('baseline-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff'))
New-Item -ItemType Directory -Path $logs | Out-Null
foreach ($project in $projects) {
    $projectPath = Join-Path $sample $project
    $logName = [IO.Path]::GetFileNameWithoutExtension($projectPath)
    $arguments = @(
        $projectPath,'/t:Rebuild','/m:1','/nr:false','/p:Configuration=Release','/p:Platform=x64',
        "/p:WindowsTargetPlatformVersion=$kitBuild","/p:VCToolsVersion=$msvcVersion",
        "/p:SolutionDir=$sample/",'/p:SignMode=Off','/p:EnableInf2Cat=false',
        "/bl:$logs\$logName.binlog"
    )
    & $requiredFiles['MSBuild x64'] @arguments 2>&1 | Tee-Object -FilePath "$logs\$logName.log"
    if ($LASTEXITCODE -ne 0) { throw "Compilacion fallida: $project" }
}
$binaries = @(Get-ChildItem -LiteralPath (Join-Path $sample 'TabletAudioSample') -Filter '*.sys' -File -Recurse)
if ($binaries.Count -eq 0) { throw 'MSBuild no produjo un SYS verificable.' }
$binaries | Get-FileHash | Format-Table -AutoSize
Write-Output "Compilacion de referencia completada. Evidencia: $logs"
