import {
  Assessment,
  Badge,
  Dashboard as DashboardIcon,
  Feedback as FeedbackIcon,
  Groups,
  HowToReg,
  Menu as MenuIcon,
  MenuBook,
  Person,
  Rule,
  History,
  SignalCellularAlt,
  Event,
} from '@mui/icons-material'
import {
  AppBar,
  Box,
  Divider,
  Drawer,
  IconButton,
  List,
  ListItemButton,
  ListItemIcon,
  ListItemText,
  Toolbar,
  Typography,
  useMediaQuery,
  useTheme,
} from '@mui/material'
import { useState } from 'react'
import { Link as RouterLink, NavLink, Outlet } from 'react-router-dom'

const DRAWER_WIDTH = 260

const navItems = [
  { label: 'Dashboard', to: '/admin', icon: <DashboardIcon />, end: true },
  { label: 'Roles', to: '/admin/roles', icon: <Badge /> },
  { label: 'Personas', to: '/admin/personas', icon: <Person /> },
  { label: 'Scenarios', to: '/admin/scenarios', icon: <MenuBook /> },
  { label: 'Rubrics', to: '/admin/rubrics', icon: <Rule /> },
  { label: 'Difficulty', to: '/admin/difficulties', icon: <SignalCellularAlt /> },
  { label: 'Participants', to: '/admin/participants', icon: <Groups /> },
  { label: 'Enrollments', to: '/admin/enrollments', icon: <HowToReg /> },
  { label: 'Sessions', to: '/admin/sessions', icon: <History /> },
  { label: 'Meetings', to: '/admin/meetings', icon: <Event /> },
  { label: 'Feedback', to: '/admin/feedback', icon: <FeedbackIcon /> },
  { label: 'Reports', to: '/admin/reports', icon: <Assessment /> },
]

export default function AdminLayout() {
  const theme = useTheme()
  const isMobile = useMediaQuery(theme.breakpoints.down('md'))
  const [mobileOpen, setMobileOpen] = useState(false)

  const drawer = (
    <Box sx={{ display: 'flex', flexDirection: 'column', height: '100%' }}>
      <Toolbar sx={{ px: 2 }}>
        <Typography
          component={RouterLink}
          to="/admin"
          variant="h6"
          sx={{
            color: 'primary.main',
            textDecoration: 'none',
            fontFamily: '"Fraunces", Georgia, serif',
          }}
        >
          WAI Coach Admin
        </Typography>
      </Toolbar>
      <Divider />
      <List sx={{ flex: 1, px: 1, py: 1 }}>
        {navItems.map((item) => (
          <ListItemButton
            key={item.to}
            component={NavLink}
            to={item.to}
            end={item.end}
            onClick={() => setMobileOpen(false)}
            sx={{
              borderRadius: 2,
              mb: 0.5,
              '&.active': {
                bgcolor: 'primary.main',
                color: 'primary.contrastText',
                '& .MuiListItemIcon-root': { color: 'inherit' },
              },
            }}
          >
            <ListItemIcon sx={{ minWidth: 40 }}>{item.icon}</ListItemIcon>
            <ListItemText primary={item.label} />
          </ListItemButton>
        ))}
      </List>
      <Divider />
      <Box sx={{ p: 2 }}>
        <Typography
          component={RouterLink}
          to="/dashboard"
          variant="body2"
          color="text.secondary"
          sx={{ textDecoration: 'none', '&:hover': { color: 'primary.main' } }}
        >
          ← Back to learner app
        </Typography>
      </Box>
    </Box>
  )

  return (
    <Box sx={{ display: 'flex', minHeight: '100vh', bgcolor: 'background.default' }}>
      <AppBar
        position="fixed"
        elevation={0}
        sx={{
          width: { md: `calc(100% - ${DRAWER_WIDTH}px)` },
          ml: { md: `${DRAWER_WIDTH}px` },
          bgcolor: 'rgba(15, 76, 92, 0.96)',
        }}
      >
        <Toolbar>
          {isMobile && (
            <IconButton
              color="inherit"
              edge="start"
              aria-label="Open navigation"
              onClick={() => setMobileOpen(true)}
              sx={{ mr: 1 }}
            >
              <MenuIcon />
            </IconButton>
          )}
          <Typography variant="h6" noWrap sx={{ fontFamily: '"Fraunces", Georgia, serif' }}>
            L&amp;D Administration
          </Typography>
        </Toolbar>
      </AppBar>

      <Box component="nav" sx={{ width: { md: DRAWER_WIDTH }, flexShrink: { md: 0 } }}>
        <Drawer
          variant="temporary"
          open={mobileOpen}
          onClose={() => setMobileOpen(false)}
          ModalProps={{ keepMounted: true }}
          sx={{
            display: { xs: 'block', md: 'none' },
            '& .MuiDrawer-paper': { width: DRAWER_WIDTH, boxSizing: 'border-box' },
          }}
        >
          {drawer}
        </Drawer>
        <Drawer
          variant="permanent"
          open
          sx={{
            display: { xs: 'none', md: 'block' },
            '& .MuiDrawer-paper': {
              width: DRAWER_WIDTH,
              boxSizing: 'border-box',
              borderRight: '1px solid',
              borderColor: 'divider',
            },
          }}
        >
          {drawer}
        </Drawer>
      </Box>

      <Box
        component="main"
        sx={{
          flexGrow: 1,
          width: { md: `calc(100% - ${DRAWER_WIDTH}px)` },
          minWidth: 0,
        }}
      >
        <Toolbar />
        <Box sx={{ p: { xs: 2, md: 3 } }}>
          <Outlet />
        </Box>
      </Box>
    </Box>
  )
}
