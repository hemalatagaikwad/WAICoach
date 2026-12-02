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
  Step,
  StepLabel,
  Stepper,
  Typography,
} from '@mui/material'
import { ChatBubbleOutline, Groups, MicNone, PhoneInTalk } from '@mui/icons-material'
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { callMeetingLearner, completeMeeting, getMeeting, joinMeeting, joinMeetingLive } from '../api/waiCoachApi'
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
import { LIVE_JOIN_STEPS, formatElapsed, friendlyJoinError, liveJoinStepIndex } from '../utils/liveJoin'
import type { MeetingSchedule } from '../types'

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
    clearError()
    setCallHint(null)
    // Must run synchronously inside the click handler so the browser does not block it.
    if (openTeams) openTeamsMeetingWindow(meeting)
    try {
      setCurrentUserId(meeting.userId)
      const updated = await joinMeetingLive(meeting.id)
      setMeeting(updated)
      setCallHint(joinLiveStatusMessage(updated))
      if (isInMeetingCoachJoin(updated)) {
        setLiveWaiting(true)
      }
    } catch (err) {
      // Teams already opened on the first attempt, so a retry does not open it again.
      showError(
        friendlyJoinError(err, 'Unable to start live join.'),
        () => void startLiveMeeting(false),
      )
    } finally {
      setLiveJoining(false)
    }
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

  useEffect(() => {
    if (!meeting || meeting.status === 'Completed') return
    if (!liveWaiting && !isInMeetingCoachJoin(meeting)) return
    let active = true
    const timer = window.setInterval(async () => {
      try {
        const data = await getMeeting(meeting.id)
        if (!active) return
        setMeeting(data)
        if (data.status === 'Completed' && data.sessionId && data.hasFeedback) {
          setLiveWaiting(false)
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
    }, 3000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [meeting, liveWaiting, inTeams, navigate])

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
  const nativeTeamsUrl = resolveNativeTeamsJoinUrl(meeting)
  const busy = liveJoining || ringing || joining !== null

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
      ) : coachInMeeting ? (
        <Paper sx={{ p: 3, border: '1px solid', borderColor: 'success.main' }}>
          <Stack spacing={2} alignItems="flex-start">
            <Stack direction="row" spacing={1} alignItems="center">
              <Chip size="small" color="success" label="In meeting" />
              <Typography variant="h6">WAI Coach is in the meeting</Typography>
            </Stack>
            <Typography color="text.secondary">{joinLiveStatusMessage(meeting)}</Typography>
            <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
              <Button variant="contained" disabled={ending} onClick={() => void endLiveAndGetFeedback()}>
                {ending ? 'Ending…' : 'End & get feedback'}
              </Button>
              {nativeTeamsUrl ? (
                <Button variant="outlined" onClick={() => openTeamsMeetingWindow(meeting)}>
                  Rejoin Teams meeting
                </Button>
              ) : null}
            </Stack>
            <Typography variant="caption" color="text.secondary">
              Leave the Teams meeting when you are done. Feedback is generated automatically.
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

          {liveJoining ? <LiveJoinProgress elapsedSeconds={liveElapsed} /> : null}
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

function LiveJoinProgress({ elapsedSeconds }: { elapsedSeconds: number }) {
  const activeStep = liveJoinStepIndex(elapsedSeconds)
  return (
    <Paper sx={{ p: 2 }} role="status">
      <Stack spacing={1.5}>
        <Stack direction="row" justifyContent="space-between" alignItems="center">
          <Typography variant="subtitle2">Connecting WAI Coach to the meeting</Typography>
          <Typography variant="caption" color="text.secondary">
            Elapsed {formatElapsed(elapsedSeconds)}
          </Typography>
        </Stack>
        <LinearProgress />
        <Stepper activeStep={activeStep} orientation="vertical">
          {LIVE_JOIN_STEPS.map((label) => (
            <Step key={label}>
              <StepLabel>{label}</StepLabel>
            </Step>
          ))}
        </Stepper>
        <Typography variant="caption" color="text.secondary">
          Progress is an estimate. This usually takes under a minute.
        </Typography>
      </Stack>
    </Paper>
  )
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
