# External validation only. LibriSpeech test-clean, Panayotov et al., CC BY 4.0.
# https://www.openslr.org/12/  https://creativecommons.org/licenses/by/4.0/
# Only new recordings require an existing ffmpeg.exe. No installation or upload.
[CmdletBinding(DefaultParameterSetName='Measure')]
param(
    [Parameter(ParameterSetName='Logs')][Parameter(ParameterSetName='Auto')][switch]$Automatico,
    [Parameter(Mandatory,ParameterSetName='Auto')][switch]$MedirAutomatico,
    [Parameter(Mandatory,ParameterSetName='Logs')][switch]$SoloResultados,
    [Parameter(Mandatory,ParameterSetName='Measure')][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$Sha256,
    [Parameter(ParameterSetName='Measure')][switch]$ConRed
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/deepfilternet/librispeech'
$speakers = '1089','121','1221'

function Compare-SpeechLogs {
    $recordings = @{}
    $binary = $null
    $rows = foreach ($speaker in $speakers) {
        $log = Get-Content -LiteralPath "$work/$speaker.log"
        $results = $log
        $mode = 'Adaptive'
        if ($Automatico) {
            $mode = 'Automatic'
            $results = Get-Content -LiteralPath "$root/artifacts/f12-auto-$speaker.log"
            if (@($results -match '^\s*(Correctas|Passed)\s+.*\.F12ContinuousBenchmark\s+\[').Count -ne 1 -or
                @($results -match '^\s*First200ms projection=').Count -ne 2 -or ($results -match '\[FAIL\]')) {
                throw "Ensayo automatico incompleto para $speaker."
            }
        }
        $header = @($log -match '^speaker=')
        if ($header.Count) {
            if ($header.Count -ne 1 -or $header[0] -notmatch "^speaker=$speaker dllSHA256=([0-9a-f]{64}) wavSHA256=([0-9a-f]{64})$") {
                throw "Cabecera invalida para $speaker."
            }
            if (($binary -and $binary -ne $Matches[1]) -or $recordings.ContainsKey($Matches[2])) {
                throw 'DLL diferentes o grabacion duplicada.'
            }
            $binary = $Matches[1]
            $recordings[$Matches[2]] = $true
        }
        $passed = @($log -match '^\s*(Correctas|Passed)\s+.*\.F12ContinuousBenchmark\s+\[')
        if ($passed.Count -ne 2 -or @($log -match '^\s*First200ms projection=').Count -ne 2 -or
            ($log -match '\[FAIL\]')) { throw "Ensayo incompleto para $speaker." }
        foreach ($snr in 5,15) {
            $case = "$speaker / $snr dB"
            $baseline = @($log -match "^\s*Isolation source=PCM-$($snr)dB ")
            $adaptive = @($results -match "^\s*$mode source=PCM-$($snr)dB ")
            if ($baseline.Count -ne 1 -or $adaptive.Count -ne 1 -or
                $baseline[0] -notmatch ' improvement=(-?\d+\.\d+)dB ') {
                throw "Comparacion ausente o duplicada en $case."
            }
            $isolation = [decimal]$Matches[1]
            if ($adaptive[0] -notmatch ' lag=(\d+) shift=1440 .* improvement=(-?\d+\.\d+)dB projection=(\d+\.\d+)\s*% .* p99=(\d+\.\d+)ms ') {
                throw "Metricas invalidas en $case."
            }
            $lag = [int]$Matches[1]
            $gain = [decimal]$Matches[2]
            $projection = [decimal]$Matches[3]
            $p99 = [decimal]$Matches[4]
            if ($Automatico) {
                $selection = @($results -match "^\s*Automatic PCM-$($snr)dB neural=")
                if ($selection.Count -ne 1 -or $selection[0] -notmatch 'neural=(\d+)/(\d+)' -or
                    [int]$Matches[2] -le 0 -or [int]$Matches[1] -gt [int]$Matches[2]) { throw "Seleccion invalida en $case." }
                $fraction = [int]$Matches[1] / [double]$Matches[2]
                if (($snr -eq 15 -and $fraction -ge 0.5) -or ($snr -eq 5 -and $fraction -le 0.5)) {
                    throw "Seleccion inesperada en $case."
                }
            }
            [pscustomobject]@{
                Voz = $speaker
                SNR = $snr
                F12dB = $gain
                AislamientodB = $isolation
                DiferenciadB = $gain - $isolation
                VozPct = $projection
                P99ms = $p99
                Minimos = ($gain -gt 0 -and $projection -ge 90 -and $p99 -lt 10 -and [Math]::Abs($lag - 1440) -le 8)
            }
        }
    }
    if (!$binary) { Write-Warning 'Registros historicos sin hashes de DLL y WAV. Solo se evaluan las metricas.' }
    elseif ($recordings.Count -ne $speakers.Count) { throw 'Faltan cabeceras en parte de la serie.' }
    $rows | Format-Table -AutoSize
    $failed = @($rows | Where-Object { !$_.Minimos -or $_.DiferenciadB -le 0 })
    if ($failed.Count) { throw "F12 pendiente en $($failed.Count) de $($rows.Count) casos. Revisar minimos y diferencia frente al aislamiento." }
}

if ($MedirAutomatico) {
    $Automatico = $true
    $old = $env:AUDIOCONTROL_F12_PCM,$env:AUDIOCONTROL_F12_MINIMAL,$env:AUDIOCONTROL_F12_AUTO,$env:AUDIOCONTROL_F12_DLL_SHA256
    try {
        $env:AUDIOCONTROL_F12_MINIMAL = '1'
        $env:AUDIOCONTROL_F12_AUTO = '1'
        $env:AUDIOCONTROL_F12_DLL_SHA256 = 'FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66'
        foreach ($speaker in $speakers) {
            $env:AUDIOCONTROL_F12_PCM = (Resolve-Path "$work/$speaker.wav").Path
            dotnet test "$root/AudioControl.Tests" -c Release --no-build --no-restore --filter FullyQualifiedName~F12ContinuousBenchmark --logger 'console;verbosity=detailed' > "$root/artifacts/f12-auto-$speaker.log"
            if ($LASTEXITCODE) { throw "Error de inferencia con $speaker." }
        }
    }
    finally {
        $env:AUDIOCONTROL_F12_PCM,$env:AUDIOCONTROL_F12_MINIMAL,$env:AUDIOCONTROL_F12_AUTO,$env:AUDIOCONTROL_F12_DLL_SHA256 = $old
    }
}
if ($SoloResultados -or $MedirAutomatico) {
    Compare-SpeechLogs
    return
}
$archive = Join-Path $work 'test-clean.tar.gz'
$ffmpeg = (Get-Command ffmpeg.exe -CommandType Application).Source
$null = [IO.Directory]::CreateDirectory($work)
if (!(Test-Path -LiteralPath $archive)) {
    if (!$ConRed) { throw "Falta $archive. Para descargar desde OpenSLR usa -ConRed." }
    Invoke-WebRequest -UseBasicParsing -Uri 'https://www.openslr.org/resources/12/test-clean.tar.gz' -OutFile $archive
}
# Published transfer checksum from https://www.openslr.org/resources/12/md5sum.txt
if ((Get-FileHash -LiteralPath $archive -Algorithm MD5).Hash -ne '32fa31d27d2e1cad72775fee3f4849a9') {
    throw 'Archivo test-clean incompleto o distinto del publicado.'
}
$failures = @()
foreach ($speaker in $speakers) {
    $wav = Join-Path $work "$speaker.wav"
    $folder = Join-Path $work "LibriSpeech/test-clean/$speaker"
    tar.exe -xzf $archive -C $work "LibriSpeech/test-clean/$speaker/"
    if ($LASTEXITCODE) { throw "Error al extraer $speaker." }
    $files = @(Get-ChildItem -LiteralPath $folder -Recurse -Filter '*.flac' -File | Sort-Object FullName)
    if (!$files.Count) { throw "Faltan muestras de $speaker." }
    $list = Join-Path $folder 'concat.txt'
    $lines = foreach ($file in $files) {
        $relative = $file.FullName.Substring($folder.Length + 1).Replace('\','/')
        if ($relative -notmatch '^\d+/\d+-\d+-\d+\.flac$') { throw 'Nombre inesperado.' }
        "file '$relative'"
    }
    [IO.File]::WriteAllLines($list,[string[]]$lines,[Text.Encoding]::ASCII)
    & $ffmpeg -v error -nostdin -y -f concat -safe 1 -i $list -t 40 -ar 48000 -ac 1 -c:a pcm_s16le $wav
    if ($LASTEXITCODE) { throw "Error al convertir $speaker." }
    $wavHash = (Get-FileHash -LiteralPath $wav).Hash
    try {
        & {
            "speaker=$speaker dllSHA256=$Sha256 wavSHA256=$wavHash"
            & "$PSScriptRoot/probar-deepfilter.ps1" -Voz $wav -Minima -Sha256 $Sha256
        } |
            Tee-Object -FilePath "$work/$speaker.log"
    }
    catch {
        $failures += $speaker
        Write-Warning $_
    }
}
if ($failures.Count) { throw "Revisar resultados: $($failures -join ', ')" }
Compare-SpeechLogs
