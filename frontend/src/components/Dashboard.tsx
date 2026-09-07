import { useEffect, useState } from 'react'
import {
  Alert,
  Box,
  Button,
  CircularProgress,
  Paper,
  Stack,
  Typography,
} from '@mui/material'
import { Link as RouterLink, useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { getDashboardStats, getMyMeetings } from '../api/waiCoachApi'
import { meetingJoinPath, resolveMeetingJoinUrl } from '../utils/appRoutes'
import type { DashboardStats, MeetingSchedule } from '../types'

export default function Dashboard() {
  const navigate = useNavigate()
  const [stats, setStats] = useState<DashboardStats | null>(null)
  const [meetings, setMeetings] = useState<MeetingSchedule[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      try {
        const [statsData, meetingsData] = await Promise.all([getDashboardStats(), getMyMeetings()])
        if (!active) return
        setStats(statsData)
        setMeetings(meetingsData.filter((m) => m.status !== 'Completed').slice(0, 5))
      } catch (err) {
        if (active) setError(getApiErrorMessage(err, 'Unable to load dashboard stats.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [])

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          Welcome to WAI Coach
        </Typography>
        <Typography color="text.secondary" sx={{ maxWidth: 640 }}>
          Practice professional customer conversations with an AI persona, then
          receive structured coaching feedback on tone, trust building, and Golden
          Rules.
        </Typography>
      </Box>

      {loading && (
        <Box display="flex" justifyContent="center" py={4}>
          <CircularProgress />
        </Box>
      )}

      {error && <Alert severity="warning">{error}</Alert>}

      {stats && (
        <Paper sx={{ p: 3 }}>
          <Typography variant="h5" gutterBottom>
            Hello, {stats.userName}
          </Typography>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={3} sx={{ mt: 2 }}>
            <Stat label="Total sessions" value={String(stats.totalSessions)} />
            <Stat label="Completed" value={String(stats.completedSessions)} />
            <Stat
              label="Average score"
              value={stats.averageScore == null ? '—' : `${stats.averageScore}/10`}
            />
          </Stack>
        </Paper>
      )}

      {meetings.length > 0 && (
        <Paper sx={{ p: 3 }}>
          <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ mb: 2 }}>
            <Typography variant="h5">Upcoming meetings</Typography>
            <Button onClick={() => navigate('/meetings')}>View all</Button>
          </Stack>
          <Stack spacing={1.5}>
            {meetings.map((meeting) => (
              <Stack
                key={meeting.id}
                direction={{ xs: 'column', sm: 'row' }}
                spacing={1}
                justifyContent="space-between"
                alignItems={{ sm: 'center' }}
              >
                <Box>
                  <Typography fontWeight={600}>{meeting.title}</Typography>
                  <Typography variant="body2" color="text.secondary">
                    {meeting.scenarioName} · {new Date(meeting.scheduledAt).toLocaleString()} ·{' '}
                    {meeting.status}
                  </Typography>
                </Box>
                {meeting.status !== 'Completed' && (
                  <Stack direction="row" spacing={1}>
                    <Button
                      variant="contained"
                      size="small"
                      component={RouterLink}
                      to={meetingJoinPath(meeting.id)}
                    >
                      Join
                    </Button>
                    <Button
                      size="small"
                      href={resolveMeetingJoinUrl(meeting)}
                      target="_blank"
                      rel="noreferrer"
                    >
                      Open Teams meeting
                    </Button>
                  </Stack>
                )}
              </Stack>
            ))}
          </Stack>
        </Paper>
      )}

      <Stack direction="row" spacing={2}>
        <Button variant="contained" size="large" onClick={() => navigate('/scenarios')}>
          Start Practice
        </Button>
        <Button variant="outlined" size="large" onClick={() => navigate('/meetings')}>
          My meetings
        </Button>
      </Stack>
    </Stack>
  )
}

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <Box sx={{ flex: 1 }}>
      <Typography variant="body2" color="text.secondary">
        {label}
      </Typography>
      <Typography variant="h4">{value}</Typography>
    </Box>
  )
}
