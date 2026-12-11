<#
.SYNOPSIS
Restaura, compila y ejecuta las pruebas desde la raíz de AudioControl.
.PARAMETER Filtro
Expresión de dotnet test. Si se omite, se ejecuta la suite completa.
#>
[CmdletBinding()]
param([string]$Filtro)

$ErrorActionPreference = 'Stop'
$tiempo = [Diagnostics.Stopwatch]::StartNew()
$pasos = @(
    @{ Nombre = 'Restauración bloqueada'; Argumentos = @('restore', 'AudioControl.slnx', '--locked-mode', '--packages', './artifacts/nuget') }
    @{ Nombre = 'Compilación Release'; Argumentos = @('build', 'AudioControl.slnx', '-c', 'Release', '--no-restore') }
    @{ Nombre = 'Pruebas'; Argumentos = @('test', 'AudioControl.slnx', '-c', 'Release', '--no-build', '--no-restore') }
)
if ($Filtro) { $pasos[2].Argumentos += @('--filter', $Filtro) }

$resultados = @()
$codigo = 0
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    foreach ($paso in $pasos) {
        $argumentos = $paso.Argumentos
        $medida = [Diagnostics.Stopwatch]::StartNew()
        Write-Host "`n$($paso.Nombre)"
        & dotnet @argumentos
        $codigo = $LASTEXITCODE
        $resultados += '{0}: código {1}, {2:F1} s' -f $paso.Nombre, $codigo, $medida.Elapsed.TotalSeconds
        if ($codigo -ne 0) { break }
    }
}
catch {
    Write-Error -ErrorAction Continue $_
    $codigo = 1
}
finally {
    Pop-Location
    Write-Host ("Validación en {0:F1} s" -f $tiempo.Elapsed.TotalSeconds)
    $resultados | ForEach-Object { Write-Host $_ }
}
exit $codigo
