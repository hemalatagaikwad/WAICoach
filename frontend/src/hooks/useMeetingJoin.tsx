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
import { completeMeeting, joinMeeting } from '../api/waiCoachApi'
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
            This starts (or resumes) the AI customer session in WAI Coach. Choose chat or
            microphone.
          </Typography>
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={closeJoin} disabled={joining}>
          Cancel
        </Button>
        <Button onClick={() => void confirmJoin('text')} disabled={joining}>
          {joining ? 'Joining…' : 'Text practice'}
        </Button>
        <Button variant="contained" onClick={() => void confirmJoin('voice')} disabled={joining}>
          Voice practice
        </Button>
      </DialogActions>
    </Dialog>
  )

  return { openJoin, openFeedback, dialog }
}
