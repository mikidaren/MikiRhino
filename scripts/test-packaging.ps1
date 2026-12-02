#Requires -Version 5.1
[CmdletBinding()]
param([string] $StagePath, [string] $YakPath)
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
        if ($_.Exception.Message.IndexOf("[package.$Key]", [StringComparison]::Ordinal) -lt 0) { throw }
        $failed = $true
    }
    Assert-PackageTest $failed "Expected package.$Key rejection."
}
function Remove-PackageTestLink([string] $Path) {
    # PS 5.1 Remove-Item fails on live junctions. BCL deletion removes the
    # Windows reparse point without traversal; Unix dangling links need unlink.
    if (Test-PackageWindows) { [IO.Directory]::Delete($Path, $false) }
    else { Remove-Item -LiteralPath $Path -Force }
}
function Test-ToolbarPayload([string] $Root) {
    foreach ($name in @('MikiRhino.Plugin.rhp', 'MikiRhino.Plugin.rui')) {
        Assert-PackageTest (Test-Path -LiteralPath (Join-Path $Root $name) -PathType Leaf) "The plugin and toolbar must be adjacent at the package root: $name."
    }
    $toolbar = Join-Path $Root 'MikiRhino.Plugin.rui'
    [xml] $toolbarXml = Get-Content -Raw -Encoding UTF8 -LiteralPath $toolbar
    $buttons = @($toolbarXml.RhinoUI.tool_bars.tool_bar.tool_bar_item)
    $macros = @($toolbarXml.RhinoUI.macros.macro_item)
    Assert-PackageTest ($buttons.Count -eq 1 -and $macros.Count -eq 1) 'The default toolbar must expose exactly one main button.'
    Assert-PackageTest ($macros[0].script -ceq '! _MikiRhino') 'The only toolbar macro must toggle MikiRhino.'
    Assert-PackageTest ($toolbarXml.OuterXml -notmatch 'MCP Start|MCP Stop|Self Test') 'Developer commands must not appear in the default toolbar.'
    $hash = (Get-FileHash -LiteralPath $toolbar -Algorithm SHA256).Hash.ToLowerInvariant()
    $source = Join-Path $PSScriptRoot '../src/MikiRhino.Plugin/Resources/MikiRhino.Plugin.rui'
    Assert-PackageTest ($hash -ceq (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash.ToLowerInvariant()) 'The packaged toolbar must preserve the source RUI bytes.'
    $line = $hash + '  MikiRhino.Plugin.rui'
    Assert-PackageTest ([IO.File]::ReadAllLines((Join-Path $Root 'SHA256SUMS')) -ccontains $line) 'The SHA-256 manifest must cover the toolbar.'
    $badToolbar = Join-Path $workspace ('toolbar-' + [Guid]::NewGuid().ToString('N'))
    Copy-Item -LiteralPath $Root -Destination $badToolbar -Recurse
    $modified = Join-Path $badToolbar 'MikiRhino.Plugin.rui'
    [IO.File]::AppendAllText($modified, 'tampered')
    Assert-PackageFailure { Test-PackageChecksums $badToolbar } 'checksumMismatch'
    [IO.File]::Delete($modified)
    Assert-PackageFailure { Test-PackageChecksums $badToolbar } 'checksumMismatch'
}
function Test-ToolbarArchive([string] $ArchivePath, [string] $Root) {
    Assert-PackageTest (Test-Path -LiteralPath $ArchivePath -PathType Leaf) "The build must publish $ArchivePath."
    $sidecar = (Get-FileHash -LiteralPath $ArchivePath -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($ArchivePath)
    Assert-PackageTest ([IO.File]::ReadAllText($ArchivePath + '.sha256').TrimEnd("`r", "`n") -ceq $sidecar) 'The published archive checksum must match its bytes.'
    $hash = (Get-FileHash -LiteralPath (Join-Path $Root 'MikiRhino.Plugin.rui') -Algorithm SHA256).Hash.ToLowerInvariant()
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        foreach ($name in @('MikiRhino.Plugin.rhp', 'MikiRhino.Plugin.rui', 'SHA256SUMS')) {
            Assert-PackageTest (@($archive.Entries | Where-Object { $_.FullName -ceq $name }).Count -eq 1) "The archive must contain exactly one root entry: $name."
        }
        $stream = $archive.GetEntry('MikiRhino.Plugin.rui').Open()
        try { Assert-PackageTest ((Get-FileHash -InputStream $stream -Algorithm SHA256).Hash.ToLowerInvariant() -ceq $hash) 'The archived toolbar must preserve the staged RUI bytes.' }
        finally { $stream.Dispose() }
        $reader = [IO.StreamReader]::new($archive.GetEntry('SHA256SUMS').Open(), [Text.Encoding]::UTF8)
        try { $lines = $reader.ReadToEnd() -split '\r?\n' } finally { $reader.Dispose() }
        Assert-PackageTest ($lines -ccontains ($hash + '  MikiRhino.Plugin.rui')) 'The archived SHA-256 manifest must cover the archived toolbar.'
    } finally { $archive.Dispose() }
    # Yak may rewrite manifest.yml. The ZIP must preserve the complete local-install manifest;
    # both archive formats must preserve the toolbar and its declared checksum above.
    if ([IO.Path]::GetExtension($ArchivePath) -eq '.zip') {
        $extracted = Join-Path $workspace ('archive-' + [Guid]::NewGuid().ToString('N'))
        [IO.Compression.ZipFile]::ExtractToDirectory($ArchivePath, $extracted)
        Test-PackageChecksums $extracted
    }
}
function Test-IfcAudit {
    $runtime = Join-Path $workspace 'runtime %20 [brackets]'
    $shell = (Get-Process -Id $PID).Path
    function Assert-IfcResult([int] $ExitCode, [string] $Key) {
        $json = & $shell -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot/check-ifc-runtime.ps1" -RuntimeRoot $runtime
        Assert-PackageTest ($LASTEXITCODE -eq $ExitCode) "IFC audit expected exit $ExitCode and $Key; received ${LASTEXITCODE}: $json"
        $result = $json | ConvertFrom-Json
        Assert-PackageTest ($result.diagnosticKey -ceq $Key -and $result.validated -eq ($ExitCode -eq 0)) 'The IFC audit must preserve its validation result.'
    }
    Assert-IfcResult 1 'ifc.runtimeMissing'
    [IO.Directory]::CreateDirectory((Join-Path $runtime 'Lib/site-packages')) | Out-Null
    $python = Join-Path $runtime 'python.exe'
    [IO.File]::WriteAllText($python, 'audit fixture; never executed', [Text.UTF8Encoding]::new($false))
    $manifest = [ordered]@{
        schemaVersion = 1; runtimeVersion = 'test'; licenseProfile = 'OCC-Only-Permissive-LGPL'
        geometryKernels = @('opencascade'); forbiddenModules = @('cgal', 'manifold')
        files = @(@{ relativePath = 'python.exe'; bytes = ([IO.FileInfo]::new($python)).Length; sha256 = (Get-FileHash -LiteralPath $python).Hash; license = 'PSF-2.0' })
    }
    $manifestPath = Join-Path $runtime 'runtime-manifest.json'
    $validJson = $manifest | ConvertTo-Json -Depth 8 -Compress
    [IO.File]::WriteAllText($manifestPath, $validJson, [Text.UTF8Encoding]::new($false))
    Assert-IfcResult 0 'ifc.runtimeReady'
    foreach ($invalid in @(
        $validJson.Replace('"schemaVersion":1', '"schemaVersion":"1"'),
        $validJson.Replace('"schemaVersion":1', '"schemaVersion":1.0'),
        $validJson.Replace('"bytes":29', '"bytes":"29"'),
        $validJson.Replace('PSF-2.0', 'GPL-3.0-only'),
        $validJson.Replace('python.exe', '../python.exe'),
        $validJson.Replace($manifest.files[0].sha256, ('0' * 64)))) {
        [IO.File]::WriteAllText($manifestPath, $invalid, [Text.UTF8Encoding]::new($false))
        Assert-IfcResult 1 'ifc.runtimeInvalid'
    }
    [IO.File]::WriteAllText($manifestPath, $validJson, [Text.UTF8Encoding]::new($false))
    $extra = Join-Path $runtime 'unexpected.py'
    [IO.File]::WriteAllText($extra, 'undeclared')
    Assert-IfcResult 1 'ifc.runtimeInvalid'
    [IO.File]::Delete($extra)
    $runtimeLink = Join-Path $runtime 'linked'
    $linkType = if (Test-PackageWindows) { 'Junction' } else { 'SymbolicLink' }
    $linkTarget = Join-Path $workspace 'link-target'
    [IO.Directory]::CreateDirectory($linkTarget) | Out-Null
    New-Item -ItemType $linkType -Path $runtimeLink -Target $linkTarget | Out-Null
    try {
        Assert-IfcResult 1 'ifc.runtimeInvalid'
        [IO.Directory]::Delete($linkTarget)
        Assert-IfcResult 1 'ifc.runtimeInvalid'
    } finally { Remove-PackageTestLink $runtimeLink }
    Assert-PackageTest ($null -eq (Get-Item -LiteralPath $runtimeLink -Force -ErrorAction Ignore)) 'IFC audit cleanup must remove the dangling link entry.'
    Assert-IfcResult 0 'ifc.runtimeReady'
}
function Test-NpmLicenseGate {
    # Load the actual gate without executing the full release build inside this fixture.
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'verify-release.ps1'), [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw 'The release script must parse before testing its license gate.' }
    $definition = $ast.Find({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Test-NpmLicenses' }, $false)
    . ([scriptblock]::Create($definition.Extent.Text))
    $fixture = Join-Path $workspace 'npm-license'
    [IO.Directory]::CreateDirectory((Join-Path $fixture 'node_modules/test')) | Out-Null
    $lock = Join-Path $fixture 'package-lock.json'
    $installed = Join-Path $fixture 'node_modules/test/package.json'
    $valid = '{"packages":{"":{},"node_modules/test":{"license":"MIT","version":"1.0.0"}}}'
    [IO.File]::WriteAllText($lock, $valid, [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllText($installed, '{"license":"MIT","version":"1.0.0"}', [Text.UTF8Encoding]::new($false))
    Push-Location $fixture
    try {
        $report = Test-NpmLicenses 6>&1 | Out-String
        Assert-PackageTest ($report.Contains('(1 installed, 1 locked)')) 'The license gate must count dependencies while accepting npm empty root keys.'
        foreach ($scenario in @('forbidden', 'version', 'license', 'missing')) {
            [IO.File]::WriteAllText($lock, $valid, [Text.UTF8Encoding]::new($false))
            [IO.File]::WriteAllText($installed, '{"license":"MIT","version":"1.0.0"}', [Text.UTF8Encoding]::new($false))
            switch ($scenario) {
                'forbidden' { [IO.File]::WriteAllText($lock, $valid.Replace('MIT', 'GPL-3.0-only')); $expected = 'Unreviewed or disallowed npm license' }
                'version' { [IO.File]::WriteAllText($installed, '{"license":"MIT","version":"2.0.0"}'); $expected = 'Installed npm metadata differs' }
                'license' { [IO.File]::WriteAllText($installed, '{"license":"BSD-3-Clause","version":"1.0.0"}'); $expected = 'Installed npm metadata differs' }
                'missing' { [IO.File]::Delete($installed); $expected = 'Missing installed npm dependency' }
            }
            $rejected = $false
            try { Test-NpmLicenses } catch {
                if ($_.Exception.Message.IndexOf($expected, [StringComparison]::Ordinal) -lt 0) { throw }
                $rejected = $true
            }
            Assert-PackageTest $rejected "The npm $scenario gate must reject the fixture."
        }
        [IO.File]::WriteAllText($lock, $valid.Replace('"license":"MIT"', '"optional":true,"license":"MIT"'))
        $report = Test-NpmLicenses 6>&1 | Out-String
        Assert-PackageTest ($report.Contains('(0 installed, 1 locked)')) 'An absent optional dependency must retain its existing treatment.'
    } finally { Pop-Location }
}
try {
    $literalRoot = Join-Path $workspace 'literal %20 [brackets] #'
    $literalName = 'file %20 # ' + [char]0x5bc6 + '.txt'
    [IO.Directory]::CreateDirectory($literalRoot) | Out-Null
    $literalFile = Join-Path $literalRoot $literalName
    [IO.File]::WriteAllText($literalFile, 'verified')
    Assert-PackageTest ((Get-PackageRelativePath $literalRoot $literalFile) -ceq $literalName) 'Relative paths must preserve percent signs, spaces, brackets, hashes and Unicode.'
    Assert-PackageFailure { Get-PackageRelativePath $literalRoot ($literalRoot + '-sibling/file') } 'unsafePath'
    Assert-PackageFailure { Get-PackageRelativePath $literalRoot $literalRoot } 'unsafePath'
    Assert-PackageFailure { Get-PackageRelativePath $literalRoot ($literalRoot + [IO.Path]::DirectorySeparatorChar) } 'unsafePath'
    $replacement = Join-Path $literalRoot 'replacement'
    [IO.File]::WriteAllText($replacement, 'updated')
    Move-PackageFile $replacement $literalFile
    Assert-PackageTest ([IO.File]::ReadAllText($literalFile) -ceq 'updated') 'Replacement must publish the new bytes.'
    Assert-PackageTest (-not [IO.File]::Exists($replacement)) 'Replacement must consume its source.'
    $fresh = Join-Path $literalRoot 'fresh'
    Move-PackageFile $literalFile $fresh
    Assert-PackageTest ([IO.File]::ReadAllText($fresh) -ceq 'updated') 'Moving to a new path must preserve bytes.'
    Test-IfcAudit
    Test-NpmLicenseGate
    if (-not $StagePath) {
        $stages = @()
        foreach ($rhinoTarget in @('rh8', 'rh9')) {
            $builtStage = & "$PSScriptRoot/build-yak.ps1" -RhinoTarget $rhinoTarget -YakPath $YakPath -OutputDir (Join-Path $workspace 'build')
            Test-PackageChecksums $builtStage
            Test-ToolbarPayload $builtStage
            $builtInfo = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $builtStage 'package-info.json') | ConvertFrom-Json
            Assert-PackageTest ($builtInfo.rhinoTarget -ceq $rhinoTarget) 'Each build must preserve the requested Rhino target.'
            $archiveRoot = Split-Path -Parent $builtStage
            Test-ToolbarArchive (Join-Path $archiveRoot "miki-rhino-$($builtInfo.version)-$rhinoTarget-win.zip") $builtStage
            if ($YakPath) {
                $pattern = '^miki-rhino-' + [regex]::Escape($builtInfo.version) + '-' + $rhinoTarget + '(?:_[0-9]+)?-win\.yak$'
                $packages = @(Get-ChildItem -LiteralPath $archiveRoot -File | Where-Object { $_.Name -cmatch $pattern })
                Assert-PackageTest ($packages.Count -eq 1) "Yak must publish one package for $rhinoTarget."
                Test-ToolbarArchive $packages[0].FullName $builtStage
            }
            $stages += $builtStage
        }
        $StagePath = $stages[0]
    } else { Test-ToolbarPayload ([IO.Path]::GetFullPath($StagePath)) }
    $StagePath = [IO.Path]::GetFullPath($StagePath)
    Test-PackageChecksums $StagePath
    Assert-PackageTest (@(Get-ChildItem -LiteralPath $StagePath -File | Where-Object { $_.Name -match '^(?i:Rhino.*|Eto.*|Ed\.Eto.*|Grasshopper|GH_IO)\.dll$' }).Count -eq 0) 'Host assemblies must be excluded.'
    foreach ($name in @('MikiRhino.Core.dll', 'MikiRhino.Providers.dll', 'MikiRhino.Host.Abstractions.dll', 'MikiRhino.Agent.dll', 'MikiRhino.Skills.dll', 'MikiRhino.Tools.Toolkit.dll', 'YamlDotNet.dll')) {
        Assert-PackageTest (Test-Path -LiteralPath (Join-Path $StagePath $name) -PathType Leaf) "Missing private dependency $name."
    }
    $repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    $notice = Join-Path $StagePath 'THIRD-PARTY-NOTICES.YamlDotNet.txt'
    Assert-PackageTest ((Get-FileHash -LiteralPath $notice).Hash -eq (Get-FileHash -LiteralPath (Join-Path $repo 'src/MikiRhino.Skills/THIRD-PARTY-NOTICES.YamlDotNet.txt')).Hash) 'The complete MIT notice must be preserved.'
    foreach ($collection in @('builtin', 'parametric', 'packs')) {
        $skills = Join-Path $repo "skills/$collection"
        foreach ($skill in Get-PackageFiles $skills) {
            $relative = Get-PackageRelativePath $skills $skill
            Assert-PackageTest ((Get-FileHash -LiteralPath (Join-Path $StagePath "skills/$collection/$relative")).Hash -eq (Get-FileHash -LiteralPath $skill).Hash) "Packaged skill content must be preserved: $collection/$relative."
        }
    }
    foreach ($pack in @('panelize', 'diagram', 'cad-clean', 'terrain')) {
        Assert-PackageTest (Test-Path -LiteralPath (Join-Path $StagePath "skills/packs/$pack/SKILL.md") -PathType Leaf) "Missing AEC toolkit pack $pack."
    }
    foreach ($slug in @('twisted-tower', 'solar-courtyard', 'waffle-canopy', 'adaptive-facade')) {
        foreach ($asset in @('SKILL.md', 'recipe.json', "$slug.ghx")) {
            Assert-PackageTest (Test-Path -LiteralPath (Join-Path $StagePath "skills/parametric/$slug/$asset") -PathType Leaf) "Missing parametric asset $slug/$asset."
        }
    }
    $zip1, $zip2 = (Join-Path $workspace 'one.zip'), (Join-Path $workspace 'two.zip')
    New-PackageZip $StagePath $zip1
    New-PackageZip $StagePath $zip2
    Assert-PackageTest ((Get-FileHash -LiteralPath $zip1).Hash -eq (Get-FileHash -LiteralPath $zip2).Hash) 'Identical staging must produce identical ZIP bytes.'
    $extracted = Join-Path $workspace 'extracted'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip1, $extracted)
    Test-PackageChecksums $extracted
    Assert-PackageTest (@(Get-PackageFiles $extracted).Count -eq @(Get-PackageFiles $StagePath).Count) 'The ZIP must contain the complete verified staging.'
    foreach ($textFile in @('SHA256SUMS', 'package-info.json')) {
        $bytes = [IO.File]::ReadAllBytes((Join-Path $StagePath $textFile))
        Assert-PackageTest (-not ($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191)) 'Package metadata must be UTF-8 without a BOM.'
    }
    $install = Join-Path $workspace 'installed %20 [brackets] #'
    $info = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $StagePath 'package-info.json') | ConvertFrom-Json
    $rhinoVersion = if ($info.rhinoTarget -eq 'rh9') { '9' } else { '8' }
    $target = & "$PSScriptRoot/install-local.ps1" -StagePath $StagePath -InstallRoot $install -RhinoVersion $rhinoVersion
    Test-PackageChecksums $target
    Assert-PackageTest ((Get-FileHash -LiteralPath (Join-Path $target 'MikiRhino.Plugin.rui')).Hash -ceq (Get-FileHash -LiteralPath (Join-Path $StagePath 'MikiRhino.Plugin.rui')).Hash) 'Local installation must preserve the toolbar beside the plugin.'
    Assert-PackageTest ([IO.File]::ReadAllText((Join-Path $install 'miki-rhino/manifest.txt')).Trim() -eq $info.version) 'Package Manager must select the installed version.'
    [IO.File]::WriteAllText((Join-Path $target 'obsolete.txt'), 'stale')
    & "$PSScriptRoot/install-local.ps1" -StagePath $StagePath -InstallRoot $install -RhinoVersion $rhinoVersion | Out-Null
    Assert-PackageTest (-not (Test-Path -LiteralPath (Join-Path $target 'obsolete.txt'))) 'An update must replace stale installation files.'
    $selector = Join-Path $install 'miki-rhino/manifest.txt'
    $retained = Join-Path $target 'retained.txt'
    [IO.File]::WriteAllText($retained, 'previous installation')
    [IO.File]::Delete($selector)
    [IO.Directory]::CreateDirectory($selector) | Out-Null
    try {
        Assert-PackageFailure { & "$PSScriptRoot/install-local.ps1" -StagePath $StagePath -InstallRoot $install -RhinoVersion $rhinoVersion } 'installFailed'
        Assert-PackageTest ([IO.File]::ReadAllText($retained) -ceq 'previous installation') 'Selector publication failure must restore the complete previous installation.'
    } finally {
        [IO.Directory]::Delete($selector)
        [IO.File]::WriteAllText($selector, $info.version + "`n", [Text.UTF8Encoding]::new($false))
        [IO.File]::Delete($retained)
    }
    $bad = Join-Path $workspace 'bad'
    Copy-Item -LiteralPath $StagePath -Destination $bad -Recurse
    $toolbar = Join-Path $bad 'MikiRhino.Plugin.rui'
    [IO.File]::AppendAllText($toolbar, 'tampered')
    Assert-PackageFailure { & "$PSScriptRoot/install-local.ps1" -StagePath $bad -InstallRoot $install -RhinoVersion $rhinoVersion } 'checksumMismatch'
    Test-PackageChecksums $target
    [IO.File]::Delete($toolbar)
    Assert-PackageFailure { & "$PSScriptRoot/install-local.ps1" -StagePath $bad -InstallRoot $install -RhinoVersion $rhinoVersion } 'checksumMismatch'
    Test-PackageChecksums $target
    [IO.File]::Copy((Join-Path $StagePath 'MikiRhino.Plugin.rui'), $toolbar)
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
    foreach ($path in @('../escape.dll', '/root.dll', 'C:/escape.dll', '\\server\share\escape.dll', 'file:stream', 'dir\file', 'dir//file', './file', 'dir/../file', 'CON.txt', 'dir/NUL', ('COM' + [char]0x00b9 + '.txt'), 'file.', "bad`nname")) {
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
    $linkType = if (Test-PackageWindows) { 'Junction' } else { 'SymbolicLink' }
    $linkTargetFile = Join-Path $StagePath 'MikiRhino.Plugin.rhp'
    $linkTargetHash = (Get-FileHash -LiteralPath $linkTargetFile).Hash
    New-Item -ItemType $linkType -Path $link -Target $StagePath | Out-Null
    try {
        Assert-PackageFailure { Test-PackageChecksums $bad } 'unsafePath'
        Assert-PackageFailure { Assert-NoPackageLink (Join-Path $link 'MikiRhino.Plugin.rhp') } 'unsafePath'
    } finally { Remove-PackageTestLink $link }
    Assert-PackageTest ($null -eq (Get-Item -LiteralPath $link -Force -ErrorAction Ignore)) 'Cleanup must remove the live link entry.'
    Assert-PackageTest ((Get-FileHash -LiteralPath $linkTargetFile).Hash -ceq $linkTargetHash) 'Removing a live link must preserve the target bytes.'
    Test-PackageChecksums $StagePath
    # A dangling link is still unsafe even though Test-Path reports false.
    $missing = Join-Path $workspace 'missing'
    [IO.Directory]::CreateDirectory($missing) | Out-Null
    New-Item -ItemType $linkType -Path $link -Target $missing | Out-Null
    [IO.Directory]::Delete($missing)
    try { Assert-PackageFailure { Assert-NoPackageLink $link } 'unsafePath' }
    finally { Remove-PackageTestLink $link }
    Assert-PackageTest ($null -eq (Get-Item -LiteralPath $link -Force -ErrorAction Ignore)) 'Cleanup must remove the dangling link entry.'
    Test-PackageChecksums $target
    Assert-PackageTest (@(Get-ChildItem -Force -LiteralPath (Join-Path $install 'miki-rhino') | Where-Object Name -like '.*').Count -eq 0) 'Installation temporary directories must be cleaned.'
    Write-Host "Packaging checks: $script:checks/$script:checks passed."
} finally {
    if (Test-Path -LiteralPath $workspace) { Remove-Item -LiteralPath $workspace -Recurse -Force }
}
