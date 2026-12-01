# Spec: docs/specs/deploy-script-tests.md, criterion 12.

BeforeAll {
    . "$PSScriptRoot/TestHelpers.ps1"

    function Invoke-AddStaff([object[]]$Rules, [hashtable]$Parameters) {
        New-FakeAws (@($Rules) + @(Rule 'cognito-idp list-user-pools' -Out 'us-east-2_POOL'))
        Invoke-DeployScript "$DeployDir/add-staff.ps1" $Parameters | Out-Null
    }
}

Describe 'add-staff.ps1' {
    BeforeEach {
        Mock Write-Host {}
    }

    It 'moves someone to a new role and practice' {
        Invoke-AddStaff @(
            Rule 'admin-get-user' -Out 'user-1'
            Rule 'admin-list-groups-for-user' -Out "front-desk`tpractice-maple`tbeta-testers"
        ) @{ Email = 'rosa@example.com'; Role = 'provider'; Practice = 'riverbend' }

        $removed = Get-AwsCall 'admin-remove-user-from-group' | ForEach-Object { ($_.line -split ' ')[-1] }
        $added = Get-AwsCall 'admin-add-user-to-group' | ForEach-Object { ($_.line -split ' ')[-1] }
        $removed | Sort-Object | Should -Be @('front-desk', 'practice-maple')
        $added | Sort-Object | Should -Be @('practice-riverbend', 'provider')
        Get-AwsCall 'admin-create-user' | Should -HaveCount 0
    }

    It 'invites someone new' {
        Invoke-AddStaff @(
            Rule 'admin-create-user' -Out 'new-user'
        ) @{ Email = 'sam@example.com'; Role = 'front-desk'; Practice = 'maple' }

        Get-AwsCall 'admin-create-user .*--username sam@example.com' | Should -HaveCount 1
        Get-AwsCall 'admin-add-user-to-group --user-pool-id us-east-2_POOL --username new-user' | Should -HaveCount 2
    }

    It "stops if deploy.ps1 -Auth Cognito hasn't made the pool yet" {
        New-FakeAws @(Rule 'cognito-idp list-user-pools' -Out 'None')

        { Invoke-DeployScript "$DeployDir/add-staff.ps1" @{ Email = 'a@example.com'; Role = 'provider'; Practice = 'maple' } } |
            Should -Throw "*No user pool*"
    }
}
