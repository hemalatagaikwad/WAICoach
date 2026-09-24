import { useEffect, useState } from 'react'
import { Alert, Box, Button, CircularProgress, Stack, Typography } from '@mui/material'
import { useLocation, useNavigate, useParams } from 'react-router-dom'
import axios from 'axios'
import { getApiErrorMessage } from '../api/client'
import { completeSession, getFeedback } from '../api/waiCoachApi'
import type { Feedback } from '../types'
import FeedbackSummary from '../components/FeedbackSummary'
import GoldenRulesScorecard from '../components/GoldenRulesScorecard'
import { isTeamsPath, practiceHomePath } from '../utils/appRoutes'

export default function FeedbackPage() {
  const { sessionId } = useParams<{ sessionId: string }>()
  const navigate = useNavigate()
  const location = useLocation()
  const inTeams = isTeamsPath(location.pathname)
  const [feedback, setFeedback] = useState<Feedback | null>(null)
  const [loading, setLoading] = useState(true)
  const [generating, setGenerating] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      if (!sessionId) return
      let lastError: unknown
      for (let attempt = 0; attempt < 8 && active; attempt++) {
        try {
          const data = await getFeedback(sessionId)
          if (active) {
            setFeedback(data)
            setError(null)
            setLoading(false)
          }
          return
        } catch (err) {
          lastError = err
          const status = axios.isAxiosError(err) ? err.response?.status : undefined
          if (status && status !== 404) {
            break
          }
          await new Promise((resolve) => window.setTimeout(resolve, 2000))
        }
      }

      if (!active) return

      try {
        setGenerating(true)
        const generated = await completeSession(sessionId)
        if (active) {
          setFeedback(generated)
          setError(null)
          setLoading(false)
        }
        return
      } catch (err) {
        lastError = err
      } finally {
        if (active) {
          setGenerating(false)
        }
      }

      if (active) {
        setError(getApiErrorMessage(lastError, 'Unable to load feedback for this session.'))
        setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [sessionId])

  async function handleGenerateFeedback() {
    if (!sessionId) return
    setGenerating(true)
    setError(null)
    try {
      const generated = await completeSession(sessionId)
      setFeedback(generated)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to generate feedback for this session.'))
    } finally {
      setGenerating(false)
    }
  }

  if (loading) {
    return (
      <Box display="flex" flexDirection="column" alignItems="center" py={6} gap={2}>
        <CircularProgress />
        <Typography color="text.secondary">
          {generating ? 'Generating feedback from your conversation…' : 'Loading feedback…'}
        </Typography>
      </Box>
    )
  }

  if (!feedback) {
    return (
      <Stack spacing={2}>
        <Alert severity="error">{error ?? 'Feedback not found for this session.'}</Alert>
        <Typography color="text.secondary">
          Feedback is created when the meeting ends and you spoke at least once. If the call ended
          abruptly, try generating it now.
        </Typography>
        <Button variant="contained" disabled={generating} onClick={() => void handleGenerateFeedback()}>
          {generating ? 'Generating…' : 'Generate feedback now'}
        </Button>
      </Stack>
    )
  }

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          Feedback Result
        </Typography>
        <Typography color="text.secondary">
          Coaching summary based on the full conversation transcript.
        </Typography>
      </Box>

      <FeedbackSummary feedback={feedback} />
      <GoldenRulesScorecard rules={feedback.goldenRules} />

      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
        <Button variant="contained" onClick={() => navigate(practiceHomePath(inTeams))}>
          Practice again
        </Button>
        {!inTeams && (
          <Button variant="outlined" onClick={() => navigate('/dashboard')}>
            Back to dashboard
          </Button>
        )}
      </Stack>
    </Stack>
  )
}
