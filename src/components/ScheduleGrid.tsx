import { formatDob } from '../lib/dob'
import { labelCoveredByNow } from '../lib/nowLine'
import { cancelReasonLabel, statusStyle, typeLabel } from '../lib/display'
import { assignLanes } from '../lib/lanes'
import { findConflicts } from '../lib/overlap'
import {
  formatDuration,
  formatTime,
  formatTimeRange,
  toClock,
  toMinutes,
} from '../lib/time'
import { minutesLate } from '../lib/workflow'
import type { Appointment, AppointmentStatus, ScheduleDay } from '../types'
import { useState } from 'react'
import { PHONE_QUERY, useMediaQuery } from '../hooks/useMediaQuery'
import { LateNote } from './LateNote'
import { Segmented } from './Segmented'

const SLOT_MINUTES = 15
// Shortest visit whose card fits the Confirm row (24px button + 4px) under
// the name, date of birth and visit type (about 62px). A 30-minute card has
// about 58px inside its border, so the row would squeeze the details to
// nothing; 45 minutes has about 90px. e2e/huddle.e2e.ts measures it.
const CONFIRM_MIN_MINUTES = 45
const ROW_PX = 32
const HEADER_PX = 48

type ScheduleGridProps = {
  day: ScheduleDay
  now?: string
  onSelectAppointment?: (id: string) => void
  // When set, empty future spots can be clicked to start a booking there.
  onSelectSlot?: (chairId: string, time: string) => void
  // When set (the role may confirm), unconfirmed cards get a Confirm button.
  onConfirm?: (id: string) => void
  savingId?: string | null // the visit being saved, so its button waits
}

