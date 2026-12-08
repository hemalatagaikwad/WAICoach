import axios from 'axios'
import { getApiErrorMessage } from '../api/client'
import type { JoinStatus, Message } from '../types'

/** @deprecated Kept for compatibility. Progress is now derived from real server status, not elapsed time. */
export const LIVE_JOIN_STEPS = [
  'Opening the Teams meeting',
  'Starting your coach session',
  'Connecting live audio',
  'Starting a one-to-one call if audio does not connect',
] as const

/**
 * @deprecated Kept for compatibility. Do not use for UI — poll getJoinStatus() instead.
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

export type JoinLiveStepState = 'done' | 'current' | 'pending'

export interface JoinLiveStep {
  label: string
  detail: string
  state: JoinLiveStepState
}

export interface JoinStageInfo {
  title: string
  whatToDo: string
  steps: JoinLiveStep[]
}

/**
 * Maps a real server JoinStatus to a 3-step checklist. Every step is driven by data
 * returned from GET /api/meetings/{id}/join-status — never by elapsed time.
 */
export function describeJoinStatus(status: JoinStatus | null): JoinStageInfo {
  const stage = status?.stage ?? 'not-joined'
  const meeting = status?.meeting
  const hasSession = Boolean(meeting?.sessionId)
  const oneToOne = stage === 'one-to-one-call' || Boolean(meeting?.twoWayPeerCall)
  const liveAttached = stage === 'live-audio-attached'
  const inMeeting = stage === 'in-meeting' || liveAttached || oneToOne
  const ended = stage === 'ended'

  const sessionState: JoinLiveStepState =
    hasSession || inMeeting || ended ? 'done' : status?.joinInProgress ? 'current' : 'pending'

  const connectingState: JoinLiveStepState = liveAttached || inMeeting ? 'done' : status?.joinInProgress || stage === 'connecting-live-audio' || stage === 'starting-one-to-one-call' ? 'current' : 'pending'

  const readyState: JoinLiveStepState = inMeeting || ended ? 'done' : connectingState === 'done' ? 'current' : 'pending'

  const steps: JoinLiveStep[] = [
    {
      label: 'Starting your coach session',
      detail: hasSession ? 'Session started.' : 'Waiting for the coach session to start.',
      state: sessionState,
    },
    {
      label: oneToOne ? 'Starting a one-to-one Teams call' : 'Connecting live audio in Teams',
      detail: describeConnectingDetail(status),
      state: connectingState,
    },
    {
      label: oneToOne ? 'Ready — answer the incoming call' : 'Ready — coach is in the meeting',
      detail: describeReadyDetail(status),
      state: readyState,
    },
  ]

  return {
    title: describeStageTitle(status),
    whatToDo: describeWhatToDo(status),
    steps,
  }
}

function describeStageTitle(status: JoinStatus | null): string {
  switch (status?.stage) {
    case 'starting-coach-session':
      return 'Starting your coach session…'
    case 'connecting-live-audio':
      return 'Connecting live audio in Teams…'
    case 'starting-one-to-one-call':
      return 'Live audio not available — starting a one-to-one call…'
    case 'live-audio-attached':
      return 'Live audio connected'
    case 'in-meeting':
      return 'WAI Coach is in the Teams meeting'
    case 'one-to-one-call':
      return 'WAI Coach is calling you — answer in Teams'
    case 'ended':
      return 'This meeting has ended'
    case 'not-joined':
    default:
      return 'Connecting WAI Coach…'
  }
}

function describeWhatToDo(status: JoinStatus | null): string {
  switch (status?.stage) {
    case 'connecting-live-audio':
      return 'You can open Teams now. Keep this page open. If live audio fails, the server will ring you one-to-one.'
    case 'starting-one-to-one-call':
      return 'Look for an incoming Teams call from WAI Coach and answer it.'
    case 'live-audio-attached':
      return 'Unmute in Teams and speak. The coach will hear you and reply.'
    case 'in-meeting':
      return 'After the opening line, answer the incoming Teams call from WAI Coach and speak there.'
    case 'one-to-one-call':
      return 'Answer the Teams call and speak. Say “goodbye” or click End & get feedback when you are done.'
    case 'ended':
      return 'View your feedback below.'
    default:
      return 'Keep this page open. This usually takes under a minute.'
  }
}

