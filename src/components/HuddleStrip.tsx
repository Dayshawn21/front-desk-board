import { formatCents } from '../lib/billing'
import { huddleSummary } from '../lib/huddle'
import { formatDuration } from '../lib/time'
import type { ScheduleDay } from '../types'

// The morning huddle at the top of the schedule: who's coming, who still
// needs a confirmation call, what's open to fill, and who owes money.
//
// A <dl> pairs each number with its label, so a screen reader reads
// "Not confirmed, 5" rather than a loose "5". The section is named by its
// heading, so it shows up in a screen reader's list of landmarks.
// It isn't a live region: the toast already announces each change, and
// re-reading four numbers on every save would be noise.
export function HuddleStrip({ day, now }: { day: ScheduleDay; now: string }) {
  const summary = huddleSummary(day, now)
  const openMinutes = summary.openGaps.reduce((sum, g) => sum + g.minutes, 0)
  const owedCents = summary.balanceDue.reduce((sum, b) => sum + b.cents, 0)

  const figures = [
    { label: 'Patients today', value: summary.patients, detail: null },
    {
      label: 'Not confirmed',
      value: summary.notConfirmed.length,
      detail: summary.notConfirmed.length > 0 ? 'to call' : 'all set',
    },
    {
      label: 'Open slots',
      value: summary.openGaps.length,
      detail:
        openMinutes > 0 ? `${formatDuration(openMinutes)} free from now` : null,
    },
    {
      label: 'Balance due',
      value: summary.balanceDue.length,
      detail: owedCents > 0 ? `${formatCents(owedCents)} owed` : null,
    },
  ]

  return (
    <section
      aria-labelledby="huddle-heading"
      className="flex flex-wrap items-center gap-x-6 gap-y-2 rounded-lg border border-slate-200 bg-white px-4 py-3"
    >
      <h2 id="huddle-heading" className="text-sm font-semibold">
        Morning huddle
      </h2>
      <dl className="flex flex-wrap gap-x-6 gap-y-2 text-sm">
        {figures.map(({ label, value, detail }) => (
          // Label then number, on screen and in the DOM alike (the same as
          // Today's billing), so what's seen and what's heard match.
          <div key={label} className="flex items-baseline gap-2">
            <dt className="text-slate-700">{label}</dt>
            <dd className="flex items-baseline gap-1.5">
              <span className="text-lg font-semibold tabular-nums">
                {value}
              </span>
              {detail && (
                <span className="text-xs text-slate-600">{detail}</span>
              )}
            </dd>
          </div>
        ))}
      </dl>
    </section>
  )
}
