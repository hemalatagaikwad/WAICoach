import { useEffect } from 'react'
import { AppBar, Box, Container, Toolbar, Typography } from '@mui/material'
import { Outlet, useLocation, useNavigate } from 'react-router-dom'
import UserSwitcher from './UserSwitcher'
import { useTeamsContext } from '../hooks/useTeamsContext'
import { meetingJoinPath } from '../utils/appRoutes'

export default function TeamsLayout() {
  const { subPageId } = useTeamsContext()
  const location = useLocation()
  const navigate = useNavigate()

  useEffect(() => {
    if (!subPageId) return
    const onTabHome =
      location.pathname === '/teams' ||
      location.pathname === '/teams/chat' ||
      location.pathname === '/teams/voice'
    if (onTabHome) {
      navigate(meetingJoinPath(subPageId, undefined, true), { replace: true })
    }
  }, [subPageId, location.pathname, navigate])

  return (
    <Box
      sx={{
        minHeight: '100vh',
        background:
          'radial-gradient(circle at top left, rgba(42,157,143,0.16), transparent 42%), linear-gradient(180deg, #F7F3E9 0%, #E8E2D4 100%)',
      }}
    >
      <AppBar
        position="sticky"
        elevation={0}
        sx={{ backgroundColor: 'rgba(15, 76, 92, 0.95)', backdropFilter: 'blur(8px)' }}
      >
        <Toolbar sx={{ minHeight: 56, gap: 1 }}>
          <Typography
            variant="subtitle1"
            sx={{ fontFamily: '"Fraunces", Georgia, serif', flexGrow: 1 }}
          >
            WAI Coach
          </Typography>
          <UserSwitcher />
        </Toolbar>
      </AppBar>

      <Container maxWidth="md" sx={{ py: { xs: 2, md: 3 } }}>
        <Outlet />
      </Container>
    </Box>
  )
}
