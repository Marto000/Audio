[CmdletBinding(DefaultParameterSetName = 'Preparar')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Preparar')]
    [string]$Paquete,
    [Parameter(Mandatory, ParameterSetName = 'Resumen')]
    [Parameter(Mandatory, ParameterSetName = 'Muestrear')]
    [string]$Resultados,
    [Parameter(ParameterSetName = 'Resumen')]
    [switch]$Juego,
    [Parameter(Mandatory, ParameterSetName = 'Muestrear')]
    [ValidateSet('C4', 'N1', 'N2', 'N3', 'N4')]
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
    'D7' = 'Escucha comparativa y latencia acustica del microfono procesado'
    'D8' = 'Par virtual 9E opcional, solo ensayo sintetico autorizado'
}

# Older worksheets remain tied to their original set of cases.
if ($PSCmdlet.ParameterSetName -eq 'Resumen') {
    $metadata = Join-Path (Get-Item -LiteralPath $Resultados).DirectoryName 'paquete.json'
    $schema = (Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json).Esquema
    if ($null -ne $schema -and $schema -notin 2,3) { throw 'Esquema de campana desconocido.' }
    if ($schema -ne 3) { $cases.Remove('D7'); $cases.Remove('D8') }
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
        $minutes = if ($Escenario -eq 'C4') { 0..10 } else { 0,5,10,15,20,25,30 }
        $lastTime = 0
        $lastCpu = 0
        foreach ($minute in $minutes) {
            $remaining = $minute * 60000 - $elapsed.ElapsedMilliseconds
            if ($remaining -gt 0 -and $app.WaitForExit([int]$remaining)) {
                throw 'AudioControl se cerro durante la medicion.'
            }
            $app.Refresh()
            if ($app.HasExited) { throw 'AudioControl se cerro durante la medicion.' }
            $time = $elapsed.Elapsed.TotalMilliseconds
            $cpu = $app.TotalProcessorTime.TotalMilliseconds - $baseline
            $cpuShare = if ($minute -gt 0) {
                [math]::Round(100 * ($cpu - $lastCpu) / ($time - $lastTime) / [Environment]::ProcessorCount, 4)
            }
            $lastTime = $time
            $lastCpu = $cpu
            $sockets = if ($Escenario -eq 'C4') {
                $rows = @(& "$env:SystemRoot\System32\netstat.exe" -ano |
                    Where-Object { $_ -match '^\s*(TCP|UDP)\s+.+\s+\d+\s*$' })
                if ($LASTEXITCODE -eq 0 -and $rows.Count) { @($rows -match "\s+$Proceso\s*$").Count }
                else { 'ND' }
            }
            [pscustomobject]@{
                Segundos = [math]::Round($time / 1000, 1)
                CpuMs = [math]::Round($cpu)
                CpuPorcentajeIntervalo = $cpuShare
                ExtremosTcpUdp = $sockets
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
    $states = @('superada', 'fallida', 'pendiente', 'bloqueada', 'no aplicable')
    $legacy = @{ aprobado = 'superada'; fallido = 'fallida'; bloqueado = 'bloqueada' }
    $seen = @{}
    foreach ($row in $results) {
        if ($row.Estado -and $legacy.ContainsKey($row.Estado)) { $row.Estado = $legacy[$row.Estado] }
        if ($row.Estado -eq 'no aplicable' -and $row.Id -ne 'D8') {
            throw 'Solo el anexo opcional D8 admite no aplicable. Indica el motivo.'
        }
        if (!$row.Id -or !$cases.Contains($row.Id) -or $seen.ContainsKey($row.Id) -or $row.Estado -notin $states) {
            throw 'El CSV contiene un caso, duplicado o estado incorrecto.'
        }
        if ($row.Estado -ne 'pendiente' -and [string]::IsNullOrWhiteSpace($row.Evidencia)) {
            throw "Falta evidencia para $($row.Id)."
        }
        $seen.Add($row.Id, $true)
    }
    if ($Juego) {
        & (Join-Path $PSScriptRoot 'comparar-juego.ps1') -Archivo (Join-Path (Split-Path -Parent $metadata) 'juego.csv')
        return
    }
    foreach ($state in $states) {
        $matching = @($results | Where-Object Estado -eq $state)
        if ($matching.Count) { Write-Host "$state ($($matching.Count)): $($matching.Id -join ', ')" }
    }
    $open = @($results | Where-Object { $_.Estado -notin 'superada','no aplicable' })
    Write-Host ('Abiertos de candidata: {0}. Experimentales: {1}.' -f
        @($open | Where-Object Id -NotLike 'D*').Count, @($open | Where-Object Id -Like 'D*').Count)
    if ($open.Count) { exit 1 }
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
    [ordered]@{ Esquema = 3; Paquete = $zip.Name; Sha256 = $zipHash; Integridad = 'verificada' } |
        ConvertTo-Json | Set-Content -LiteralPath $evidence -Encoding UTF8
    $rows = foreach ($case in $cases.GetEnumerator()) {
        [pscustomobject]@{ Id = $case.Key; Caso = $case.Value; Estado = 'pendiente'; Evidencia = '' }
    }
    $rows | Export-Csv -LiteralPath $worksheet -NoTypeInformation -Encoding UTF8
}
Write-Host "Integridad verificada. Hoja de resultados: $worksheet"
