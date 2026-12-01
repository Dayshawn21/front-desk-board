# Front Desk API (C# / ASP.NET Core)

The server side of the front desk board, in C# on .NET 10. It does on a real
server what `src/api/schedule.ts` does in the browser: the schedule, booking,
status changes, moves, checkout payments, and the 409 when someone else
changed a visit first. The difference is that here the rules are
**enforced**: the browser can't skip them.

> **Fake data only.** The seed is the same invented practices, patients,
> fees, plans and 555-01xx phone numbers as the React app.

## Run the board against it

The staff board uses this API when `VITE_API_URL` is set, and the in-browser
mock when it isn't (the live demo and the tests). Two terminals:

```sh
# 1. The API
cd backend
dotnet run --project src/FrontDesk.Api --urls http://localhost:5187
```

```sh
# 2. The React app, pointed at it
VITE_API_URL=http://localhost:5187 npm run dev
```

In PowerShell, set the variable first: `$env:VITE_API_URL = "http://localhost:5187"; npm run dev`.

Sign in as anyone and the board loads, saves, moves and takes payments
through the API. **Reset demo data** in the account menu resets the server's
database. The switch is `src/api/staffApi.ts`; the HTTP client is
`src/api/server.ts`. Other people's changes show up within 10 seconds (or
when the tab gets focus), since the server can't push yet.

The patient pages (`/book`, `/patient`, `/check-in`) still use the mock in
both modes, so a visit a patient books there won't reach the API.

## Run the API on its own

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). No database
to install: locally it uses a SQLite file.

```sh
cd backend
dotnet test                       # rule tests + API tests
dotnet run --project src/FrontDesk.Api --urls http://localhost:5187
```

