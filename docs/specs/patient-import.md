# Import patients from an old system's export

Status: approved by Dayshawn Terry on 2026-12-12

## Why

A practice moving to the board already has its patients in another system, and the
only way out is usually a CSV export: odd column names, mixed date formats, missing
birthdays, the same person twice. Today a patient can only come from the seed or sign
themselves up, so an office manager would have to retype the list.

This is an assumption until someone who works a front desk confirms it. Ask them:
what did your last export look like, and what went wrong when it was loaded?

## What changes

On the C# API, the office manager gets **Import patients** in the account menu. It
opens in place of the schedule, with the header (and so the practice) still showing:

1. **Choose a file.** A CSV, up to 500 patients. A **Try a messy sample** button loads
   a made-up one.
2. **Match the columns.** Each field below gets a column from the file. Common names
   ("Pt_LName", "Birthdate", "Home Ph") are matched from a list in code, and the
   person can change any of them. They also say how the file writes dates: month first
   (the default) or day first. Columns that won't be imported are listed by name.
3. **Review.** Nothing is saved yet. Every row is in one of five groups:
   - **Ready**: will be added.
   - **Ready, no date of birth**: will be added as "DOB not on file".
   - **Already imported**: nothing to do.
   - **Might be a duplicate**: pick _Same person_, _Different person_ or _Skip_.
   - **Needs fixing**: correct the value here, or skip the row.

   A row someone has decided on shows as Ready, **Linked** (same person) or
   **Skipped**.

4. **Import.** The button names the number and the practice ("Import 212 patients into
   Maple Street Dental"), and works once no row is left undecided. All the rows are
   saved, or none are. The result says how many were added, matched and skipped.

| Field               | Required | Rule                                                    |
| ------------------- | -------- | ------------------------------------------------------- |
| Old system's ID     | yes      | 1 to 64 characters, trimmed                             |
| First and last name | yes      | 1 to 50 characters each; or one "Last, First" column    |
| Phone               | yes      | The sign-up rule: 7 or more digits, up to 30 characters |
| Date of birth       | no       | Blank is allowed; if present, the sign-up rule          |

**Where the work happens.** The browser reads the file and matches columns
(`src/lib/`, pure functions). The server judges the rows: format, duplicates and
permission, with the same code for the review and the import, so they can't disagree.

- `POST /api/practices/{practiceId}/patient-import/preview` saves nothing.
- `POST /api/practices/{practiceId}/patient-import` takes the same rows plus the
  person's decisions, checks everything again, and saves.

**What's stored.** One new table, `PatientImportId`: practice and old ID (together the
key) → patient. It's what makes a second run safe. It's a table and not a column on
`Patient` because one person can have two records, so two old IDs, in the old system.

Out of scope, each its own change:

- **Visits, insurance and balances.** The review lists those columns as not imported.
  Visits need provider matching; a plan name without its terms would be billed as
  self-pay, which looks right and is wrong.
- **Updating a patient already on the board.** The import only adds and links.
- **Claude suggesting column matches.** First measure how often the list in code
  misses. If it's often, add it with an eval that has to beat the list.
- **Undoing an import.** The review step is the protection for now.
- **The main demo.** It runs on the browser mock, which would need every rule written
  a second time. The menu item isn't shown there.
- **Linking a sign-up to an imported patient.** Someone imported who later signs up
  online still becomes a second patient.

## Acceptance criteria

Reading the file (`src/lib/`):

1. Given a CSV with quoted commas, doubled quotes, line breaks inside quotes, Windows
   or Unix line endings, a byte-order mark, or blank lines, when it's read, then each
   value lands in its own column and blank lines are ignored.
2. Given a file saved by Excel in Windows-1252, when it's read, then "José" is "José",
   not "Jos�".
3. Given a file that is empty, has only a header, repeats a column name, or has more
   than 500 rows, when it's chosen, then a message says which, and nothing is sent. A
   row with too many or too few values is "Needs fixing", with its line number.
4. Given common header names in any case and punctuation, when the file is read, then
   they're matched. An unknown header is left unmatched, never guessed, and two fields
   can't use the same column.

