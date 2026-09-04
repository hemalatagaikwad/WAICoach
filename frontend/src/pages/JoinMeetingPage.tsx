import { useEffect, useRef, useState, type ReactNode } from 'react'
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
  Paper,
  Stack,
  Typography,
} from '@mui/material'
import { ChatBubbleOutline, MicNone } from '@mui/icons-material'
import { useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { getMeeting, joinMeeting } from '../api/waiCoachApi'
import { setCurrentUserId } from '../currentUser'
import {
  feedbackPath,
  isTeamsPath,
  meetingCanViewFeedback,
  teamsBotJoinChatUrl,
  teamsMeetingJoinUrl,
  textPracticePath,
  voicePracticePath,
} from '../utils/appRoutes'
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
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      if (!meetingId) return
      setLoading(true)
      setError(null)
      try {
        const data = await getMeeting(meetingId)
        if (!active) return
        setMeeting(data)
      } catch (err) {
        if (active) setError(getApiErrorMessage(err, 'Unable to load this meeting.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [meetingId])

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

  async function startSession(mode: JoinMode) {
    if (!meeting || joining) return
    if (meeting.status === 'Completed') {
      if (meeting.sessionId) navigate(feedbackPath(meeting.sessionId, inTeams))
      return
    }

    setJoining(mode)
    setError(null)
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
      setError(getApiErrorMessage(err, 'Unable to join this meeting.'))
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

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          Join coaching meeting
        </Typography>
        <Typography color="text.secondary">
          Choose chat or microphone to talk to the AI customer.
        </Typography>
      </Box>

      {error ? <Alert severity="error">{error}</Alert> : null}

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
        </Stack>
      </Paper>

      {completed ? (
        <Paper sx={{ p: 3 }}>
          <Typography gutterBottom>This meeting has already ended.</Typography>
          {meeting.sessionId ? (
            <Button
              variant="contained"
              onClick={() => navigate(feedbackPath(meeting.sessionId, inTeams))}
            >
              View feedback
            </Button>
          ) : null}
        </Paper>
      ) : (
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
          <ModeCard
            title="Chat with AI"
            description="Opens the Chat tab at the top (the real Teams chat) for this scheduled meeting."
            icon={<ChatBubbleOutline />}
            disabled={joining !== null}
            loading={joining === 'text'}
            primary
            onClick={() => void startSession('text')}
          />
          <ModeCard
            title="Talk with microphone"
            description="Speak to the AI customer. Your voice is transcribed, then the AI replies out loud."
            icon={<MicNone />}
            disabled={joining !== null}
            loading={joining === 'voice'}
            onClick={() => void startSession('voice')}
          />
        </Stack>
      )}

      {meetingId ? (
        <Button
          href={teamsMeetingJoinUrl(meetingId)}
          variant="outlined"
          target="_blank"
          rel="noreferrer"
        >
          Open in Teams
        </Button>
      ) : null}
    </Stack>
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
