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
  Typography,
} from '@mui/material'
import { Link as RouterLink, useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { completeMeeting, getMyMeetings } from '../api/waiCoachApi'
import { meetingCanViewFeedback, meetingJoinPath, teamsMeetingJoinUrl } from '../utils/appRoutes'
import type { MeetingSchedule } from '../types'

export default function LearnerMeetingsPage() {
  const navigate = useNavigate()
  const [items, setItems] = useState<MeetingSchedule[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [busyId, setBusyId] = useState<string | null>(null)

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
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
          Click Join to chat or speak with the AI in WAI Coach. Use Open in Teams only if you want
          to continue in the Teams app.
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
                {items.map((row) => (
                  <TableRow key={row.id} hover>
                    <TableCell>{row.title}</TableCell>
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
                        {row.status !== 'Completed' && (
                          <Button
                            size="small"
                            href={teamsMeetingJoinUrl(row.id)}
                            target="_blank"
                            rel="noreferrer"
                          >
                            Open in Teams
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
