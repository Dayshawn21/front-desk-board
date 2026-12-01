# Invites a staff member to the Cognito user pool that `deploy.ps1 -Auth
# Cognito` made, with one role and one practice. Cognito emails them a
# temporary password; they choose their own at first sign-in.
#
#   cd backend
#   ./deploy/add-staff.ps1 -Email rosa@example.com -Role front-desk -Practice maple
#
# Run it again with another -Role or -Practice to move someone: their old
# role and practice groups are removed, so they always have exactly one of
# each (the API refuses anyone with two).

param(
    [Parameter(Mandatory)] [string]$Email,
    [Parameter(Mandatory)] [ValidateSet('front-desk', 'provider', 'office-manager')] [string]$Role,
    [Parameter(Mandatory)] [ValidateSet('maple', 'riverbend')] [string]$Practice,
    [string]$Region = 'us-east-2'
)

. "$PSScriptRoot/common.ps1"

$pool = Get-StaffUserPool
if (-not $pool) { throw "No user pool '$UserPoolName' in $Region yet. Run ./deploy/deploy.ps1 -Auth Cognito first." }

# The pool signs in by email, so the email works as the username here.
$username = AwsOrNull cognito-idp admin-get-user --user-pool-id $pool --username $Email --query Username --output text
if (-not $username) {
    Write-Step "Inviting $Email (Cognito emails a temporary password)"
    $username = Aws cognito-idp admin-create-user --user-pool-id $pool --username $Email `
        --user-attributes "Name=email,Value=$Email" 'Name=email_verified,Value=true' `
        --desired-delivery-mediums EMAIL --query User.Username --output text
}

$wanted = @($Role, "practice-$Practice")
$current = (AwsOrNull cognito-idp admin-list-groups-for-user --user-pool-id $pool --username $username --query 'Groups[].GroupName' --output text) -split '\s+' | Where-Object { $_ }
foreach ($group in $current) {
    $isRoleOrPractice = $group -in 'front-desk', 'provider', 'office-manager' -or $group.StartsWith('practice-')
    if ($isRoleOrPractice -and $group -notin $wanted) {
        Aws cognito-idp admin-remove-user-from-group --user-pool-id $pool --username $username --group-name $group
    }
}
foreach ($group in $wanted) {
    if ($group -notin $current) {
        Aws cognito-idp admin-add-user-to-group --user-pool-id $pool --username $username --group-name $group
    }
}
Write-Step "$Email is $Role at $Practice."
