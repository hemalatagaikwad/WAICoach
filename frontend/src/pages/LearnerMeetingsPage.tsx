import { useCallback, useEffect, useState } from 'react'
import {
  Alert,
  Box,
  Button,
  Chip,
  Paper,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tooltip,
  Typography,
} from '@mui/material'
import { Link as RouterLink, useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { completeMeeting, getMyMeetings, joinMeetingLive } from '../api/waiCoachApi'
import { isInMeetingCoachJoin, joinLiveStatusMessage, meetingCanViewFeedback, meetingJoinPath, openTeamsMeetingWindow, resolveMeetingJoinUrl } from '../utils/appRoutes'
import type { MeetingSchedule } from '../types'

export default function LearnerMeetingsPage() {
  const navigate = useNavigate()
  const [items, setItems] = useState<MeetingSchedule[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [hint, setHint] = useState<string | null>(null)
  const [busyId, setBusyId] = useState<string | null>(null)

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    setHint(null)
    try {
      setItems(await getMyMeetings())
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load your meetings.'))
      setItems([])
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  const liveMeetingIds = items
    .filter((row) => row.status !== 'Completed' && isInMeetingCoachJoin(row))
    .map((row) => row.id)
    .join(',')

  useEffect(() => {
    if (!liveMeetingIds) return
    let active = true
    const timer = window.setInterval(async () => {
      try {
        const latest = await getMyMeetings()
        if (!active) return
        setItems(latest)
        const done = latest.find(
          (row) =>
            liveMeetingIds.includes(row.id) &&
            row.status === 'Completed' &&
            row.sessionId &&
            row.hasFeedback,
        )
        if (done?.sessionId) {
          navigate(`/feedback/${done.sessionId}`)
        }
      } catch {
        // Keep waiting until complete/feedback runs after the live call ends.
      }
    }, 3000)
    return () => {
      active = false
      window.clearInterval(timer)
    }
  }, [liveMeetingIds, navigate])

  async function handleJoinLive(row: MeetingSchedule) {
    setBusyId(row.id)
    setHint(null)
    setError(null)
    if (openTeamsMeetingWindow(row)) {
      setHint('Teams is opening. If live audio connects, speak in the meeting. Otherwise answer the incoming WAI Coach one-to-one call.')
    }
    try {
      const updated = await joinMeetingLive(row.id)
      await load()
      setHint(joinLiveStatusMessage(updated))
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to start live join.'))
    } finally {
      setBusyId(null)
    }
  }

  async function handleComplete(id: string) {
    setBusyId(id)
    try {
      const updated = await completeMeeting(id)
      await load()
      if (updated.sessionId) {
        navigate(`/feedback/${updated.sessionId}`)
      }
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to complete meeting.'))
    } finally {
      setBusyId(null)
    }
  }

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          My meetings
        </Typography>
        <Typography color="text.secondary">
          Join opens a page where you can talk one-to-one with the AI. Answer the incoming WAI Coach call in Teams.
        </Typography>
      </Box>

      {error ? <Alert severity="error">{error}</Alert> : null}
      {hint ? <Alert severity="info">{hint}</Alert> : null}

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        {loading ? (
          <Typography color="text.secondary">Loading meetings…</Typography>
        ) : items.length === 0 ? (
          <Typography color="text.secondary">
            No meetings are assigned to you yet. An admin can schedule one from the Meetings page.
          </Typography>
        ) : (
          <TableContainer>
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>Title</TableCell>
                  <TableCell>Scenario</TableCell>
                  <TableCell>When</TableCell>
                  <TableCell>Status</TableCell>
                  <TableCell>Actions</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((row) => (
                  <TableRow key={row.id} hover>
                    <TableCell>
                      <Stack spacing={0}>
                        <Typography variant="body2">{row.title}</Typography>
                        {row.agenda ? (
                          <Tooltip title={row.agenda} placement="bottom-start">
                            <Typography
                              variant="caption"
                              color="text.secondary"
                              noWrap
                              sx={{ display: 'block', maxWidth: 220 }}
                            >
                              Agenda: {row.agenda}
                            </Typography>
                          </Tooltip>
                        ) : null}
                      </Stack>
                    </TableCell>
                    <TableCell>{row.scenarioName}</TableCell>
                    <TableCell>{new Date(row.scheduledAt).toLocaleString()}</TableCell>
                    <TableCell>
                      <Chip size="small" label={row.status} />
                    </TableCell>
                    <TableCell>
                      <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
                        {row.status !== 'Completed' && (
                          <Button
                            size="small"
                            variant="contained"
                            component={RouterLink}
                            to={meetingJoinPath(row.id)}
                          >
                            Join
                          </Button>
                        )}
                        {row.status !== 'Completed' && (
                          <Button
                            size="small"
                            disabled={busyId === row.id}
                            onClick={() => void handleJoinLive(row)}
                          >
                            Join live
                          </Button>
                        )}
                        {row.status === 'InProgress' && (
                          <Button
                            size="small"
                            disabled={busyId === row.id}
                            onClick={() => void handleComplete(row.id)}
                          >
                            End &amp; get feedback
                          </Button>
                        )}
                        {meetingCanViewFeedback(row) && (
                          <Button size="small" href={`/feedback/${row.sessionId}`}>
                            View feedback
                          </Button>
                        )}
                        {row.status !== 'Completed' && resolveMeetingJoinUrl(row) && (
                          <Button
                            size="small"
                            href={resolveMeetingJoinUrl(row)}
                            target="_blank"
                            rel="noreferrer"
                          >
                            Open Teams meeting
                          </Button>
                        )}
                      </Stack>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>
    </Stack>
  )
}
