[CmdletBinding(DefaultParameterSetName = 'Preparar')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Preparar')]
    [string]$Paquete,
    [Parameter(Mandatory, ParameterSetName = 'Resumen')]
    [Parameter(Mandatory, ParameterSetName = 'Muestrear')]
    [string]$Resultados,
    [Parameter(Mandatory, ParameterSetName = 'Muestrear')]
    [ValidateSet('N1', 'N2', 'N3', 'N4')]
    [string]$Escenario,
    [Parameter(Mandatory, ParameterSetName = 'Muestrear')]
    [int]$Proceso
)

$ErrorActionPreference = 'Stop'
$cases = [ordered]@{
    'A1' = 'Auditoria NuGet y avisos del runtime autonomo'
    'C1' = 'Equipo limpio e instalacion'
    'C2' = 'Acceso, interfaz y superficies experimentales'
    'C3' = 'Audio principal, perfiles, atajos e inicio'
    'C4' = 'Juego A/B, recursos en reposo y conexiones'
    'D1' = 'Enrutamiento por aplicacion 9C (regresion 2C)'
    'D2' = 'Sincronizacion 3G-G'
    'D3' = 'Recuperacion 3G-J'
    'D4' = 'Rendimiento 3G-M'
    'D5' = 'Estabilidad prolongada 3G-N'
    'D6' = 'Microfono 9D y aislamiento experimental 9F (regresion 4A-4D)'
}

# Older worksheets remain tied to their original set of cases.
if ($PSCmdlet.ParameterSetName -eq 'Resumen') {
    $metadata = Join-Path (Get-Item -LiteralPath $Resultados).DirectoryName 'paquete.json'
    $schema = (Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json).Esquema
    if ($null -ne $schema -and $schema -ne 2) { throw 'Esquema de campana desconocido.' }
    if ($null -eq $schema) { $cases.Remove('C4') }
}

if ($PSCmdlet.ParameterSetName -eq 'Muestrear') {
    $worksheet = Get-Item -LiteralPath $Resultados
    if ($worksheet.Name -ne 'resultados.csv' -or
        !(Test-Path -LiteralPath (Join-Path $worksheet.DirectoryName 'paquete.json') -PathType Leaf)) {
        throw 'Usa una hoja de resultados generada por la campana.'
    }
    $metrics = Join-Path $worksheet.DirectoryName "$Escenario.csv"
    if (Test-Path -LiteralPath $metrics) { throw "Ya existe una medicion para $Escenario." }
    $app = Get-Process -Id $Proceso
    try {
        if ($app.ProcessName -ne 'AudioControl.App') { throw 'El proceso debe ser AudioControl.App.' }
        $elapsed = [Diagnostics.Stopwatch]::StartNew()
        $baseline = $app.TotalProcessorTime.TotalMilliseconds
        for ($minute = 0; $minute -le 30; $minute += 5) {
            $remaining = $minute * 60000 - $elapsed.ElapsedMilliseconds
            if ($remaining -gt 0 -and $app.WaitForExit([int]$remaining)) {
                throw 'AudioControl se cerro durante la medicion.'
            }
            $app.Refresh()
            if ($app.HasExited) { throw 'AudioControl se cerro durante la medicion.' }
            [pscustomobject]@{
                Segundos = [math]::Round($elapsed.Elapsed.TotalSeconds, 1)
                CpuMs = [math]::Round($app.TotalProcessorTime.TotalMilliseconds - $baseline)
                MemoriaPrivadaBytes = $app.PrivateMemorySize64
                MemoriaResidenteBytes = $app.WorkingSet64
                Hilos = $app.Threads.Count
                Manejadores = $app.HandleCount
            } | Export-Csv -LiteralPath $metrics -NoTypeInformation -Encoding UTF8 -Append
        }
    }
    finally { $app.Dispose() }
    Write-Host "Medicion completada: $metrics"
    exit 0
}

