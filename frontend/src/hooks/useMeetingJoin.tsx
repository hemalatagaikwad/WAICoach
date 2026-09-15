import { useState } from 'react'
import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Stack,
  Typography,
} from '@mui/material'
import { useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { callMeetingLearner, completeMeeting, joinMeeting } from '../api/waiCoachApi'
import type { MeetingSchedule } from '../types'

type JoinMode = 'text' | 'voice'

export function useMeetingJoin() {
  const navigate = useNavigate()
  const [target, setTarget] = useState<MeetingSchedule | null>(null)
  const [joining, setJoining] = useState(false)
  const [error, setError] = useState<string | null>(null)

  function openJoin(meeting: MeetingSchedule) {
    setError(null)
    setTarget(meeting)
  }

  function closeJoin() {
    if (!joining) setTarget(null)
  }

  async function confirmTeamsCall() {
    if (!target) return
    setJoining(true)
    setError(null)
    try {
      const updated = await joinMeeting(target.id, target.userId)
      await callMeetingLearner(updated.id)
      setError(null)
      setTarget(null)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to start the one-to-one coach call.'))
    } finally {
      setJoining(false)
    }
  }

  async function confirmJoin(mode: JoinMode) {
    if (!target) return
    setJoining(true)
    setError(null)
    try {
      const updated = await joinMeeting(target.id, target.userId)
      if (!updated.sessionId) {
        throw new Error('Meeting did not return a coaching session.')
      }
      navigate(mode === 'voice' ? `/voice-practice/${updated.sessionId}` : `/practice/${updated.sessionId}`)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to join meeting.'))
    } finally {
      setJoining(false)
    }
  }

  async function openFeedback(meeting: MeetingSchedule) {
    if (meeting.sessionId) {
      navigate(`/feedback/${meeting.sessionId}`)
      return
    }
    const updated = await completeMeeting(meeting.id)
    if (updated.sessionId) {
      navigate(`/feedback/${updated.sessionId}`)
    }
  }

  const dialog = (
    <Dialog open={!!target} onClose={closeJoin} fullWidth maxWidth="sm">
      <DialogTitle>Join coaching meeting</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ mt: 1 }}>
          {error ? <Alert severity="error">{error}</Alert> : null}
          <Typography>
            {target?.title} — {target?.scenarioName}
          </Typography>
          <Typography color="text.secondary" variant="body2">
            WAI Coach will call you in Teams as a one-to-one conversation. Answer that incoming call
            to talk; the coach can hear you and will reply. Chat and microphone pages remain as practice options.
          </Typography>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={closeJoin} disabled={joining}>
          Cancel
        </Button>
        <Button
          variant="contained"
          disabled={joining}
          onClick={() => void confirmTeamsCall()}
        >
          {joining ? 'Calling…' : 'Talk to WAI Coach'}
        </Button>
        <Button onClick={() => void confirmJoin('text')} disabled={joining}>
          Text practice
        </Button>
        <Button onClick={() => void confirmJoin('voice')} disabled={joining}>
          Voice practice
        </Button>
      </DialogActions>
    </Dialog>
  )

  return { openJoin, openFeedback, dialog }
}
