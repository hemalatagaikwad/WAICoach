export function meetingJoinPath(
  meetingId: string,
  mode?: 'text' | 'voice',
  inTeams = false,
): string {
  const path = inTeams ? `/teams/join/${meetingId}` : `/join/${meetingId}`
  return mode ? `${path}?mode=${mode}` : path
}

export function teamsTabBaseUrl(): string {
  const configured = import.meta.env.VITE_TEAMS_TAB_BASE_URL
  return (configured || window.location.origin).replace(/\/$/, '')
}

/**
 * Opens the sideloaded WAI Coach personal tab on the meeting join page
 * (Chat / Voice). Uses the local app id from env/.env.local.
 */
export function teamsMeetingJoinUrl(meetingId: string): string {
  const webUrl = `${teamsTabBaseUrl()}/teams/join/${meetingId}`
  const appId = import.meta.env.VITE_TEAMS_APP_ID
  const entityId = import.meta.env.VITE_TEAMS_TAB_ENTITY_ID || 'voicePractice'
  if (!appId) {
    return webUrl
  }

  const params = new URLSearchParams({
    webUrl,
    label: 'Join WAI Coach',
    context: JSON.stringify({ subEntityId: meetingId }),
  })
  return `https://teams.microsoft.com/l/entity/${appId}/${entityId}?${params.toString()}`
}

export function meetingJoinUrl(meetingId: string): string {
  return `${window.location.origin}${meetingJoinPath(meetingId)}`
}

/** Calendar "Join Teams meeting" URLs, not the WAI Coach tab. */
export function isNativeTeamsMeetingUrl(url?: string | null): boolean {
  if (!url) return false
  try {
    const parsed = new URL(url)
    const host = parsed.hostname.toLowerCase()
    const isTeamsHost = host.includes('teams.microsoft.com') || host.includes('teams.live.com')
    if (!isTeamsHost) return false
    return !parsed.pathname.includes('/l/entity/')
  } catch {
    return false
  }
}

export function resolveNativeTeamsJoinUrl(meeting: {
  joinUrl?: string | null
  hasTeamsMeeting?: boolean
}): string | null {
  if (meeting.hasTeamsMeeting && meeting.joinUrl) {
    return meeting.joinUrl
  }
  return isNativeTeamsMeetingUrl(meeting.joinUrl) ? meeting.joinUrl! : null
}

/** Matches MeetingVoiceCallService.LiveWorkerJoinMarker when Join live reached the VM worker. */
export const LIVE_WORKER_JOIN_MARKER = 'live-worker'

export function isLiveWorkerJoin(meeting?: {
  acsCallConnectionId?: string | null
}): boolean {
  return meeting?.acsCallConnectionId === LIVE_WORKER_JOIN_MARKER
}

/** Coach is in the calendar meeting (live audio or Graph/Add AI), not a 1:1 ring. */
export function isInMeetingCoachJoin(meeting?: {
  acsCallConnectionId?: string | null
  twoWayPeerCall?: boolean
}): boolean {
  if (!meeting?.acsCallConnectionId || meeting.twoWayPeerCall) {
    return false
  }

  return true
}

export function joinLiveStatusMessage(meeting?: {
  acsCallConnectionId?: string | null
  twoWayPeerCall?: boolean
}): string {
  if (isLiveWorkerJoin(meeting)) {
    return 'WAI Coach is in the meeting with live audio. After the opening line, unmute and speak — it will reply.'
  }

  if (isInMeetingCoachJoin(meeting)) {
    return 'WAI Coach is in the Teams meeting and will speak first. After the opening line, answer the incoming Teams call from WAI Coach and speak there — the coach cannot hear replies inside the meeting itself.'
  }

  return 'WAI Coach is calling you in Teams. Answer that incoming call and speak — the coach will hear you and reply.'
}

/** Forces the desktop Teams app to open a calendar join URL (like answering a join, not a 1:1 ring). */
export function toTeamsDesktopJoinUrl(url: string): string {
  const prefix = 'https://'
  if (url.startsWith(prefix)) {
    return `msteams://${url.slice(prefix.length)}`
  }
  return url
}

/** Open the calendar meeting now. Must run in the click handler so the browser does not block it. */
export function openTeamsMeetingWindow(meeting: {
  joinUrl?: string | null
  hasTeamsMeeting?: boolean
}): boolean {
  const teamsUrl = resolveNativeTeamsJoinUrl(meeting) ?? resolveMeetingJoinUrl(meeting)
  if (!teamsUrl) {
    return false
  }

  window.open(toTeamsDesktopJoinUrl(teamsUrl), '_blank', 'noopener,noreferrer')
  return true
}

export function resolveMeetingJoinUrl(meeting: {
  id: string
  joinUrl?: string | null
  appJoinUrl?: string | null
  hasTeamsMeeting?: boolean
}): string {
  return resolveNativeTeamsJoinUrl(meeting) ?? resolveAppJoinUrl(meeting)
}

export function resolveAppJoinUrl(meeting: {
  id: string
  appJoinUrl?: string | null
  joinUrl?: string | null
}) {
  if (meeting.appJoinUrl && !isNativeTeamsMeetingUrl(meeting.appJoinUrl)) {
    return meeting.appJoinUrl
  }
  if (meeting.joinUrl && !isNativeTeamsMeetingUrl(meeting.joinUrl)) {
    return meeting.joinUrl
  }
  return teamsMeetingJoinUrl(meeting.id)
}

export async function copyText(value: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(value)
    return true
  } catch {
    return false
  }
}

export function isTeamsPath(pathname: string): boolean {
  return pathname.startsWith('/teams')
}

export function textPracticePath(
  sessionId: string,
  inTeams: boolean,
  meetingId?: string,
): string {
  if (meetingId) {
    return inTeams
      ? `/teams/join/${meetingId}/chat/${sessionId}`
      : `/join/${meetingId}/chat/${sessionId}`
  }
  return inTeams ? `/teams/practice/${sessionId}` : `/practice/${sessionId}`
}

/** Opens the WAI Coach bot chat already joined to this meeting. */
export function teamsBotJoinChatUrl(meetingId: string): string | null {
  const botId = import.meta.env.VITE_TEAMS_BOT_ID
  if (!botId) {
    return null
  }
  const params = new URLSearchParams({
    users: `28:${botId}`,
    message: `joinchat ${meetingId}`,
  })
  return `https://teams.microsoft.com/l/chat/0/0?${params.toString()}`
}

export function voicePracticePath(sessionId: string, inTeams: boolean): string {
  return inTeams ? `/teams/voice/${sessionId}` : `/voice-practice/${sessionId}`
}

export function feedbackPath(sessionId: string, inTeams: boolean): string {
  return inTeams ? `/teams/feedback/${sessionId}` : `/feedback/${sessionId}`
}

export function meetingCanViewFeedback(meeting: {
  status?: string | null
  sessionId?: string | null
  hasFeedback?: boolean
}): boolean {
  return Boolean(
    meeting.sessionId &&
      (meeting.hasFeedback || /^completed$/i.test(meeting.status || '')),
  )
}

export function practiceHomePath(inTeams: boolean): string {
  return inTeams ? '/teams/voice' : '/scenarios'
}
