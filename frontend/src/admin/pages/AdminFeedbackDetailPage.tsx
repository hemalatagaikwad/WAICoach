import { useEffect, useState } from 'react'
import { Alert, Box, Button, Stack } from '@mui/material'
import { useNavigate, useParams } from 'react-router-dom'
import { getApiErrorMessage } from '../../api/client'
import { getFeedback } from '../../api/waiCoachApi'
import FeedbackSummary from '../../components/FeedbackSummary'
import GoldenRulesScorecard from '../../components/GoldenRulesScorecard'
import QuestionReviewList from '../../components/QuestionReviewList'
import type { Feedback } from '../../types'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'

export default function AdminFeedbackDetailPage() {
  const { sessionId } = useParams<{ sessionId: string }>()
  const navigate = useNavigate()
  const [feedback, setFeedback] = useState<Feedback | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      if (!sessionId) return
      setLoading(true)
      setError(null)
      try {
        const data = await getFeedback(sessionId)
        if (active) setFeedback(data)
      } catch (err) {
        if (active) {
          setError(getApiErrorMessage(err, 'Unable to load feedback for this session.'))
        }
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
    return <LoadingBlock label="Loading feedback…" />
  }

  if (error || !feedback) {
    return (
      <Box>
        <AdminPageHeader
          title="Feedback"
          actions={
            <Button variant="outlined" onClick={() => navigate('/admin/feedback')}>
              Back to feedback
            </Button>
          }
        />
        <EmptyState
          title="Feedback not available"
          description={error ?? 'No feedback found for this session.'}
        />
      </Box>
    )
  }

  return (
    <Box>
      <AdminPageHeader
        title="Feedback / score details"
        subtitle={`Session ${sessionId}`}
        actions={
          <Stack direction="row" spacing={1}>
            <Button variant="outlined" onClick={() => navigate('/admin/feedback')}>
              Back to feedback
            </Button>
            <Button variant="outlined" onClick={() => navigate('/admin/sessions')}>
              Sessions
            </Button>
          </Stack>
        }
      />

      <Alert severity="info" sx={{ mb: 2 }}>
        Loaded from existing API: GET /api/sessions/{'{id}'}/feedback
      </Alert>

      <Stack spacing={2}>
        <FeedbackSummary feedback={feedback} />
        <GoldenRulesScorecard
          rules={feedback.goldenRules}
          title={
            (feedback.questionReviews?.length ?? 0) > 0
              ? 'Interview criteria'
              : 'Golden Rules scorecard'
          }
        />
        <QuestionReviewList reviews={feedback.questionReviews ?? []} />
      </Stack>
    </Box>
  )
}
