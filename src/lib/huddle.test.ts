import { describe, expect, it } from 'vitest'
import type {
  Appointment,
  AppointmentStatus,
  Patient,
  Payment,
  ScheduleDay,
} from '../types'
import { huddleSummary, MIN_OPEN_MINUTES, openGaps } from './huddle'
import { findOpenSlots } from './slots'

// A small made-up day: 8:00 to 12:00, two chairs. All data is fake.

const patient = (id: string, priorBalanceCents = 0): Patient => ({
  id,
  practiceId: 'maple',
  firstName: id,
  lastName: 'Test',
  phone: '555-0100',
  dateOfBirth: null,
  insuranceProvider: null,
  insurance: null, // self-pay: the patient owes the whole fee
  priorBalanceCents,
})

let seq = 0
const visit = (
  patientId: string,
  chairId: string,
  from: string,
  to: string,
  status: AppointmentStatus = 'confirmed',
): Appointment => ({
  id: `a-${++seq}`,
  practiceId: 'maple',
  patientId,
  chairId,
  start: `2026-11-17T${from}:00`,
  end: `2026-11-17T${to}:00`,
  type: 'exam',
  status,
  checklist: {
    insuranceVerified: false,
    formsComplete: false,
    medicalHistoryReviewed: false,
    copayCollected: false,
  },
  notes: '',
  version: 1,
})

const makeDay = (
  appointments: Appointment[],
  patients: Patient[],
  payments: Payment[] = [],
): ScheduleDay => ({
  practice: {
    id: 'maple',
    name: 'Test Dental',
    openTime: '08:00',
    closeTime: '12:00',
  },
  date: '2026-11-17',
  chairs: [
    { id: 'c1', practiceId: 'maple', name: 'Chair 1', provider: 'Dr. A' },
    { id: 'c2', practiceId: 'maple', name: 'Chair 2', provider: 'Dr. B' },
  ],
  patients,
  appointments,
  // An exam bills these two lines: $120 + $150 = $270 for self-pay.
  fees: [
    {
      id: 'f1',
      practiceId: 'maple',
      procedure: 'comprehensive-exam',
      name: 'Exam',
      category: 'preventive',
      cents: 12_000,
    },
    {
      id: 'f2',
      practiceId: 'maple',
      procedure: 'full-mouth-xrays',
      name: 'X-rays',
      category: 'preventive',
      cents: 15_000,
    },
  ],
  payments,
})

const BEFORE_OPEN = '2026-11-17T07:00:00'

describe('huddleSummary: patients', () => {
  it('counts each patient once, even with two visits', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '08:30'),
        visit('ana', 'c1', '10:00', '10:30'),
        visit('ben', 'c2', '08:00', '09:00'),
      ],
      [patient('ana'), patient('ben')],
    )
    expect(huddleSummary(day, BEFORE_OPEN).patients).toBe(2)
  })

  it('leaves out cancelled visits', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '08:30'),
        visit('ben', 'c2', '08:00', '09:00', 'cancelled'),
      ],
      [patient('ana'), patient('ben')],
    )
    expect(huddleSummary(day, BEFORE_OPEN).patients).toBe(1)
  })
})

describe('huddleSummary: not confirmed', () => {
  it('lists scheduled visits, earliest first', () => {
    const late = visit('ana', 'c1', '11:00', '11:30', 'scheduled')
    const early = visit('ben', 'c2', '08:30', '09:00', 'scheduled')
    const day = makeDay(
      [
        late,
        early,
        visit('cy', 'c1', '09:00', '09:30', 'confirmed'),
        visit('di', 'c2', '10:00', '10:30', 'arrived'),
        visit('ed', 'c2', '11:00', '11:30', 'cancelled'),
      ],
      ['ana', 'ben', 'cy', 'di', 'ed'].map((id) => patient(id)),
    )
    expect(huddleSummary(day, BEFORE_OPEN).notConfirmed).toEqual([early, late])
  })
})

