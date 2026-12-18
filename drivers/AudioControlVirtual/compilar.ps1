<#
.SYNOPSIS
Compila el controlador experimental Release x64 y ejecuta la validacion offline.
.DESCRIPTION
Requiere VS 2022 17.14, MSVC 14.44.35207 y WDK 10.0.26100.6584.
No instala ni carga controladores, no firma y no modifica Windows.
#>
[CmdletBinding()]
param(
    [string]$SourceDirectory = $PSScriptRoot,
    [string]$OutputDirectory,
    [switch]$VerifyReproducibility,
    [switch]$AddressSanitizer
)
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $SourceDirectory).Path
if (!$OutputDirectory) {
    $root = Split-Path (Split-Path $source -Parent) -Parent
    $OutputDirectory = Join-Path $root 'artifacts\rc8c-d4\final'
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
$version = '10.0.26100.0'
$wdk = '10.0.26100.6584'
$msvc = '14.44.35207'
$programFilesX86 = ${env:ProgramFiles(x86)}
$vswhere = Join-Path $programFilesX86 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = @(& $vswhere -latest -products '*' -version '[17.14,17.15)' -format json | ConvertFrom-Json)[0]
if (!$vs -or !$vs.isComplete) { throw 'Falta Visual Studio 2022 17.14 completo.' }
$kit = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue).KitsRoot10
if (!$kit) { $kit = Join-Path $programFilesX86 'Windows Kits\10' }
$vc = Join-Path $vs.installationPath "VC\Tools\MSVC\$msvc"
$msbuild = Join-Path $vs.installationPath 'MSBuild\Current\Bin\amd64\MSBuild.exe'
$cl = Join-Path $vc 'bin\Hostx64\x64\cl.exe'
$dumpbin = Join-Path $vc 'bin\Hostx64\x64\dumpbin.exe'
$infverif = Join-Path $kit "Tools\$version\x64\InfVerif.exe"
$inf2cat = Join-Path $kit "bin\$version\x86\Inf2Cat.exe"
$rules = Join-Path $kit 'CodeAnalysis\DriverRecommendedRules.ruleset'
foreach ($file in @($msbuild,$cl,$dumpbin,$infverif,$inf2cat,$rules,
    (Join-Path $kit "Include\$version\km\portcls.h"),
    (Join-Path $kit "Lib\$version\km\x64\portcls.lib"))) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Falta $file" }
}
if ((Get-Item $infverif).VersionInfo.FileVersion -notlike "$wdk*") {
    throw "InfVerif no corresponde al WDK fijado $wdk."
}
$bin = Join-Path $output 'bin'
$obj = Join-Path $output 'obj'
$package = Join-Path $output 'package'
New-Item -ItemType Directory -Force $output,$bin,$obj,$package | Out-Null
$watch = [Diagnostics.Stopwatch]::StartNew()
function Invoke-Logged([string]$Executable, [string[]]$Arguments, [string]$Log) {
    & $Executable @Arguments *> $Log
    if ($LASTEXITCODE -ne 0) {
        Get-Content -LiteralPath $Log -Tail 40 | Write-Host
        throw "Fallo $Executable (codigo $LASTEXITCODE). Evidencia: $Log"
    }
}
$project = Join-Path $source 'AudioControlVirtual.vcxproj'
$arguments = @($project,'/t:Rebuild','/m:1','/nr:false','/v:normal','/warnaserror',
    '/p:Configuration=Release','/p:Platform=x64',"/p:VCToolsVersion=$msvc",
    "/p:WindowsTargetPlatformVersion=$version",'/p:SignMode=Off','/p:EnableInf2Cat=false',
    '/p:RunCodeAnalysis=true',"/p:CodeAnalysisRuleSet=$rules","/p:OutDir=$bin/","/p:IntDir=$obj/")
Invoke-Logged $msbuild ($arguments + "/bl:$output\build.binlog") "$output\build.log"
if (!(Select-String -LiteralPath "$output\build.log" -SimpleMatch "Driver is 'Universal'")) {
    throw 'ApiValidator no confirmo la plataforma Universal.'
}
$sys = Join-Path $bin 'AudioControlVirtual.sys'
if (!(Test-Path -LiteralPath $sys)) { throw 'No se produjo el SYS.' }
$hash = (Get-FileHash -LiteralPath $sys -Algorithm SHA256).Hash
$repeatHash = $null
if ($VerifyReproducibility) {
    Invoke-Logged $msbuild ($arguments + "/bl:$output\rebuild.binlog") "$output\rebuild.log"
    $repeatHash = (Get-FileHash -LiteralPath $sys -Algorithm SHA256).Hash
    if ($repeatHash -ne $hash) { throw "El segundo SYS difiere: $hash / $repeatHash" }
}
Copy-Item -LiteralPath $sys -Destination $package
Copy-Item -LiteralPath (Join-Path $source 'AudioControlVirtual.inf') -Destination $package
Copy-Item -LiteralPath (Join-Path $source 'LICENSE-Microsoft.txt') -Destination $output
$inf = Join-Path $package 'AudioControlVirtual.inf'
Invoke-Logged $infverif @('/h','/v',$inf) "$output\infverif-h.log"
Invoke-Logged $infverif @('/w','/v',$inf) "$output\infverif-w.log"
Invoke-Logged $inf2cat @("/driver:$package",'/os:10_GE_X64','/verbose') "$output\inf2cat.log"
Invoke-Logged $dumpbin @('/headers','/imports','/loadconfig',$sys) "$output\pe.log"

