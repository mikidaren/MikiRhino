param([string]$RuntimeRoot = $env:MIKIRHINO_IFC_RUNTIME)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# This script audits an external installation; it never downloads or bundles a runtime.
try {
    if ([string]::IsNullOrWhiteSpace($RuntimeRoot)) {
        $RuntimeRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'MikiRhino/runtimes/ifc'
    }
    $RuntimeRoot = [IO.Path]::GetFullPath($RuntimeRoot)
    if (-not [IO.Directory]::Exists($RuntimeRoot)) { throw 'ifc.runtimeMissing' }
    function Assert-NoLink([string]$Path) {
        $current = if ([IO.Directory]::Exists($Path)) { [IO.DirectoryInfo]::new($Path) } else { [IO.FileInfo]::new($Path) }
        while ($null -ne $current) {
            if ($current.LinkTarget -or ($current.Exists -and ($current.Attributes -band [IO.FileAttributes]::ReparsePoint))) { throw 'ifc.runtimeInvalid' }
            $current = if ($current -is [IO.DirectoryInfo]) { $current.Parent } else { $current.Directory }
        }
    }
    function Resolve-Entry([string]$Relative) {
        if ([string]::IsNullOrWhiteSpace($Relative) -or $Relative.Length -gt 4096 -or [IO.Path]::IsPathRooted($Relative) -or
            $Relative -match '[\\<>:"|?*\x00-\x1f]') { throw 'ifc.runtimeInvalid' }
        foreach ($part in $Relative.Split('/')) {
            if (-not $part -or $part -in '.', '..' -or $part.EndsWith('.') -or $part.EndsWith(' ') -or
                $part -match '^(?i:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9]|LPT[1-9])(\.|$)') { throw 'ifc.runtimeInvalid' }
        }
        $path = [IO.Path]::GetFullPath([IO.Path]::Combine($RuntimeRoot, $Relative))
        Assert-NoLink $path
        return $path
    }
    Assert-NoLink $RuntimeRoot
    $manifestPath = Join-Path $RuntimeRoot 'runtime-manifest.json'
    Assert-NoLink $manifestPath
    if (-not [IO.File]::Exists($manifestPath) -or ([IO.FileInfo]::new($manifestPath)).Length -gt 4194304) { throw 'ifc.runtimeInvalid' }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
    if ($manifest.schemaVersion -isnot [long] -or $manifest.schemaVersion -ne 1 -or
        $manifest.runtimeVersion -isnot [string] -or [string]::IsNullOrWhiteSpace($manifest.runtimeVersion) -or
        $manifest.geometryKernels -isnot [array] -or $manifest.files -isnot [array] -or $manifest.forbiddenModules -isnot [array] -or
        $manifest.licenseProfile -cne 'OCC-Only-Permissive-LGPL' -or $manifest.geometryKernels.Count -ne 1 -or
        $manifest.geometryKernels[0] -cne 'opencascade' -or $manifest.files.Count -lt 1 -or $manifest.files.Count -gt 50000 -or
        'cgal' -notin $manifest.forbiddenModules -or 'manifold' -notin $manifest.forbiddenModules) { throw 'ifc.runtimeInvalid' }
    $licenses = @('MIT','Apache-2.0','BSD-2-Clause','BSD-3-Clause','ISC','MPL-2.0','PSF-2.0','Zlib','BSL-1.0','OpenSSL','Unicode-3.0',
        'LGPL-2.1-only','LGPL-2.1-or-later','LGPL-3.0-only','LGPL-3.0-or-later')
    $declared = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $manifest.files) {
        if ($entry.relativePath -isnot [string] -or $entry.bytes -isnot [long] -or -not $declared.Add($entry.relativePath) -or $entry.relativePath -eq 'runtime-manifest.json' -or
            $entry.relativePath -match '(?i:cgal|manifold)' -or $entry.license -cnotin $licenses -or
            $entry.bytes -lt 0 -or $entry.sha256 -notmatch '^[0-9A-Fa-f]{64}$') { throw 'ifc.runtimeInvalid' }
        $path = Resolve-Entry $entry.relativePath
        $stream = [IO.FileStream]::new($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        try {
            if ($stream.Length -ne $entry.bytes) { throw 'ifc.runtimeInvalid' }
            $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))
            if ($hash -ine $entry.sha256) { throw 'ifc.runtimeInvalid' }
        } finally { $stream.Dispose() }
    }
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($RuntimeRoot)
    $count = 0
    while ($pending.Count -gt 0) {
        foreach ($path in [IO.Directory]::EnumerateFileSystemEntries($pending.Pop())) {
            Assert-NoLink $path
            if ([IO.Directory]::Exists($path)) { $pending.Push($path); continue }
            $relative = [IO.Path]::GetRelativePath($RuntimeRoot, $path).Replace('\','/')
            if ($relative -ceq 'runtime-manifest.json') { continue }
            if (-not $declared.Contains($relative) -or ++$count -gt 50000) { throw 'ifc.runtimeInvalid' }
        }
    }
    if ($count -ne $declared.Count) { throw 'ifc.runtimeInvalid' }
    $python = if ($manifest.ContainsKey('pythonExecutable')) { $manifest.pythonExecutable } else { 'python.exe' }
    $pythonPath = Resolve-Entry $python
    if (-not $declared.Contains($python) -or ([IO.FileInfo]::new($pythonPath)).Length -eq 0) { throw 'ifc.runtimeInvalid' }
    if ($manifest.ContainsKey('moduleSearchPaths') -and $null -ne $manifest.moduleSearchPaths -and $manifest.moduleSearchPaths -isnot [array]) { throw 'ifc.runtimeInvalid' }
    $modules = @(if ($manifest.ContainsKey('moduleSearchPaths') -and $null -ne $manifest.moduleSearchPaths) { $manifest.moduleSearchPaths } else { 'Lib/site-packages' })
    if ($modules.Count -lt 1 -or $modules.Count -gt 8) { throw 'ifc.runtimeInvalid' }
    foreach ($module in $modules) { if (-not [IO.Directory]::Exists((Resolve-Entry $module))) { throw 'ifc.runtimeInvalid' } }
    @{ available = $true; validated = $true; diagnosticKey = 'ifc.runtimeReady'; files = $count; licenseProfile = $manifest.licenseProfile } | ConvertTo-Json -Compress
    exit 0
} catch {
    $key = if ($_.Exception.Message -eq 'ifc.runtimeMissing') { 'ifc.runtimeMissing' } else { 'ifc.runtimeInvalid' }
    @{ available = [IO.Directory]::Exists($RuntimeRoot); validated = $false; diagnosticKey = $key } | ConvertTo-Json -Compress
    exit 1
}
