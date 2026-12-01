import { createContext, useContext } from 'react'
import { can as canForRole, type Permission } from '../lib/permissions'
import type { StaffUser } from '../types'

// Who is signed in and which practice they're looking at. Two ways in:
// - demo (the default): pick one of three demo users, no password;
// - Amazon Cognito, when configured (src/session/cognito.ts): email and
//   password, and the API says which role and practice the person has.
export type SessionState = {
  user: StaffUser | null
  practiceId: string
  // Cognito only: true while a sign-in from an earlier visit is restored,
  // so the app doesn't flash the sign-in page.
  restoring: boolean
  signIn: (userId: string) => void // demo sign-in
  finishSignIn: () => Promise<void> // Cognito: after Cognito said yes
  signOut: () => void
  setPracticeId: (id: string) => void
}

export const SessionContext = createContext<SessionState | null>(null)

function useSessionState() {
  const session = useContext(SessionContext)
  if (!session) {
    throw new Error('Session hooks must be used inside <SessionProvider>')
  }
  return session
}

// Works signed in or out: for the sign-in page and the top-level App.
export function useAuth() {
  const { user, restoring, signIn, finishSignIn, signOut } = useSessionState()
  return { user, restoring, signIn, finishSignIn, signOut }
}

// For screens behind sign-in. Throws if nobody is signed in, so the board
// can never render with a missing role.
export function useSession() {
  const { user, ...rest } = useSessionState()
  if (!user) {
    throw new Error('useSession needs a signed-in user')
  }
  // Bound to the current role, so components can write can('seat').
  const can = (permission: Permission) => canForRole(user.role, permission)
  return { ...rest, user, role: user.role, can }
}
