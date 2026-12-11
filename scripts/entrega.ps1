<#
.SYNOPSIS
Comprueba una entrega local contra el parche autorizado.
.PARAMETER Preparar
Prepara exclusivamente los archivos del parche tras verificar su contenido.
.PARAMETER Commit
Prepara y crea el commit local. El mensaje debe estar en español.
.PARAMETER Publicar
Envía la entrega ya confirmada a la rama actual del remoto indicado.
#>
[CmdletBinding()]
param(
    [string]$HeadEsperado = '9cd03558e0fb5a22d275ee832344bcb4b88d13bb',
    [string]$Parche = 'artifacts/phase-4a-4d.patch',
    [switch]$Preparar,
    [switch]$Commit,
    [switch]$Publicar,
    [string]$Mensaje = 'feat: Incorporar el motor de procesamiento de micrófono y automatizar el desarrollo',
    [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9._/-]*$')]
    [string]$Remoto = 'origin'
)

$ErrorActionPreference = 'Stop'
$tiempo = [Diagnostics.Stopwatch]::StartNew()

function Invoke-Git {
    & git --no-optional-locks --literal-pathspecs -c core.quotepath=false @args
    if ($LASTEXITCODE -ne 0) {
        throw "Git terminó con código $LASTEXITCODE al ejecutar $($args[0])."
    }
}

function Get-PadreEnLinea {
    param([string]$Revision)
    $historial = Invoke-Git rev-list --parents -n 1 $Revision
    $partes = $historial -split ' '
    if ($partes.Length -eq 2) { return $partes[1] }
    return ''
}

