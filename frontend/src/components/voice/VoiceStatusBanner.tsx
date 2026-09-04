import { Alert, Chip, Stack, Typography } from '@mui/material'
import type { VoicePracticeState } from '../../types'

const STATE_LABELS: Record<VoicePracticeState, string> = {
  IDLE: 'Ready — tap Start Speaking when you are ready',
  LISTENING: 'Listening...',
  PROCESSING: 'Processing your speech...',
  AI_THINKING: 'AI is thinking...',
  PLAYING: 'AI is responding...',
  ERROR: 'Something went wrong',
  ENDED: 'Session ended',
}

const STATE_COLORS: Record<
  VoicePracticeState,
  'default' | 'primary' | 'secondary' | 'success' | 'warning' | 'error' | 'info'
> = {
  IDLE: 'default',
  LISTENING: 'info',
  PROCESSING: 'warning',
  AI_THINKING: 'secondary',
  PLAYING: 'success',
  ERROR: 'error',
  ENDED: 'default',
}

interface VoiceStatusBannerProps {
  state: VoicePracticeState
  error?: string | null
}

export default function VoiceStatusBanner({ state, error }: VoiceStatusBannerProps) {
  return (
    <Stack spacing={1.5}>
      <Stack direction="row" spacing={1} alignItems="center" flexWrap="wrap" useFlexGap>
        <Typography variant="subtitle2" color="text.secondary">
          Status
        </Typography>
        <Chip label={state} color={STATE_COLORS[state]} size="small" />
        <Typography>{STATE_LABELS[state]}</Typography>
      </Stack>
      {error && <Alert severity="error">{error}</Alert>}
    </Stack>
  )
}
