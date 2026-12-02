// @vitest-environment node
import { createHash } from 'node:crypto'
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { describe, expect, it } from 'vitest'
// @ts-expect-error: a plain .mjs script with no type declarations
import { serve } from '../scripts/lighthouse/serve.mjs'
import viteConfig from '../vite.config'

// docs/specs/security-headers.md: the headers both Vercel sites send, and the
// local servers (vite preview for e2e, the Lighthouse server) send the same.

const root = resolve(__dirname, '..')

type HeaderRule = {
  source: string
  headers: { key: string; value: string }[]
}

function vercelHeaders(): Record<string, string> {
  const config = JSON.parse(
    readFileSync(join(root, 'vercel.json'), 'utf8'),
  ) as {
    headers?: HeaderRule[]
  }
  const everyPath = config.headers?.find((rule) => rule.source === '/(.*)')
  return Object.fromEntries(
    (everyPath?.headers ?? []).map((h) => [h.key.toLowerCase(), h.value]),
  )
}

// "script-src 'self' 'sha256-…'" -> { 'script-src': ["'self'", "'sha256-…'"] }
function csp(): Record<string, string[]> {
  const value = vercelHeaders()['content-security-policy'] ?? ''
  return Object.fromEntries(
    value
      .split(';')
      .map((d) => d.trim().split(/\s+/))
      .filter((parts) => parts[0])
      .map(([name, ...sources]) => [name, sources]),
  )
}

function inlineScripts(html: string): string[] {
  return [
    ...html.matchAll(/<script(?![^>]*\bsrc=)[^>]*>([\s\S]*?)<\/script>/g),
  ].map((m) => m[1])
}

const sha256 = (text: string) =>
  `'sha256-${createHash('sha256').update(text, 'utf8').digest('base64')}'`

describe('security headers (docs/specs/security-headers.md)', () => {
  it('vercel.json sends the security headers on every path', () => {
    const headers = vercelHeaders()
    expect(headers['content-security-policy']).toBeTruthy()
    expect(headers).toMatchObject({
      'x-frame-options': 'DENY',
      'x-content-type-options': 'nosniff',
      'referrer-policy': 'strict-origin-when-cross-origin',
      'permissions-policy':
        'camera=(), microphone=(), geolocation=(), payment=()',
      'cross-origin-opener-policy': 'same-origin',
    })
    expect(csp()).toMatchObject({
      'default-src': ["'self'"],
      'style-src': ["'self'"],
      'img-src': ["'self'", 'data:'],
      'font-src': ["'self'"],
      'object-src': ["'none'"],
      'base-uri': ["'self'"],
      'form-action': ["'self'"],
      'frame-ancestors': ["'none'"],
    })
  })

  it('the CSP allows the inline theme script by hash and nothing else inline', () => {
    const scripts = inlineScripts(
      readFileSync(join(root, 'index.html'), 'utf8'),
    )
    expect(scripts).toHaveLength(1) // the theme script

    const scriptSrc = csp()['script-src'] ?? []
    expect(scriptSrc).toEqual(["'self'", ...scripts.map(sha256)])
    expect(scriptSrc).not.toContain("'unsafe-inline'")
    expect(scriptSrc).not.toContain("'unsafe-eval'")
  })

  it('connect-src allows the Azure API', () => {
    expect(csp()['connect-src']).toEqual([
      "'self'",
      'https://*.azurewebsites.net',
    ])
  })

  it('vite preview sends the same headers as vercel.json', async () => {
    const config = await (
      viteConfig as (env: object) => Promise<{
        preview?: { headers?: Record<string, string> }
      }>
    )({ command: 'serve', mode: 'production', isPreview: true })
    const sent = Object.fromEntries(
      Object.entries(config.preview?.headers ?? {}).map(([k, v]) => [
        k.toLowerCase(),
        v,
      ]),
    )
    expect(Object.keys(vercelHeaders())).toHaveLength(6)
    expect(sent).toEqual(vercelHeaders())
  })

  it('the Lighthouse server sends the same headers as vercel.json', async () => {
    const cache = join(root, 'node_modules', '.cache')
    mkdirSync(cache, { recursive: true })
    const dist = mkdtempSync(join(cache, 'headers-dist-'))
    writeFileSync(join(dist, 'index.html'), '<!doctype html><title>x</title>')

    const server = await serve(dist)
    try {
      for (const path of ['/', '/patient/sign-in', '/index.html']) {
        const response = await fetch(server.url + path)
        for (const [key, value] of Object.entries(vercelHeaders())) {
          expect(response.headers.get(key), `${key} on ${path}`).toBe(value)
        }
      }
      expect(Object.keys(vercelHeaders())).toHaveLength(6)
    } finally {
      await server.close()
    }
  })
})
