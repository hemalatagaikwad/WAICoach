import { useCallback, useEffect, useState } from 'react'
import {
  Box,
  Button,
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
  Typography,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import {
  exportParticipantsCsv,
  exportScenarioUsageCsv,
  exportSessionsCsv,
  getAdminReportSummary,
  getAdminScenarios,
} from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { AdminReportSummary, AdminScenario } from '../types'

export default function ReportsPage() {
  const { showToast } = useToast()

  const [role, setRole] = useState('')
  const [scenarioId, setScenarioId] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [scenarios, setScenarios] = useState<AdminScenario[]>([])
  const [report, setReport] = useState<AdminReportSummary | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState<string | null>(null)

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
      const data = await getAdminReportSummary({
        role: role || undefined,
        scenarioId: scenarioId || undefined,
        from: from || undefined,
        to: to || undefined,
      })
      setReport(data)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load reports.'))
      setReport(null)
    } finally {
      setLoading(false)
    }
  }, [role, scenarioId, from, to])

  useEffect(() => {
    void load()
  }, [load])

  async function handleExport(
    kind: 'sessions' | 'participants' | 'scenario-usage',
  ) {
    setExporting(kind)
    try {
      const params = {
        role: role || undefined,
        scenarioId: scenarioId || undefined,
        from: from || undefined,
        to: to || undefined,
      }
      if (kind === 'sessions') await exportSessionsCsv(params)
      else if (kind === 'participants') await exportParticipantsCsv(params)
      else await exportScenarioUsageCsv(params)
      showToast('Export downloaded.', 'success')
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Export failed.'), 'error')
    } finally {
      setExporting(null)
    }
  }

  return (
    <Box>
      <AdminPageHeader
        title="Reports"
        subtitle="Score trend, completion, scenario usage, and role performance from GET /api/admin/reports/summary."
        actions={
          <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
            <Button
              variant="outlined"
              size="small"
              disabled={Boolean(exporting)}
              onClick={() => void handleExport('sessions')}
            >
              {exporting === 'sessions' ? 'Exporting…' : 'Export sessions CSV'}
            </Button>
            <Button
              variant="outlined"
              size="small"
              disabled={Boolean(exporting)}
              onClick={() => void handleExport('participants')}
            >
              {exporting === 'participants' ? 'Exporting…' : 'Export participants CSV'}
            </Button>
            <Button
              variant="outlined"
              size="small"
              disabled={Boolean(exporting)}
              onClick={() => void handleExport('scenario-usage')}
            >
              {exporting === 'scenario-usage' ? 'Exporting…' : 'Export scenario usage CSV'}
            </Button>
          </Stack>
        }
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider', mb: 2 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.5} useFlexGap flexWrap="wrap">
          <FormControl size="small" sx={{ minWidth: 160 }}>
            <InputLabel id="report-role-filter">Role</InputLabel>
            <Select
              labelId="report-role-filter"
              label="Role"
              value={role}
              onChange={(e) => setRole(e.target.value)}
            >
              <MenuItem value="">All</MenuItem>
              <MenuItem value="Project Manager">Project Manager</MenuItem>
            </Select>
          </FormControl>
          <FormControl size="small" sx={{ minWidth: 240 }}>
            <InputLabel id="report-scenario-filter">Scenario</InputLabel>
            <Select
              labelId="report-scenario-filter"
              label="Scenario"
              value={scenarioId}
              onChange={(e) => setScenarioId(e.target.value)}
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
            onChange={(e) => setFrom(e.target.value)}
            sx={{ minWidth: 150 }}
          />
          <TextField
            size="small"
            label="To"
            type="date"
            InputLabelProps={{ shrink: true }}
            value={to}
            onChange={(e) => setTo(e.target.value)}
            sx={{ minWidth: 150 }}
          />
        </Stack>
      </Paper>

      {loading ? (
        <LoadingBlock label="Loading reports…" />
      ) : error ? (
        <EmptyState title="Unable to load reports" description={error} />
      ) : !report ? (
        <EmptyState title="No report data" description="No report summary was returned." />
      ) : (
        <Stack spacing={3}>
          <ReportTable
            title="Score trend"
            empty="No score trend data for the selected filters."
            headers={['Date', 'Sessions', 'Completed', 'Average score']}
            rows={report.scoreTrend.map((r) => [
              r.date,
              String(r.totalSessions),
              String(r.completedSessions),
              r.averageScore != null ? String(r.averageScore) : '—',
            ])}
          />

          <ReportTable
            title="Completion trend"
            empty="No completion trend data for the selected filters."
            headers={['Date', 'Total sessions', 'Completed sessions', 'Average score']}
            rows={report.completionTrend.map((r) => [
              r.date,
              String(r.totalSessions),
              String(r.completedSessions),
              r.averageScore != null ? String(r.averageScore) : '—',
            ])}
          />

          <ReportTable
            title="Scenario usage"
            empty="No scenario usage data for the selected filters."
            headers={['Scenario', 'Sessions', 'Completed', 'Average score']}
            rows={report.scenarioUsage.map((r) => [
              r.scenarioName,
              String(r.sessionCount),
              String(r.completedCount),
              r.averageScore != null ? String(r.averageScore) : '—',
            ])}
          />

          <ReportTable
            title="Role-wise performance"
            empty="No role performance data for the selected filters."
            headers={['Role', 'Participants', 'Completed sessions', 'Average score']}
            rows={report.rolePerformance.map((r) => [
              r.role,
              String(r.participants),
              String(r.completedSessions),
              r.averageScore != null ? String(r.averageScore) : '—',
            ])}
          />
        </Stack>
      )}
    </Box>
  )
}

function ReportTable({
  title,
  headers,
  rows,
  empty,
}: {
  title: string
  headers: string[]
  rows: string[][]
  empty: string
}) {
  return (
    <Box>
      <Typography variant="h6" sx={{ mb: 1.5 }}>
        {title}
      </Typography>
      {rows.length === 0 ? (
        <EmptyState title={`No ${title.toLowerCase()}`} description={empty} />
      ) : (
        <TableContainer
          component={Paper}
          elevation={0}
          sx={{ border: '1px solid', borderColor: 'divider' }}
        >
          <Table size="small" aria-label={title}>
            <TableHead>
              <TableRow>
                {headers.map((h) => (
                  <TableCell key={h}>{h}</TableCell>
                ))}
              </TableRow>
            </TableHead>
            <TableBody>
              {rows.map((row, idx) => (
                <TableRow key={`${title}-${idx}`} hover>
                  {row.map((cell, cellIdx) => (
                    <TableCell key={`${idx}-${cellIdx}`}>{cell}</TableCell>
                  ))}
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </Box>
  )
}
