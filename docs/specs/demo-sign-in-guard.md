# Demo sign-in only where it's asked for

Status: approved by Dayshawn Terry on 2026-12-01

## Why

Demo sign-in (`Auth:Mode=Demo`, the default) lets anyone act as any staff member,
office manager included, by sending a header with a user id: no password. That's right
for a laptop, the tests and the public demo, which hold only fake data. But nothing
stops a server meant for real data from starting in Demo mode by mistake: `Auth:Mode`
left unset, or a deploy run without `-Auth Cognito`. It would start, answer `/health`
and look fine, while letting anyone in.

## What changes

A new setting, `Demo:AllowSignIn`, like `Demo:AllowReset` beside it: on in Development
(`appsettings.Development.json`, so `dotnet run` and the React dev setup work as they
do now), off in `appsettings.json`, so off in Production unless a deployment turns it
on.

When `Auth:Mode` is Demo and `Demo:AllowSignIn` isn't on, the API refuses to start,
with a message naming both settings and how to fix it (use Cognito, or set
`Demo:AllowSignIn=true` for a demo that holds only fake data). Under Cognito the
setting does nothing.

The deploy scripts that run demo deployments say so:

- `backend/deploy/azure/deploy.ps1` (the public C# demo) adds `Demo__AllowSignIn=true`.
- `backend/deploy/deploy.ps1` (AWS) sets `Demo__AllowSignIn=true` with `-Auth Demo`
  (the default) and `false` with `-Auth Cognito`.

Out of scope: blocking Demo mode outright in Production (the public demo needs it);
changing the AWS default from Demo to Cognito; `Demo:AllowReset` (unchanged).

**Rollout (you, before merging).** Merging to `main` auto-deploys the API to Azure,
but that workflow ships code only; app settings come from `deploy.ps1`. So the Azure
app must have the setting first, or the demo API stops starting and the workflow's
`/health` wait fails. Either run `backend/deploy/azure/deploy.ps1` from this branch, or
add the one setting:

```powershell
az webapp config appsettings set --name front-desk-api-d53f1b3c --resource-group front-desk-board --settings Demo__AllowSignIn=true
```

An AWS deployment, if one exists, gets the setting the next time `deploy.ps1` runs,
which is also when it gets the new code.

## Acceptance criteria

1. Given `Auth:Mode=Demo` in Production with `Demo:AllowSignIn` unset, when the API
   starts, then it fails with a message naming `Demo:AllowSignIn` and `Auth:Mode`.
   _Test: `Api/DemoSignInGuardTests.cs` › "Demo sign-in in Production without
   AllowSignIn stops the API starting"_
2. Given `Auth:Mode` unset in Production (so Demo), when the API starts, then it fails
   the same way. _Test: same file › "An unset Auth:Mode in Production stops the API
   starting"_
3. Given `Auth:Mode=Demo` with `Demo:AllowSignIn=true` in Production, when the API
   starts, then demo sign-in works as now. _Test: same file › "Demo sign-in works in
   Production when AllowSignIn is on"_
4. Given the Development environment with no extra settings, when the API starts, then
   demo sign-in works (from `appsettings.Development.json`). _Test: same file › "Demo
   sign-in works in Development by default"_
5. Given `Auth:Mode=Cognito` in Production with `Demo:AllowSignIn` unset, when the API
   starts, then it starts. _Test: same file › "Cognito starts without AllowSignIn"_
6. Given `deploy.ps1 -Auth Demo` (or no `-Auth`), then the container gets
   `Demo__AllowSignIn=true`; with `-Auth Cognito`, `false`. _Test:
   `Deploy.Tests.ps1` › "Demo__AllowSignIn follows -Auth"_

## Edge cases

- Two people at once: n/a (startup only).
- SQLite vs PostgreSQL: n/a; the check runs before the database is touched, so a
  refused start leaves the database as it was.
- Roles and practices: n/a; the check is all or nothing.
- Demo vs Cognito, reset on/off: covered above. `Demo:AllowReset` stays separate, so a
  demo can allow sign-in and still keep reset off. `Auth:Mode` is compared ignoring
  case (`demo` counts), like the existing check.
- Empty / first-run: `Auth:Mode` missing means Demo (criterion 2). The test factory
  (`ApiFactory`) runs in a "Testing" environment, so it turns `Demo:AllowSignIn` on
  for every test, like it does `Demo:AllowReset`.
- PowerShell 5.1: the AWS script builds the value with `if`, like
  `Demo__AllowReset`; `-Auth` is a ValidateSet, so case doesn't matter
  (`-Auth demo` compares equal with `-eq`).
- The Azure deploy script has no Pester tests (there's no fake `az`); its change is one
  line in the settings list.

## Checks to run

`cd backend; dotnet build -warnaserror; dotnet test` and
`Invoke-Pester backend/deploy/tests`. `npm run check` isn't affected (no `src/`,
`server/` or `api/` change). Neither deploy script is run here.
