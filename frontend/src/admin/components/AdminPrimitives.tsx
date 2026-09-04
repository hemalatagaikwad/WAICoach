import { Alert, Box, CircularProgress, Stack, Typography } from '@mui/material'
import type { ReactNode } from 'react'

export function AdminPageHeader({
  title,
  subtitle,
  actions,
}: {
  title: string
  subtitle?: string
  actions?: ReactNode
}) {
  return (
    <Stack
      direction={{ xs: 'column', sm: 'row' }}
      justifyContent="space-between"
      alignItems={{ xs: 'flex-start', sm: 'center' }}
      spacing={2}
      sx={{ mb: 3 }}
    >
      <Box>
        <Typography variant="h4" component="h1">
          {title}
        </Typography>
        {subtitle && (
          <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
            {subtitle}
          </Typography>
        )}
      </Box>
      {actions}
    </Stack>
  )
}

export function LoadingBlock({ label = 'Loading…' }: { label?: string }) {
  return (
    <Box display="flex" flexDirection="column" alignItems="center" justifyContent="center" py={8} gap={2}>
      <CircularProgress />
      <Typography color="text.secondary">{label}</Typography>
    </Box>
  )
}

export function EmptyState({
  title,
  description,
  action,
}: {
  title: string
  description: string
  action?: ReactNode
}) {
  return (
    <Box
      sx={{
        py: 6,
        px: 3,
        textAlign: 'center',
        border: '1px dashed',
        borderColor: 'divider',
        borderRadius: 2,
        bgcolor: 'background.paper',
      }}
    >
      <Typography variant="h6" gutterBottom>
        {title}
      </Typography>
      <Typography color="text.secondary" sx={{ mb: action ? 2 : 0, maxWidth: 520, mx: 'auto' }}>
        {description}
      </Typography>
      {action}
    </Box>
  )
}

/** Shown when a required admin API does not exist on the current backend. */
export function UnavailableState({
  title,
  endpointHint,
}: {
  title: string
  endpointHint: string
}) {
  return (
    <Alert severity="warning" variant="outlined" sx={{ borderRadius: 2 }}>
      <Typography variant="subtitle2" gutterBottom>
        {title}
      </Typography>
      <Typography variant="body2">
        API NOT AVAILABLE — {endpointHint}. This panel will populate when the backend exposes that
        contract. No placeholder business data is shown.
      </Typography>
    </Alert>
  )
}
