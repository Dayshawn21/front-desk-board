// The security headers vercel.json sends on every path, as { name: value }.
// vite preview (the e2e tests) and the Lighthouse server send the same ones,
// so the Content-Security-Policy is exercised before it reaches Vercel
// (docs/specs/security-headers.md).
import { readFileSync } from 'node:fs'

export function vercelHeaders() {
  const config = JSON.parse(
    readFileSync(new URL('../vercel.json', import.meta.url), 'utf8'),
  )
  const everyPath = (config.headers ?? []).find(
    (rule) => rule.source === '/(.*)',
  )
  return Object.fromEntries(
    (everyPath?.headers ?? []).map(({ key, value }) => [key, value]),
  )
}
