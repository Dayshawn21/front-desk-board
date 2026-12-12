# Front Desk Board

A scheduling board for the front desk of a **fictional** dental office: chairs as
columns, patients moving from check-in to checkout, double-bookings flagged, and new
visits booked with an optional AI assist. Built with React, TypeScript, Tailwind and
TanStack Query, and tested with Vitest, Playwright and axe, with a
[C# / ASP.NET Core API](#the-c-api) that enforces the same rules on a real server.

[![CI](https://github.com/Dayshawn21/front-desk-board/actions/workflows/ci.yml/badge.svg)](https://github.com/Dayshawn21/front-desk-board/actions/workflows/ci.yml)

**[Live demo](https://front-desk-board.vercel.app/)** ·
**[Live demo on the C# API](https://front-desk-board-csharp.vercel.app/)** ·
[API docs (Swagger)](https://front-desk-api-d53f1b3c.azurewebsites.net/swagger) ·
[Architecture](docs/ARCHITECTURE.md) · [Design notes](NOTE.md) ·
[Guided tour](docs/TOUR.md) · [All features](docs/FEATURES.md)

The second demo is the same staff board talking to the
[C# / ASP.NET Core API](backend/README.md) on Azure, where the server enforces
every rule (permissions, workflow steps, double-bookings, conflicting edits).
Everyone using it shares one database, so you may see other visitors' changes;
**Reset demo data** in the account menu starts it over. It runs on a free host
that sleeps when idle; a scheduled ping keeps it awake most of the time, but the
first load can still take a moment.

> **Fake data only.** Every patient, practice and provider is invented, and phone
> numbers use the 555-01xx range reserved for fiction. In the main demo, sign-in and
> the "server" are browser mocks; see [what's real and what's mocked](#whats-real-and-whats-mocked).

**Watch the 68-second demo** (captions, no sound needed):

https://github.com/user-attachments/assets/c285bfa1-15a6-41fa-a3ff-a8b539812881

## What it shows

- **Server state done properly.** TanStack Query with per-practice cache keys,
  mutations that invalidate and refetch, and Undo on every status change and move. A 409 is
  returned when someone else just took a time slot, or changed the visit since you
  loaded it (each visit has a version), so nobody silently overwrites anyone. Other
  open tabs update without a reload.
- **Rules as pure, tested functions.** The status workflow, role permissions, overlap
  detection and the open-slot finder live in `src/lib` with no React in them. They were
  built test-first, and the UI just renders their results.
- **AI with guardrails.** Claude turns a typed request into form fields, through a
  server route that keeps the API key off the browser. Code picks the open times, and a
  person books. A 51-case eval measures how accurate it is, and CI re-runs it whenever
  the prompt changes.
- **A morning huddle.** A strip at the top of the board counts today's patients,
  visits still to confirm, open slots from now until close, and patients who owe
  money. Each number comes from a pure function (`src/lib/huddle.ts`), and the
  C# API serves the same balances.
- **Checkout billing.** A checked-out visit shows its line items, an insurance
  estimate and the patient's share, with a pretend **Record payment** and Undo. The
  estimate is a pure function in integer cents with a tested rounding rule. The
  patient sees their own bill, read only, on "Your visits". Fees and
  plans are made up, nothing is charged, and claims aren't built
  ([what's mocked](docs/WHAT-IS-MOCKED.md)).
- **Roles and multiple practices.** Front desk, provider and office manager each see
  only the actions they're allowed. Data is scoped per practice, and only the office
  manager can switch practices.
- **A patient side on the same rules.** Patients book online and check in from their
  phone, with times from the same slot finder and the same double-booking check. A
  check-in shows up live on the desk's board. Patients see only their own visits, and
  someone else's check-in link reads "not found", the same as a link that doesn't exist.
- **Accessibility built in.** Dialogs trap and return focus, tabs follow the ARIA
  pattern, and changes are announced. axe runs on every screen in both themes, in CI.

## The C# API

[`backend/`](backend/README.md) is the board's server in **C# on .NET 10**
(ASP.NET Core minimal APIs and EF Core). It does on a real server what the
browser mock does in the main demo, with one difference: the rules are
**enforced**, so a request the board would never send still gets refused.

**See it run:** the [C# demo](https://front-desk-board-csharp.vercel.app/) is the
same board on this API, and the [Swagger page](https://front-desk-api-d53f1b3c.azurewebsites.net/swagger)
lets you call it yourself. Press Authorize and enter `u-okafor` (a provider), and a
booking comes back 403.

- **Rules on every request.** Sign-in (401), the role permissions (403), staying in
  your own practice (403, or 404 for another practice's records), real workflow
  steps only, opening hours, and no double-booking (409). The board's own rule
  table is enforced here, not just used to hide buttons.
  ([`ScheduleEndpoints.cs`](backend/src/FrontDesk.Api/Endpoints/ScheduleEndpoints.cs))
- **No lost updates.** Each visit has a version that EF Core checks as a
  concurrency token: a save based on an old copy changes nothing and gets a 409
  with the current visit. Booking, moving and payments check and write inside one
  serializable transaction, and tests fire 10 identical requests at once to prove
  only one wins.
- **Money in integer cents, from the server's own data.** The balance comes from
  the fee list and the patient's plan on the server, never from what the browser
  says is owed.
- **Two databases, one model.** SQLite locally and on the free host, PostgreSQL in
  AWS, each with its own EF Core migrations, applied at startup under a lock.
- **Two sign-in modes.** Demo users by header, or real Amazon Cognito: JWT access
  tokens checked against the pool's keys, with role and practice from Cognito
  groups.
- **Described by its own code.** ASP.NET Core's OpenAPI support builds the
  description the Swagger page reads, from each endpoint's summary and response
  types ([`ApiDocs.cs`](backend/src/FrontDesk.Api/ApiDocs.cs)).
- **Patient sign-in on the server.** Patients have their own accounts on the API
  (hashed with ASP.NET Core's `PasswordHasher`), sessions as bearer tokens stored
  only as hashes, and the rate limits (per email, per patient, per IP) kept by the
  server, so a patient sees only their own visits whatever the browser does
  ([spec](docs/specs/patient-auth-server.md)).
- **Tested against both databases.** 319 xUnit tests start the real app in memory
  (`WebApplicationFactory`) and call it over HTTP. CI runs them on SQLite and on a
  PostgreSQL 17 service.
- **Deployable two ways, from scripts.** Free on Azure App Service (the C# demo),
  or on AWS with ECS Express Mode, RDS PostgreSQL and Secrets Manager. Each has a
  teardown script, and the AWS scripts have their own Pester tests in CI.
  ([Deploying](backend/README.md#deploying-to-azure-free))

Not ported yet: the AI route is still a Vercel function; [what's next](backend/README.md#whats-next) lists them.

## Try it in a minute

1. Open the **[live demo](https://front-desk-board.vercel.app/)** and sign in as
   **Rosa Jimenez** (front desk). There's no password; you pick a user.
2. Click **Lena Ortiz**, one of the two visits in the red double-booking banner, then
   **Check in**. Undo is in the toast.
3. Click **New appointment**, type "60 min cleaning for Ana Diaz this afternoon with
   Hygienist Patel", and press **Fill in with AI**. Then pick a time and book.
4. In a second tab, book as a patient at [/book](https://front-desk-board.vercel.app/book)
   (`grace.liu@example.com`, password `demo1234`). The visit appears on the board in
   the first tab.

The [guided tour](docs/TOUR.md) covers roles, cancelling, no-shows, patient check-in
from a phone, and the error states, and lists every [demo patient login](docs/TOUR.md).

![The schedule: the morning huddle strip (15 patients today, 5 not confirmed, 6 open slots, 4 balances due), three chairs of visits with each patient's date of birth and colour-coded status, a "now" line at 9:40 AM, and a red banner for a double-booking in Chair 2](docs/images/board-light.png)

<p>
  <img src="docs/images/ai-assist.png" width="76%" alt="The New appointment panel in dark mode: the AI filled in patient, visit type, length, chair and time of day, and three open times are offered">
  <img src="docs/images/patient-check-in-phone.png" width="21%" alt="A patient's phone check-in page: visit details, two checklist items, and an I'm here button">
</p>

_Left: the AI assist fills in the form, and the slot finder offers times. Right: a patient checks in from their phone._

<p>
  <img src="docs/images/billing-drawer.png" width="76%" alt="The check-in drawer for Ana Diaz after a $50.00 cash payment: a $250.00 total, a $60.00 insurance estimate capped by her plan's annual maximum, a $190.00 patient share, $50.00 paid, Balance due $140.00, the Record payment form, and in the checklist below, Copay collected ticked with $140.00 still due beside it. Behind it, the office manager's Today's billing totals and the payment toast">
  <img src="docs/images/patient-bill-phone.png" width="21%" alt="The patient's Your visits page on a phone: Ana's cleaning with her bill, $190.00 share, $50.00 paid, balance due $140.00, pay at the front desk">
</p>

_Left: checkout billing in the drawer, with what's still due beside Copay collected and the office manager's day totals behind it. Right: the patient sees the same bill, read only. Fees, plans and payments are made up._

<p>
  <img src="docs/images/move-drawer.png" width="76%" alt="Lena Ortiz's check-in drawer with Move to… open right under the alert that she overlaps Jon Kim in Chair 2: three times with her own provider in Chair 2 come first, with 11:30 AM to 12:15 PM picked, then 11:45 AM in Chair 3 with Dr. Lindqvist and 12:00 PM in Chair 1 with Dr. Okafor, and Move visit and Keep time buttons. Behind it, the schedule's red double-booking banner">
  <img src="docs/images/patient-moved-phone.png" width="21%" alt="Lena's Your visits page on a phone after the move: her checkup is now 11:30 AM to 12:15 PM, still confirmed, with a Check in button">
</p>

_Left: Move to… sits under the double-booking it fixes and offers the patient's own provider first, naming any other. Right: the patient's page shows the new time without a reload._

| Patient flow                                                                                                 | Dark mode                                                |
| ------------------------------------------------------------------------------------------------------------ | -------------------------------------------------------- |
| ![The patient flow board: Expected, Arrived, In chair and Checked out columns](docs/images/patient-flow.png) | ![The schedule in dark mode](docs/images/board-dark.png) |

## Decisions

- **TanStack Query, not Redux.** Nearly all of the state is server data, so it lives in
  the query cache. UI state, such as which drawer is open, holds only ids.
- **No UI library.** The dialog, tabs and toast are hand-built and tested, to show the
  accessibility work. In production I'd use headless primitives (Radix or React Aria).
- **No router package.** There are only a few pages, so a small path switch
  (`src/lib/route.ts`) is enough.
- **No memoization yet.** I measured first: the board renders in about 60 ms and
  nothing re-renders in a loop, so `memo` would add code without a gain. See
  [Performance](docs/PERFORMANCE.md).
- **The AI only fills the form.** Picking a time is deterministic code
  (`findOpenSlots`), and a person always books. See [AI booking assist](docs/AI-ASSIST.md).
- **Wall-clock times, no `Date`.** Times are the practice's local strings, so results
  don't change with the viewer's timezone, and the demo clock is fixed for repeatable
  demos.

## What's real and what's mocked

- **Real:** the React app, the data layer, the workflow and permission rules, the
  tests, and two server routes. The AI route calls Claude with the key in a server
  environment variable. The patient sign-in route limits tries per IP. The
  [C# API](#the-c-api) is a real server for the staff board and the patient pages
  (accounts, sessions, visits), and the C# demo uses it.
- **Mocked (in the main demo):** the API is an in-browser mock stored in
  `localStorage`, shared between tabs, with fake latency and switchable failures.
  Staff sign-in is "pick a user". Patient accounts, passwords and sessions model a
  real server's rules but run in the browser, so **they are not security** (the C#
  demo runs them on the API instead). Role
  permissions only hide buttons there; the C# API enforces them on every request.
  Fees and insurance plans are made up, and payments are pretend: nothing is charged
  and no claim is sent.

The details, and what a real system would do instead, are in
[What is mocked](docs/WHAT-IS-MOCKED.md).

## Quality

- **752 unit and component tests** (Vitest and React Testing Library). The logic was
  built test-first, each feature as a failing-tests commit followed by the code.
- **319 API tests** (xUnit, on SQLite and PostgreSQL) and **31 deploy-script tests**
  (Pester); see [the C# API](#the-c-api).
- **End-to-end tests** (Playwright): booking, check-in, the double-booking banner, the
  AI assist with its route faked (so CI never calls Claude), live updates between tabs,
  moving a visit out of a double-booking, recording a payment at checkout, and the
  patient pages.
- **Accessibility:** axe (WCAG 2.2 AA rules) on every screen, at desktop and phone width.
  Lighthouse gives Accessibility, Best Practices and SEO 100 on every screen tested, on
  phone and desktop; Performance is 96–100 (scores in [Performance](docs/PERFORMANCE.md#lighthouse)).
  CI holds the first three at 100 on 25 pages and board states, light and dark.
- **CI** runs typecheck, lint, format check, unit tests, build, e2e and Lighthouse on
  every push, the API tests on SQLite and PostgreSQL, the deploy-script tests, and the
  51-case AI eval on pull requests that change the prompt.

## What I'd do next

- Protect the AI endpoint per signed-in user, not just per IP.
- Push changes from a real server over WebSocket or SSE, instead of syncing between tabs.
- Billing past checkout: claims and ERA/EOB posting, a payment processor, statements,
  payment plans and a running patient ledger.

More in [docs/NEXT.md](docs/NEXT.md).

## Run it

Requires Node 24 (see `.nvmrc`).

    npm install
    npm run dev

    npm run check   # typecheck, lint, format check, unit tests
    npm run build
    npm run e2e     # Playwright: user flows and axe accessibility checks
    npm run lighthouse  # after build: Lighthouse must give 100 (needs Chrome)

The first e2e run needs a browser: `npx playwright install chromium`. The AI assist
needs `ANTHROPIC_API_KEY` in `.env.local` (see `.env.example`). Without it, the panel
says so and the form still works.

Code map: [Where things are](docs/ARCHITECTURE.md#where-things-are).
