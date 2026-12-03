# Compatibility entry: the privacy audit is implemented only in privacy-audit.mjs.
[CmdletBinding()]
param(
    [switch]$FullHistory,
    [switch]$PrePush
)

if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Use pwsh 7+.' }
$node = Get-Command node -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (!$node) {
    [Console]::Error.WriteLine('Node.js is required for the privacy audit; node was not found on PATH.')
    exit 1
}

$nodeArgs = @()
if ($FullHistory) { $nodeArgs += '--full-history' }
if ($PrePush) { $nodeArgs += '--pre-push' }
$PSNativeCommandUseErrorActionPreference = $false
& $node.Source (Join-Path $PSScriptRoot 'privacy-audit.mjs') @nodeArgs
exit $LASTEXITCODE
