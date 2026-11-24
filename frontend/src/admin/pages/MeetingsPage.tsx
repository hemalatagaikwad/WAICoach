import { useCallback, useEffect, useMemo, useState } from 'react'
import {
  Alert,
  Box,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControl,
  InputLabel,
  MenuItem,
  Paper,
  Select,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material'
import { useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../../api/client'
import { copyText, joinLiveStatusMessage, meetingCanViewFeedback, openTeamsMeetingWindow, resolveMeetingJoinUrl } from '../../utils/appRoutes'
import {
  createMeetingSchedule,
  getAdminParticipants,
  getAdminScenarios,
  getMeetingSchedule,
  getMeetingSchedules,
  updateMeetingSchedule,
  startMeetingSchedule,
  completeMeetingSchedule,
  connectMeetingAi,
  callMeetingLearner,
  joinMeetingLive,
} from '../api/adminApi'
import { AdminPageHeader, EmptyState, LoadingBlock } from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { AdminScenario, MeetingSchedule, ParticipantListItem } from '../types'

function toDateTimeLocalValue(date: Date): string {
  const pad = (value: number) => String(value).padStart(2, '0')
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`
}

function canEditMeeting(meeting: MeetingSchedule): boolean {
  return meeting.status === 'Scheduled' && !meeting.sessionId && !meeting.acsCallConnectionId
}

const AGENDA_MAX_LENGTH = 4000

type MeetingForm = {
  title: string
  scheduledAt: string
  scenarioId: string
  userId: string
  attendeeEmail: string
  agenda: string
}

function createInitialForm(): MeetingForm {
  return {
    title: '',
    scheduledAt: toDateTimeLocalValue(new Date(Date.now() + 60 * 60 * 1000)),
    scenarioId: '',
    userId: '',
    attendeeEmail: '',
    agenda: '',
  }
}

/** Quick date choices, so the admin does not have to type a date for common cases. */
function presetDateTime(preset: 'inOneHour' | 'tomorrowMorning'): string {
  if (preset === 'inOneHour') {
    return toDateTimeLocalValue(new Date(Date.now() + 60 * 60 * 1000))
  }

  const tomorrow = new Date()
  tomorrow.setDate(tomorrow.getDate() + 1)
  tomorrow.setHours(10, 0, 0, 0)
  return toDateTimeLocalValue(tomorrow)
}

function isPastDateTime(value: string): boolean {
  const time = new Date(value).getTime()
  return !Number.isNaN(time) && time <= Date.now()
}

/** Title suggested from the participant and scenario, so the admin only types a title when they want one. */
function suggestTitle(participant?: ParticipantListItem, scenario?: AdminScenario): string {
  if (!scenario) return ''
  return participant ? `${scenario.name} with ${participant.name}` : scenario.name
}

const timeZoneName = Intl.DateTimeFormat().resolvedOptions().timeZone

export default function MeetingsPage() {
  const { showToast } = useToast()
  const navigate = useNavigate()
  const [items, setItems] = useState<MeetingSchedule[]>([])
  const [participants, setParticipants] = useState<ParticipantListItem[]>([])
  const [scenarios, setScenarios] = useState<AdminScenario[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [dialogOpen, setDialogOpen] = useState(false)
  const [saving, setSaving] = useState(false)
  const [form, setForm] = useState<MeetingForm>(createInitialForm)
  const [shareMeeting, setShareMeeting] = useState<MeetingSchedule | null>(null)
  const [editMeeting, setEditMeeting] = useState<MeetingSchedule | null>(null)
  const [editScheduledAt, setEditScheduledAt] = useState('')
  const [editError, setEditError] = useState<string | null>(null)
  const [editLoading, setEditLoading] = useState(false)

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      const [meetings, participantsResult, scenariosResult] = await Promise.all([
        getMeetingSchedules(),
        getAdminParticipants({ page: 1, pageSize: 200 }),
        getAdminScenarios({ status: 'Active' }),
      ])
      setItems(meetings)
      setParticipants(participantsResult.items)
      setScenarios(scenariosResult)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load meetings.'))
      setItems([])
      setParticipants([])
      setScenarios([])
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  const participantOptions = useMemo(
    () => participants.filter((p) => !!p.id),
    [participants],
  )

  const missingFields = [
    !form.userId && 'participant',
    !form.scenarioId && 'scenario',
    !form.title.trim() && 'title',
    !form.scheduledAt && 'date and time',
  ].filter((item): item is string => Boolean(item))
  const scheduleIsPast = !!form.scheduledAt && isPastDateTime(form.scheduledAt)
  const canSave = missingFields.length === 0 && !scheduleIsPast && !saving

  function findParticipant(userId: string) {
    return participantOptions.find((p) => p.id === userId)
  }

  function findScenario(scenarioId: string) {
    return scenarios.find((s) => s.id === scenarioId)
  }

  /** Changing participant or scenario refreshes the title only while the admin has not typed their own. */
  function changeSelection(field: 'userId' | 'scenarioId', value: string) {
    setForm((prev) => {
      const next: MeetingForm = { ...prev, [field]: value }
      const previousSuggestion = suggestTitle(findParticipant(prev.userId), findScenario(prev.scenarioId))
      const suggestion = suggestTitle(findParticipant(next.userId), findScenario(next.scenarioId))
      const titleIsSuggested = prev.title === '' || prev.title === previousSuggestion
      return { ...next, title: titleIsSuggested && suggestion ? suggestion : prev.title }
    })
  }

  function openCreateDialog() {
    setForm(createInitialForm())
    setDialogOpen(true)
  }

  async function handleCreate() {
    if (!form.title.trim() || !form.userId || !form.scenarioId || !form.scheduledAt) {
      showToast('Title, participant, scenario, and date are required.', 'warning')
      return
    }

    if (isPastDateTime(form.scheduledAt)) {
      showToast('Pick a date and time in the future.', 'warning')
      return
    }

    if (form.agenda.trim().length > AGENDA_MAX_LENGTH) {
      showToast(`Agenda must be ${AGENDA_MAX_LENGTH} characters or fewer.`, 'warning')
      return
    }

    setSaving(true)
    try {
      const created = await createMeetingSchedule({
        title: form.title.trim(),
        scheduledAt: new Date(form.scheduledAt).toISOString(),
        scenarioId: form.scenarioId,
        userId: form.userId,
        attendeeEmail: form.attendeeEmail.trim() || null,
        agenda: form.agenda.trim() || null,
      })
      showToast('Meeting scheduled. Share the join link with the learner.', 'success')
      setDialogOpen(false)
      setForm(createInitialForm())
      setShareMeeting(created)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to schedule meeting.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  async function openEdit(row: MeetingSchedule) {
    setEditError(null)
    setEditMeeting(row)
    setEditScheduledAt(toDateTimeLocalValue(new Date(row.scheduledAt)))
    setEditLoading(true)
    try {
      const current = await getMeetingSchedule(row.id)
      setEditMeeting(current)
      setEditScheduledAt(toDateTimeLocalValue(new Date(current.scheduledAt)))
      if (!canEditMeeting(current)) {
        setEditError('This meeting can no longer be edited.')
      }
    } catch (err) {
      setEditError(getApiErrorMessage(err, 'Unable to load this meeting.'))
    } finally {
      setEditLoading(false)
    }
  }

  function closeEdit() {
    if (saving) return
    setEditMeeting(null)
    setEditError(null)
  }

  async function handleUpdateTime() {
    if (!editMeeting) return
    if (!editScheduledAt) {
      setEditError('Date and time are required.')
      return
    }

    const scheduledAt = new Date(editScheduledAt)
    if (Number.isNaN(scheduledAt.getTime())) {
      setEditError('Enter a valid date and time.')
      return
    }
    if (scheduledAt.getTime() <= Date.now()) {
      setEditError('Choose a future date and time.')
      return
    }

    setSaving(true)
    setEditError(null)
    try {
      const updated = await updateMeetingSchedule(editMeeting.id, scheduledAt.toISOString())
      showToast(
        updated.calendarEventId
          ? 'Meeting time updated. The Teams meeting link is unchanged.'
          : 'Meeting time updated. This meeting has no Teams calendar event to change.',
        'success',
      )
      setEditMeeting(null)
      await load()
    } catch (err) {
      const message = getApiErrorMessage(err, 'Unable to update the meeting time.')
      setEditError(message)
      showToast(message, 'error')
    } finally {
      setSaving(false)
    }
  }

  function resolveJoinUrl(meeting: MeetingSchedule) {
    return resolveMeetingJoinUrl(meeting)
  }

  async function handleCopyJoinLink(meeting: MeetingSchedule) {
    const url = resolveJoinUrl(meeting)
    const copied = await copyText(url)
    showToast(copied ? 'Teams join link copied.' : url, copied ? 'success' : 'info')
  }

  async function handleConnectAi(id: string) {
    try {
      await connectMeetingAi(id)
      showToast(
        'WAI Coach is joining the Teams meeting. Open that same meeting — the AI should appear in People. If it waits in the lobby, admit it.',
        'success',
      )
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to start the AI Teams call.'), 'error')
    }
  }

  async function handleCallLearner(id: string) {
    try {
      await callMeetingLearner(id)
      showToast(
        'WAI Coach is ringing the learner in Teams. Answer the call to talk with the coach — it can hear you on this call.',
        'success',
      )
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to ring the learner in Teams.'), 'error')
    }
  }

  async function handleJoinLive(row: MeetingSchedule) {
    if (openTeamsMeetingWindow(row)) {
      showToast('Teams is opening. If live audio fails, WAI Coach will ring the learner for a one-to-one call.', 'info')
    }
    try {
      const updated = await joinMeetingLive(row.id)
      await load()
      showToast(joinLiveStatusMessage(updated), 'success')
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to start live join.'), 'error')
    }
  }

  async function handleStart(id: string) {
    try {
      const updated = await startMeetingSchedule(id)
      showToast('Meeting started and coaching session created.', 'success')
      await load()
      if (updated.sessionId) {
        navigate(`/practice/${updated.sessionId}`)
      }
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to start meeting.'), 'error')
    }
  }

  async function handleComplete(id: string) {
    try {
      const updated = await completeMeetingSchedule(id)
      showToast('Meeting completed. Feedback generated when the learner sent at least one message.', 'success')
      await load()
      if (updated.sessionId) {
        navigate(`/feedback/${updated.sessionId}`)
      }
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to complete meeting.'), 'error')
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Meetings"
        subtitle="Book a Teams meeting. The learner joins in Teams, and WAI Coach calls them for a live voice session."
        actions={
          <Button variant="contained" onClick={openCreateDialog}>
            Schedule meeting
          </Button>
        }
      />

      {error ? (
        <Alert severity="error" sx={{ mb: 2 }}>
          {error}
        </Alert>
      ) : null}

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        {loading ? (
          <LoadingBlock label="Loading meetings…" />
        ) : items.length === 0 ? (
          <EmptyState
            title="No meetings scheduled"
            description="Create a coaching meeting to assign a learner and scenario."
          />
        ) : (
          <TableContainer>
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>Title</TableCell>
                  <TableCell>Participant</TableCell>
                  <TableCell>Scenario</TableCell>
                  <TableCell>Scheduled at</TableCell>
                  <TableCell>Status</TableCell>
                  <TableCell>Session</TableCell>
                  <TableCell>Join link</TableCell>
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
                    <TableCell>{row.userName}</TableCell>
                    <TableCell>{row.scenarioName}</TableCell>
                    <TableCell>{new Date(row.scheduledAt).toLocaleString()}</TableCell>
                    <TableCell>{row.status}</TableCell>
                    <TableCell>{row.sessionId ? 'Created' : 'Not started'}</TableCell>
                    <TableCell>
                      <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
                        <Button size="small" onClick={() => void handleCopyJoinLink(row)}>
                          Copy link
                        </Button>
                        <Button size="small" href={resolveJoinUrl(row)} target="_blank" rel="noreferrer">
                          Open Teams
                        </Button>
                      </Stack>
                    </TableCell>
                    <TableCell>
                      <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
                        {canEditMeeting(row) && (
                          <Button size="small" onClick={() => void openEdit(row)}>
                            Edit
                          </Button>
                        )}
                        {row.status !== 'Completed' && (
                          <Button size="small" onClick={() => void handleConnectAi(row.id)}>
                            Add AI to meeting
                          </Button>
                        )}
                        {row.status !== 'Completed' && (
                          <Button size="small" onClick={() => void handleCallLearner(row.id)}>
                            Call learner (two-way)
                          </Button>
                        )}
                        {row.status !== 'Completed' && (
                          <Button size="small" onClick={() => void handleJoinLive(row)}>
                            Join live (meeting two-way)
                          </Button>
                        )}
                        {row.status !== 'InProgress' && row.status !== 'Completed' && (
                          <Button size="small" onClick={() => void handleStart(row.id)}>
                            Start
                          </Button>
                        )}
                        {row.status === 'InProgress' && (
                          <>
                            {row.sessionId && (
                              <Button size="small" onClick={() => navigate(`/practice/${row.sessionId}`)}>
                                Open practice
                              </Button>
                            )}
                            <Button size="small" onClick={() => void handleComplete(row.id)}>
                              Complete
                            </Button>
                          </>
                        )}
                        {meetingCanViewFeedback(row) && (
                          <Button size="small" onClick={() => navigate(`/feedback/${row.sessionId}`)}>
                            Feedback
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

      <Dialog open={dialogOpen} onClose={() => !saving && setDialogOpen(false)} fullWidth maxWidth="sm">
        <DialogTitle>Schedule a meeting</DialogTitle>
        <DialogContent>
          <Stack spacing={2.5} sx={{ mt: 1 }}>
            <Alert severity="info">
              The learner gets a Teams invite. Choose who and what first, and the title is filled in for you.
            </Alert>

            <FormControl fullWidth>
              <InputLabel id="meeting-participant">Participant</InputLabel>
              <Select
                labelId="meeting-participant"
                label="Participant"
                value={form.userId}
                onChange={(e) => changeSelection('userId', e.target.value)}
                disabled={participantOptions.length === 0}
              >
                {participantOptions.length === 0 ? (
                  <MenuItem value="">No participants available</MenuItem>
                ) : (
                  participantOptions.map((p) => (
                    <MenuItem key={p.id} value={p.id}>
                      {p.name} ({p.email})
                    </MenuItem>
                  ))
                )}
              </Select>
            </FormControl>

            <FormControl fullWidth>
              <InputLabel id="meeting-scenario">Scenario</InputLabel>
              <Select
                labelId="meeting-scenario"
                label="Scenario"
                value={form.scenarioId}
                onChange={(e) => changeSelection('scenarioId', e.target.value)}
                disabled={scenarios.length === 0}
              >
                {scenarios.length === 0 ? (
                  <MenuItem value="">No active scenarios available</MenuItem>
                ) : (
                  scenarios.map((s) => (
                    <MenuItem key={s.id} value={s.id}>
                      {s.practiceType === 'Interview' ? `${s.name} (Interview)` : s.name}
                    </MenuItem>
                  ))
                )}
              </Select>
            </FormControl>

            <Box>
              <TextField
                label="Date and time"
                type="datetime-local"
                fullWidth
                value={form.scheduledAt}
                onChange={(e) => setForm((prev) => ({ ...prev, scheduledAt: e.target.value }))}
                InputLabelProps={{ shrink: true }}
                error={scheduleIsPast}
                helperText={scheduleIsPast ? 'Pick a time in the future.' : `Your time zone: ${timeZoneName}`}
              />
              <Stack direction="row" spacing={1} sx={{ mt: 1 }}>
                <Button
                  size="small"
                  variant="outlined"
                  onClick={() => setForm((prev) => ({ ...prev, scheduledAt: presetDateTime('inOneHour') }))}
                >
                  In 1 hour
                </Button>
                <Button
                  size="small"
                  variant="outlined"
                  onClick={() => setForm((prev) => ({ ...prev, scheduledAt: presetDateTime('tomorrowMorning') }))}
                >
                  Tomorrow at 10:00
                </Button>
              </Stack>
            </Box>

            <TextField
              label="Title"
              fullWidth
              value={form.title}
              placeholder="e.g. Kickoff coaching with Priya"
              onChange={(e) => setForm((prev) => ({ ...prev, title: e.target.value }))}
              helperText="Filled in from the participant and scenario. Change it if you like."
            />

            <TextField
              label="Extra attendee email (optional)"
              type="email"
              fullWidth
              value={form.attendeeEmail}
              onChange={(e) => setForm((prev) => ({ ...prev, attendeeEmail: e.target.value }))}
              helperText="The participant is invited automatically. Add someone else here only if needed."
            />

            <TextField
              label="Agenda (optional)"
              multiline
              minRows={3}
              fullWidth
              value={form.agenda}
              onChange={(e) => setForm((prev) => ({ ...prev, agenda: e.target.value }))}
              inputProps={{ maxLength: AGENDA_MAX_LENGTH }}
              helperText={`One topic per line. Shown in the Teams invite. ${form.agenda.length}/${AGENDA_MAX_LENGTH}`}
            />
          </Stack>
        </DialogContent>
        <DialogActions sx={{ px: 3, pb: 2, justifyContent: 'space-between' }}>
          <Typography variant="caption" color="text.secondary">
            {missingFields.length > 0 ? `Still needed: ${missingFields.join(', ')}` : ''}
          </Typography>
          <Stack direction="row" spacing={1}>
            <Button onClick={() => setDialogOpen(false)} disabled={saving}>
              Cancel
            </Button>
            <Button variant="contained" onClick={() => void handleCreate()} disabled={!canSave}>
              {saving ? 'Saving…' : 'Save meeting'}
            </Button>
          </Stack>
        </DialogActions>
      </Dialog>

      <Dialog open={!!editMeeting} onClose={closeEdit} fullWidth maxWidth="sm">
        <DialogTitle>Edit meeting time</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            {editError ? <Alert severity="error">{editError}</Alert> : null}
            <TextField label="Title" value={editMeeting?.title ?? ''} InputProps={{ readOnly: true }} />
            <TextField label="Participant" value={editMeeting?.userName ?? ''} InputProps={{ readOnly: true }} />
            <TextField label="Scenario" value={editMeeting?.scenarioName ?? ''} InputProps={{ readOnly: true }} />
            <TextField
              label="Attendee email"
              value={editMeeting?.attendeeEmail ?? ''}
              InputProps={{ readOnly: true }}
            />
            <TextField
              label="Agenda"
              multiline
              minRows={2}
              maxRows={6}
              value={editMeeting?.agenda ?? '(No agenda set)'}
              InputProps={{ readOnly: true }}
              helperText="The agenda is set when the meeting is created and can't be changed here."
            />
            <TextField
              label="Scheduled date and time"
              type="datetime-local"
              value={editScheduledAt}
              onChange={(e) => setEditScheduledAt(e.target.value)}
              InputLabelProps={{ shrink: true }}
              disabled={editLoading || !editMeeting || !canEditMeeting(editMeeting)}
              helperText="The Teams meeting link stays the same. Only the date and time change."
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={closeEdit} disabled={saving}>
            Cancel
          </Button>
          <Button
            variant="contained"
            onClick={() => void handleUpdateTime()}
            disabled={saving || editLoading || !editMeeting || !canEditMeeting(editMeeting)}
          >
            {saving ? 'Saving…' : 'Save time'}
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={!!shareMeeting} onClose={() => setShareMeeting(null)} fullWidth maxWidth="sm">
        <DialogTitle>Share this join link</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            <Typography>
              Send this Teams meeting link to {shareMeeting?.userName}. At the scheduled time
              they join in Teams and answer the incoming WAI Coach call.
            </Typography>
            <TextField
              label="Teams meeting link"
              value={shareMeeting ? resolveJoinUrl(shareMeeting) : ''}
              InputProps={{ readOnly: true }}
              fullWidth
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setShareMeeting(null)}>Close</Button>
          {shareMeeting ? (
            <Button variant="contained" onClick={() => void handleCopyJoinLink(shareMeeting)}>
              Copy link
            </Button>
          ) : null}
        </DialogActions>
      </Dialog>
    </Box>
  )
}
