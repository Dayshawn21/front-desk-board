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
database (locally only: see [Reset demo data](#reset-demo-data)). The switch is `src/api/staffApi.ts`; the HTTP client is
`src/api/server.ts`. Other people's changes show up within 10 seconds (or
when the tab gets focus), since the server can't push yet.

The patient pages (`/book`, `/patient`, `/check-in`, sign-up, password reset)
use the API too, through `src/api/patientApi.ts` and `src/api/patientServer.ts`:
a visit a patient books or checks in shows on the board. Sign in as
`owen.hart@example.com` / `demo1234` (every seed patient has a login like it in
Demo mode).

### Real sign-in from the board

With the API in Cognito mode (`deploy.ps1 -Auth Cognito`, which prints the
pool and client ids), give the React app the same pool, in `.env.local`:

```sh
VITE_API_URL=https://<the service URL>
VITE_COGNITO_USER_POOL_ID=us-east-2_…
VITE_COGNITO_CLIENT_ID=…
```

The sign-in page then asks for an email and password instead of listing the
demo users. It handles the first sign-in (the temporary password from the
invitation email, then a new one) and "Forgot password?" (a code by email).
Each request sends the Cognito access token, which Amplify refreshes; the
board learns the person's role and practice from `GET /api/me`. Someone with no
role or practice group is told so and signed out. A reload keeps you signed
in until the refresh token runs out (12 hours). Amplify is loaded only in this
mode, so the demo build doesn't download it. The code is
`src/session/cognito.ts` and `src/components/CognitoSignIn.tsx`.

## Run the API on its own

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download). No database
to install: locally it uses a SQLite file.

```sh
cd backend
dotnet test                       # rule tests + API tests, on SQLite
dotnet run --project src/FrontDesk.Api --urls http://localhost:5187
```

To run the API tests on PostgreSQL instead (CI runs both), point
`FRONTDESK_TEST_POSTGRES` at a server whose user may create databases. Each
test creates and drops its own:
`FRONTDESK_TEST_POSTGRES="Host=localhost;Username=...;Password=...;Database=postgres" dotnet test`.

