import { Fragment, useCallback, useEffect, useState } from 'react'
import {
  Alert,
  Box,
  Button,
  Chip,
  CircularProgress,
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
import {
  isInMeetingCoachJoin,
  joinLiveStatusMessage,
  meetingCanViewFeedback,
  meetingJoinPath,
  openTeamsMeetingWindow,
  resolveMeetingJoinUrl,
} from '../utils/appRoutes'
import { friendlyJoinError } from '../utils/liveJoin'
import type { MeetingSchedule } from '../types'

type RowFeedback = {
  severity: 'info' | 'success' | 'error'
  text: string
}

type BusyState = {
  id: string
  action: 'live' | 'complete'
}

export default function LearnerMeetingsPage() {
  const navigate = useNavigate()
  const [items, setItems] = useState<MeetingSchedule[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<BusyState | null>(null)
  const [rowFeedback, setRowFeedback] = useState<Record<string, RowFeedback>>({})

  // `silent` refreshes the data without replacing the table with a loading message.
  const refresh = useCallback(async (silent = false) => {
    if (!silent) setLoading(true)
    setError(null)
    try {
      setItems(await getMyMeetings())
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load your meetings.'))
      if (!silent) setItems([])
    } finally {
      if (!silent) setLoading(false)
    }
  }, [])

  useEffect(() => {
    void refresh()
  }, [refresh])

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

  function setFeedback(id: string, feedback: RowFeedback | null) {
    setRowFeedback((prev) => {
      const next = { ...prev }
      if (feedback) {
        next[id] = feedback
      } else {
        delete next[id]
      }
      return next
    })
  }

  async function handleJoinLive(row: MeetingSchedule) {
    setBusy({ id: row.id, action: 'live' })
    const opened = openTeamsMeetingWindow(row)
    setFeedback(row.id, {
      severity: 'info',
      text: opened
        ? 'Teams is opening. Connecting live audio can take up to a minute.'
        : 'Connecting live audio. This can take up to a minute.',
    })
    try {
      const updated = await joinMeetingLive(row.id)
      await refresh(true)
      setFeedback(row.id, {
        severity: isInMeetingCoachJoin(updated) ? 'success' : 'info',
        text: joinLiveStatusMessage(updated),
      })
    } catch (err) {
      setFeedback(row.id, {
        severity: 'error',
        text: friendlyJoinError(err, 'Unable to start live join.'),
      })
    } finally {
      setBusy(null)
    }
  }

  async function handleComplete(id: string) {
    setBusy({ id, action: 'complete' })
    setFeedback(id, null)
    try {
      const updated = await completeMeeting(id)
      await refresh(true)
      if (updated.sessionId) {
        navigate(`/feedback/${updated.sessionId}`)
      }
    } catch (err) {
      setFeedback(id, {
        severity: 'error',
        text: getApiErrorMessage(err, 'Unable to complete meeting.'),
      })
    } finally {
      setBusy(null)
    }
  }

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          My meetings
        </Typography>
        <Typography color="text.secondary">
          Join live connects WAI Coach to your Teams meeting. Coach page offers chat and microphone
          options instead.
        </Typography>
      </Box>

      {error ? <Alert severity="error">{error}</Alert> : null}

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
                {items.map((row) => {
                  const rowBusy = busy?.id === row.id
                  const liveBusy = rowBusy && busy?.action === 'live'
                  const completeBusy = rowBusy && busy?.action === 'complete'
                  const feedback = rowFeedback[row.id]
                  return (
                    <Fragment key={row.id}>
                      <TableRow hover>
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
                          <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap" alignItems="center">
                            {row.status !== 'Completed' && (
                              <Button
                                size="small"
                                variant="contained"
                                disabled={rowBusy}
                                startIcon={liveBusy ? <CircularProgress size={14} color="inherit" /> : undefined}
                                onClick={() => void handleJoinLive(row)}
                              >
                                {liveBusy ? 'Connecting…' : 'Join live'}
                              </Button>
                            )}
                            {row.status !== 'Completed' && (
                              <Tooltip title="Chat or microphone options instead of a Teams call">
                                <Button
                                  size="small"
                                  variant="outlined"
                                  component={RouterLink}
                                  to={meetingJoinPath(row.id)}
                                >
                                  Coach page
                                </Button>
                              </Tooltip>
                            )}
                            {row.status === 'InProgress' && (
                              <Button
                                size="small"
                                disabled={rowBusy}
                                startIcon={completeBusy ? <CircularProgress size={14} color="inherit" /> : undefined}
                                onClick={() => void handleComplete(row.id)}
                              >
                                {completeBusy ? 'Ending…' : 'End & get feedback'}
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
                      {feedback ? (
                        <TableRow>
                          <TableCell colSpan={5} sx={{ borderBottom: 'none', pt: 0 }}>
                            <Alert severity={feedback.severity} variant="outlined" sx={{ py: 0 }}>
                              {feedback.text}
                            </Alert>
                          </TableCell>
                        </TableRow>
                      ) : null}
                    </Fragment>
                  )
                })}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>
    </Stack>
  )
}
