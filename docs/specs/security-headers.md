# Security headers on the Vercel sites

Status: approved by Dayshawn Terry on 2026-12-01

## Why

Both Vercel sites (`front-desk-board` and `front-desk-board-csharp`, which share
`vercel.json`) send only Vercel's default HSTS header. Any site can show the board in
a frame (clickjacking), and nothing in the browser limits which scripts can run or
where the page can send data if a script injection bug ever appears.

## What changes

`vercel.json` gets a `headers` block that applies to every path on both sites:

| Header                       | Value                                                       |
| ---------------------------- | ----------------------------------------------------------- |
| `Content-Security-Policy`    | see below                                                   |
| `X-Frame-Options`            | `DENY` (for old browsers; the CSP's `frame-ancestors` wins) |
| `X-Content-Type-Options`     | `nosniff`                                                   |
| `Referrer-Policy`            | `strict-origin-when-cross-origin`                           |
| `Permissions-Policy`         | `camera=(), microphone=(), geolocation=(), payment=()`      |
| `Cross-Origin-Opener-Policy` | `same-origin`                                               |

The Content-Security-Policy:

```
default-src 'self';
script-src 'self' 'sha256-<hash of the theme script in index.html>';
style-src 'self';
img-src 'self' data:;
font-src 'self';
connect-src 'self' https://*.azurewebsites.net;
object-src 'none';
base-uri 'self';
form-action 'self';
frame-ancestors 'none'
```

- `script-src` allows the built bundle plus the one inline script in `index.html`
  (the theme script that stops dark mode flashing light), by its hash. Changing that
  script changes its hash, and a test makes sure the two stay in step.
- `connect-src` allows the C# API on Azure. The deployed one is
  `front-desk-api-<subscription>.azurewebsites.net`, whose name depends on the Azure
  subscription, so the policy allows any `*.azurewebsites.net` host rather than that one name.
- `style-src 'self'`: the build puts all CSS in files. If a check shows a library
  injecting `<style>` tags, this becomes `'self' 'unsafe-inline'` and the spec says so.

So the policy is exercised before it ships, `vite preview` (used by `npm run e2e`) and
the Lighthouse server (`scripts/lighthouse/serve.mjs`) send the same headers, read from
`vercel.json`. The dev server (`npm run dev`) doesn't, since React's hot reload needs
inline scripts.

Out of scope: headers on the C# API (Azure, AWS) and its Swagger page; Cognito sign-in
on Vercel (not configured on either site today; turning it on means adding
`https://cognito-idp.<region>.amazonaws.com` to `connect-src`); CSP violation reporting.

Deliberately blocked: Vercel's preview toolbar (comments), a script from `vercel.live`
that Vercel adds to preview builds. Both sites share this `vercel.json`, so allowing it
on previews would allow it on production too; the console on a preview shows the
blocked script, and that's expected. (Decided 2026-12-01.)

Seen while checking the preview, and not this change: the C# site's previews can't
load the schedule, because the Azure API's CORS list
(`backend/deploy/azure/deploy.ps1`) has only the production site, not preview
addresses. The requests do leave the page, so `connect-src` allows them.

## Acceptance criteria

1. Given any path on the site, when Vercel serves it, then the response carries the six
   headers above. _Test: `server/securityHeaders.test.ts` › "vercel.json sends the
   security headers on every path"_
2. Given the built `dist/index.html`, when its inline scripts are hashed, then every one
   is allowed by the CSP's `script-src`, and the CSP allows no `'unsafe-inline'` or
   `'unsafe-eval'` scripts. _Test: `server/securityHeaders.test.ts` › "the CSP allows the
   inline theme script by hash and nothing else inline"_
3. Given the board, the patient pages and the check-in page under the CSP, when the
   end-to-end tests and Lighthouse run, then they pass as before, with no CSP errors in
   the console. _Test: `vite.config.ts` `preview.headers` and
   `scripts/lighthouse/serve.mjs` read `vercel.json`; checked by `npm run e2e` and
   `npm run lighthouse`, and a unit test that both servers send the same headers as
   `vercel.json`._
4. Given the C# site pointed at the Azure API, when the board loads, then its calls to
   `*.azurewebsites.net` are allowed. _Test: `server/securityHeaders.test.ts` › "connect-src
   allows the Azure API"_

## Edge cases

- Two people at once: n/a (static headers).
- SQLite vs PostgreSQL: n/a.
- Roles and practices: n/a; same headers for staff and patient pages.
- Demo vs Cognito, reset on/off: Demo works on both sites. Cognito isn't set up on
  Vercel; if it is later, `connect-src` needs the Cognito host (noted above).
- Empty / first-run: the theme script reads `localStorage` before anything is saved;
  it runs by hash either way.
- PowerShell 5.1: n/a.
- Also: the AI assist and patient sign-in routes are same-origin (`/api/...`), so
  `'self'` covers them. `data:` images cover small assets Vite inlines.

## Checks to run

`npm run check`, `npm run e2e`, and `npm run lighthouse` (all three exercise the
policy). After the PR's Vercel preview deploys, check its response headers.
