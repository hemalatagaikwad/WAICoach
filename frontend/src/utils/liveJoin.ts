import axios from 'axios'
import { getApiErrorMessage } from '../api/client'

/** Learner-facing steps shown while Join live is running. */
export const LIVE_JOIN_STEPS = [
  'Opening the Teams meeting',
  'Starting your coach session',
  'Connecting live audio',
  'Starting a one-to-one call if audio does not connect',
] as const

/**
 * Estimated step from elapsed seconds. The API starts the session, waits about
 * 5 seconds, then waits up to 50 seconds for live audio before it falls back to a call.
 * The UI cannot see the server's real stage, so these thresholds are estimates.
 */
export function liveJoinStepIndex(elapsedSeconds: number): number {
  if (elapsedSeconds < 3) return 0
  if (elapsedSeconds < 8) return 1
  if (elapsedSeconds < 55) return 2
  return 3
}

export function formatElapsed(totalSeconds: number): string {
  const minutes = Math.floor(totalSeconds / 60)
  const seconds = String(totalSeconds % 60).padStart(2, '0')
  return `${minutes}:${seconds}`
}

/**
 * Maps API failures to short learner-facing copy. Raw server messages (which can
 * mention infrastructure such as ngrok) are logged for support, not shown.
 */
export function friendlyJoinError(error: unknown, fallback: string): string {
  console.warn('[live-join] request failed', error)

  if (axios.isAxiosError(error)) {
    if (!error.response) {
      return 'Network problem. Check your connection and try again.'
    }
    const status = error.response.status
    if (status === 404) {
      return "We couldn't find this meeting. Refresh the page and try again."
    }
    if (status === 502) {
      return 'WAI Coach could not start your coaching session. Please try again.'
    }
    if (status === 503) {
      return 'WAI Coach could not connect right now. Please try again in a minute.'
    }
    if (status >= 500) {
      return 'Something went wrong on our side. Please try again shortly.'
    }
  }

  return getApiErrorMessage(error, fallback)
}
