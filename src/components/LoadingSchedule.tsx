import { useEffect, useState } from 'react'
import { usesServer } from '../api/staffApi'

// How long a normal load takes before we explain the wait.
export const WAKING_AFTER_MS = 3000

// The C# API's free host sleeps when nobody has used it for a while, and the
// first request wakes it, which can take up to a minute. Past a few seconds,
// say so, so the wait doesn't look like a hang. The in-browser mock answers
// at once, so it never shows this.
export function LoadingSchedule() {
  const [slow, setSlow] = useState(false)

  useEffect(() => {
    if (!usesServer) return
    const timer = setTimeout(() => setSlow(true), WAKING_AFTER_MS)
    return () => clearTimeout(timer)
  }, [])

  return (
    <p role="status" className="text-sm text-slate-600">
      {slow ? (
        <>
          Waking up the server… The C# API runs on a free host that sleeps when
          it's idle, so the first load can take up to a minute.
        </>
      ) : (
        'Loading schedule…'
      )}
    </p>
  )
}