if ($PSCmdlet.ParameterSetName -eq 'Resumen') {
    $results = @(Import-Csv -LiteralPath $Resultados -Encoding UTF8)
    if ($results.Count -ne $cases.Count) { throw 'Faltan casos o hay casos adicionales.' }
    $states = @('pendiente', 'aprobado', 'fallido', 'bloqueado')
    $seen = @{}
    foreach ($row in $results) {
        if (!$row.Id -or !$cases.Contains($row.Id) -or $seen.ContainsKey($row.Id) -or $row.Estado -notin $states) {
            throw 'El CSV contiene un caso, duplicado o estado incorrecto.'
        }
        if ($row.Estado -ne 'pendiente' -and [string]::IsNullOrWhiteSpace($row.Evidencia)) {
            throw "Falta evidencia para $($row.Id)."
        }
        $seen.Add($row.Id, $true)
    }
    foreach ($state in $states) {
        $matching = @($results | Where-Object Estado -eq $state)
        if ($matching.Count) { Write-Host "$state ($($matching.Count)): $($matching.Id -join ', ')" }
    }
    if (@($results | Where-Object Estado -ne 'aprobado').Count) { exit 1 }
    exit 0
}

$zip = Get-Item -LiteralPath $Paquete
if ($zip.PSIsContainer -or $zip.Name -notmatch '^AudioControl-[0-9A-Za-z.-]+-win-x64\.zip$') {
    throw 'Indica el ZIP win-x64 generado para la entrega.'
}
$zipHash = (Get-FileHash -LiteralPath $zip.FullName).Hash
$sidecar = (Get-Content -LiteralPath ($zip.FullName + '.sha256') -Raw).Trim()
if ($sidecar -ne "$zipHash  $($zip.Name)") { throw 'El ZIP no coincide con su SHA-256.' }

Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    $entries = @{}
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName
        if ($name -notmatch '^[A-Za-z0-9_.-]+(?:/[A-Za-z0-9_.-]+)*$' -or
            ($name -split '/') -contains '.' -or ($name -split '/') -contains '..' -or $entries.ContainsKey($name)) {
            throw "Ruta o entrada duplicada en el ZIP: $name"
        }
        $entries.Add($name, $entry)
    }
    if (!$entries.ContainsKey('MANIFEST.sha256') -or !$entries.ContainsKey('app/AudioControl.App.exe')) {
        throw 'Falta el manifiesto o el ejecutable.'
    }
    $manifest = $entries['MANIFEST.sha256']
    if ($manifest.Length -gt 262144) { throw 'El manifiesto supera el limite previsto.' }
    $reader = [IO.StreamReader]::new($manifest.Open())
    try { $lines = $reader.ReadToEnd() -split '\r?\n' }
    finally { $reader.Dispose() }
    $entries.Remove('MANIFEST.sha256')
    foreach ($line in $lines) {
        if (!$line) { continue }
        if ($line -notmatch '^([0-9A-Fa-f]{64})  (.+)$') { throw 'Manifiesto SHA-256 incorrecto.' }
        $digest = $Matches[1]
        $name = $Matches[2]
        if (!$entries.ContainsKey($name)) { throw "Entrada ausente o duplicada en el manifiesto: $name" }
        $stream = $entries[$name].Open()
        try {
            if ((Get-FileHash -InputStream $stream).Hash -ne $digest) { throw "SHA-256 incorrecto: $name" }
        }
        finally { $stream.Dispose() }
        $entries.Remove($name)
    }
    if ($entries.Count) { throw 'El ZIP contiene archivos fuera del manifiesto.' }
}
finally { $archive.Dispose() }

$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root "artifacts/validation/$($zip.BaseName)"
$evidence = Join-Path $output 'paquete.json'
$worksheet = Join-Path $output 'resultados.csv'
if (Test-Path -LiteralPath $output) {
    $existing = Get-Content -LiteralPath $evidence -Raw | ConvertFrom-Json
    if ($existing.Sha256 -ne $zipHash) { throw 'La hoja existente corresponde a otro ZIP. Usa una nueva etiqueta candidata.' }
    if (!(Test-Path -LiteralPath $worksheet -PathType Leaf)) { throw 'Falta la hoja de resultados existente.' }
}
else {
    $null = [IO.Directory]::CreateDirectory($output)
    [ordered]@{ Esquema = 2; Paquete = $zip.Name; Sha256 = $zipHash; Integridad = 'verificada' } |
        ConvertTo-Json | Set-Content -LiteralPath $evidence -Encoding UTF8
    $rows = foreach ($case in $cases.GetEnumerator()) {
        [pscustomobject]@{ Id = $case.Key; Caso = $case.Value; Estado = 'pendiente'; Evidencia = '' }
    }
    $rows | Export-Csv -LiteralPath $worksheet -NoTypeInformation -Encoding UTF8
}
Write-Host "Integridad verificada. Hoja de resultados: $worksheet"