Judging the rows (C#):

5. Given the chosen date order, `3/4/1988`, `03-04-1988`, `1988-03-04` and
   `Mar 4, 1988` are read. `1988-03-04` is always year first. The review shows each
   date with the month as a word, so a wrong order is visible.
6. Given a two-digit year, when only one century gives an allowed date, then it's used
   (`88` → 1988). When both do (`24` → 1924 or 2024), the row needs fixing.
7. Given an impossible date, a future one, one over 120 years ago, or a bare number
   such as Excel's `32205`, then the row needs fixing. It's never saved as blank.
8. Given a missing ID, name or phone, or one that breaks its rule, then the row needs
   fixing, and the message names the field.
9. Given a row and a patient of the same practice, or an earlier row in the file, it
   "might be a duplicate" when either:
   - the last name and date of birth match (catches "Bob" and "Robert"; twins are
     caught too, which is why a person decides), or
   - the full name matches and at least one has no date of birth.

   Case, accents, spaces and punctuation don't count. The same full name with two
   different dates of birth is two people.

10. Given the same old ID twice in one file, when the rows are identical, then the
    second is ignored; when they differ, the second needs fixing.

Saving (C#):

11. Given a preview request, when it returns, then no row in any table has changed.
12. Given a reviewed file, when it's imported, then the new patients are in that
    practice's schedule response and can be booked, with no prior balance.
13. Given _Same person_, when imported, then the old ID is linked to the existing
    patient and none of that patient's details change. _Different person_ adds a
    new patient.
14. Given a file that was imported already, when it's imported again, then nothing is
    added and its rows read "Already imported", including rows linked with
    _Same person_. Skipped rows come up for review again.
15. Given any row that needs fixing or has no decision, when the import is sent
    anyway, then it's refused with a 409 carrying a fresh review, and nothing is saved.
16. Given front desk or a provider, both endpoints answer 403 and the menu item isn't
    shown. Over 500 rows is a 400.
17. Given an import that fails, when the server logs it, then the log has counts and
    the kind of error, never a name, phone, date of birth or old ID.
18. Given Demo sign-in, a phone outside the fictional range (`555-01xx`, with or
    without an area code) needs fixing, with "This demo only takes made-up patients."
    Everyone shares that server, so a real export must not load into it.

The screen:

19. Given the sample file, when the office manager goes through the steps, then each
    group's count is right, and fixing a value or making a decision moves that row to
    its new group.
20. Given a row moves or a step changes, then keyboard focus goes somewhere sensible
    and the new counts are announced. Groups are told apart by words, not only colour.
    Each step passes axe, light and dark, at phone and desktop width.
21. Given the main demo (no `VITE_API_URL`), then there's no Import patients item.

## Edge cases

- **Two people at once**: the check and the save run in the existing `Serializable`
  helper. If two people import the same file together, each patient is added once; the
  second person gets "0 added" or a 409 with a fresh review. A patient added between
  the review and the import can turn a Ready row into a possible duplicate: that's
  also a 409, not a silent second copy. Sign-up doesn't use that helper, so a sign-up
  in the same instant can still slip past the duplicate check.
- **SQLite vs PostgreSQL**: one migration per database for the new table. The key is
  compared exactly, including case, on both. Names are compared in C#, not SQL,
  because the two databases fold case and accents differently. Dates of birth stay
  date only. CI runs the tests on both.
- **Roles and practices**: a new `ImportPatients` permission, office manager only, in
  both permission tables. Duplicates are only looked for in the practice being
  imported into, and the review never shows another practice's patients. The same old
  ID in two practices is two patients. Switching practice part-way clears the import.
- **Demo vs Cognito, reset on/off**: works with both sign-ins; criterion 18 applies
  only to Demo. Reset demo data removes imported patients and their old IDs (the new
  table is cleared before `Patients`). With reset off there's no way to remove an
  import.
- **Empty / first-run**: importing into a practice with no patients works. A file
  whose rows are all already imported or skipped says there's nothing to import.
  An upgraded database starts with an empty table.
- **PowerShell 5.1**: n/a, the deploy scripts don't change. `Export-Csv` files from
  5.1 are covered by criteria 1 and 2.

Also known: the patient picker in New appointment is one long list, so 500 more
patients make it slow to use ([NEXT.md](../NEXT.md) has a picker you can type into),
and the AI booking assist only knows the seed patients, so it won't find imported ones.

## Questions settled at approval (each as proposed)

1. **C# API only?** Proposed: yes. The cost is that the main live demo won't have it.
2. **Is a phone number required?** Proposed: yes, like sign-up. Real exports often
   have gaps, so this could mean a lot of skipped rows. Ask in the interviews.
3. **Is 500 rows enough?** Proposed: yes, for a first version. A real practice has
   thousands, which needs batches and a progress view.

## Checks to run

- `npm run check`
- `npm run e2e`. The e2e site is built on the mock, so this needs a second build with
  `VITE_API_URL` set and the API's answers faked.
- `cd backend; dotnet build -warnaserror; dotnet test`
- Not `eval:ci` (no prompt change) or Pester (no deploy change).
- Update NOTE.md's test counts and docs/FEATURES.md.
