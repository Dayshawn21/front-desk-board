import { describe, expect, it } from 'vitest'
import {
  type ColumnMatch,
  matchColumns,
  matchProblem,
  MAX_IMPORT_ROWS,
  readExport,
  toImportRows,
  unusedColumns,
} from './patientImport'

// Reading an old system's CSV export in the browser (docs/specs/patient-import.md,
// criteria 1 to 4). The server judges what's in the rows. All data is made up.

const utf8 = (text: string) => new TextEncoder().encode(text)

function read(text: string) {
  const result = readExport(utf8(text))
  if (!result.ok) throw new Error(result.problem)
  return result
}

const problem = (bytes: Uint8Array) => {
  const result = readExport(bytes)
  return result.ok ? null : result.problem
}

describe('reading a CSV export', () => {
  it('keeps quoted commas, doubled quotes and line breaks in their column', () => {
    const { headers, rows } = read(
      'ID,Name,Notes\n1,"Novak, Zelda","Says ""hi"""\n2,Larkin,"two\nlines"\n3,Hart,x\n',
    )
    expect(headers).toEqual(['ID', 'Name', 'Notes'])
    expect(rows.map((r) => r.values)).toEqual([
      ['1', 'Novak, Zelda', 'Says "hi"'],
      ['2', 'Larkin', 'two\nlines'],
      ['3', 'Hart', 'x'],
    ])
    // The line each row starts on in the file, for "line 5 needs fixing".
    expect(rows.map((r) => r.line)).toEqual([2, 3, 5])
  })

  it.each([
    ['Windows line endings', 'ID,Last\r\n1,Novak\r\n'],
    ['no line ending at the end', 'ID,Last\n1,Novak'],
    ['a byte-order mark', '﻿ID,Last\n1,Novak\n'],
    ['blank lines', '\nID,Last\n\n1,Novak\n\n\n'],
    ["Excel's empty rows", 'ID,Last\n1,Novak\n,\n,\n'],
    ['every value quoted', '﻿"ID","Last"\r\n"1","Novak"\r\n'],
  ])('reads a file with %s', (_, text) => {
    const { headers, rows } = read(text)
    expect(headers).toEqual(['ID', 'Last'])
    expect(rows.map((r) => r.values)).toEqual([['1', 'Novak']])
  })

  it('reads accents from UTF-8 and from Windows-1252', () => {
    expect(read('ID,First\n1,José\n').rows[0].values[1]).toBe('José')

    const windows = Uint8Array.from('ID,First\n1,José\n', (c) =>
      c.charCodeAt(0),
    )
    const result = readExport(windows)
    expect(result.ok && result.rows[0].values[1]).toBe('José')
  })

  it('marks a row with too many or too few values', () => {
    const { rows } = read('ID,Last\n1,Novak\n2\n3,Hart,extra\n')
    expect(rows.map((r) => r.wrongLength)).toEqual([false, true, true])
  })

  it('says what is wrong with a file it cannot use', () => {
    expect(problem(utf8(''))).toMatch(/empty/i)
    expect(problem(utf8('\n\n'))).toMatch(/empty/i)
    expect(problem(utf8('ID,Last\n'))).toMatch(/no patients/i)
    expect(problem(utf8('ID,Phone, phone\n1,2,3\n'))).toMatch(/"phone"/i)
    expect(problem(utf8('ID,Last\n1,"Novak\n2,Hart\n'))).toMatch(/quote/i)
  })

  it('takes 500 rows and no more', () => {
    const file = (count: number) =>
      utf8(
        'ID,Last\n' +
          Array.from({ length: count }, (_, i) => `${i},Novak\n`).join(''),
      )
    expect(MAX_IMPORT_ROWS).toBe(500)
    expect(problem(file(500))).toBeNull()
    expect(problem(file(501))).toMatch(/500/)
  })
})

describe('matching columns', () => {
  it('knows common names, whatever the case and punctuation', () => {
    expect(
      matchColumns(['Patient ID', 'PT_LNAME', 'pt-fname', 'Home Ph', 'D.O.B.']),
    ).toEqual({
      externalId: 0,
      lastName: 1,
      firstName: 2,
      phone: 3,
      dateOfBirth: 4,
      fullName: null,
    })
  })

  it('leaves unknown headers unmatched', () => {
    expect(matchColumns(['Ref', 'Guarantor', 'Emergency Phone'])).toEqual({
      externalId: null,
      lastName: null,
      firstName: null,
      phone: null,
      dateOfBirth: null,
      fullName: null,
    })
  })

  it('uses a single name column only when first and last are missing', () => {
    expect(matchColumns(['ID', 'Patient Name']).fullName).toBe(1)
    expect(
      matchColumns(['Patient Name', 'First Name', 'Last Name']),
    ).toMatchObject({ fullName: null, firstName: 1, lastName: 2 })
  })

  it('lists the columns that will not be imported', () => {
    const headers = ['ID', 'First', 'Last', 'Phone', 'DOB', 'Balance', 'Plan']
    expect(unusedColumns(headers, matchColumns(headers))).toEqual([
      'Balance',
      'Plan',
    ])
  })

  it('needs the required fields, each from its own column', () => {
    const full: ColumnMatch = {
      externalId: 0,
      firstName: 1,
      lastName: 2,
      fullName: null,
      phone: 3,
      dateOfBirth: null, // optional
    }
    expect(matchProblem(full)).toBeNull()
    expect(matchProblem({ ...full, phone: null })).toMatch(/phone/i)
    expect(matchProblem({ ...full, externalId: null })).toMatch(/ID/)
    expect(matchProblem({ ...full, lastName: null })).toMatch(/name/i)
    expect(
      matchProblem({ ...full, firstName: null, lastName: null, fullName: 1 }),
    ).toBeNull()
    expect(matchProblem({ ...full, phone: 0 })).toMatch(/same column/i)
  })
})

describe('turning the file into rows to send', () => {
  it('takes each field from its column, and blank for an unmatched one', () => {
    const { headers, rows } = read(
      'First,Last,ID,Phone\nZelda,Novak,1,555-0170\n',
    )
    expect(toImportRows(rows, matchColumns(headers))).toEqual([
      {
        line: 2,
        externalId: '1',
        firstName: 'Zelda',
        lastName: 'Novak',
        phone: '555-0170',
        dateOfBirth: '',
      },
    ])
  })

  it('splits "Last, First", and leaves the first name blank without a comma', () => {
    const { headers, rows } = read(
      'ID,Name,Phone\n1,"Novak, Zelda May",5\n2,Yusuf Larkin,5\n',
    )
    const sent = toImportRows(rows, matchColumns(headers))
    expect(sent[0]).toMatchObject({ lastName: 'Novak', firstName: 'Zelda May' })
    // "Yusuf Larkin" could be split either way round, so a person does it.
    expect(sent[1]).toMatchObject({ lastName: 'Yusuf Larkin', firstName: '' })
  })
})
