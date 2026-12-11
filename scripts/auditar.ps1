<#
.SYNOPSIS
Audita las dependencias directas y transitivas con las fuentes NuGet configuradas.
.OUTPUTS
Código 0 sin vulnerabilidades detectadas, 2 con hallazgos, 3 no concluyente.
Un resultado con hallazgos y cobertura parcial devuelve 2 e indica la limitación.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$tiempo = [Diagnostics.Stopwatch]::StartNew()
$resultado = 3
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $null = Get-Command dotnet -ErrorAction Stop
    $ErrorActionPreference = 'Continue'
    $salida = @(& dotnet list AudioControl.slnx package --vulnerable --include-transitive --format json --output-version 1 2>&1)
    $codigoNuGet = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'

    $lineas = @($salida | ForEach-Object { [string]$_ })
    $lineas | ForEach-Object { Write-Host $_ }
    $texto = $lineas -join [Environment]::NewLine
    $incompleta = $codigoNuGet -ne 0 -or $texto -match '\b(?:NU1900|NU1905)\b'
    $hallazgos = $texto -match '\bNU190[1-4]\b'
    $json = [regex]::Match($texto, '(?ms)^[ \t]*\{.*\}')
    if ($json.Success) {
        try {
            $informe = $json.Value | ConvertFrom-Json
            $proyectos = @($informe.projects | Where-Object { $null -ne $_ -and $_.path })
            if ($informe.version -ne 1 -or $proyectos.Count -eq 0) { $incompleta = $true }
            foreach ($proyecto in $proyectos) {
                foreach ($marco in $proyecto.frameworks) {
                    $paquetes = @($marco.topLevelPackages) + @($marco.transitivePackages)
                    foreach ($paquete in $paquetes) {
                        if ($paquete.vulnerabilities) { $hallazgos = $true }
                    }
                }
            }
        }
        catch { $incompleta = $true }
    }
    else { $incompleta = $true }

    if ($hallazgos) {
        Write-Host 'Auditoría: vulnerabilidades detectadas.'
        $resultado = 2
    }
    if ($incompleta) {
        Write-Host 'Auditoría: cobertura no concluyente. Revisa los avisos o errores anteriores.'
    }
    elseif (!$hallazgos) {
        Write-Host 'Auditoría: sin vulnerabilidades detectadas en los orígenes consultados.'
        $resultado = 0
    }
}
catch {
    Write-Error -ErrorAction Continue $_
    Write-Host 'Auditoría: no concluyente.'
}
finally {
    Pop-Location
    Write-Host ("Tiempo de auditoría: {0:F1} s" -f $tiempo.Elapsed.TotalSeconds)
}
exit $resultado
