import Anthropic from '@anthropic-ai/sdk'
import { ASSIST_IP_LIMIT, handleParseBooking } from '../server/handler.js'
import { DEFAULT_MODEL, parseBookingRequest } from '../server/parseBooking.js'
import { createSignInGate } from '../server/signInGate.js'

// Counts requests per IP while this function instance stays warm; the Vercel
// firewall rule on this path is the durable limit (docs/AI-ASSIST.md).
const gate = createSignInGate({ limit: ASSIST_IP_LIMIT })

// Vercel function: POST /api/parse-booking.
// It runs on the server, so ANTHROPIC_API_KEY never reaches the browser.
export async function POST(request: Request): Promise<Response> {
  const model = process.env.CLAUDE_MODEL || DEFAULT_MODEL
  return handleParseBooking(request, {
    hasApiKey: Boolean(process.env.ANTHROPIC_API_KEY),
    parse: (text, context) =>
      parseBookingRequest(new Anthropic().beta.messages, text, context, model),
    gate,
  })
}