Then, signed in as the front desk (see [Sign-in](#sign-in)):

```sh
curl -H "X-Demo-User: u-rosa" "http://localhost:5187/api/practices/maple/schedule?date=2026-11-17"
```

The first run creates `src/FrontDesk.Api/frontdesk.db` from the migrations
and loads the seed data. Later runs apply any new migrations, so pulling a
change to the tables doesn't mean deleting the file. Delete it to start fresh.

One exception: a `frontdesk.db` made **before** the API used migrations has
the tables but no migration history. The API stops at startup and says so;
delete that file once and it's rebuilt.

## The database: EF Core migrations

The tables come from EF Core migrations, and there are **two sets**, because
a migration is written for one database: `Data/Migrations/Sqlite` for a
laptop and `Data/Migrations/Postgres` for RDS. Each has its own context type
(`SqliteFrontDeskDb`, `PostgresFrontDeskDb`, both a `FrontDeskDb`), and the
endpoints only see `FrontDeskDb`.

On startup the API applies any migrations the database doesn't have yet
(`Database:MigrateOnStartup`, on by default), then seeds an empty database.
EF Core holds a lock while migrating, so two tasks starting at once don't
apply the same migration twice.

### Changing the tables

Change the model (`Domain/`, `Data/FrontDeskDb.cs`), then add a migration
**for both providers**, from `backend/`:

```sh
dotnet tool restore
dotnet ef migrations add <Name> --project src/FrontDesk.Api --context SqliteFrontDeskDb --output-dir Data/Migrations/Sqlite
dotnet ef migrations add <Name> --project src/FrontDesk.Api --context PostgresFrontDeskDb --output-dir Data/Migrations/Postgres
```

Read both generated files before committing: a rename can come out as a drop
and an add, which loses the column's data. A test (`MigrationTests`) fails
while either set is behind the model, so a forgotten migration can't reach
`main`.

To migrate as its own deploy step instead of at startup, set
`Database:MigrateOnStartup=false` and apply the Postgres migrations before
starting the new version. Always name the context **and** the database, so
the tools can't pick another one:

```sh
dotnet ef database update --project src/FrontDesk.Api --context PostgresFrontDeskDb \
  --connection "Host=<rds endpoint>;Database=frontdesk;Username=frontdesk;SSL Mode=Require"
```

(`PGPASSWORD` holds the password, as for the app. A migration bundle,
`dotnet ef migrations bundle`, takes the same `--connection`.) Without
`--connection`, the tools use the app's own settings, the same way the app
does: `ConnectionStrings__FrontDesk` and `Database__Provider`, then
`appsettings.json`. With none for PostgreSQL, they stop and say what to set,
rather than migrate some default database.

## What's in it

```
backend/
  src/FrontDesk.Api/
    Domain/      the rules, ported from src/lib: Overlap, Workflow, Permissions, Billing, OpenTimes
    Data/        EF Core DbContext, migrations (one set per database), the seed (src/mocks/seed.ts)
    Auth/        staff sign-in (demo header or Cognito tokens), CurrentUser from the claims,
                 and patient sessions, passwords and rate limits
    Endpoints/   the HTTP routes
    Program.cs   setup: database, JSON, clock, auth, CORS
  tests/FrontDesk.Api.Tests/
    Domain/      xUnit versions of overlap.test.ts, workflow, permissions, billing
    Api/         the real app in memory against a throwaway SQLite or PostgreSQL database
  Dockerfile     the container image for AWS
```

### Endpoints

The staff routes need a signed-in staff user; `/health` and the public patient
routes need nothing; the other patient routes need a patient session (below).

**Try them on the [Swagger page](https://front-desk-api-d53f1b3c.azurewebsites.net/swagger)**
(`/swagger` on any running API; its address alone redirects there). Press
**Authorize**, enter `u-rosa`, `u-okafor` or `u-theo`, and **Execute**: the
same rules apply as from the board, so a provider booking a visit gets a 403.
The page reads the OpenAPI description at `/openapi/v1.json`, built by
ASP.NET Core's own OpenAPI support from the endpoints' summaries and response
types (`ApiDocs.cs`). The demo user is remembered across reloads. Under
`-Auth Cognito`, Authorize takes an access token instead, and the page doesn't
remember it (it would stay in the browser's localStorage), so paste it again after
a reload. Both are public: they describe the API, and every call still has to
sign in.

| Method  | Path                                                  | Does                                                                     |
| ------- | ----------------------------------------------------- | ------------------------------------------------------------------------ |
| `GET`   | `/health`                                             | For the load balancer's health check                                     |
| `GET`   | `/api/me`                                             | Who is signed in                                                         |
| `GET`   | `/api/practices`                                      | Practices this user may open                                             |
| `GET`   | `/api/practices/{id}/schedule?date=2026-11-17`        | The day: practice, chairs, patients (with plans), visits, fees, payments |
| `POST`  | `/api/practices/{id}/appointments`                    | Book a visit                                                             |
| `PATCH` | `/api/practices/{id}/appointments/{visitId}`          | Status, notes, cancel reason, checklist                                  |
| `POST`  | `/api/practices/{id}/appointments/{visitId}/move`     | Another chair or time, same day                                          |
| `POST`  | `/api/practices/{id}/appointments/{visitId}/payments` | Record a pretend payment at checkout                                     |
| `POST`  | `/api/practices/{id}/payments/{paymentId}/void`       | Undo a payment (the record stays, voided)                                |
| `POST`  | `/api/demo/reset`                                     | Put the seed back (only with `Demo:AllowReset`; otherwise 404)           |

The patient side ([spec](../docs/specs/patient-auth-server.md)), all under
`/api/patient`:

| Method | Path                                    | Sign-in    | Does                                                       |
| ------ | --------------------------------------- | ---------- | ---------------------------------------------------------- |
| `POST` | `/sign-up`                              | none       | New patient and account at an office; returns `{ token }`  |
| `POST` | `/sign-in`                              | none       | Email and password; returns `{ token }`                    |
| `POST` | `/sign-out`                             | session    | Ends this session (204 even if it had already ended)       |
| `GET`  | `/me?date=`                             | session    | Own details, office and visits that day, with bills        |
| `GET`  | `/visits/{id}`                          | session    | One own visit; anyone else's is 404, like a missing one    |
| `POST` | `/visits`                               | session    | Book an open time at their own office                      |
| `POST` | `/visits/{id}/check-in`                 | session    | Their two checklist boxes and/or "I'm here"                |
| `POST` | `/change-password`                      | session    | Needs the current password; ends the other sessions        |
| `GET`  | `/practices`                            | none       | The offices                                                |
| `GET`  | `/practices/{id}/open-times?minutes=30` | none       | Start and end times only, today, from now on               |
| `POST` | `/forgot-password`                      | none       | Always 204; emails a 30-minute, one-use link to an account |
| `POST` | `/reset-password`                       | reset link | New password; ends every session                           |
| `GET`  | `/demo-inbox`                           | none       | The "sent" emails, newest first; Demo mode only, else 404  |

The JSON matches `src/types.ts`: camelCase fields, statuses like `"in-chair"`,
times like `"2026-11-17T09:00:00"` (practice wall clock, no time zone).
Errors are [problem details](https://www.rfc-editor.org/rfc/rfc9457) with a
`detail` message written for the person at the desk.

### What the server enforces

| Rule                                                                      | Response |
| ------------------------------------------------------------------------- | -------- |
| Not signed in                                                             | 401      |
| Reset demo data where `Demo:AllowReset` is off (production, by default)   | 404      |
| Staff open only their own practice; the office manager can switch         | 403      |
| Each role's permissions (the table in `docs/ARCHITECTURE.md`)             | 403      |
| A visit, patient or chair from another practice                           | 404      |
| Only real workflow steps (no jumping from scheduled to completed)         | 409      |
| No-show only after the start time                                         | 409      |
| A save based on an old version: nothing saved, the current visit returned | 409      |
| A status, notes, cancel-reason change or a move with no `version` at all  | 400      |
| Booking, moving or restoring onto a taken chair (back to back is fine)    | 409      |
| Outside opening hours, cancel without a reason, a time with a zone        | 400      |
| A cancel reason on a visit that isn't cancelled                           | 400      |
| A payment before checkout                                                 | 409      |
| A payment of $0, more than the balance, or with an unknown method         | 400      |

The balance comes from the server's own fee list and the patient's plan, never
from what the browser says is owed.

Lost updates are stopped at two levels:

- **One visit:** every change that overwrites (status, notes, the cancel
  reason, a move) must send the `version` it was based on, and the database
  checks it again when saving (`Version` is an EF Core concurrency token).
  Checklist ticks merge box by box, so they need no version. A repeated cancel
  keeps the saved reason; a new reason replaces it.
- **One chair, or one balance:** booking, moving, restoring a cancelled
  visit, status and notes changes, and payments all check and then write
  inside one serializable transaction (`Serializable` in
  `ScheduleEndpoints.cs`). If two desks act at the same moment, the database
  refuses one and it gets a 409. Tests fire 10 of the same request at once to
  prove it.

On PostgreSQL, visit times are `timestamp without time zone`: they're
practice wall-clock times, and Npgsql would otherwise refuse them.

### Sign-in

`Auth:Mode` picks one of two, never both:

- **`Demo`** (the default: local dev, the tests, the demo). Like the React
  app's "pick a user" page: send `X-Demo-User` with `u-rosa` (front desk),
  `u-okafor` (provider) or `u-theo` (office manager). There's no password, so
  it isn't security.
- **`Cognito`**: real sign-in with Amazon Cognito. Send the user's **access
  token** as `Authorization: Bearer <token>`; the demo header is then ignored.
  Set `Cognito:Region`, `Cognito:UserPoolId` and `Cognito:ClientId`
  (`deploy.ps1 -Auth Cognito` does). The API checks the signature against the
  pool's published keys, the issuer, the expiry, that it's an access token
  (not the ID token), and that it was issued to this app's client.

In Cognito, a staff member's role and practice are **groups**, because access
tokens carry groups but not custom attributes: one of `front-desk`,
`provider` or `office-manager`, plus one `practice-<id>` (`practice-maple`).

| Sign-in                                                              | Response |
| -------------------------------------------------------------------- | -------- |
| No token, a bad or expired one, an ID token, another app's or pool's | 401      |
| A good token, but not exactly one role group and one practice group  | 403      |

The endpoints only read claims (user id, role, practice) through
`CurrentUser` (`Auth/CognitoAuth.cs` turns the token into them), so every
permission rule above applies the same way in both modes.

### Patient sign-in

Patients don't use Cognito or the demo header: they have the API's own
accounts, in either `Auth:Mode`. A password is stored as an ASP.NET Core
`PasswordHasher` hash. Sign-in returns a random session token (`fdp_…`), sent
back as `Authorization: Bearer fdp_…`; the database keeps only its SHA-256. A
session ends after 8 hours unused, 7 days after sign-in, on sign-out, or when
the password changes. A patient session carries no role or practice, so it
opens no staff route, and a staff header or Cognito token opens no patient
route.

Rate limits, on the server: 5 wrong passwords per email and 5 wrong current
passwords per patient in 15 minutes lock that sign-in or change (429 with the
minutes left); 3 reset emails per address in 15 minutes, after which nothing
more is sent; and 20 sign-in, sign-up and forgot-password requests per IP in 15
minutes (in memory, per instance). These use the real clock, not `Demo:Now`.
The per-IP limit needs the client's address: behind a load balancer or App
Service, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` (both deploy scripts
do).

In Demo mode only, the seed patients get logins (`<first>.<last>@example.com`,
password `demo1234`), sign-up takes only `@example.com` addresses (the demo
server is shared), and `GET /api/patient/demo-inbox` shows the reset emails.
Under Cognito there are no seeded logins and no inbox: a real deployment needs
an email service for reset links (not built).

### Demo sign-in only where it's asked for

Demo sign-in lets anyone in as any staff member with no password, so in Demo mode the
API refuses to start unless `Demo:AllowSignIn` is on. A server meant for real data
can't come up in Demo mode by mistake (say, with `Auth:Mode` left unset); it stops
with a message saying to use Cognito, or to turn the setting on for a fake-data demo.

| Where                                | Environment   | Demo sign-in                        |
| ------------------------------------ | ------------- | ----------------------------------- |
| `dotnet run` (the launch profile)    | `Development` | on (`appsettings.Development.json`) |
| The tests                            | `Testing`     | on                                  |
| Azure (`deploy/azure/deploy.ps1`)    | `Production`  | on: it's the public demo            |
| AWS with `deploy.ps1` (`-Auth Demo`) | `Production`  | on                                  |
| AWS with `deploy.ps1 -Auth Cognito`  | `Production`  | off; Cognito signs in               |
| Anything else in Demo mode           | `Production`  | **the API doesn't start**           |

### Reset demo data

The board's **Reset demo data** wipes every practice back to the seed, so
the API only allows it where `Demo:AllowReset` is on:

| Where                                       | Environment   | Reset                                 |
| ------------------------------------------- | ------------- | ------------------------------------- |
| `dotnet run` (the launch profile)           | `Development` | on (`appsettings.Development.json`)   |
| The tests                                   | `Testing`     | on                                    |
| AWS, and anything else (`appsettings.json`) | `Production`  | **off**: a 404 saying it's turned off |
| AWS deployed with `deploy.ps1 -AllowReset`  | `Production`  | on, for a demo                        |

When it's off, the board says "Demo data wasn't reset: Resetting the demo
data is turned off on this server."

### The clock

Like the app, the demo runs at Tue Nov 17, 2026, 9:40 AM (`Demo:Now` in
`appsettings.json`), which is what decides whether a no-show is allowed yet.
Remove that setting to use the real clock.

## Deploying to Azure (free)

The [C# demo](https://front-desk-board-csharp.vercel.app/) runs here: one
Linux web app on Azure App Service's **Free (F1)** tier, with SQLite as the
database, so there's no database server, load balancer or public IP to pay
for. From `backend/`, in PowerShell, signed in with `az login`:

```powershell
./deploy/azure/deploy.ps1     # create what's missing, build, upload, wait for /health
./deploy/azure/teardown.ps1   # delete the resource group (the app and its plan)
```

| Piece                | What                                                                                                  |
| -------------------- | ----------------------------------------------------------------------------------------------------- |
| **Resource group**   | `front-desk-board`, holding everything below                                                          |
| **App Service plan** | `front-desk-board-free`: Free (F1), Linux, in `westus3` (`-Location` to change)                       |
| **Web app**          | `front-desk-api-<start of your subscription id>`, .NET 10, HTTPS only, Demo sign-in, reset on         |
| **Database**         | SQLite at `/tmp/frontdesk.db` on the app's own disk: a restart or redeploy starts again from the seed |
| **CORS**             | the C# demo's Vercel address and `http://localhost:5173` (`-SiteOrigins` to change)                   |

What the Free tier means: the app sleeps after about 20 idle minutes and the
next request wakes it (the board says "Waking up the server…" meanwhile). The
`Keep API warm` workflow calls `/health` every 10 minutes to stop that most of
the time (GitHub can run it late), so the demo's data now lasts until the next
deploy or restart rather than resetting on each wake. The app
gets 60 CPU minutes a day. A new free subscription may have a Free-tier
quota of 0 in some regions ("Operation cannot be completed without
additional quota"); `westus3` worked when `centralus`, `eastus`, `eastus2`
and `westus2` didn't.

The C# demo is a second Vercel project, `front-desk-board-csharp`, built from
this repository with `VITE_API_URL` set to the web app's address. **Fill in
with AI** there needs the project's own `ANTHROPIC_API_KEY`.

**Deploys after every merge.** When CI passes on `main`, the
[Deploy API to Azure](../.github/workflows/deploy-azure.yml) workflow builds
the API from the commit CI tested, uploads it, and waits for `/health`, so the
API and both Vercel sites stay on the same commit. It also runs by hand from
the Actions tab (on `main`). Each deploy restarts the app, which puts the
demo's shared data back to the seed.

It signs in to Azure with **OpenID Connect**, so no password or secret is
stored anywhere. The Azure app `front-desk-board-github-deploy` trusts only
GitHub Actions on this repository's `main` branch, and can only manage the one
web app (the **Website Contributor** role on it). Its ids are repository
variables (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`,
`AZURE_WEBAPP_NAME`). The workflow ships code only: settings such as CORS, the
database and the sign-in mode stay with `deploy.ps1`.

**If you set up that trust again** (a new Azure app, or a new subscription),
give the Azure app a federated credential for each form of the subject GitHub
may send. Azure has to match it exactly:

| Subject                                                                    | Why                                        |
| -------------------------------------------------------------------------- | ------------------------------------------ |
| `repo:Dayshawn21@42162189/front-desk-board@1461882273:ref:refs/heads/main` | what GitHub sends now: owner and repo ids  |
| `repo:Dayshawn21/front-desk-board:ref:refs/heads/main`                     | the older form, kept in case it comes back |

Issuer `https://token.actions.githubusercontent.com`, audience
`api://AzureADTokenExchange`. A failed sign-in (`AADSTS700213: No matching
federated identity record`) prints the subject GitHub sent in the **azure/login**
step's log; add a credential for that exact string:

```powershell
az ad app federated-credential create --id <AZURE_CLIENT_ID> --parameters credential.json
```

Keep the workflow free of `environment:`. It would change the subject to
`...:environment:<name>`, and neither credential above would match.

## Deploying to AWS

One script sets it all up, and one takes it all down. From `backend/`, in
PowerShell, signed in with `aws login`:

```powershell
./deploy/deploy.ps1                 # create what's missing, build, push, deploy (first run ~15 min)
./deploy/deploy.ps1 -Auth Cognito   # the same, with real sign-in (Amazon Cognito)
./deploy/deploy.ps1 -AllowReset     # a demo: let "Reset demo data" wipe it (off otherwise)
./deploy/add-staff.ps1 -Email rosa@example.com -Role front-desk -Practice maple
./deploy/teardown.ps1               # delete all of it, database data included
```

`-Auth Cognito` also creates the staff user pool `front-desk-board-staff`
(Lite tier, sign-in by email, no self sign-up), a browser app client with no
secret (SRP sign-in, 1-hour access tokens), and the role and practice groups.
`add-staff.ps1` invites someone: Cognito emails them a temporary password and
they choose their own at first sign-in. Run it again to change their role or
practice. Without `-Auth Cognito` the API stays on the demo header (the
default, so the board keeps working until the React app can sign in).

Run `deploy.ps1` again after a change to ship it: it builds a new image
tagged with the commit and rolls the service onto it. No Docker needed; the
.NET SDK builds the image and pushes it to Amazon ECR itself.

What it creates in `us-east-2` (`-Region` to change), all tagged
`project=front-desk-board`:

| Piece                         | What                                                                                                                              |
| ----------------------------- | --------------------------------------------------------------------------------------------------------------------------------- |
| **Amazon RDS for PostgreSQL** | `frontdesk-db`: PostgreSQL 17, `db.t4g.micro`, 20 GB, encrypted, **not reachable from the internet**                              |
| **AWS Secrets Manager**       | `frontdesk/db-password`, generated by AWS. The task gets it as `PGPASSWORD`, which Npgsql reads, so no connection string holds it |
| **Amazon ECR**                | `front-desk-api`: ARM64 images, scanned on push, the last 5 kept                                                                  |
| **Amazon ECS Express Mode**   | `front-desk-api`: one Fargate task (0.25 vCPU, 0.5 GB, Graviton), up to 2, behind an HTTPS load balancer with its own URL         |
| **Security groups**           | `frontdesk-api` for the tasks; `frontdesk-db` lets in port 5432 from that group only                                              |
| **IAM roles**                 | `frontdesk-task-execution` (pull the image, write logs, read that one secret) and `frontdesk-ecs-express-infrastructure`          |
| **Amazon Cognito**            | With `-Auth Cognito` only: user pool `front-desk-board-staff`, app client `front-desk-board-web`, role and practice groups        |

Logs go to Amazon CloudWatch. ECS Express Mode replaced AWS App Runner, which
stopped taking new customers on April 30, 2026.

**Costs:** roughly $40–50 a month, mostly the load balancer and public IPv4
addresses; the task and the database are the smaller part. On an AWS Free plan
account that comes out of the credits. Run `teardown.ps1` when you're not
demoing it.

**Deployed with the demo header, it's not secured:** anyone with the URL can
change the fake data (and reset it, with `-AllowReset`). Before anything real:

1. **Deploy with `-Auth Cognito`**, invite staff with `add-staff.ps1`, and
   build the React app with the Cognito settings (see
   [Real sign-in from the board](#real-sign-in-from-the-board)).
2. **The React app: S3 + CloudFront or Amplify.** Build it with
   `VITE_API_URL` set to the service URL, and set the API's `Cors:Origins` to
   the site's address.

## Running a demo

Two parts: the **main walkthrough** in Demo mode, where the staff picker
switches roles in one click with no passwords or email, and an optional
**technical demo** of real sign-in with Cognito. One deployment runs one
mode, so don't mix them.

### The day before

- [ ] From `backend/`: `./deploy/deploy.ps1 -AllowReset` (Demo mode, reset
      on). The first run takes about 15 minutes; it prints the service URL.
- [ ] Open `<service URL>/health` and wait for it to answer (up to a minute
      after the deploy).
- [ ] In `.env.local`, set `VITE_API_URL=https://<service URL>` with **no**
      `VITE_COGNITO_*` lines, then `npm run dev`. Set the API's `Cors:Origins`
      if the board isn't on `http://localhost:5173`.
- [ ] Walk the script below once, then **Reset demo data** (account menu).

### The walkthrough (Maple Street Dental, Tue Nov 17, 9:40 AM)

1. **Rosa Jimenez, front desk.** Open **Lena Ortiz** in the red
   double-booking banner, **Move to…** 11:30 AM in Chair 2: the banner
   clears. Mark **Priya Shah** (8:00, never arrived) as a no-show. Open
   **Ana Diaz** (checked out) and record $50 cash: the balance drops to
   $140.00. Book a visit from an empty spot on the schedule.
2. **Dr. Amara Okafor, provider.** Open **Jon Kim** (arrived) and **Seat**
   him. The buttons Rosa used (book, check in, move, cancel, payments) are
   gone, and the API answers 403 if they're sent anyway.
3. **Theo Grant, office manager.** **Today's billing** shows Ana's $50.
   Switch to **Riverbend Family Dental** with the practice switcher; Rosa and Dr. Okafor
   can't.
4. **Two tabs:** change a visit as Rosa in one; within 10 seconds (or on
   focus) the other tab shows it.
5. **Reset demo data** to start over.

Leave out **Fill in with AI**: it isn't on this API yet (see
[What's next](#whats-next)), so show it on the
[live demo](https://front-desk-board.vercel.app/) instead. The patient pages
work here: sign in at `/patient` as `owen.hart@example.com` / `demo1234`, check
in, and the visit turns Arrived on the board.

### Optional: real sign-in with Cognito

A separate deployment, prepared ahead so nobody types a temporary password
live:

- [ ] `./deploy/deploy.ps1 -Auth Cognito -AllowReset`; note the pool and
      client ids it prints.
- [ ] Invite one account per role. Gmail plus addresses all arrive in your
      own inbox but are separate users to Cognito:

      ```powershell
      ./deploy/add-staff.ps1 -Email you+rosa@gmail.com -Role front-desk -Practice maple
      ./deploy/add-staff.ps1 -Email you+okafor@gmail.com -Role provider -Practice maple
      ./deploy/add-staff.ps1 -Email you+theo@gmail.com -Role office-manager -Practice maple
      ```

- [ ] Add the `VITE_COGNITO_*` lines to `.env.local`
      ([Real sign-in from the board](#real-sign-in-from-the-board)), sign in
      as each account once, and change its temporary password.
- [ ] To show: the email sign-in page, the role coming from the Cognito
      groups, and that the API rejects a request with no token (401).

### Afterwards

- [ ] `./deploy/teardown.ps1`. A running deployment costs about $40–50 a
      month.
- [ ] Comment out the AWS lines in `.env.local` so `npm run dev` goes back
      to the in-browser mock.

## What's next

- **Not ported yet:** the AI booking route (still a Vercel function), and pushed live
  updates (SignalR or server-sent events, in place of the 10-second check).
- **Time zones:** practices have no time zone yet, so `Demo:Now` or the
  server's clock stands in for "now at the practice".
