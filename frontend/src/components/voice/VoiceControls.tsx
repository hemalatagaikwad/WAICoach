import { Mic, MicOff, Stop } from '@mui/icons-material'
import { Button, Stack } from '@mui/material'
import type { VoicePracticeState } from '../../types'

interface VoiceControlsProps {
  state: VoicePracticeState
  isMuted: boolean
  onStartSpeaking: () => void
  onStopSpeaking: () => void
  onToggleMute: () => void
  onEndSession: () => void
}

export default function VoiceControls({
  state,
  isMuted,
  onStartSpeaking,
  onStopSpeaking,
  onToggleMute,
  onEndSession,
}: VoiceControlsProps) {
  const listening = state === 'LISTENING'
  const inFlight =
    state === 'PROCESSING' || state === 'AI_THINKING' || state === 'PLAYING'
  const canStart = state === 'IDLE' || state === 'ERROR'

  return (
    <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5} flexWrap="wrap" useFlexGap>
      {!listening ? (
        <Button
          variant="contained"
          size="large"
          startIcon={<Mic />}
          onClick={onStartSpeaking}
          disabled={!canStart}
        >
          Start Speaking
        </Button>
      ) : (
        <Button
          variant="contained"
          color="warning"
          size="large"
          startIcon={<Stop />}
          onClick={onStopSpeaking}
        >
          Stop Speaking
        </Button>
      )}

      <Button
        variant="outlined"
        startIcon={isMuted ? <MicOff /> : <Mic />}
        onClick={onToggleMute}
        disabled={!listening}
      >
        {isMuted ? 'Unmute' : 'Mute'}
      </Button>

      <Button
        variant="outlined"
        color="secondary"
        onClick={onEndSession}
        disabled={state === 'ENDED' || listening || inFlight}
      >
        End Session
      </Button>
    </Stack>
  )
}
