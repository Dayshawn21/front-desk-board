// Reads an old system's CSV export in the browser and matches its columns to
// ours (docs/specs/patient-import.md, criteria 1 to 4). Pure functions: the
// server judges what's in the rows.

export const MAX_IMPORT_ROWS = 0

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

const notBuilt = (): never => {
  throw new Error('Not built yet: docs/specs/patient-import.md')
}

export const readExport = (_bytes: Uint8Array): ReadResult => notBuilt()
export const matchColumns = (_headers: string[]): ColumnMatch => notBuilt()
export const matchProblem = (_match: ColumnMatch): string | null => notBuilt()
export const unusedColumns = (
  _headers: string[],
  _match: ColumnMatch,
): string[] => notBuilt()
export const toImportRows = (
  _rows: ExportRow[],
  _match: ColumnMatch,
): ImportRow[] => notBuilt()
