#Requires -Version 5.1
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Test-PackageWindows {
    return [Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT
}

function Get-PackageRelativePath([string] $Root, [string] $Path) {
    # Avoid URI conversion: it can unescape literal '%' and '#' in package filenames.
    $prefix = [IO.Path]::GetFullPath($Root).TrimEnd([char[]]@([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar)) + [IO.Path]::DirectorySeparatorChar
    $fullPath = [IO.Path]::GetFullPath($Path)
    $comparison = if (Test-PackageWindows) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    if ($fullPath.Length -le $prefix.Length -or -not $fullPath.StartsWith($prefix, $comparison)) { Stop-Package 'unsafePath' 'The package path is outside its root.' }
    return $fullPath.Substring($prefix.Length).Replace('\', '/')
}

function Move-PackageFile([string] $Source, [string] $Destination) {
    Assert-NoPackageLink $Source
    Assert-NoPackageLink $Destination
    # File.Replace preserves atomic publication on .NET Framework as well as .NET 8.
    if ([IO.File]::Exists($Destination)) { [IO.File]::Replace($Source, $Destination, [NullString]::Value) }
    else { [IO.File]::Move($Source, $Destination) }
}

function Stop-Package([string] $Key, [string] $English) {
    throw [System.InvalidOperationException]::new("$English [package.$Key]")
}

function Assert-NoPackageLink([string] $Path) {
    $current = [IO.Path]::GetFullPath($Path)
    while ($current) {
        $entry = Get-Item -Force -LiteralPath $current -ErrorAction Ignore
        if ($null -ne $entry) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                Stop-Package 'unsafePath' 'Symbolic links and junctions are not allowed in package paths.'
            }
        }
        $current = [IO.Path]::GetDirectoryName($current)
    }
}

function Get-PackageFiles([string] $Root) {
    Assert-NoPackageLink $Root
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        Stop-Package 'missingDirectory' 'The package directory does not exist.'
    }
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push([IO.Path]::GetFullPath($Root))
    $files = [Collections.Generic.List[string]]::new()
    while ($pending.Count) {
        foreach ($entry in Get-ChildItem -Force -LiteralPath $pending.Pop()) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                Stop-Package 'unsafePath' 'Symbolic links and junctions are not allowed in packages.'
            }
            if ($entry.PSIsContainer) { $pending.Push($entry.FullName) }
            else { $files.Add($entry.FullName) }
        }
    }
    $files.Sort([StringComparer]::Ordinal)
    return $files.ToArray()
}

function Get-PackageChild([string] $Root, [string] $Relative) {
    # Use the Windows path rules on every OS because the payload is a Windows plugin.
    $badSegments = @($Relative.Split('/') | Where-Object {
            $_ -in @('', '.', '..') -or $_ -match '[. ]$' -or $_ -match '^(?i:con|prn|aux|nul|com[1-9\u00b9\u00b2\u00b3]|lpt[1-9\u00b9\u00b2\u00b3])(?:\.|$)'
        })
    if ([string]::IsNullOrWhiteSpace($Relative) -or $Relative -match '[\\:\x00-\x1f<>"|?*]' -or
        $Relative.StartsWith('/') -or $badSegments.Count -gt 0) {
        Stop-Package 'unsafePath' 'A package entry has an unsafe relative path.'
    }
    $result = [IO.Path]::GetFullPath([IO.Path]::Combine($Root, $Relative))
    Assert-NoPackageLink $result
    return $result
}

function Copy-PackageFile([string] $Source, [string] $Root, [string] $Relative) {
    Assert-NoPackageLink $Source
    $target = Get-PackageChild $Root $Relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    [IO.File]::Copy($Source, $target, $false)
}

function Write-PackageChecksums([string] $Root) {
    $lines = foreach ($file in Get-PackageFiles $Root) {
        $relative = Get-PackageRelativePath $Root $file
        if ($relative -ne 'SHA256SUMS') {
            Get-PackageChild $Root $relative | Out-Null
            '{0}  {1}' -f (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant(), $relative
        }
    }
    [IO.File]::WriteAllText((Join-Path $Root 'SHA256SUMS'), ($lines -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
}

function Test-PackageChecksums([string] $Root) {
    $files = @(Get-PackageFiles $Root)
    $checksums = Join-Path $Root 'SHA256SUMS'
    if (-not (Test-Path -LiteralPath $checksums -PathType Leaf)) {
        Stop-Package 'missingChecksums' 'The package has no SHA-256 checksum list.'
    }
    $expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($line in [IO.File]::ReadAllLines($checksums)) {
        if ($line -notmatch '^([a-fA-F0-9]{64})  (.+)$') {
            Stop-Package 'invalidChecksums' 'The SHA-256 checksum list is malformed.'
        }
        $hash, $relative = $Matches[1], $Matches[2]
        $path = Get-PackageChild $Root $relative
        if ($relative -ieq 'SHA256SUMS' -or -not $expected.Add($relative)) {
            Stop-Package 'invalidChecksums' 'The checksum list contains a duplicate or reserved entry.'
        }
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $hash) {
            Stop-Package 'checksumMismatch' 'A package file is missing or its SHA-256 checksum does not match.'
        }
    }
    foreach ($file in $files) {
        $relative = Get-PackageRelativePath $Root $file
        if ($relative -ne 'SHA256SUMS' -and -not $expected.Contains($relative)) {
            Stop-Package 'unexpectedFile' 'The package contains a file absent from its checksum list.'
        }
    }
    if ($files.Count -ne $expected.Count + 1) {
        Stop-Package 'invalidChecksums' 'The checksum list does not describe exactly one complete package.'
    }
}

function New-PackageZip([string] $Root, [string] $OutputPath) {
    $stream = [IO.File]::Open($OutputPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($file in Get-PackageFiles $Root) {
                $entry = $archive.CreateEntry((Get-PackageRelativePath $Root $file), [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
                $entry.ExternalAttributes = 0
                $input = [IO.File]::OpenRead($file)
                $output = $entry.Open()
                try { $input.CopyTo($output) } finally { $output.Dispose(); $input.Dispose() }
            }
        } finally { $archive.Dispose() }
    } finally { $stream.Dispose() }
}

function Invoke-PackageCommand([string] $Command, [string[]] $Arguments) {
    & $Command @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { Stop-Package 'commandFailed' 'A required build or packaging command failed; see its output above.' }
}
