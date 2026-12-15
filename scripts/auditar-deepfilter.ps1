# Reconcile the entire RustSec report with the actual x64 graph. Never ignore findings.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'artifacts/deepfilternet'
$repo = Join-Path $work 'source'
$db = Join-Path $work 'advisory-db'
$toolchain = Join-Path $HOME '.rustup/toolchains/stable-x86_64-pc-windows-msvc'
$old = $env:CARGO_HOME,$env:CARGO_NET_OFFLINE,$env:Path
try {
    $env:Path = "$toolchain/bin;$HOME/.cargo/bin;$env:Path"
    $env:CARGO_HOME = Join-Path $work 'cargo-home'
    $env:CARGO_NET_OFFLINE = 'true'
    & "$PSScriptRoot/compilar-deepfilter.ps1" -SoloAuditar
    $graph = Import-Csv -LiteralPath "$work/capi-licenses.csv"
    $revision = git -C $db rev-parse HEAD
    if ($LASTEXITCODE -or (git -C $db status --porcelain)) { throw 'Revisar la base de avisos.' }
    $json = & cargo-audit.exe audit --no-fetch --db $db --file "$repo/Cargo.lock" --target-os windows --target-arch x86_64 --json
    $status = $LASTEXITCODE
    $audit = $json | ConvertFrom-Json
    if (!$audit.database -or !$audit.vulnerabilities -or $status -notin 0,1) { throw 'Auditoria incompleta.' }
    [IO.File]::WriteAllText("$work/capi-rustsec.json", ($json -join [Environment]::NewLine))
    $findings = @($audit.vulnerabilities.list) + @($audit.warnings.PSObject.Properties | ForEach-Object { $_.Value })
    $effective = foreach ($item in $findings) {
        $id = "$($item.package.name)-$($item.package.version)"
        $component = $graph | Where-Object Package -eq $id
        if (!$component) { continue }
        [pscustomobject]@{
            Package = $id
            Graph = $component.Graph
            Advisory = $item.advisory.id
            Type = if ($item.kind) { $item.kind } else { 'vulnerability' }
            Fixed = $item.versions.patched -join ' OR '
            Database = $revision
        }
    }
    $effective | Export-Csv "$work/capi-findings.csv" -NoTypeInformation -Encoding UTF8
    $effective | Format-Table Package,Graph,Advisory,Type

    # Include build dependencies conservatively. These files are evidence, not clearance.
    $out = Join-Path $work 'notices'
    $null = [IO.Directory]::CreateDirectory($out)
    $text = [Text.StringBuilder]::new()
    $mit = [IO.File]::ReadAllText("$repo/LICENSE-MIT")
    $null = $text.AppendLine('DeepFilterNet 0.5.6 and DeepFilterNet3 model').AppendLine($mit)
    $null = $text.AppendLine('time 0.3.28: local type annotation in format_description/parse/mod.rs for Rust 1.100.1.')
    $registry = Join-Path $env:CARGO_HOME 'registry/src/index.crates.io-1949cf8c6b5b557f'
    foreach ($row in $graph) {
        $null = $text.AppendLine().AppendLine("=== $($row.Package) | $($row.Graph) | $($row.License) ===")
        $dir = Join-Path $registry $row.Package
        switch ($row.Package) {
            'realfft-3.3.0' {
                $null = $text.AppendLine('https://github.com/HEnquist/realfft/blob/master/LICENSE')
                $null = $text.AppendLine($mit.Replace('Copyright (c) 2021 Hendrik Schr' + [char]0xf6 + 'ter','Copyright (c) 2020 Henrik Enquist and RealFFT contributors'))
            }
            'crunchy-0.2.2' {
                $null = $text.AppendLine('https://github.com/eira-fransham/crunchy/blob/master/LICENSE')
                $null = $text.AppendLine($mit.Replace('Copyright (c) 2021 Hendrik Schr' + [char]0xf6 + 'ter','Copyright 2017-2023 Eira Fransham.'))
            }
            'half-2.2.1' {
                # This package contains only the SPDX expression. Use its Apache option.
                $null = $text.AppendLine([IO.File]::ReadAllText("$repo/LICENSE-APACHE"))
            }
            default {
                if (!$row.Notices) { throw "Faltan avisos de $($row.Package)" }
                foreach ($name in $row.Notices.Split(';')) {
                    $null = $text.AppendLine([IO.File]::ReadAllText((Join-Path $dir $name)))
                }
            }
        }
    }
    [IO.File]::WriteAllText("$out/THIRD-PARTY.txt",$text.ToString())
    Copy-Item -LiteralPath "$toolchain/share/doc/rust/COPYRIGHT-library.html" -Destination $out
    Copy-Item -LiteralPath "$toolchain/share/doc/rust/licenses" -Destination $out -Recurse -Force
    if ($status -or $effective) { throw "Hallazgos pendientes. Revisar capi-rustsec.json y capi-findings.csv." }
}
finally { $env:CARGO_HOME,$env:CARGO_NET_OFFLINE,$env:Path = $old }
