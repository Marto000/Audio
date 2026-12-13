# Compila una copia publica instrumentada. La copia solo observa Core Audio.
[CmdletBinding()]
param([ValidateRange(1,5)][int]$Repeticiones = 1, [switch]$Gpu)
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath (Split-Path -Parent $PSScriptRoot)).FullName
$output = Join-Path $root 'artifacts'
$work = Join-Path $output ('.perf-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($work)
Push-Location -LiteralPath $root
try {
    foreach ($name in 'AudioControl.Core','AudioControl.Audio','AudioControl.Infrastructure','AudioControl.App') {
        $dest = [IO.Directory]::CreateDirectory((Join-Path $work $name))
        Get-ChildItem -LiteralPath $name -Force | Where-Object Name -NotIn 'bin','obj' |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $dest.FullName -Recurse }
    }
    $app = Join-Path $work 'AudioControl.App/App.xaml.cs'
    $source = [IO.File]::ReadAllText($app)
    $folder = 'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)'
    if (!$source.Contains($folder) -or !$source.Contains('window.Show();')) { throw 'Revisar el arranque de la sonda.' }
    $source = $source.Replace($folder, 'AppContext.BaseDirectory').Replace('window.Show();',
        'DesktopSample.Attach(window, shell); window.Show();')
    [IO.File]::WriteAllText($app, $source)
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'DesktopSample.cs') -Destination (Join-Path $work 'AudioControl.App')
    $project = Join-Path $work 'AudioControl.App/AudioControl.App.csproj'
    $bin = Join-Path $work 'sample'
    $options = @('-r','win-x64','-p:PublicDistribution=true','-p:SelfContained=true')
    & dotnet restore $project @options --locked-mode
    if ($LASTEXITCODE) { throw 'Fallo en restore.' }
    & dotnet publish $project @options -c Release --no-restore -o $bin
    if ($LASTEXITCODE) { throw 'Fallo en publish.' }
    for ($i=1; $i -le $Repeticiones; $i++) {
        $proc = [Diagnostics.Process]::new()
        try {
            $proc.StartInfo.FileName = Join-Path $bin 'AudioControl.App.exe'
            $proc.StartInfo.UseShellExecute = $false
            $proc.StartInfo.WindowStyle = 'Hidden'
            $proc.StartInfo.RedirectStandardOutput = $true
            $null = $proc.Start()
            $read = $proc.StandardOutput.ReadToEndAsync()
            if ($Gpu) {
                try {
                    $elapsed = [Diagnostics.Stopwatch]::StartNew()
                    $id = $proc.Id
                    Start-Sleep -Seconds 3
                    Get-Counter '\GPU Engine(*)\Utilization Percentage' -MaxSamples 25 -SampleInterval 1 -ErrorAction SilentlyContinue |
                        ForEach-Object {
                            $samples = @($_.CounterSamples | Where-Object { $_.InstanceName -like "pid_$($id)_*" } |
                                Where-Object { $_.Status -eq 0 -or $_.Status -eq 1 })
                            if ($samples.Count) {
                                $max = ($samples | Measure-Object CookedValue -Maximum).Maximum
                                Write-Output ('GPU t={0:F1}s maxEngine={1:F4}%' -f $elapsed.Elapsed.TotalSeconds,$max)
                            }
                        }
                }
                catch { Write-Warning 'Contadores GPU no disponibles.' }
            }
            if (!$proc.WaitForExit(60000)) {
                $proc.Kill()
                $proc.WaitForExit()
                throw 'Tiempo agotado.'
            }
            $result = $read.GetAwaiter().GetResult()
            foreach ($phase in 'startup=','Home ms=','Mixer ms=','Minimized ms=','Hidden ms=') {
                if (!$result.Contains($phase)) { throw "Falta una medicion: $phase" }
            }
            $result
            if ($proc.ExitCode -ne 0) { throw "Sonda interrumpida: $($proc.ExitCode)" }
        }
        finally { $proc.Dispose() }
    }
}
finally {
    Pop-Location
    $path = (Resolve-Path -LiteralPath $work).Path
    if ((Split-Path -Parent $path) -eq $output -and (Split-Path -Leaf $path) -match '^\.perf-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
