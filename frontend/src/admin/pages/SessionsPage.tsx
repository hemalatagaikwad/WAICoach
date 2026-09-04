import { useCallback, useEffect, useState } from 'react'
import {
  Box,
  Button,
  Chip,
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
  TableSortLabel,
  TextField,
} from '@mui/material'
import { useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../../api/client'
import { getAdminScenarios, getAdminSessions } from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import type { AdminScenario, AdminSessionListItem } from '../types'

const COLUMNS = [
  { id: 'participant', label: 'Participant', sortable: false },
  { id: 'role', label: 'Role', sortable: false },
  { id: 'scenario', label: 'Scenario', sortable: false },
  { id: 'startedAt', label: 'Date', sortable: true },
  { id: 'duration', label: 'Duration', sortable: false },
  { id: 'score', label: 'Score', sortable: true },
  { id: 'sentiment', label: 'Customer sentiment', sortable: false },
  { id: 'status', label: 'Status', sortable: false },
  { id: 'actions', label: 'Actions', sortable: false },
] as const

type SortKey = 'startedAt_desc' | 'startedAt_asc' | 'score_desc' | 'score_asc'

export default function SessionsPage() {
  const navigate = useNavigate()

  const [role, setRole] = useState('')
  const [scenarioId, setScenarioId] = useState('')
  const [status, setStatus] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [sort, setSort] = useState<SortKey>('startedAt_desc')
  const [page, setPage] = useState(0)
  const [rowsPerPage, setRowsPerPage] = useState(10)

  const [scenarios, setScenarios] = useState<AdminScenario[]>([])
  const [items, setItems] = useState<AdminSessionListItem[]>([])
  const [totalCount, setTotalCount] = useState(0)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true
    void getAdminScenarios()
      .then((data) => {
        if (active) setScenarios(data)
      })
      .catch(() => {
        if (active) setScenarios([])
      })
    return () => {
      active = false
    }
  }, [])

  const load = useCallback(async () => {
    setLoading(true)
    setError(null)
    try {
      const data = await getAdminSessions({
        role: role || undefined,
        scenarioId: scenarioId || undefined,
        status: status || undefined,
        from: from || undefined,
        to: to || undefined,
        sort,
        page: page + 1,
        pageSize: rowsPerPage,
      })
      setItems(data.items)
      setTotalCount(data.totalCount)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load sessions.'))
      setItems([])
      setTotalCount(0)
    } finally {
      setLoading(false)
    }
  }, [role, scenarioId, status, from, to, sort, page, rowsPerPage])

  useEffect(() => {
    void load()
  }, [load])

  function handleSort(column: 'startedAt' | 'score') {
    if (column === 'startedAt') {
      setSort((prev) => (prev === 'startedAt_desc' ? 'startedAt_asc' : 'startedAt_desc'))
    } else {
      setSort((prev) => (prev === 'score_desc' ? 'score_asc' : 'score_desc'))
    }
    setPage(0)
  }

  function sortDirection(column: 'startedAt' | 'score'): 'asc' | 'desc' | false {
    if (column === 'startedAt') {
      if (sort === 'startedAt_asc') return 'asc'
      if (sort === 'startedAt_desc') return 'desc'
      return false
    }
    if (sort === 'score_asc') return 'asc'
    if (sort === 'score_desc') return 'desc'
    return false
  }

  return (
    <Box>
      <AdminPageHeader
        title="Sessions"
        subtitle="Practice sessions across participants from GET /api/admin/sessions."
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider' }}>
        <Stack
          direction={{ xs: 'column', md: 'row' }}
          spacing={1.5}
          useFlexGap
          flexWrap="wrap"
          sx={{ mb: 2 }}
        >
          <FormControl size="small" sx={{ minWidth: 160 }}>
            <InputLabel id="session-role-filter">Role</InputLabel>
            <Select
              labelId="session-role-filter"
              label="Role"
              value={role}
              onChange={(e) => {
                setRole(e.target.value)
                setPage(0)
              }}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="Project Manager">Project Manager</MenuItem>
            </Select>
          </FormControl>

          <FormControl size="small" sx={{ minWidth: 220 }}>
            <InputLabel id="session-scenario-filter">Scenario</InputLabel>
            <Select
              labelId="session-scenario-filter"
              label="Scenario"
              value={scenarioId}
              onChange={(e) => {
                setScenarioId(e.target.value)
                setPage(0)
              }}
            >
              <MenuItem value="">All</MenuItem>
              {scenarios.map((s) => (
                <MenuItem key={s.id} value={s.id}>
                  {s.name}
                </MenuItem>
              ))}
            </Select>
          </FormControl>

          <FormControl size="small" sx={{ minWidth: 140 }}>
            <InputLabel id="session-status-filter">Status</InputLabel>
            <Select
              labelId="session-status-filter"
              label="Status"
              value={status}
              onChange={(e) => {
                setStatus(e.target.value)
                setPage(0)
              }}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="InProgress">In Progress</MenuItem>
              <MenuItem value="Completed">Completed</MenuItem>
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
          <LoadingBlock label="Loading sessions…" />
        ) : error ? (
          <EmptyState title="Unable to load sessions" description={error} />
        ) : (
          <>
            <TableContainer>
              <Table aria-label="Sessions table">
                <TableHead>
                  <TableRow>
                    {COLUMNS.map((col) => (
                      <TableCell key={col.id}>
                        {col.sortable ? (
                          <TableSortLabel
                            active={sortDirection(col.id === 'startedAt' ? 'startedAt' : 'score') !== false}
                            direction={
                              sortDirection(col.id === 'startedAt' ? 'startedAt' : 'score') || 'desc'
                            }
                            onClick={() =>
                              handleSort(col.id === 'startedAt' ? 'startedAt' : 'score')
                            }
                          >
                            {col.label}
                          </TableSortLabel>
                        ) : (
                          col.label
                        )}
                      </TableCell>
                    ))}
                  </TableRow>
                </TableHead>
                <TableBody>
                  {items.length === 0 ? (
                    <TableRow>
                      <TableCell colSpan={COLUMNS.length} sx={{ border: 0, p: 0 }}>
                        <EmptyState
                          title="No sessions found"
                          description="Try clearing filters, or complete a practice session in the learner app."
                        />
                      </TableCell>
                    </TableRow>
                  ) : (
                    items.map((row) => (
                      <TableRow key={row.sessionId} hover>
                        <TableCell>{row.participantName}</TableCell>
                        <TableCell>{row.role}</TableCell>
                        <TableCell sx={{ maxWidth: 240 }}>{row.scenarioName}</TableCell>
                        <TableCell>{new Date(row.startedAt).toLocaleString()}</TableCell>
                        <TableCell>
                          {row.durationMinutes != null ? `${row.durationMinutes} min` : '—'}
                        </TableCell>
                        <TableCell>{row.overallScore ?? '—'}</TableCell>
                        <TableCell>{row.customerSentiment ?? '—'}</TableCell>
                        <TableCell>
                          <Chip
                            size="small"
                            label={row.status}
                            color={row.status === 'Completed' ? 'success' : 'default'}
                            variant="outlined"
                          />
                        </TableCell>
                        <TableCell>
                          <Button
                            size="small"
                            disabled={row.status !== 'Completed'}
                            onClick={() => navigate(`/admin/feedback/${row.sessionId}`)}
                          >
                            View feedback
                          </Button>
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
    </Box>
  )
}
