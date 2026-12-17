[CmdletBinding()]
param([string]$Source)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Source) { $Source = "$root/artifacts/webrtc-f13/src" }
$src = (Resolve-Path -LiteralPath $Source).Path
$out = "$src/out/F13"
$work = "$root/artifacts/f13-md"
$bin = "$src/third_party/llvm-build/Release+Asserts/bin"
$ninja = "$src/third_party/ninja/ninja.exe"
$revision = '51573ecb3b6931033eba8bfeea87ac460c9dbd64'
if ((git -C $src rev-parse HEAD) -ne $revision -or $LASTEXITCODE) { throw 'Revision WebRTC incorrecta.' }
if ((Get-FileHash "$out/args.gn").Hash -ne '648705994AA3C7D5941E4745D4590E51DBEBBFB48175C813B617D6D8B5FA7341') {
    throw 'Revisar las opciones GN antes de enlazar.'
}
$null = [IO.Directory]::CreateDirectory("$work/gen/experiments")
$closure = Get-Content "$PSScriptRoot/f13/closure.txt"
Push-Location $out
try {
    # Restrict the new build to objects actually loaded by the audited /MT link.
    $cmds = & $ninja -t commands obj/modules/audio_processing/aec3/aec3.lib obj/api/environment/environment_factory.lib
    if ($LASTEXITCODE) { throw 'Grafo Ninja no disponible.' }
    $dir = (Resolve-Path -Relative $work).Replace('\','/')
    $bridge = (Resolve-Path -Relative "$PSScriptRoot/f13/aec3_bridge.cc").Replace('\','/')
    if ($dir -match '[ :$]' -or $bridge -match '[ :$]') { throw 'Usar el mismo arbol local sin espacios relativos.' }
    $header = "$dir/gen/experiments/registered_field_trials.h"
    if (!(Test-Path $header)) {
        & "$src/third_party/cpython3/host/bin/python3.exe" -B ../../experiments/field_trials.py header --output $header
        if ($LASTEXITCODE) { throw 'Registro de pruebas no generado.' }
    }
    $options = @{}
    foreach ($line in $cmds) {
        if ($line -notmatch 'clang-cl.exe (/c [^ ]+ .*?/Fo(obj/[^ ]+\.obj) .+)$') { continue }
        $arg,$obj = $Matches[1],$Matches[2]
        $options[$obj] = $arg
        $local = 'local/' + (Split-Path $obj -Leaf)
        if ($local -in $closure) {
            if ($options.ContainsKey($local)) { throw "Ambiguo: $local" }
            $options[$local] = "$arg -I$dir/gen"
        }
        if ($arg -match '^/c [^ ]+/aec3/echo_canceller3.cc ') {
            $options['local/bridge.obj'] = $arg -replace '^/c [^ ]+ ', "/c $bridge "
        }
    }
    $rules = @("builddir = $dir",'rule compile','  command = ../../third_party/llvm-build/Release+Asserts/bin/clang-cl.exe @$out.rsp',
        '  description = MD $in','  deps = msvc','  rspfile = $out.rsp','  rspfile_content = $flags')
    $objects = @()
    foreach ($path in $closure) {
        $arg = $options[$path]
        if (!$arg -or $arg -notmatch ' /MT ' -or $arg -notmatch '^/c ([^ ]+) ') { throw "Revisar: $path" }
        $file = $Matches[1]
        $obj = "$dir/$path"
        $objects += $obj
        $arg = $arg.Replace(' /MT ',' /MD ').Replace('/showIncludes:user','/showIncludes')
        $arg = $arg -replace '/Foobj/\S+',"/Fo$obj" -replace '/Fd"[^"]+"',''
        $rules += @("build $obj`: compile $file", ("  flags = " + $arg.Replace('$','$$')))
    }
    [IO.File]::WriteAllLines("$work/md.ninja",$rules)
    & $ninja -f "$dir/md.ninja" -j 4
    if ($LASTEXITCODE) { throw 'Fallo en objetos /MD.' }
    $rule = (Select-String '^rule solink$' toolchain.ninja -Context 0,1).Context.PostContext[0]
    $paths = [regex]::Match($rule,'-libpath:.*?(?= /MACHINE:X64)').Value
    if (!$paths) { throw 'Rutas del SDK ausentes.' }
    $link = "/dll /machine:x64 /verbose /Brepro /guard:cf /opt:ref /opt:icf /map:$dir/aec3.map /out:$dir/ac_aec3.dll $paths $objects kernel32.lib user32.lib advapi32.lib winmm.lib ws2_32.lib ole32.lib bcrypt.lib"
    [IO.File]::WriteAllText("$work/link.rsp",$link)
    $ErrorActionPreference = 'Continue'
    & "$bin/lld-link.exe" "@$work/link.rsp" 2>&1 | ForEach-Object { $_.ToString() } | Set-Content "$work/link.log" -Encoding UTF8
    $ErrorActionPreference = 'Stop'
    if ($LASTEXITCODE) { throw 'Fallo de enlace.' }
    $forbidden = '(libcmt|libucrt|libvcruntime)d?|msvcrtd|ucrtd|vcruntimed'
    # /disallowlib explicitly excludes /MT. Inspect loaded archives and retained members.
    if ((Select-String "$work/link.log" -Pattern "^lld-link: (Reading|Loaded) .*\b($forbidden)\.lib\b") -or
        (Select-String "$work/aec3.map" -Pattern "\s($forbidden):")) { throw 'CRT estatico o de depuracion.' }
    $dump = "${env:ProgramFiles}/Microsoft Visual Studio/2022/Community/VC/Tools/MSVC/14.44.35207/bin/Hostx64/x64/dumpbin.exe"
    $imports = & $dump /nologo /dependents "$work/ac_aec3.dll" | ForEach-Object {
        if ($_ -match '^\s+(\S+\.dll)\s*$') { $Matches[1] }
    }
    $expected = @('KERNEL32.dll','USER32.dll','WINMM.dll','VCRUNTIME140.dll') +
        @('stdio','math','time','runtime','heap','string' | ForEach-Object { "api-ms-win-crt-$_-l1-1-0.dll" })
    if ($LASTEXITCODE -or !$imports -or (Compare-Object $expected $imports)) { throw 'Revisar las importaciones PE.' }
    $imports | Set-Content "$work/imports.txt" -Encoding ASCII
    $deps = & $ninja -f "$dir/md.ninja" -t deps
    $groups = $deps | ForEach-Object {
        if ($_.Replace('\','/') -match '^\s+.*third_party/([^/]+)/') { $Matches[1] }
    } | Sort-Object -Unique
    if ($LASTEXITCODE -or !$groups -or (Compare-Object @('abseil-cpp','libc++','llvm-build','llvm-libc','ooura','spl_sqrt_floor') $groups)) {
        throw 'Revisar cabeceras de terceros.'
    }
    $closure | ForEach-Object {
        [pscustomobject]@{Object=$_; SHA256=(Get-FileHash -LiteralPath "$dir/$_").Hash}
    } | Export-Csv "$work/objects.csv" -NoTypeInformation
    $hash = (Get-FileHash "$work/ac_aec3.dll").Hash
    if ($hash -ne '9D84CB34868004C19B5579A4007EBFC3540A6117A93A1293051AF5C4DC2C087F') { throw "Revisar nueva DLL: $hash" }
    Write-Output "AEC3 /MD x64 $hash"
}
finally { Pop-Location }
