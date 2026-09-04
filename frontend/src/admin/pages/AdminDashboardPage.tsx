import { useEffect, useState } from 'react'
import {
  Alert,
  Box,
  Grid,
  Paper,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Typography,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import { getAdminDashboardSummary } from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import StatCard from '../components/StatCard'
import type { AdminDashboardSummary } from '../types'

export default function AdminDashboardPage() {
  const [summary, setSummary] = useState<AdminDashboardSummary | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      setLoading(true)
      setError(null)
      try {
        const data = await getAdminDashboardSummary()
        if (active) setSummary(data)
      } catch (err) {
        if (active) {
          setError(getApiErrorMessage(err, 'Unable to load admin dashboard summary.'))
        }
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [])

  if (loading) {
    return <LoadingBlock label="Loading admin dashboard…" />
  }

  if (error) {
    return <Alert severity="error">{error}</Alert>
  }

  if (!summary) {
    return (
      <EmptyState
        title="No dashboard data"
        description="The admin dashboard summary API returned no data."
      />
    )
  }

  return (
    <Box>
      <AdminPageHeader
        title="Admin Dashboard"
        subtitle="Organization-wide L&D progress from GET /api/admin/dashboard/summary."
      />

      <Grid container spacing={2} sx={{ mb: 3 }}>
        <Grid item xs={12} sm={6} md={4}>
          <StatCard label="Total participants" value={summary.totalParticipants} />
        </Grid>
        <Grid item xs={12} sm={6} md={4}>
          <StatCard label="Active participants" value={summary.activeParticipants} />
        </Grid>
        <Grid item xs={12} sm={6} md={4}>
          <StatCard label="Sessions completed" value={summary.sessionsCompleted} />
        </Grid>
        <Grid item xs={12} sm={6} md={4}>
          <StatCard label="Average score" value={summary.averageScore ?? '—'} />
        </Grid>
        <Grid item xs={12} sm={6} md={4}>
          <StatCard label="Completion rate" value={`${summary.completionRate}%`} />
        </Grid>
      </Grid>

      <Typography variant="h6" sx={{ mb: 1.5 }}>
        Role-wise progress
      </Typography>
      {summary.roleProgress.length === 0 ? (
        <EmptyState
          title="No role progress yet"
          description="Add participants and complete sessions to see role-wise progress."
        />
      ) : (
        <TableContainer
          component={Paper}
          elevation={0}
          sx={{ border: '1px solid', borderColor: 'divider', mb: 3 }}
        >
          <Table size="small" aria-label="Role-wise progress">
            <TableHead>
              <TableRow>
                <TableCell>Role</TableCell>
                <TableCell align="right">Participants</TableCell>
                <TableCell align="right">Completed sessions</TableCell>
                <TableCell align="right">Average score</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {summary.roleProgress.map((row) => (
                <TableRow key={row.role} hover>
                  <TableCell>{row.role}</TableCell>
                  <TableCell align="right">{row.participants}</TableCell>
                  <TableCell align="right">{row.completedSessions}</TableCell>
                  <TableCell align="right">{row.averageScore ?? '—'}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}

      <Typography variant="h6" sx={{ mb: 1.5 }}>
        Recent sessions
      </Typography>
      {summary.recentSessions.length === 0 ? (
        <EmptyState
          title="No recent sessions"
          description="Practice sessions will appear here after learners start conversations."
        />
      ) : (
        <TableContainer
          component={Paper}
          elevation={0}
          sx={{ border: '1px solid', borderColor: 'divider', mb: 3 }}
        >
          <Table size="small" aria-label="Recent sessions">
            <TableHead>
              <TableRow>
                <TableCell>Participant</TableCell>
                <TableCell>Role</TableCell>
                <TableCell>Scenario</TableCell>
                <TableCell>Started</TableCell>
                <TableCell>Status</TableCell>
                <TableCell align="right">Score</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {summary.recentSessions.map((row) => (
                <TableRow key={row.sessionId} hover>
                  <TableCell>{row.participantName}</TableCell>
                  <TableCell>{row.role}</TableCell>
                  <TableCell>{row.scenarioName}</TableCell>
                  <TableCell>{new Date(row.startedAt).toLocaleString()}</TableCell>
                  <TableCell>{row.status}</TableCell>
                  <TableCell align="right">{row.overallScore ?? '—'}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}

      <Typography variant="h6" sx={{ mb: 1.5 }}>
        Score trend
      </Typography>
      {summary.scoreTrend.length === 0 ? (
        <EmptyState
          title="No score trend yet"
          description="Completed sessions with scores will build the daily trend."
        />
      ) : (
        <TableContainer
          component={Paper}
          elevation={0}
          sx={{ border: '1px solid', borderColor: 'divider' }}
        >
          <Table size="small" aria-label="Score trend">
            <TableHead>
              <TableRow>
                <TableCell>Date</TableCell>
                <TableCell align="right">Sessions</TableCell>
                <TableCell align="right">Completed</TableCell>
                <TableCell align="right">Average score</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {summary.scoreTrend.map((row) => (
                <TableRow key={row.date} hover>
                  <TableCell>{row.date}</TableCell>
                  <TableCell align="right">{row.totalSessions}</TableCell>
                  <TableCell align="right">{row.completedSessions}</TableCell>
                  <TableCell align="right">{row.averageScore ?? '—'}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </Box>
  )
}
