# <Feature name>

Status: draft | approved by <name> on <date> | shipped in #<PR>

## Why

One or two sentences: the problem, and who has it.

## What changes

What the user (front desk, provider, office manager, patient, or whoever runs the
deploy) can do afterwards that they can't now. Out of scope: what this deliberately
doesn't do.

## Acceptance criteria

Each one is checkable and gets at least one test. Name the test beside it once it
exists.

1. Given …, when …, then …. _Test: `path/to/file.test.ts` › "name"_
2. …

## Edge cases

Go through the list in [CLAUDE.md](../../CLAUDE.md#edge-cases-to-put-in-every-spec)
and write down each one that applies, with what should happen. Write "n/a" for the
ones that don't, so it's clear they were thought about.

- Two people at once:
- SQLite vs PostgreSQL:
- Roles and practices:
- Demo vs Cognito, reset on/off:
- Empty / first-run:
- PowerShell 5.1:

## Checks to run

Which rows of the checks table in CLAUDE.md apply.
