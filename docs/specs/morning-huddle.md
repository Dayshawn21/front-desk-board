# Morning huddle and visit confirmation

Status: shipped in #41. Written afterwards, on 2026-12-08: the code and tests came
before this spec, so it records what was built rather than being approved ahead of it.

## Why

A dental front desk starts the day with a quick huddle: how many patients are
coming, who still needs a confirmation call, which chairs have time to fill, and who
owes money. The board had none of that in one place, and a card didn't say whether its
visit was confirmed except through the status word, with no quick way to confirm one.

## What changes

- A "Morning huddle" strip at the top of the schedule view (not Patient flow) with
  four figures:
  - **Patients today**: each patient counted once, however many visits; cancelled
    visits left out.
  - **Not confirmed**: visits still `scheduled`, with "to call", or "all set" at 0.
  - **Open slots**: free stretches of 30 minutes or more in each chair, from now
    (rounded up to the 15-minute grid) until close, with the total free time.
  - **Balance due**: patients coming today who owe money, with the total owed. What
    they owe is their balance from earlier visits (`priorBalanceCents`) plus anything
    unpaid on today's checked-out visits.
- Every expected card shows its confirmation: "Not confirmed" with an open circle, or
  "Confirmed" with a tick, and the same words in the card's accessible name.
  Confirmation comes from the visit's status (`scheduled` is not confirmed); there's
  no new field.
- Front desk and the office manager get a **Confirm** button on unconfirmed cards of
  45 minutes or more. It's the same status change as the drawer's Mark confirmed,
  with a toast and Undo. Shorter cards have no room for it below the name, date of
  birth and visit type, so those visits are confirmed from their drawer.
- Patients carry `priorBalanceCents`, in the browser mock and the C# API. The seed
  gives four patients a balance, and a migration fills those in on a database that
  already exists. A patient who signs up starts at 0.

Out of scope: paying down an earlier balance (see [NEXT.md](../NEXT.md)), a log of
confirmation calls, confirming from the huddle strip itself, and listing names
under each figure.

## Acceptance criteria

1. Patients today counts each patient once, even with two visits, and leaves out
   cancelled visits. _Test: `src/lib/huddle.test.ts` › "counts each patient once, even
   with two visits", "leaves out cancelled visits"_
2. Not confirmed lists the `scheduled` visits, earliest first. _Test:
   `src/lib/huddle.test.ts` › "lists scheduled visits, earliest first"_
3. Open slots finds the free stretches in each chair, in chair order: 30 minutes or
   more, starting from now rounded up to 15 minutes, none after close. Double-booked
   visits merge into one busy stretch. _Test: `src/lib/huddle.test.ts` › `openGaps`
   tests_
4. Only a cancelled visit frees its chair; a no-show keeps it, as in booking. Every
   opening the huddle counts is one booking offers. _Test: `src/lib/huddle.test.ts` ›
   "treats cancelled time as free", "keeps a no-show in its chair, as booking does",
   "only shows openings that booking offers"_
5. Balance due lists patients coming today who owe from earlier visits, adds what's
   unpaid from today's checked-out visits, and leaves out patients who aren't coming.
   _Test: `src/lib/huddle.test.ts` › "huddleSummary: balance due" tests_
6. With the seed data, the strip at the top of the schedule reads: 15 patients, 5 not
   confirmed, 6 open slots (12h 30m free), 4 with a balance ($437.50 owed). It isn't
   on Patient flow, and every role sees the same numbers. _Test: `src/huddle.test.tsx`
   › "morning huddle" tests_
7. A card's accessible name includes its confirmation after the patient's name, e.g.
   "Owen Hart, Not confirmed, DOB 01/30/1969 (57), Filling, 11:15 AM to 12:00 PM".
   _Test: `src/huddle.test.tsx` › "names the visit's confirmation in the card's
   label"_
8. Confirm (named "Confirm {patient}, {start time}") confirms the visit, updates the
   strip and announces it with a toast that offers Undo. _Test: `src/huddle.test.tsx`
   › "confirms the visit, updates the huddle and says so", "can be undone from the
   toast"_
9. Keyboard focus moves to the card when its Confirm button goes away. _Test:
   `src/huddle.test.tsx` › "keeps keyboard focus on the card when the button goes
   away"_
10. Confirm appears only on unconfirmed visits, and never for a provider. _Test:
    `src/huddle.test.tsx` › "is only on visits that are not confirmed", "isn't offered
    to a role that can't confirm"_
11. A 45-minute card gets Confirm and still shows its date of birth and visit line; a
    30-minute card gets no Confirm and keeps its date of birth readable. _Test:
    `e2e/huddle.e2e.ts` › "a card with room for its details gets a Confirm button", "a
    30-minute card keeps the patient's date of birth readable"_
12. The C# schedule returns each seed patient's prior balance; a signed-up patient
    owes nothing; an upgraded database gets the seed balances and leaves signed-up
    patients at 0. _Test: `backend/.../Api/PriorBalanceTests.cs`_
13. The schedule with the strip, the badges and the Confirm buttons passes axe (WCAG
    2.2 AA), light and dark. _Test: `e2e/a11y.e2e.ts` › "schedule board", run in the
    `chromium` and `chromium-dark` projects_

Accessibility choices behind 7–13:

- **Not colour alone** (1.4.1): each badge has an icon and words.
- **No nested buttons**: Confirm sits beside the card button, not inside it.
- **Label in name** (2.5.3): the button's name starts with "Confirm".
- **Target size** (2.5.8): the button is 24px tall.
- **The strip**: a `<dl>` in a region named by its heading. It isn't a live region,
  because the toast already announces each change.

## Edge cases

- **Two people at once**: confirming uses the existing status change, so a stale
  version gets the usual 409 and the board refetches. The huddle is worked out from
  the day it's showing, so it follows the board's live updates.
- **SQLite vs PostgreSQL**: `PriorBalanceCents` is an integer column, with one
  migration per database (`PatientPriorBalance`). The seed balances are filled in
  with SQL that only touches rows still at 0, so it never overwrites a real balance.
  CI runs the API tests on both.
- **Roles and practices**:
  - Every role sees the strip.
  - Only front desk and the office manager (`can('confirm')`) see Confirm.
  - Figures come from the practice whose day is showing.
- **Demo vs Cognito, reset on/off**: nothing in this feature depends on how staff
  sign in. The mock's storage key moved to `v8`, so a browser holding old demo data
  starts again from the seed, which has the balances.
- **Empty / first-run**:
  - With no visits, every figure is 0.
  - Not confirmed says "all set" at 0, and the open-slot and balance details are
    hidden when there's nothing.
  - After close, Open slots is 0.
- **PowerShell 5.1**: n/a, the deploy scripts don't change.

## Checks to run

- `npm run check`
- `npm run e2e`
- `cd backend; dotnet build -warnaserror; dotnet test`
