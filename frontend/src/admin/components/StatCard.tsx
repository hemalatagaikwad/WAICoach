import { Paper, Typography } from '@mui/material'
import type { ReactNode } from 'react'

interface StatCardProps {
  label: string
  value: ReactNode
  helper?: string
  unavailable?: boolean
}

export default function StatCard({ label, value, helper, unavailable }: StatCardProps) {
  return (
    <Paper
      elevation={0}
      sx={{
        p: 2.5,
        height: '100%',
        border: '1px solid',
        borderColor: 'divider',
        opacity: unavailable ? 0.85 : 1,
      }}
    >
      <Typography variant="body2" color="text.secondary" gutterBottom>
        {label}
      </Typography>
      <Typography
        variant="h4"
        component="p"
        sx={{ color: unavailable ? 'text.secondary' : 'text.primary', fontWeight: 600 }}
      >
        {value}
      </Typography>
      {helper && (
        <Typography variant="caption" color="text.secondary" display="block" sx={{ mt: 0.75 }}>
          {helper}
        </Typography>
      )}
    </Paper>
  )
}