# Validate PE attributes without loading the driver. Includes the IAT section.
$pe = [IO.File]::ReadAllBytes($sys)
$nt = [BitConverter]::ToInt32($pe,0x3c)
$optional = $nt+24
$sectionTable = $optional+[BitConverter]::ToUInt16($pe,$nt+20)
$sectionCount = [BitConverter]::ToUInt16($pe,$nt+6)
$machine = [BitConverter]::ToUInt16($pe,$nt+4)
$alignment = [BitConverter]::ToUInt32($pe,$optional+32)
$subsystem = [BitConverter]::ToUInt16($pe,$optional+68)
$dllFlags = [BitConverter]::ToUInt16($pe,$optional+70)
$iat = [BitConverter]::ToUInt32($pe,$optional+112+12*8)
if ($machine -ne 0x8664 -or $alignment -ne 4096 -or $subsystem -ne 1 -or !($dllFlags -band 0x100)) {
    throw 'PE inesperado: se exige x64, subsistema nativo, alineacion 4 KiB y NX.'
}
$iatInData = $false
$sections = for ($i=0; $i -lt $sectionCount; $i++) {
    $offset = $sectionTable+40*$i
    $name = [Text.Encoding]::ASCII.GetString($pe,$offset,8).TrimEnd([char]0)
    $vsize = [BitConverter]::ToUInt32($pe,$offset+8)
    $va = [BitConverter]::ToUInt32($pe,$offset+12)
    $flags = [BitConverter]::ToUInt32($pe,$offset+36)
    $executable = [bool]($flags -band 0x20000000)
    $writable = [bool]($flags -band [uint32]2147483648)
    if ($executable -and $writable) { throw "Seccion W+X: $name" }
    if ($iat -ge $va -and $iat -lt ($va+$vsize) -and !$executable) { $iatInData = $true }
    [pscustomobject]@{ Name=$name; Executable=$executable; Writable=$writable }
}
if (!$iatInData) { throw 'IAT fuera de una seccion de datos.' }

# Test the exact native protocol implementation in a normal user-mode process, with synthetic bytes.
$oldInclude=$env:INCLUDE; $oldLib=$env:LIB; $oldPath=$env:Path
try {
    $env:INCLUDE="$vc\include;$kit\Include\$version\ucrt;$kit\Include\$version\shared;$kit\Include\$version\um"
    $env:LIB="$vc\lib\x64;$kit\Lib\$version\ucrt\x64;$kit\Lib\$version\um\x64"
    $env:Path="$vc\bin\Hostx64\x64;$oldPath"
    $testSource = Join-Path $source 'ProtocolTests.cpp'
    $testExe = Join-Path $output 'ProtocolTests.exe'
    $testArgs = @('/nologo','/std:c++17','/EHsc','/O2','/W4','/WX','/MT',$testSource,
        "/Fo$output\ProtocolTests.obj","/Fe$testExe")
    Invoke-Logged $cl $testArgs "$output\tests-build.log"
    Invoke-Logged $testExe @() "$output\tests.log"
    if ($AddressSanitizer) {
        $asanExe = Join-Path $output 'ProtocolTests-asan.exe'
        Invoke-Logged $cl @('/nologo','/std:c++17','/EHsc','/O2','/W4','/WX','/MT','/Zi','/fsanitize=address',
            $testSource,"/Fo$output\ProtocolTests-asan.obj","/Fd$output\ProtocolTests-asan.pdb","/Fe$asanExe") "$output\asan-build.log"
        Invoke-Logged $asanExe @() "$output\asan.log"
    }
} finally {
    $env:INCLUDE=$oldInclude; $env:LIB=$oldLib; $env:Path=$oldPath
}
$files = @(Get-ChildItem -LiteralPath $package -File | Get-FileHash -Algorithm SHA256)
$signatures = @(Get-ChildItem -LiteralPath $package -File | Where-Object Extension -In '.sys','.cat' |
    ForEach-Object {
        $signature = Get-AuthenticodeSignature -LiteralPath $_.FullName
        if ($signature.Status -ne 'NotSigned') { throw "Firma inesperada: $($_.Name)" }
        [pscustomobject]@{ File=$_.Name; Status=$signature.Status.ToString() }
    })
$report = [ordered]@{
    VS=$vs.installationVersion; MSVC=$msvc; WDK=$wdk; SDKBuild=$version
    Compiler=(Get-Item $cl).VersionInfo.FileVersion
    InfVerif=(Get-Item $infverif).VersionInfo.FileVersion
    DriverSHA256=$hash; RebuildSHA256=$repeatHash; PE=$sections
    NX=$true; IATData=$iatInData; InfVerifH='PASS'; InfVerifW='PASS'; Inf2Cat='PASS'; ApiValidator='Universal'
    NativeTests=(Get-Content -LiteralPath "$output\tests.log" -Raw).Trim()
    AddressSanitizer=[bool]$AddressSanitizer
    PackageSHA256=$files; Signatures=$signatures
    ElapsedSeconds=[math]::Round($watch.Elapsed.TotalSeconds,2)
}
$report | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$output\result.json" -Encoding UTF8
$report | ConvertTo-Json -Depth 5 | Write-Output
