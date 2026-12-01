#Requires -Version 7.2
[CmdletBinding()]
param([string] $StagePath)
. "$PSScriptRoot/packaging-common.ps1"

$workspace = Join-Path ([IO.Path]::GetTempPath()) ('miki-package-tests-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($workspace) | Out-Null
$script:checks = 0
function Assert-PackageTest([bool] $Condition, [string] $Description) {
    if (-not $Condition) { throw "Packaging assertion failed: $Description" }
    $script:checks++
}
function Assert-PackageFailure([scriptblock] $Action, [string] $Key) {
    $failed = $false
    try { & $Action | Out-Null } catch {
        if (-not $_.Exception.Message.Contains("[package.$Key]", [StringComparison]::Ordinal)) { throw }
        $failed = $true
    }
    Assert-PackageTest $failed "Expected package.$Key rejection."
}
try {
    if (-not $StagePath) { $StagePath = & "$PSScriptRoot/build-yak.ps1" -OutputDir (Join-Path $workspace 'build') }
    $StagePath = [IO.Path]::GetFullPath($StagePath)
    Test-PackageChecksums $StagePath
    Assert-PackageTest (@(Get-ChildItem -LiteralPath $StagePath -File | Where-Object { $_.Name -match '^(?i:Rhino.*|Eto.*|Ed\.Eto.*|Grasshopper|GH_IO)\.dll$' }).Count -eq 0) 'Host assemblies must be excluded.'
    foreach ($name in @('MikiRhino.Core.dll', 'MikiRhino.Providers.dll', 'MikiRhino.Host.Abstractions.dll', 'MikiRhino.Agent.dll', 'MikiRhino.Skills.dll', 'YamlDotNet.dll')) {
        Assert-PackageTest (Test-Path -LiteralPath (Join-Path $StagePath $name) -PathType Leaf) "Missing private dependency $name."
    }
    $repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $notice = Join-Path $StagePath 'THIRD-PARTY-NOTICES.YamlDotNet.txt'
    Assert-PackageTest ((Get-FileHash -LiteralPath $notice).Hash -eq (Get-FileHash -LiteralPath (Join-Path $repo 'src/MikiRhino.Skills/THIRD-PARTY-NOTICES.YamlDotNet.txt')).Hash) 'The complete MIT notice must be preserved.'
    foreach ($skill in Get-PackageFiles (Join-Path $repo 'skills/builtin')) {
        $relative = [IO.Path]::GetRelativePath((Join-Path $repo 'skills/builtin'), $skill)
        Assert-PackageTest ((Get-FileHash -LiteralPath (Join-Path $StagePath "skills/builtin/$relative")).Hash -eq (Get-FileHash -LiteralPath $skill).Hash) "Built-in skill content must be preserved: $relative."
    }
    $zip1, $zip2 = (Join-Path $workspace 'one.zip'), (Join-Path $workspace 'two.zip')
    New-PackageZip $StagePath $zip1
    New-PackageZip $StagePath $zip2
    Assert-PackageTest ((Get-FileHash -LiteralPath $zip1).Hash -eq (Get-FileHash -LiteralPath $zip2).Hash) 'Identical staging must produce identical ZIP bytes.'
    $extracted = Join-Path $workspace 'extracted'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip1, $extracted)
    Test-PackageChecksums $extracted
    Assert-PackageTest (@(Get-PackageFiles $extracted).Count -eq @(Get-PackageFiles $StagePath).Count) 'The ZIP must contain the complete verified staging.'
    $install = Join-Path $workspace 'installed'
    $info = Get-Content -Raw -LiteralPath (Join-Path $StagePath 'package-info.json') | ConvertFrom-Json
    $rhinoVersion = if ($info.rhinoTarget -eq 'rh9') { '9' } else { '8' }
    $target = & "$PSScriptRoot/install-local.ps1" -StagePath $StagePath -InstallRoot $install -RhinoVersion $rhinoVersion
    Test-PackageChecksums $target
    Assert-PackageTest ([IO.File]::ReadAllText((Join-Path $install 'miki-rhino/manifest.txt')).Trim() -eq $info.version) 'Package Manager must select the installed version.'
    [IO.File]::WriteAllText((Join-Path $target 'obsolete.txt'), 'stale')
    & "$PSScriptRoot/install-local.ps1" -StagePath $StagePath -InstallRoot $install -RhinoVersion $rhinoVersion | Out-Null
    Assert-PackageTest (-not (Test-Path -LiteralPath (Join-Path $target 'obsolete.txt'))) 'An update must replace stale installation files.'
    $bad = Join-Path $workspace 'bad'
    Copy-Item -LiteralPath $StagePath -Destination $bad -Recurse
    $plugin = Join-Path $bad 'MikiRhino.Plugin.rhp'
    [IO.File]::AppendAllText($plugin, 'tampered')
    Assert-PackageFailure { & "$PSScriptRoot/install-local.ps1" -StagePath $bad -InstallRoot $install -RhinoVersion $rhinoVersion } 'checksumMismatch'
    Test-PackageChecksums $target
    [IO.File]::Copy((Join-Path $StagePath 'MikiRhino.Plugin.rhp'), $plugin, $true)
    [IO.File]::WriteAllText((Join-Path $bad 'unexpected.dll'), 'extra')
    Assert-PackageFailure { Test-PackageChecksums $bad } 'unexpectedFile'
    [IO.File]::Delete((Join-Path $bad 'unexpected.dll'))
    [IO.File]::Delete($plugin)
    Assert-PackageFailure { Test-PackageChecksums $bad } 'checksumMismatch'
    [IO.File]::Copy((Join-Path $StagePath 'MikiRhino.Plugin.rhp'), $plugin)
    $sums = Join-Path $bad 'SHA256SUMS'
    [IO.File]::WriteAllText($sums, ('0' * 64) + "  ../escape.dll`n")
    Assert-PackageFailure { Test-PackageChecksums $bad } 'unsafePath'
    [IO.File]::WriteAllText($sums, "invalid`n")
    Assert-PackageFailure { Test-PackageChecksums $bad } 'invalidChecksums'
    foreach ($path in @('../escape.dll', '/root.dll', 'C:/escape.dll', '\\server\share\escape.dll', 'file:stream', 'dir\file', 'dir//file', './file', 'dir/../file', 'CON.txt', 'dir/NUL', 'COM¹.txt', 'file.', "bad`nname")) {
        Assert-PackageFailure { Get-PackageChild $bad $path } 'unsafePath'
    }
    [IO.File]::Copy((Join-Path $StagePath 'SHA256SUMS'), $sums, $true)
    $firstLine = [IO.File]::ReadAllLines($sums)[0]
    [IO.File]::AppendAllText($sums, $firstLine + "`n")
    Assert-PackageFailure { Test-PackageChecksums $bad } 'invalidChecksums'
    [IO.File]::Copy((Join-Path $StagePath 'SHA256SUMS'), $sums, $true)
    $metadata = Join-Path $bad 'package-info.json'
    foreach ($invalidMetadata in @('{}', '{broken json')) {
        [IO.File]::WriteAllText($metadata, $invalidMetadata)
        Write-PackageChecksums $bad
        Assert-PackageFailure { & "$PSScriptRoot/install-local.ps1" -StagePath $bad -InstallRoot $install -RhinoVersion $rhinoVersion } 'incompatiblePackage'
    }
    [IO.File]::Copy((Join-Path $StagePath 'package-info.json'), $metadata, $true)
    [IO.File]::Copy((Join-Path $StagePath 'SHA256SUMS'), $sums, $true)
    $link = Join-Path $bad 'escape-link'
    $linkType = if ($IsWindows) { 'Junction' } else { 'SymbolicLink' }
    New-Item -ItemType $linkType -Path $link -Target $target | Out-Null
    try {
        Assert-PackageFailure { Test-PackageChecksums $bad } 'unsafePath'
        Assert-PackageFailure { Assert-NoPackageLink (Join-Path $link 'MikiRhino.Plugin.rhp') } 'unsafePath'
    } finally { Remove-Item -LiteralPath $link -Force }
    # A dangling link is still unsafe even though Test-Path reports false.
    $missing = Join-Path $workspace 'missing'
    [IO.Directory]::CreateDirectory($missing) | Out-Null
    New-Item -ItemType $linkType -Path $link -Target $missing | Out-Null
    [IO.Directory]::Delete($missing)
    try { Assert-PackageFailure { Assert-NoPackageLink $link } 'unsafePath' }
    finally { Remove-Item -LiteralPath $link -Force }
    Test-PackageChecksums $target
    Assert-PackageTest (@(Get-ChildItem -Force -LiteralPath (Join-Path $install 'miki-rhino') | Where-Object Name -like '.*').Count -eq 0) 'Installation temporary directories must be cleaned.'
    Write-Host "Packaging checks: $script:checks/$script:checks passed."
} finally {
    if (Test-Path -LiteralPath $workspace) { Remove-Item -LiteralPath $workspace -Recurse -Force }
}
