import { describe, expect, it } from 'vitest'
import type { Role } from '../types'
import { roleLabel } from './display'
import { can, type Permission, PERMISSIONS } from './permissions'

const ROLES = Object.keys(roleLabel) as Role[]

// The full matrix: every role × every permission. This table IS the spec.
const matrix: [Role, Permission, boolean][] = [
  ['front-desk', 'confirm', true],
  ['front-desk', 'check-in', true],
  ['front-desk', 'seat', false],
  ['front-desk', 'check-out', true],
  ['front-desk', 'reopen-checkout', false],
  ['front-desk', 'edit-checklist', true],
  ['front-desk', 'switch-practice', false],
  ['front-desk', 'book', true],
  ['front-desk', 'cancel', true],
  ['front-desk', 'no-show', true],
  ['front-desk', 'move', true],
  ['front-desk', 'record-payment', true],
  ['front-desk', 'view-day-totals', false],
  ['front-desk', 'import-patients', false],

  ['provider', 'confirm', false],
  ['provider', 'check-in', false],
  ['provider', 'seat', true],
  ['provider', 'check-out', false],
  ['provider', 'reopen-checkout', false],
  ['provider', 'edit-checklist', false],
  ['provider', 'switch-practice', false],
  ['provider', 'book', false],
  ['provider', 'cancel', false],
  ['provider', 'no-show', false],
  ['provider', 'move', false],
  ['provider', 'record-payment', false],
  ['provider', 'view-day-totals', false],
  ['provider', 'import-patients', false],

  ['office-manager', 'confirm', true],
  ['office-manager', 'check-in', true],
  ['office-manager', 'seat', true],
  ['office-manager', 'check-out', true],
  ['office-manager', 'reopen-checkout', true],
  ['office-manager', 'edit-checklist', true],
  ['office-manager', 'switch-practice', true],
  ['office-manager', 'book', true],
  ['office-manager', 'cancel', true],
  ['office-manager', 'no-show', true],
  ['office-manager', 'move', true],
  ['office-manager', 'record-payment', true],
  ['office-manager', 'view-day-totals', true],
  ['office-manager', 'import-patients', true],
]

describe('can', () => {
  // Guards the table itself: adding a role or permission without test rows fails here.
  it('has exactly one row for every role × permission pair', () => {
    const pairs = matrix.map(([role, permission]) => `${role}:${permission}`)
    expect(new Set(pairs).size).toBe(pairs.length) // no duplicates
    expect(pairs).toHaveLength(ROLES.length * PERMISSIONS.length)
  })

  it.each(matrix)('%s → %s → %s', (role, permission, expected) => {
    expect(can(role, permission)).toBe(expected)
  })
})
