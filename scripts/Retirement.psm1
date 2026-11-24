if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Use pwsh 7+.' }
# Retire only an explicitly selected output or synthetic fixture. The ordinary clone/runner
# defaults to its own ignored recovery directory; a managed run supplies its authorized root.
function New-FerriteRecoverySlot {
    param([Parameter(Mandatory)][string] $LiteralPath,
          [Parameter(Mandatory)][string] $ProjectRoot,
          [Parameter(Mandatory)][string] $Reason)
    $source = [IO.Path]::GetFullPath($LiteralPath)
    if (-not (Test-Path -LiteralPath $source)) { return }
    $recovery = if ($env:FERRITE_RETIRE_ROOT) { $env:FERRITE_RETIRE_ROOT } else { Join-Path $ProjectRoot 'dist/recovery' }
    $recovery = [IO.Path]::GetFullPath($recovery)
    if ([IO.Path]::GetPathRoot($source) -ne [IO.Path]::GetPathRoot($recovery)) {
        throw 'Retirement requires a same-volume recovery root.'
    }
    $relative = [IO.Path]::GetRelativePath($source, $recovery)
    if ($relative -eq '.' -or (!$relative.StartsWith('..' + [IO.Path]::DirectorySeparatorChar) -and $relative -ne '..')) {
        throw 'The recovery root cannot be inside the item being retired.'
    }
    foreach ($path in @($source, $recovery)) {
        for ($ancestor = $path; $ancestor; $ancestor = [IO.Path]::GetDirectoryName($ancestor)) {
            if ((Test-Path -LiteralPath $ancestor) -and
                ((Get-Item -LiteralPath $ancestor -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Retirement cannot follow a reparse point: $ancestor"
            }
        }
    }
    $slot = Join-Path $recovery ([guid]::NewGuid().ToString('N'))
    $destination = Join-Path $slot ([IO.Path]::GetFileName($source))
    $null = New-Item -ItemType Directory -Path $slot -ErrorAction Stop
    $pending = [Collections.Generic.Stack[System.IO.FileSystemInfo]]::new()
    $pending.Push((Get-Item -LiteralPath $source -Force -ErrorAction Stop))
    $files = @(while ($pending.Count -gt 0) {
        $item = $pending.Pop()
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Retirement cannot follow a reparse point: $($item.FullName)"
        }
        if ($item -is [IO.DirectoryInfo]) {
            foreach ($child in $item.EnumerateFileSystemInfos()) { $pending.Push($child) }
        } else {
            $relativeFile = [IO.Path]::GetRelativePath($source, $item.FullName)
            [ordered]@{
                original_path = $item.FullName
                retained_path = if ($relativeFile -eq '.') { $destination } else { Join-Path $destination $relativeFile }
                sha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256 -ErrorAction Stop).Hash.ToLowerInvariant()
                bytes = $item.Length
            }
        }
    })
    [long]$totalBytes = 0
    foreach ($entry in $files) { $totalBytes += $entry.bytes }
    $manifest = [ordered]@{
        original_path = $source
        retained_path = $destination
        reason = $Reason
        recorded_at_utc = [DateTime]::UtcNow.ToString('o')
        file_count = $files.Count
        total_bytes = $totalBytes
        files = $files
    } | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText((Join-Path $slot 'RESTORE-MANIFEST.json'), $manifest)
    $destination
}

function Move-FerriteRetiredItem {
    param([Parameter(Mandatory)][string] $LiteralPath,
          [Parameter(Mandatory)][string] $ProjectRoot,
          [Parameter(Mandatory)][string] $Reason)
    $destination = New-FerriteRecoverySlot @PSBoundParameters
    if ($destination) { Move-Item -LiteralPath $LiteralPath -Destination $destination -ErrorAction Stop }
}
function New-FerriteFixturePath {
    param([Parameter(Mandatory)][string] $ProjectRoot,
          [Parameter(Mandatory)][string] $Prefix, [string] $Suffix = '')
    $fixtureRoot = if ($env:FERRITE_FIXTURE_ROOT) { $env:FERRITE_FIXTURE_ROOT } else { Join-Path $ProjectRoot 'dist/fixtures' }
    $null = New-Item -ItemType Directory -Path $fixtureRoot -Force -ErrorAction Stop
    Join-Path $fixtureRoot ($Prefix + [guid]::NewGuid().ToString('N') + $Suffix)
}
Export-ModuleMember -Function New-FerriteRecoverySlot, Move-FerriteRetiredItem, New-FerriteFixturePath
