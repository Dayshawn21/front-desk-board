import {
  type FormEvent,
  type ReactNode,
  type RefObject,
  useEffect,
  useId,
  useState,
} from 'react'
import { ApiError } from '../api/schedule'
import {
  resetPasswordWithCode,
  sendPasswordResetCode,
  setNewPassword,
  signInErrorMessage,
  signInWithPassword,
  type SignInStep,
} from '../session/cognito'
import { useAuth } from '../session/SessionContext'

const INPUT = 'h-12 rounded-xl border border-slate-400 bg-white px-3 text-base'
const LINK = 'self-start font-medium text-teal-800 underline underline-offset-2'
const PRIMARY =
  'flex h-12 items-center justify-center rounded-xl bg-teal-700 px-5 font-semibold text-white hover:bg-teal-800 aria-disabled:opacity-60'

const PASSWORD_HINT =
  'At least 8 characters, with upper and lower case letters, a number and a symbol.'

type Screen = 'sign-in' | 'new-password' | 'forgot' | 'reset'

// Staff sign-in with Amazon Cognito: email and password, the new password
// Cognito asks for at first sign-in (after the emailed temporary one), and
// a forgotten password reset by emailed code. Once Cognito says yes, the
// session asks the API who this is (role and practice).
export function CognitoSignIn({
  headingRef,
}: {
  headingRef: RefObject<HTMLHeadingElement | null>
}) {
  const { finishSignIn } = useAuth()
  const ids = useId()
  const [screen, setScreen] = useState<Screen>('sign-in')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [again, setAgain] = useState('')
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [notice, setNotice] = useState<string | null>(null)

  const go = (next: Screen, message: string | null = null) => {
    setScreen(next)
    setPassword('')
    setAgain('')
    setCode('')
    setError(null)
    setNotice(message)
  }

  // Runs one step, showing a friendly message if it fails.
  const run = async (step: () => Promise<void>) => {
    if (busy) return
    setBusy(true)
    setError(null)
    try {
      await step()
    } catch (caught) {
      setError(errorMessage(caught))
    } finally {
      setBusy(false)
    }
  }

  // Each new step replaces the form: move focus to its heading, so screen
  // readers announce it.
  useEffect(() => headingRef.current?.focus(), [screen, headingRef])

  const afterStep = async (step: SignInStep) => {
    if (step.kind === 'done') return finishSignIn()
    if (step.kind === 'new-password') return go('new-password')
    throw new Error(`Unsupported sign-in step: ${step.step}`)
  }

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (screen === 'sign-in') {
      void run(async () => afterStep(await signInWithPassword(email, password)))
    } else if (screen === 'new-password') {
      if (password !== again) return setError('The two passwords don’t match.')
      void run(async () => afterStep(await setNewPassword(password)))
    } else if (screen === 'forgot') {
      void run(async () => {
        await sendPasswordResetCode(email)
        go('reset', `If ${email.trim()} has an account, we emailed it a code.`)
      })
    } else {
      if (password !== again) return setError('The two passwords don’t match.')
      void run(async () => {
        await resetPasswordWithCode(email, code, password)
        go('sign-in', 'Password changed. Sign in with the new one.')
      })
    }
  }

  const heading = {
    'sign-in': 'Sign in',
    'new-password': 'Choose your password',
    forgot: 'Reset your password',
    reset: 'Enter the code',
  }[screen]
  const intro = {
    'sign-in': 'Sign in with the email your practice invited.',
    'new-password':
      'This is your first sign-in. Replace the temporary password from your invitation email.',
    forgot: 'We’ll email you a code to set a new password.',
    reset: 'Type the code from the email and choose a new password.',
  }[screen]
  const button = {
    'sign-in': 'Sign in',
    'new-password': 'Set password and sign in',
    forgot: 'Email me a code',
    reset: 'Change password',
  }[screen]

  return (
    <form onSubmit={submit} className="flex flex-col gap-5" noValidate>
      <div className="flex flex-col gap-1.5">
        <h1
          ref={headingRef}
          tabIndex={-1}
          className="text-2xl font-semibold tracking-tight outline-none"
        >
          {heading}
        </h1>
        <p className="text-sm text-slate-600">{intro}</p>
      </div>

      {notice && (
        <p
          role="status"
          className="rounded-xl border border-teal-200 bg-teal-50 p-4 text-teal-900"
        >
          {notice}
        </p>
      )}

      {(screen === 'sign-in' || screen === 'forgot' || screen === 'reset') && (
        <Field id={`${ids}-email`} label="Email">
          <input
            id={`${ids}-email`}
            type="email"
            autoComplete="username"
            inputMode="email"
            spellCheck={false}
            required
            readOnly={screen === 'reset'}
            value={email}
            onChange={(event) => setEmail(event.target.value)}
            className={INPUT}
          />
        </Field>
      )}

      {screen === 'reset' && (
        <Field id={`${ids}-code`} label="Code">
          <input
            id={`${ids}-code`}
            autoComplete="one-time-code"
            inputMode="numeric"
            required
            value={code}
            onChange={(event) => setCode(event.target.value)}
            className={INPUT}
          />
        </Field>
      )}

      {screen === 'sign-in' && (
        <Field id={`${ids}-password`} label="Password">
          <input
            id={`${ids}-password`}
            type="password"
            autoComplete="current-password"
            required
            value={password}
            onChange={(event) => setPassword(event.target.value)}
            className={INPUT}
          />
        </Field>
      )}

      {(screen === 'new-password' || screen === 'reset') && (
        <>
          <Field
            id={`${ids}-new`}
            label="New password"
            hint={PASSWORD_HINT}
            hintId={`${ids}-hint`}
          >
            <input
              id={`${ids}-new`}
              type="password"
              autoComplete="new-password"
              aria-describedby={`${ids}-hint`}
              required
              value={password}
              onChange={(event) => setPassword(event.target.value)}
              className={INPUT}
            />
          </Field>
          <Field id={`${ids}-again`} label="New password again">
            <input
              id={`${ids}-again`}
              type="password"
              autoComplete="new-password"
              required
              value={again}
              onChange={(event) => setAgain(event.target.value)}
              className={INPUT}
            />
          </Field>
        </>
      )}

      {error && (
        <p
          role="alert"
          className="rounded-xl border border-red-200 bg-red-50 p-4 text-red-800"
        >
          {error}
        </p>
      )}

      <button type="submit" aria-disabled={busy} className={PRIMARY}>
        {busy ? 'One moment…' : button}
      </button>

      {screen === 'sign-in' ? (
        <button type="button" onClick={() => go('forgot')} className={LINK}>
          Forgot password?
        </button>
      ) : (
        <button type="button" onClick={() => go('sign-in')} className={LINK}>
          Back to sign in
        </button>
      )}
    </form>
  )
}

function Field({
  id,
  label,
  hint,
  hintId,
  children,
}: {
  id: string
  label: string
  hint?: string
  hintId?: string
  children: ReactNode
}) {
  return (
    <div className="flex flex-col gap-1.5">
      <label htmlFor={id} className="font-medium">
        {label}
      </label>
      {children}
      {hint && (
        <p id={hintId} className="text-sm text-slate-600">
          {hint}
        </p>
      )}
    </div>
  )
}

// The API's 403 means Cognito knows them but they have no role or practice
// group yet; anything else from the API, or from Cognito, gets a plain message.
function errorMessage(error: unknown): string {
  if (error instanceof ApiError) {
    return error.status === 403
      ? 'You’re signed in, but your account has no role or practice yet. Ask your office manager to set it up.'
      : error.message
  }
  if (error instanceof Error && error.message.startsWith('Unsupported')) {
    return 'Your account needs a sign-in step this app doesn’t support yet. Ask your office manager.'
  }
  return signInErrorMessage(error)
}
