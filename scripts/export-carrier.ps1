param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    [ValidateSet('RimWorld16', 'RimWorld17')][string]$Target = 'RimWorld16',
    [string]$BuildRoot = 'dist/build'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Explicit local delivery for consumers using the published mod layout as their HintPath.
# Ordinary builds, harnesses and packers never call this. This is neither a build nor publication.
$root = [IO.Path]::GetFullPath($ProjectRoot)
$buildDirectory = [IO.Path]::GetFullPath($BuildRoot, $root)
$buildPath = if ($Target -eq 'RimWorld16') { 'Release/FerriteLib.UiKit.dll' } else { 'Release/RimWorld17/FerriteLib.UiKit.dll' }
$source = Join-Path $buildDirectory $buildPath
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Build Release before exporting the carrier.' }
Import-Module (Join-Path $PSScriptRoot 'Release.Identity.psm1')
Import-Module (Join-Path $PSScriptRoot 'Retirement.psm1')
$metadata = Get-FerritePayloadMetadata -Path $source
if ($metadata.configuration -ne 'Release') { throw 'The export source must be a Release assembly.' }
$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'Source/FerriteLib.UiKit/FerriteLib.UiKit.csproj'
$identity = Get-FerriteProjectIdentity -ProjectFile $project -Configuration Release -Target $Target
Assert-FerritePayloadTarget -Metadata $metadata -Target $Target -Identity $identity
$game = $identity.FerriteGameVersion
$directory = Join-Path $root "$game/Assemblies"
$null = New-Item -ItemType Directory -Path $directory -Force
$fileName = 'FerriteLib.UiKit.dll'
$destination = Join-Path $directory $fileName
$reexport = Test-Path -LiteralPath $destination
$scratchName = '.carrier-' + [guid]::NewGuid().ToString('N')
if ($reexport) {
    # Keep the candidate out of Assemblies and give it the final basename. Move-Item can
    # then target the parent directory, without treating a contending leaf as a container.
    $dist = Join-Path $root 'dist'
    if ((Test-Path -LiteralPath $dist) -and
        ((Get-Item -LiteralPath $dist -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Carrier staging cannot follow a reparse point: '$dist'."
    }
    $scratch = Join-Path $dist $scratchName
    $null = New-Item -ItemType Directory -Path $scratch
    $candidate = Join-Path $scratch $fileName
} else {
    $candidate = Join-Path $directory ($scratchName + '.tmp')
    $scratch = $candidate
}
$keepCandidate = $false
try {
    Copy-Item -LiteralPath $source -Destination $candidate
    $hash = (Get-FileHash -LiteralPath $source).Hash
    if ((Get-FileHash -LiteralPath $candidate).Hash -ne $hash) { throw 'Carrier copy differs from build input.' }

    $keepCandidate = $true
    $retained = $null
    $manifest = $null
    $step = 'install the carrier'
    try {
        if ($reexport) {
            $step = 'retire the previous carrier'
            if (-not (Test-Path -LiteralPath $destination -PathType Leaf)) {
                throw "Expected a file at '$destination'."
            }
            $retained = New-FerriteRecoverySlot -LiteralPath $destination -ProjectRoot $root -Reason 'Previous carrier of an explicit export'
            if (-not $retained) { throw 'The previous carrier disappeared before retirement.' }
            $slot = [IO.Path]::GetDirectoryName($retained)
            $manifest = Join-Path $slot 'RESTORE-MANIFEST.json'
            Move-Item -LiteralPath $destination -Destination $slot -ErrorAction Stop

            $record = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json -AsHashtable
            if ($destination -cne $record.original_path -or $retained -cne $record.retained_path -or
                -not (Test-Path -LiteralPath $retained -PathType Leaf)) {
                throw 'The recovery manifest does not identify the retained carrier.'
            }
            Write-Host "[carrier] retained='$retained' manifest='$manifest'"

            $step = 'install the carrier'
            Move-Item -LiteralPath $candidate -Destination $directory -ErrorAction Stop
        } else {
            [IO.File]::Move($candidate, $destination)
        }
    } catch {
        $deliveryState = if (Test-Path -LiteralPath $destination -PathType Leaf) { 'file' }
            elseif (Test-Path -LiteralPath $destination -PathType Container) { 'directory' } else { 'absent' }
        $recoveryState = if ($retained) {
            "Retained path '$retained' (file present: $(Test-Path -LiteralPath $retained -PathType Leaf)); manifest '$manifest' (file present: $(Test-Path -LiteralPath $manifest -PathType Leaf))."
        } else { 'No recovery path was returned.' }
        throw "Could not ${step}: $($_.Exception.Message) Delivery '$destination': $deliveryState. Candidate '$candidate' (file present: $(Test-Path -LiteralPath $candidate -PathType Leaf)). $recoveryState"
    }
    $keepCandidate = $false
    $pdb = Join-Path $directory 'FerriteLib.UiKit.pdb'
    Move-FerriteRetiredItem -LiteralPath $pdb -ProjectRoot $root -Reason 'Superseded export debug symbols'
    $identity = [Diagnostics.FileVersionInfo]::GetVersionInfo($destination).ProductVersion
    Write-Host "[carrier] identity=$identity sha256=$hash mtime=$((Get-Item -LiteralPath $destination).LastWriteTimeUtc.ToString('o'))"
} finally {
    if (-not $keepCandidate) {
        Move-FerriteRetiredItem -LiteralPath $scratch -ProjectRoot $root -Reason 'Carrier export scratch'
    }
}
