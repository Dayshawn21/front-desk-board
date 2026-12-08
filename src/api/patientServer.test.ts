import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  bookMyVisit,
  changeMyPassword,
  checkInMyVisit,
  fetchDemoInbox,
  fetchMyAccount,
  fetchOpenTimes,
  fetchPatientPractices,
  patientSignIn,
  patientSignOut,
  patientSignUp,
  requestPasswordReset,
  resetPassword,
} from './patientServer'
import { ApiError } from './schedule'

// The patient pages' client for the C# API (docs/specs/patient-auth-server.md),
// with fetch faked: what it sends, and how the API's answers become the same
// errors the in-browser mock throws. The session is a bearer token; nothing
// goes through the mock's localStorage database.

const fetchMock = vi.fn<typeof fetch>()

function reply(status: number, body?: unknown) {
  fetchMock.mockResolvedValueOnce(
    new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: { 'Content-Type': 'application/json' },
    }),
  )
}

const sent = (call = 0) => {
  const [url, init] = fetchMock.mock.calls[call]
  return {
    url,
    method: init?.method,
    headers: (init?.headers ?? {}) as Record<string, string>,
    body: init?.body ? (JSON.parse(String(init.body)) as unknown) : undefined,
  }
}

beforeEach(() => {
  vi.stubGlobal('fetch', fetchMock)
  localStorage.clear()
})

afterEach(() => {
  fetchMock.mockReset()
  vi.unstubAllGlobals()
})

describe('the patient API client', () => {
  it('signs in with the email and password and returns the token', async () => {
    reply(200, { token: 'fdp_abc' })

    await expect(
      patientSignIn('owen.hart@example.com', 'demo1234'),
    ).resolves.toEqual({
      token: 'fdp_abc',
    })
    expect(sent()).toEqual({
      url: '/api/patient/sign-in',
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: { email: 'owen.hart@example.com', password: 'demo1234' },
    })
  })

  it('signs up with every field the form has', async () => {
    reply(200, { token: 'fdp_new' })
    const input = {
      practiceId: 'maple',
      firstName: 'Avery',
      lastName: 'Quinn',
      email: 'avery@example.com',
      phone: '555-0199',
      dateOfBirth: '1991-04-23',
      password: 'new-password-1',
    }

    await expect(patientSignUp(input)).resolves.toEqual({ token: 'fdp_new' })
    expect(sent().url).toBe('/api/patient/sign-up')
    expect(sent().body).toEqual(input)
  })

  it('sends the session as a bearer token', async () => {
    reply(200, { patient: {}, practice: {}, visits: [] })
    await fetchMyAccount('fdp_abc', '2026-11-17')

    expect(sent()).toMatchObject({
      url: '/api/patient/me?date=2026-11-17',
      method: 'GET',
      headers: { Authorization: 'Bearer fdp_abc' },
    })
  })

  it('signs out with the token', async () => {
    reply(204)
    await patientSignOut('fdp_abc')
    expect(sent()).toMatchObject({
      url: '/api/patient/sign-out',
      method: 'POST',
      headers: { Authorization: 'Bearer fdp_abc' },
    })
  })

  it('asks for open times by length; the server decides today and now', async () => {
    reply(200, { practice: { id: 'maple' }, times: [] })
    await fetchOpenTimes('maple', '2026-11-17', 30, '2026-11-17T09:40:00')

    expect(sent()).toMatchObject({
      url: '/api/patient/practices/maple/open-times?minutes=30',
      method: 'GET',
      headers: {},
    })
  })

  it('books and checks in for the signed-in patient', async () => {
    reply(201, { id: 'b-1' })
    reply(200, { id: 'a-04' })

    await bookMyVisit('fdp_abc', {
      practiceId: 'maple',
      type: 'exam',
      start: '2026-11-17T12:00:00',
    })
    await checkInMyVisit('fdp_abc', 'a-04', { arrived: true })

    expect(sent(0)).toMatchObject({
      url: '/api/patient/visits',
      method: 'POST',
      headers: { Authorization: 'Bearer fdp_abc' },
      body: { practiceId: 'maple', type: 'exam', start: '2026-11-17T12:00:00' },
    })
    expect(sent(1)).toMatchObject({
      url: '/api/patient/visits/a-04/check-in',
      method: 'POST',
      body: { arrived: true },
    })
  })

  it('escapes a visit id from the link', async () => {
    reply(200, {})
    await checkInMyVisit('fdp_abc', 'a/../x', { arrived: true })
    expect(sent().url).toBe('/api/patient/visits/a%2F..%2Fx/check-in')
  })

  it('does forgot, reset and change password', async () => {
    reply(204)
    reply(204)
    reply(204)

    await requestPasswordReset('owen.hart@example.com')
    await resetPassword('link-token', 'brand-new-pass')
    await changeMyPassword('fdp_abc', 'demo1234', 'brand-new-pass')

    expect(sent(0)).toMatchObject({
      url: '/api/patient/forgot-password',
      body: { email: 'owen.hart@example.com' },
    })
    expect(sent(1)).toMatchObject({
      url: '/api/patient/reset-password',
      body: { token: 'link-token', password: 'brand-new-pass' },
    })
    expect(sent(2)).toMatchObject({
      url: '/api/patient/change-password',
      headers: { Authorization: 'Bearer fdp_abc' },
      body: { current: 'demo1234', next: 'brand-new-pass' },
    })
  })

  it('reads the demo inbox and the offices', async () => {
    reply(200, [{ id: 'e1', to: 'owen.hart@example.com' }])
    reply(200, [{ id: 'maple', name: 'Maple Street Dental' }])

    await expect(fetchDemoInbox()).resolves.toHaveLength(1)
    await expect(fetchPatientPractices()).resolves.toEqual([
      { id: 'maple', name: 'Maple Street Dental' },
    ])
    expect(sent(0).url).toBe('/api/patient/demo-inbox')
    expect(sent(1).url).toBe('/api/patient/practices')
  })

  it("turns the API's problem details into the mock's errors", async () => {
    reply(401, { status: 401, detail: "That email and password don't match." })
    const error = await patientSignIn('a@example.com', 'x').catch(
      (e: unknown) => e,
    )

    expect(error).toBeInstanceOf(ApiError)
    expect(error).toMatchObject({
      message: "That email and password don't match.",
      status: 401,
    })
  })

  it('keeps the 429 message and status', async () => {
    reply(429, {
      status: 429,
      detail:
        'Too many tries. Try again in 15 minutes, or reset your password.',
    })
    await expect(patientSignIn('a@example.com', 'x')).rejects.toMatchObject({
      status: 429,
      message:
        'Too many tries. Try again in 15 minutes, or reset your password.',
    })
  })

  it('says the server is unreachable the way the staff client does', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('Failed to fetch'))
    await expect(fetchMyAccount('fdp_abc', '2026-11-17')).rejects.toMatchObject(
      {
        status: 0,
        message:
          'Could not reach the server. Check your connection and try again.',
      },
    )
  })

  it("never touches the mock's localStorage database", async () => {
    reply(200, { token: 'fdp_abc' })
    reply(200, { patient: {}, practice: {}, visits: [] })

    await patientSignIn('owen.hart@example.com', 'demo1234')
    await fetchMyAccount('fdp_abc', '2026-11-17')

    expect(localStorage.length).toBe(0)
  })
})
