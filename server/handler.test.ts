// @vitest-environment node
import Anthropic from '@anthropic-ai/sdk'
import { describe, expect, it, vi } from 'vitest'
import type { SanitizedDraft } from '../src/lib/assist'
import { POST as parseBookingRoute } from '../api/parse-booking'
import {
  ASSIST_IP_LIMIT,
  handleParseBooking,
  type HandlerDeps,
} from './handler'
import { AssistError } from './parseBooking'
import { createSignInGate } from './signInGate'

const result: SanitizedDraft = {
  draft: {
    patientId: 'p-ana',
    visitType: 'cleaning',
    durationMinutes: 60,
    chairId: null,
    timeOfDay: 'afternoon',
    earliest: null,
    notUsed: [],
  },
  warnings: [],
}

const post = (body: unknown, ip = '203.0.113.7') =>
  new Request('http://localhost/api/parse-booking', {
    method: 'POST',
    headers: { 'content-type': 'application/json', 'x-real-ip': ip },
    body: typeof body === 'string' ? body : JSON.stringify(body),
  })

function deps(overrides: Partial<HandlerDeps> = {}): HandlerDeps {
  return { hasApiKey: true, parse: vi.fn(async () => result), ...overrides }
}

async function call(body: unknown, d = deps()) {
  const response = await handleParseBooking(post(body), d)
  const json = (await response.json()) as { error?: string }
  return { status: response.status, json }
}

describe('handleParseBooking', () => {
  it('returns the draft for a valid request', async () => {
    const d = deps()
    const { status, json } = await call(
      { practiceId: 'maple', text: 'Cleaning for Ana this afternoon' },
      d,
    )

    expect(status).toBe(200)
    expect(json).toEqual(result)
    // Claude only sees this practice's fake patients and chairs.
    const context = vi.mocked(d.parse).mock.calls[0][1]
    expect(context.practiceName).toBe('Maple Street Dental')
    expect(context.patients.map((p) => p.id)).toContain('p-ana')
    expect(context.patients.map((p) => p.id)).not.toContain('p-hana')
    expect(context.chairs.map((c) => c.id)).toEqual([
      'maple-c1',
      'maple-c2',
      'maple-c3',
    ])
  })

  it('rejects a body that is not JSON or is missing fields (400)', async () => {
    expect((await call('not json')).status).toBe(400)
    expect((await call({ practiceId: 'maple' })).status).toBe(400)
    expect((await call({ practiceId: 'maple', text: '   ' })).status).toBe(400)
  })

  it('rejects requests over 300 characters without calling Claude (400)', async () => {
    const d = deps()
    const { status, json } = await call(
      { practiceId: 'maple', text: 'a'.repeat(301) },
      d,
    )

    expect(status).toBe(400)
    expect(json.error).toMatch(/300 characters/i)
    expect(d.parse).not.toHaveBeenCalled()
  })

  it('rejects an unknown practice (404)', async () => {
    expect((await call({ practiceId: 'nope', text: 'x' })).status).toBe(404)
  })

  it('says AI assist is not set up when the server has no API key (503)', async () => {
    const { status, json } = await call(
      { practiceId: 'maple', text: 'x' },
      deps({ hasApiKey: false }),
    )

    expect(status).toBe(503)
    expect(json.error).toMatch(/not set up/i)
  })

  it('turns a refusal into a plain message (422)', async () => {
    const { status, json } = await call(
      { practiceId: 'maple', text: 'x' },
      deps({
        parse: async () => {
          throw new AssistError('refusal', 'declined')
        },
      }),
    )

    expect(status).toBe(422)
    expect(json.error).toMatch(/fill in the form/i)
  })

  it('turns unreadable output or an API failure into a retryable error (502)', async () => {
    const badOutput = await call(
      { practiceId: 'maple', text: 'x' },
      deps({
        parse: async () => {
          throw new AssistError('bad-output', 'junk')
        },
      }),
    )
    expect(badOutput.status).toBe(502)

    const apiDown = await call(
      { practiceId: 'maple', text: 'x' },
      deps({
        parse: async () => {
          throw new Anthropic.InternalServerError(
            500,
            undefined,
            'boom',
            new Headers(),
          )
        },
      }),
    )
    expect(apiDown.status).toBe(502)
    expect(apiDown.json.error).toMatch(/try again/i)
    // Never leak internal error details to the browser.
    expect(apiDown.json.error).not.toMatch(/boom/)
  })
})

// Each request that reaches Claude costs money, so the route counts them per
// IP in code too, not only in the Vercel firewall rule (which lives outside
// the repo and can be missing on another host).
describe('the per-IP limit on AI assist', () => {
  const valid = { practiceId: 'maple', text: 'Cleaning for Ana this afternoon' }

  it('is 10 requests per IP per minute, like the firewall rule', () => {
    expect(ASSIST_IP_LIMIT).toEqual({ tries: 10, windowMs: 60_000 })
  })

  it('answers 429 past the limit without calling Claude; other IPs carry on', async () => {
    let now = 0
    const gate = createSignInGate({ now: () => now, limit: ASSIST_IP_LIMIT })
    const d = deps({ gate })

    for (let i = 0; i < 10; i++) {
      expect((await handleParseBooking(post(valid), d)).status).toBe(200)
    }
    const blocked = await handleParseBooking(post(valid), d)
    expect(blocked.status).toBe(429)
    expect(blocked.headers.get('retry-after')).toBe('60')
    expect(((await blocked.json()) as { error: string }).error).toMatch(
      /too many requests/i,
    )
    expect(d.parse).toHaveBeenCalledTimes(10)

    expect(
      (await handleParseBooking(post(valid, '198.51.100.9'), d)).status,
    ).toBe(200)

    now += 60_000
    expect((await handleParseBooking(post(valid), d)).status).toBe(200)
  })

  it("doesn't count requests that never reach Claude (400, 404)", async () => {
    const gate = createSignInGate({ limit: ASSIST_IP_LIMIT })
    const d = deps({ gate })
    for (let i = 0; i < 15; i++) {
      await handleParseBooking(post({ practiceId: 'nope', text: 'x' }), d)
      await handleParseBooking(post({ practiceId: 'maple', text: ' ' }), d)
    }
    expect((await handleParseBooking(post(valid), d)).status).toBe(200)
  })

  it('is switched on in the Vercel route', async () => {
    // No key here, so each allowed request is a 503; the 11th is refused first.
    vi.stubEnv('ANTHROPIC_API_KEY', '')
    try {
      const statuses: number[] = []
      for (let i = 0; i < 11; i++) {
        statuses.push(
          (await parseBookingRoute(post(valid, '192.0.2.44'))).status,
        )
      }
      expect(statuses).toEqual([...Array(10).fill(503), 429])
    } finally {
      vi.unstubAllEnvs()
    }
  })
})
