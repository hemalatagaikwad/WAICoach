import { useCallback, useEffect, useState } from 'react'
import {
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  FormControlLabel,
  Paper,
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
  createAdminRole,
  deleteAdminRole,
  getAdminRoles,
  updateAdminRole,
} from '../api/adminApi'
import { AdminPageHeader, EmptyState, LoadingBlock } from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { RoleMaster, UpsertRoleRequest } from '../types'

const empty: UpsertRoleRequest = { name: '', description: '', isActive: true }

export default function RolesPage() {
  const { showToast } = useToast()
  const [items, setItems] = useState<RoleMaster[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [open, setOpen] = useState(false)
  const [editingId, setEditingId] = useState<string | null>(null)
  const [form, setForm] = useState<UpsertRoleRequest>(empty)
  const [saving, setSaving] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<RoleMaster | null>(null)

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      setItems(await getAdminRoles())
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load roles.'))
      setItems([])
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    void load()
  }, [load])

  function openCreate() {
    setEditingId(null)
    setForm(empty)
    setOpen(true)
  }

  function openEdit(row: RoleMaster) {
    setEditingId(row.id)
    setForm({ name: row.name, description: row.description, isActive: row.isActive })
    setOpen(true)
  }

  async function save() {
    if (!form.name.trim()) {
      showToast('Role name is required.', 'warning')
      return
    }
    setSaving(true)
    try {
      if (editingId) {
        await updateAdminRole(editingId, form)
        showToast('Role updated.', 'success')
      } else {
        await createAdminRole(form)
        showToast('Role created.', 'success')
      }
      setOpen(false)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to save role.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  async function confirmDelete() {
    if (!deleteTarget) return
    setSaving(true)
    try {
      const result = await deleteAdminRole(deleteTarget.id)
      showToast(result?.message ?? 'Role deleted.', result?.softDeleted ? 'warning' : 'success')
      setDeleteTarget(null)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to delete role.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Roles"
        subtitle="Master list of job roles. Delete soft-deactivates when the role is in use."
        actions={
          <Button variant="contained" onClick={openCreate}>
            Add role
          </Button>
        }
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        {loading ? (
          <LoadingBlock />
        ) : error ? (
          <EmptyState title="Unable to load roles" description={error} />
        ) : items.length === 0 ? (
          <EmptyState title="No roles" description="Create the first role master." />
        ) : (
          <TableContainer>
            <Table size="small">
              <TableHead>
                <TableRow>
                  <TableCell>Name</TableCell>
                  <TableCell>Description</TableCell>
                  <TableCell>Status</TableCell>
                  <TableCell>Actions</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((row) => (
                  <TableRow key={row.id} hover>
                    <TableCell>{row.name}</TableCell>
                    <TableCell>{row.description || '—'}</TableCell>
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
        <DialogTitle>{editingId ? 'Edit role' : 'Add role'}</DialogTitle>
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
            {saving ? 'Saving…' : 'Save'}
          </Button>
        </DialogActions>
      </Dialog>

      <Dialog open={Boolean(deleteTarget)} onClose={() => !saving && setDeleteTarget(null)}>
        <DialogTitle>Delete role?</DialogTitle>
        <DialogContent>
          If &quot;{deleteTarget?.name}&quot; is in use, it will be deactivated instead of hard-deleted.
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteTarget(null)} disabled={saving}>
            Cancel
          </Button>
          <Button color="error" variant="contained" onClick={() => void confirmDelete()} disabled={saving}>
            Delete
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}
