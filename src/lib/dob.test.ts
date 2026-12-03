import { describe, expect, it } from 'vitest'
import { ageOn, dobProblem, formatDob, formatDobDate } from './dob'

// Dates of birth are "YYYY-MM-DD" strings (no time, so no time zone to
// shift them a day), and ages are counted on the practice's "today".
describe('date of birth', () => {
  it('shows the date US-style, with the age', () => {
    expect(formatDob('1988-03-14', '2026-11-17')).toBe('DOB 03/14/1988 (38)')
    expect(formatDobDate('1969-01-30')).toBe('01/30/1969')
  })

  it('counts the birthday itself, not the day after', () => {
    expect(ageOn('1992-11-17', '2026-11-17')).toBe(34)
    expect(ageOn('1992-11-18', '2026-11-17')).toBe(33)
    expect(ageOn('1992-11-16', '2026-11-17')).toBe(34)
    expect(ageOn('2026-11-17', '2026-11-17')).toBe(0)
  })

  it('moves a Feb 29 birthday to Mar 1 in other years', () => {
    expect(ageOn('2008-02-29', '2027-02-28')).toBe(18)
    expect(ageOn('2008-02-29', '2027-03-01')).toBe(19)
    expect(ageOn('2008-02-29', '2028-02-29')).toBe(20)
  })

  it('says "not on file" rather than breaking when there is none', () => {
    expect(formatDob(null, '2026-11-17')).toBe('DOB not on file')
    expect(formatDob(undefined, '2026-11-17')).toBe('DOB not on file')
    expect(formatDob('not a date', '2026-11-17')).toBe('DOB not on file')
    expect(formatDobDate(null)).toBe('Not on file')
  })

  it.each([
    ['1988-03-14', null],
    ['2026-11-17', null], // born today
    ['1906-11-17', null], // 120 today
    ['', 'Enter your date of birth.'],
    ['2026-02-30', 'Enter your date of birth.'], // no such day
    ['1988-3-14', 'Enter your date of birth.'], // not YYYY-MM-DD
    ['2026-11-18', 'Enter your date of birth.'], // tomorrow
    ['1906-11-16', 'Enter your date of birth.'], // over 120
  ])('checks a date of birth typed at sign-up: %s', (dob, problem) => {
    expect(dobProblem(dob, '2026-11-17')).toBe(problem)
  })
})
