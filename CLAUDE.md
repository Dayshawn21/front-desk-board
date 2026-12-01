# Working in this repo

Front Desk Board: a React + Vite app (`src/`), a Node server for the AI and sign-in
routes (`server/`, `api/`), a C# ASP.NET Core API (`backend/`), and PowerShell deploy
scripts for AWS (`backend/deploy/`). [NOTE.md](NOTE.md) and [docs/](docs/) explain
the design.

## How every change is made: spec, failing tests, code

Follow these steps in order. Don't skip one because the change "looks small"; most
recent fixes were for small changes that skipped them.

1. **Spec first.** For a feature or a behaviour change, write
   `docs/specs/<short-name>.md` from [the template](docs/specs/TEMPLATE.md): what
   changes, numbered acceptance criteria, and the edge cases (below). Show it to the
   user and wait for their OK before writing code. A bug fix needs no spec file:
   its acceptance criterion is "this repro no longer happens", stated in the PR.
2. **Failing tests next, in their own commit.** One or more tests per acceptance
   criterion (or one that reproduces the bug). Run them and confirm they fail **for
   the reason you expect**, not from a typo or a missing import. Commit them alone
   (`Failing tests: …`), like `96b4ac6`, so the review can see them fail first.
3. **Then the code:** the smallest change that makes them pass. Don't edit a test to
   make it pass unless the test itself was wrong, and if so, say so in the PR.
4. **Done means green, with output.** Run the checks below for every area the change
   touches and paste the summary lines in the PR. Never say "done", "fixed" or
   "should work" without that output. If a check can't run here (no AWS, no
   Postgres), say which one and why.

### Edge cases to put in every spec

These are where this repo's bugs have actually been:

- Two people at once: versions, 409s, races between requests.
- SQLite (laptop) vs PostgreSQL (RDS): timestamps, serialization failures, migrations.
- Roles and practices: front desk / provider / office manager, and practice scoping.
- Demo vs Cognito sign-in, and `Demo:AllowReset` on vs off.
- Empty, missing and first-run states: nothing created yet, a lookup that prints
  nothing, `None` from the AWS CLI.
- Windows PowerShell 5.1 quirks in `backend/deploy/`: names are case-insensitive (a
  variable can clash with a parameter), stderr from a native command becomes an
  error, comparisons on an empty result are silently false, `ConvertFrom-Json` passes
  a JSON array down the pipeline as one object, a single `[pscustomobject]` has no
  `.Count`, and `Get-Content -Raw` strings turn into objects in `ConvertTo-Json`.

## Checks

| Area touched                         | Run                                                  |
| ------------------------------------ | ---------------------------------------------------- |
| `src/`, `server/`, `api/`            | `npm run check` (types, lint, format, unit tests)    |
| UI flows                             | `npm run e2e`                                        |
| `backend/src/`                       | `cd backend; dotnet build -warnaserror; dotnet test` |
| `backend/deploy/`                    | `Invoke-Pester backend/deploy/tests` (Pester 5+)     |
| AI prompt (`server/parseBooking.ts`) | `npm run eval:ci` (needs `ANTHROPIC_API_KEY`)        |

The deploy tests use a fake AWS CLI ([fake-aws.ps1](backend/deploy/tests/fake-aws.ps1))
and never reach AWS. Never run `deploy.ps1`, `teardown.ps1` or `add-staff.ps1`
yourself: they change a real AWS account. The user runs them.

## Where tests go

- Pure logic in `src/lib/`: `*.test.ts` beside the file (Vitest).
- Components: `*.test.tsx` beside the component (Testing Library).
- User flows and accessibility: `e2e/*.e2e.ts` (Playwright + axe).
- C# rules: `backend/tests/FrontDesk.Api.Tests/Domain/`; endpoints: `.../Api/`.
- Deploy scripts: `backend/deploy/tests/*.Tests.ps1` (Pester).

## Other rules

- Keep [NOTE.md](NOTE.md)'s test counts and [docs/FEATURES.md](docs/FEATURES.md) in
  step with the change.
- Every PR fills in [the PR template](.github/pull_request_template.md).