$estado = 0
$temporal = $null
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if ($env:GIT_INDEX_FILE -or $env:GIT_OBJECT_DIRECTORY -or $env:GIT_ALTERNATE_OBJECT_DIRECTORIES) {
        throw 'Ejecuta el script desde una sesión sin rutas alternativas de índice u objetos de Git.'
    }
    if ($Commit -and ($Mensaje -notmatch '\S' -or $Mensaje -match '[\r\n]')) {
        throw 'Indica un mensaje de commit en español de una sola línea.'
    }

    $base = Invoke-Git rev-parse --verify --end-of-options "$HeadEsperado^{commit}"
    $head = Invoke-Git rev-parse --verify HEAD
    $entregaConfirmada = $head -ne $base
    if ($entregaConfirmada -and (!$Publicar -or $Commit -or $Preparar -or (Get-PadreEnLinea $head) -ne $base)) {
        throw "HEAD inesperado. Se esperaba $base."
    }
    if ($Publicar -and !$entregaConfirmada -and !$Commit) {
        throw 'Para publicar, confirma primero la entrega o indica ambos permisos explícitos: -Commit -Publicar.'
    }
    if ($Commit -or $Publicar) { $rama = Invoke-Git symbolic-ref --quiet HEAD }
    if ($Publicar) { $null = Invoke-Git remote get-url -- $Remoto }

    $parcheCompleto = (Resolve-Path -LiteralPath $Parche).Path
    if (!(Test-Path -LiteralPath $parcheCompleto -PathType Leaf)) { throw 'El parche autorizado no es un archivo.' }
    $objetos = (Resolve-Path -LiteralPath (Invoke-Git rev-parse --git-path objects)).Path
    $indicePrincipal = (Resolve-Path -LiteralPath (Invoke-Git rev-parse --git-path index)).Path
    $raizTemporal = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\', '/')
    $temporal = Join-Path $raizTemporal ('AudioControl-entrega-' + [guid]::NewGuid().ToString('N'))
    $objetosTemporales = Join-Path $temporal 'objects'
    $null = New-Item -Path $objetosTemporales -ItemType Directory

    try {
        $env:GIT_OBJECT_DIRECTORY = $objetosTemporales
        $env:GIT_ALTERNATE_OBJECT_DIRECTORIES = $objetos
        $env:GIT_INDEX_FILE = Join-Path $temporal 'parche.index'
        Invoke-Git read-tree $base
        Invoke-Git apply --cached --check --whitespace=error -- $parcheCompleto
        Invoke-Git apply --cached --whitespace=error -- $parcheCompleto
        Invoke-Git diff --cached --check $base
        $arbolAutorizado = Invoke-Git write-tree
        $archivos = @(Invoke-Git diff --cached --name-only --no-renames $base --)
        if ($archivos.Count -eq 0) { throw 'El parche no contiene cambios.' }

        $env:GIT_INDEX_FILE = Join-Path $temporal 'principal.index'
        Copy-Item -LiteralPath $indicePrincipal -Destination $env:GIT_INDEX_FILE
        $indiceAntes = Invoke-Git write-tree
        $preparados = @(Invoke-Git diff --cached --name-only --no-renames $head --)
        $distintos = @(Invoke-Git diff --cached --name-only --no-renames $arbolAutorizado --)
        $ajenosPreparados = @($preparados | Where-Object { $_ -cnotin $archivos -or $_ -cin $distintos })
        if ($ajenosPreparados.Count -gt 0) { throw "El índice contiene contenido ajeno al parche: $($ajenosPreparados -join ', ')." }

        $modificados = @(Invoke-Git diff --name-only --no-renames $head --)
        $nuevos = @(Invoke-Git ls-files --others --exclude-standard)
        $ajenos = @(($modificados + $nuevos) | Where-Object { $_ -cnotin $archivos -or $entregaConfirmada })
        if ($ajenos.Count -gt 0) { throw "Hay cambios que no pertenecen a la entrega: $($ajenos -join ', ')." }
        Invoke-Git diff --check $head

        $env:GIT_INDEX_FILE = Join-Path $temporal 'trabajo.index'
        Invoke-Git read-tree $base
        Invoke-Git add -A -- @archivos
        if ((Invoke-Git write-tree) -ne $arbolAutorizado) {
            throw 'El contenido del árbol de trabajo no coincide con el parche autorizado.'
        }
        if ($entregaConfirmada -and (Invoke-Git rev-parse "$head^{tree}") -ne $arbolAutorizado) {
            throw 'El commit local no coincide con el parche autorizado.'
        }
        if ($Preparar -or $Commit) {
            $env:GIT_INDEX_FILE = Join-Path $temporal 'parche.index'
            $parcheIndice = Join-Path $temporal 'indice.patch'
            Invoke-Git diff --cached --binary --full-index --no-ext-diff "--output=$parcheIndice" $indiceAntes --
        }
    }
    finally {
        Remove-Item -LiteralPath Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath Env:GIT_OBJECT_DIRECTORY -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath Env:GIT_ALTERNATE_OBJECT_DIRECTORIES -ErrorAction SilentlyContinue
    }

    Write-Host ("Entrega verificada sobre {0}. Archivos: {1}." -f $base, $archivos.Count)
    $archivos | ForEach-Object { Write-Host "  $_" }

    if ($Preparar -or $Commit) {
        if ((Invoke-Git rev-parse HEAD) -ne $base) { throw 'HEAD cambió durante la comprobación.' }
        if ((Invoke-Git write-tree) -ne $indiceAntes) { throw 'El índice cambió durante la comprobación.' }
        if ((Get-Item -LiteralPath $parcheIndice).Length -gt 0) {
            Invoke-Git apply --cached --check --whitespace=error -- $parcheIndice
            Invoke-Git apply --cached --whitespace=error -- $parcheIndice
        }
        if ((Invoke-Git write-tree) -ne $arbolAutorizado) { throw 'El índice preparado difiere del parche autorizado.' }
        Invoke-Git diff --cached --check $base
        Write-Host 'Índice preparado con los archivos de la entrega.'
    }

    if ($Commit) {
        Invoke-Git commit -m $Mensaje --
        $head = Invoke-Git rev-parse HEAD
    }
    if ($Commit -or $Publicar) {
        if ((Get-PadreEnLinea $head) -ne $base -or (Invoke-Git rev-parse "$head^{tree}") -ne $arbolAutorizado) {
            throw 'La revisión local no coincide con el parche autorizado.'
        }
    }
    if ($Publicar) {
        Invoke-Git -c push.followTags=false push --no-follow-tags --recurse-submodules=no -- $Remoto "$($head):$rama"
    }
}
catch {
    Write-Error -ErrorAction Continue $_
    $estado = 1
}
finally {
    if ($temporal -and (Test-Path -LiteralPath $temporal)) {
        $rutaResuelta = (Resolve-Path -LiteralPath $temporal).Path
        if ((Split-Path -Parent $rutaResuelta) -ne $raizTemporal -or
            (Split-Path -Leaf $rutaResuelta) -notmatch '^AudioControl-entrega-[0-9a-f]{32}$') {
            throw 'Ruta temporal inesperada.'
        }
        Remove-Item -LiteralPath $rutaResuelta -Recurse -Force
    }
    Pop-Location
    Write-Host ("Tiempo de entrega: {0:F1} s" -f $tiempo.Elapsed.TotalSeconds)
}
exit $estado
