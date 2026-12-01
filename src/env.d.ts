// Build-time settings Vite puts into the browser bundle (only VITE_* ones).
interface ImportMetaEnv {
  // The C# API's address, e.g. http://localhost:5187. Unset: the in-browser
  // mock (see src/api/staffApi.ts).
  readonly VITE_API_URL?: string
}
