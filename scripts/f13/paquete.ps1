[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$Licencias,
    [switch]$Preparar
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$src = "$root/artifacts/webrtc-f13/src"
$native = "$App/F13"
$notices = "$Licencias/F13"
$dll = "$native/ac_aec3.dll"
$hash = '9D84CB34868004C19B5579A4007EBFC3540A6117A93A1293051AF5C4DC2C087F'
$files = @{
    'WebRTC.txt'='LICENSE'; 'WebRTC-PATENTS.txt'='PATENTS'; 'WebRTC-AUTHORS.txt'='AUTHORS'
    'Abseil.txt'='third_party/abseil-cpp/LICENSE'; 'Abseil-AUTHORS.txt'='third_party/abseil-cpp/AUTHORS'
    'LLVM-libcxx.txt'='third_party/libc++/src/LICENSE.TXT'; 'LLVM-libc.txt'='third_party/llvm-libc/src/LICENSE.TXT'
    'Ooura.txt'='common_audio/third_party/ooura/LICENSE'
    'spl_sqrt_floor.txt'='common_audio/third_party/spl_sqrt_floor/LICENSE'
}
if ($Preparar) {
    $null = [IO.Directory]::CreateDirectory($native)
    $null = [IO.Directory]::CreateDirectory($notices)
    Copy-Item -LiteralPath "$root/artifacts/f13-md/ac_aec3.dll" -Destination $dll
    Copy-Item -LiteralPath "$PSScriptRoot/AVISOS.txt" -Destination $notices
}
if ((Get-FileHash -LiteralPath $dll).Hash -ne $hash -or
    @(Get-ChildItem -LiteralPath $native -Force).Count -ne 1) { throw 'F13: DLL o directorio no autorizado.' }
if (Get-ChildItem -LiteralPath $App -Recurse -File -Force | Where-Object {
    $_.Name -match '^(vcruntime140(_1)?d?|ucrtbase[d]?|api-ms-win-crt-.+)\.dll$|\.(lib|obj|pdb|wav|flac|pcm)$|ffmpeg'
}) { throw 'Dependencia o material de laboratorio no permitido.' }
foreach ($line in Get-Content "$PSScriptRoot/notices.sha256") {
    if ($line -notmatch '^([A-F0-9]{64})  ([a-zA-Z0-9._-]+\.txt)$') { throw 'Formato de aviso incorrecto.' }
    $expected,$name = $Matches[1],$Matches[2]
    if (!$files.ContainsKey($name)) { throw "Aviso F13 desconocido: $name" }
    if ($Preparar) { Copy-Item -LiteralPath "$src/$($files[$name])" -Destination "$notices/$name" }
    if ((Get-FileHash -LiteralPath "$notices/$name").Hash -ne $expected) { throw "SHA256: $name" }
    $files.Remove($name)
}
if ($files.Count -or @(Get-ChildItem -LiteralPath $notices -Force).Count -ne 10 -or
    (Get-FileHash "$notices/AVISOS.txt").Hash -ne (Get-FileHash "$PSScriptRoot/AVISOS.txt").Hash) {
    throw 'Avisos F13 incompletos.'
}
if ($Preparar) { return }
# Run only from a trusted validation build, after verifying the package manifest.
$start = [Diagnostics.ProcessStartInfo]::new("$App/AudioControl.App.exe", '--f13-worker')
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardInput = $start.RedirectStandardOutput = $true
$child = [Diagnostics.Process]::Start($start)
$buffer = [IO.MemoryStream]::new()
try {
    $read = $child.StandardOutput.BaseStream.CopyToAsync($buffer)
    $packet = [byte[]]::new(3842)
    $packet[0] = 2
    $packet[1] = 20
    [BitConverter]::GetBytes([single]0.25).CopyTo($packet,2)
    [BitConverter]::GetBytes([single]0.1).CopyTo($packet,1922)
    $write = $child.StandardInput.BaseStream.WriteAsync($packet,0,$packet.Length)
    if (!$write.Wait(5000)) { throw 'Tiempo agotado al enviar trama.' }
    $child.StandardInput.Close()
    if (!$child.WaitForExit(7000) -or !$read.Wait(1000) -or $child.ExitCode -or $buffer.Length -ne 1921) {
        throw 'Fallo en el trabajador F13.'
    }
    $reply = $buffer.ToArray()
    if ($reply[0] -ne 1) { throw 'Inicio F13 incorrecto.' }
    for ($i=1; $i -lt $reply.Length; $i+=4) {
        $x = [BitConverter]::ToSingle($reply,$i)
        if ([single]::IsNaN($x) -or [single]::IsInfinity($x)) { throw 'Muestra F13 no finita.' }
    }
    Write-Output 'F13 /MD x64: integridad, avisos y 480 muestras verificados.'
}
finally {
    if (!$child.HasExited) { $child.Kill() }
    $child.Dispose()
    $buffer.Dispose()
}
