import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import App from './App'
import { renderWithQuery } from './test/render'
import type { Role } from './types'

// Maple Street's seed day, at the demo clock (9:40). All data is fake.
// 15 visits, one each; 5 not confirmed (Owen, Sam, Ravi, Elena, Marta);
// 6 openings of 30 min or more after 9:45 (12h 30m in all); 4 owe money:
// Ana's unpaid cleaning ($190) and Owen, Sam and Jade from earlier visits.

async function renderAs(role: Role = 'front-desk') {
  const user = userEvent.setup()
  renderWithQuery(<App />, { role })
  await screen.findByRole('button', { name: /^jon kim,/i }) // schedule loaded
  return user
}

// The strip's figures as "label: value" text, read the way a screen reader
// pairs them: each <dt> (role "term") with the <dd> ("definition") after it.
function huddleFigures() {
  const huddle = screen.getByRole('region', { name: 'Morning huddle' })
  const terms = within(huddle).getAllByRole('term')
  const values = within(huddle).getAllByRole('definition')
  return terms.map((t, i) => `${t.textContent}: ${values[i].textContent}`)
}

describe('morning huddle', () => {
  it('sums up the day at the top of the schedule', async () => {
    await renderAs()

    expect(huddleFigures()).toEqual([
      'Patients today: 15',
      'Not confirmed: 5to call',
      'Open slots: 612h 30m free from now',
      'Balance due: 4$437.50 owed',
    ])
  })

  it('is part of the schedule view only', async () => {
    const user = await renderAs()

    await user.click(screen.getByRole('tab', { name: 'Patient flow' }))

    expect(screen.queryByRole('region', { name: 'Morning huddle' })).toBeNull()
  })

  it('shows every role the same numbers', async () => {
    await renderAs('provider')

    expect(huddleFigures()[1]).toBe('Not confirmed: 5to call')
  })
})

describe('confirmation badge', () => {
  it("names the visit's confirmation in the card's label", async () => {
    await renderAs()

    expect(
      screen.getByRole('button', {
        name: 'Owen Hart, Not confirmed, DOB 01/30/1969 (57), Filling, 11:15 AM to 12:00 PM',
      }),
    ).toBeInTheDocument()
    expect(
      screen.getByRole('button', {
        name: 'Grace Liu, Confirmed, DOB 11/17/1992 (34), Exam, 10:30 AM to 11:00 AM',
      }),
    ).toBeInTheDocument()
  })
})

describe('Confirm on the card', () => {
  it('confirms the visit, updates the huddle and says so', async () => {
    const user = await renderAs()

    await user.click(
      screen.getByRole('button', { name: 'Confirm Owen Hart, 11:15 AM' }),
    )

    expect(
      await screen.findByRole('button', { name: /^Owen Hart, Confirmed,/ }),
    ).toBeInTheDocument()
    expect(huddleFigures()[1]).toBe('Not confirmed: 4to call')
    // The toast (a status region) is how the change is announced.
    expect(screen.getByText('Owen Hart: Confirmed')).toBeInTheDocument()
  })

  it('keeps keyboard focus on the card when the button goes away', async () => {
    const user = await renderAs()
    const confirm = screen.getByRole('button', {
      name: 'Confirm Owen Hart, 11:15 AM',
    })

    confirm.focus()
    await user.keyboard('{Enter}')
    await screen.findByRole('button', { name: /^Owen Hart, Confirmed,/ })

    expect(
      screen.queryByRole('button', { name: 'Confirm Owen Hart, 11:15 AM' }),
    ).toBeNull()
    expect(document.activeElement).toBe(
      screen.getByRole('button', { name: /^Owen Hart, Confirmed,/ }),
    )
  })

  it('can be undone from the toast', async () => {
    const user = await renderAs()

    await user.click(
      screen.getByRole('button', { name: 'Confirm Sam Whitfield, 10:30 AM' }),
    )
    await screen.findByRole('button', { name: /^Sam Whitfield, Confirmed,/ })
    await user.click(
      screen.getByRole('button', { name: /^undo confirm for sam whitfield/i }),
    )

    expect(
      await screen.findByRole('button', {
        name: 'Confirm Sam Whitfield, 10:30 AM',
      }),
    ).toBeInTheDocument()
  })

  it('is only on visits that are not confirmed', async () => {
    await renderAs()

    const names = screen
      .getAllByRole('button', { name: /^Confirm / })
      .map((b) => b.getAttribute('aria-label'))
    expect(names).toEqual([
      'Confirm Owen Hart, 11:15 AM',
      'Confirm Sam Whitfield, 10:30 AM',
      'Confirm Ravi Menon, 10:15 AM',
      'Confirm Elena Park, 1:00 PM',
      'Confirm Marta Silva, 2:00 PM',
    ])
  })

  it("isn't offered to a role that can't confirm", async () => {
    await renderAs('provider')

    expect(screen.queryAllByRole('button', { name: /^Confirm / })).toEqual([])
  })
})
