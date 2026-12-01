# Deletes everything deploy.ps1 created, so it stops using credits:
# the ECS service (and the load balancer Express Mode made for it), the
# database WITH ITS DATA (no final snapshot), the password secret, the images,
# the Cognito staff user pool and its accounts, the logs, the IAM roles and the
# security groups. deploy.ps1 builds it all again (staff must be re-invited).
#
#   cd backend
#   ./deploy/teardown.ps1

param(
    [string]$Region = 'us-east-2',
    [switch]$Yes
)

. "$PSScriptRoot/common.ps1"

if (-not $Yes) {
    $answer = Read-Host "Delete the front desk API, its database and its data in $Region? Type 'delete' to go on"
    if ($answer -ne 'delete') { Write-Host 'Nothing deleted.'; return }
}

$serviceArn = AwsOrNull ecs list-services --cluster default --query "serviceArns[?ends_with(@, '/$ServiceName')] | [0]" --output text

# The service's log groups, by exact name from its task definition, read
# before the service goes. (A name prefix would also match other services'
# logs, such as front-desk-api-staging.) Strict lookups: if they fail, stop
# rather than report a clean teardown with logs left behind.
$logGroups = @()
if ($serviceArn) {
    # The service's own taskDefinition can be empty (it was after a forced
    # new deployment); each deployment always names its own, so read both.
    # (Windows PowerShell's ConvertFrom-Json passes a JSON array on as one
    # object; the outer parentheses unroll it.)
    $taskDefinitions = @(((Aws ecs describe-services --cluster default --services $serviceArn `
                    --query 'services[0].[taskDefinition, deployments[].taskDefinition][]' --output json) -join "`n" |
                ConvertFrom-Json) | Where-Object { $_ } | Select-Object -Unique)
    if (-not $taskDefinitions) { throw "Couldn't find a task definition for $ServiceName, so its log groups are unknown" }
    $logGroups = @(@(foreach ($taskDefinition in $taskDefinitions) {
            $logOptions = (Aws ecs describe-task-definition --task-definition $taskDefinition `
                    --query 'taskDefinition.containerDefinitions[].logConfiguration.options' --output json) -join "`n" | ConvertFrom-Json
            $logOptions | ForEach-Object { $_.'awslogs-group' }
        }) | Where-Object { $_ } | Select-Object -Unique)
}

if ($serviceArn) {
    Write-Step "Deleting the ECS service $ServiceName and its load balancer"
    Aws ecs delete-express-gateway-service --service-arn $serviceArn | Out-Null
    Aws ecs wait services-inactive --cluster default --services $serviceArn
}

if (AwsOrNull rds describe-db-instances --db-instance-identifier $DbInstance --query 'DBInstances[0].DBInstanceStatus' --output text) {
    Write-Step 'Deleting the database (about 5 minutes)'
    Aws rds delete-db-instance --db-instance-identifier $DbInstance --skip-final-snapshot --delete-automated-backups | Out-Null
    Aws rds wait db-instance-deleted --db-instance-identifier $DbInstance
}

$pool = Get-StaffUserPool
if ($pool) {
    Write-Step "Deleting the Cognito user pool $UserPoolName and its staff accounts"
    Aws cognito-idp delete-user-pool --user-pool-id $pool
}

if (AwsOrNull secretsmanager describe-secret --secret-id $SecretName --query ARN --output text) {
    Write-Step 'Deleting the database password'
    Aws secretsmanager delete-secret --secret-id $SecretName --force-delete-without-recovery | Out-Null
}

if (AwsOrNull ecr describe-repositories --repository-names $Repository --query 'repositories[0].repositoryName' --output text) {
    Write-Step "Deleting the ECR repository $Repository and its images"
    Aws ecr delete-repository --repository-name $Repository --force | Out-Null
}

foreach ($role in $ExecutionRoleName, $InfrastructureRoleName) {
    if (-not (AwsOrNull iam get-role --role-name $role --query Role.Arn --output text)) { continue }
    Write-Step "Deleting IAM role $role"
    foreach ($policy in (AwsOrNull iam list-attached-role-policies --role-name $role --query 'AttachedPolicies[].PolicyArn' --output text) -split '\s+' | Where-Object { $_ }) {
        Aws iam detach-role-policy --role-name $role --policy-arn $policy
    }
    foreach ($policy in (AwsOrNull iam list-role-policies --role-name $role --query 'PolicyNames' --output text) -split '\s+' | Where-Object { $_ }) {
        Aws iam delete-role-policy --role-name $role --policy-name $policy
    }
    Aws iam delete-role --role-name $role
}

# The database group first: it refers to the API group. Network interfaces
# from stopped tasks can take a few minutes to go, so retry for a while.
foreach ($name in $DbSecurityGroup, $ApiSecurityGroup) {
    $id = AwsOrNull ec2 describe-security-groups --filters "Name=group-name,Values=$name" --query 'SecurityGroups[0].GroupId' --output text
    if (-not $id) { continue }
    Write-Step "Deleting security group $name"
    for ($try = 1; $try -le 20; $try++) {
        AwsOrNull ec2 delete-security-group --group-id $id | Out-Null
        if (-not (AwsOrNull ec2 describe-security-groups --group-ids $id --query 'SecurityGroups[0].GroupId' --output text)) { break }
        if ($try -eq 20) { Write-Warning "Couldn't delete $name ($id) yet; delete it later in the EC2 console." }
        Start-Sleep -Seconds 30
    }
}

# The service's logs: only the exact groups found above. The prefix lookup
# is filtered back down to that exact name before anything is deleted.
foreach ($group in $logGroups) {
    $found = Aws logs describe-log-groups --log-group-name-prefix $group --query "length(logGroups[?logGroupName=='$group'])" --output text
    if ($found -eq '0') { continue }
    Write-Step "Deleting log group $group"
    Aws logs delete-log-group --log-group-name $group
}

# --delete-automated-backups above: RDS removes the database's automated
# snapshots shortly after the database itself, so they may still list for a while.
Write-Step 'Done. Nothing from deploy.ps1 is left running.'
# Every failure above has already stopped the script. Only the expected
# "not found" from the security-group check above is left in
# $LASTEXITCODE, so don't let it make a clean teardown look failed.
exit 0
