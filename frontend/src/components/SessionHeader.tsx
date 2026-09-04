import { Box, Paper, Typography } from '@mui/material'
import type { Scenario } from '../types'

interface SessionHeaderProps {
  scenario?: Scenario | null
  status?: string
}

export default function SessionHeader({ scenario, status }: SessionHeaderProps) {
  return (
    <Paper sx={{ p: 2.5 }}>
      <Typography variant="h4">{scenario?.personaName ?? 'Customer'}</Typography>
      <Typography color="text.secondary">
        {scenario?.personaRole}
        {scenario?.name ? ` · ${scenario.name}` : ''}
      </Typography>
      {status && (
        <Typography variant="caption" color="text.secondary" sx={{ mt: 0.5, display: 'block' }}>
          Status: {status}
        </Typography>
      )}
      <Box sx={{ mt: 1 }}>
        <Typography variant="body2" color="text.secondary">
          Stay in role as the Project Manager. The AI is the customer only.
        </Typography>
      </Box>
    </Paper>
  )
}
