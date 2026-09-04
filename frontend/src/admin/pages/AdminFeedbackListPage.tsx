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
  'Participant',
  'Role',
  'Scenario',
  'Completed',
  'Overall score',
  'Customer sentiment',
  'Actions',
] as const

export default function AdminFeedbackListPage() {
  const navigate = useNavigate()

  const [role, setRole] = useState('')
  const [scenarioId, setScenarioId] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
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
      // Feedback exists only for completed sessions.
      const data = await getAdminSessions({
        status: 'Completed',
        role: role || undefined,
        scenarioId: scenarioId || undefined,
        from: from || undefined,
        to: to || undefined,
        sort: 'startedAt_desc',
        page: page + 1,
        pageSize: rowsPerPage,
      })
      setItems(data.items)
      setTotalCount(data.totalCount)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load feedback records.'))
      setItems([])
      setTotalCount(0)
    } finally {
      setLoading(false)
    }
  }, [role, scenarioId, from, to, page, rowsPerPage])

  useEffect(() => {
    void load()
  }, [load])

  return (
    <Box>
      <AdminPageHeader
        title="Feedback / scores"
        subtitle="Completed sessions with AI feedback. Open a row to see the full scorecard."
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
            <InputLabel id="feedback-role-filter">Role</InputLabel>
            <Select
              labelId="feedback-role-filter"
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

          <FormControl size="small" sx={{ minWidth: 240 }}>
            <InputLabel id="feedback-scenario-filter">Scenario</InputLabel>
            <Select
              labelId="feedback-scenario-filter"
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
          <LoadingBlock label="Loading feedback…" />
        ) : error ? (
          <EmptyState title="Unable to load feedback" description={error} />
        ) : (
          <>
            <TableContainer>
              <Table aria-label="Feedback table">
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
                          title="No feedback yet"
                          description="Feedback appears after a learner ends a practice session and the AI evaluation is generated."
                        />
                      </TableCell>
                    </TableRow>
                  ) : (
                    items.map((row) => (
                      <TableRow key={row.sessionId} hover>
                        <TableCell>{row.participantName}</TableCell>
                        <TableCell>{row.role}</TableCell>
                        <TableCell sx={{ maxWidth: 240 }}>{row.scenarioName}</TableCell>
                        <TableCell>
                          {row.endedAt
                            ? new Date(row.endedAt).toLocaleString()
                            : new Date(row.startedAt).toLocaleString()}
                        </TableCell>
                        <TableCell>{row.overallScore ?? '—'}</TableCell>
                        <TableCell>
                          {row.customerSentiment ? (
                            <Chip
                              size="small"
                              variant="outlined"
                              label={row.customerSentiment}
                              color={
                                row.customerSentiment === 'Positive'
                                  ? 'success'
                                  : row.customerSentiment === 'Negative'
                                    ? 'error'
                                    : 'default'
                              }
                            />
                          ) : (
                            '—'
                          )}
                        </TableCell>
                        <TableCell>
                          <Button
                            size="small"
                            onClick={() => navigate(`/admin/feedback/${row.sessionId}`)}
                          >
                            View details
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
