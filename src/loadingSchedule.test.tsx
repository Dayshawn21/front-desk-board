import { act, render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

// The schedule's loading message. With the C# API (on a free host that
// sleeps), a slow first load explains itself; with the in-browser mock it
// never needs to.

const api = vi.hoisted(() => ({ usesServer: true }))
vi.mock('./api/staffApi', () => ({
  get usesServer() {
    return api.usesServer
  },
}))

const { LoadingSchedule, WAKING_AFTER_MS } =
  await import('./components/LoadingSchedule')

describe('LoadingSchedule', () => {
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => {
    vi.useRealTimers()
    api.usesServer = true
  })

  it('says it is loading, then that the server is waking up', () => {
    render(<LoadingSchedule />)
    expect(screen.getByRole('status')).toHaveTextContent('Loading schedule…')

    act(() => vi.advanceTimersByTime(WAKING_AFTER_MS))
    expect(screen.getByRole('status')).toHaveTextContent(
      'Waking up the server…',
    )
  })

  it('never mentions a server when the board uses the in-browser mock', () => {
    api.usesServer = false
    render(<LoadingSchedule />)

    act(() => vi.advanceTimersByTime(WAKING_AFTER_MS * 10))
    expect(screen.getByRole('status')).toHaveTextContent('Loading schedule…')
  })
})
