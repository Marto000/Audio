# Windows x64, existing Git, depot_tools, VS C++ and Windows SDK. No device I/O.
[CmdletBinding()]
param([switch]$ConRed)
$ErrorActionPreference = 'Stop'
if (!$ConRed) { throw 'Usar -ConRed en el equipo externo con las herramientas de WebRTC preparadas.' }
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/webrtc-f13'
$src = Join-Path $work 'src'
$evidence = Join-Path $root 'artifacts/f13-aec3'
$target = '//modules/audio_processing/aec3:aec3'
$out = 'out/F13'
$old = $env:DEPOT_TOOLS_WIN_TOOLCHAIN,$env:DEPOT_TOOLS_UPDATE,$env:DEPOT_TOOLS_METRICS
function Invoke-F13Tool([string]$tool, [string[]]$arguments) {
    & $tool @arguments
    if ($LASTEXITCODE) { throw "Fallo en $tool $arguments" }
}

foreach ($tool in 'git.exe','fetch.bat','gclient.bat','gn.bat','autoninja.bat','vpython3.bat') {
    $null = Get-Command $tool -CommandType Application
}
$null = [IO.Directory]::CreateDirectory($work)
Push-Location -LiteralPath $work
try {
    $env:DEPOT_TOOLS_WIN_TOOLCHAIN = '0'
    $env:DEPOT_TOOLS_UPDATE = '0'
    $env:DEPOT_TOOLS_METRICS = '0'
    if (!(Test-Path -LiteralPath "$src/.git")) {
        if (Get-ChildItem -LiteralPath $work -Force) { throw 'Directorio de descarga incompleto. Revisar artifacts/webrtc-f13.' }
        Invoke-F13Tool fetch.bat @('--nohooks','--no-history','webrtc')
    }
    Set-Location -LiteralPath $src
    $origin = Invoke-F13Tool git.exe @('remote','get-url','origin')
    if ($origin -notmatch '^https://webrtc\.googlesource\.com/src(?:\.git)?/?$') { throw 'Origen WebRTC inesperado.' }
    $revision = Invoke-F13Tool git.exe @('rev-parse','HEAD')
    if ($revision -notmatch '^[a-f0-9]{40}$' -or (Invoke-F13Tool git.exe @('status','--porcelain','--untracked-files=no'))) {
        throw 'Revisar la revision o los cambios locales de WebRTC.'
    }
    $null = [IO.Directory]::CreateDirectory("$evidence/$revision")
    $report = "$evidence/$revision"
    Set-Content "$report/revision.txt" -Value $revision -Encoding ASCII
    Invoke-F13Tool gclient.bat @('sync','--no-history','--revision',"src@$revision")
    if ((Invoke-F13Tool git.exe @('rev-parse','HEAD')) -ne $revision) { throw 'Cambio de revision.' }
    Invoke-F13Tool gclient.bat @('revinfo','-a') | Set-Content "$report/revisions.txt" -Encoding UTF8
    $null = [IO.Directory]::CreateDirectory("$src/$out")
    $config = @('target_cpu = "x64"','is_debug = false','is_component_build = false',
        'rtc_include_tests = false','rtc_build_examples = false')
    Set-Content "$out/args.gn" -Value $config -Encoding ASCII
    Copy-Item "$out/args.gn" $report
    Invoke-F13Tool gn.bat @('gen',$out,'--fail-on-unused-args')
    Invoke-F13Tool gn.bat @('desc',$out,$target,'deps','--all','--tree') | Set-Content "$report/dependencies.txt" -Encoding UTF8
    Invoke-F13Tool gn.bat @('desc',$out,$target,'--all','--format=json') | Set-Content "$report/graph.json" -Encoding UTF8
    foreach ($name in 'LICENSE','PATENTS','common_audio/third_party/ooura/LICENSE','third_party/abseil-cpp/LICENSE') {
        Copy-Item -LiteralPath $name -Destination (Join-Path $report ($name.Replace('/','-') + '.txt'))
    }
    Invoke-F13Tool vpython3.bat @('tools_webrtc/libs/generate_licenses.py','--target',$target,$report,$out)
    if (!(Test-Path -LiteralPath "$report/LICENSE.md")) { throw 'Sin inventario de licencias.' }
    Invoke-F13Tool autoninja.bat @('-C',$out,$target.Substring(2))
    $objects = Get-ChildItem -LiteralPath "$out/obj/modules/audio_processing/aec3" -File -Recurse |
        Where-Object Extension -In '.obj','.lib'
    if (!$objects) { throw 'Sin objetos AEC3.' }
    $objects | Get-FileHash -Algorithm SHA256 | Export-Csv "$report/objects.csv" -NoTypeInformation
    Write-Output "Evidencia para revision manual, sin autorizacion de distribucion: $report"
}
finally {
    $env:DEPOT_TOOLS_WIN_TOOLCHAIN,$env:DEPOT_TOOLS_UPDATE,$env:DEPOT_TOOLS_METRICS = $old
    Pop-Location
}
