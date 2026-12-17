# Local validation only. Uses the existing locked restore and native artifacts.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$old = $env:AUDIOCONTROL_F13_REALTIME
Push-Location $root
try {
    $dir = 'artifacts/f13-native/isolated'
    $base = 'artifacts/deepfilternet'
    function Copy-VerifiedEchoInput($source, $destination, $expected) {
        if ((Get-FileHash -LiteralPath $source).Hash -ne $expected) { throw "SHA256: $source" }
        Copy-Item -LiteralPath $source -Destination $destination
        if ((Get-FileHash -LiteralPath $destination).Hash -ne $expected) { throw "SHA256: $destination" }
    }
    dotnet build AudioControl.slnx -c Release --no-restore -v:q
    if ($LASTEXITCODE) { throw 'Release' }
    dotnet publish AudioControl.App -c Release -r win-x64 --no-restore -p:PublicDistribution=true `
        -p:ValidationDistribution=true -p:SelfContained=true -o $dir -v:q
    if ($LASTEXITCODE) { throw 'Publicacion local' }
    $config = Get-Content "$dir/AudioControl.App.runtimeconfig.json" -Raw | ConvertFrom-Json
    if (!$config.runtimeOptions.includedFrameworks) { throw 'Se requiere la edicion autocontenida.' }
    $null = [IO.Directory]::CreateDirectory("$root/$dir/F12")
    $null = [IO.Directory]::CreateDirectory("$root/$dir/F13")
    Copy-VerifiedEchoInput 'artifacts/f13-md/ac_aec3.dll' "$dir/F13/ac_aec3.dll" '9D84CB34868004C19B5579A4007EBFC3540A6117A93A1293051AF5C4DC2C087F'
    Copy-VerifiedEchoInput "$base/minimal-target/x86_64-pc-windows-msvc/release/df.dll" "$dir/F12/df.dll" 'FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66'
    Copy-VerifiedEchoInput "$base/source/models/DeepFilterNet3_onnx.tar.gz" "$dir/F12/DeepFilterNet3_onnx.tar.gz" 'C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616'
    $env:AUDIOCONTROL_F13_REALTIME = '1'
    $result = & dotnet test AudioControl.Tests -c Release --no-build --no-restore `
        --filter FullyQualifiedName~F13Realtime --logger 'console;verbosity=detailed'
    $result
    if ($LASTEXITCODE -or !($result -match 'Realtime p99=')) { throw 'Fallo F13' }
}
finally {
    $env:AUDIOCONTROL_F13_REALTIME = $old
    Pop-Location
}
