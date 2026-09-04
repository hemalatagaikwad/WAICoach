import { useEffect, useState } from 'react'
import { Alert, Box, Button, CircularProgress, Stack, Typography } from '@mui/material'
import { useLocation, useNavigate, useParams } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { getFeedback } from '../api/waiCoachApi'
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
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      if (!sessionId) return
      try {
        const data = await getFeedback(sessionId)
        if (active) setFeedback(data)
      } catch (err) {
        if (active) setError(getApiErrorMessage(err, 'Unable to load feedback for this session.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [sessionId])

  if (loading) {
    return (
      <Box display="flex" justifyContent="center" py={6}>
        <CircularProgress />
      </Box>
    )
  }

  if (!feedback) {
    return <Alert severity="error">{error ?? 'Feedback not found.'}</Alert>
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
