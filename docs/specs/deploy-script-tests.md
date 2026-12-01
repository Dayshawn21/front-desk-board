# Tests for the deploy scripts

Status: approved by the repo owner on 2026-12-01

## Why

`backend/deploy/` had no tests, and four of the last ten fixes were there: a skipped
database security-group rule (#24), a variable that clashed with `-Auth` (#19), and
two teardown log-group fixes (#20). Each was found by running the script against AWS.

## What changes

The deploy scripts run under Pester against a fake AWS CLI that records every call
and answers from a script of canned responses. Nothing reaches AWS. CI runs them on
Windows PowerShell 5.1, the shell the scripts are written for. Out of scope: testing
AWS itself, or `dotnet publish` (it's mocked).

## Acceptance criteria

1. `common.ps1` uses the AWS CLI named in `FRONTDESK_AWS_EXE` when it's set.
   _Test: `Common.Tests.ps1` › "uses the AWS CLI in FRONTDESK_AWS_EXE"_
2. `Aws` throws with the exit code and stderr when the CLI fails; `AwsOrNull` returns
   `$null` for a failure, empty output, or `None`.
   _Tests: `Common.Tests.ps1` › "Aws" and "AwsOrNull"_
3. deploy, new database security group with no rules: it adds the 5432 rule from the
   API group. (The #24 bug.) _Test: `Deploy.Tests.ps1` › "adds the 5432 rule on a new database group"_
4. deploy, rule already there: no new rule. _Test: › "leaves an existing 5432 rule alone"_
5. deploy, rule still missing after adding it: stops with an error, and creates no
   service. _Test: › "stops if the 5432 rule didn't take"_
6. deploy `-Auth Cognito`: the registry sign-in handed to `dotnet publish` is
   `AWS:<token>`, and the container gets `Auth__Mode=Cognito` and the pool and client
   ids. (The #19 bug.) _Test: › "signs in to ECR with -Auth Cognito"_
7. deploy without `-AllowReset`: `Demo__AllowReset=false`; with it, `true`.
   _Test: › "Demo__AllowReset follows -AllowReset"_
8. teardown deletes only the log groups named in the service's task definition, and
   only when the exact name exists. (The #20 bugs.) _Test: `Teardown.Tests.ps1` › "deletes only the service's exact log groups"_
9. teardown stops before deleting anything if the task definition lookup fails.
   _Test: › "stops if it can't read the log groups"_
   It reads the task definitions from the service and from each deployment: after
   a forced new deployment the service's own one came back empty. If neither names
   one, it stops before deleting anything.
   _Tests: › "finds the log groups when only the deployment names the task definition",
   › "stops if the service names no task definition at all"_
10. teardown ends with exit code 0 after a clean run, even though its last security
    group check "failed" on purpose. _Test: › "exits 0 after a clean teardown"_
11. teardown without `-Yes` deletes nothing unless the answer is `delete`.
    _Test: › "asks first"_
12. add-staff moving someone: removes their old role and practice groups, keeps any
    other group, and adds the new ones.
    _Test: `AddStaff.Tests.ps1` › "moves someone to a new role and practice"_

## Edge cases

- Two people at once: n/a (one person deploys).
- SQLite vs PostgreSQL: n/a.
- Roles and practices: add-staff's role and practice groups. Covered by criterion 12.
- Demo vs Cognito, reset on/off: criteria 6 and 7.
- Empty / first-run: criterion 3 (a new group prints nothing), and `None` in criterion 2.
- PowerShell 5.1: CI runs the tests in `powershell.exe`, not `pwsh`. Stderr becomes an
  error record (criterion 2); case-insensitive names (criterion 6).

## Checks to run

`Invoke-Pester backend/deploy/tests`, and `npm run format:check` for the Markdown.
