# Shared by the deploy script tests. Dot-source it in BeforeAll.

$DeployDir = Split-Path $PSScriptRoot -Parent

# One canned answer from the fake AWS CLI. $Match is a regex tested against
# the call's arguments joined by spaces ("ec2 describe-vpcs --filters ...").
# -Once: answer one call only, so a later call can get a different rule.
function Rule([string]$Match, $Out = $null, [int]$Exit = 0, [string]$Stderr = '', [switch]$Once) {
    [pscustomobject]@{ match = $Match; out = $Out; exit = $Exit; stderr = $Stderr; once = [bool]$Once; used = $false }
}

# Points common.ps1 at a fresh fake AWS CLI with these rules (first match wins).
# Also hides any real AWS sign-in, so a slip can't reach a real account.
function New-FakeAws([object[]]$Rules) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) "frontdesk-fake-aws-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory $dir | Out-Null
    $env:FAKE_AWS_LOG = Join-Path $dir 'calls.jsonl'
    $env:FAKE_AWS_RULES = Join-Path $dir 'rules.json'
    New-Item -ItemType File $env:FAKE_AWS_LOG | Out-Null
    Set-Content -Path $env:FAKE_AWS_RULES -Value (ConvertTo-Json -Depth 5 -InputObject @($Rules))
    $env:FRONTDESK_AWS_EXE = Join-Path $PSScriptRoot 'fake-aws.ps1'

    $env:AWS_CONFIG_FILE = Join-Path $dir 'no-config'
    $env:AWS_SHARED_CREDENTIALS_FILE = Join-Path $dir 'no-credentials'
    $env:AWS_EC2_METADATA_DISABLED = 'true'
    Remove-Item Env:AWS_PROFILE, Env:AWS_ACCESS_KEY_ID, Env:AWS_SECRET_ACCESS_KEY, Env:AWS_SESSION_TOKEN -ErrorAction SilentlyContinue
}

# Every call the fake received, in order: .line (the arguments) and .files
# (the contents of any file:// arguments).
function Get-AwsCalls {
    @(Get-Content $env:FAKE_AWS_LOG | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}

# The calls whose arguments match a regex. A single call comes back unwrapped,
# and 5.1 gives it no .Count: wrap the result in @() before using .Count or [0].
function Get-AwsCall([string]$Match) {
    @(Get-AwsCalls | Where-Object { $_.line -match $Match })
}

# Runs a script from backend/deploy (or a copy of one at $Path) with these
# parameters. Refuses to run one whose common.ps1 doesn't honour
# FRONTDESK_AWS_EXE, since that would call the real AWS CLI.
function Invoke-DeployScript([string]$Path, [hashtable]$Parameters = @{}) {
    $common = Join-Path (Split-Path $Path -Parent) 'common.ps1'
    if (-not (Select-String -Quiet -SimpleMatch 'FRONTDESK_AWS_EXE' $common)) {
        throw "$common doesn't use FRONTDESK_AWS_EXE; refusing to run $Path against the real AWS CLI."
    }
    if (-not $env:FRONTDESK_AWS_EXE) { throw 'Call New-FakeAws first.' }
    & $Path @Parameters
}
