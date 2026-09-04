import { useCallback, useEffect, useMemo, useState } from 'react'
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
  TextField,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import {
  createAdminParticipant,
  deleteAdminParticipant,
  getAdminParticipants,
  getAdminRoles,
  updateAdminParticipant,
} from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { ParticipantListItem, RoleMaster, UpsertParticipantRequest } from '../types'

const COLUMNS = [
  'Name',
  'Email',
  'Role',
  'Team',
  'Enrollment status',
  'Sessions completed',
  'Average score',
  'Last session',
  'Status',
  'Actions',
] as const

const emptyForm: UpsertParticipantRequest = {
  name: '',
  email: '',
  role: 'Project Manager',
  team: '',
  status: 'Active',
}

export default function ParticipantsPage() {
  const { showToast } = useToast()
  const [search, setSearch] = useState('')
  const [role, setRole] = useState('')
  const [team, setTeam] = useState('')
  const [status, setStatus] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [page, setPage] = useState(0)
  const [rowsPerPage, setRowsPerPage] = useState(10)
  const [items, setItems] = useState<ParticipantListItem[]>([])
  const [totalCount, setTotalCount] = useState(0)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [dialogOpen, setDialogOpen] = useState(false)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [form, setForm] = useState<UpsertParticipantRequest>(emptyForm)
  const [saving, setSaving] = useState(false)
  const [roles, setRoles] = useState<RoleMaster[]>([])
  const [deleteTarget, setDeleteTarget] = useState<ParticipantListItem | null>(null)

  useEffect(() => {
    void getAdminRoles({ activeOnly: true }).then(setRoles).catch(() => setRoles([]))
  }, [])

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      const data = await getAdminParticipants({
        search: search || undefined,
        role: role || undefined,
        team: team || undefined,
        status: status || undefined,
        from: from || undefined,
        to: to || undefined,
        page: page + 1,
        pageSize: rowsPerPage,
      })
      setItems(data.items)
      setTotalCount(data.totalCount)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load participants.'))
      setItems([])
      setTotalCount(0)
    } finally {
      setLoading(false)
    }
  }, [search, role, team, status, from, to, page, rowsPerPage])

  useEffect(() => {
    void load()
  }, [load])

  const teamOptions = useMemo(() => {
    const set = new Set(items.map((i) => i.team).filter(Boolean))
    return Array.from(set).sort()
  }, [items])

  async function handleSave() {
    if (!form.name.trim() || !form.email.trim() || !form.role.trim()) {
      showToast('Name, email, and role are required.', 'warning')
      return
    }

    setSaving(true)
    try {
      const body = {
        name: form.name.trim(),
        email: form.email.trim(),
        role: form.role.trim(),
        team: form.team?.trim() || '',
        status: form.status || 'Active',
      }
      if (editingId) {
        await updateAdminParticipant(editingId, body)
        showToast('Participant updated.', 'success')
      } else {
        await createAdminParticipant(body)
        showToast('Participant created.', 'success')
      }
      setDialogOpen(false)
      setEditingId(null)
      setForm(emptyForm)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to save participant.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  async function confirmDelete() {
    if (!deleteTarget) return
    setSaving(true)
    try {
      const result = await deleteAdminParticipant(deleteTarget.id)
      showToast(
        result?.message ?? 'Participant deleted.',
        result?.softDeleted ? 'warning' : 'success',
      )
      setDeleteTarget(null)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to delete participant.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Participants"
        subtitle="Search, filter, and manage enrolled learners."
        actions={
          <Button
            variant="contained"
            onClick={() => {
              setEditingId(null)
              setForm(emptyForm)
              setDialogOpen(true)
            }}
          >
            Add participant
          </Button>
        }
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        <Stack
          direction={{ xs: 'column', md: 'row' }}
          spacing={1.5}
          useFlexGap
          flexWrap="wrap"
          sx={{ mb: 2 }}
        >
          <TextField
            size="small"
            label="Search"
            placeholder="Name or email"
            value={search}
            onChange={(e) => {
              setSearch(e.target.value)
              setPage(0)
            }}
            sx={{ minWidth: { md: 220 } }}
          />
          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="participant-role-filter">Role</InputLabel>
            <Select
              labelId="participant-role-filter"
              label="Role"
              value={role}
              onChange={(e) => {
                setRole(e.target.value)
                setPage(0)
              }}
            >
              <MenuItem value="">All</MenuItem>
              {roles.map((r) => (
                <MenuItem key={r.id} value={r.name}>
                  {r.name}
                </MenuItem>
              ))}
              {roles.length === 0 && <MenuItem value="Project Manager">Project Manager</MenuItem>}
            </Select>
          </FormControl>
          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="participant-team-filter">Team</InputLabel>
            <Select
              labelId="participant-team-filter"
              label="Team"
              value={team}
              onChange={(e) => {
                setTeam(e.target.value)
                setPage(0)
              }}
            >
              <MenuItem value="">All</MenuItem>
              {teamOptions.map((t) => (
                <MenuItem key={t} value={t}>
                  {t}
                </MenuItem>
              ))}
              {!teamOptions.includes('Delivery') && <MenuItem value="Delivery">Delivery</MenuItem>}
            </Select>
          </FormControl>
          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="participant-status-filter">Status</InputLabel>
            <Select
              labelId="participant-status-filter"
              label="Status"
              value={status}
              onChange={(e) => {
                setStatus(e.target.value)
                setPage(0)
              }}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="Active">Active</MenuItem>
              <MenuItem value="Inactive">Inactive</MenuItem>
            </Select>
          </FormControl>
          <TextField
            size="small"
            label="From"
            type="date"
            InputLabelProps={{ shrink: true }}
            value={from}
            onChange={(e) => {
              setFrom(e.target.value)
              setPage(0)
            }}
            sx={{ minWidth: 150 }}
          />
          <TextField
            size="small"
            label="To"
            type="date"
            InputLabelProps={{ shrink: true }}
            value={to}
            onChange={(e) => {
              setTo(e.target.value)
              setPage(0)
            }}
            sx={{ minWidth: 150 }}
          />
        </Stack>

        {loading ? (
          <LoadingBlock label="Loading participants…" />
        ) : error ? (
          <EmptyState title="Unable to load participants" description={error} />
        ) : (
          <>
            <TableContainer>
              <Table aria-label="Participants table">
                <TableHead>
                  <TableRow>
                    {COLUMNS.map((col) => (
                      <TableCell key={col}>{col}</TableCell>
                    ))}
                  </TableRow>
                </TableHead>
                <TableBody>
                  {items.length === 0 ? (
                    <TableRow>
                      <TableCell colSpan={COLUMNS.length} sx={{ border: 0, p: 0 }}>
                        <EmptyState
                          title="No participants found"
                          description="Try clearing filters, or add a participant."
                        />
                      </TableCell>
                    </TableRow>
                  ) : (
                    items.map((row) => (
                      <TableRow key={row.id} hover>
                        <TableCell>{row.name}</TableCell>
                        <TableCell>{row.email}</TableCell>
                        <TableCell>{row.role}</TableCell>
                        <TableCell>{row.team || '—'}</TableCell>
                        <TableCell>{row.enrollmentStatus}</TableCell>
                        <TableCell>{row.sessionsCompleted}</TableCell>
                        <TableCell>{row.averageScore ?? '—'}</TableCell>
                        <TableCell>
                          {row.lastSessionAt
                            ? new Date(row.lastSessionAt).toLocaleString()
                            : '—'}
                        </TableCell>
                        <TableCell>{row.status}</TableCell>
                        <TableCell>
                          <Stack direction="row" spacing={1}>
                            <Button
                              size="small"
                              onClick={() => {
                                setEditingId(row.id)
                                setForm({
                                  name: row.name,
                                  email: row.email,
                                  role: row.role,
                                  team: row.team,
                                  status: row.status,
                                })
                                setDialogOpen(true)
                              }}
                            >
                              Edit
                            </Button>
                            <Button size="small" color="error" onClick={() => setDeleteTarget(row)}>
                              Delete
                            </Button>
                          </Stack>
                        </TableCell>
                      </TableRow>
                    ))
                  )}
                </TableBody>
              </Table>
            </TableContainer>

            <TablePagination
              component="div"
              count={totalCount}
              page={page}
              onPageChange={(_, next) => setPage(next)}
              rowsPerPage={rowsPerPage}
              onRowsPerPageChange={(e) => {
                setRowsPerPage(parseInt(e.target.value, 10))
                setPage(0)
              }}
              rowsPerPageOptions={[5, 10, 25]}
            />
          </>
        )}
      </Paper>

      <Dialog open={dialogOpen} onClose={() => !saving && setDialogOpen(false)} fullWidth maxWidth="sm">
        <DialogTitle>{editingId ? 'Edit participant' : 'Add participant'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            <TextField
              label="Name"
              required
              value={form.name}
              onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
            />
            <TextField
              label="Email"
              type="email"
              required
              value={form.email}
              onChange={(e) => setForm((f) => ({ ...f, email: e.target.value }))}
            />
            <FormControl fullWidth>
              <InputLabel id="participant-role">Role</InputLabel>
              <Select
                labelId="participant-role"
                label="Role"
                value={form.role}
                onChange={(e) => setForm((f) => ({ ...f, role: e.target.value }))}
              >
                {roles.map((r) => (
                  <MenuItem key={r.id} value={r.name}>
                    {r.name}
                  </MenuItem>
                ))}
                {roles.length === 0 && (
                  <MenuItem value="Project Manager">Project Manager</MenuItem>
                )}
              </Select>
            </FormControl>
            <TextField
              label="Team"
              value={form.team}
              onChange={(e) => setForm((f) => ({ ...f, team: e.target.value }))}
            />
            <FormControl>
              <InputLabel id="new-participant-status">Status</InputLabel>
              <Select
                labelId="new-participant-status"
                label="Status"
                value={form.status || 'Active'}
                onChange={(e) => setForm((f) => ({ ...f, status: e.target.value }))}
              >
                <MenuItem value="Active">Active</MenuItem>
                <MenuItem value="Inactive">Inactive</MenuItem>
              </Select>
            </FormControl>
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDialogOpen(false)} disabled={saving}>
            Cancel
          </Button>
          <Button variant="contained" onClick={() => void handleSave()} disabled={saving}>
            {saving ? 'Saving…' : 'Save'}
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={Boolean(deleteTarget)} onClose={() => !saving && setDeleteTarget(null)}>
        <DialogTitle>Delete participant?</DialogTitle>
        <DialogContent>
          If &quot;{deleteTarget?.name}&quot; has sessions, they will be deactivated instead of
          hard-deleted.
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteTarget(null)}>Cancel</Button>
          <Button color="error" variant="contained" onClick={() => void confirmDelete()} disabled={saving}>
            Delete
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}
