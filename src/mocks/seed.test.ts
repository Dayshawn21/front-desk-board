import { describe, expect, it } from 'vitest'
import { dobProblem } from '../lib/dob'
import { DEMO_DATE } from '../config'
import { patients } from './seed'

// The same table is checked against the C# seed in
// backend/tests/FrontDesk.Api.Tests/Domain/SeedTests.cs, so the board shows
// the same dates of birth on the mock and on the real API.
export const seedDobs: Record<string, string> = {
  'p-ana': '1988-03-14',
  'p-marcus': '1975-08-02',
  'p-grace': '1992-11-17', // birthday on the demo day
  'p-owen': '1969-01-30',
  'p-priya': '1990-06-21',
  'p-jon': '1984-12-05',
  'p-lena': '2015-04-09', // a child
  'p-sam': '1958-09-12',
  'p-tomas': '1979-02-28',
  'p-nia': '2001-07-19',
  'p-ravi': '1966-10-03',
  'p-jade': '1996-05-25',
  'p-elena': '1983-11-18', // birthday the day after the demo day
  'p-dev': '1972-03-08',
  'p-marta': '1950-12-31',
  'p-hana': '1987-09-29',
  'p-luis': '1961-06-14',
  'p-beth': '2008-02-29', // a leap-day birthday
  'p-kofi': '1993-01-11',
  'p-iris': '1999-08-08',
}

describe('seed patients', () => {
  it('every patient has a date of birth', () => {
    for (const patient of patients) {
      expect(dobProblem(patient.dateOfBirth ?? '', DEMO_DATE), patient.id).toBe(
        null,
      )
    }
    expect(
      Object.fromEntries(patients.map((p) => [p.id, p.dateOfBirth])),
    ).toEqual(seedDobs)
  })
})
