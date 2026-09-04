import { Paper, Typography } from '@mui/material'
import type { Scenario } from '../../types'

interface VoiceSessionHeaderProps {
  scenario?: Scenario | null
  status?: string
}

export default function VoiceSessionHeader({ scenario, status }: VoiceSessionHeaderProps) {
  return (
    <Paper sx={{ p: 2.5 }}>
      <Typography variant="overline" color="text.secondary">
        Voice practice
      </Typography>
      <Typography variant="h4" gutterBottom>
        {scenario?.name ?? 'Practice session'}
      </Typography>
      <Typography variant="h5">
        Customer: {scenario?.personaName ?? 'Customer'}
      </Typography>
      <Typography color="text.secondary">
        {scenario?.personaRole}
      </Typography>
      {status && (
        <Typography variant="caption" color="text.secondary" sx={{ mt: 1, display: 'block' }}>
          Session: {status}
        </Typography>
      )}
    </Paper>
  )
}
