# Patient sign-in and records on the server

Status: approved by Dayshawn Terry on 2026-12-01 | shipped in #37

## Why

The patient portal checks passwords, issues sessions and decides whose visits to show
in the browser (`src/api/patientPortal.ts`), and keeps accounts, password hashes,
sessions, reset tokens and rate-limit counts in `localStorage`. Anyone can edit those,
so on the C# demo (`front-desk-board-csharp`, where the staff board already talks to
the C# API) a visitor can make themselves any patient. Before any real patient used
it, the server, not the browser, has to decide who a patient is and what they see.

## What changes

**Patients sign in to the C# API.** When `VITE_API_URL` is set, every patient page
(sign up, sign in, sign out, Your visits, book, check in, forgot / reset password,
change password, demo inbox) calls new `/api/patient/...` endpoints. The API holds the
accounts, sessions, reset links and rate-limit counts in its database, next to the
patients and visits it already has, so a patient's booking or check-in shows on the
staff board straight away (today, on the C# demo, it lands only in that browser's
mock).

Decisions (from the questions asked before this spec):

- **Accounts are the API's own**, not Cognito: a `PatientAccounts` table with ASP.NET
  Core's `PasswordHasher` (salted PBKDF2, the library's default iteration count).
  Works the same on SQLite (Azure demo, laptop) and PostgreSQL (AWS). Staff sign-in
  (`Auth:Mode` Demo / Cognito) doesn't change.
- **Sessions are opaque bearer tokens.** 32 random bytes, sent as
  `Authorization: Bearer fdp_<token>`. The API stores only the token's SHA-256 hash,
  with when it was made and last used. A session ends after 8 hours unused or 7 days
  after sign-in, whichever is first, on sign-out, or when the password changes. The
  browser keeps the token in `sessionStorage`, as now (the demo site and the API are
  on different sites, so a cookie would be third-party and blocked; the CSP from #33 is
  the guard against script reading it).
- **Reset emails go to a demo outbox** table. `GET /api/patient/demo-inbox` reads it
  only when `Auth:Mode` is Demo (which #35 already allows only with
  `Demo:AllowSignIn=true`); otherwise it's a 404 and the link is written nowhere a
  visitor can read. _This ties the inbox to Demo sign-in instead of the separate
  `Demo:Outbox` setting first suggested: one fewer setting, and nothing to add on Azure
  before merging. Say if you'd rather have the separate setting._ A real email sender
  is out of scope (docs/NEXT.md).
- **The in-browser mock stays** for `VITE_API_URL` unset (the main Vercel demo, unit
  tests, the existing e2e run), synthetic data only, and docs/WHAT-IS-MOCKED.md keeps
  saying it is a model, not security. With `VITE_API_URL` set, no patient call touches
  the mock or `localStorage`.

