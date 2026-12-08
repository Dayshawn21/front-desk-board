# Each patient has a date of birth

Status: approved by Dayshawn Terry on 2026-12-03

## Why

A patient is only a first and last name, a phone number and insurance. A front desk
checks who someone is by name **and** date of birth, and two patients can share a
name; today there's nothing on the board to tell them apart.

## What changes

- Every patient has a date of birth (`dateOfBirth`, `"YYYY-MM-DD"`, or `null` for
  "not on file"). All seed patients get a made-up one, the same in the browser mock
  (`src/mocks/seed.ts`) and the C# seed (`backend/.../Data/Seed.cs`).
- Staff see it beside the name: in the check-in drawer, on the visit card in the
  schedule, and on the Patient flow card, as `DOB 03/14/1988 (38)`: US date, then the
  age on the practice's "today" (the demo clock), not the real clock.
- A patient signing up must give their date of birth; it's checked in the browser
  mock and on the C# server.
- A signed-in patient sees their own date of birth on their home page ("My details").

Out of scope: editing a date of birth after sign-up, staff creating patients, finding
a patient by date of birth, showing it in the booking drawer's patient list, and
sending it to the AI booking assistant (the prompt doesn't change).

## Acceptance criteria

1. Given the seed data, every seed patient has a valid `dateOfBirth`, and the mock
   and C# seeds give each patient id the same one (both checked against one table).
   _Test: `src/mocks/seed.test.ts` › "every patient has a date of birth";
   `backend/.../Api/PatientDobTests.cs` › `The_schedule_returns_each_seed_patients_date_of_birth`,
   `Every_seed_patient_has_one`_
2. `formatDob('1988-03-14', '2026-11-17')` is `DOB 03/14/1988 (38)`; the age goes up
   on the birthday itself, not the day after; a Feb 29 birthday goes up on Mar 1 in a
   non-leap year; `null` is `DOB not on file`. _Test: `src/lib/dob.test.ts`_
3. When staff open the check-in drawer for a visit, the patient's name is followed by
   their DOB and age; the drawer is still named for the patient alone. _Test:
   `src/patientDob.test.tsx` › "follows the name in the check-in drawer"_
4. A visit card on the schedule shows the DOB under the name, and it's part of the
   card's accessible name (after the status, in the order it's seen). The Patient flow
   card shows it under the name; the button that opens the drawer stays the name.
   _Test: `src/patientDob.test.tsx` › "is on the visit card in the schedule, and in its
   name", "is on the Patient flow card"_
5. Sign-up without a date of birth, with an impossible date (`2026-02-30`), a future
   date, or one over 120 years ago is refused with "Enter your date of birth.", in the
   mock and with a 400 from the C# API; a valid one is saved on the new patient. The
   field is a date input with `autocomplete="bday"`, required, and `max` of today.
   _Test: `src/patientSignUp.test.tsx`, `src/api/patientSignUp.test.ts`,
   `backend/.../Api/PatientDobTests.cs` › `A_bad_date_of_birth_is_400_with_the_mocks_message`,
   `The_edges_of_the_range_are_allowed`, `Sign_up_saves_the_date_of_birth`_
6. A signed-in patient's "Your account" shows their date of birth, from both the mock
   and `GET /api/patient/me`. _Test: `src/patientSignIn.test.tsx`,
   `src/patientSignUp.test.tsx` › "shows the date of birth on the new account",
   `backend/.../Api/PatientDobTests.cs` › `A_signed_in_patient_sees_their_own_date_of_birth`_
7. The schedule API (`GET` a practice's day) returns `dateOfBirth` on each patient,
   and `null` for one with none on file. _Test: `backend/.../Api/PatientDobTests.cs`,
   `src/patientDob.test.tsx` › "says \"not on file\" for a patient saved before dates
   of birth"_
8. The check-in drawer with a DOB still passes axe. _Test: `e2e/a11y.e2e.ts` ›
   "check-in drawer"_
9. The date of birth is a `date` column on PostgreSQL, nullable. _Test:
   `backend/.../Api/DatabaseMappingTests.cs` › `A_date_of_birth_is_a_date_on_postgres`_

## Edge cases

- Two people at once: the date of birth is set once, at sign-up or by the seed, and
  never edited, so no version or 409 is involved. Two patients with the same name are
  now told apart by DOB on the board.
- SQLite vs PostgreSQL: stored as a date only (C# `DateOnly?`: `TEXT` on SQLite,
  `date` on PostgreSQL), never a timestamp, so there's no time zone to shift it a day.
  One new migration per provider adds a nullable column; rows from before it (patients
  who already signed up) read as `null` and show "DOB not on file". The JSON is always
  `"YYYY-MM-DD"`.
- Roles and practices: front desk, provider and office manager all see it; staff only
  see patients of the practice they're viewing, as now. A patient sees only their own.
- Demo vs Cognito, reset on/off: same for both sign-ins. With `Demo:AllowReset` on, a
  reset puts the seed DOBs back; off, nothing changes. Browser data saved before this
  change has no `dateOfBirth` and reads as `null` rather than breaking.
- Empty / first-run: a fresh database gets the seed DOBs. A patient with `null` shows
  "DOB not on file", never "Invalid Date" or `NaN`.
- PowerShell 5.1: n/a, no deploy script changes.

## Checks to run

- `npm run check` (src, server unchanged but types are shared)
- `npm run e2e` (drawer, sign-up, a11y)
- `cd backend; dotnet build -warnaserror; dotnet test` (model, migrations, endpoints)
- Not `eval:ci` (the prompt doesn't change) or Pester (no deploy changes).
- Update NOTE.md's test counts and docs/FEATURES.md.
