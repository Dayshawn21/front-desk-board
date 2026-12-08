import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'
import { defineConfig, loadEnv, type Plugin } from 'vite'
import { configDefaults } from 'vitest/config'
import { vercelHeaders } from './scripts/vercelHeaders.mjs'

// In dev, serve the Vercel functions in api/ from the Vite server, so
// `npm run dev` works without the Vercel CLI. Same handler files in both
// places; on Vercel this plugin isn't used.
const DEV_API_ROUTES = ['parse-booking', 'patient-sign-in']

function devApiRoutes(): Plugin {
  return {
    name: 'dev-api-routes',
    apply: 'serve',
    configureServer(server) {
      for (const name of DEV_API_ROUTES) {
        server.middlewares.use(`/api/${name}`, async (req, res) => {
          if (req.method !== 'POST') {
            res.statusCode = 405
            res.end()
            return
          }
          const chunks: Buffer[] = []
          for await (const chunk of req) chunks.push(chunk as Buffer)
          const headers = new Headers()
          for (const [key, value] of Object.entries(req.headers)) {
            if (typeof value === 'string') headers.set(key, value)
          }
          // What Vercel's x-real-ip would be: the connecting address.
          headers.set('x-real-ip', req.socket.remoteAddress ?? 'unknown')
          const request = new Request(`http://localhost${req.originalUrl}`, {
            method: 'POST',
            headers,
            body: Buffer.concat(chunks),
          })

          const route = await server.ssrLoadModule(`/api/${name}.ts`)
          const response: Response = await route.POST(request)

          res.statusCode = response.status
          response.headers.forEach((value, key) => res.setHeader(key, value))
          res.end(Buffer.from(await response.arrayBuffer()))
        })
      }
    },
  }
}

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  // Server-only secrets for the dev API route, read from .env.local.
  // They go into this Node process only; Vite bundles just VITE_* vars into
  // the browser code, so the key never reaches the page.
  const env = loadEnv(mode, process.cwd(), '')
  for (const name of ['ANTHROPIC_API_KEY', 'CLAUDE_MODEL']) {
    if (env[name] && !process.env[name]) process.env[name] = env[name]
  }

  return {
    plugins: [react(), tailwindcss(), devApiRoutes()],
    // The production build under Vercel's security headers, so the e2e tests
    // run under its Content-Security-Policy. Not the dev server: React's hot
    // reload needs inline scripts.
    preview: { headers: vercelHeaders() },
    test: {
      environment: 'jsdom',
      setupFiles: ['./src/test/setup.ts'],
      // jsdom typing tests can pass 5 s when the machine is busy (all test
      // files run in parallel); 10 s keeps them from failing at random.
      testTimeout: 10_000,
      // Claude Code worktrees live in .claude/worktrees, each a full copy
      // of the repo: run only this checkout's tests.
      exclude: [...configDefaults.exclude, '.claude/**'],
      // The tests use the in-browser mock and demo sign-in, whatever a
      // developer's .env.local points the app at (an API, a user pool).
      env: {
        VITE_API_URL: '',
        VITE_COGNITO_USER_POOL_ID: '',
        VITE_COGNITO_CLIENT_ID: '',
      },
    },
  }
})
