import { useCallback, useEffect, useState } from 'react'
import {
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControl,
  FormControlLabel,
  InputLabel,
  MenuItem,
  Paper,
  Select,
  Stack,
  Switch,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import {
  CUSTOMER_GENDERS,
  CUSTOMER_VOICES,
  defaultVoiceForGender,
  voiceLabel,
} from '../../constants/customerVoices'
import {
  createAdminPersona,
  deleteAdminPersona,
  getAdminPersonas,
  getAdminRoles,
  getAdminVoiceCatalog,
  updateAdminPersona,
} from '../api/adminApi'
import { AdminPageHeader, EmptyState, LoadingBlock } from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type {
  CustomerGenderOption,
  CustomerVoiceOption,
  PersonaMaster,
  RoleMaster,
  UpsertPersonaRequest,
} from '../types'

const empty: UpsertPersonaRequest = {
  name: '',
  title: '',
  description: '',
  communicationStyle: '',
  gender: 'Neutral',
  voiceName: defaultVoiceForGender('Neutral'),
  roleId: null,
  isActive: true,
}

export default function PersonasPage() {
  const { showToast } = useToast()
  const [items, setItems] = useState<PersonaMaster[]>([])
  const [roles, setRoles] = useState<RoleMaster[]>([])
  const [search, setSearch] = useState('')
  const [roleId, setRoleId] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [open, setOpen] = useState(false)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [form, setForm] = useState<UpsertPersonaRequest>(empty)
  const [saving, setSaving] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<PersonaMaster | null>(null)
  const [genders, setGenders] = useState<CustomerGenderOption[]>([...CUSTOMER_GENDERS])
  const [voices, setVoices] = useState<CustomerVoiceOption[]>([...CUSTOMER_VOICES])

  useEffect(() => {
    void getAdminRoles({ activeOnly: true }).then(setRoles).catch(() => setRoles([]))
  }, [])

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      setItems(
        await getAdminPersonas({
          search: search || undefined,
          roleId: roleId || undefined,
        }),
      )
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load personas.'))
      setItems([])
    } finally {
      setLoading(false)
    }
  }, [search, roleId])

  useEffect(() => {
    void load()
  }, [load])

  useEffect(() => {
    void getAdminVoiceCatalog()
      .then((catalog) => {
        if (catalog.genders.length > 0) setGenders(catalog.genders)
        if (catalog.voices.length > 0) setVoices(catalog.voices)
      })
      .catch(() => undefined)
  }, [])

  function openCreate() {
    setEditingId(null)
    setForm(empty)
    setOpen(true)
  }

  function openEdit(row: PersonaMaster) {
    setEditingId(row.id)
    setForm({
      name: row.name,
      title: row.title,
      description: row.description,
      communicationStyle: row.communicationStyle,
      gender: row.gender || 'Neutral',
      voiceName: row.voiceName || defaultVoiceForGender(row.gender || 'Neutral'),
      roleId: row.roleId,
      isActive: row.isActive,
    })
    setOpen(true)
  }

  async function save() {
    if (!form.name.trim() || !form.title.trim() || !form.description.trim()) {
      showToast('Name, title, and description are required.', 'warning')
      return
    }
    setSaving(true)
    try {
      const body = { ...form, roleId: form.roleId || null }
      if (editingId) {
        await updateAdminPersona(editingId, body)
        showToast('Persona updated.', 'success')
      } else {
        await createAdminPersona(body)
        showToast('Persona created.', 'success')
      }
      setOpen(false)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to save persona.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  async function confirmDelete() {
    if (!deleteTarget) return
    setSaving(true)
    try {
      const result = await deleteAdminPersona(deleteTarget.id)
      showToast(result?.message ?? 'Persona deleted.', result?.softDeleted ? 'warning' : 'success')
      setDeleteTarget(null)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to delete persona.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Personas"
        subtitle="Reusable AI customer personas. Soft-deleted when linked to scenarios."
        actions={
          <Button variant="contained" onClick={openCreate}>
            Add persona
          </Button>
        }
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.5} sx={{ mb: 2 }}>
          <TextField
            size="small"
            label="Search"
            value={search}
            onChange={(e) => setSearch(e.target.value)}
          />
          <FormControl size="small" sx={{ minWidth: 180 }}>
            <InputLabel id="persona-role-filter">Role</InputLabel>
            <Select
              labelId="persona-role-filter"
              label="Role"
              value={roleId}
              onChange={(e) => setRoleId(e.target.value)}
            >
              <MenuItem value="">All</MenuItem>
              {roles.map((r) => (
                <MenuItem key={r.id} value={r.id}>
                  {r.name}
                </MenuItem>
              ))}
            </Select>
          </FormControl>
        </Stack>

        {loading ? (
          <LoadingBlock />
        ) : error ? (
          <EmptyState title="Unable to load personas" description={error} />
        ) : items.length === 0 ? (
          <EmptyState title="No personas" description="Create a customer persona master." />
        ) : (
          <TableContainer>
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>Name</TableCell>
                  <TableCell>Title</TableCell>
                  <TableCell>Role</TableCell>
                  <TableCell>Style</TableCell>
                  <TableCell>Gender</TableCell>
                  <TableCell>Voice</TableCell>
                  <TableCell>Status</TableCell>
                  <TableCell>Actions</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((row) => (
                  <TableRow key={row.id} hover>
                    <TableCell>{row.name}</TableCell>
                    <TableCell>{row.title}</TableCell>
                    <TableCell>{row.roleName || '—'}</TableCell>
                    <TableCell sx={{ maxWidth: 180 }}>{row.communicationStyle || '—'}</TableCell>
                    <TableCell>{row.gender || 'Neutral'}</TableCell>
                    <TableCell sx={{ maxWidth: 160 }}>{voiceLabel(row.voiceName)}</TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        label={row.isActive ? 'Active' : 'Inactive'}
                        color={row.isActive ? 'success' : 'default'}
                        variant="outlined"
                      />
                    </TableCell>
                    <TableCell>
                      <Stack direction="row" spacing={1}>
                        <Button size="small" onClick={() => openEdit(row)}>
                          Edit
                        </Button>
                        <Button size="small" color="error" onClick={() => setDeleteTarget(row)}>
                          Delete
                        </Button>
                      </Stack>
                    </TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
        )}
      </Paper>

      <Dialog open={open} onClose={() => !saving && setOpen(false)} fullWidth maxWidth="sm">
        <DialogTitle>{editingId ? 'Edit persona' : 'Add persona'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            <TextField
              label="Name"
              required
              value={form.name}
              onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
            />
            <TextField
              label="Title"
              required
              value={form.title}
              onChange={(e) => setForm((f) => ({ ...f, title: e.target.value }))}
            />
            <TextField
              label="Description"
              required
              multiline
              minRows={2}
              value={form.description}
              onChange={(e) => setForm((f) => ({ ...f, description: e.target.value }))}
            />
            <TextField
              label="Communication style"
              value={form.communicationStyle}
              onChange={(e) => setForm((f) => ({ ...f, communicationStyle: e.target.value }))}
            />
            <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
              <FormControl fullWidth required>
                <InputLabel id="persona-gender">Customer gender</InputLabel>
                <Select
                  labelId="persona-gender"
                  label="Customer gender"
                  value={form.gender || 'Neutral'}
                  onChange={(e) => {
                    const gender = String(e.target.value)
                    setForm((f) => ({
                      ...f,
                      gender,
                      voiceName: defaultVoiceForGender(gender),
                    }))
                  }}
                >
                  {genders.map((g) => (
                    <MenuItem key={g.code} value={g.code}>
                      {g.label}
                    </MenuItem>
                  ))}
                </Select>
              </FormControl>
              <FormControl fullWidth required>
                <InputLabel id="persona-voice">Azure voice</InputLabel>
                <Select
                  labelId="persona-voice"
                  label="Azure voice"
                  value={form.voiceName || defaultVoiceForGender(form.gender || 'Neutral')}
                  onChange={(e) => setForm((f) => ({ ...f, voiceName: String(e.target.value) }))}
                >
                  {voices.map((v) => (
                    <MenuItem key={v.voiceName} value={v.voiceName}>
                      {v.label}
                    </MenuItem>
                  ))}
                </Select>
              </FormControl>
            </Stack>
            <FormControl fullWidth>
              <InputLabel id="persona-role">Role</InputLabel>
              <Select
                labelId="persona-role"
                label="Role"
                value={form.roleId ?? ''}
                onChange={(e) =>
                  setForm((f) => ({ ...f, roleId: e.target.value ? String(e.target.value) : null }))
                }
              >
                <MenuItem value="">None</MenuItem>
                {roles.map((r) => (
                  <MenuItem key={r.id} value={r.id}>
                    {r.name}
                  </MenuItem>
                ))}
              </Select>
            </FormControl>
            <FormControlLabel
              control={
                <Switch
                  checked={form.isActive !== false}
                  onChange={(e) => setForm((f) => ({ ...f, isActive: e.target.checked }))}
                />
              }
              label="Active"
            />
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setOpen(false)} disabled={saving}>
            Cancel
          </Button>
          <Button variant="contained" onClick={() => void save()} disabled={saving}>
            Save
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={Boolean(deleteTarget)} onClose={() => !saving && setDeleteTarget(null)}>
        <DialogTitle>Delete persona?</DialogTitle>
        <DialogContent>
          If linked to scenarios, &quot;{deleteTarget?.name}&quot; will be deactivated.
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteTarget(null)}>Cancel</Button>
          <Button color="error" variant="contained" onClick={() => void confirmDelete()}>
            Delete
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}