**Endpoints** (all JSON; errors are problem details with the same messages the mock
uses today, so the pages don't change):

| Method and path                                       | Sign-in         | Does                                                                      |
| ----------------------------------------------------- | --------------- | ------------------------------------------------------------------------- |
| `POST /api/patient/sign-up`                           | none            | New patient in the chosen practice + account; returns `{ token }`         |
| `POST /api/patient/sign-in`                           | none            | Email + password; returns `{ token }`                                     |
| `POST /api/patient/sign-out`                          | patient         | Ends this session; 204 (also 204 if it had already ended)                 |
| `GET /api/patient/me?date=`                           | patient         | `MyAccount`: own details, own practice, own visits that day, with bills   |
| `GET /api/patient/visits/{id}`                        | patient         | One own visit (the check-in link); someone else's or unknown: 404         |
| `GET /api/patient/practices`                          | none            | Practice ids and names, for the sign-up and booking pickers               |
| `GET /api/patient/practices/{id}/open-times?minutes=` | none            | Start and end times only, today, from now on (30 or 60 minutes)           |
| `POST /api/patient/visits`                            | patient         | Book at own practice; server picks chair and end time                     |
| `POST /api/patient/visits/{id}/check-in`              | patient         | Own checklist boxes and/or "I'm here"                                     |
| `POST /api/patient/forgot-password`                   | none            | Always 204; sends a link if the email has an account and isn't over limit |
| `POST /api/patient/reset-password`                    | reset link      | New password; link works once, 30 minutes; ends every session             |
| `POST /api/patient/change-password`                   | patient         | Needs the current password; ends every other session                      |
| `GET /api/patient/demo-inbox`                         | none, Demo only | The outbox, newest first                                                  |

The open-time finder (`src/lib/slots.ts` + `patientTimes`) is ported to C#
(`Domain/OpenTimes.cs`) with the same cases as its Vitest tests, because the server
must re-check a booked time itself.

**Rate limits, on the server.** The per-email / per-patient counts move to a
`LimitTries` table (key, time), with the key stored as a SHA-256 hash so unknown
emails typed at the form aren't kept in clear:

- 5 wrong passwords per email per 15 minutes on sign-in (counted for unknown emails
  too, so a lock reveals nothing); a success clears it.
- 3 reset emails per address per 15 minutes; over it, still 204, nothing sent.
- 5 wrong current passwords per patient per 15 minutes on change password.
- Per IP: 20 tries per 15 minutes across sign-in, sign-up and forgot password,
  keyed on the client IP: a C# port of `server/signInGate.ts` (in memory, per
  instance: the Azure demo runs one instance; a shared store is a follow-up for more),
  on the real clock below. 429 with `Retry-After` and the same message as
  `server/signInGate.ts`. Signed-in requests don't count.

Locked means as today: nothing is checked while locked, tries while locked aren't
counted, and the 429 says how many minutes are left.

These timers (sessions, reset links, limits) use the real clock, not `Demo:Now`. The
demo's fixed clock would otherwise never let a lock or a session expire. `Demo:Now`
still decides "today" and "from now on" for booking and open times.

**Beside staff sign-in.** A new `PatientSession` authentication scheme is always
registered, whatever `Auth:Mode` is. Patient endpoints use a policy that accepts only
that scheme and needs a `patient` claim; the staff default policy is untouched and a
patient principal never has the role and practice claims it needs, so a patient token
gets 401/403 on every staff route, and a staff header or Cognito token gets 401 on
patient routes. The handler ignores any bearer token without the `fdp_` prefix, so
Cognito JWTs aren't looked up as sessions. `Demo:AllowSignIn` keeps its meaning (staff
Demo sign-in); patient sign-in always needs a password.

**Demo patient logins.** In Demo mode the seed also creates an account for each seed
patient with the published demo password (`demo1234`, email from the name on
`example.com`, as now), hashed once per seed run. Under Cognito, no seeded patient
logins: patients sign up. In Demo mode, sign-up only accepts `@example.com` addresses
and the page says to use made-up details, because on a shared demo server every
visitor can read the inbox and the staff board.

**Demo reset** (`/api/demo/reset`, staff, `Demo:AllowReset`) also empties accounts,
sessions, reset links, outbox and limit counts, then reseeds; signed-in patients get
"Please sign in again."

**The browser.** A new `src/api/patientApi.ts` picks the mock or a new
`src/api/patientServer.ts` the way `staffApi.ts` does; the pages import from it. The
Vercel `/api/patient-sign-in` gate stays, called only on the mock path.

**Rollout.** Merging deploys the API to Azure. Before that, the Azure app must already
have `Demo__AllowSignIn=true` from #35 (as of this spec it doesn't, and the API answers
503 until you add it). Demo mode (already set) turns on the seeded logins and inbox.

