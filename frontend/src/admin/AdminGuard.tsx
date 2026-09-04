import { Outlet } from 'react-router-dom'
import { Alert, Box } from '@mui/material'
import { ToastProvider } from './components/ToastProvider'

/**
 * Route protection placeholder.
 * The current backend has no authentication/authorization endpoints or middleware.
 * This guard keeps the admin area isolated and ready for real auth without inventing login APIs.
 */
export default function AdminGuard() {
  return (
    <ToastProvider>
      <Box>
        <Alert severity="info" sx={{ borderRadius: 0 }}>
          Admin area — backend authentication is not configured yet. Access is not role-gated until
          an auth API is available.
        </Alert>
        <Outlet />
      </Box>
    </ToastProvider>
  )
}
