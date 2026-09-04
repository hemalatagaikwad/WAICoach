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
  TextField,
  Typography,
} from '@mui/material'
import { getApiErrorMessage } from '../../api/client'
import {
  getAdminScenarios,
  getScenarioGoldenRules,
  updateScenarioGoldenRules,
} from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type { AdminScenario, ScenarioGoldenRules } from '../types'

export default function GoldenRulesPage() {
  const { showToast } = useToast()

  const [scenarios, setScenarios] = useState<AdminScenario[]>([])
  const [scenarioId, setScenarioId] = useState('')
  const [roleFilter, setRoleFilter] = useState('')
  const [rulesData, setRulesData] = useState<ScenarioGoldenRules | null>(null)
  const [draftRules, setDraftRules] = useState<string[]>([''])
  const [loadingList, setLoadingList] = useState(true)
  const [loadingRules, setLoadingRules] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const loadScenarios = useCallback(async () => {
    setLoadingList(true)
    setError(null)
    try {
      const data = await getAdminScenarios({
        role: roleFilter || undefined,
      })
      setScenarios(data)
      if (data.length > 0) {
        setScenarioId((prev) => (prev && data.some((s) => s.id === prev) ? prev : data[0].id))
      } else {
        setScenarioId('')
        setRulesData(null)
        setDraftRules([''])
      }
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to load scenarios for Golden Rules.'))
      setScenarios([])
    } finally {
      setLoadingList(false)
    }
  }, [roleFilter])

  const [allRoles, setAllRoles] = useState<string[]>([])

  useEffect(() => {
    let active = true
    void getAdminScenarios()
      .then((data) => {
        if (!active) return
        setAllRoles(Array.from(new Set(data.map((s) => s.role))).sort())
      })
      .catch(() => {
        if (active) setAllRoles([])
      })
    return () => {
      active = false
    }
  }, [])

  useEffect(() => {
    void loadScenarios()
  }, [loadScenarios])

  useEffect(() => {
    if (!scenarioId) return

    let active = true
    async function loadRules() {
      setLoadingRules(true)
      setError(null)
      try {
        const data = await getScenarioGoldenRules(scenarioId)
        if (!active) return
        setRulesData(data)
        setDraftRules(data.goldenRules.length > 0 ? data.goldenRules : [''])
      } catch (err) {
        if (active) {
          setError(getApiErrorMessage(err, 'Unable to load Golden Rules.'))
          setRulesData(null)
        }
      } finally {
        if (active) setLoadingRules(false)
      }
    }

    void loadRules()
    return () => {
      active = false
    }
  }, [scenarioId])

  function updateRule(index: number, value: string) {
    setDraftRules((prev) => {
      const next = [...prev]
      next[index] = value
      return next
    })
  }

  function addRule() {
    setDraftRules((prev) => [...prev, ''])
  }

  function removeRule(index: number) {
    setDraftRules((prev) => (prev.length <= 1 ? prev : prev.filter((_, i) => i !== index)))
  }

  async function handleSave() {
    if (!scenarioId) return

    const cleaned = draftRules.map((r) => r.trim()).filter(Boolean)
    if (cleaned.length === 0) {
      showToast('Add at least one Golden Rule before saving.', 'warning')
      return
    }

    setSaving(true)
    try {
      const updated = await updateScenarioGoldenRules(scenarioId, cleaned)
      setRulesData(updated)
      setDraftRules(updated.goldenRules.length > 0 ? updated.goldenRules : [''])
      showToast('Golden Rules saved.', 'success')
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to save Golden Rules.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  const roles = allRoles.length > 0 ? allRoles : Array.from(new Set(scenarios.map((s) => s.role))).sort()

  return (
    <Box>
      <AdminPageHeader
        title="Golden Rules"
        subtitle="Configure scoring rules per scenario. Uses GET/PUT /api/admin/scenarios/{id}/golden-rules."
      />

      <Paper elevation={0} sx={{ p: 2, border: '1px solid', borderColor: 'divider', mb: 2 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={1.5} useFlexGap flexWrap="wrap">
          <FormControl size="small" sx={{ minWidth: 180 }}>
            <InputLabel id="golden-role-filter">Role</InputLabel>
            <Select
              labelId="golden-role-filter"
              label="Role"
              value={roleFilter}
              onChange={(e) => setRoleFilter(e.target.value)}
            >
              <MenuItem value="">All</MenuItem>
              {roles.map((role) => (
                <MenuItem key={role} value={role}>
                  {role}
                </MenuItem>
              ))}
              {roles.length === 0 && <MenuItem value="Project Manager">Project Manager</MenuItem>}
            </Select>
          </FormControl>

          <FormControl size="small" sx={{ minWidth: 320 }} disabled={loadingList || scenarios.length === 0}>
            <InputLabel id="golden-scenario-select">Scenario</InputLabel>
            <Select
              labelId="golden-scenario-select"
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
      </Paper>

      {loadingList || loadingRules ? (
        <LoadingBlock label="Loading Golden Rules…" />
      ) : error ? (
        <EmptyState title="Unable to load Golden Rules" description={error} />
      ) : !scenarioId || !rulesData ? (
        <EmptyState
          title="No scenarios available"
          description="Create an Active scenario first, then configure its Golden Rules here."
        />
      ) : (
        <Paper elevation={0} sx={{ p: 3, border: '1px solid', borderColor: 'divider' }}>
          <Stack spacing={2}>
            <Box>
              <Typography variant="h6">{rulesData.scenarioName}</Typography>
              <Stack direction="row" spacing={1} sx={{ mt: 1 }}>
                <Chip size="small" label={rulesData.role} />
                <Chip size="small" variant="outlined" label={`${draftRules.filter((r) => r.trim()).length} rules`} />
              </Stack>
            </Box>

            <Stack direction="row" justifyContent="space-between" alignItems="center">
              <Typography variant="subtitle1">Scoring rules</Typography>
              <Button size="small" onClick={addRule}>
                Add rule
              </Button>
            </Stack>

            <Stack spacing={1.5}>
              {draftRules.map((rule, index) => (
                <Stack key={index} direction={{ xs: 'column', sm: 'row' }} spacing={1}>
                  <TextField
                    fullWidth
                    size="small"
                    label={`Rule ${index + 1}`}
                    value={rule}
                    onChange={(e) => updateRule(index, e.target.value)}
                  />
                  <Button
                    color="error"
                    disabled={draftRules.length <= 1}
                    onClick={() => removeRule(index)}
                  >
                    Remove
                  </Button>
                </Stack>
              ))}
            </Stack>

            <Stack direction="row" spacing={1.5} justifyContent="flex-end">
              <Button
                variant="outlined"
                disabled={saving}
                onClick={() =>
                  setDraftRules(rulesData.goldenRules.length > 0 ? [...rulesData.goldenRules] : [''])
                }
              >
                Reset
              </Button>
              <Button variant="contained" disabled={saving} onClick={() => void handleSave()}>
                {saving ? 'Saving…' : 'Save Golden Rules'}
              </Button>
            </Stack>
          </Stack>
        </Paper>
      )}
    </Box>
  )
}
