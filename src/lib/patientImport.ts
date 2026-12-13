// Reads an old system's CSV export in the browser and matches its columns to
// ours (docs/specs/patient-import.md, criteria 1 to 4). Pure functions: the
// server judges what's in the rows.

export const MAX_IMPORT_ROWS = 500

// One row of the file. `line` is where it starts in the file, counting from 1.
export type ExportRow = { line: number; values: string[]; wrongLength: boolean }

export type ReadResult =
  | { ok: true; headers: string[]; rows: ExportRow[] }
  | { ok: false; problem: string }

// Which column (counting from 0) each field comes from; null = none.
// Either firstName and lastName, or one fullName column of "Last, First".
export type ColumnMatch = {
  externalId: number | null
  firstName: number | null
  lastName: number | null
  fullName: number | null
  phone: number | null
  dateOfBirth: number | null
}

// What the server is sent for each row: the file's own text, unjudged.
export type ImportRow = {
  line: number
  externalId: string
  firstName: string
  lastName: string
  phone: string
  dateOfBirth: string
}

// ── Reading the file ──

// Excel's plain "CSV" is Windows-1252; "CSV UTF-8" and most other systems are
// UTF-8. Accented Windows-1252 text is almost never valid UTF-8, so try that
// first and fall back. TextDecoder drops a byte-order mark.
function decode(bytes: Uint8Array): string {
  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(bytes)
  } catch {
    return new TextDecoder('windows-1252').decode(bytes)
  }
}

type CsvRecord = { line: number; values: string[] }

// The records of a CSV file, or null if a quote is never closed.
function parseCsv(text: string): CsvRecord[] | null {
  const records: CsvRecord[] = []
  let values: string[] = []
  let value = ''
  let quoted = false
  let line = 1
  let startLine = 1

  const endRecord = () => {
    records.push({ line: startLine, values: [...values, value] })
    values = []
    value = ''
  }

  for (let i = 0; i < text.length; i++) {
    const char = text[i]
    if (quoted) {
      if (char === '"' && text[i + 1] === '"') {
        value += '"'
        i++
      } else if (char === '"') {
        quoted = false
      } else {
        if (char === '\n') line++
        value += char
      }
    } else if (char === '"' && value === '') {
      quoted = true
    } else if (char === ',') {
      values.push(value)
      value = ''
    } else if (char === '\n' || char === '\r') {
      if (char === '\r' && text[i + 1] === '\n') i++
      endRecord()
      line++
      startLine = line
    } else {
      value += char
    }
  }
  if (quoted) return null
  if (value !== '' || values.length > 0) endRecord()
  return records
}

export function readExport(bytes: Uint8Array): ReadResult {
  const problem = (text: string): ReadResult => ({ ok: false, problem: text })

  const parsed = parseCsv(decode(bytes))
  if (!parsed) {
    return problem(
      'This file has a quote (") that never closes, so its rows can’t be told apart. Export it again.',
    )
  }
  // Blank lines, and the rows of bare commas Excel leaves at the end.
  const records = parsed.filter((r) => r.values.some((v) => v.trim() !== ''))
  if (records.length === 0) return problem('This file is empty.')

  const [header, ...body] = records
  const headers = header.values.map((h) => h.trim())
  const seen = new Set<string>()
  for (const name of headers.map((h) => h.toLowerCase()).filter(Boolean)) {
    if (seen.has(name)) {
      return problem(
        `Two columns are called "${name}". Rename one, then try again.`,
      )
    }
    seen.add(name)
  }
  if (body.length === 0) {
    return problem('This file has column names but no patients.')
  }
  if (body.length > MAX_IMPORT_ROWS) {
    return problem(
      `This file has ${body.length} patients. Import up to ${MAX_IMPORT_ROWS} at a time.`,
    )
  }
  return {
    ok: true,
    headers,
    rows: body.map((r) => ({
      ...r,
      wrongLength: r.values.length !== headers.length,
    })),
  }
}

// ── Matching columns ──

// Header names that mean each field, as lower-case letters and digits only, the
// likeliest first. A name that could mean something else ("Account", which is
// often the family's) is left out: the person picks it.
const KNOWN_NAMES: Record<keyof ColumnMatch, string[]> = {
  externalId: [
    ...['patientid', 'ptid', 'patid', 'patientnumber', 'patientno', 'patnum'],
    ...['chartnumber', 'chartno', 'chartid', 'id'],
  ],
  firstName: [
    ...['firstname', 'first', 'fname', 'givenname'],
    ...['patientfirstname', 'ptfirstname', 'ptfirst', 'ptfname'],
  ],
  lastName: [
    ...['lastname', 'last', 'lname', 'surname', 'familyname'],
    ...['patientlastname', 'ptlastname', 'ptlast', 'ptlname'],
  ],
  fullName: ['patientname', 'ptname', 'fullname', 'name', 'patient'],
  phone: [
    ...['phone', 'phonenumber', 'primaryphone', 'telephone'],
    ...['cellphone', 'cell', 'mobilephone', 'mobile', 'wirelessphone'],
    ...['homephone', 'homeph', 'hmphone'],
  ],
  dateOfBirth: [
    ...['dateofbirth', 'dob', 'birthdate', 'birthday'],
    ...['patientdob', 'ptdob'],
  ],
}

export function matchColumns(headers: string[]): ColumnMatch {
  const names = headers.map((h) => h.toLowerCase().replace(/[^a-z0-9]/g, ''))
  const find = (field: keyof ColumnMatch) => {
    const known = KNOWN_NAMES[field].find((name) => names.includes(name))
    return known === undefined ? null : names.indexOf(known)
  }
  const firstName = find('firstName')
  const lastName = find('lastName')
  return {
    externalId: find('externalId'),
    firstName,
    lastName,
    fullName: firstName === null && lastName === null ? find('fullName') : null,
    phone: find('phone'),
    dateOfBirth: find('dateOfBirth'),
  }
}

// Why these columns can't be used yet, or null if they can.
export function matchProblem(match: ColumnMatch): string | null {
  if (match.externalId === null) {
    return 'Choose the column with the old system’s patient ID.'
  }
  if (
    match.fullName === null &&
    (match.firstName === null || match.lastName === null)
  ) {
    return 'Choose the first and last name columns, or one full name column.'
  }
  if (match.phone === null) return 'Choose the phone column.'
  const used = Object.values(match).filter((column) => column !== null)
  if (new Set(used).size < used.length) {
    return 'Two fields use the same column. Choose a different one for each.'
  }
  return null
}

// The named columns no field uses, so the person sees what's left behind.
export function unusedColumns(headers: string[], match: ColumnMatch): string[] {
  const used = new Set(Object.values(match))
  return headers.filter((name, column) => name !== '' && !used.has(column))
}

// ── The rows to send ──

export function toImportRows(
  rows: ExportRow[],
  match: ColumnMatch,
): ImportRow[] {
  return rows.map(({ line, values }) => {
    const value = (column: number | null) =>
      column === null ? '' : (values[column] ?? '').trim()
    let firstName = value(match.firstName)
    let lastName = value(match.lastName)
    if (match.fullName !== null) {
      // "Last, First". With no comma, which word is the last name is a guess,
      // so the first name stays blank and the server asks for it.
      const [last, ...rest] = value(match.fullName).split(',')
      lastName = last.trim()
      firstName = rest.join(',').trim()
    }
    return {
      line,
      externalId: value(match.externalId),
      firstName,
      lastName,
      phone: value(match.phone),
      dateOfBirth: value(match.dateOfBirth),
    }
  })
}
