#Requires -Version 7.2
[CmdletBinding()]
param()
. "$PSScriptRoot/packaging-common.ps1"

function Test-NpmLicenses {
    $lock = Get-Content -Raw -LiteralPath 'package-lock.json' | ConvertFrom-Json -AsHashtable
    $installedCount = 0
    foreach ($entry in $lock.packages.GetEnumerator()) {
        if ($entry.Key -eq '') { continue }
        $license = $entry.Value['license']
        if ($license -cnotin @('MIT','MIT-0','Apache-2.0','BSD-2-Clause','BSD-3-Clause','ISC')) {
            throw "Unreviewed or disallowed npm license for $($entry.Key)."
        }
        $metadata = Join-Path $entry.Key 'package.json'
        if (Test-Path -LiteralPath $metadata -PathType Leaf) {
            $installed = Get-Content -Raw -LiteralPath $metadata | ConvertFrom-Json -AsHashtable
            if ($installed['license'] -cne $license -or $installed['version'] -cne $entry.Value['version']) {
                throw "Installed npm metadata differs from the lockfile for $($entry.Key)."
            }
            $installedCount++
        } elseif (-not $entry.Value['optional']) { throw "Missing installed npm dependency: $($entry.Key)." }
    }
    Write-Host "npm dependency license gate passed ($installedCount installed, $($lock.packages.Count - 1) locked)."
}

function Test-RestoredLicenses([string[]] $Projects, [string] $Target, [xml] $Plugin) {
    $seen = @{}
    $sdk = @($Plugin.Project.ItemGroup.PackageReference | Where-Object {
        $_.Include -eq 'RhinoCommon' -and $_.Condition.Contains("'$Target'") -and $_.ExcludeAssets -eq 'runtime'
    })
    if ($sdk.Count -ne 1) { throw "Missing reference-only Rhino SDK for $Target." }
    foreach ($project in $Projects) {
        $directory = Split-Path -Parent $project
        $assets = Get-Content -Raw -LiteralPath (Join-Path $directory 'obj/project.assets.json') | ConvertFrom-Json -AsHashtable
        foreach ($entry in $assets.libraries.GetEnumerator()) {
            if ($entry.Value.type -ne 'package' -or $seen.ContainsKey($entry.Key)) { continue }
            $seen[$entry.Key] = $true
            if ($entry.Key -ceq "RhinoCommon/$($sdk[0].Version)") { continue }
            $root = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $entry.Value.path } |
                Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
            $spec = @(Get-ChildItem -LiteralPath $root -File -Filter '*.nuspec')
            if ($spec.Count -ne 1) { throw "Missing package metadata for $($entry.Key)." }
            [xml] $metadata = Get-Content -Raw -LiteralPath $spec[0].FullName
            $license = $metadata.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='license']")
            if ($license -and $license.GetAttribute('type') -eq 'expression' -and
                $license.InnerText -cin @('MIT','Apache-2.0','BSD-2-Clause','BSD-3-Clause','ISC')) { continue }
            # Older test dependencies predate SPDX metadata. Match the exact historical package and its declared license.
            $url = $metadata.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='licenseUrl']")
            if (-not $license -and $url) {
                if ($entry.Key -ceq 'xunit.abstractions/2.0.3' -and $url.InnerText -ceq 'https://raw.githubusercontent.com/xunit/xunit/master/license.txt') { continue }
                if ($entry.Key -ceq 'System.Reflection.Metadata/1.6.0' -and $url.InnerText -ceq 'https://github.com/dotnet/corefx/blob/master/LICENSE.TXT' -and
                    (Get-Content -LiteralPath (Join-Path $root 'LICENSE.TXT') -TotalCount 1) -ceq 'The MIT License (MIT)') { continue }
            }
            throw "Unreviewed or disallowed dependency license for $($entry.Key)."
        }
    }
    Write-Host "$Target dependency license gate passed ($($seen.Count) resolved packages, including the host SDK)."
}

Push-Location (Join-Path $PSScriptRoot '..')
try {
    [xml] $plugin = Get-Content -Raw -LiteralPath 'src/MikiRhino.Plugin/MikiRhino.Plugin.csproj'
    $manifest = Get-Content -Raw -LiteralPath 'rhino-package/manifest.yml'
    $version = [regex]::Escape([string]$plugin.Project.PropertyGroup.Version)
    if ($manifest -notmatch '(?m)^name: miki-rhino\r?$' -or $manifest -notmatch "(?m)^version: $version\r?$") { throw 'Manifest identity mismatch.' }
    foreach ($notice in @('LICENSE','src/MikiRhino.Skills/THIRD-PARTY-NOTICES.YamlDotNet.txt')) {
        if ([string]::IsNullOrWhiteSpace((Get-Content -Raw -LiteralPath $notice))) { throw "Empty license notice: $notice" }
    }
    Push-Location ui
    try {
        if ((& node --version) -notmatch '^v22\.') { throw 'Node.js 22 is required.' }
        Invoke-PackageCommand npm @('ci')
        Test-NpmLicenses
        foreach ($command in @('typecheck','test','build')) { Invoke-PackageCommand npm @('run',$command) }
        $files = @(Get-ChildItem -LiteralPath dist -Force)
        if ($files.Count -ne 1 -or $files[0].Name -cne 'index.html' -or $files[0].PSIsContainer -or $files[0].Length -eq 0) {
            throw 'Expected a freshly built single-file dist/index.html.'
        }
        Invoke-PackageCommand node @('--input-type=module','-e','import {readFileSync} from "node:fs"; import {gzipSync} from "node:zlib"; if (gzipSync(readFileSync("dist/index.html")).length >= 150000) throw Error("UI gzip budget exceeded");')
    } finally { Pop-Location }
    $projects = @(Select-String -LiteralPath 'MikiRhino.sln' -Pattern '^Project\(.*?\) = ".*?", "([^"]+\.csproj)"' |
        ForEach-Object { $_.Matches[0].Groups[1].Value.Replace('\', '/') })
    if ($projects.Count -eq 0) { throw 'Solution has no projects.' }
    foreach ($target in @('rh8','rh9')) {
        $property = "-p:RhinoTarget=$target"
        Invoke-PackageCommand dotnet @('restore','MikiRhino.sln','-m:1',$property)
        Test-RestoredLicenses $projects $target $plugin
        Invoke-PackageCommand dotnet @('build','MikiRhino.sln','-m:1','-c','Release','--no-restore','-warnaserror',$property)
        $assemblyPath = (Resolve-Path 'src/MikiRhino.Plugin/bin/Release/net8.0-windows/MikiRhino.Plugin.rhp').Path
        $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($assemblyPath))
        $embedded = $assembly.GetManifestResourceStream('MikiRhino.Plugin.Panel.html')
        if ($null -eq $embedded) { throw "Missing embedded panel for $target." }
        try {
            if ((Get-FileHash -InputStream $embedded).Hash -cne (Get-FileHash -LiteralPath 'ui/dist/index.html').Hash) {
                throw "Embedded panel differs from the freshly built UI for $target."
            }
        } finally { $embedded.Dispose() }
        Invoke-PackageCommand dotnet @('test','MikiRhino.sln','-m:1','-c','Release','--no-build','--verbosity','normal',$property)
    }
    Invoke-PackageCommand dotnet @('run','--project','src/MikiRhino.Benchmarks','-c','Release','--no-build','--','--offline')
} finally { Pop-Location }
