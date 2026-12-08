// Real staff sign-in with Amazon Cognito, used when the board talks to the
// C# API and the user pool is configured:
//
//   VITE_API_URL=https://…              the API, deployed with -Auth Cognito
//   VITE_COGNITO_USER_POOL_ID=us-east-2_…
//   VITE_COGNITO_CLIENT_ID=…
//
// (`./deploy/deploy.ps1 -Auth Cognito` prints the two ids.) Without them the
// board keeps the demo "pick a user" sign-in. Amplify does the Cognito side:
// SRP sign-in (the password never leaves the browser), the first-sign-in
// password change, and refreshing tokens. The API gets the access token.

const userPoolId = import.meta.env.VITE_COGNITO_USER_POOL_ID ?? ''
const userPoolClientId = import.meta.env.VITE_COGNITO_CLIENT_ID ?? ''

export const usesCognito = Boolean(
  import.meta.env.VITE_API_URL && userPoolId && userPoolClientId,
)

// Amplify loads on first use, in its own chunk, so the demo build (no
// Cognito) never downloads it.
let amplifyAuth: Promise<typeof import('aws-amplify/auth')> | null = null

function auth() {
  amplifyAuth ??= Promise.all([
    import('aws-amplify'),
    import('aws-amplify/auth'),
  ]).then(([{ Amplify }, authModule]) => {
    Amplify.configure({
      Auth: { Cognito: { userPoolId, userPoolClientId } },
    })
    return authModule
  })
  return amplifyAuth
}

// What a sign-in step asks for next.
export type SignInStep =
  | { kind: 'done' }
  | { kind: 'new-password' } // first sign-in with the emailed temporary password
  | { kind: 'unsupported'; step: string } // MFA and the like: not set up here

function toStep(step: string): SignInStep {
  if (step === 'DONE') return { kind: 'done' }
  if (step === 'CONFIRM_SIGN_IN_WITH_NEW_PASSWORD_REQUIRED') {
    return { kind: 'new-password' }
  }
  return { kind: 'unsupported', step }
}

export async function signInWithPassword(
  email: string,
  password: string,
): Promise<SignInStep> {
  const { signIn } = await auth()
  const { nextStep } = await signIn({
    username: email.trim(),
    password,
    options: { authFlowType: 'USER_SRP_AUTH' },
  })
  return toStep(nextStep.signInStep)
}

export async function setNewPassword(password: string): Promise<SignInStep> {
  const { confirmSignIn } = await auth()
  const { nextStep } = await confirmSignIn({ challengeResponse: password })
  return toStep(nextStep.signInStep)
}

// Emails a code to reset a forgotten password (Cognito's own email). The
// answer is the same whether or not the account exists.
export async function sendPasswordResetCode(email: string): Promise<void> {
  const { resetPassword } = await auth()
  await resetPassword({ username: email.trim() })
}

export async function resetPasswordWithCode(
  email: string,
  code: string,
  password: string,
): Promise<void> {
  const { confirmResetPassword } = await auth()
  await confirmResetPassword({
    username: email.trim(),
    confirmationCode: code.trim(),
    newPassword: password,
  })
}

// The access token for the API, refreshed by Amplify when it's close to
// expiring; null when nobody is signed in or the refresh token has expired.
export async function getAccessToken(): Promise<string | null> {
  try {
    const { fetchAuthSession } = await auth()
    const { tokens } = await fetchAuthSession()
    return tokens?.accessToken.toString() ?? null
  } catch {
    return null
  }
}

// The signed-in person's email, for showing who they are. It's in the ID
// token; the access token (what the API sees) doesn't carry it.
export async function getSignedInEmail(): Promise<string | null> {
  try {
    const { fetchAuthSession } = await auth()
    const { tokens } = await fetchAuthSession()
    const email = tokens?.idToken?.payload.email
    return typeof email === 'string' ? email : null
  } catch {
    return null
  }
}

export async function signOutOfCognito(): Promise<void> {
  try {
    const { signOut } = await auth()
    await signOut()
  } catch {
    // Already signed out, or offline: the local tokens are gone either way.
  }
}

// Cognito's error messages are written for developers; these are for staff.
export function signInErrorMessage(error: unknown): string {
  const name = error instanceof Error ? error.name : ''
  switch (name) {
    case 'NotAuthorizedException':
    case 'UserNotFoundException':
      return 'That email and password don’t match. Check them and try again.'
    case 'PasswordResetRequiredException':
      return 'Your password needs to be reset. Use “Forgot password?” below.'
    case 'InvalidPasswordException':
      return 'Choose a longer password: at least 8 characters, with upper and lower case letters, a number and a symbol.'
    case 'CodeMismatchException':
      return 'That code isn’t right. Check the email and try again.'
    case 'ExpiredCodeException':
      return 'That code has expired. Ask for a new one.'
    case 'LimitExceededException':
    case 'TooManyRequestsException':
    case 'TooManyFailedAttemptsException':
      return 'Too many tries. Wait a few minutes, then try again.'
    case 'UserAlreadyAuthenticatedException':
      return 'You’re already signed in. Reload the page.'
    default:
      return 'Sign-in didn’t work. Check your connection and try again.'
  }
}
