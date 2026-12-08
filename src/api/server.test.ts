import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { appointments } from '../mocks/seed'
import { ApiError, VisitChangedError } from './schedule'
import {
  createAppointment,
  fetchMe,
  fetchSchedule,
  resetDemoData,
  setApiTokenSource,
  setApiUser,
  updateAppointment,
} from './server'

// The HTTP client for the C# API, with fetch faked: what it sends, and how
// the API's answers become the same errors the mock throws.

const fetchMock = vi.fn<typeof fetch>()

function reply(status: number, body?: unknown) {
  fetchMock.mockResolvedValueOnce(
    new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: { 'Content-Type': 'application/problem+json' },
    }),
  )
}

beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock)
  setApiUser('u-rosa')
})

afterEach(() => {
  fetchMock.mockReset()
  vi.unstubAllGlobals()
  setApiUser(null)
})

describe('the C# API client', () => {
  it('sends the signed-in staff user and asks for the right day', async () => {
    reply(200, { appointments: [] })
    await fetchSchedule('maple', '2026-11-17')

    const [url, init] = fetchMock.mock.calls[0]
    expect(url).toBe('/api/practices/maple/schedule?date=2026-11-17')
    expect(init?.method).toBe('GET')
    expect(init?.headers).toEqual({ 'X-Demo-User': 'u-rosa' })
  })

  it('sends no user header when nobody is signed in', async () => {
    setApiUser(null)
    reply(200, { appointments: [] })
    await fetchSchedule('maple', '2026-11-17')
    expect(fetchMock.mock.calls[0][1]?.headers).toEqual({})
  })

  it('sends a patch as JSON', async () => {
    reply(200, appointments[2])
    await updateAppointment('maple', 'a-03', { status: 'arrived', version: 1 })

    const [url, init] = fetchMock.mock.calls[0]
    expect(url).toBe('/api/practices/maple/appointments/a-03')
    expect(init?.method).toBe('PATCH')
    expect(JSON.parse(init?.body as string)).toEqual({
      status: 'arrived',
      version: 1,
    })
  })

  it('turns a 409 with the current visit into VisitChangedError', async () => {
    const current = { ...appointments[2], notes: 'Running late', version: 2 }
    reply(409, { status: 409, detail: 'Someone else changed it', current })

    const error = await updateAppointment('maple', 'a-03', {
      status: 'arrived',
      version: 1,
    }).catch((e: unknown) => e)
    expect(error).toBeInstanceOf(VisitChangedError)
    expect((error as VisitChangedError).current.notes).toBe('Running late')
  })

  it("turns any other error into ApiError with the server's message", async () => {
    reply(409, { status: 409, detail: 'That time was just booked in Chair 1.' })

    const error = await createAppointment('maple', {
      patientId: 'p-owen',
      chairId: 'maple-c1',
      start: '2026-11-17T10:00:00',
      end: '2026-11-17T10:30:00',
      type: 'exam',
    }).catch((e: unknown) => e)
    expect(error).toBeInstanceOf(ApiError)
    expect(error).not.toBeInstanceOf(VisitChangedError)
    expect((error as ApiError).status).toBe(409)
    expect((error as ApiError).message).toBe(
      'That time was just booked in Chair 1.',
    )
  })

  it('says so plainly when the server cannot be reached', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    await expect(fetchSchedule('maple', '2026-11-17')).rejects.toThrow(
      /Could not reach the server/,
    )
  })

  it('handles an empty 204 answer', async () => {
    reply(204)
    await expect(resetDemoData()).resolves.toBeUndefined()
  })
})

describe('the C# API client with Cognito sign-in', () => {
  afterEach(() => setApiTokenSource(null))

  it('sends the access token instead of the demo header', async () => {
    setApiTokenSource(async () => 'the-access-token')
    reply(200, { appointments: [] })
    await fetchSchedule('maple', '2026-11-17')
    expect(fetchMock.mock.calls[0][1]?.headers).toEqual({
      Authorization: 'Bearer the-access-token',
    })
  })

  it('sends no token when nobody is signed in', async () => {
    setApiTokenSource(async () => null)
    reply(200, { appointments: [] })
    await fetchSchedule('maple', '2026-11-17')
    expect(fetchMock.mock.calls[0][1]?.headers).toEqual({})
  })

  it('signs out when the API says the session is no longer valid', async () => {
    const signedOut = vi.fn()
    setApiTokenSource(async () => 'expired-token', signedOut)
    reply(401, { title: 'Unauthorized' })
    await expect(fetchSchedule('maple', '2026-11-17')).rejects.toBeInstanceOf(
      ApiError,
    )
    expect(signedOut).toHaveBeenCalledTimes(1)
  })

  it('does not sign out on a 403: signed in, just not allowed', async () => {
    const signedOut = vi.fn()
    setApiTokenSource(async () => 'token', signedOut)
    reply(403, { detail: 'You can’t open another practice’s schedule.' })
    await expect(
      fetchSchedule('riverbend', '2026-11-17'),
    ).rejects.toBeInstanceOf(ApiError)
    expect(signedOut).not.toHaveBeenCalled()
  })

  it('asks the API who is signed in', async () => {
    setApiTokenSource(async () => 'token')
    reply(200, {
      id: 'sub',
      name: 'sub',
      role: 'provider',
      practiceId: 'maple',
    })
    await expect(fetchMe()).resolves.toMatchObject({ role: 'provider' })
    expect(fetchMock.mock.calls[0][0]).toBe('/api/me')
  })
})
