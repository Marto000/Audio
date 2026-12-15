# Verify an explicitly trusted validation archive. No capture, installation or preferences.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$Sha256
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$archive = (Resolve-Path -LiteralPath $Zip).Path
$work = Join-Path $root ("artifacts/f12-check-" + [guid]::NewGuid().ToString('N'))
$old = $env:AUDIOCONTROL_F12_TEST_APP,$env:AUDIOCONTROL_F12_DLL_SHA256,$env:AUDIOCONTROL_F12_PACKAGED
$tests = Join-Path $root 'AudioControl.Tests/bin/Release/net10.0-windows'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$lock = [IO.File]::OpenRead($archive)
try {
    if ((Get-FileHash -InputStream $lock).Hash -ne $Sha256) { throw 'ZIP no verificado.' }
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$work)
    if (Get-ChildItem -LiteralPath $work -Recurse -File | Where-Object Name -Match 'ffmpeg|\.(wav|pcm|flac|log)$') {
        throw 'Material de prueba en la distribucion.'
    }
    $app = Join-Path $work 'app'
    $env:AUDIOCONTROL_F12_TEST_APP = "$app/AudioControl.App.exe"
    $env:AUDIOCONTROL_F12_DLL_SHA256 = 'FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66'
    if ((Get-FileHash "$app/F12/df.dll").Hash -ne $env:AUDIOCONTROL_F12_DLL_SHA256) { throw 'DLL distinta.' }
    if ((Get-FileHash "$app/F12/DeepFilterNet3_onnx.tar.gz").Hash -ne 'C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616') {
        throw 'Modelo distinto.'
    }
    # Keep the full self-contained application. Use the SDK host for the test adapter.
    $stage = Join-Path $work 'simulation'
    $null = [IO.Directory]::CreateDirectory($stage)
    Get-ChildItem -LiteralPath $tests | Where-Object Name -ne 'testhost.exe' | Copy-Item -Destination $stage -Recurse
    Copy-Item "$app/*" -Destination $stage -Recurse -Force
    $env:AUDIOCONTROL_F12_PACKAGED = '1'
    $result = & dotnet vstest "$stage/AudioControl.Tests.dll" --Tests:F12PackagedProcessingChain,F12BufferedRecovery '--Logger:console;verbosity=detailed'
    $result
    if ($LASTEXITCODE -or !($result -match '(Correctas|Passed) .*F12PackagedProcessingChain') -or
        !($result -match 'Buffered native=')) { throw 'No se completaron las dos pruebas.' }

    foreach ($name in 'df.dll','DeepFilterNet3_onnx.tar.gz') {
        $path = Join-Path $stage "F12/$name"
        [IO.File]::AppendAllText($path,'invalid')
        $start = [Diagnostics.ProcessStartInfo]::new("$stage/AudioControl.App.exe",'--f12-worker')
        $start.CreateNoWindow = $true
        $start.UseShellExecute = $false
        $start.RedirectStandardInput = $true
        $start.RedirectStandardOutput = $true
        $child = [Diagnostics.Process]::Start($start)
        try {
            $child.StandardInput.Close()
            if (!$child.WaitForExit(6000)) { $child.Kill(); throw "Tiempo agotado: $name" }
            if ($child.ExitCode -ne 1 -or $child.StandardOutput.BaseStream.ReadByte() -ne -1) {
                throw "No se rechazo $name antes del inicio."
            }
        }
        finally { $child.Dispose() }
        Copy-Item -LiteralPath "$app/F12/$name" -Destination $path -Force
        Write-Output "Rechazo por integridad verificado: $name"
    }
}
finally {
    $lock.Dispose()
    $env:AUDIOCONTROL_F12_TEST_APP,$env:AUDIOCONTROL_F12_DLL_SHA256,$env:AUDIOCONTROL_F12_PACKAGED = $old
    if (Test-Path -LiteralPath $work) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        if ((Split-Path -Parent $resolved) -eq (Join-Path $root 'artifacts') -and
            (Split-Path -Leaf $resolved) -match '^f12-check-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
