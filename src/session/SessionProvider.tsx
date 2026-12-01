import { useQueryClient } from '@tanstack/react-query'
import { type ReactNode, useCallback, useEffect, useRef, useState } from 'react'
import { fetchMe, setApiTokenSource, setApiUser } from '../api/staffApi'
import { roleLabel } from '../lib/display'
import { findUser } from '../mocks/users'
import type { StaffUser } from '../types'
import {
  getAccessToken,
  getSignedInEmail,
  signOutOfCognito,
  usesCognito,
} from './cognito'
import { SessionContext } from './SessionContext'
import { readRememberedUserId, rememberUserId } from './storage'

type SessionProviderProps = {
  children: ReactNode
  // Demo sign-in: a demo user id to start signed in as, null to start signed
  // out, or undefined to restore the user remembered in this tab.
  initialUserId?: string | null
  // Cognito sign-in instead of the demo (the default comes from the build's
  // settings; tests pass it).
  cognito?: boolean
}

export function SessionProvider({
  children,
  initialUserId,
  cognito = usesCognito,
}: SessionProviderProps) {
  const queryClient = useQueryClient()
  const [user, setUser] = useState<StaffUser | null>(() => {
    if (cognito) return null // restored from Cognito's tokens below
    const id =
      initialUserId === undefined ? readRememberedUserId() : initialUserId
    // An unknown id (stale or edited storage) just means signed out.
    return (id && findUser(id)) || null
  })
  const [practiceId, setPracticeId] = useState(user?.practiceId ?? 'maple')
  const [restoring, setRestoring] = useState(cognito)

  const signOut = useCallback(() => {
    if (cognito) void signOutOfCognito()
    else rememberUserId(null)
    setUser(null)
    // Drop every cached query so the next person to sign in on this
    // screen never sees the previous user's data, even for a moment.
    queryClient.clear()
  }, [cognito, queryClient])

  // Tell the API who's signed in, before any query below this runs. Cheap
  // and idempotent, so it runs on every render rather than in an effect
  // (an effect would run after the children's first requests). With
  // Cognito, every request asks Amplify for a fresh access token, and a 401
  // (the session ran out) signs out here too.
  if (cognito) setApiTokenSource(getAccessToken, signOut)
  else setApiUser(user?.id ?? null)

  // Cognito said yes: ask the API who this is. Its 403 (no role or practice
  // group yet) signs them out of Cognito again and reaches the sign-in page.
  const finishSignIn = useCallback(async () => {
    try {
      const [me, email] = await Promise.all([fetchMe(), getSignedInEmail()])
      const next: StaffUser = {
        id: me.id,
        name: email ?? me.name,
        title: roleLabel[me.role],
        role: me.role,
        practiceId: me.practiceId,
      }
      setPracticeId(next.practiceId) // everyone starts at their home practice
      setUser(next)
    } catch (error) {
      await signOutOfCognito()
      throw error
    }
  }, [])

  // On load, pick up a Cognito sign-in from an earlier visit (Amplify keeps
  // the tokens in local storage and refreshes them).
  const restored = useRef(false)
  useEffect(() => {
    if (!cognito || restored.current) return
    restored.current = true
    void (async () => {
      try {
        if (await getAccessToken()) await finishSignIn()
      } catch {
        // Expired, revoked or no longer allowed: show the sign-in page.
      } finally {
        setRestoring(false)
      }
    })()
  }, [cognito, finishSignIn])

  const signIn = (userId: string) => {
    if (cognito) throw new Error('Demo sign-in is off: Cognito is configured')
    const next = findUser(userId)
    if (!next) throw new Error(`Unknown demo user: ${userId}`)
    rememberUserId(next.id)
    setPracticeId(next.practiceId) // everyone starts at their home practice
    setUser(next)
  }

  // No useMemo on the value: this provider sits at the root, so it only
  // re-renders when the user or practice change, which is exactly when
  // consumers should update. Memoizing would add code without benefit.
  return (
    <SessionContext.Provider
      value={{
        user,
        practiceId,
        restoring,
        signIn,
        finishSignIn,
        signOut,
        setPracticeId,
      }}
    >
      {children}
    </SessionContext.Provider>
  )
}
