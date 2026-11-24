param(
    [string]$ProjectRoot = (Split-Path -Parent $PSScriptRoot),
    # The rehearsal is a folder, not an archive. -Zip exists for the cases where a folder actually has
    # to travel as one file; the normal case is that a developer moves it into their own game directory
    # by hand, which is exactly why this script does not offer to do it.
    [switch]$Zip,
    # The NuGet package is a compile-time convenience for repositories on this machine; consumers bind
    # to the payload by sibling path, and a feed is deliberately on hold (MEMORY). So it is opt-in.
    [switch]$Nupkg,
    # Caller already built this exact Dev configuration.
    [switch]$NoBuild,
    [switch]$NoRestore,
    [string]$StageDir = 'dist/dev/FerriteLib'
)

if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Use pwsh 7+.' }
Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Dev channel: the thinnest artifact that can be staged. No identity gate, no archive, no package
# feed — those belong to the channels that publish. All the staging rules live in stage-package.ps1;
# this file decides only what a dev artifact is called and where it lands inside dist/.
#
# Boundary, deliberate and not to be automated away: this script writes nothing outside the repository,
# and specifically never touches the game's Mods directory. Placing a mod there is the developer's step.
# The convenient Windows shortcut — a junction or symlink from Mods/ into the repo — would make this
# repository's build output part of a machine-local layout that another developer cannot see, cannot
# reproduce from a clone, and on some setups cannot create without elevated privileges.

$root = [System.IO.Path]::GetFullPath($ProjectRoot)
$projectFile = Join-Path $root 'Source\FerriteLib.UiKit\FerriteLib.UiKit.csproj'
$stageDir = [IO.Path]::GetFullPath($StageDir, $root)

$restoreArgs = @(); if ($NoRestore) { $restoreArgs += '--no-restore' }
# Build the selected configuration in dist/build/Dev; staging never reads a shared build slot.
if (-not $NoBuild) {
    & dotnet build $projectFile -c Dev --no-incremental --nologo -v minimal @restoreArgs
    if ($LASTEXITCODE -ne 0) { throw 'Dev build failed.' }
}

# The label comes from the build axis, exactly like the artifact name in pack-release: one source for
# the number, or the folder and the DLL inside it can disagree.
Import-Module (Join-Path $PSScriptRoot 'Release.Identity.psm1')
$label = (Get-FerriteBuildAxis -ProjectFile $projectFile -Configuration Dev -Target RimWorld16) + '-dev'

$commit = (& git -C $root rev-parse HEAD).Trim()
$shortCommit = $commit.Substring(0, 12)
if ($NoBuild) {
    $inputDll = Join-Path $root 'dist/build/Dev/FerriteLib.UiKit.dll'
    $actual = [Diagnostics.FileVersionInfo]::GetVersionInfo($inputDll).ProductVersion
    if ($actual -notlike "*+$commit") { throw "NoBuild requires the Dev input built from current HEAD; found $actual" }
}
if ($LASTEXITCODE -ne 0 -or -not $shortCommit) { throw 'Cannot resolve the current commit for the dev label.' }

# A dev folder built from uncommitted work is normal; it just has to say so. The suffix is the reason
# an in-game report can be traced to a tree that no longer exists.
$dirty = @(& git -C $root status --porcelain --untracked-files=normal)
if ($LASTEXITCODE -ne 0) { throw 'git status failed; cannot label the dev artifact.' }
if ($dirty.Count -gt 0) { $shortCommit += '-dirty' }

$stageArgs = @{
    ProjectRoot  = $root
    StageDir     = $stageDir
    VersionLabel = $label
    BuildFlavor  = 'dev'
    CommitLabel  = $shortCommit
}
if ($Zip) { $stageArgs.CreateZip = $true }

& (Join-Path $PSScriptRoot 'stage-package.ps1') @stageArgs
if ($LASTEXITCODE -ne 0) { throw "stage-package failed with exit code $LASTEXITCODE." }

Write-Host "[pack-dev] staged folder -> $stageDir  (moving it into a game Mods directory is your step, not this script's)"

if ($Nupkg) {
    & dotnet pack $projectFile -c Release --nologo -v minimal @restoreArgs
    if ($LASTEXITCODE -ne 0) { throw 'dotnet pack failed.' }
    Write-Host "[pack-dev] nupkg -> $root\dist\package (not published anywhere; see MEMORY for why a feed is on hold)"
}
