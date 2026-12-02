// @vitest-environment node
import { existsSync, readFileSync } from 'node:fs'
import { resolve } from 'node:path'
import { describe, expect, it } from 'vitest'

// docs/specs/keep-api-warm.md: a scheduled workflow pings the Azure demo API's
// /health so the Free (F1) app rarely goes to sleep.

const path = resolve(__dirname, '../.github/workflows/keep-api-warm.yml')

function workflow(): string {
  return existsSync(path) ? readFileSync(path, 'utf8') : ''
}

describe('keep-api-warm workflow', () => {
  it('runs every 10 minutes and by hand', () => {
    const text = workflow()
    expect(text).toMatch(/schedule:\s*\n\s*- cron: '\*\/10 \* \* \* \*'/)
    expect(text).toMatch(/^\s+workflow_dispatch:/m)
  })

  it("pings the API's /health from the repository variable", () => {
    const text = workflow()
    expect(text).toContain(
      'https://${{ vars.AZURE_WEBAPP_NAME }}.azurewebsites.net/health',
    )
    expect(text).not.toMatch(/https:\/\/front-desk-api-[\w-]+\.azurewebsites/)
  })

  it('retries long enough to cover a cold start', () => {
    const text = workflow()
    const tries = Number(/seq 1 (\d+)/.exec(text)?.[1] ?? 0)
    const pause = Number(/sleep (\d+)/.exec(text)?.[1] ?? 0)
    expect(text).toMatch(/curl -fsS --max-time \d+/)
    expect(tries * pause).toBeGreaterThanOrEqual(110)
  })

  it('needs no permissions or secrets', () => {
    const text = workflow()
    expect(text).toMatch(/^permissions: \{\}$/m)
    expect(text).not.toContain('azure/login')
    expect(text).not.toContain('secrets.')
  })

  it("doesn't stack runs", () => {
    const text = workflow()
    expect(text).toMatch(/concurrency:\s*\n\s*group: keep-api-warm/)
    expect(text).toMatch(/cancel-in-progress: false/)
  })

  it("skips when the app name isn't set", () => {
    expect(workflow()).toMatch(/if: vars\.AZURE_WEBAPP_NAME != ''/)
  })
})