Then, signed in as the front desk (see [Sign-in](#sign-in)):

```sh
curl -H "X-Demo-User: u-rosa" "http://localhost:5187/api/practices/maple/schedule?date=2026-11-17"
```

The first run creates `src/FrontDesk.Api/frontdesk.db` with the seed data.
Delete that file to start fresh, and **after pulling changes to the tables**:
until migrations are added (see [What's next](#whats-next)), an old file
keeps its old tables and the API fails on the missing ones.

## What's in it

```
backend/
  src/FrontDesk.Api/
    Domain/      the rules, ported from src/lib: Overlap, Workflow, Permissions, Billing
    Data/        EF Core DbContext and the seed (src/mocks/seed.ts)
    Auth/        demo sign-in, and CurrentUser read from the claims
    Endpoints/   the HTTP routes
    Program.cs   setup: database, JSON, clock, auth, CORS
  tests/FrontDesk.Api.Tests/
    Domain/      xUnit versions of overlap.test.ts, workflow, permissions, billing
    Api/         the real app in memory against a throwaway SQLite file
  Dockerfile     the container image for AWS
```

### Endpoints

All of them need a signed-in user, except `/health`.

| Method  | Path                                                  | Does                                                                     |
| ------- | ----------------------------------------------------- | ------------------------------------------------------------------------ |
| `GET`   | `/health`                                             | For App Runner's health check                                            |
| `GET`   | `/api/me`                                             | Who is signed in                                                         |
| `GET`   | `/api/practices`                                      | Practices this user may open                                             |
| `GET`   | `/api/practices/{id}/schedule?date=2026-11-17`        | The day: practice, chairs, patients (with plans), visits, fees, payments |
| `POST`  | `/api/practices/{id}/appointments`                    | Book a visit                                                             |
| `PATCH` | `/api/practices/{id}/appointments/{visitId}`          | Status, notes, cancel reason, checklist                                  |
| `POST`  | `/api/practices/{id}/appointments/{visitId}/move`     | Another chair or time, same day                                          |
| `POST`  | `/api/practices/{id}/appointments/{visitId}/payments` | Record a pretend payment at checkout                                     |
| `POST`  | `/api/practices/{id}/payments/{paymentId}/void`       | Undo a payment (the record stays, voided)                                |
| `POST`  | `/api/demo/reset`                                     | Put the seed back (only with `Demo:AllowReset`)                          |

The JSON matches `src/types.ts`: camelCase fields, statuses like `"in-chair"`,
times like `"2026-11-17T09:00:00"` (practice wall clock, no time zone).
Errors are [problem details](https://www.rfc-editor.org/rfc/rfc9457) with a
`detail` message written for the person at the desk.

### What the server enforces

| Rule                                                                      | Response |
| ------------------------------------------------------------------------- | -------- |
| Not signed in                                                             | 401      |
| Staff open only their own practice; the office manager can switch         | 403      |
| Each role's permissions (the table in `docs/ARCHITECTURE.md`)             | 403      |
| A visit, patient or chair from another practice                           | 404      |
| Only real workflow steps (no jumping from scheduled to completed)         | 409      |
| No-show only after the start time                                         | 409      |
| A save based on an old version: nothing saved, the current visit returned | 409      |
| Booking or moving onto a taken chair (back to back is fine)               | 409      |
| Outside opening hours, cancel without a reason, a time with a zone        | 400      |
| A payment before checkout                                                 | 409      |
| A payment of $0, more than the balance, or with an unknown method         | 400      |

The balance comes from the server's own fee list and the patient's plan, never
from what the browser says is owed.

Two layers stop lost updates. The request carries the `version` it was based
on, and the database also checks it when saving (`Version` is an EF Core
concurrency token), so two saves at the same instant can't both win. Booking
checks the slot and inserts inside one serializable transaction, for the same
reason.

### Sign-in

For now, sign-in works like the React app's "pick a user" page: send
`X-Demo-User` with `u-rosa` (front desk), `u-okafor` (provider) or `u-theo`
(office manager). There's no password, so it isn't security. It's there so the
permission rules can be tested before real sign-in exists.

The endpoints only read claims (user id, role, practice) through
`CurrentUser`, so replacing the demo scheme with Cognito changes `Program.cs`
and nothing else.

### The clock

Like the app, the demo runs at Tue Nov 17, 2026, 9:40 AM (`Demo:Now` in
`appsettings.json`), which is what decides whether a no-show is allowed yet.
Remove that setting to use the real clock.

## Deploying to AWS

The plan, in order. Each step builds on the one before.

1. **Database: Amazon RDS for PostgreSQL.** Create a small instance
   (`db.t4g.micro`). Point the API at it with two settings:
   `Database__Provider=Postgres` and
   `ConnectionStrings__FrontDesk=Host=...;Database=frontdesk;Username=...;Password=...`.
   The code is the same; only the EF Core provider changes.
2. **Secrets: AWS Secrets Manager.** Keep the database password there, never
   in `appsettings.json` or the image. App Runner can read a secret straight
   into an environment variable.
3. **Hosting: AWS App Runner.** Build the image (`docker build -t front-desk-api .`
   in `backend/`), push it to Amazon ECR, and create an App Runner service
   from it on port 8080 with `/health` as the health check. Later, ECS Fargate
   behind a load balancer is the same image with more control.
4. **Sign-in: Amazon Cognito.** One user pool, a `role` and `practice` custom
   attribute per staff member, and `AddJwtBearer` in place of the demo scheme.
5. **The React app: S3 + CloudFront.** Build it with `VITE_API_URL` set to
   the App Runner address, and set the API's `Cors:Origins` to the
   CloudFront address. Turn `Demo:AllowReset` off for anything that isn't a
   demo.
6. **Logs: Amazon CloudWatch**, which App Runner sends stdout to already.

**Costs:** RDS and App Runner aren't free once the AWS free tier ends. Set a
billing alarm (AWS Budgets) before creating anything.

## What's next

- **EF Core migrations** in place of `EnsureCreated`, so schema changes are
  versioned, run on deploy, and don't need the local database deleted.
- **Not ported yet:** the patient portal (sign-up, sign-in, password reset,
  booking), the AI booking route (still a Vercel function), and pushed live
  updates (SignalR or server-sent events, in place of the 10-second check).
- **Time zones:** practices have no time zone yet, so `Demo:Now` or the
  server's clock stands in for "now at the practice".
