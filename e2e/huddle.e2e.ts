import { expect, type Locator, type Page, test } from '@playwright/test'

// Fake data only. Layout checks that need a real browser: jsdom has no
// layout, so whether a card's text fits can only be measured here.

async function signInAsFrontDesk(page: Page) {
  await page.goto('/')
  await page.getByRole('button', { name: /rosa jimenez/i }).click()
  await expect(page.getByRole('button', { name: /^Jon Kim,/ })).toBeVisible()
}

// Book Ana Diaz a 30-minute exam at 11:30 in Chair 2: a new visit starts
// not confirmed, so it's the kind of card the Confirm button is for.
async function bookThirtyMinuteVisit(page: Page) {
  await page.getByRole('button', { name: 'New appointment' }).click()
  const booking = page.getByRole('dialog', { name: 'New appointment' })
  await booking.getByLabel('Patient', { exact: true }).selectOption('p-ana')
  await booking.getByRole('radio', { name: /11:30 AM.*Chair 2/ }).check()
  await booking.getByRole('button', { name: 'Book', exact: true }).click()
  await expect(booking).toBeHidden()
  return page.getByRole('button', {
    name: /^Ana Diaz, Not confirmed, DOB 03\/14\/1988 \(38\), Exam, 11:30 AM to 12:00 PM/,
  })
}

// True when the line can be read: wholly inside the card's visible box
// (the card clips what doesn't fit) and at least a line of text tall. A
// card that's too short squeezes its lines in the flex column to 0px
// rather than pushing them past the edge, so position alone isn't enough.
async function fitsInCard(card: Locator, text: string) {
  return card.evaluate((el, wanted) => {
    const box = el.getBoundingClientRect()
    const line = [...el.querySelectorAll('span')].find(
      (s) => s.textContent?.trim() === wanted,
    )
    if (!line) return false
    const r = line.getBoundingClientRect()
    return r.height >= 12 && r.top >= box.top && r.bottom <= box.bottom
  }, text)
}

test.beforeEach(async ({ page }) => {
  await signInAsFrontDesk(page)
})

// Review on #41: the Confirm row pushed the date of birth out of view on
// 30-minute cards, leaving only the name.
test("a 30-minute card keeps the patient's date of birth readable", async ({
  page,
}) => {
  const card = await bookThirtyMinuteVisit(page)
  await card.scrollIntoViewIfNeeded()

  expect(await fitsInCard(card, 'DOB 03/14/1988 (38)')).toBe(true)
})

test('a card with room for its details gets a Confirm button', async ({
  page,
}) => {
  // Owen Hart: 45 minutes, not confirmed (seed data).
  const card = page.getByRole('button', { name: /^Owen Hart, Not confirmed,/ })
  await card.scrollIntoViewIfNeeded()

  await expect(
    page.getByRole('button', { name: 'Confirm Owen Hart, 11:15 AM' }),
  ).toBeVisible()
  expect(await fitsInCard(card, 'DOB 01/30/1969 (57)')).toBe(true)
  expect(await fitsInCard(card, 'Filling · 11:15 AM to 12:00 PM')).toBe(true)
})
