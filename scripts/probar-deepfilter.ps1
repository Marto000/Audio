# Windows PowerShell. Use only a clean recording authorized for this evaluation.
[CmdletBinding(DefaultParameterSetName="Quality")]
param(
    [switch]$Minima,
    [Parameter(Mandatory,ParameterSetName="Quality")][string]$Voz,
    [Parameter(Mandatory,ParameterSetName="Recovery")][switch]$Recuperacion,
    [ValidatePattern('^[0-9A-Fa-f]{64}$')]
    [string]$Sha256 = 'CE227CBE1E0EC2B9C77F8215942139FF542531EE6562A97C81F624EF30FF65D6'
)
$ErrorActionPreference = 'Stop'
if (!$Recuperacion) { $recording = Get-Item -LiteralPath $Voz }
if (!$Recuperacion -and $recording.Extension -notin '.wav','.pcm') { throw 'Usa WAV PCM16 mono o PCM S16LE mono sin cabecera.' }
$previous = $env:AUDIOCONTROL_F12_PCM, $env:AUDIOCONTROL_F12_DLL_SHA256, $env:AUDIOCONTROL_F12_MINIMAL
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    $env:AUDIOCONTROL_F12_MINIMAL = if ($Minima) { '1' } else { $null }
    $target = if ($Minima) { 'minimal-target' } else { 'target' }
    $dll = "artifacts/deepfilternet/$target/x86_64-pc-windows-msvc/release/df.dll"
    if ((Get-FileHash -LiteralPath $dll).Hash -ne $Sha256) { throw 'SHA-256 de DLL diferente al autorizado.' }
    if ($Recuperacion) {
        # Compile from an isolated directory so the file-based SDK never touches the test lock.
        $work = 'artifacts/deepfilternet'
        $null = [IO.Directory]::CreateDirectory("$work/worker-src")
        Copy-Item -LiteralPath 'AudioControl.App/DeepFilterNative.cs' -Destination "$work/worker-src"
        & dotnet build "$work/worker-src/DeepFilterNative.cs" -c Release -p:PublishAot=false -p:DefineConstants=F12_WORKER -o "$work/worker"
        if ($LASTEXITCODE) { throw 'Fallo al compilar el auxiliar.' }
        $env:AUDIOCONTROL_F12_DLL_SHA256 = $Sha256
        $filter = if ($Minima) { 'FullyQualifiedName~F12BufferedRecovery|FullyQualifiedName~F12ProgressiveCalibration|FullyQualifiedName~F12QueueAndSwitching' }
                  else { 'FullyQualifiedName~F12WorkerRecovery|FullyQualifiedName~F12SessionLifetime' }
        & dotnet test AudioControl.Tests -c Release --no-build --no-restore --filter $filter --logger 'console;verbosity=detailed'
        if ($LASTEXITCODE) { throw 'Fallo de recuperacion.' }
        return
    }
    $env:AUDIOCONTROL_F12_PCM = $recording.FullName
    $bench = @('test','AudioControl.Tests','-c','Release','--no-build','--no-restore',
        '--filter','FullyQualifiedName~F12ContinuousBenchmark','--logger','console;verbosity=detailed')
    foreach ($engine in 'DSP','DFN3') {
        $env:AUDIOCONTROL_F12_DLL_SHA256 = if ($engine -eq 'DFN3') { $Sha256 } else { $null }
        $result = & dotnet @bench
        $result
        if ($LASTEXITCODE) { throw "Fallo en $engine." }
        $name = if ($engine -eq 'DSP') { 'Isolation' } else { 'Adaptive' }
        foreach ($snr in 5,15) {
            if (!($result -like "*$name source=PCM-$($snr)dB*")) {
                throw 'Faltan resultados. Comprueba que AudioControl.Tests esta actualizado en Release.'
            }
        }
    }
}
finally {
    $env:AUDIOCONTROL_F12_PCM, $env:AUDIOCONTROL_F12_DLL_SHA256, $env:AUDIOCONTROL_F12_MINIMAL = $previous
    Pop-Location
}
