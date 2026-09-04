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
  createAdminRubric,
  deleteAdminRubric,
  getAdminRoles,
  getAdminRubrics,
  updateAdminRubric,
} from '../api/adminApi'
import { AdminPageHeader, EmptyState, LoadingBlock } from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { RoleMaster, RubricMaster, UpsertRubricRequest } from '../types'

const empty: UpsertRubricRequest = {
  name: '',
  description: '',
  rules: [''],
  roleId: null,
  isActive: true,
}

export default function RubricsPage() {
  const { showToast } = useToast()
  const [items, setItems] = useState<RubricMaster[]>([])
  const [roles, setRoles] = useState<RoleMaster[]>([])
  const [search, setSearch] = useState('')
  const [roleId, setRoleId] = useState('')
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [open, setOpen] = useState(false)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [form, setForm] = useState<UpsertRubricRequest>(empty)
  const [saving, setSaving] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<RubricMaster | null>(null)

  useEffect(() => {
    void getAdminRoles({ activeOnly: true }).then(setRoles).catch(() => setRoles([]))
  }, [])

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      setItems(
        await getAdminRubrics({
          search: search || undefined,
          roleId: roleId || undefined,
        }),
      )
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load rubrics.'))
      setItems([])
    } finally {
      setLoading(false)
    }
  }, [search, roleId])

  useEffect(() => {
    void load()
  }, [load])

  function openCreate() {
    setEditingId(null)
    setForm(empty)
    setOpen(true)
  }

  function openEdit(row: RubricMaster) {
    setEditingId(row.id)
    setForm({
      name: row.name,
      description: row.description,
      rules: row.rules.length > 0 ? row.rules : [''],
      roleId: row.roleId,
      isActive: row.isActive,
    })
    setOpen(true)
  }

  async function save() {
    const rules = (form.rules ?? []).map((r) => r.trim()).filter(Boolean)
    if (!form.name.trim() || rules.length === 0) {
      showToast('Name and at least one rule are required.', 'warning')
      return
    }
    setSaving(true)
    try {
      const body = { ...form, rules, roleId: form.roleId || null }
      if (editingId) {
        await updateAdminRubric(editingId, body)
        showToast('Rubric updated.', 'success')
      } else {
        await createAdminRubric(body)
        showToast('Rubric created.', 'success')
      }
      setOpen(false)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to save rubric.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  async function confirmDelete() {
    if (!deleteTarget) return
    setSaving(true)
    try {
      const result = await deleteAdminRubric(deleteTarget.id)
      showToast(result?.message ?? 'Rubric deleted.', result?.softDeleted ? 'warning' : 'success')
      setDeleteTarget(null)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to delete rubric.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Golden Rules / Rubrics"
        subtitle="Master scoring rubrics. Soft-deleted when linked to scenarios."
        actions={
          <Button variant="contained" onClick={openCreate}>
            Add rubric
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
            <InputLabel id="rubric-role-filter">Role</InputLabel>
            <Select
              labelId="rubric-role-filter"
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
          <EmptyState title="Unable to load rubrics" description={error} />
        ) : items.length === 0 ? (
          <EmptyState title="No rubrics" description="Create a Golden Rules rubric." />
        ) : (
          <TableContainer>
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>Name</TableCell>
                  <TableCell>Role</TableCell>
                  <TableCell>Rules</TableCell>
                  <TableCell>Status</TableCell>
                  <TableCell>Actions</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((row) => (
                  <TableRow key={row.id} hover>
                    <TableCell>{row.name}</TableCell>
                    <TableCell>{row.roleName || '—'}</TableCell>
                    <TableCell>
                      <Stack direction="row" spacing={0.5} useFlexGap flexWrap="wrap">
                        {row.rules.slice(0, 3).map((rule) => (
                          <Chip key={rule} size="small" label={rule} />
                        ))}
                        {row.rules.length > 3 && (
                          <Chip size="small" label={`+${row.rules.length - 3}`} variant="outlined" />
                        )}
                      </Stack>
                    </TableCell>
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

      <Dialog open={open} onClose={() => !saving && setOpen(false)} fullWidth maxWidth="md">
        <DialogTitle>{editingId ? 'Edit rubric' : 'Add rubric'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ mt: 1 }}>
            <TextField
              label="Name"
              required
              value={form.name}
              onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
            />
            <TextField
              label="Description"
              multiline
              minRows={2}
              value={form.description}
              onChange={(e) => setForm((f) => ({ ...f, description: e.target.value }))}
            />
            <FormControl fullWidth>
              <InputLabel id="rubric-role">Role</InputLabel>
              <Select
                labelId="rubric-role"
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
            <Stack spacing={1}>
              {(form.rules ?? ['']).map((rule, index) => (
                <Stack key={index} direction="row" spacing={1}>
                  <TextField
                    fullWidth
                    size="small"
                    label={`Rule ${index + 1}`}
                    value={rule}
                    onChange={(e) =>
                      setForm((f) => {
                        const rules = [...(f.rules ?? [])]
                        rules[index] = e.target.value
                        return { ...f, rules }
                      })
                    }
                  />
                  <Button
                    color="error"
                    disabled={(form.rules?.length ?? 0) <= 1}
                    onClick={() =>
                      setForm((f) => ({
                        ...f,
                        rules: (f.rules ?? []).filter((_, i) => i !== index),
                      }))
                    }
                  >
                    Remove
                  </Button>
                </Stack>
              ))}
              <Button
                size="small"
                onClick={() => setForm((f) => ({ ...f, rules: [...(f.rules ?? []), ''] }))}
              >
                Add rule
              </Button>
            </Stack>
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
          <Button onClick={() => setOpen(false)}>Cancel</Button>
          <Button variant="contained" onClick={() => void save()} disabled={saving}>
            Save
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={Boolean(deleteTarget)} onClose={() => setDeleteTarget(null)}>
        <DialogTitle>Delete rubric?</DialogTitle>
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