export function ScheduleGrid({
  day,
  now,
  onSelectAppointment,
  onSelectSlot,
  onConfirm,
  savingId = null,
}: ScheduleGridProps) {
  const open = toMinutes(day.practice.openTime)
  const close = toMinutes(day.practice.closeTime)
  const slotCount = (close - open) / SLOT_MINUTES

  // CSS grid lines start at 1, and row 1 is the chair header, so slot 0 is row 2.
  const rowFor = (minutes: number) => (minutes - open) / SLOT_MINUTES + 2

  const patientsById = new Map(day.patients.map((p) => [p.id, p]))
  const chairsById = new Map(day.chairs.map((c) => [c.id, c]))

  // On a phone, one chair at a time (a switcher picks which), so the time
  // column stays in view and nothing scrolls sideways. If the picked chair
  // isn't in this practice (after a switch), fall back to the first.
  const isPhone = useMediaQuery(PHONE_QUERY)
  const [pickedChairId, setPickedChairId] = useState(day.chairs[0]?.id ?? '')
  const pickedChair =
    day.chairs.find((c) => c.id === pickedChairId) ?? day.chairs[0]
  const shownChairs = isPhone && pickedChair ? [pickedChair] : day.chairs
  const columnByChair = new Map(shownChairs.map((c, i) => [c.id, i + 2]))
  const apptsById = new Map(day.appointments.map((a) => [a.id, a]))

  // Cancelled visits leave the grid so their time shows as open; they're
  // listed above it instead. (The record still exists.)
  const active = day.appointments.filter((a) => a.status !== 'cancelled')
  const cancelled = day.appointments.filter((a) => a.status === 'cancelled')

  const conflicts = findConflicts(active)
  const lanes = assignLanes(active)

  const patientName = (patientId: string) => {
    const p = patientsById.get(patientId)
    return p ? `${p.firstName} ${p.lastName}` : 'Unknown patient'
  }

  // One entry per conflicting pair (skip the mirror entry B→A).
  const conflictPairs = [...conflicts.entries()].flatMap(([id, others]) =>
    others
      .filter((otherId) => id < otherId)
      .map((otherId) => ({
        a: apptsById.get(id)!,
        b: apptsById.get(otherId)!,
      })),
  )

  // A patient's name that opens their visit (banner and lists above the grid).
  const visitLink = (appt: Appointment, text = patientName(appt.patientId)) =>
    onSelectAppointment ? (
      <button
        type="button"
        onClick={() => onSelectAppointment(appt.id)}
        className="font-semibold underline decoration-1 underline-offset-2 hover:decoration-2"
      >
        {text}
      </button>
    ) : (
      <span className="font-semibold">{text}</span>
    )

  const statusKey = [
    'scheduled',
    'confirmed',
    'arrived',
    'in-chair',
    'completed',
    'no-show',
  ] as const

  const nowMinutes = now ? toMinutes(now) : null
  const showNow =
    nowMinutes !== null && nowMinutes >= open && nowMinutes <= close

  return (
    <div className="flex flex-col gap-3">
      {conflictPairs.length > 0 && (
        <div
          role="status"
          className="flex flex-col gap-1 rounded-lg border border-red-200 bg-red-50 px-4 py-3 text-sm text-red-800"
        >
          <p className="font-semibold">
            {conflictPairs.length === 1
              ? '1 scheduling conflict'
              : `${conflictPairs.length} scheduling conflicts`}
          </p>
          {conflictPairs.map(({ a, b }) => (
            <p key={`${a.id}-${b.id}`}>
              {chairsById.get(a.chairId)?.name ?? 'Unknown chair'}:{' '}
              {visitLink(a)} ({formatTimeRange(a.start, a.end)}) overlaps{' '}
              {visitLink(b)} ({formatTimeRange(b.start, b.end)})
            </p>
          ))}
        </div>
      )}

      <div className="flex flex-wrap items-center justify-between gap-x-6 gap-y-2">
        {cancelled.length > 0 ? (
          <p className="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm text-slate-600">
            <span className="font-medium text-slate-700">Cancelled today:</span>{' '}
            {cancelled.map((a) => {
              const reason = a.cancelReason
                ? `, ${cancelReasonLabel[a.cancelReason].toLowerCase()}`
                : ''
              return (
                <span key={a.id}>
                  {visitLink(
                    a,
                    `${patientName(a.patientId)} (${formatTime(a.start)}${reason})`,
                  )}{' '}
                </span>
              )
            })}
          </p>
        ) : (
          <span />
        )}
        {/* What the card colours mean (the cards also say it in words). */}
        <ul
          aria-label="Status key"
          className="flex flex-wrap gap-x-3 gap-y-1 text-xs text-slate-600"
        >
          {statusKey.map((status) => (
            <li key={status} className="flex items-center gap-1.5">
              <span
                aria-hidden="true"
                className={`size-3 rounded-sm border ${statusStyle[status].card}`}
              />
              <StatusIcon status={status} />
              {statusStyle[status].label}
            </li>
          ))}
        </ul>
      </div>

      {isPhone && pickedChair && (
        <Segmented
          legend="Chair"
          hideLegend
          options={day.chairs.map((c) => ({ value: c.id, label: c.name }))}
          value={pickedChair.id}
          onChange={setPickedChairId}
        />
      )}

      <div className="overflow-x-auto rounded-xl border border-slate-200 bg-white">
        <div
          className={`relative grid ${isPhone ? '' : 'min-w-160'}`}
          style={{
            gridTemplateColumns: `64px repeat(${shownChairs.length}, minmax(160px, 1fr))`,
            gridTemplateRows: `${HEADER_PX}px repeat(${slotCount}, ${ROW_PX}px)`,
          }}
        >
          {/* Chair headers + vertical lane lines */}
          {shownChairs.map((chair, i) => (
            <div key={chair.id} className="contents">
              <div
                className="flex flex-col justify-center border-b border-l border-slate-200 px-2.5 py-1.5"
                style={{ gridColumn: i + 2, gridRow: 1 }}
              >
                <span className="text-sm font-semibold">{chair.name}</span>
                <span className="text-xs text-slate-600">{chair.provider}</span>
              </div>
              <div
                aria-hidden="true"
                className="border-l border-slate-200"
                style={{ gridColumn: i + 2, gridRow: '2 / -1' }}
              />
            </div>
          ))}

          {/* Horizontal slot lines + time labels */}
          {Array.from({ length: slotCount }, (_, i) => {
            const minutes = open + i * SLOT_MINUTES
            return (
              <div key={minutes} className="contents">
                <div
                  aria-hidden="true"
                  className={
                    minutes % 60 === 0
                      ? 'border-t border-slate-200'
                      : 'border-t border-slate-100'
                  }
                  style={{ gridColumn: '1 / -1', gridRow: i + 2 }}
                />
                <div
                  // Hidden under the now marker, which says the time itself.
                  className={`pt-0.5 pr-2 text-right text-xs text-slate-600 tabular-nums ${
                    showNow && labelCoveredByNow(minutes, nowMinutes)
                      ? 'invisible'
                      : ''
                  }`}
                  style={{ gridColumn: 1, gridRow: i + 2 }}
                >
                  {minutes % 30 === 0 ? formatTime(minutes) : ''}
                </div>
              </div>
            )
          })}

          {/* Click targets for booking. Mouse and touch only: they're hidden
              from screen readers and not in the Tab order (100+ stops would
              bury the visits). Keyboard users book with "New appointment".
              Cards render after these, so a visit always wins the click. */}
          {onSelectSlot &&
            shownChairs.flatMap((chair, c) =>
              Array.from({ length: slotCount }, (_, i) => {
                const minutes = open + i * SLOT_MINUTES
                if (nowMinutes !== null && minutes < nowMinutes) return null
                const time = toClock(minutes)
                return (
                  <div
                    key={`${chair.id}-${time}`}
                    data-testid={`slot-${chair.id}-${time}`}
                    aria-hidden="true"
                    onClick={() => onSelectSlot(chair.id, time)}
                    className="group cursor-pointer hover:bg-teal-50"
                    style={{ gridColumn: c + 2, gridRow: i + 2 }}
                  >
                    <span className="hidden px-2 text-[11px] leading-8 font-medium text-teal-800 group-hover:block">
                      + Book {formatTime(minutes)}
                    </span>
                  </div>
                )
              }),
            )}

          {/* Appointment cards */}
          {active.map((appt) => {
            const patient = patientsById.get(appt.patientId)
            const column = columnByChair.get(appt.chairId)
            if (!patient || !column) return null // skip rows that point at missing data

            const status = statusStyle[appt.status]
            const start = toMinutes(appt.start)
            const end = toMinutes(appt.end)
            const name = `${patient.firstName} ${patient.lastName}`
            const dob = formatDob(patient.dateOfBirth, day.date)
            const hasConflict = conflicts.has(appt.id)
            const late = now ? minutesLate(appt, now) : null
            const { lane, laneCount } = lanes.get(appt.id) ?? {
              lane: 0,
              laneCount: 1,
            }

            // The Confirm button takes a row of its own, so only cards with
            // room for it and the patient's details get one; shorter visits
            // are confirmed from their drawer (see CONFIRM_MIN_MINUTES).
            const showConfirm =
              onConfirm !== undefined &&
              appt.status === 'scheduled' &&
              end - start >= CONFIRM_MIN_MINUTES

            return (
              // The wrapper is the visible card. The card itself and the
              // Confirm button are siblings inside it: a button can't hold
              // another button (invalid HTML, and screen readers can't
              // reach the inner one reliably).
              <div
                key={appt.id}
                data-visit={appt.id}
                className={`relative z-10 my-0.5 flex min-w-0 flex-col rounded-lg border ${status.card} ${hasConflict ? 'ring-2 ring-red-600' : ''}`}
                style={{
                  gridColumn: column,
                  gridRow: `${rowFor(start)} / ${rowFor(end)}`,
                  justifySelf: 'start',
                  width: `calc(${100 / laneCount}% - 4px)`,
                  marginLeft: `calc(${(100 * lane) / laneCount}% + 2px)`,
                }}
              >
                <button
                  onClick={() => onSelectAppointment?.(appt.id)}
                  type="button"
                  data-card-button
                  // Same words, same order as the visible card (WCAG 2.5.3,
                  // Label in Name), so voice control users can say what they
                  // see. axe checks this in e2e/a11y.e2e.ts.
                  aria-label={`${name}, ${status.label}, ${dob}, ${typeLabel[appt.type]}, ${formatTime(start)} to ${formatTime(end)}${late ? `, Late ${formatDuration(late)}` : ''}${hasConflict ? ', Overlaps another appointment' : ''}`}
                  // The card clips its own text; the wrapper doesn't clip,
                  // so the focus ring (drawn just outside) stays visible.
                  className="flex min-h-0 min-w-0 flex-1 flex-col gap-0.5 overflow-hidden rounded-lg px-2 py-1 text-left"
                >
                  <span className="flex items-center gap-1.5">
                    <span className="truncate text-[13px] font-semibold">
                      {name}
                    </span>{' '}
                    <span
                      className={`ml-auto flex shrink-0 items-center gap-0.5 rounded-full px-1.5 text-[11px] font-semibold ${status.pill}`}
                    >
                      <StatusIcon status={appt.status} />
                      {status.label}
                    </span>
                  </span>{' '}
                  <span className="truncate text-xs text-slate-700 tabular-nums">
                    {dob}
                  </span>{' '}
                  <span className="truncate text-xs text-slate-700">
                    {typeLabel[appt.type]} · {formatTime(start)} to{' '}
                    {formatTime(end)}
                  </span>{' '}
                  {late && <LateNote minutes={late} />}{' '}
                  {hasConflict && (
                    <span className="flex items-center gap-1 text-xs font-semibold text-red-700">
                      <svg
                        width="12"
                        height="12"
                        viewBox="0 0 24 24"
                        fill="none"
                        stroke="currentColor"
                        strokeWidth="2.5"
                        strokeLinecap="round"
                        strokeLinejoin="round"
                        aria-hidden="true"
                      >
                        <path d="M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z" />
                        <path d="M12 9v4" />
                      </svg>
                      Overlaps
                    </span>
                  )}
                </button>
                {showConfirm && (
                  <div className="flex shrink-0 justify-end px-1 pb-1">
                    <button
                      type="button"
                      // Starts with the visible word (Label in Name), then
                      // says whose visit, since every card has one.
                      aria-label={`Confirm ${name}, ${formatTime(start)}`}
                      disabled={savingId === appt.id}
                      onClick={(e) => {
                        // This button goes away once the visit is
                        // confirmed. Move focus to the card first, so
                        // keyboard users aren't dropped at the top of the page.
                        e.currentTarget
                          .closest('[data-visit]')
                          ?.querySelector<HTMLButtonElement>(
                            '[data-card-button]',
                          )
                          ?.focus()
                        onConfirm(appt.id)
                      }}
                      // h-6 = 24px: the WCAG 2.2 AA minimum target size.
                      className="h-6 rounded-md border border-blue-500 bg-white px-2 text-xs font-semibold text-blue-900 hover:bg-blue-50 disabled:opacity-60"
                    >
                      Confirm
                    </button>
                  </div>
                )}
              </div>
            )
          })}

          {/* "Now" line */}
          {/* Above the cards so it's never hidden, but it never takes clicks.
              Hidden from screen readers: the time is in the page header. */}
          {showNow && (
            <div
              aria-hidden="true"
              className="pointer-events-none absolute right-0 left-0 z-20 flex items-center"
              style={{
                top: HEADER_PX + ((nowMinutes - open) / SLOT_MINUTES) * ROW_PX,
              }}
            >
              <span className="-translate-y-1/2 rounded-full bg-teal-700 px-1.5 py-px text-[11px] font-semibold text-white tabular-nums">
                {formatTime(nowMinutes)}
              </span>
              <span className="h-0.5 flex-1 -translate-y-1/2 bg-teal-700" />
            </div>
          )}
        </div>
      </div>
    </div>
  )
}

// A tick for confirmed, an open circle for not confirmed: the two states
// the desk scans for, told apart by shape as well as colour (WCAG 1.4.1).
// Other statuses have no icon. Decorative: the word next to it says it.
function StatusIcon({ status }: { status: AppointmentStatus }) {
  if (status !== 'scheduled' && status !== 'confirmed') return null
  return (
    <svg
      width="10"
      height="10"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="3"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      {status === 'confirmed' ? (
        <path d="M5 12.5 10 17 19 7" />
      ) : (
        <circle cx="12" cy="12" r="8" />
      )}
    </svg>
  )
}
