import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import App from './App'
import { loadDb, saveDb } from './api/schedule'
import { renderWithQuery } from './test/render'
import type { Patient } from './types'

// Staff tell patients apart, and check who someone is, by name and date of
// birth. Jon Kim was born 12/05/1984: 41 on the demo day (Nov 17, 2026).
describe("a patient's date of birth on the board", () => {
  afterEach(() => {
    window.history.replaceState(null, '', '/')
  })

  it('is on the visit card in the schedule, and in its name', async () => {
    renderWithQuery(<App />)
    const card = await screen.findByRole('button', {
      name: /^Jon Kim, Arrived, DOB 12\/05\/1984 \(41\), /,
    })
    expect(card).toHaveTextContent('DOB 12/05/1984 (41)')
  })

  it('follows the name in the check-in drawer', async () => {
    const user = userEvent.setup()
    renderWithQuery(<App />)
    await user.click(await screen.findByRole('button', { name: /^Jon Kim,/ }))

    // The drawer is still named for the patient alone.
    const dialog = screen.getByRole('dialog', { name: 'Jon Kim' })
    expect(within(dialog).getByText('DOB 12/05/1984 (41)')).toBeInTheDocument()
  })

  it('is on the Patient flow card', async () => {
    const user = userEvent.setup()
    renderWithQuery(<App />)
    await screen.findByRole('button', { name: /^Jon Kim,/ })
    await user.click(screen.getByRole('tab', { name: /patient flow/i }))

    const arrived = screen.getByRole('region', { name: /^arrived/i })
    expect(arrived).toHaveTextContent('DOB 12/05/1984 (41)')
    // The button that opens the drawer is still just the name.
    expect(
      within(arrived).getByRole('button', { name: 'Jon Kim' }),
    ).toBeInTheDocument()
  })

  it('says "not on file" for a patient saved before dates of birth', async () => {
    // Browser data from before this change: Jon has no dateOfBirth at all.
    const db = loadDb()
    const jon = db.patients.find((p) => p.id === 'p-jon') as Partial<Patient>
    delete jon.dateOfBirth
    saveDb(db)

    const user = userEvent.setup()
    renderWithQuery(<App />)
    await user.click(await screen.findByRole('button', { name: /^Jon Kim,/ }))
    const dialog = screen.getByRole('dialog', { name: 'Jon Kim' })
    expect(within(dialog).getByText('DOB not on file')).toBeInTheDocument()
    expect(dialog).not.toHaveTextContent(/NaN|Invalid Date/)
  })
})
