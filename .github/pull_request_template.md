## What and why

<!-- One or two sentences. -->

Spec: <!-- docs/specs/<name>.md, or for a bug fix: the repro, and "this no longer happens" -->

## Tests first

- [ ] Failing tests committed on their own, before the code: <!-- commit hash -->
- [ ] They failed for the expected reason (not a typo or a missing import)
- [ ] Every acceptance criterion in the spec has a test, named in the spec
- [ ] No test was changed to make it pass (or the PR says why the test was wrong)

## Checks

<!-- Paste the summary lines for each area touched. See the checks table in CLAUDE.md. -->

```
npm run check:
dotnet test:
Invoke-Pester backend/deploy/tests:
```

Not run, and why: <!-- e.g. "e2e: no UI change" -->

## Docs

- [ ] NOTE.md test counts and docs/FEATURES.md updated, or not affected