describe('openGaps', () => {
  it('finds the free stretches in each chair, in chair order', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '09:00', '10:00'),
        visit('ben', 'c2', '08:00', '12:00'), // chair 2 is full
      ],
      [patient('ana'), patient('ben')],
    )
    expect(openGaps(day, BEFORE_OPEN)).toEqual([
      { chairId: 'c1', start: '08:00', end: '09:00', minutes: 60 },
      { chairId: 'c1', start: '10:00', end: '12:00', minutes: 120 },
    ])
  })

  it('skips gaps shorter than 30 minutes', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:15', '11:45'), // 15 min free at each end
        visit('ben', 'c2', '08:00', '12:00'),
      ],
      [patient('ana'), patient('ben')],
    )
    expect(openGaps(day, BEFORE_OPEN)).toEqual([])
  })

  it('starts from now, rounded up to the 15-minute grid', () => {
    const day = makeDay(
      [visit('ben', 'c2', '08:00', '12:00')],
      [patient('ben')],
    )
    // 9:40 rounds up to 9:45: the time before then can't be booked.
    expect(openGaps(day, '2026-11-17T09:40:00')).toEqual([
      { chairId: 'c1', start: '09:45', end: '12:00', minutes: 135 },
    ])
  })

  it('finds nothing after closing time', () => {
    const day = makeDay([], [])
    expect(openGaps(day, '2026-11-17T12:30:00')).toEqual([])
  })

  it('treats cancelled time as free', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '12:00', 'cancelled'),
        visit('ben', 'c2', '08:00', '12:00'),
      ],
      [patient('ana'), patient('ben')],
    )
    expect(openGaps(day, BEFORE_OPEN)).toEqual([
      { chairId: 'c1', start: '08:00', end: '12:00', minutes: 240 },
    ])
  })

  // Booking (findOpenSlots, the mock server and the C# API) only frees a
  // chair when a visit is cancelled, and the grid keeps a no-show's card.
  // The huddle follows that rule, so it never shows an opening the desk
  // can't book.
  it('keeps a no-show in its chair, as booking does', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '12:00', 'no-show'),
        visit('ben', 'c2', '08:00', '12:00'),
      ],
      [patient('ana'), patient('ben')],
    )
    expect(openGaps(day, BEFORE_OPEN)).toEqual([])
  })

  it('only shows openings that booking offers', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '09:00'),
        visit('ben', 'c1', '09:00', '10:30', 'no-show'), // after ana
        visit('cy', 'c2', '08:30', '09:30', 'cancelled'),
        visit('di', 'c2', '10:00', '11:00', 'scheduled'),
      ],
      ['ana', 'ben', 'cy', 'di'].map((id) => patient(id)),
    )
    const gaps = openGaps(day, BEFORE_OPEN)
    expect(gaps.length).toBeGreaterThan(0)
    for (const gap of gaps) {
      const [offered] = findOpenSlots(day, {
        durationMinutes: MIN_OPEN_MINUTES,
        chairId: gap.chairId,
        earliest: gap.start,
        latest: gap.end,
        limit: 1,
      })
      expect(offered?.start).toBe(`2026-11-17T${gap.start}:00`)
    }
  })

  it('merges double-booked visits into one busy stretch', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '09:30'),
        visit('ben', 'c1', '09:00', '10:00'), // overlaps ana
        visit('cy', 'c2', '08:00', '12:00'),
      ],
      [patient('ana'), patient('ben'), patient('cy')],
    )
    expect(openGaps(day, BEFORE_OPEN)).toEqual([
      { chairId: 'c1', start: '10:00', end: '12:00', minutes: 120 },
    ])
  })
})

describe('huddleSummary: balance due', () => {
  it('lists patients who owe from earlier visits', () => {
    const day = makeDay(
      [
        visit('ana', 'c1', '08:00', '08:30'),
        visit('ben', 'c2', '08:00', '09:00'),
      ],
      [patient('ana', 4_500), patient('ben')],
    )
    expect(huddleSummary(day, BEFORE_OPEN).balanceDue).toEqual([
      { patientId: 'ana', cents: 4_500 },
    ])
  })

  it("adds what's unpaid from today's checked-out visits", () => {
    const done = visit('ana', 'c1', '08:00', '08:30', 'completed')
    const day = makeDay(
      [done],
      [patient('ana', 1_000)],
      [
        {
          id: 'pay-1',
          practiceId: 'maple',
          appointmentId: done.id,
          cents: 7_000,
          method: 'card',
          recordedAt: '2026-11-17T08:35:00',
          voided: false,
          tickedCopay: false,
        },
      ],
    )
    // $10 from before + ($270 today - $70 paid) = $210
    expect(huddleSummary(day, BEFORE_OPEN).balanceDue).toEqual([
      { patientId: 'ana', cents: 21_000 },
    ])
  })

  it("leaves out patients who aren't coming today", () => {
    const day = makeDay(
      [visit('ana', 'c1', '08:00', '08:30', 'cancelled')],
      [patient('ana', 4_500), patient('ben', 9_900)], // ben has no visit
    )
    expect(huddleSummary(day, BEFORE_OPEN).balanceDue).toEqual([])
  })
})
