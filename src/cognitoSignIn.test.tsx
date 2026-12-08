import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { ApiError } from './api/schedule'
import { renderWithQuery } from './test/render'

// Staff sign-in when the board is built with a Cognito user pool. Cognito
// itself (Amplify) is faked, and so is the API's /api/me, which says what
// role and practice the person has; the schedule comes from the mock.

const cognito = vi.hoisted(() => ({
  signInWithPassword: vi.fn(),
  setNewPassword: vi.fn(),
  sendPasswordResetCode: vi.fn(),
  resetPasswordWithCode: vi.fn(),
  getAccessToken: vi.fn(),
  getSignedInEmail: vi.fn(),
  signOutOfCognito: vi.fn(),
}))
const fetchMe = vi.hoisted(() => vi.fn())

vi.mock('./session/cognito', async (importActual) => ({
  ...(await importActual<typeof import('./session/cognito')>()),
  ...cognito,
  usesCognito: true,
}))

vi.mock('./api/staffApi', async (importActual) => ({
  ...(await importActual<typeof import('./api/staffApi')>()),
  fetchMe,
}))

const rosa = {
  id: '5c1b-sub',
  name: '5c1b-sub',
  role: 'front-desk',
  practiceId: 'maple',
}

function cognitoError(name: string) {
  const error = new Error('Cognito says no')
  error.name = name
  return error
}

beforeEach(() => {
  for (const fn of Object.values(cognito)) fn.mockReset()
  fetchMe.mockReset()
  cognito.getAccessToken.mockResolvedValue(null) // signed out
  cognito.getSignedInEmail.mockResolvedValue('rosa@example.com')
  cognito.signOutOfCognito.mockResolvedValue(undefined)
  fetchMe.mockResolvedValue(rosa)
})

async function renderSignIn() {
  renderWithQuery(<App />, { signedOut: true })
  await screen.findByRole('heading', { name: 'Sign in' })
  return userEvent.setup()
}

async function fillSignIn(
  user: ReturnType<typeof userEvent.setup>,
  password = 'Correct-horse-1',
) {
  await user.type(screen.getByLabelText('Email'), 'rosa@example.com')
  await user.type(screen.getByLabelText('Password'), password)
  await user.click(screen.getByRole('button', { name: 'Sign in' }))
}

const boardLoaded = () =>
  screen.findByRole('button', { name: /^jon kim,/i }, { timeout: 5000 })