function describeConnectingDetail(status: JoinStatus | null): string {
  if (status?.stage === 'live-audio-attached') {
    return 'Live audio is attached in the meeting.'
  }
  if (status?.liveWorker?.joining) {
    return `Worker is joining…${status.liveWorker.lastCallState ? ` (${status.liveWorker.lastCallState})` : ''}`
  }
  if (status?.stage === 'one-to-one-call' || status?.stage === 'starting-one-to-one-call') {
    return 'Live audio did not attach, so a one-to-one call is being started.'
  }
  if (status?.liveConfigured === false) {
    return 'Live worker is not configured. A one-to-one call will be started.'
  }
  if (status?.liveConfigured === null && status?.joinInProgress) {
    return 'Live worker unreachable. Waiting, then a one-to-one call will be started if needed.'
  }
  return 'Waiting for the worker to join the Teams meeting.'
}

function describeReadyDetail(status: JoinStatus | null): string {
  if (status?.stage === 'one-to-one-call') {
    return 'Answer the incoming Teams call to start talking.'
  }
  if (status?.stage === 'live-audio-attached' || status?.stage === 'in-meeting') {
    return 'The coach is ready. Speak when you hear the opening line.'
  }
  return 'Waiting for the coach to be ready.'
}

/**
 * Maps API failures to short learner-facing copy. Raw server messages (which can
 * mention infrastructure such as ngrok) are logged for support, not shown.
 * The server traceId (when present) is appended so support can look it up.
 */
export function friendlyJoinError(error: unknown, fallback: string): string {
  console.warn('[live-join] request failed', error)

  if (axios.isAxiosError(error)) {
    if (!error.response) {
      return 'Network problem. Check your connection and try again.'
    }
    const status = error.response.status
    const traceId = extractTraceId(error)
    const trace = traceId ? ` (Trace: ${traceId})` : ''
    if (status === 404) {
      return "We couldn't find this meeting. Refresh the page and try again."
    }
    if (status === 409) {
      return `This meeting is already connecting. Please wait a moment.${trace}`
    }
    if (status === 502) {
      return `WAI Coach could not start your coaching session. Please try again.${trace}`
    }
    if (status === 503) {
      return `WAI Coach could not connect right now. Please try again in a minute.${trace}`
    }
    if (status >= 500) {
      return `Something went wrong on our side. Please try again shortly.${trace}`
    }
  }

  return getApiErrorMessage(error, fallback)
}

function extractTraceId(error: unknown): string | null {
  if (!axios.isAxiosError(error)) return null
  const data = error.response?.data as { traceId?: string } | undefined
  const id = data?.traceId
  return typeof id === 'string' && id.trim() ? id.trim() : null
}

// --- #8: live conversation state while the coach is in the meeting ---

export interface LiveConversationState {
  label: string
  detail: string
  turns: number
  lastHeard?: string
  lastReply?: string
}

/**
 * Derives Listening / Thinking / Just-spoke from real transcript order and age.
 * The web page cannot hear Teams audio directly, so this is an honest transcript-based cue,
 * not a claim about the audio socket.
 */
export function deriveLiveConversationState(
  messages: Message[],
  now: number = Date.now(),
): LiveConversationState {
  const userMessages = messages.filter((m) => m.senderType === 'User')
  const aiMessages = messages.filter((m) => m.senderType !== 'User')
  const turns = userMessages.length
  const lastUser = userMessages[userMessages.length - 1]
  const lastAi = aiMessages[aiMessages.length - 1]

  if (!lastUser) {
    return {
      label: messages.length ? 'Opening line sent — waiting for you' : 'Waiting for the opening line…',
      detail: messages.length
        ? 'Unmute in Teams and greet the coach. We have not heard you yet.'
        : 'The coach will speak first.',
      turns,
      lastReply: lastAi?.message,
    }
  }

  const userTime = Date.parse(lastUser.createdAt)
  const aiTime = lastAi ? Date.parse(lastAi.createdAt) : 0
  const aiIsNewer = Number.isFinite(aiTime) && aiTime >= userTime

  if (!aiIsNewer) {
    return {
      label: 'Coach is thinking — reply coming…',
      detail: 'We heard you. Give the coach a few seconds to reply.',
      turns,
      lastHeard: lastUser.message,
      lastReply: lastAi?.message,
    }
  }

  const aiAgeMs = now - aiTime
  if (Number.isFinite(aiAgeMs) && aiAgeMs < 15_000) {
    return {
      label: 'Coach just spoke — answer now',
      detail: 'Your turn. Speak in Teams.',
      turns,
      lastHeard: lastUser.message,
      lastReply: lastAi?.message,
    }
  }

  return {
    label: 'Listening — your turn to speak',
    detail: 'Unmute in Teams and speak. Say “goodbye” or click End when you are done.',
    turns,
    lastHeard: lastUser.message,
    lastReply: lastAi?.message,
  }
}
