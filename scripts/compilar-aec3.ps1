[CmdletBinding()]
param([string]$Source)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Source) { $Source = "$root/artifacts/webrtc-f13/src" }
$src = (Resolve-Path -LiteralPath $Source).Path
$out = "$src/out/F13"
$work = "$root/artifacts/f13-native"
$bin = "$src/third_party/llvm-build/Release+Asserts/bin"
$revision = '51573ecb3b6931033eba8bfeea87ac460c9dbd64'
if ((git -C $src rev-parse HEAD) -ne $revision -or $LASTEXITCODE) { throw 'Revision WebRTC incorrecta.' }
$bridge = "$PSScriptRoot/f13/aec3_bridge.cc"
if ((Get-FileHash "$out/args.gn").Hash -ne '648705994AA3C7D5941E4745D4590E51DBEBBFB48175C813B617D6D8B5FA7341') {
    throw 'Revisar las opciones GN antes de enlazar.'
}
$null = [IO.Directory]::CreateDirectory("$work/gen/experiments")
function Write-Response($name, $value) {
    [IO.File]::WriteAllText("$work/$name.rsp",$value)
}
function Compile-Extra($name, $file, $options) {
    $obj = "$work/$name.obj"
    $stamp = "$work/$name.sha256"
    Write-Response $name $options
    $key = "$revision $((Get-FileHash -LiteralPath $file).Hash) $((Get-FileHash "$work/$name.rsp").Hash)"
    if ((Test-Path $obj) -and (Test-Path $stamp) -and
        (Get-Content $stamp) -eq "$key $((Get-FileHash $obj).Hash)") { return }
    & "$bin/clang-cl.exe" "@$work/$name.rsp"
    if ($LASTEXITCODE) { throw "Fallo compilando $name" }
    Set-Content $stamp "$key $((Get-FileHash $obj).Hash)" -Encoding ASCII
}
Push-Location -LiteralPath $out
try {
    $cmds = & "$src/third_party/ninja/ninja.exe" -t commands obj/modules/audio_processing/aec3/aec3.lib obj/api/environment/environment_factory.lib
    if ($LASTEXITCODE) { throw 'Grafo Ninja no disponible.' }
    $header = "$work/gen/experiments/registered_field_trials.h"
    if (!(Test-Path -LiteralPath $header)) {
        & "$src/third_party/cpython3/host/bin/python3.exe" -B ../../experiments/field_trials.py header --output $header
        if ($LASTEXITCODE) { throw 'Registro de pruebas no generado.' }
    }
    $objects = @()
    $existing = @()
    foreach ($line in $cmds) {
        if ($line -match 'clang-cl.exe /c \S+\.c .* /Fo(obj/\S+\.obj)(?: |$)') { $existing += $Matches[1]; continue }
        if ($line -notmatch 'clang-cl.exe /c ([^ ]+) /Fo(obj/[^ ]+\.obj) (.+)$') { continue }
        $file,$object,$flags = $Matches[1],$Matches[2],$Matches[3].Replace('/showIncludes:user','')
        if ($file.EndsWith('/aec3/echo_canceller3.cc')) { $bridgeFlags = $flags }
        if (Test-Path -LiteralPath $object) { if ($object -notmatch '^obj/third_party/(protobuf|perfetto)/') { $existing += $object }; continue }
        $name = [IO.Path]::GetFileNameWithoutExtension($object)
        if ($name -notin 'environment_factory','deprecated_global_field_trials','field_trials_registry','force_test_environment','default_task_queue_factory_win','task_queue_win') {
            throw "Falta un objeto ajeno al entorno: $object"
        }
        $extra = "$work/$name.obj"
        $objects += $extra
        Compile-Extra $name $file "/c $file /Fo`"$extra`" -I`"$work/gen`" $flags"
    }
    if (!$bridgeFlags) { throw 'Faltan opciones de compilacion AEC3.' }
    $relative = (Resolve-Path -Relative -LiteralPath $bridge).Replace('\','/')
    Compile-Extra bridge $bridge "/c `"$relative`" /Fo`"$work/bridge.obj`" $bridgeFlags"
    $rule = (Select-String '^rule solink$' toolchain.ninja -Context 0,1).Context.PostContext[0]
    $paths = [regex]::Match($rule,'-libpath:.*?(?= /MACHINE:X64)').Value
    if (!$paths) { throw 'Rutas del SDK ausentes.' }
    Write-Response archive ('/llvmlibthin /ignore:4221 /out:"' + $work + '/closure.lib" ' + ($existing -join ' '))
    & "$bin/lld-link.exe" /lib "@$work/archive.rsp"
    if ($LASTEXITCODE) { throw 'Fallo en el archivo de objetos.' }
    $libs = @("$work/closure.lib")
    $inputs = @("$work/bridge.obj") + $objects + $libs | ForEach-Object { '"'+$_+'"' }
    Write-Response link "/dll /machine:x64 /verbose /errorlimit:12 /Brepro /guard:cf /opt:ref /opt:icf /map:`"$work/aec3.map`" /out:`"$work/ac_aec3.dll`" $paths $inputs kernel32.lib user32.lib advapi32.lib winmm.lib ws2_32.lib ole32.lib bcrypt.lib"
    $ErrorActionPreference = 'Continue'
    & "$bin/lld-link.exe" "@$work/link.rsp" 2>&1 | ForEach-Object { $_.ToString() } | Set-Content "$work/link.log" -Encoding UTF8
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE) { throw 'Fallo de enlace.' }
    # Linker trace retains full paths (the map alone has collisions such as charconv.obj).
    $loaded = Get-Content "$work/link.log" | ForEach-Object {
        if ($_.Replace('\','/') -match '^lld-link: Reading .*?/F13/(obj/.+\.obj)$') { $Matches[1] }
    } | Sort-Object -Unique
    if (!$loaded) { throw 'Sin traza de objetos.' }
    $map = Get-Content "$work/aec3.map" | ForEach-Object {
        if ($_ -match '\s+(\S+\.(?:obj|dll))$') { $Matches[1] }
    } | Sort-Object -Unique
    $map | Set-Content "$work/contributors.txt" -Encoding UTF8
    $imports = @($map | ForEach-Object { if ($_ -match ':([^:]+\.dll)$') { $Matches[1].ToUpperInvariant() } } | Sort-Object -Unique)
    if (Compare-Object @('KERNEL32.DLL','USER32.DLL','WINMM.DLL') $imports) { throw 'Revisar las importaciones PE.' }
    $inventory = foreach ($path in @($loaded) + $objects + "$work/bridge.obj") {
        $leaf = Split-Path $path -Leaf
        $component = switch -Regex ($path) {
            'third_party/abseil-cpp/' { 'Abseil'; break }
            'third_party/libc\+\+/' { 'LLVM libc++'; break }
            'third_party/ooura/' { 'Ooura FFT'; break }
            'third_party/' { throw "Dependencia sin auditar: $path" }
            'bridge\.obj$' { 'AudioControl'; break }
            default { 'WebRTC' }
        }
        [pscustomobject]@{Object=$path.Replace($work,'local'); Component=$component;
            MapNamePresent=($map -contains $leaf); SHA256=(Get-FileHash -LiteralPath $path).Hash}
    }
    $inventory | Export-Csv "$work/objects.csv" -NoTypeInformation -Encoding UTF8
    $licenses = @{
        'WebRTC'='LICENSE'; 'WebRTC-PATENTS'='PATENTS'; 'WebRTC-AUTHORS'='AUTHORS'
        'Abseil'='third_party/abseil-cpp/LICENSE'; 'Abseil-AUTHORS'='third_party/abseil-cpp/AUTHORS'
        'LLVM-libcxx'='third_party/libc++/src/LICENSE.TXT'; 'Ooura'='common_audio/third_party/ooura/LICENSE'
    }
    $null = [IO.Directory]::CreateDirectory("$work/notices")
    foreach ($id in $licenses.Keys) {
        Copy-Item -LiteralPath "$src/$($licenses[$id])" -Destination "$work/notices/$id.txt"
    }
    $hash = (Get-FileHash "$work/ac_aec3.dll").Hash
    [pscustomobject]@{Revision=$revision; DLL=$hash; Bridge=(Get-FileHash $bridge).Hash;
        Imports=$imports; StaticCRT=@($map | Where-Object { $_ -match '^lib[^:]+:.*\.obj$' } |
            ForEach-Object { $_.Split(':')[0] } | Sort-Object -Unique); Redistributable=$false} |
        ConvertTo-Json | Set-Content "$work/build.json" -Encoding UTF8
    Write-Output "DLL local $hash. Redistribucion pendiente de licencia del CRT."
}
finally { Pop-Location }
