# Analisis local de datos del benchmark. No inicia juegos ni marca C4.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Archivo)

$ErrorActionPreference = 'Stop'
if (!(Test-Path -LiteralPath $Archivo)) {
    $rows = foreach ($i in 1..5) {
        [pscustomobject]@{
            Pareja=$i; Orden=if ($i % 2) { 'AB' } else { 'BA' }
            Escena=''; Segundos=''
            FPS_A=''; Bajo1_A=''; P95ms_A=''; P99ms_A=''
            FPS_B=''; Bajo1_B=''; P95ms_B=''; P99ms_B=''
        }
    }
    $rows | Export-Csv -LiteralPath $Archivo -Delimiter ';' -Encoding UTF8 -NoTypeInformation -NoClobber
    Write-Host "Plantilla pendiente de mediciones: $Archivo"
    return
}

function Get-Median([double[]]$Values) {
    $ordered = @($Values | Sort-Object)
    $middle = [int][math]::Floor($ordered.Count / 2)
    if ($ordered.Count % 2) { return $ordered[$middle] }
    return ($ordered[$middle - 1] + $ordered[$middle]) / 2
}

$rows = @(Import-Csv -LiteralPath $Archivo -Delimiter ';' -Encoding UTF8)
if ($rows.Count -lt 5) { throw 'Se necesitan al menos cinco parejas.' }
$metrics = 'FPS','Bajo1','P95ms','P99ms'
$loss = for ($i = 0; $i -lt $rows.Count; $i++) {
    $row = $rows[$i]
    $order = if ($i % 2) { 'BA' } else { 'AB' }
    if ($row.Pareja -ne [string]($i+1) -or $row.Orden -ne $order) {
        throw 'Usa parejas consecutivas y alterna AB y BA.'
    }
    if ([string]::IsNullOrWhiteSpace($row.Escena) -or $row.Escena -ne $rows[0].Escena -or
        $row.Segundos -notmatch '^\d{1,6}$' -or [int]$row.Segundos -lt 90 -or $row.Segundos -ne $rows[0].Segundos) {
        throw 'Usa una misma escena y duracion de 90 segundos o mas.'
    }
    foreach ($side in 'A','B') {
        foreach ($metric in $metrics) {
            $field = $metric + '_' + $side
            if ($row.$field -notmatch '^\d{1,7}([.,]\d{1,8})?$' -or [double]($row.$field.Replace(',','.')) -le 0) {
                throw "Dato ausente o invalido en $field, pareja $($row.Pareja)."
            }
            $row.$field = [double]($row.$field.Replace(',','.'))
        }
        if ($row.("P99ms_$side") -lt $row.("P95ms_$side")) { throw 'P99 debe ser mayor o igual que P95.' }
    }
    100 * ($row.FPS_A - $row.FPS_B) / $row.FPS_A
}
foreach ($metric in $metrics) {
    $a = Get-Median $rows.($metric + '_A')
    $b = Get-Median $rows.($metric + '_B')
    Write-Host ('Mediana {0}: A={1:F3} B={2:F3}' -f $metric,$a,$b)
}
$control = $rows.FPS_A | Measure-Object -Minimum -Maximum
$noise = 100 * ($control.Maximum - $control.Minimum) / (Get-Median $rows.FPS_A)
$median = Get-Median $loss
$range = $loss | Measure-Object -Minimum -Maximum
Write-Host ('Perdida FPS mediana={0:F3}% rango=[{1:F3},{2:F3}]% dispersion A={3:F3}%' -f $median,$range.Minimum,$range.Maximum,$noise)
if ($noise -ge 1 -or [math]::Abs($median) -le $noise) { Write-Warning 'No concluyente. Ampliar la muestra.' }
elseif ($median -ge 1) { Write-Warning 'Se alcanza o supera el 1% de perdida. Investigar.' }
else { Write-Host 'Perdida mediana inferior al 1%. Revisar tiempos de cuadro, tirones y audio.' }
