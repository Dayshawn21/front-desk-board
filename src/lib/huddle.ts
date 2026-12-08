import type { Appointment, ScheduleDay } from '../types'
import { visitBilling } from './billing'
import { toClock, toMinutes } from './time'

// The morning huddle: the few numbers a front desk goes over before the
// day starts. Pure functions, like the rest of lib/, so the rules are
// tested without rendering anything.

// The shortest opening worth calling a patient about (an exam, a recall).
export const MIN_OPEN_MINUTES = 30
const STEP_MINUTES = 15 // the schedule grid, as in slots.ts

export type OpenGap = {
  chairId: string
  start: string // "HH:MM"
  end: string
  minutes: number
}

export type HuddleSummary = {
  patients: number // distinct patients with a visit today that isn't cancelled
  notConfirmed: Appointment[] // still "scheduled", earliest first
  openGaps: OpenGap[]
  balanceDue: { patientId: string; cents: number }[] // in order of arrival
}

// "On today's schedule" means any visit that isn't cancelled. A no-show
// still counts: they were expected, and the desk follows up.
function onSchedule(day: ScheduleDay): Appointment[] {
  return day.appointments
    .filter((a) => a.status !== 'cancelled')
    .sort((a, b) => a.start.localeCompare(b.start))
}

export function huddleSummary(day: ScheduleDay, now: string): HuddleSummary {
  const visits = onSchedule(day)
  // A Set keeps one entry per patient, so two visits count once.
  const patientIds = [...new Set(visits.map((a) => a.patientId))]

  return {
    patients: patientIds.length,
    notConfirmed: visits.filter((a) => a.status === 'scheduled'),
    openGaps: openGaps(day, now),
    balanceDue: patientIds
      .map((patientId) => ({ patientId, cents: owedBy(day, patientId) }))
      .filter((entry) => entry.cents > 0),
  }
}

// What a patient owes: their balance from earlier visits, plus whatever is
// unpaid on today's checked-out visits (billing.ts works that out).
function owedBy(day: ScheduleDay, patientId: string): number {
  const prior =
    day.patients.find((p) => p.id === patientId)?.priorBalanceCents ?? 0
  const today = day.appointments
    .filter((a) => a.patientId === patientId && a.status === 'completed')
    .reduce((sum, a) => sum + visitBilling(day, a).balanceCents, 0)
  return prior + today
}

// Free stretches of at least MIN_OPEN_MINUTES in each chair, from now
// (rounded up to the grid: earlier time can't be booked) until closing.
// Only a cancelled visit gives its time back. A no-show keeps its chair,
// the same rule as booking (slots.ts, the mock server and the C# API), so
// the huddle never shows an opening the desk can't book.
export function openGaps(day: ScheduleDay, now: string): OpenGap[] {
  const open = toMinutes(day.practice.openTime)
  const close = toMinutes(day.practice.closeTime)
  const from =
    open +
    Math.max(0, Math.ceil((toMinutes(now) - open) / STEP_MINUTES)) *
      STEP_MINUTES

  const gaps: OpenGap[] = []
  for (const chair of day.chairs) {
    // This chair's busy times, earliest first.
    const busy = day.appointments
      .filter((a) => a.chairId === chair.id && a.status !== 'cancelled')
      .map((a) => [toMinutes(a.start), toMinutes(a.end)] as const)
      .sort((a, b) => a[0] - b[0])

    // Sweep left to right. `cursor` is where the free time starts; each
    // busy stretch ends a gap and moves the cursor to its end. Taking the
    // max means overlapping (double-booked) visits act as one block.
    let cursor = from
    const addGap = (end: number) => {
      if (end - cursor >= MIN_OPEN_MINUTES) {
        gaps.push({
          chairId: chair.id,
          start: toClock(cursor),
          end: toClock(end),
          minutes: end - cursor,
        })
      }
    }
    for (const [start, end] of busy) {
      if (start > cursor) addGap(Math.min(start, close))
      cursor = Math.max(cursor, end)
    }
    addGap(close)
  }
  return gaps
}
