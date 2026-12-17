[CmdletBinding()]
param(
    [switch]$ProbarInstalacion,
    [switch]$ValidacionExperimental,
    [switch]$F12,
    [switch]$F13,
    [ValidatePattern('^rc\.[1-9][0-9]*[A-Z]?(\.[1-9][0-9]*)?$')]
    [string]$Candidata,
    [ValidatePattern('^[0-9]+[a-z]$')]
    [string]$Bloque
)

$ErrorActionPreference = 'Stop'
if ($F12 -and !$ValidacionExperimental) { throw 'F12 requiere validacion experimental.' }
if ($F13 -and !$ValidacionExperimental) { throw 'F13 requiere validacion experimental.' }
if ($Candidata -and $Bloque) { throw 'Usa una etiqueta de bloque o una candidata.' }

function Invoke-PackageApplication([string]$Executable, [string]$Arguments) {
    $process = [Diagnostics.Process]::new()
    $process.StartInfo.FileName = $Executable
    $process.StartInfo.Arguments = $Arguments
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.RedirectStandardOutput = $true
    try {
        $null = $process.Start()
        $output = $process.StandardOutput.ReadToEndAsync()
        if (!$process.WaitForExit(15000)) {
            $process.Kill()
            $null = $process.WaitForExit(5000)
            throw "El ejecutable no termino la comprobacion: $Arguments"
        }
        if ($process.ExitCode -ne 0) {
            throw "El ejecutable devolvio $($process.ExitCode) durante la comprobacion: $Arguments"
        }
        return $output.GetAwaiter().GetResult().Trim()
    }
    finally { $process.Dispose() }
}

