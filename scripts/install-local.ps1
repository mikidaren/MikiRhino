#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $StagePath,
    [ValidateSet('8', '9')][string] $RhinoVersion = '8',
    [string] $InstallRoot
)
. "$PSScriptRoot/packaging-common.ps1"

$stage = [IO.Path]::GetFullPath($StagePath)
Test-PackageChecksums $stage
try {
    $info = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $stage 'package-info.json') | ConvertFrom-Json
    $valid = $info -is [pscustomobject] -and @($info.PSObject.Properties).Count -eq 4 -and
        ($info.format -is [int] -or $info.format -is [long]) -and $info.format -eq 1 -and
        $info.name -ceq 'miki-rhino' -and $info.version -is [string] -and
        $info.version -cmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$' -and
        $info.rhinoTarget -cin @('rh8', 'rh9')
} catch { Stop-Package 'incompatiblePackage' 'The staged package metadata is missing or malformed.' }
if (-not $valid -or ($info.rhinoTarget -eq 'rh9' -and $RhinoVersion -eq '8')) {
    Stop-Package 'incompatiblePackage' 'The staged package identity or Rhino target is incompatible.'
}
foreach ($required in @('MikiRhino.Plugin.rhp', 'LICENSE', 'THIRD-PARTY-NOTICES.YamlDotNet.txt', 'manifest.yml', 'YamlDotNet.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $required) -PathType Leaf)) { Stop-Package 'incompletePackage' 'The staged package lacks a required runtime or license file.' }
}
if (-not $InstallRoot) {
    if (-not (Test-PackageWindows) -or [string]::IsNullOrWhiteSpace($env:APPDATA)) {
        Stop-Package 'installRootRequired' 'Specify InstallRoot for a local test installation outside Windows.'
    }
    $InstallRoot = Join-Path $env:APPDATA "McNeel/Rhinoceros/packages/$RhinoVersion.0"
}
$root = [IO.Path]::GetFullPath($InstallRoot)
$package = Join-Path $root 'miki-rhino'
$target = Join-Path $package $info.version
Assert-NoPackageLink $target
Assert-NoPackageLink (Join-Path $package 'manifest.txt')
if ($target.StartsWith($stage + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    $stage.StartsWith($target + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $target -ieq $stage) {
    Stop-Package 'overlappingPaths' 'Staging and installation directories must not overlap.'
}
[IO.Directory]::CreateDirectory($package) | Out-Null
$suffix = [Guid]::NewGuid().ToString('N')
$incoming = Join-Path $package ".incoming-$suffix"
$backup = Join-Path $package ".backup-$suffix"
$selector = Join-Path $package ".manifest-$suffix"
$movedOld = $false
$movedNew = $false
try {
    [IO.Directory]::CreateDirectory($incoming) | Out-Null
    foreach ($file in Get-PackageFiles $stage) {
        Copy-PackageFile $file $incoming (Get-PackageRelativePath $stage $file)
    }
    # Verify the copied bytes again before changing an installed version.
    Test-PackageChecksums $incoming
    [IO.File]::WriteAllText($selector, $info.version + "`n", [Text.UTF8Encoding]::new($false))
    if (Test-Path -LiteralPath $target) {
        Get-PackageFiles $target | Out-Null
        [IO.Directory]::Move($target, $backup)
        $movedOld = $true
    }
    [IO.Directory]::Move($incoming, $target)
    $movedNew = $true
    Move-PackageFile $selector (Join-Path $package 'manifest.txt')
} catch {
    if ($movedNew) { Remove-Item -LiteralPath $target -Recurse -Force }
    if ($movedOld) { [IO.Directory]::Move($backup, $target) }
    if ($_.Exception.Message -match '\[package\.') { throw }
    Stop-Package 'installFailed' 'Installation failed and the previous version was retained. Close Rhino and retry.'
} finally {
    foreach ($temporary in @($incoming, $selector)) {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Recurse -Force }
    }
}
if ($movedOld) { Remove-Item -LiteralPath $backup -Recurse -Force }
Write-Host "Verified installation: $target. Restart Rhino to load it. [package.installed]"
return $target
