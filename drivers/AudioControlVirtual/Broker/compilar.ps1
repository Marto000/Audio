<#
.SYNOPSIS
Compila el intermediario nativo x64 y ejecuta el banco sin instalar servicios.
.PARAMETER AppDirectory
Directorio de compilacion Release del cliente para generar el manifiesto experimental.
#>
[CmdletBinding()]
param(
    [string]$SourceDirectory = $PSScriptRoot,
    [string]$OutputDirectory,
    [string]$AppDirectory,
    [switch]$AddressSanitizer
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceDirectory).Path
if (!$OutputDirectory) {
    $root = Split-Path (Split-Path (Split-Path $source -Parent) -Parent) -Parent
    $OutputDirectory = Join-Path $root 'artifacts\rc8c-d5\native'
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force $output | Out-Null
$version = '10.0.26100.0'
$msvc = '14.44.35207'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = @(& $vswhere -latest -products '*' -version '[17.14,17.15)' -format json | ConvertFrom-Json)[0]
if (!$vs -or !$vs.isComplete) { throw 'Falta Visual Studio 2022 17.14 completo.' }
$kit = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue).KitsRoot10
if (!$kit) { $kit = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10' }
$vc = Join-Path $vs.installationPath "VC\Tools\MSVC\$msvc"
$cl = Join-Path $vc 'bin\Hostx64\x64\cl.exe'
$dumpbin = Join-Path $vc 'bin\Hostx64\x64\dumpbin.exe'
foreach ($file in @($cl,$dumpbin,(Join-Path $kit "Include\$version\um\Windows.h"))) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Falta $file" }
}
$clock = [Diagnostics.Stopwatch]::StartNew()
function Invoke-Logged([string]$Executable, [string[]]$Arguments, [string]$Log) {
    & $Executable @Arguments *> $Log
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $Log -Tail 40 | Write-Host
        throw "Fallo $Executable (codigo $LASTEXITCODE). Evidencia: $Log"
    }
}
$oldInclude=$env:INCLUDE; $oldLib=$env:LIB; $oldPath=$env:Path
try {
    $env:INCLUDE="$vc\include;$kit\Include\$version\ucrt;$kit\Include\$version\shared;$kit\Include\$version\um"
    $env:LIB="$vc\lib\x64;$kit\Lib\$version\ucrt\x64;$kit\Lib\$version\um\x64"
    $env:Path="$vc\bin\Hostx64\x64;$oldPath"
    $common=@('/nologo','/std:c++17','/EHsc','/O2','/W4','/WX','/MT','/guard:cf','/sdl','/DUNICODE','/D_UNICODE')
    $broker=Join-Path $output 'AudioControl.VirtualBroker.exe'
    $test=Join-Path $output 'BrokerTests.exe'
    $brokerArgs=$common+@('/analyze',"$source\Service.cpp","/Fo$output\Service.obj","/Fe$broker",
        '/link','advapi32.lib','bcrypt.lib','shell32.lib','ole32.lib','wtsapi32.lib','/Brepro','/DEPENDENTLOADFLAG:0x800')
    Invoke-Logged $cl $brokerArgs "$output\broker-build.log"
    Invoke-Logged $cl ($common+@("$source\BrokerTests.cpp","/Fo$output\BrokerTests.obj",
        "/Fe$test",'/link','bcrypt.lib','/Brepro')) "$output\broker-tests-build.log"
    # Only the offline test executable is run. The service executable is inspected as PE.
    Invoke-Logged $test @() "$output\broker-tests.log"
    if ($AddressSanitizer) {
        $asan=Join-Path $output 'BrokerTests-asan.exe'
        Invoke-Logged $cl ($common+@('/Zi','/fsanitize=address',"$source\BrokerTests.cpp",
            "/Fo$output\BrokerTests-asan.obj","/Fd$output\BrokerTests-asan.pdb","/Fe$asan",
            '/link','bcrypt.lib')) "$output\broker-asan-build.log"
        Invoke-Logged $asan @() "$output\broker-asan.log"
    }
    Invoke-Logged $dumpbin @('/headers','/imports','/loadconfig',$broker) "$output\broker-pe.log"
} finally {
    $env:INCLUDE=$oldInclude; $env:LIB=$oldLib; $env:Path=$oldPath
}
$manifest=$null
if ($AppDirectory) {
    $app=(Resolve-Path -LiteralPath $AppDirectory).Path
    $files=@('AudioControl.App.exe','AudioControl.App.dll','AudioControl.Audio.dll','AudioControl.Core.dll',
        'AudioControl.Infrastructure.dll','AudioControl.App.deps.json','AudioControl.App.runtimeconfig.json',
        'NAudio.Core.dll','NAudio.Wasapi.dll','en\AudioControl.App.resources.dll')
    $buffer=[byte[]]::new(32*$files.Count)
    for ($i=0;$i -lt $files.Count;$i++) {
        $hash=(Get-FileHash -LiteralPath (Join-Path $app $files[$i]) -Algorithm SHA256).Hash
        for($n=0;$n -lt 32;$n++){ $buffer[32*$i+$n]=[Convert]::ToByte($hash.Substring($n*2,2),16) }
    }
    $manifest=Join-Path $output 'client.sha256'
    [IO.File]::WriteAllBytes($manifest,$buffer)
    $files | Set-Content -LiteralPath (Join-Path $output 'client-manifest-order.txt') -Encoding ascii
}
$result=[ordered]@{
    VS=$vs.installationVersion; MSVC=$msvc; SDKBuild=$version
    BrokerSHA256=(Get-FileHash -LiteralPath $broker).Hash; BrokerBytes=(Get-Item -LiteralPath $broker).Length
    StaticAnalysis='MSVC /analyze /W4 /WX PASS'; NativeTests=(Get-Content "$output\broker-tests.log" -Raw).Trim()
    AddressSanitizer=[bool]$AddressSanitizer; Manifest=$manifest
    ElapsedSeconds=[math]::Round($clock.Elapsed.TotalSeconds,2)
}
$result | ConvertTo-Json | Set-Content -LiteralPath "$output\result.json" -Encoding UTF8
$result | ConvertTo-Json | Write-Output