$root = (Get-Item -LiteralPath (Split-Path -Parent $PSScriptRoot)).FullName
Push-Location -LiteralPath $root
try {
    [xml]$settings = Get-Content -LiteralPath 'Directory.Build.props' -Raw
    $version = $settings.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
    $runtime = $settings.SelectSingleNode('/Project/PropertyGroup/AudioControlRuntimeVersion').InnerText
    $sdk = (Get-Content -LiteralPath 'global.json' -Raw | ConvertFrom-Json).sdk.version
    $sdkLine = dotnet --list-sdks | Where-Object { $_ -match "^$([regex]::Escape($sdk)) \[.+\]$" }
    if ($LASTEXITCODE -ne 0 -or !$sdkLine -or $sdkLine -notmatch '\[(.+)\]$') {
        throw "Se requiere el SDK .NET $sdk."
    }
    $sdkNotices = Join-Path (Split-Path -Parent $Matches[1]) 'ThirdPartyNotices.txt'

    $project = 'AudioControl.App/AudioControl.App.csproj'
    $properties = @('-p:PublicDistribution=true', '-p:SelfContained=true')
    $flavor = 'public'
    $productVersion = if ($Candidata) { "$version-$Candidata" } else { $version }
    $properties += "-p:InformationalVersion=$productVersion"
    if ($ValidacionExperimental) {
        $flavor = 'validation'
        $properties += '-p:ValidationDistribution=true'
        $helper = 'AudioControl.RoutingProbe/AudioControl.RoutingProbe.csproj'
        & dotnet restore $helper -r win-x64 --locked-mode @properties
        if ($LASTEXITCODE -ne 0) { throw 'Fallo en la restauracion bloqueada del auxiliar.' }
    }
    & dotnet restore $project -r win-x64 --locked-mode @properties
    if ($LASTEXITCODE -ne 0) { throw 'Fallo en la restauracion bloqueada.' }

    $assets = Get-Content -LiteralPath "AudioControl.App/obj/$flavor/project.assets.json" -Raw | ConvertFrom-Json
    $hashes = Get-Content -LiteralPath 'packaging/runtime-hashes.json' -Raw | ConvertFrom-Json
    $packs = @{}
    if ($hashes.runtimeVersion -ne $runtime) {
        throw "Faltan los SHA-256 verificados de los paquetes de runtime $runtime."
    }
    foreach ($package in $hashes.PSObject.Properties | Where-Object Name -ne runtimeVersion) {
        $id = $package.Name
        $candidate = $assets.packageFolders.PSObject.Properties.Name | ForEach-Object {
            Join-Path $_ "$id/$runtime"
        } | Where-Object { Test-Path -LiteralPath (Join-Path $_ "$id.$runtime.nupkg") } | Select-Object -First 1
        if (!$candidate -or (Get-FileHash -LiteralPath (Join-Path $candidate "$id.$runtime.nupkg")).Hash -ne $package.Value) {
            throw "Paquete de runtime ausente o con SHA-256 incorrecto: $id/$runtime"
        }
        $packs[$id] = $candidate
    }

    $output = Join-Path $root 'artifacts/distribution'
    $work = Join-Path $output ('.stage-' + [Guid]::NewGuid().ToString('N'))
    $payload = Join-Path $work 'package'
    $app = Join-Path $payload 'app'
    $licenses = Join-Path $payload 'licencias'
    $null = [IO.Directory]::CreateDirectory($licenses)
    & dotnet publish $project -c Release -r win-x64 --no-restore @properties "-p:PathMap=$root=/_/AudioControl" -o $app
    if ($LASTEXITCODE -ne 0) { throw 'Fallo en la publicacion local.' }

    $helperFiles = @('AudioControl.RoutingProbe.exe','AudioControl.RoutingProbe.dll',
        'AudioControl.RoutingProbe.deps.json','AudioControl.RoutingProbe.runtimeconfig.json')
    if ($ValidacionExperimental) {
        $helperDir = Join-Path $work 'helper'
        & dotnet publish $helper -c Release -r win-x64 --no-restore @properties "-p:PathMap=$root=/_/AudioControl" -o $helperDir
        if ($LASTEXITCODE -ne 0) { throw 'Fallo en el auxiliar de enrutamiento.' }
        foreach ($file in $helperFiles) {
            Copy-Item -LiteralPath (Join-Path $helperDir $file) -Destination $app
        }
    }

    $dumpTool = Join-Path $app 'createdump.exe'
    if (Test-Path -LiteralPath $dumpTool) { Remove-Item -LiteralPath $dumpTool }

    $core = $packs['microsoft.netcore.app.runtime.win-x64']
    $desktop = $packs['microsoft.windowsdesktop.app.runtime.win-x64']
    Copy-Item -LiteralPath (Join-Path $core 'LICENSE.TXT') -Destination (Join-Path $licenses 'NET-Runtime-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $core 'THIRD-PARTY-NOTICES.TXT') -Destination (Join-Path $licenses 'NET-Runtime-THIRD-PARTY-NOTICES.txt')
    Copy-Item -LiteralPath (Join-Path $desktop 'LICENSE') -Destination (Join-Path $licenses 'NET-Desktop-LICENSE.txt')
    Copy-Item -LiteralPath $sdkNotices -Destination (Join-Path $licenses 'NET-Distribucion-ThirdPartyNotices.txt')
    Copy-Item -LiteralPath 'packaging/NAudio-LICENSE.txt' -Destination $licenses
    Copy-Item -LiteralPath 'packaging/Instalar.ps1' -Destination $payload
    $readme = if ($ValidacionExperimental) { 'packaging/VALIDACION.txt' } else { 'packaging/LEEME.txt' }
    Copy-Item -LiteralPath $readme -Destination (Join-Path $payload 'LEEME.txt')

    foreach ($file in @('AudioControl.App.exe','AudioControl.App.dll','hostfxr.dll','hostpolicy.dll','coreclr.dll',
        'PresentationFramework.dll','NAudio.Wasapi.dll','NAudio.Core.dll','en/AudioControl.App.resources.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $app $file) -PathType Leaf)) { throw "Falta $file" }
    }
    foreach ($icon in 'principal.ico','bandeja-clara.ico','bandeja-oscura.ico') {
        $original = Join-Path $root "AudioControl.App/Branding/$icon"
        $published = Join-Path $app "Branding/$icon"
        if (!(Test-Path -LiteralPath $published -PathType Leaf) -or
            (Get-FileHash -LiteralPath $published).Hash -ne (Get-FileHash -LiteralPath $original).Hash) {
            throw "Icono A3.2 ausente o modificado: $icon"
        }
    }
    $identity = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $app 'AudioControl.App.exe'))
    if ($identity.ProductName -ne 'AudioControl' -or $identity.FileDescription -ne 'AudioControl' -or
        $identity.ProductVersion -ne $productVersion -or $identity.FileVersion -ne "$version.0") {
        throw 'Metadatos del ejecutable inesperados.'
    }
    if ($F12) {
        & "$PSScriptRoot/validar-voces-f12.ps1" -SoloResultados -Automatico
        $base = Join-Path $root 'artifacts/deepfilternet'
        $native = Join-Path $app 'F12'
        $null = [IO.Directory]::CreateDirectory($native)
        $null = [IO.Directory]::CreateDirectory("$licenses/F12/licenses")
        function Copy-VerifiedF12($source, $destination, $expected) {
            Copy-Item -LiteralPath $source -Destination $destination
            if ((Get-FileHash -LiteralPath $destination).Hash -ne $expected) { throw "SHA-256 F12: $source" }
        }
        Copy-VerifiedF12 "$base/minimal-target/x86_64-pc-windows-msvc/release/df.dll" "$native/df.dll" 'FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66'
        Copy-VerifiedF12 "$base/source/models/DeepFilterNet3_onnx.tar.gz" "$native/DeepFilterNet3_onnx.tar.gz" 'C94D91F70911001C946E0FABB4AA9ADC37045F45A03B56008CB0C8244CB63616'
        foreach ($line in Get-Content "$PSScriptRoot/f12-minimal/notices.sha256") {
            if ($line -notmatch '^([A-F0-9]{64})  ((?:licenses/)?[a-zA-Z0-9.-]+\.(?:txt|html))$') { throw 'Aviso F12 incorrecto.' }
            Copy-VerifiedF12 "$base/minimal/notices/$($Matches[2])" "$licenses/F12/$($Matches[2])" $Matches[1]
        }
        [IO.File]::AppendAllText("$payload/LEEME.txt", "`r`nF12 experimental: mono 48 kHz, 70 ms. Requiere VCRUNTIME140.dll x64 instalado. Sin salida virtual. Consulte licencias/F12.`r`n")
    }
    if ($F13) {
        & "$PSScriptRoot/f13/paquete.ps1" -App $app -Licencias $licenses -Preparar
        [IO.File]::AppendAllText("$payload/LEEME.txt", "`r`nF13 experimental. Requiere Visual C++ v14 x64 14.44.35207 o posterior ya instalado. Consulte licencias/F13/AVISOS.txt. El control de eco usa la salida multimedia predeterminada a 48 kHz y el microfono mono a 48 kHz. Desactivado inicialmente.`r`n")
    }
    foreach ($folder in Get-ChildItem -LiteralPath $app -Directory -Force) {
        if ($F13 -and $folder.Name -ceq 'F13') { continue }
        if ($F12 -and $folder.Name -ceq 'F12') { continue }
        if ($folder.Name -notin 'Branding','en','es') { throw "Directorio no previsto: $($folder.Name)" }
    }
    foreach ($file in Get-ChildItem -LiteralPath $payload -File -Recurse -Force) {
        if ($ValidacionExperimental -and $file.DirectoryName -eq $app -and $file.Name -cin $helperFiles) { continue }
        if ($file.Name -match 'RoutingProbe|VirtualMicrophone|Tests\.|testhost|^xunit|^Microsoft\.TestPlatform|\.(pdb|csproj|nupkg|sys|inf|cat|msi|cab|cs|tmp|log|dmp|trx|onnx|ort|safetensors|pt|pth|wav|pcm|flac)$' -or
            ($file.Extension -ieq '.exe' -and $file.Name -ine 'AudioControl.App.exe')) {
            throw "Archivo excluido en el paquete: $($file.Name)"
        }
    }
    Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
    $runtimeEntries = @{
        'microsoft.netcore.app.runtime.win-x64' = @('native/coreclr.dll','native/hostfxr.dll','native/hostpolicy.dll')
        'microsoft.windowsdesktop.app.runtime.win-x64' = @('lib/net10.0/PresentationFramework.dll')
    }
    foreach ($id in $runtimeEntries.Keys) {
        $runtimeArchive = [IO.Compression.ZipFile]::OpenRead((Join-Path $packs[$id] "$id.$runtime.nupkg"))
        try {
            foreach ($path in $runtimeEntries[$id]) {
                $entry = $runtimeArchive.GetEntry("runtimes/win-x64/$path")
                if (!$entry) { throw "Falta $path en el paquete oficial $id." }
                $stream = $entry.Open()
                try { $expected = (Get-FileHash -InputStream $stream).Hash }
                finally { $stream.Dispose() }
                if ((Get-FileHash -LiteralPath (Join-Path $app $entry.Name)).Hash -ne $expected) {
                    throw "El binario publicado no coincide con el runtime verificado: $($entry.Name)."
                }
            }
        }
        finally { $runtimeArchive.Dispose() }
    }

    $runtimeConfig = Get-Content -LiteralPath (Join-Path $app 'AudioControl.App.runtimeconfig.json') -Raw | ConvertFrom-Json
    $frameworks = $runtimeConfig.runtimeOptions.includedFrameworks
    foreach ($framework in @('Microsoft.NETCore.App','Microsoft.WindowsDesktop.App')) {
        if (!($frameworks | Where-Object { $_.name -eq $framework -and $_.version -eq $runtime })) {
            throw "Runtime autonomo incorrecto: $framework"
        }
    }

    $label = if ($Candidata) { "$version-$Candidata" } elseif ($Bloque) { "$version-$Bloque" } else { $version }
    if ($ValidacionExperimental) { $label += '-validation' }
    if ($F12) { $label += '-F12' }
    if ($F13) { $label += '-F13' }
    $zipName = "AudioControl-$label-win-x64.zip"
    $temporaryZip = Join-Path $work $zipName
    # El SDK fijado ofrece SmallestSize sin cambiar el formato ZIP ni el instalador.
    & dotnet run --file scripts/CrearPaquete.cs -c Release -- $payload $temporaryZip
    if ($LASTEXITCODE) { throw "Fallo al crear el ZIP." }

    $extracted = Join-Path $work 'verified'
    [IO.Compression.ZipFile]::ExtractToDirectory($temporaryZip, $extracted)
    $installer = Join-Path $extracted 'Instalar.ps1'
    & $installer
    if ($F13) {
        & "$PSScriptRoot/f13/paquete.ps1" -App "$extracted/app" -Licencias "$extracted/licencias"
    }

    $exe = Join-Path $extracted 'app/AudioControl.App.exe'
    if ((Invoke-PackageApplication $exe '--version') -ne $productVersion) {
        throw 'El ejecutable autonomo no devolvio la version esperada.'
    }
    if ($ValidacionExperimental) {
        $null = Invoke-PackageApplication $exe '--verify-validation-distribution --validate-experimental'
        Write-Host 'Activacion explicita y bloqueos de validacion verificados.'
    }
    else {
        $null = Invoke-PackageApplication $exe '--verify-public-distribution --validate-routing --validate-duplication --validate-microphone --validate-experimental'
        Write-Host 'Bloqueo de funciones experimentales verificado.'
    }

    if ($ProbarInstalacion) {
        $testLocal = Join-Path $work 'install-test'
        $installation = Join-Path $testLocal 'Programs'
        $data = if ($ValidacionExperimental) { 'AudioControl.Validation' } else { 'AudioControl' }
        $preferences = Join-Path $testLocal "$data/preferences.json"
        $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $preferences))
        [IO.File]::WriteAllText($preferences, '{"Language":"English","Theme":"Dark","Profiles":[{"Id":"11111111-2222-3333-4444-555555555555","Name":"Test","Endpoints":[]}]}')
        $preferencesHash = (Get-FileHash -LiteralPath $preferences).Hash
        & $installer -Instalar -RaizInstalacion $installation
        & $installer -Instalar -RaizInstalacion $installation
        if (!(Test-Path -LiteralPath (Join-Path $installation 'AudioControl/app/AudioControl.App.exe'))) {
            throw 'La prueba de actualizacion no conservo la ruta del ejecutable.'
        }
        $installed = Join-Path $installation 'AudioControl'
        $size = (Get-ChildItem -LiteralPath $installed -Recurse -File -Force | Measure-Object Length -Sum).Sum
        Write-Host "Instalacion activa: $size bytes"
        $copies = @(Get-ChildItem -LiteralPath $installation -Directory -Filter 'AudioControl-backup-*')
        if ($copies.Count -ne 1) { throw 'Falta la copia de seguridad.' }
        # Exercise the actual swap with a missing staging directory, in the test root only.
        & {
            . $installer
            Confirm-Package $copies[0].FullName
            $rollback = Join-Path $installation 'rollback-test'
            $failed = $false
            try { Complete-PackageUpdate (Join-Path $installation 'missing') $installed $rollback $true }
            catch [IO.DirectoryNotFoundException] { $failed = $true }
            if (!$failed -or (Test-Path -LiteralPath $rollback)) { throw 'Fallo en la restauracion.' }
            Confirm-Package $installed
        }
        $foreign = Join-Path $installed 'unknown.tmp'
        [IO.File]::WriteAllText($foreign, 'test')
        $rejected = $false
        try { & $installer -Instalar -RaizInstalacion $installation }
        catch {
            if ($_.Exception.Message -ne 'El manifiesto no coincide con el contenido del paquete.') { throw }
            $rejected = $true
        }
        if (!$rejected -or !(Test-Path -LiteralPath $foreign)) { throw 'Se sustituyo un destino con archivos ajenos.' }
        Remove-Item -LiteralPath $foreign
        foreach ($directory in $installed,$copies[0].FullName) {
            $path = (Resolve-Path -LiteralPath $directory).Path
            if ((Split-Path -Parent $path) -ne $installation -or
                (Split-Path -Leaf $path) -notmatch '^AudioControl(-backup-[a-f0-9]{32})?$') {
                throw 'Destino de prueba incorrecto.'
            }
            Remove-Item -LiteralPath $path -Recurse -Force
        }
        if (@(Get-ChildItem -LiteralPath $installation -Force).Count -or
            (Get-FileHash -LiteralPath $preferences).Hash -ne $preferencesHash) {
            throw 'Quedan archivos instalados o cambiaron las preferencias.'
        }
        Write-Host 'Actualizacion, restauracion, rechazo de archivos ajenos y desinstalacion temporal verificados.'
    }

    $zip = Join-Path $output $zipName
    Move-Item -LiteralPath $temporaryZip -Destination $zip -Force
    $sha = (Get-FileHash -LiteralPath $zip).Hash
    [IO.File]::WriteAllText("$zip.sha256", "$sha  $zipName`n")
    Write-Host "$zip"
    Write-Host "SHA-256 $sha"
}
finally {
    Pop-Location
    if ($work -and (Test-Path -LiteralPath $work)) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        if ((Split-Path -Parent $resolved) -eq $output -and
            (Split-Path -Leaf $resolved) -match '^\.stage-[a-f0-9]{32}$') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
