import { useCallback, useEffect, useState } from 'react'
import {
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
  TablePagination,
  TableRow,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import {
  createAdminEnrollment,
  deleteAdminEnrollment,
  getAdminEnrollments,
  getAdminParticipants,
  getAdminScenarios,
  updateAdminEnrollment,
} from '../api/adminApi'
import { AdminPageHeader, EmptyState, LoadingBlock } from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { AdminScenario, Enrollment, ParticipantListItem } from '../types'

export default function EnrollmentsPage() {
  const { showToast } = useToast()
  const [items, setItems] = useState<Enrollment[]>([])
  const [totalCount, setTotalCount] = useState(0)
  const [page, setPage] = useState(0)
  const [rowsPerPage, setRowsPerPage] = useState(10)
  const [status, setStatus] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  const [participants, setParticipants] = useState<ParticipantListItem[]>([])
  const [scenarios, setScenarios] = useState<AdminScenario[]>([])
  const [open, setOpen] = useState(false)
  const [participantId, setParticipantId] = useState('')
  const [scenarioId, setScenarioId] = useState('')
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    void Promise.all([
      getAdminParticipants({ page: 1, pageSize: 100, status: 'Active' }),
      getAdminScenarios({ status: 'Active' }),
    ])
      .then(([p, s]) => {
        setParticipants(p.items)
        setScenarios(s)
      })
      .catch(() => {
        setParticipants([])
        setScenarios([])
      })
  }, [])

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      const data = await getAdminEnrollments({
        status: status || undefined,
        page: page + 1,
        pageSize: rowsPerPage,
      })
      setItems(data.items)
      setTotalCount(data.totalCount)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load enrollments.'))
      setItems([])
      setTotalCount(0)
    } finally {
      setLoading(false)
    }
  }, [status, page, rowsPerPage])

  useEffect(() => {
    void load()
  }, [load])

  async function create() {
    if (!participantId || !scenarioId) {
      showToast('Select participant and scenario.', 'warning')
      return
    }
    setSaving(true)
    try {
      await createAdminEnrollment({ participantId, scenarioId })
      showToast('Enrollment created.', 'success')
      setOpen(false)
      setParticipantId('')
      setScenarioId('')
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to enroll.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  async function setEnrollmentStatus(id: string, next: string) {
    try {
      await updateAdminEnrollment(id, next)
      showToast('Enrollment updated.', 'success')
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to update enrollment.'), 'error')
    }
  }

  async function remove(id: string) {
    try {
      await deleteAdminEnrollment(id)
      showToast('Enrollment removed.', 'success')
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to delete enrollment.'), 'error')
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Enrollments"
        subtitle="Assign participants to scenarios. Full CRUD supported."
        actions={
          <Button variant="contained" onClick={() => setOpen(true)}>
            Enroll participant
          </Button>
        }
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        <FormControl size="small" sx={{ minWidth: 160, mb: 2 }}>
          <InputLabel id="enroll-status">Status</InputLabel>
          <Select
            labelId="enroll-status"
            label="Status"
            value={status}
            onChange={(e) => {
              setStatus(e.target.value)
              setPage(0)
            }}
          >
            <MenuItem value="">All</MenuItem>
            <MenuItem value="Enrolled">Enrolled</MenuItem>
            <MenuItem value="Completed">Completed</MenuItem>
            <MenuItem value="Revoked">Revoked</MenuItem>
          </Select>
        </FormControl>

        {loading ? (
          <LoadingBlock />
        ) : error ? (
          <EmptyState title="Unable to load enrollments" description={error} />
        ) : items.length === 0 ? (
          <EmptyState title="No enrollments" description="Enroll a participant into a scenario." />
        ) : (
          <>
            <TableContainer>
              <Table size="small">
                <TableHead>
                  <TableRow>
                    <TableCell>Participant</TableCell>
                    <TableCell>Scenario</TableCell>
                    <TableCell>Status</TableCell>
                    <TableCell>Enrolled at</TableCell>
                    <TableCell>Actions</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {items.map((row) => (
                    <TableRow key={row.id} hover>
                      <TableCell>{row.participantName}</TableCell>
                      <TableCell>{row.scenarioName}</TableCell>
                      <TableCell>{row.status}</TableCell>
                      <TableCell>{new Date(row.enrolledAt).toLocaleString()}</TableCell>
                      <TableCell>
                        <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
                          {row.status !== 'Completed' && (
                            <Button size="small" onClick={() => void setEnrollmentStatus(row.id, 'Completed')}>
                              Complete
                            </Button>
                          )}
                          {row.status !== 'Revoked' && (
                            <Button size="small" onClick={() => void setEnrollmentStatus(row.id, 'Revoked')}>
                              Revoke
                            </Button>
                          )}
                          <Button size="small" color="error" onClick={() => void remove(row.id)}>
                            Delete
                          </Button>
                        </Stack>
                      </TableCell>
                    </TableRow>
                  ))}
                </TableBody>
              </Table>
            </TableContainer>
            <TablePagination
              component="div"
              count={totalCount}
              page={page}
              onPageChange={(_, n) => setPage(n)}
              rowsPerPage={rowsPerPage}
              onRowsPerPageChange={(e) => {
                setRowsPerPage(parseInt(e.target.value, 10))
                setPage(0)
              }}
            />
          </>
        )}
      </Paper>

      <Dialog open={open} onClose={() => !saving && setOpen(false)} fullWidth maxWidth="sm">
        <DialogTitle>Enroll participant</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            <FormControl fullWidth>
              <InputLabel id="enroll-participant">Participant</InputLabel>
              <Select
                labelId="enroll-participant"
                label="Participant"
                value={participantId}
                onChange={(e) => setParticipantId(e.target.value)}
              >
                {participants.map((p) => (
                  <MenuItem key={p.id} value={p.id}>
                    {p.name} ({p.email})
                  </MenuItem>
                ))}
              </Select>
            </FormControl>
            <FormControl fullWidth>
              <InputLabel id="enroll-scenario">Scenario</InputLabel>
              <Select
                labelId="enroll-scenario"
                label="Scenario"
                value={scenarioId}
                onChange={(e) => setScenarioId(e.target.value)}
              >
                {scenarios.map((s) => (
                  <MenuItem key={s.id} value={s.id}>
                    {s.name}
                  </MenuItem>
                ))}
              </Select>
            </FormControl>
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setOpen(false)}>Cancel</Button>
          <Button variant="contained" onClick={() => void create()} disabled={saving}>
            Enroll
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}