describe('Cognito sign-in', () => {
  it('asks for an email and password instead of the demo users', async () => {
    await renderSignIn()
    expect(screen.getByLabelText('Email')).toBeInTheDocument()
    expect(screen.getByLabelText('Password')).toBeInTheDocument()
    expect(
      screen.queryByRole('button', { name: /rosa jimenez/i }),
    ).not.toBeInTheDocument()
    expect(screen.queryByText(/demo sign-in/i)).not.toBeInTheDocument()
  })

  it('signs in and opens the board with the role and practice the API gives', async () => {
    cognito.signInWithPassword.mockResolvedValue({ kind: 'done' })
    const user = await renderSignIn()
    await fillSignIn(user)

    await boardLoaded()
    expect(cognito.signInWithPassword).toHaveBeenCalledWith(
      'rosa@example.com',
      'Correct-horse-1',
    )
    expect(fetchMe).toHaveBeenCalled()
    await user.click(screen.getByRole('button', { name: /account menu/i }))
    expect(screen.getAllByText('rosa@example.com').length).toBeGreaterThan(0)
    expect(screen.getAllByText('Front desk').length).toBeGreaterThan(0)
  })

  it('has the person choose a password at first sign-in', async () => {
    cognito.signInWithPassword.mockResolvedValue({ kind: 'new-password' })
    cognito.setNewPassword.mockResolvedValue({ kind: 'done' })
    const user = await renderSignIn()
    await fillSignIn(user, 'Temp-from-email-1')

    expect(
      await screen.findByRole('heading', { name: 'Choose your password' }),
    ).toHaveFocus()
    await user.type(screen.getByLabelText('New password'), 'Mine-now-123!')
    await user.type(screen.getByLabelText('New password again'), 'Mine-now-12!')
    await user.click(
      screen.getByRole('button', { name: 'Set password and sign in' }),
    )
    expect(screen.getByRole('alert')).toHaveTextContent(/don’t match/)
    expect(cognito.setNewPassword).not.toHaveBeenCalled()

    await user.clear(screen.getByLabelText('New password again'))
    await user.type(
      screen.getByLabelText('New password again'),
      'Mine-now-123!',
    )
    await user.click(
      screen.getByRole('button', { name: 'Set password and sign in' }),
    )
    await boardLoaded()
    expect(cognito.setNewPassword).toHaveBeenCalledWith('Mine-now-123!')
  })

  it('says so when the email and password don’t match', async () => {
    cognito.signInWithPassword.mockRejectedValue(
      cognitoError('NotAuthorizedException'),
    )
    const user = await renderSignIn()
    await fillSignIn(user, 'wrong')

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /email and password don’t match/,
    )
    expect(fetchMe).not.toHaveBeenCalled()
  })

  it('turns away someone with no role or practice yet, and signs them out of Cognito', async () => {
    cognito.signInWithPassword.mockResolvedValue({ kind: 'done' })
    fetchMe.mockRejectedValue(new ApiError('Forbidden', 403))
    const user = await renderSignIn()
    await fillSignIn(user)

    expect(await screen.findByRole('alert')).toHaveTextContent(
      /no role or practice yet/,
    )
    expect(cognito.signOutOfCognito).toHaveBeenCalled()
    expect(screen.getByRole('heading', { name: 'Sign in' })).toBeInTheDocument()
  })

  it('stays signed in after a reload while the Cognito session lasts', async () => {
    cognito.getAccessToken.mockResolvedValue('a-token')
    renderWithQuery(<App />, { signedOut: true })

    expect(screen.getByRole('status')).toHaveTextContent('Signing in…')
    await boardLoaded()
    expect(cognito.signInWithPassword).not.toHaveBeenCalled()
  })

  it('shows the sign-in page after a reload once the session has ended', async () => {
    cognito.getAccessToken.mockResolvedValue(null)
    await renderSignIn()
    expect(fetchMe).not.toHaveBeenCalled()
  })

  it('signs out of Cognito from the account menu', async () => {
    cognito.signInWithPassword.mockResolvedValue({ kind: 'done' })
    const user = await renderSignIn()
    await fillSignIn(user)
    await boardLoaded()

    await user.click(screen.getByRole('button', { name: /account menu/i }))
    await user.click(screen.getByRole('button', { name: /sign out/i }))

    expect(
      await screen.findByRole('heading', { name: 'Sign in' }),
    ).toBeInTheDocument()
    expect(cognito.signOutOfCognito).toHaveBeenCalled()
  })

  it('resets a forgotten password with an emailed code', async () => {
    cognito.sendPasswordResetCode.mockResolvedValue(undefined)
    cognito.resetPasswordWithCode.mockResolvedValue(undefined)
    const user = await renderSignIn()

    await user.click(screen.getByRole('button', { name: 'Forgot password?' }))
    await user.type(screen.getByLabelText('Email'), 'rosa@example.com')
    await user.click(screen.getByRole('button', { name: 'Email me a code' }))

    expect(
      await screen.findByRole('heading', { name: 'Enter the code' }),
    ).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent(
      /if rosa@example.com has an account/i,
    )
    await user.type(screen.getByLabelText('Code'), '123456')
    await user.type(screen.getByLabelText('New password'), 'Brand-new-123!')
    await user.type(
      screen.getByLabelText('New password again'),
      'Brand-new-123!',
    )
    await user.click(screen.getByRole('button', { name: 'Change password' }))

    await waitFor(() =>
      expect(cognito.resetPasswordWithCode).toHaveBeenCalledWith(
        'rosa@example.com',
        '123456',
        'Brand-new-123!',
      ),
    )
    expect(
      await screen.findByRole('heading', { name: 'Sign in' }),
    ).toBeInTheDocument()
    expect(screen.getByRole('status')).toHaveTextContent(/password changed/i)
  })
})
