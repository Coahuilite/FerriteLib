param([Parameter(Mandatory)][string] $LiteralPath)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSScriptRoot 'Retirement.psm1')
Move-FerriteRetiredItem -LiteralPath $LiteralPath -ProjectRoot (Split-Path -Parent $PSScriptRoot) -Reason 'Existing verification fixture'
