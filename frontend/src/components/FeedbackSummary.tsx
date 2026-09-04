import { Box, Chip, List, ListItem, ListItemText, Paper, Stack, Typography } from '@mui/material'
import type { Feedback } from '../types'

interface FeedbackSummaryProps {
  feedback: Feedback
}

export default function FeedbackSummary({ feedback }: FeedbackSummaryProps) {
  return (
    <Stack spacing={3}>
      <Paper sx={{ p: 3 }}>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={3} alignItems="center">
          <Box textAlign="center">
            <Typography variant="overline" color="text.secondary">
              Overall score
            </Typography>
            <Typography variant="h2" color="primary.main">
              {feedback.overallScore}/10
            </Typography>
          </Box>
          <Box>
            <Typography variant="subtitle2" color="text.secondary">
              Customer sentiment
            </Typography>
            <Chip
              label={feedback.customerSentiment}
              color={
                feedback.customerSentiment === 'Positive'
                  ? 'success'
                  : feedback.customerSentiment === 'Negative'
                    ? 'error'
                    : 'default'
              }
              sx={{ mt: 0.5 }}
            />
          </Box>
        </Stack>
      </Paper>

      <Paper sx={{ p: 3 }}>
        <Typography variant="h5" gutterBottom>
          What went well
        </Typography>
        <List>
          {feedback.strengths.map((item) => (
            <ListItem key={item} sx={{ px: 0 }}>
              <ListItemText primary={item} />
            </ListItem>
          ))}
        </List>
      </Paper>

      <Paper sx={{ p: 3 }}>
        <Typography variant="h5" gutterBottom>
          Opportunities to improve
        </Typography>
        <List>
          {feedback.improvements.map((item) => (
            <ListItem key={item} sx={{ px: 0 }}>
              <ListItemText primary={item} />
            </ListItem>
          ))}
        </List>
      </Paper>
    </Stack>
  )
}
