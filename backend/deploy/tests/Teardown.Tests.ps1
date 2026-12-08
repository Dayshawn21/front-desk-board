# Spec: docs/specs/deploy-script-tests.md, criteria 8-11.
# $env:TEARDOWN_SCRIPT_UNDER_TEST runs these against another copy of teardown.ps1.

BeforeAll {
    . "$PSScriptRoot/TestHelpers.ps1"
    $script:Teardown = if ($env:TEARDOWN_SCRIPT_UNDER_TEST) { $env:TEARDOWN_SCRIPT_UNDER_TEST } else { "$DeployDir/teardown.ps1" }

    # An account where everything deploy.ps1 makes exists, except what $Rules
    # says. Rules given first win over these.
    function Invoke-Teardown([object[]]$Rules = @(), [hashtable]$Parameters = @{ Yes = $true }) {
        New-FakeAws (@($Rules) + @(
                Rule 'ecs list-services' -Out 'arn:aws:ecs:us-east-2:123456789012:service/default/front-desk-api'
                # [the service's own task definition, then each deployment's], as JSON.
                Rule 'ecs describe-services' -Out '["arn:aws:ecs:us-east-2:123456789012:task-definition/front-desk-api:7","arn:aws:ecs:us-east-2:123456789012:task-definition/front-desk-api:7"]'
                Rule 'ecs describe-task-definition' -Out '[{"awslogs-group":"/ecs/front-desk-api","awslogs-region":"us-east-2"},null]'
                Rule 'describe-db-instances' -Out 'available'
                Rule 'cognito-idp list-user-pools' -Out 'us-east-2_POOL'
                Rule 'secretsmanager describe-secret' -Out 'arn:secret'
                Rule 'ecr describe-repositories' -Out 'front-desk-api'
                Rule 'iam get-role' -Out 'arn:role'
                Rule 'iam list-attached-role-policies' -Out 'arn:aws:iam::aws:policy/SomePolicy'
                Rule 'iam list-role-policies' -Out 'read-db-password'
                Rule 'describe-security-groups --filters' -Out 'sg-1'
                # Gone once deleted: the real CLI fails with InvalidGroup.NotFound.
                Rule 'describe-security-groups --group-ids' -Exit 254 -Stderr 'InvalidGroup.NotFound'
                Rule "logs describe-log-groups --log-group-name-prefix /ecs/front-desk-api " -Out '1'
            ))
        Invoke-DeployScript $script:Teardown $Parameters | Out-Null
    }

    $script:Deletes = 'delete-|detach-'
}

Describe 'teardown.ps1' {
    BeforeEach {
        Mock Start-Sleep {}
        Mock Write-Host {}
    }

    It "deletes only the service's exact log groups" {
        Invoke-Teardown

        $deleted = @(Get-AwsCall 'logs delete-log-group')
        $deleted.Count | Should -Be 1
        $deleted[0].line | Should -Match '--log-group-name /ecs/front-desk-api$'
    }

    It "finds the log groups when only the deployment names the task definition" {
        # After a forced new deployment the service's own taskDefinition came
        # back empty (null); teardown asked for a task definition called "None".
        Invoke-Teardown @(Rule 'ecs describe-services' -Out '[null,"arn:aws:ecs:us-east-2:123456789012:task-definition/front-desk-api:8"]')

        Get-AwsCall 'ecs describe-task-definition' | Should -HaveCount 1
        (Get-AwsCall 'ecs describe-task-definition')[0].line | Should -Match 'front-desk-api:8'
        Get-AwsCall 'logs delete-log-group' | Should -HaveCount 1
    }

    It "stops if the service names no task definition at all" {
        { Invoke-Teardown @(Rule 'ecs describe-services' -Out '[null]') } | Should -Throw "*Couldn't find a task definition*"

        Get-AwsCall $Deletes | Should -HaveCount 0
    }

    It "skips a log group that's already gone" {
        Invoke-Teardown @(Rule 'logs describe-log-groups' -Out '0')

        Get-AwsCall 'logs delete-log-group' | Should -HaveCount 0
    }

    It 'deletes everything else deploy.ps1 made' {
        Invoke-Teardown

        foreach ($expected in 'ecs delete-express-gateway-service', 'rds delete-db-instance', 'cognito-idp delete-user-pool',
            'secretsmanager delete-secret', 'ecr delete-repository', 'iam delete-role ', 'ec2 delete-security-group') {
            Get-AwsCall $expected | Should -Not -HaveCount 0 -Because "teardown should run $expected"
        }
    }

    It "stops if it can't read the log groups" {
        { Invoke-Teardown @(Rule 'ecs describe-task-definition' -Exit 255 -Stderr 'AccessDeniedException') } |
            Should -Throw '*describe-task-definition failed*'

        Get-AwsCall $Deletes | Should -HaveCount 0
    }

    It 'exits 0 after a clean teardown' {
        # No service, so the last AWS call is the security group check that
        # fails on purpose (the group is gone).
        Invoke-Teardown @(Rule 'ecs list-services' -Out 'None')

        $LASTEXITCODE | Should -Be 0
    }

    It 'asks first, and deletes nothing unless the answer is delete' {
        Mock Read-Host { 'yes' }

        Invoke-Teardown -Parameters @{}

        Should -Invoke Read-Host -Times 1 -Exactly
        Get-AwsCall $Deletes | Should -HaveCount 0
    }

    It "deletes when the answer is 'delete'" {
        Mock Read-Host { 'delete' }

        Invoke-Teardown -Parameters @{}

        Get-AwsCall 'rds delete-db-instance' | Should -HaveCount 1
    }
}
