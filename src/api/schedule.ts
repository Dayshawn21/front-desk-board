import {
  balanceDue,
  estimateVisit,
  formatCents,
  lineItemsFor,
} from '../lib/billing'
import { rangesOverlap } from '../lib/overlap'
import { toClock, toMinutes } from '../lib/time'
import * as seed from '../mocks/seed'
import type {
  Appointment,
  Chair,
  CheckInChecklist,
  Fee,
  Patient,
  Payment,
  PaymentMethod,
  Practice,
  ScheduleDay,
} from '../types'

// Mock API. Simulates network latency and can be forced to fail.
// Components call these functions only, never the seed data directly.

export const LATENCY_MS = import.meta.env.MODE === 'test' ? 0 : 400

export class ApiError extends Error {
  status: number
  constructor(message: string, status: number) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

// A save based on an older copy of the visit than the one stored: someone
// else changed it in between. Nothing was saved. Like a real 409 response,
// it carries the visit as it is now, so the screen can show the other change
// (and the notes box can tell whether the notes were what changed).
export class VisitChangedError extends ApiError {
  current: Appointment
  constructor(current: Appointment) {
    super(
      'Someone else changed this visit just now, so your change was not saved. It now shows their change: check it, then try again.',
      409,
    )
    this.name = 'VisitChangedError'
    this.current = structuredClone(current)
  }
}

// Saves that overwrite a field send the version they were based on. One
// that's out of date is refused (checked before anything else changes).
function checkVersion(appt: Appointment, version: number | undefined) {
  if (version !== undefined && version !== appt.version) {
    throw new VisitChangedError(appt)
  }
}

// The mock "database": a copy of the seed, so saves never change the seed.
//
// It lives in localStorage, so every tab of this site shares one db (a
// patient booking in one tab shows up on the board in another) and a reload
// keeps changes. Each call reads the db fresh, changes it, and writes it
// back in one synchronous step, so two tabs can't overwrite each other's
// saves. If storage is blocked or full, the db stays in this tab's memory.
export type Db = {
  practices: Practice[]
  chairs: Chair[]
  patients: Patient[]
  appointments: Appointment[]
  fees: Fee[] // each practice's fee list
  payments: Payment[] // recorded at checkout; Undo marks one voided
  nextPaymentId: number
  nextBookingId: number // in the db, so two tabs never hand out the same id
  // Signed-in patients: session token -> patient id. Reset demo data
  // empties it, which signs every patient out.
  patientSessions: Record<string, string>
  // Accounts made on the sign-up page. The made-up seed patients use the
  // demo logins in src/mocks/patientLogins.ts instead.
  patientAccounts: PatientAccount[]
  nextPatientId: number
  // Forgot password: one pending reset per patient (a hash of the token,
  // never the token), and the "emails" sent, for the demo inbox.
  passwordResets: PasswordReset[]
  outbox: DemoEmail[]
  // Rate limits: recent failed tries (ms timestamps), by what was tried and
  // by whom, e.g. "change-password:p-owen".
  failedTries: Record<string, number[]>
}

export type PasswordReset = {
  tokenHash: string // hex SHA-256 of the token in the emailed link
  patientId: string
  expiresAt: number // ms since 1970
}

export type DemoEmail = {
  id: string
  to: string
  subject: string
  body: string
  link: string // a path on this site
  sentAt: string // ISO time
}

export type PatientAccount = {
  email: string // trimmed, lower case
  patientId: string
  salt: string // hex
  passwordHash: string // hex, PBKDF2-SHA-256; never the password itself
}

// Versioned, so a change to the data's shape starts fresh (v2 added
// patient sessions, v3 patient sign-ups, v4 password resets, v5 rate limits,
// v6 fees, insurance plans and payments, v7 a version on each visit,
// v8 patients' prior balances).
export const MOCK_DB_KEY = 'front-desk-board.mock-db.v8'

function createDb(): Db {
  return structuredClone({
    practices: seed.practices,
    chairs: seed.chairs,
    patients: seed.patients,
    appointments: seed.appointments,
    fees: seed.fees,
    payments: [],
    nextPaymentId: 1,
    nextBookingId: 1,
    patientSessions: {},
    patientAccounts: [],
    nextPatientId: 1,
    passwordResets: [],
    outbox: [],
    failedTries: {},
  })
}

let memoryDb = createDb() // used when localStorage can't be
let useStorage = true

function isDb(value: unknown): value is Db {
  const db = value as Db | null
  return (
    typeof db === 'object' &&
    db !== null &&
    Array.isArray(db.practices) &&
    Array.isArray(db.chairs) &&
    Array.isArray(db.patients) &&
    Array.isArray(db.appointments) &&
    Array.isArray(db.fees) &&
    Array.isArray(db.payments) &&
    typeof db.nextPaymentId === 'number' &&
    typeof db.nextBookingId === 'number' &&
    typeof db.patientSessions === 'object' &&
    db.patientSessions !== null &&
    Array.isArray(db.patientAccounts) &&
    typeof db.nextPatientId === 'number' &&
    Array.isArray(db.passwordResets) &&
    Array.isArray(db.outbox) &&
    typeof db.failedTries === 'object' &&
    db.failedTries !== null
  )
}

// loadDb and saveDb are shared with the patient side of the mock server
// (patientPortal.ts); components never call them.
export function loadDb(): Db {
  if (!useStorage) return memoryDb
  try {
    const raw = localStorage.getItem(MOCK_DB_KEY)
    if (raw === null) return createDb()
    const parsed: unknown = JSON.parse(raw)
    // Unreadable or old-shaped data: start from the seed again.
    return isDb(parsed) ? parsed : createDb()
  } catch (error) {
    if (error instanceof SyntaxError) return createDb() // bad JSON
    useStorage = false // storage itself is blocked
    return memoryDb
  }
}

export function saveDb(db: Db) {
  memoryDb = db
  if (!useStorage) return
  try {
    localStorage.setItem(MOCK_DB_KEY, JSON.stringify(db))
  } catch {
    // Full or blocked: keep working in this tab's memory from now on.
    useStorage = false
  }
}

// Puts the seed data back, for this tab and every other open tab (removing
// the key fires a "storage" event in the others).
export function resetDemoData() {
  memoryDb = createDb()
  try {
    localStorage.removeItem(MOCK_DB_KEY)
  } catch {
    // Storage blocked: this tab's memory was reset above.
  }
}

// Tests call this so every test starts from the same data.
export function resetMockDb() {
  useStorage = true
  resetDemoData()
}

// Calls onChange when ANOTHER tab changes the mock db: the browser fires a
// "storage" event in every other tab of the site when localStorage changes
// (never in the tab that made the change, which refetches on its own).
// key is null when the other tab cleared all of storage. Returns an
// unsubscribe function. A real server would push events (WebSocket or SSE).
export function subscribeToMockDb(onChange: () => void): () => void {
  if (typeof window === 'undefined') return () => {}
  const onStorage = (event: StorageEvent) => {
    if (event.key === MOCK_DB_KEY || event.key === null) onChange()
  }
  window.addEventListener('storage', onStorage)
  return () => window.removeEventListener('storage', onStorage)
}

export function sleep(ms: number) {
  return new Promise((resolve) => setTimeout(resolve, ms))
}

// Simulated failures for demos and tests:
//   ?fail      → loading the schedule fails
//   ?failSave  → saving a change fails
//   ?failBook  → booking a new visit fails
export function shouldFail(flag: 'fail' | 'failSave' | 'failBook'): boolean {
  return (
    typeof window !== 'undefined' &&
    new URLSearchParams(window.location.search).has(flag)
  )
}

function forPractice<T extends { practiceId: string }>(
  rows: T[],
  practiceId: string,
): T[] {
  return rows.filter((row) => row.practiceId === practiceId)
}

export async function fetchPractices(): Promise<Practice[]> {
  await sleep(LATENCY_MS)
  return structuredClone(loadDb().practices)
}

export async function fetchSchedule(
  practiceId: string,
  date: string,
): Promise<ScheduleDay> {
  await sleep(LATENCY_MS)

  if (shouldFail('fail')) {
    throw new ApiError('Could not load the schedule (simulated failure).', 503)
  }

  const db = loadDb()
  const practice = db.practices.find((p) => p.id === practiceId)
  if (!practice) {
    throw new ApiError(`Unknown practice: ${practiceId}`, 404)
  }

  const appointments = forPractice(db.appointments, practiceId).filter((a) =>
    a.start.startsWith(date),
  )
  const visitIds = new Set(appointments.map((a) => a.id))
  return structuredClone({
    practice,
    date,
    chairs: forPractice(db.chairs, practiceId),
    patients: forPractice(db.patients, practiceId),
    appointments,
    fees: forPractice(db.fees, practiceId),
    payments: forPractice(db.payments, practiceId).filter((p) =>
      visitIds.has(p.appointmentId),
    ),
  })
}

// A checklist patch names only the boxes it changes; the server merges them
// into the stored checklist. So two people ticking different boxes at once
// (the desk in the drawer, the patient on their phone) never undo each other.
//
// A patch that changes status, notes or the cancel reason overwrites them,
// so it sends the version it was based on; one sent with an old version is
// refused (VisitChangedError). A tick needs none: it can't overwrite anyone.
export type AppointmentPatch = Partial<
  Pick<Appointment, 'status' | 'notes' | 'cancelReason'>
> & { checklist?: Partial<CheckInChecklist>; version?: number }

export async function updateAppointment(
  practiceId: string,
  appointmentId: string,
  patch: AppointmentPatch,
): Promise<Appointment> {
  await sleep(LATENCY_MS)

  if (shouldFail('failSave')) {
    throw new ApiError('Could not save changes (simulated failure).', 503)
  }

  const db = loadDb()
  // Tenant check: an appointment in another practice is treated as not found.
  const appt = db.appointments.find(
    (a) => a.id === appointmentId && a.practiceId === practiceId,
  )
  if (!appt) {
    throw new ApiError(`Appointment not found: ${appointmentId}`, 404)
  }

  checkVersion(appt, patch.version)

  // A cancel must say why (for follow-up and reporting).
  if (patch.status === 'cancelled' && !patch.cancelReason) {
    throw new ApiError('Choose a reason to cancel this visit.', 400)
  }

  // Restoring a cancelled visit: its time may have been booked since.
  const restoring =
    appt.status === 'cancelled' &&
    patch.status !== undefined &&
    patch.status !== 'cancelled'
  if (restoring) {
    const taken = db.appointments.some(
      (a) =>
        a.id !== appt.id &&
        a.practiceId === practiceId &&
        a.chairId === appt.chairId &&
        a.status !== 'cancelled' &&
        a.start.slice(0, 10) === appt.start.slice(0, 10) &&
        rangesOverlap(a, appt),
    )
    if (taken) {
      const chair = db.chairs.find((c) => c.id === appt.chairId)
      throw new ApiError(
        `That time is already booked in ${chair?.name ?? 'this chair'}, so the visit can't be restored.`,
        409,
      )
    }
  }

  const { checklist, version: _, ...rest } = structuredClone(patch)
  Object.assign(appt, rest)
  if (checklist) appt.checklist = { ...appt.checklist, ...checklist }
  if (Object.keys(rest).length > 0) appt.version += 1
  saveDb(db)
  return structuredClone(appt)
}

// ── Moving a visit (another time or chair, same day) ──

export type MoveTo = {
  chairId: string
  start: string // ISO local time; the visit keeps its length
  // Undo of a move: put the visit back where it was, even if that place
  // overlaps another visit now (the double-booking banner flags it). It
  // sends the version the move left, so it's refused if anyone changed the
  // visit since.
  restore?: boolean
  version?: number // the version this move was based on (see checkVersion)
}

export async function moveAppointment(
  practiceId: string,
  appointmentId: string,
  to: MoveTo,
): Promise<Appointment> {
  await sleep(LATENCY_MS)

  if (shouldFail('failSave')) {
    throw new ApiError('Could not move the visit (simulated failure).', 503)
  }

  const db = loadDb()
  // Tenant checks: the visit and the chair must belong to this practice.
  const appt = db.appointments.find(
    (a) => a.id === appointmentId && a.practiceId === practiceId,
  )
  if (!appt) {
    throw new ApiError(`Appointment not found: ${appointmentId}`, 404)
  }
  checkVersion(appt, to.version)
  const chair = db.chairs.find(
    (c) => c.id === to.chairId && c.practiceId === practiceId,
  )
  if (!chair) {
    throw new ApiError('Chair not found in this practice.', 404)
  }
  if (appt.status !== 'scheduled' && appt.status !== 'confirmed') {
    throw new ApiError("Only a visit that hasn't checked in can be moved.", 409)
  }
  if (to.start.slice(0, 10) !== appt.start.slice(0, 10)) {
    throw new ApiError('A visit can only move within the same day.', 400)
  }

  const practice = db.practices.find((p) => p.id === practiceId)!
  const start = toMinutes(to.start)
  const end = start + toMinutes(appt.end) - toMinutes(appt.start)
  if (
    start < toMinutes(practice.openTime) ||
    end > toMinutes(practice.closeTime)
  ) {
    throw new ApiError('That time is outside opening hours.', 400)
  }
  const moved = {
    start: to.start,
    end: `${to.start.slice(0, 11)}${toClock(end)}:00`,
  }

  // The server re-checks the slot, as for booking. The visit never blocks
  // itself, and cancelled visits don't hold a chair.
  const taken = db.appointments.some(
    (a) =>
      a.id !== appt.id &&
      a.practiceId === practiceId &&
      a.chairId === to.chairId &&
      a.status !== 'cancelled' &&
      a.start.slice(0, 10) === to.start.slice(0, 10) &&
      rangesOverlap(a, moved),
  )
  if (taken && !to.restore) {
    throw new ApiError(
      `That time was just booked in ${chair.name}. Pick another time.`,
      409,
    )
  }

  appt.chairId = to.chairId
  appt.start = moved.start
  appt.end = moved.end
  appt.version += 1
  saveDb(db)
  return structuredClone(appt)
}

// ── Payments at checkout (pretend only: no card is charged) ──

export type NewPayment = { cents: number; method: PaymentMethod }

const PAYMENT_METHODS: PaymentMethod[] = ['card', 'cash', 'other']

// Records a payment for a checked-out visit and ticks "Copay collected" in
// the same write. The server works out the balance itself from its own fee
// list and plan, never from what the browser says is owed.
export async function recordPayment(
  practiceId: string,
  appointmentId: string,
  input: NewPayment,
): Promise<Payment> {
  await sleep(LATENCY_MS)

  if (shouldFail('failSave')) {
    throw new ApiError('Could not save the payment (simulated failure).', 503)
  }

  const db = loadDb()
  // Tenant check: a visit in another practice is treated as not found.
  const appt = db.appointments.find(
    (a) => a.id === appointmentId && a.practiceId === practiceId,
  )
  if (!appt) {
    throw new ApiError(`Appointment not found: ${appointmentId}`, 404)
  }
  if (appt.status !== 'completed') {
    throw new ApiError('Check the patient out before taking payment.', 409)
  }
  if (!PAYMENT_METHODS.includes(input.method)) {
    throw new ApiError('Choose card, cash or other.', 400)
  }
  if (!Number.isInteger(input.cents) || input.cents <= 0) {
    throw new ApiError('Enter an amount more than $0.00.', 400)
  }

  const patient = db.patients.find(
    (p) => p.id === appt.patientId && p.practiceId === practiceId,
  )
  const items = lineItemsFor(appt.type, forPractice(db.fees, practiceId))
  const share = estimateVisit(items, patient?.insurance ?? null).patientCents
  const balance = balanceDue(
    share,
    db.payments.filter((p) => p.appointmentId === appt.id),
  )
  if (balance === 0) {
    throw new ApiError('Nothing to collect for this visit.', 400)
  }
  if (input.cents > balance) {
    throw new ApiError(
      `That's more than the ${formatCents(balance)} balance.`,
      400,
    )
  }

  const payment: Payment = {
    id: `pay-${db.nextPaymentId++}`,
    practiceId,
    appointmentId: appt.id,
    cents: input.cents,
    method: input.method,
    recordedAt: new Date().toISOString(),
    voided: false,
    tickedCopay: !appt.checklist.copayCollected,
  }
  db.payments.push(payment)
  appt.checklist = { ...appt.checklist, copayCollected: true }
  saveDb(db)
  return structuredClone(payment)
}

// Undo for a payment: marks it voided (the record stays, for history) and
// unticks "Copay collected" only if this payment is what ticked it and no
// other payment for the visit still stands. A real
// system would refund or void the charge with the payment processor.
export async function voidPayment(
  practiceId: string,
  paymentId: string,
): Promise<Payment> {
  await sleep(LATENCY_MS)

  if (shouldFail('failSave')) {
    throw new ApiError('Could not undo the payment (simulated failure).', 503)
  }

  const db = loadDb()
  const payment = db.payments.find(
    (p) => p.id === paymentId && p.practiceId === practiceId,
  )
  if (!payment) {
    throw new ApiError(`Payment not found: ${paymentId}`, 404)
  }
  if (payment.voided) {
    throw new ApiError('That payment was already undone.', 409)
  }

  payment.voided = true
  const appt = db.appointments.find(
    (a) => a.id === payment.appointmentId && a.practiceId === practiceId,
  )
  // Another payment still stands for this visit: the copay is still collected.
  const otherPaid = db.payments.some(
    (p) => p.appointmentId === payment.appointmentId && !p.voided,
  )
  if (appt && payment.tickedCopay && !otherPaid) {
    appt.checklist = { ...appt.checklist, copayCollected: false }
  }
  saveDb(db)
  return structuredClone(payment)
}

// What the booking form sends. The server fills in id, status and checklist.
export type NewAppointment = Pick<
  Appointment,
  'patientId' | 'chairId' | 'start' | 'end' | 'type'
>

export async function createAppointment(
  practiceId: string,
  input: NewAppointment,
): Promise<Appointment> {
  await sleep(LATENCY_MS)

  if (shouldFail('failBook')) {
    throw new ApiError('Could not book the visit (simulated failure).', 503)
  }

  const db = loadDb()
  const appointment = insertAppointment(db, practiceId, input)
  saveDb(db)
  return structuredClone(appointment)
}

// Checks a new visit (tenant, opening hours, the chair is still free) and
// adds it to db. Throws ApiError if it can't be booked. Shared with the
// patient's own booking.
export function insertAppointment(
  db: Db,
  practiceId: string,
  input: NewAppointment,
): Appointment {
  // Tenant checks: the patient and chair must belong to this practice.
  const practice = db.practices.find((p) => p.id === practiceId)
  const patient = db.patients.find(
    (p) => p.id === input.patientId && p.practiceId === practiceId,
  )
  const chair = db.chairs.find(
    (c) => c.id === input.chairId && c.practiceId === practiceId,
  )
  if (!practice || !patient || !chair) {
    throw new ApiError('Patient or chair not found in this practice.', 404)
  }

  const start = toMinutes(input.start)
  const end = toMinutes(input.end)
  if (
    end <= start ||
    start < toMinutes(practice.openTime) ||
    end > toMinutes(practice.closeTime)
  ) {
    throw new ApiError('That time is outside opening hours.', 400)
  }

  // The server re-checks the slot: someone may have booked it since the
  // form showed it as free. Cancelled visits don't hold a chair.
  const taken = db.appointments.some(
    (a) =>
      a.practiceId === practiceId &&
      a.chairId === input.chairId &&
      a.status !== 'cancelled' &&
      a.start.slice(0, 10) === input.start.slice(0, 10) &&
      rangesOverlap(a, input),
  )
  if (taken) {
    throw new ApiError(
      `That time was just booked in ${chair.name}. Pick another time.`,
      409,
    )
  }

  const appointment: Appointment = {
    ...structuredClone(input),
    id: `b-${db.nextBookingId++}`,
    practiceId,
    status: 'scheduled',
    checklist: {
      insuranceVerified: false,
      formsComplete: false,
      medicalHistoryReviewed: false,
      copayCollected: false,
    },
    notes: '',
    version: 1,
  }
  db.appointments.push(appointment)
  return appointment
}
