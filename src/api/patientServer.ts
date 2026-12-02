import type { Practice } from '../types'
import type {
  MyAccount,
  MyBooking,
  MyCheckIn,
  MyVisit,
  NewPatientAccount,
  OpenTimes,
} from './patientPortal'
import { ApiError, type DemoEmail } from './schedule'

// The patient pages talking to the C# API (docs/specs/patient-auth-server.md),
// with the same functions and errors as the in-browser mock
// (./patientPortal.ts). The API checks the password, keeps the session and
// decides whose data comes back; the page only holds the session token
// ("fdp_…") and sends it as a bearer token. ./patientApi.ts picks this one
// when VITE_API_URL is set.

// trim(): see the note in ./server.ts about a byte-order mark.
const baseUrl = (import.meta.env.VITE_API_URL ?? '').trim().replace(/\/$/, '')

type Problem = { detail?: string; title?: string }

async function request<T>(
  method: string,
  path: string,
  { token, body }: { token?: string; body?: unknown } = {},
): Promise<T> {
  const headers: Record<string, string> = {}
  if (token) headers.Authorization = `Bearer ${token}`
  if (body !== undefined) headers['Content-Type'] = 'application/json'

  let response: Response
  try {
    response = await fetch(`${baseUrl}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(
      'Could not reach the server. Check your connection and try again.',
      0,
    )
  }

  if (response.status === 204) return undefined as T
  const data: unknown = await response.json().catch(() => null)
  if (!response.ok) {
    const problem = (data ?? {}) as Problem
    throw new ApiError(
      problem.detail ??
        problem.title ??
        `The server said no (${response.status}).`,
      response.status,
    )
  }
  return data as T
}

const visitPath = (id: string) =>
  `/api/patient/visits/${encodeURIComponent(id)}`

export function patientSignIn(
  email: string,
  password: string,
): Promise<{ token: string }> {
  return request('POST', '/api/patient/sign-in', {
    body: { email, password },
  })
}

export function patientSignUp(
  input: NewPatientAccount,
): Promise<{ token: string }> {
  return request('POST', '/api/patient/sign-up', { body: input })
}

export function patientSignOut(token: string): Promise<void> {
  return request('POST', '/api/patient/sign-out', { token })
}

export function fetchMyAccount(
  token: string,
  date: string,
): Promise<MyAccount> {
  return request('GET', `/api/patient/me?date=${encodeURIComponent(date)}`, {
    token,
  })
}

// The server decides "today" and "now" from its own clock, so only the
// length is sent; date and now are here to match the mock's signature.
export function fetchOpenTimes(
  practiceId: string,
  _date: string,
  minutes: number,
  _now: string,
): Promise<OpenTimes> {
  return request(
    'GET',
    `/api/patient/practices/${encodeURIComponent(practiceId)}/open-times?minutes=${minutes}`,
  )
}

export function bookMyVisit(
  token: string,
  booking: MyBooking,
): Promise<MyVisit> {
  return request('POST', '/api/patient/visits', { token, body: booking })
}

export function checkInMyVisit(
  token: string,
  visitId: string,
  change: MyCheckIn,
): Promise<MyVisit> {
  return request('POST', `${visitPath(visitId)}/check-in`, {
    token,
    body: change,
  })
}

export function requestPasswordReset(email: string): Promise<void> {
  return request('POST', '/api/patient/forgot-password', { body: { email } })
}

export function resetPassword(token: string, password: string): Promise<void> {
  return request('POST', '/api/patient/reset-password', {
    body: { token, password },
  })
}

export function changeMyPassword(
  token: string,
  current: string,
  next: string,
): Promise<void> {
  return request('POST', '/api/patient/change-password', {
    token,
    body: { current, next },
  })
}

export function fetchDemoInbox(): Promise<DemoEmail[]> {
  return request('GET', '/api/patient/demo-inbox')
}

export function fetchPatientPractices(): Promise<Practice[]> {
  return request('GET', '/api/patient/practices')
}
