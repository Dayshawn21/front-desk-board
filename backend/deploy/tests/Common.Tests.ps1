# Spec: docs/specs/deploy-script-tests.md, criteria 1 and 2.

BeforeAll {
    . "$PSScriptRoot/TestHelpers.ps1"
    New-FakeAws @()
    $Region = 'us-east-2'
    . "$DeployDir/common.ps1"
    $ErrorActionPreference = 'Continue'
}

Describe 'common.ps1' {
    It 'uses the AWS CLI in FRONTDESK_AWS_EXE' {
        $AwsExe | Should -Be (Join-Path $PSScriptRoot 'fake-aws.ps1')
    }
}

Describe 'Aws' {
    It 'returns the output, without stderr lines, when the CLI succeeds' {
        New-FakeAws @(Rule 'sts get-caller-identity' -Out '123456789012' -Stderr 'a warning')
        Aws sts get-caller-identity --query Account --output text | Should -Be '123456789012'
    }

    It 'throws with the exit code and stderr when the CLI fails' {
        New-FakeAws @(Rule 'sts get-caller-identity' -Exit 255 -Stderr 'ExpiredToken: sign in again')
        { Aws sts get-caller-identity } | Should -Throw '*sts get-caller-identity failed (exit 255)*ExpiredToken*'
    }
}

Describe 'AwsOrNull' {
    It 'returns the value when there is one' {
        New-FakeAws @(Rule 'secretsmanager describe-secret' -Out 'arn:secret')
        AwsOrNull secretsmanager describe-secret --secret-id x | Should -Be 'arn:secret'
    }

    It 'returns $null for <name>' -ForEach @(
        @{ name = 'a failure'; out = $null; exit = 254; stderr = 'ResourceNotFoundException' }
        @{ name = 'no output'; out = $null; exit = 0; stderr = '' }
        @{ name = 'None'; out = 'None'; exit = 0; stderr = '' }
    ) {
        New-FakeAws @(Rule 'describe-secret' -Out $out -Exit $exit -Stderr $stderr)
        AwsOrNull secretsmanager describe-secret --secret-id x | Should -BeNullOrEmpty
    }
}
