// Build-time settings Vite puts into the browser bundle (only VITE_* ones).
interface ImportMetaEnv {
  // The C# API's address, e.g. http://localhost:5187. Unset: the in-browser
  // mock (see src/api/staffApi.ts).
  readonly VITE_API_URL?: string
  // The Cognito user pool and app client the API trusts. With VITE_API_URL
  // set too, staff sign in with Cognito (see src/session/cognito.ts). Not
  // secrets: they identify the pool, and the browser needs them.
  readonly VITE_COGNITO_USER_POOL_ID?: string
  readonly VITE_COGNITO_CLIENT_ID?: string
}
