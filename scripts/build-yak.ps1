#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('rh8', 'rh9')][string] $RhinoTarget = 'rh8',
    [string] $YakPath,
    [string] $OutputDir = 'artifacts/yak'
)
. "$PSScriptRoot/packaging-common.ps1"

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output = [IO.Path]::GetFullPath([IO.Path]::Combine($repo, $OutputDir))
Assert-NoPackageLink $output
if ($YakPath) {
    $YakPath = [IO.Path]::GetFullPath($YakPath)
    Assert-NoPackageLink $YakPath
    if (-not (Test-Path -LiteralPath $YakPath -PathType Leaf)) { Stop-Package 'missingYak' 'The specified Yak executable does not exist.' }
}
[IO.Directory]::CreateDirectory($output) | Out-Null
$work = Join-Path $output ('.build-' + [Guid]::NewGuid().ToString('N'))
$stage = Join-Path $work 'stage'
[IO.Directory]::CreateDirectory($stage) | Out-Null
try {
    Push-Location (Join-Path $repo 'ui')
    try {
        $nodeVersion = & node --version
        if ($LASTEXITCODE -ne 0 -or $nodeVersion -notmatch '^v(\d+)\.' -or [int]$Matches[1] -lt 22) { Stop-Package 'nodeVersion' 'Packaging requires Node.js 22 or newer.' }
        Invoke-PackageCommand 'npm' @('ci')
        Invoke-PackageCommand 'npm' @('run', 'build')
    } finally { Pop-Location }
    $built = Join-Path $work 'compiled'
    Invoke-PackageCommand 'dotnet' @('build', (Join-Path $repo 'src/MikiRhino.Plugin/MikiRhino.Plugin.csproj'), '-m:1', '-c', 'Release', "-p:RhinoTarget=$RhinoTarget", '-o', $built)
    # Host-supplied assemblies must never shadow Rhino's own runtime. No native dependencies are used.
    foreach ($file in Get-ChildItem -LiteralPath $built -File) {
        if ($file.Name -match '^(?i:Rhino.*|Eto.*|Ed\.Eto.*|Grasshopper|GH_IO)\.dll$') { continue }
        if ($file.Extension -eq '.dll') {
            [Reflection.AssemblyName]::GetAssemblyName($file.FullName) | Out-Null
            Copy-PackageFile $file.FullName $stage $file.Name
        }
    }
    foreach ($name in @('MikiRhino.Plugin.rhp', 'MikiRhino.Plugin.rui', 'MikiRhino.Plugin.deps.json', 'MikiRhino.Plugin.runtimeconfig.json')) {
        Copy-PackageFile (Join-Path $built $name) $stage $name
    }
    foreach ($collection in @('builtin', 'parametric', 'packs')) {
        $skills = Join-Path $repo "skills/$collection"
        foreach ($file in Get-PackageFiles $skills) {
            Copy-PackageFile $file $stage ("skills/$collection/" + (Get-PackageRelativePath $skills $file))
        }
    }
    Copy-PackageFile (Join-Path $repo 'LICENSE') $stage 'LICENSE'
    Copy-PackageFile (Join-Path $repo 'src/MikiRhino.Skills/THIRD-PARTY-NOTICES.YamlDotNet.txt') $stage 'THIRD-PARTY-NOTICES.YamlDotNet.txt'
    Copy-PackageFile (Join-Path $repo 'rhino-package/manifest.yml') $stage 'manifest.yml'
    [xml] $project = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $repo 'src/MikiRhino.Plugin/MikiRhino.Plugin.csproj')
    $version = [string] $project.Project.PropertyGroup.Version
    $manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $stage 'manifest.yml')
    if ($version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$' -or $manifest -notmatch "(?m)^version: $([regex]::Escape($version))\r?$" -or $manifest -notmatch '(?m)^name: miki-rhino\r?$') {
        Stop-Package 'manifestMismatch' 'The package manifest name or version does not match the plugin project.'
    }
    $info = [ordered]@{ format = 1; name = 'miki-rhino'; version = $version; rhinoTarget = $RhinoTarget }
    [IO.File]::WriteAllText((Join-Path $stage 'package-info.json'), ($info | ConvertTo-Json -Compress) + "`n", [Text.UTF8Encoding]::new($false))
    Write-PackageChecksums $stage
    Test-PackageChecksums $stage
    $name = "miki-rhino-$version-$RhinoTarget-win"
    $zip = Join-Path $work "$name.zip"
    New-PackageZip $stage $zip
    if ($YakPath) {
        # Yak may add manifest metadata inside its archive; preserve the verified local-install staging.
        $yakStage = Join-Path $work 'yak'
        Copy-Item -LiteralPath $stage -Destination $yakStage -Recurse
        Push-Location $yakStage
        try { Invoke-PackageCommand $YakPath @('build', '--platform', 'win') } finally { Pop-Location }
        $packages = @(Get-ChildItem -LiteralPath $yakStage -Filter '*.yak' -File)
        if ($packages.Count -ne 1) { Stop-Package 'missingYakOutput' 'Yak did not create exactly one package.' }
        [IO.File]::Move($packages[0].FullName, (Join-Path $work $packages[0].Name))
    }
    $destination = Join-Path $output $RhinoTarget
    Assert-NoPackageLink $destination
    if (Test-Path -LiteralPath $destination) {
        Get-PackageFiles $destination | Out-Null
        Remove-Item -LiteralPath $destination -Recurse -Force
    }
    [IO.Directory]::Move($stage, $destination)
    foreach ($archive in Get-ChildItem -LiteralPath $work -File) {
        $target = Join-Path $output $archive.Name
        Assert-NoPackageLink $target
        Assert-NoPackageLink "$target.sha256"
        Move-PackageFile $archive.FullName $target
        [IO.File]::WriteAllText("$target.sha256", (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant() + "  " + $archive.Name + "`n", [Text.UTF8Encoding]::new($false))
    }
    Write-Host "Verified staging: $destination [package.built]"
    return $destination
} finally {
    if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force }
}
