import { Box, Chip, Paper, Stack, Typography } from '@mui/material'
import type { QuestionReview } from '../types'

interface QuestionReviewListProps {
  reviews: QuestionReview[]
}

function verdictColor(verdict: string): 'success' | 'warning' | 'error' | 'default' {
  switch (verdict) {
    case 'Correct':
      return 'success'
    case 'Partly correct':
      return 'warning'
    case 'Incorrect':
      return 'error'
    default:
      return 'default'
  }
}

/** Per-question review for interview scenarios. Renders nothing for role play. */
export default function QuestionReviewList({ reviews }: QuestionReviewListProps) {
  if (reviews.length === 0) {
    return null
  }

  return (
    <Paper sx={{ p: 3 }}>
      <Typography variant="h5" gutterBottom>
        Question review
      </Typography>
      <Stack spacing={2}>
        {reviews.map((review) => (
          <Box
            key={review.index}
            sx={{ p: 2, borderRadius: 2, backgroundColor: 'rgba(15,76,92,0.05)' }}
          >
            <Stack
              direction={{ xs: 'column', sm: 'row' }}
              justifyContent="space-between"
              spacing={1}
              mb={0.5}
            >
              <Typography fontWeight={700}>
                {review.index}. {review.question}
              </Typography>
              <Chip size="small" label={review.verdict} color={verdictColor(review.verdict)} />
            </Stack>
            <Typography variant="body2" color="text.secondary" sx={{ mb: 0.5 }}>
              Your answer: {review.learnerAnswer || 'No answer given.'}
            </Typography>
            <Typography color="text.secondary">{review.reason}</Typography>
            {review.betterAnswer && (
              <Typography sx={{ mt: 0.5 }}>
                <strong>Stronger answer:</strong> {review.betterAnswer}
              </Typography>
            )}
          </Box>
        ))}
      </Stack>
    </Paper>
  )
}
