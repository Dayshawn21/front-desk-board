import { afterEach, describe, expect, it, vi } from 'vitest'

// Which patient API the pages get (docs/specs/patient-auth-server.md):
// the in-browser mock when VITE_API_URL is unset (the main demo, the tests),
// the C# API when it's set. Like staffApi.ts for the staff board.

afterEach(() => {
  vi.unstubAllEnvs()
  vi.unstubAllGlobals()
  vi.resetModules()
})

const NAMES = [
  'patientSignIn',
  'patientSignUp',
  'patientSignOut',
  'fetchMyAccount',
  'fetchOpenTimes',
  'bookMyVisit',
  'checkInMyVisit',
  'requestPasswordReset',
  'fetchDemoInbox',
  'resetPassword',
  'changeMyPassword',
] as const

describe('the patient API switch', () => {
  it('uses the in-browser mock without VITE_API_URL', async () => {
    vi.stubEnv('VITE_API_URL', '')
    const api = await import('./patientApi')
    const mock = await import('./patientPortal')

    expect(api.patientUsesServer).toBe(false)
    for (const name of NAMES) expect(api[name]).toBe(mock[name])
  })

  it('uses the C# API with VITE_API_URL', async () => {
    vi.stubEnv('VITE_API_URL', 'https://api.example.test')
    const api = await import('./patientApi')
    const server = await import('./patientServer')

    expect(api.patientUsesServer).toBe(true)
    for (const name of NAMES) expect(api[name]).toBe(server[name])
  })

  it('asks the Vercel sign-in gate only on the mock path', async () => {
    const fetchMock = vi.fn<typeof fetch>()
    vi.stubGlobal('fetch', fetchMock)

    vi.stubEnv('VITE_API_URL', 'https://api.example.test')
    await (await import('./patientApi')).checkSignInGate()
    expect(fetchMock).not.toHaveBeenCalled() // the API limits per IP itself

    vi.resetModules()
    vi.stubEnv('VITE_API_URL', '')
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }))
    await (await import('./patientApi')).checkSignInGate()
    expect(fetchMock).toHaveBeenCalledWith('/api/patient-sign-in', {
      method: 'POST',
    })
  })
})
