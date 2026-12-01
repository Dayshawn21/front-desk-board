# Names and helpers shared by deploy.ps1 and teardown.ps1.

$ErrorActionPreference = 'Stop'

$TagKey = 'project'
$TagValue = 'front-desk-board'
$ServiceName = 'front-desk-api'
$Repository = 'front-desk-api'
$DbInstance = 'frontdesk-db'
$SecretName = 'frontdesk/db-password'
$ApiSecurityGroup = 'frontdesk-api'
$DbSecurityGroup = 'frontdesk-db'
$ExecutionRoleName = 'frontdesk-task-execution'
$InfrastructureRoleName = 'frontdesk-ecs-express-infrastructure'
$UserPoolName = 'front-desk-board-staff'
$UserPoolClientName = 'front-desk-board-web'

# FRONTDESK_AWS_EXE: the tests point this at a fake CLI (tests/fake-aws.ps1).
$AwsExe = $env:FRONTDESK_AWS_EXE
if (-not $AwsExe) { $AwsExe = (Get-Command aws -ErrorAction SilentlyContinue).Source }
if (-not $AwsExe) { $AwsExe = 'C:\Program Files\Amazon\AWSCLIV2\aws.exe' }
if (-not (Test-Path $AwsExe)) { throw 'Install the AWS CLI first: winget install --id Amazon.AWSCLI' }
$env:AWS_REGION = $Region
$env:AWS_PAGER = ''

# Runs the AWS CLI and stops the script if it fails.
function Aws {
    # Windows PowerShell 5.1 turns any stderr line into an error, so collect
    # stderr separately and decide by the exit code.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $all = & $AwsExe @args 2>&1 } finally { $ErrorActionPreference = $previous }
    $errors = $all | Where-Object { $_ -is [System.Management.Automation.ErrorRecord] } | ForEach-Object { "$_" }
    if ($LASTEXITCODE) { throw "aws $($args[0]) $($args[1]) failed (exit $LASTEXITCODE): $($errors -join ' ')" }
    $all | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] }
}

# Runs the AWS CLI for a lookup; returns $null when the thing doesn't exist.
function AwsOrNull {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $output = & $AwsExe @args 2>$null } finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -or -not $output -or $output -eq 'None') { return $null }
    $output
}

# The staff user pool's id, or $null if it hasn't been created.
function Get-StaffUserPool {
    AwsOrNull cognito-idp list-user-pools --max-results 60 --query "UserPools[?Name=='$UserPoolName'].Id | [0]" --output text
}

function Write-Step([string]$message) { Write-Host "==> $message" -ForegroundColor Cyan }

# Writes a value as JSON to a temp file and returns its path, for file://
# arguments (Windows PowerShell mangles quotes in JSON passed inline).
function New-TempJson($value) {
    $path = Join-Path ([IO.Path]::GetTempPath()) "frontdesk-$([guid]::NewGuid().ToString('N')).json"
    $value | ConvertTo-Json -Depth 10 -Compress | Set-Content -Encoding ascii $path
    $path
}
