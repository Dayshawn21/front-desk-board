import type { Appointment, AppointmentStatus, ScheduleDay } from '../types'
import { findOpenSlots, type OpenSlot } from './slots'
import { formatTime, toMinutes } from './time'

// Moving a visit to another time or chair today. Only before the patient
// arrives: once they're here, the visit is under way where it is.
export function canMoveVisit(status: AppointmentStatus): boolean {
  return status === 'scheduled' || status === 'confirmed'
}

const DEFAULT_OPTIONS = 5
const SAME_PROVIDER_FIRST = 3

// The times offered in "Move to…": open slots from now on today, the same
// length as the visit, never where it already is. The visit itself doesn't
// block a new time (it can shift 15 minutes into its own). The same slot
// finder as booking, so the same rules decide what's free.
//
// Ranking: up to three times with the visit's own provider (patients book
// a hygienist or a dentist, not a chair), then the earliest others.
export function moveOptions(
  day: ScheduleDay,
  visit: Appointment,
  now: string,
  limit = DEFAULT_OPTIONS,
): OpenSlot[] {
  const chairOrder = (chairId: string) =>
    day.chairs.findIndex((c) => c.id === chairId)
  const provider = day.chairs[chairOrder(visit.chairId)]?.provider

  const request = {
    durationMinutes: toMinutes(visit.end) - toMinutes(visit.start),
    earliest: now.slice(11, 16),
    ignoreId: visit.id,
  }
  const notWhereItIs = (slot: OpenSlot) =>
    !(slot.chairId === visit.chairId && slot.start === visit.start)
  const isSlot = (a: OpenSlot) => (b: OpenSlot) =>
    a.chairId === b.chairId && a.start === b.start

  // The provider's own chairs are searched on their own: the slot finder
  // stops at its limit, earliest first across every chair, so other chairs'
  // earlier openings would otherwise crowd out this provider's later ones.
  const same = day.chairs
    .filter((c) => c.provider === provider)
    .flatMap((c) =>
      findOpenSlots(day, {
        ...request,
        chairId: c.id,
        limit: SAME_PROVIDER_FIRST + 1, // one may be where the visit is
      }),
    )
    .filter(notWhereItIs)
    .sort(
      (a, b) =>
        a.start.localeCompare(b.start) ||
        chairOrder(a.chairId) - chairOrder(b.chairId),
    )
    .slice(0, SAME_PROVIDER_FIRST)

  const rest = findOpenSlots(day, {
    ...request,
    // Enough left over once the visit's own spot and `same` are taken out.
    limit: limit + SAME_PROVIDER_FIRST + 1,
  }).filter((slot) => notWhereItIs(slot) && !same.some(isSlot(slot)))

  return [...same, ...rest].slice(0, limit)
}

type MovedTo = { name: string; start: string; chairName: string }

export function moveToastText({ name, start, chairName }: MovedTo): string {
  return `${name}: moved to ${formatTime(start)}, ${chairName}`
}

export function moveUndoneText({ name, start, chairName }: MovedTo): string {
  return `${name}: move undone, back at ${formatTime(start)}, ${chairName}`
}
