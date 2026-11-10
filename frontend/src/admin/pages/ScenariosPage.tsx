import { useCallback, useEffect, useState } from 'react'
import {
  Box,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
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
} from '@mui/material'
import { useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../../api/client'
import { deleteAdminScenario, getAdminScenarios } from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { AdminScenario } from '../types'

const COLUMNS = [
  'Scenario name',
  'Role',
  'Practice',
  'Objective',
  'Difficulty',
  'Duration',
  'Status',
  'Actions',
] as const

export default function ScenariosPage() {
  const navigate = useNavigate()
  const { showToast } = useToast()

  const [keyword, setKeyword] = useState('')
  const [role, setRole] = useState('')
  const [difficulty, setDifficulty] = useState('')
  const [status, setStatus] = useState('')
  const [items, setItems] = useState<AdminScenario[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [deleteTarget, setDeleteTarget] = useState<AdminScenario | null>(null)
  const [deleting, setDeleting] = useState(false)

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      const data = await getAdminScenarios({
        keyword: keyword || undefined,
        role: role || undefined,
        difficulty: difficulty || undefined,
        status: status || undefined,
      })
      setItems(data)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load scenarios.'))
      setItems([])
    } finally {
      setLoading(false)
    }
  }, [keyword, role, difficulty, status])

  useEffect(() => {
    void load()
  }, [load])

  async function handleDelete() {
    if (!deleteTarget) return
    setDeleting(true)
    try {
      await deleteAdminScenario(deleteTarget.id)
      showToast('Scenario deleted.', 'success')
      setDeleteTarget(null)
      await load()
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to delete scenario.'), 'error')
    } finally {
      setDeleting(false)
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Scenarios"
        subtitle="Manage the scenario library used for coaching practice."
        actions={
          <Button variant="contained" onClick={() => navigate('/admin/scenarios/new')}>
            Create scenario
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
            label="Keyword"
            placeholder="Name or objective"
            value={keyword}
            onChange={(e) => setKeyword(e.target.value)}
            sx={{ minWidth: { md: 220 } }}
          />
          <FormControl size="small" sx={{ minWidth: 160 }}>
            <InputLabel id="scenario-role-filter">Role</InputLabel>
            <Select
              labelId="scenario-role-filter"
              label="Role"
              value={role}
              onChange={(e) => setRole(e.target.value)}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="Project Manager">Project Manager</MenuItem>
            </Select>
          </FormControl>
          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="scenario-difficulty-filter">Difficulty</InputLabel>
            <Select
              labelId="scenario-difficulty-filter"
              label="Difficulty"
              value={difficulty}
              onChange={(e) => setDifficulty(e.target.value)}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="Green">Green</MenuItem>
              <MenuItem value="Yellow">Yellow</MenuItem>
              <MenuItem value="Red">Red</MenuItem>
            </Select>
          </FormControl>
          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="scenario-status-filter">Status</InputLabel>
            <Select
              labelId="scenario-status-filter"
              label="Status"
              value={status}
              onChange={(e) => setStatus(e.target.value)}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="Active">Active</MenuItem>
              <MenuItem value="Inactive">Inactive</MenuItem>
            </Select>
          </FormControl>
        </Stack>

        {loading ? (
          <LoadingBlock label="Loading scenarios…" />
        ) : error ? (
          <EmptyState title="Unable to load scenarios" description={error} />
        ) : items.length === 0 ? (
          <EmptyState
            title="No scenarios found"
            description="Try clearing filters, or create a new scenario."
          />
        ) : (
          <TableContainer>
            <Table aria-label="Scenarios table">
              <TableHead>
                <TableRow>
                  {COLUMNS.map((col) => (
                    <TableCell key={col}>{col}</TableCell>
                  ))}
                </TableRow>
              </TableHead>
              <TableBody>
                {items.map((row) => (
                  <TableRow key={row.id} hover>
                    <TableCell>{row.name}</TableCell>
                    <TableCell>{row.role}</TableCell>
                    <TableCell>{row.practiceType === 'Interview' ? 'Interview' : 'Role play'}</TableCell>
                    <TableCell sx={{ maxWidth: 280 }}>{row.objective}</TableCell>
                    <TableCell>
                      <Chip
                        size="small"
                        label={row.difficulty}
                        color={
                          row.difficulty === 'Green'
                            ? 'success'
                            : row.difficulty === 'Yellow'
                              ? 'warning'
                              : 'error'
                        }
                        variant="outlined"
                      />
                    </TableCell>
                    <TableCell>
                      {row.durationMinutes != null ? `${row.durationMinutes} min` : '—'}
                    </TableCell>
                    <TableCell>{row.status}</TableCell>
                    <TableCell>
                      <Stack direction="row" spacing={1}>
                        <Button size="small" onClick={() => navigate(`/admin/scenarios/${row.id}`)}>
                          View
                        </Button>
                        <Button
                          size="small"
                          onClick={() => navigate(`/admin/scenarios/${row.id}/edit`)}
                        >
                          Edit
                        </Button>
                        <Button
                          size="small"
                          color="error"
                          onClick={() => setDeleteTarget(row)}
                        >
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

      <Dialog open={Boolean(deleteTarget)} onClose={() => !deleting && setDeleteTarget(null)}>
        <DialogTitle>Delete scenario?</DialogTitle>
        <DialogContent>
          <DialogContentText>
            Delete &quot;{deleteTarget?.name}&quot;? This cannot be undone. Scenarios with existing
            practice sessions cannot be deleted.
          </DialogContentText>
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setDeleteTarget(null)} disabled={deleting}>
            Cancel
          </Button>
          <Button color="error" variant="contained" onClick={() => void handleDelete()} disabled={deleting}>
            {deleting ? 'Deleting…' : 'Delete'}
          </Button>
        </DialogActions>
      </Dialog>
    </Box>
  )
}
