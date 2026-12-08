import type {
  Appointment,
  Payment,
  Practice,
  Role,
  ScheduleDay,
} from '../types'
import {
  ApiError,
  VisitChangedError,
  type AppointmentPatch,
  type MoveTo,
  type NewAppointment,
  type NewPayment,
} from './schedule'

// The staff side of the app talking to the real C# API in backend/, with the
// same functions and errors as the in-browser mock (./schedule.ts), so the
// hooks and components can't tell which one they're using. ./staffApi.ts
// picks one: this one when VITE_API_URL is set.

// trim() also drops a byte-order mark, which Windows PowerShell adds when it
// pipes the value into `vercel env add`; left in, every request went to a
// relative path on the site itself and failed with a 404.
const baseUrl = (import.meta.env.VITE_API_URL ?? '').trim().replace(/\/$/, '')

// Who the requests are for, set by SessionProvider. Either:
// - demo sign-in: the staff user's id, sent as the X-Demo-User header, or
// - Cognito: a function that returns the current access token (Amplify
//   refreshes it), sent as "Authorization: Bearer …".
let staffUserId: string | null = null
let tokenSource: (() => Promise<string | null>) | null = null
let onSignedOut: (() => void) | null = null

export function setApiUser(id: string | null) {
  staffUserId = id
}

// For Cognito sign-in. `signedOut` runs when the API answers 401 (the
// session expired or was revoked), so the app can show the sign-in page.
export function setApiTokenSource(
  source: (() => Promise<string | null>) | null,
  signedOut?: () => void,
) {
  tokenSource = source
  onSignedOut = signedOut ?? null
}

// The API answers errors with problem details ({ status, detail, … }); a
// 409 for a visit someone else changed also carries the visit as it is now.
type Problem = { detail?: string; title?: string; current?: Appointment }

async function request<T>(
  method: string,
  path: string,
  body?: unknown,
): Promise<T> {
  const headers: Record<string, string> = {}
  if (tokenSource) {
    const token = await tokenSource()
    if (token) headers.Authorization = `Bearer ${token}`
  } else if (staffUserId) {
    headers['X-Demo-User'] = staffUserId
  }
  if (body !== undefined) headers['Content-Type'] = 'application/json'

  let response: Response
  try {
    response = await fetch(`${baseUrl}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    // Offline, the server is down, or CORS refused the request.
    throw new ApiError(
      'Could not reach the server. Check your connection and try again.',
      0,
    )
  }

  if (response.status === 204) return undefined as T
  const data: unknown = await response.json().catch(() => null)
  if (!response.ok) {
    if (response.status === 401 && tokenSource) onSignedOut?.()
    const problem = (data ?? {}) as Problem
    if (response.status === 409 && problem.current) {
      throw new VisitChangedError(problem.current)
    }
    throw new ApiError(
      problem.detail ??
        problem.title ??
        `The server said no (${response.status}).`,
      response.status,
    )
  }
  return data as T
}

const practicePath = (practiceId: string) =>
  `/api/practices/${encodeURIComponent(practiceId)}`

export function fetchPractices(): Promise<Practice[]> {
  return request('GET', '/api/practices')
}

export function fetchSchedule(
  practiceId: string,
  date: string,
): Promise<ScheduleDay> {
  return request(
    'GET',
    `${practicePath(practiceId)}/schedule?date=${encodeURIComponent(date)}`,
  )
}

export function updateAppointment(
  practiceId: string,
  appointmentId: string,
  patch: AppointmentPatch,
): Promise<Appointment> {
  return request(
    'PATCH',
    `${practicePath(practiceId)}/appointments/${encodeURIComponent(appointmentId)}`,
    patch,
  )
}

export function moveAppointment(
  practiceId: string,
  appointmentId: string,
  to: MoveTo,
): Promise<Appointment> {
  return request(
    'POST',
    `${practicePath(practiceId)}/appointments/${encodeURIComponent(appointmentId)}/move`,
    to,
  )
}

export function createAppointment(
  practiceId: string,
  input: NewAppointment,
): Promise<Appointment> {
  return request('POST', `${practicePath(practiceId)}/appointments`, input)
}

export function recordPayment(
  practiceId: string,
  appointmentId: string,
  input: NewPayment,
): Promise<Payment> {
  return request(
    'POST',
    `${practicePath(practiceId)}/appointments/${encodeURIComponent(appointmentId)}/payments`,
    input,
  )
}

export function voidPayment(
  practiceId: string,
  paymentId: string,
): Promise<Payment> {
  return request(
    'POST',
    `${practicePath(practiceId)}/payments/${encodeURIComponent(paymentId)}/void`,
  )
}

// Who the API says is signed in: with Cognito, the role and practice come
// from the user's groups, so this is where the board learns them.
export type Me = { id: string; name: string; role: Role; practiceId: string }

export function fetchMe(): Promise<Me> {
  return request('GET', '/api/me')
}

export function resetDemoData(): Promise<void> {
  return request('POST', '/api/demo/reset')
}

// Other people's changes: the server can't fire a browser "storage" event,
// so check every few seconds (and TanStack Query also refetches when the tab
// gets focus). A push from the server (SignalR or server-sent events) would
// replace this.
export const POLL_MS = 10_000

export function subscribeToChanges(onChange: () => void): () => void {
  const timer = setInterval(onChange, POLL_MS)
  return () => clearInterval(timer)
}
