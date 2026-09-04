import { AppBar, Box, Button, Container, Toolbar, Typography } from '@mui/material'
import { Link as RouterLink, Outlet } from 'react-router-dom'
import UserSwitcher from './UserSwitcher'

export default function Layout() {
  return (
    <Box
      sx={{
        minHeight: '100vh',
        background:
          'radial-gradient(circle at top left, rgba(42,157,143,0.16), transparent 42%), radial-gradient(circle at top right, rgba(227,100,20,0.10), transparent 36%), linear-gradient(180deg, #F7F3E9 0%, #E8E2D4 100%)',
      }}
    >
      <AppBar
        position="sticky"
        elevation={0}
        sx={{ backgroundColor: 'rgba(15, 76, 92, 0.95)', backdropFilter: 'blur(8px)' }}
      >
        <Toolbar sx={{ gap: 1 }}>
          <Typography
            component={RouterLink}
            to="/dashboard"
            variant="h6"
            sx={{
              color: 'inherit',
              textDecoration: 'none',
              fontFamily: '"Fraunces", Georgia, serif',
              mr: 2,
            }}
          >
            WAI Coach
          </Typography>
          <Button color="inherit" component={RouterLink} to="/dashboard">
            Dashboard
          </Button>
          <Button color="inherit" component={RouterLink} to="/scenarios">
            Scenarios
          </Button>
          <Button color="inherit" component={RouterLink} to="/meetings">
            Meetings
          </Button>
          <UserSwitcher />
        </Toolbar>
      </AppBar>

      <Container maxWidth="md" sx={{ py: { xs: 3, md: 5 } }}>
        <Outlet />
      </Container>
    </Box>
  )
}
