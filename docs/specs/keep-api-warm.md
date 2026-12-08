# Keep the Azure demo API awake

Status: approved by Dayshawn Terry on 2026-12-02

## Why

The C# demo's API runs on Azure App Service's Free (F1) tier, which has no "Always
On". After about 20 idle minutes Azure unloads it, and the next visitor waits
20–60 seconds on "Waking up the server…" while .NET starts, migrates and seeds.

## What changes

A scheduled GitHub Actions workflow, `.github/workflows/keep-api-warm.yml`, calls the
API's `/health` every 10 minutes, so the app rarely reaches the idle timeout. Anyone
visiting the C# demo gets the board straight away most of the time. It can also be
run by hand from the Actions tab.

Out of scope: no change to the API, the plan tier, or the deploy scripts. It doesn't
guarantee a warm app: GitHub runs scheduled workflows late at busy times (sometimes
15–30 minutes), and pauses them after 60 days with no activity in the repo. Moving to
the paid B1 plan with Always On stays the option for a guarantee.

## Acceptance criteria

1. The workflow runs on a schedule of every 10 minutes, and by hand
   (`workflow_dispatch`). _Test: `server/keepApiWarm.test.ts` › "runs every 10
   minutes and by hand"_
2. It calls `https://<AZURE_WEBAPP_NAME>.azurewebsites.net/health`, taking the name
   from the existing repository variable, not a hard-coded host. _Test: › "pings
   the API's /health from the repository variable"_
3. It waits long enough for a cold start (retries for about 2 minutes) before
   failing, so a ping that lands on a sleeping app wakes it instead of failing at
   once. _Test: › "retries long enough to cover a cold start"_
4. It needs no secrets and no Azure sign-in: `permissions: {}` (read nothing) and no
   `azure/login` step. _Test: › "needs no permissions or secrets"_
5. Pings don't pile up behind a slow wake-up: a concurrency group keeps at most one
   running and one waiting. _Test: › "doesn't stack runs"_

## Edge cases

- Two people at once: n/a (a GET of `/health` changes nothing).
- SQLite vs PostgreSQL: one real effect. The Azure demo's SQLite file is in `/tmp`,
  so today each sleep-and-wake starts the shared demo data again from the seed. Kept
  awake, visitors' changes stay until the next deploy or restart. "Reset demo data"
  (`Demo:AllowReset`, on for this app) still puts it back. That's acceptable for a
  demo of fake data.
- Roles and practices: n/a (`/health` needs no sign-in).
- Demo vs Cognito, reset on/off: n/a for the ping; see the SQLite note on reset.
- Empty / first-run: if `AZURE_WEBAPP_NAME` isn't set (a fork, or before the Azure
  deploy exists), the job skips instead of pinging `https://.azurewebsites.net`.
  _Test: › "skips when the app name isn't set"_
- PowerShell 5.1: n/a (bash on the GitHub runner).
- Cost: the repo is public, so Actions minutes are free. Each ping uses a sliver of
  F1's 60 CPU minutes a day; staying loaded costs no CPU while idle.

## Checks to run

`npm run check` (the new Vitest test reads the workflow file).
