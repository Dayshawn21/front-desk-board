// Dates of birth are "YYYY-MM-DD" strings: a date with no time, so there's
// no time zone to shift a birthday by a day. Ages are counted on the
// practice's "today" (the demo clock), never the real one.
// The C# API checks sign-ups the same way (PatientEndpoints.cs).

const DOB_PATTERN = /^(\d{4})-(\d{2})-(\d{2})$/

// The oldest a new patient can say they are.
export const MAX_AGE = 120

type Ymd = { year: number; month: number; day: number }

// The parts of a real calendar date, or null (2026-02-30 is null).
function parse(value: string | null | undefined): Ymd | null {
  const match = DOB_PATTERN.exec(value ?? '')
  if (!match) return null
  const [year, month, day] = match.slice(1).map(Number)
  const date = new Date(Date.UTC(year, month - 1, day))
  const real =
    date.getUTCFullYear() === year &&
    date.getUTCMonth() === month - 1 &&
    date.getUTCDate() === day
  return real ? { year, month, day } : null
}

// Whole years on `today`. A Feb 29 birthday counts from Mar 1 in other years.
export function ageOn(dob: string, today: string): number {
  const born = parse(dob)
  const now = parse(today)
  if (!born || !now) return NaN
  const hadBirthday =
    now.month > born.month || (now.month === born.month && now.day >= born.day)
  return now.year - born.year - (hadBirthday ? 0 : 1)
}

// "03/14/1988", or "Not on file".
export function formatDobDate(dob: string | null | undefined): string {
  const born = parse(dob)
  if (!born) return 'Not on file'
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${pad(born.month)}/${pad(born.day)}/${born.year}`
}

// What staff see beside a name: "DOB 03/14/1988 (38)".
export function formatDob(
  dob: string | null | undefined,
  today: string,
): string {
  if (!parse(dob)) return 'DOB not on file'
  return `DOB ${formatDobDate(dob)} (${ageOn(dob!, today)})`
}

// Why a date of birth typed at sign-up can't be used, or null if it can:
// a real date, not after today, and no more than MAX_AGE years ago.
export function dobProblem(dob: string, today: string): string | null {
  const problem = 'Enter your date of birth.'
  if (!parse(dob) || !parse(today)) return problem
  // Same-length ISO dates sort as dates, so plain string comparison works.
  if (dob > today) return problem
  const earliest = `${String(Number(today.slice(0, 4)) - MAX_AGE).padStart(4, '0')}${today.slice(4)}`
  if (dob < earliest) return problem
  return null
}
