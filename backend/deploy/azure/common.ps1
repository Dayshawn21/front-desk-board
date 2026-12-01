# Shared by the Azure deploy and teardown scripts. Dot-source it after
# setting $Location.

$ErrorActionPreference = 'Stop'

$ResourceGroup = 'front-desk-board'
$PlanName = 'front-desk-board-free'
$TagValue = 'project=front-desk-board'

$AzExe = (Get-Command az -ErrorAction SilentlyContinue).Source
if (-not $AzExe) { $AzExe = 'C:\Program Files\Microsoft SDKs\Azure\CLI2\wbin\az.cmd' }

# Runs the Azure CLI; throws with its error text when it fails. (Windows
# PowerShell 5.1 turns any stderr line, even a warning, into an error, so
# stderr is collected separately and the exit code decides.)
function Az {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $all = & $AzExe @args 2>&1 } finally { $ErrorActionPreference = $previous }
    $errors = $all | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" }
    if ($LASTEXITCODE) { throw "az $($args[0]) $($args[1]) failed (exit $LASTEXITCODE): $($errors -join ' ')" }
    $all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] }
}

# The web app's name is part of its public address, so it must be unique
# across Azure: front-desk-api- plus the start of the subscription id keeps
# it the same on every run from this account.
function Get-AppName {
    $subscription = Az account show --query id --output tsv
    "front-desk-api-$($subscription.Substring(0, 8))"
}

function Write-Step([string]$message) { Write-Host "==> $message" -ForegroundColor Cyan }