_Corrected after approval:_ App Service on Linux does **not** turn on
`ASPNETCORE_FORWARDEDHEADERS_ENABLED` by itself (Microsoft's docs say to set it as an
app setting). Without it every visitor reaches the API from Azure's front end address,
so the per-IP limit would be one bucket for the whole demo: 20 sign-in tries per 15
minutes site-wide. So the Azure app needs one more setting before merging (Azure's
front end appends the visitor's address to `X-Forwarded-For`, and the API takes only
that last entry, so a visitor can't spoof it), and `backend/deploy/azure/deploy.ps1`
adds it for future runs:

```powershell
az webapp config appsettings set --name front-desk-api-d53f1b3c --resource-group front-desk-board --settings ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
```

The SQLite file at `/tmp` starts from the seed on each deploy, so sign-ups and
sessions on the C# demo are wiped by every merge, as visits are today. The
`front-desk-board-csharp` Vercel project rebuilds from the same commit and switches its
patient pages to the API; the main Vercel demo (no `VITE_API_URL`) is unchanged. For
AWS, `backend/deploy/deploy.ps1` adds `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` so the
per-IP limit sees the visitor behind the load balancer, not the load balancer; it
takes effect the next time you run it.

**Out of scope:** sending real email; MFA; patient accounts in Cognito; HttpOnly
cookies; a shared store (Redis) for the per-IP count; moving the AI route; changing
what staff can see; a signed, expiring check-in link (docs/NEXT.md).

## Acceptance criteria

Server (`backend/tests/FrontDesk.Api.Tests/Api/`, files `PatientAuthTests.cs`,
`PatientPortalTests.cs`, `PatientLimitTests.cs`; domain in `Domain/OpenTimesTests.cs`):

1. Given a new email, when a patient signs up at a practice, then a patient appears in
   that practice's staff schedule patient list, the response has a token, and
   `/me` with it returns their details and practice. _Test: `PatientAuthTests` › "Sign_up_creates_the_patient_in_their_practice_and_signs_them_in"_
2. Given a taken email (any case), when someone signs up with it, then 409 "An account
   with that email already exists. Sign in instead." Two sign-ups racing for one
   email: one 200, one 409, one account. _Test: `PatientAuthTests` › "A_taken_email_in_any_case_is_409", "Two_sign_ups_racing_for_one_email_make_one_account"_
3. Given sign-up with bad fields (unknown practice, name blank or over 50, phone under
   7 digits, bad email, password under 8 or over 128), then 400 with the mock's
   message. In Demo mode, a non-`example.com` email is 400. _Test: `PatientAuthTests` › "Bad_sign_up_details_are_400_with_the_mocks_message"_
4. Given the demo login `owen.hart@example.com` / `demo1234` in Demo mode, when they
   sign in, then a token comes back; under Cognito, the same login is refused. _Test: `PatientAuthTests` › "A_demo_patient_signs_in_with_the_published_password"; `PatientCognitoTests` › "The_seeded_demo_logins_dont_exist"_
5. Given a wrong password or an unknown email, then 401 with the same message
   "That email and password don't match." _Test: `PatientAuthTests` › "A_wrong_password_and_an_unknown_email_get_the_same_answer"_
6. Given 5 wrong passwords for an email in 15 minutes, then the 6th try (even with the
   right password) is 429 with the minutes left; after 15 minutes (fake clock) the
   right password works; a success clears the count; tries for unknown emails lock the
   same way. _Test: `PatientLimitTests` › "Five_wrong_passwords_lock_the_email_even_for_the_right_one", "The_lock_lifts_15_minutes_after_the_oldest_try", "A_good_sign_in_clears_the_count", "Unknown_emails_lock_the_same_way"_
7. Given 20 sign-in, sign-up or forgot-password requests from one IP in 15 minutes,
   then the 21st is 429 with `Retry-After`; another IP is unaffected. _Test: `PatientLimitTests` › "Twenty_tries_from_one_address_and_the_next_is_429"_
8. Given a token, when the patient signs out, then the token gets 401 and signing out
   again is 204. _Test: `PatientAuthTests` › "Signing_out_ends_the_session_and_doing_it_again_is_fine"_
9. Given a session unused for 8 hours, or 7 days old, then it gets 401 "Please sign in
   again." (real-clock fake, while `Demo:Now` stays fixed). _Test: `PatientAuthTests` › "A_session_unused_for_8_hours_ends", "A_session_ends_7_days_after_sign_in_however_much_it_is_used"_
10. Given no token, a malformed one, an unknown one, a staff `X-Demo-User` header or a
    token without the `fdp_` prefix, then every patient endpoint but the public ones is 401. _Test: `PatientAuthTests` › "Patient_routes_need_a_live_patient_session", "A_staff_demo_header_is_not_a_patient_session"_
11. Given a patient token, when it calls a staff route (`/api/practices`, a schedule,
    a payment), then 401 or 403, never data. _Test: `PatientPortalTests` › "A_patient_session_opens_no_staff_route"; `PatientCognitoTests` › "A_patient_session_is_not_a_staff_token"_
12. Given patient A's token and patient B's visit id (same or other practice), when A
    gets or checks in that visit, then 404 "Visit not found.", the same as an unknown
    id; B's visit is unchanged. _Test: `PatientPortalTests` › "Another_patients_visit_is_not_found_like_one_that_doesnt_exist"_
13. Given `/me`, then only the patient's own visits that day come back, with bills for
    completed ones, and no other patient's data anywhere in the response. _Test: `PatientPortalTests` › "Me_has_only_the_patients_own_details_and_visits"_
14. Given a booking at another practice, then 403 "You can only book at your own dental
    office."; a filling or crown, 400; a time that isn't open (or was just taken), 409
    "That time was just taken. Pick another time."; two patients racing for the last
    chair at a time: one booked, one 409. _Test: `PatientPortalTests` › "Booking_at_another_office_is_403", "Fillings_and_crowns_are_booked_by_the_desk", "A_time_that_isnt_open_is_409", "Two_patients_racing_for_the_last_chair_one_gets_it"_
15. Given open times for a practice, then only start and end times come back, the same
    times `patientTimes` gives for the same day (shared cases). _Test: `PatientPortalTests` › "Open_times_match_the_apps_finder_and_carry_only_times"_
16. Given check-in "I'm here" on a scheduled or confirmed visit, then it's `arrived` and
    its `version` goes up (so a desk saving an older copy gets 409); on any other
    status, 409. Ticking boxes changes only the two patient boxes. _Test: `PatientPortalTests` › "Im_here_marks_the_visit_arrived_and_raises_its_version", "Im_here_on_a_visit_that_has_already_arrived_is_409", "Ticking_boxes_changes_only_the_patients_two_boxes"_
17. Given forgot password for an email with an account, then one email in the outbox
    with a link; for an unknown email, 204 and no email; the 4th in 15 minutes, 204 and
    no email. A newer link replaces the older one. _Test: `PatientAuthTests` › "Forgot_password_emails_a_link_to_an_account", "Forgot_password_for_an_unknown_email_answers_the_same_and_sends_nothing", "A_newer_reset_link_replaces_the_older_one"; `PatientLimitTests` › "Three_reset_emails_per_address_then_nothing_is_sent"_
18. Given a reset link, when it's used with a new password, then the password changes,
    every session of that patient ends, and the link refuses a second use; an expired
    (31 minutes, fake clock) or unknown link is 400 with the mock's message. _Test: `PatientAuthTests` › "A_reset_link_sets_the_password_and_signs_out_everywhere", "A_reset_link_works_once", "A_reset_link_expires_after_30_minutes", "An_unknown_reset_link_is_refused"_
19. Given change password with the right current password, then it changes, this
    session stays, the others end; a wrong current password is 400, and the 6th wrong
    one in 15 minutes is 429; same-as-current or under 8 is 400. _Test: `PatientAuthTests` › "Changing_the_password_keeps_this_session_and_ends_the_others", "A_refused_change_is_400_and_changes_nothing"; `PatientLimitTests` › "Five_wrong_current_passwords_lock_change_password"_
20. Given `Auth:Mode=Cognito`, then `/api/patient/demo-inbox` is 404; in Demo mode it
    lists the outbox, newest first. _Test: `PatientCognitoTests` › "There_is_no_demo_inbox"; `PatientPortalTests` › "The_demo_inbox_lists_newest_first"_
21. Given staff demo reset, then sign-ups, sessions, links, outbox and counts are gone
    and the seed logins work again. _Test: `PatientAuthTests` › "Demo_reset_drops_sign_ups_sessions_and_mail_and_brings_back_the_seed_logins"_
22. The stored rows hold no password, token or reset link in clear: account rows have a
    `PasswordHasher` hash, session and reset rows a SHA-256 hash, limit keys a hash. _Test: `PatientAuthTests` › "No_password_token_link_or_email_key_is_stored_in_clear"_
23. Both migrations (SQLite and PostgreSQL) create the new tables; the existing
    migration tests (model matches migrations) pass for both. _Test: `MigrationTests` (all, unchanged)_

Browser (`src/api/patientServer.test.ts`, `src/api/patientApi.test.ts`):

24. Given `VITE_API_URL` set, the patient functions call the API with
    `Authorization: Bearer <token>`, map problem details to `ApiError` with the API's
    message and status, and map "can't reach" to the same message as the staff client;
    nothing is read from or written to the mock's `localStorage` db. _Test: `patientServer.test.ts` (all), `patientApi.test.ts` › "uses the C# API with VITE_API_URL"_
25. Given `VITE_API_URL` unset, the patient functions are the mock's, and the existing
    patient unit tests and e2e tests pass unchanged. _Test: `patientApi.test.ts` › "uses the in-browser mock without VITE_API_URL", "asks the Vercel sign-in gate only on the mock path"; the existing patient tests and e2e_

Deploy (`backend/deploy/tests/Deploy.Tests.ps1`):

26. Given `deploy.ps1`, then the container environment has
    `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`. _Test: `Deploy.Tests.ps1` › "trusts the load balancer's X-Forwarded-For"_

## Edge cases

- **Two people at once:** sign-up races on one email are settled by a unique index on
  the normalized email (the loser's `DbUpdateException` becomes 409). Booking runs in
  the existing `Serializable` helper, so a serialization failure on PostgreSQL or a
  busy SQLite writer becomes 409 "That time was just taken". A reset link is spent with
  a conditional delete, so two tabs using one link: one works, one 400. Check-in "I'm
  here" bumps `Version`, so a desk saving an older copy gets the usual 409 with the
  current visit; ticks merge box by box and don't. Limit counting: two wrong passwords
  in flight at once can both be checked at 4, so the limit can be passed by the number
  of requests in flight at the same moment, never more; the per-IP limit bounds that.
  Session "last used" is written at most once a minute, so parallel requests don't
  fight over it.
- **SQLite vs PostgreSQL:** new timestamps (session, reset, limit) are Unix
  milliseconds in a `bigint`, which avoids SQLite's lack of `DateTimeOffset`
  comparison and Npgsql's UTC-`Kind` rule. Email uniqueness uses a stored lower-cased
  column, not a collation, so it's the same on both. One migration per provider, made
  with the existing design-time factories; migration tests cover both.
- **Roles and practices:** patients have no staff role; patient tokens never pass the
  staff policy. Every patient query filters by the patient id from the session and
  the practice from their patient row, never from the request. Sign-ups show on the
  staff board only for their own practice, under the existing staff practice rules.
- **Demo vs Cognito, reset on/off:** patient sign-in works in both modes. Demo: seeded
  logins and demo inbox on; Cognito: neither. `Demo:AllowSignIn` off with Demo mode
  still refuses to start (unchanged). `Demo:AllowReset` off: reset is 404 as now and
  patient data stays.
- **Empty / first-run:** an empty database gets the seed (and in Demo mode, the seed
  logins) on start. A patient with no visits that day gets `visits: []`. No open times
  (closed, all taken, past closing): `times: []`. An empty outbox: `[]`. A session for
  a patient deleted by a reset: 401. A lookup of a missing account still spends the
  time of one hash, so timing doesn't show which emails exist.
- **PowerShell 5.1:** one new entry in `deploy.ps1`'s `$environment` array, a fixed
  string, so nothing is compared or piped; the Pester test reads it back through the
  fake AWS CLI like the existing `Demo__AllowSignIn` test.

## Checks to run

`npm run check`, `npm run e2e`, `cd backend; dotnet build -warnaserror; dotnet test`,
`Invoke-Pester backend/deploy/tests`. `npm run eval:ci` doesn't apply (no prompt
change). No deploy script is run here; the Azure rollout is the merge itself.
