# Spec: docs/specs/deploy-script-tests.md, criteria 3-7.
# $env:DEPLOY_SCRIPT_UNDER_TEST runs these against another copy of deploy.ps1
# (used to check they fail on the versions before past fixes).

BeforeAll {
    . "$PSScriptRoot/TestHelpers.ps1"
    $script:Deploy = if ($env:DEPLOY_SCRIPT_UNDER_TEST) { $env:DEPLOY_SCRIPT_UNDER_TEST } else { "$DeployDir/deploy.ps1" }

    # An account where everything already exists, except what $Rules says.
    # Rules given first win over these.
    function Invoke-Deploy([object[]]$Rules = @(), [hashtable]$Parameters = @{}) {
        New-FakeAws (@($Rules) + @(
                Rule 'sts get-caller-identity' -Out '123456789012'
                Rule 'ec2 describe-vpcs' -Out 'vpc-1'
                Rule 'describe-security-groups --filters Name=group-name,Values=frontdesk-api ' -Out 'sg-api'
                Rule 'describe-security-groups --filters Name=group-name,Values=frontdesk-db ' -Out 'sg-db'
                Rule 'describe-security-groups --group-ids sg-db' -Out 'sg-api'
                Rule 'secretsmanager describe-secret' -Out 'arn:aws:secretsmanager:us-east-2:123456789012:secret:frontdesk/db-password'
                Rule 'describe-db-instances .*DBInstanceStatus' -Out 'available'
                Rule 'describe-db-instances .*Endpoint.Address' -Out 'frontdesk-db.example.rds.amazonaws.com'
                Rule 'ecr describe-repositories' -Out 'front-desk-api'
                Rule 'ecr get-login-password' -Out 'ECR-TOKEN'
                Rule 'iam get-role' -Out 'arn:aws:iam::123456789012:role/some-role'
                Rule 'cognito-idp list-user-pools' -Out 'us-east-2_POOL'
                Rule 'cognito-idp list-user-pool-clients' -Out 'CLIENT-ID'
                Rule 'cognito-idp get-group' -Out 'a-group'
                Rule 'ecs list-services' -Out 'arn:aws:ecs:us-east-2:123456789012:service/default/front-desk-api'
                Rule 'ecs describe-express-gateway-service' -Out 'https://front-desk-api.example.com'
            ))
        Invoke-DeployScript $script:Deploy $Parameters | Out-Null
    }

    # The container settings handed to ECS: name -> value.
    function Get-ContainerEnvironment {
        $call = Get-AwsCall 'update-express-gateway-service|create-express-gateway-service' | Select-Object -First 1
        $container = $call.files[0] | ConvertFrom-Json
        $values = @{}
        foreach ($e in $container.environment) { $values[$e.name] = $e.value }
        $values
    }
}

Describe 'deploy.ps1' {
    BeforeEach {
        Mock git { if ($args[0] -eq 'rev-parse') { 'abc1234' } }
        Mock Start-Sleep {}
        Mock Write-Host {}
        $global:CapturedDockerConfig = $null
        Mock dotnet {
            $global:CapturedDockerConfig = Get-Content -Raw "$env:DOCKER_CONFIG/config.json"
            $global:LASTEXITCODE = 0
        }
    }

    Context 'the database security group' {
        It 'adds the 5432 rule on a new database group' {
            # A new group has no rules: the lookup prints nothing, then the rule is there.
            Invoke-Deploy @(Rule 'describe-security-groups --group-ids sg-db' -Once)

            $added = @(Get-AwsCall 'authorize-security-group-ingress')
            $added.Count | Should -Be 1
            $added[0].line | Should -Match '--group-id sg-db --protocol tcp --port 5432 --source-group sg-api'
        }

        It 'leaves an existing 5432 rule alone' {
            Invoke-Deploy

            Get-AwsCall 'authorize-security-group-ingress' | Should -HaveCount 0
        }

        It "stops if the 5432 rule didn't take" {
            { Invoke-Deploy @(Rule 'describe-security-groups --group-ids sg-db') } |
                Should -Throw "*frontdesk-db still doesn't let frontdesk-api in on port 5432*"

            Get-AwsCall 'express-gateway-service' | Should -HaveCount 0
        }
    }

    Context 'sign-in and settings' {
        It 'signs in to ECR with -Auth Cognito' {
            Invoke-Deploy -Parameters @{ Auth = 'Cognito' }

            $registry = '123456789012.dkr.ecr.us-east-2.amazonaws.com'
            $expected = [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes('AWS:ECR-TOKEN'))
            ($global:CapturedDockerConfig | ConvertFrom-Json).auths.$registry.auth | Should -Be $expected

            $environment = Get-ContainerEnvironment
            $environment['Auth__Mode'] | Should -Be 'Cognito'
            $environment['Cognito__UserPoolId'] | Should -Be 'us-east-2_POOL'
            $environment['Cognito__ClientId'] | Should -Be 'CLIENT-ID'
        }

        It 'uses demo sign-in by default' {
            Invoke-Deploy

            $environment = Get-ContainerEnvironment
            $environment['Auth__Mode'] | Should -Be 'Demo'
            $environment.ContainsKey('Cognito__UserPoolId') | Should -BeFalse
        }

        It 'Demo__AllowReset follows -AllowReset (<allowReset>)' -ForEach @(
            @{ allowReset = $false; expected = 'false' }
            @{ allowReset = $true; expected = 'true' }
        ) {
            Invoke-Deploy -Parameters @{ AllowReset = $allowReset }

            (Get-ContainerEnvironment)['Demo__AllowReset'] | Should -Be $expected
        }

        # The API refuses to start in Demo mode without it (docs/specs/demo-sign-in-guard.md).
        It 'Demo__AllowSignIn follows -Auth (<auth>)' -ForEach @(
            @{ auth = $null; expected = 'true' }
            @{ auth = 'Demo'; expected = 'true' }
            @{ auth = 'Cognito'; expected = 'false' }
        ) {
            $parameters = if ($auth) { @{ Auth = $auth } } else { @{} }
            Invoke-Deploy -Parameters $parameters

            (Get-ContainerEnvironment)['Demo__AllowSignIn'] | Should -Be $expected
        }

        # The patient per-IP limit must see the visitor, not the load balancer
        # (docs/specs/patient-auth-server.md).
        It 'trusts the load balancer''s X-Forwarded-For (<auth>)' -ForEach @(
            @{ auth = 'Demo' }
            @{ auth = 'Cognito' }
        ) {
            Invoke-Deploy -Parameters @{ Auth = $auth }

            (Get-ContainerEnvironment)['ASPNETCORE_FORWARDEDHEADERS_ENABLED'] | Should -Be 'true'
        }
    }
}
