import { useEffect, useRef, useState, type ReactNode } from 'react'
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  LinearProgress,
  Paper,
  Stack,
  Typography,
} from '@mui/material'
import { CheckCircle, ChatBubbleOutline, Groups, MicNone, PhoneInTalk, RadioButtonUnchecked } from '@mui/icons-material'
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import axios from 'axios'
import { getApiErrorMessage } from '../api/client'
import { callMeetingLearner, completeMeeting, getJoinStatus, getMeeting, getSession, joinMeeting, joinMeetingLive } from '../api/waiCoachApi'
import { setCurrentUserId } from '../currentUser'
import {
  feedbackPath,
  isInMeetingCoachJoin,
  isTeamsPath,
  joinLiveStatusMessage,
  meetingCanViewFeedback,
  openTeamsMeetingWindow,
  resolveNativeTeamsJoinUrl,
  teamsBotJoinChatUrl,
  textPracticePath,
  voicePracticePath,
} from '../utils/appRoutes'
import { describeJoinStatus, deriveLiveConversationState, formatElapsed, friendlyJoinError } from '../utils/liveJoin'
import type { JoinStatus, MeetingSchedule, Message } from '../types'

type JoinMode = 'text' | 'voice'

export default function JoinMeetingPage() {
  const { meetingId } = useParams<{ meetingId: string }>()
  const [searchParams] = useSearchParams()
  const navigate = useNavigate()
  const location = useLocation()
  const inTeams = isTeamsPath(location.pathname)
  const autoStarted = useRef(false)
  const autoJoined = useRef(false)

  const [meeting, setMeeting] = useState<MeetingSchedule | null>(null)
  const [loading, setLoading] = useState(true)
  const [joining, setJoining] = useState<JoinMode | null>(null)
  const [ringing, setRinging] = useState(false)
  const [liveJoining, setLiveJoining] = useState(false)
  const [liveElapsed, setLiveElapsed] = useState(0)
  const [joinStatus, setJoinStatus] = useState<JoinStatus | null>(null)
  const [liveCancelled, setLiveCancelled] = useState(false)
  const [liveMessages, setLiveMessages] = useState<Message[]>([])
  const liveAbortRef = useRef<AbortController | null>(null)
  const [liveWaiting, setLiveWaiting] = useState(false)
  const [ending, setEnding] = useState(false)
  const [callHint, setCallHint] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [errorRetry, setErrorRetry] = useState<(() => void) | null>(null)

  function showError(message: string, retry?: () => void) {
    setError(message)
    setErrorRetry(retry ? () => retry : null)
  }

  function clearError() {
    setError(null)
    setErrorRetry(null)
  }

  useEffect(() => {
    let active = true

    async function load() {
      if (!meetingId) return
      setLoading(true)
      clearError()
      try {
        const data = await getMeeting(meetingId)
        if (!active) return
        setMeeting(data)
      } catch (err) {
        if (active) showError(getApiErrorMessage(err, 'Unable to load this meeting.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [meetingId])

  // Elapsed-time counter for the live join progress panel.
  useEffect(() => {
    if (!liveJoining) return
    const started = Date.now()
    const timer = window.setInterval(() => {
      setLiveElapsed(Math.floor((Date.now() - started) / 1000))
    }, 1000)
    return () => window.clearInterval(timer)
  }, [liveJoining])

  // #4: Poll real server status while joining instead of guessing from elapsed time.
  useEffect(() => {
    const id = meetingId
    if (!liveJoining || !id) return
    let active = true
    async function poll() {
      try {
        const status = await getJoinStatus(id as string)
        if (!active) return
        setJoinStatus(status)
        setMeeting(status.meeting)
        if (status.stage === 'one-to-one-call' || status.stage === 'live-audio-attached' || status.stage === 'in-meeting') {
          setCallHint(joinLiveStatusMessage(status.meeting))
        }
      } catch {
        // Keep showing the last known stage and elapsed time; progress is not critical.
      }
    }
    void poll()
    const timer = window.setInterval(() => void poll(), 2000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [liveJoining, meetingId])

  useEffect(() => {
    if (!meeting || !inTeams || autoJoined.current) return
    if (meeting.status === 'Completed') return
    autoJoined.current = true
    setCurrentUserId(meeting.userId)
    void joinMeeting(meeting.id, meeting.userId)
      .then((updated) => setMeeting(updated))
      .catch(() => {
        autoJoined.current = false
      })
  }, [meeting, inTeams])

  // Secondary option: WAI Coach rings the learner one-to-one instead of joining the meeting.
  async function startTwoWayCall() {
    if (!meeting || ringing) return
    setRinging(true)
    clearError()
    setCallHint(null)
    try {
      setCurrentUserId(meeting.userId)
      const updated = await joinMeeting(meeting.id, meeting.userId)
      setMeeting(updated)
      await callMeetingLearner(updated.id)
      setCallHint('WAI Coach is calling you in Teams. Answer it and just talk — the coach can hear you.')
    } catch (err) {
      showError(
        friendlyJoinError(err, 'Unable to start the two-way coach call.'),
        () => void startTwoWayCall(),
      )
    } finally {
      setRinging(false)
    }
  }

  // Primary action. Opens Teams, then the API tries live audio and falls back to a call.
  async function startLiveMeeting(openTeams = true) {
    if (!meeting || liveJoining) return
    setLiveJoining(true)
    setLiveElapsed(0)
    setLiveCancelled(false)
    setJoinStatus(null)
    setLiveMessages([])
    clearError()
    setCallHint(null)
    const controller = new AbortController()
    liveAbortRef.current = controller
    // Must run synchronously inside the click handler so the browser does not block it.
    if (openTeams) openTeamsMeetingWindow(meeting)
    try {
      setCurrentUserId(meeting.userId)
      const updated = await joinMeetingLive(meeting.id, controller.signal)
      if (controller.signal.aborted) return
      setMeeting(updated)
      setCallHint(joinLiveStatusMessage(updated))
      if (isInMeetingCoachJoin(updated)) {
        setLiveWaiting(true)
      }
      // Refresh the real status so the panel reflects the finished join without waiting 2s.
      try {
        const status = await getJoinStatus(meeting.id)
        setJoinStatus(status)
        setMeeting(status.meeting)
      } catch {
        // Keep at least what join-live returned above.
      }
    } catch (err) {
      if (axios.isCancel(err) || controller.signal.aborted) {
        setLiveCancelled(true)
        setCallHint(
          'Stopped waiting on this page. The server may still finish joining — if the coach appears below, you can use it. You can use Chat or microphone options now.',
        )
        return
      }
      // Teams already opened on the first attempt, so a retry does not open it again.
      showError(
        friendlyJoinError(err, 'Unable to start live join.'),
        () => void startLiveMeeting(false),
      )
    } finally {
      if (liveAbortRef.current === controller) liveAbortRef.current = null
      setLiveJoining(false)
    }
  }

  // #5: Stop waiting on this page so the other options work. The server join may finish
  // in the background, in which case the coach card shows up via the live poll below.
  function cancelLiveJoin() {
    liveAbortRef.current?.abort()
    setLiveJoining(false)
    setLiveCancelled(true)
    setCallHint(
      'Stopped waiting. If the server finishes joining, the live card will appear below. You can use Chat with AI or Practice with microphone now.',
    )
  }

  async function startSession(mode: JoinMode) {
    if (!meeting || joining) return
    if (meeting.status === 'Completed') {
      if (meeting.sessionId) navigate(feedbackPath(meeting.sessionId, inTeams))
      return
    }

    setJoining(mode)
    clearError()
    try {
      setCurrentUserId(meeting.userId)
      const updated = await joinMeeting(meeting.id, meeting.userId)
      if (!updated.sessionId) {
        throw new Error('Meeting did not return a coaching session.')
      }
      if (mode === 'text' && inTeams) {
        const botChatUrl = teamsBotJoinChatUrl(meeting.id)
        if (botChatUrl) {
          window.location.assign(botChatUrl)
          return
        }
      }
      navigate(
        mode === 'voice'
          ? voicePracticePath(updated.sessionId, inTeams)
          : textPracticePath(updated.sessionId, inTeams, meeting.id),
      )
    } catch (err) {
      showError(getApiErrorMessage(err, 'Unable to join this meeting.'))
      setJoining(null)
    }
  }

  useEffect(() => {
    if (!meeting || autoStarted.current || joining) return
    const requested = searchParams.get('mode')
    if (requested !== 'text' && requested !== 'voice') return
    if (meeting.status === 'Completed') return
    autoStarted.current = true
    void startSession(requested)
    // startSession is stable enough for this one-shot auto-join
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [meeting, searchParams])

  // #8: Poll meeting + transcript while live (or after a cancel, so a late join appears).
  // We keep polling for 90s after a user cancel, not forever.
  const isOneToOne = Boolean(meeting && (meeting.joinState === 'OneToOneCall' || meeting.twoWayPeerCall))
  useEffect(() => {
    if (!meeting || meeting.status === 'Completed') return
    const shouldPollLive = liveWaiting || isInMeetingCoachJoin(meeting) || isOneToOne
    const shouldPollAfterCancel = liveCancelled
    if (!shouldPollLive && !shouldPollAfterCancel) return
    let active = true
    const meetingIdForPoll = meeting.id
    const cancelledAt = liveCancelled ? Date.now() : 0
    async function poll() {
      if (liveCancelled && Date.now() - cancelledAt > 90_000) return
      try {
        const data = await getMeeting(meetingIdForPoll)
        if (!active) return
        setMeeting(data)
        if (data.sessionId) {
          try {
            const session = await getSession(data.sessionId)
            if (active) setLiveMessages(session.messages ?? [])
          } catch {
            // Transcript is a hint only; the live call may still be fine.
          }
        }
        if (data.status === 'Completed' && data.sessionId && data.hasFeedback) {
          setLiveWaiting(false)
          setLiveCancelled(false)
          navigate(feedbackPath(data.sessionId, inTeams))
        } else if (data.status === 'Completed') {
          setLiveWaiting(false)
          if (data.sessionId && !data.hasFeedback) {
            showError('The meeting ended, but feedback needs at least one spoken learner turn.')
          }
        }
      } catch {
        // Keep waiting until complete/feedback finishes after hang-up.
      }
    }
    void poll()
    const timer = window.setInterval(() => void poll(), 3000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [meeting, liveWaiting, liveCancelled, isOneToOne, inTeams, navigate])

  async function endLiveAndGetFeedback() {
    if (!meeting || ending) return
    setEnding(true)
    clearError()
    try {
      const updated = await completeMeeting(meeting.id)
      setMeeting(updated)
      setLiveWaiting(false)
      if (updated.sessionId && updated.hasFeedback) {
        navigate(feedbackPath(updated.sessionId, inTeams))
      } else if (updated.sessionId) {
        showError('The meeting ended, but feedback needs at least one spoken learner turn.')
      }
    } catch (err) {
      showError(getApiErrorMessage(err, 'Unable to complete meeting.'))
    } finally {
      setEnding(false)
    }
  }

  if (loading) {
    return (
      <Box display="flex" justifyContent="center" py={6}>
        <CircularProgress />
      </Box>
    )
  }

  if (!meeting) {
    return <Alert severity="error">{error ?? 'Meeting not found.'}</Alert>
  }

  const completed = meeting.status === 'Completed' || meetingCanViewFeedback(meeting)
  // The coach is already in the Teams meeting, so show a status card instead of join options.
  const coachInMeeting = liveWaiting || isInMeetingCoachJoin(meeting)
  const isOneToOneCard = !completed && (meeting.joinState === 'OneToOneCall' || meeting.twoWayPeerCall === true)
  const nativeTeamsUrl = resolveNativeTeamsJoinUrl(meeting)
  const busy = liveJoining || ringing || joining !== null
  const liveConversation = deriveLiveConversationState(liveMessages)

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          Join coaching meeting
        </Typography>
        <Typography color="text.secondary">
          Join the Teams meeting and talk to WAI Coach in real time. If live audio cannot connect,
          WAI Coach calls you one-to-one instead.
        </Typography>
      </Box>

      {error ? (
        <Alert
          severity="error"
          action={
            errorRetry ? (
              <Button color="inherit" size="small" onClick={() => errorRetry()}>
                Try again
              </Button>
            ) : undefined
          }
        >
          {error}
        </Alert>
      ) : null}

      <Paper sx={{ p: 3 }}>
        <Stack spacing={1.5}>
          <Stack direction="row" spacing={1} alignItems="center">
            <Typography variant="h5">{meeting.title}</Typography>
            <Chip size="small" label={meeting.status} />
          </Stack>
          <Typography color="text.secondary">
            Scenario: {meeting.scenarioName}
          </Typography>
          <Typography color="text.secondary">
            When: {new Date(meeting.scheduledAt).toLocaleString()}
          </Typography>
          <Typography color="text.secondary">
            Assigned to: {meeting.userName}
          </Typography>
          {meeting.agenda ? (
            <Box>
              <Typography variant="subtitle2" sx={{ mt: 1 }}>
                Agenda
              </Typography>
              <Typography color="text.secondary" sx={{ whiteSpace: 'pre-line' }}>
                {meeting.agenda}
              </Typography>
            </Box>
          ) : null}
        </Stack>
      </Paper>

      {completed ? (
        <Paper sx={{ p: 3 }}>
          <Typography gutterBottom>This meeting has already ended.</Typography>
          {meeting.sessionId ? (
            <Button
              variant="contained"
              onClick={() => navigate(feedbackPath(meeting.sessionId!, inTeams))}
            >
              View feedback
            </Button>
          ) : null}
        </Paper>
      ) : coachInMeeting || isOneToOneCard ? (
        <Paper sx={{ p: 3, border: '1px solid', borderColor: 'success.main' }}>
          <Stack spacing={2} alignItems="flex-start">
            <Stack direction="row" spacing={1} alignItems="center">
              <Chip
                size="small"
                color="success"
                label={isOneToOneCard ? 'One-to-one call' : 'In meeting'}
              />
              <Typography variant="h6">
                {isOneToOneCard ? 'WAI Coach is calling you' : 'WAI Coach is in the meeting'}
              </Typography>
            </Stack>
            <Typography color="text.secondary">{joinLiveStatusMessage(meeting)}</Typography>
            <LiveStateBox
              label={liveConversation.label}
              detail={liveConversation.detail}
              turns={liveConversation.turns}
              lastHeard={liveConversation.lastHeard}
              lastReply={liveConversation.lastReply}
              hasTranscript={liveMessages.length > 0}
            />
            <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
              <Button variant="contained" disabled={ending} onClick={() => void endLiveAndGetFeedback()}>
                {ending ? 'Ending…' : 'End & get feedback'}
              </Button>
              {nativeTeamsUrl ? (
                <Button variant="outlined" onClick={() => openTeamsMeetingWindow(meeting)}>
                  {isOneToOneCard ? 'Open Teams meeting' : 'Rejoin Teams meeting'}
                </Button>
              ) : null}
            </Stack>
            <Typography variant="caption" color="text.secondary">
              Leave the Teams meeting when you are done. Feedback is generated automatically.
              Say “goodbye” or click End & get feedback.
            </Typography>
          </Stack>
        </Paper>
      ) : (
        <Stack spacing={2}>
          <ModeCard
            title="Join meeting"
            description="Opens the Teams meeting and connects WAI Coach to live audio. If audio cannot connect within about a minute, WAI Coach calls you one-to-one so you can still talk."
            icon={<Groups />}
            disabled={busy}
            loading={liveJoining}
            primary
            onClick={() => void startLiveMeeting()}
          />

          {liveJoining ? (
            <LiveJoinProgress
              elapsedSeconds={liveElapsed}
              status={joinStatus}
              onCancel={cancelLiveJoin}
            />
          ) : null}
          {callHint && !liveJoining ? <Alert severity="info">{callHint}</Alert> : null}

          <Stack direction="row" spacing={1} alignItems="center" useFlexGap flexWrap="wrap">
            <Typography variant="body2" color="text.secondary">
              Cannot join the meeting?
            </Typography>
            <Button
              size="small"
              startIcon={<PhoneInTalk />}
              disabled={busy}
              onClick={() => void startTwoWayCall()}
            >
              {ringing ? 'Calling you…' : 'Call me instead (one-to-one)'}
            </Button>
          </Stack>

          <Typography variant="subtitle2" color="text.secondary">
            Other options
          </Typography>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
            <ModeCard
              title="Chat with AI"
              description="Continue in the Teams chat tab instead of a live call."
              icon={<ChatBubbleOutline />}
              disabled={busy}
              loading={joining === 'text'}
              onClick={() => void startSession('text')}
            />
            <ModeCard
              title="Practice with microphone"
              description="Use the web microphone page instead of a Teams call."
              icon={<MicNone />}
              disabled={busy}
              loading={joining === 'voice'}
              onClick={() => void startSession('voice')}
            />
          </Stack>
        </Stack>
      )}
    </Stack>
  )
}

function LiveJoinProgress({
  elapsedSeconds,
  status,
  onCancel,
}: {
  elapsedSeconds: number
  status: JoinStatus | null
  onCancel: () => void
}) {
  const info = describeJoinStatus(status)
  return (
    <Paper sx={{ p: 2 }} role="status" aria-live="polite">
      <Stack spacing={2}>
        <Stack direction="row" justifyContent="space-between" alignItems="center" useFlexGap flexWrap="wrap">
          <Typography variant="subtitle2">Connecting WAI Coach to the meeting</Typography>
          <Typography variant="caption" color="text.secondary">
            Elapsed {formatElapsed(elapsedSeconds)}
          </Typography>
        </Stack>
        <LinearProgress />
        <Box>
          <Typography variant="subtitle1" fontWeight={600}>
            {info.title}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {info.whatToDo}
          </Typography>
        </Box>
        <Stack spacing={1.5}>
          {info.steps.map((step) => (
            <Stack key={step.label} direction="row" spacing={1} alignItems="center">
              {step.state === 'done' ? (
                <CheckCircle color="success" fontSize="small" />
              ) : step.state === 'current' ? (
                <CircularProgress size={18} color="inherit" />
              ) : (
                <RadioButtonUnchecked color="action" fontSize="small" />
              )}
              <Box>
                <Typography variant="body2" fontWeight={step.state === 'current' ? 700 : 400}>
                  {step.label}
                </Typography>
                <Typography variant="caption" color="text.secondary">
                  {step.detail}
                </Typography>
              </Box>
            </Stack>
          ))}
        </Stack>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} useFlexGap flexWrap="wrap">
          <Button variant="outlined" color="secondary" onClick={onCancel}>
            Cancel connecting
          </Button>
          <Typography variant="caption" color="text.secondary" sx={{ alignSelf: 'center' }}>
            Cancelling stops waiting on this page so you can use Chat or microphone options. The server may still finish joining.
          </Typography>
        </Stack>
      </Stack>
    </Paper>
  )
}

function LiveStateBox({
  label,
  detail,
  turns,
  lastHeard,
  lastReply,
  hasTranscript,
}: {
  label: string
  detail: string
  turns: number
  lastHeard?: string
  lastReply?: string
  hasTranscript: boolean
}) {
  const color: 'success' | 'warning' | 'info' = label.includes('thinking')
    ? 'warning'
    : label.includes('just spoke')
      ? 'success'
      : 'info'
  return (
    <Paper variant="outlined" sx={{ p: 2, width: '100%' }} aria-live="polite">
      <Stack spacing={1}>
        <Stack direction="row" spacing={1} alignItems="center" useFlexGap flexWrap="wrap">
          <Chip size="small" color={color} label={label} />
          <Chip size="small" variant="outlined" label={`Turns: ${turns}`} />
        </Stack>
        <Typography variant="body2" color="text.secondary">
          {detail}
        </Typography>
        {lastHeard ? (
          <Typography variant="body2" sx={{ overflowWrap: 'anywhere' }}>
            <strong>Last heard:</strong> “{truncateText(lastHeard, 140)}”
          </Typography>
        ) : null}
        {lastReply ? (
          <Typography variant="body2" color="text.secondary" sx={{ overflowWrap: 'anywhere' }}>
            <strong>Coach replied:</strong> “{truncateText(lastReply, 140)}”
          </Typography>
        ) : null}
        {!hasTranscript ? (
          <Typography variant="caption" color="text.secondary">
            Transcript updates every few seconds. If we have not heard you yet, check that you are unmuted in Teams.
          </Typography>
        ) : null}
      </Stack>
    </Paper>
  )
}

function truncateText(value: string, max: number): string {
  const trimmed = value.trim()
  return trimmed.length <= max ? trimmed : `${trimmed.slice(0, max - 1)}…`
}

function ModeCard({
  title,
  description,
  icon,
  primary,
  disabled,
  loading,
  onClick,
}: {
  title: string
  description: string
  icon: ReactNode
  primary?: boolean
  disabled: boolean
  loading: boolean
  onClick: () => void
}) {
  return (
    <Paper
      sx={{
        flex: 1,
        p: 3,
        border: '1px solid',
        borderColor: primary ? 'primary.main' : 'divider',
      }}
    >
      <Stack spacing={2} alignItems="flex-start">
        <Box sx={{ color: 'primary.main' }}>{icon}</Box>
        <Typography variant="h5">{title}</Typography>
        <Typography color="text.secondary">{description}</Typography>
        <Button variant={primary ? 'contained' : 'outlined'} disabled={disabled} onClick={onClick}>
          {loading ? 'Joining…' : title}
        </Button>
      </Stack>
    </Paper>
  )
}
