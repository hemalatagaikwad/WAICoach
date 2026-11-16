import { useEffect, useState } from 'react'
import {
  Alert,
  Box,
  Button,
  Chip,
  FormControl,
  FormHelperText,
  InputLabel,
  MenuItem,
  Paper,
  Select,
  Stack,
  TextField,
  Typography,
} from '@mui/material'
import { useNavigate, useParams } from 'react-router-dom'
import { getApiErrorMessage } from '../../api/client'
import {
  CUSTOMER_GENDERS,
  CUSTOMER_VOICES,
  defaultVoiceForGender,
  voiceLabel,
} from '../../constants/customerVoices'
import {
  createAdminScenario,
  getAdminDifficulties,
  getAdminPersonas,
  getAdminRoles,
  getAdminRubrics,
  getAdminScenario,
  getAdminVoiceCatalog,
  updateAdminScenario,
} from '../api/adminApi'
import {
  AdminPageHeader,
  EmptyState,
  LoadingBlock,
} from '../components/AdminPrimitives'
import { useToast } from '../components/ToastProvider'
import type {
  CustomerGenderOption,
  CustomerVoiceOption,
  DifficultyMaster,
  PersonaMaster,
  RoleMaster,
  RubricMaster,
  UpsertScenarioRequest,
} from '../types'

const emptyForm: UpsertScenarioRequest = {
  role: 'Project Manager',
  name: '',
  objective: '',
  difficulty: 'Green',
  personaName: '',
  personaRole: '',
  personaDescription: '',
  personaGender: 'Neutral',
  voiceName: defaultVoiceForGender('Neutral'),
  systemPrompt: '',
  goldenRules: [''],
  durationMinutes: 20,
  status: 'Active',
  practiceType: 'RolePlay',
}

function toForm(data: {
  role: string
  name: string
  objective: string
  difficulty: string
  personaName: string
  personaRole: string
  personaDescription: string
  systemPrompt: string
  goldenRules: string[]
  durationMinutes: number | null
  status: string
  practiceType?: string
  personaGender?: string
  voiceName?: string | null
  personaId?: string | null
  rubricId?: string | null
}): UpsertScenarioRequest {
  const gender = data.personaGender || 'Neutral'
  return {
    role: data.role,
    name: data.name,
    objective: data.objective,
    difficulty: data.difficulty,
    personaName: data.personaName,
    personaRole: data.personaRole,
    personaDescription: data.personaDescription,
    personaGender: gender,
    voiceName: data.voiceName || defaultVoiceForGender(gender),
    systemPrompt: data.systemPrompt,
    goldenRules: data.goldenRules.length > 0 ? data.goldenRules : [''],
    durationMinutes: data.durationMinutes,
    status: data.status,
    practiceType: data.practiceType === 'Interview' ? 'Interview' : 'RolePlay',
    personaId: data.personaId ?? null,
    rubricId: data.rubricId ?? null,
  }
}

interface ScenarioFormPageProps {
  mode: 'create' | 'edit' | 'view'
}

export default function ScenarioFormPage({ mode }: ScenarioFormPageProps) {
  const { id } = useParams<{ id: string }>()
  const navigate = useNavigate()
  const { showToast } = useToast()

  const [form, setForm] = useState<UpsertScenarioRequest>(emptyForm)
  const [loading, setLoading] = useState(mode !== 'create')
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [roles, setRoles] = useState<RoleMaster[]>([])
  const [difficulties, setDifficulties] = useState<DifficultyMaster[]>([])
  const [personas, setPersonas] = useState<PersonaMaster[]>([])
  const [rubrics, setRubrics] = useState<RubricMaster[]>([])
  const [genders, setGenders] = useState<CustomerGenderOption[]>([...CUSTOMER_GENDERS])
  const [voices, setVoices] = useState<CustomerVoiceOption[]>([...CUSTOMER_VOICES])

  const readOnly = mode === 'view'

  useEffect(() => {
    void Promise.all([
      getAdminRoles({ activeOnly: true }),
      getAdminDifficulties(),
      getAdminPersonas({ activeOnly: true }),
      getAdminRubrics({ activeOnly: true }),
      getAdminVoiceCatalog(),
    ])
      .then(([r, d, p, rub, voiceCatalog]) => {
        setRoles(r)
        setDifficulties(d)
        setPersonas(p)
        setRubrics(rub)
        if (voiceCatalog.genders.length > 0) setGenders(voiceCatalog.genders)
        if (voiceCatalog.voices.length > 0) setVoices(voiceCatalog.voices)
      })
      .catch(() => undefined)
  }, [])

  useEffect(() => {
    if (mode === 'create' || !id) return

    let active = true
    async function load() {
      setLoading(true)
      setError(null)
      try {
        const data = await getAdminScenario(id!)
        if (active) setForm(toForm(data))
      } catch (err) {
        if (active) setError(getApiErrorMessage(err, 'Unable to load scenario.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [id, mode])

  function updateRule(index: number, value: string) {
    setForm((prev) => {
      const next = [...prev.goldenRules]
      next[index] = value
      return { ...prev, goldenRules: next }
    })
  }

  function addRule() {
    setForm((prev) => ({ ...prev, goldenRules: [...prev.goldenRules, ''] }))
  }

  function removeRule(index: number) {
    setForm((prev) => ({
      ...prev,
      goldenRules: prev.goldenRules.filter((_, i) => i !== index),
    }))
  }

  function validate(): string | null {
    if (!form.name.trim()) return 'Scenario name is required.'
    if (!form.role.trim()) return 'Role is required.'
    if (!form.objective.trim()) return 'Objective is required.'
    if (!form.personaName.trim()) return 'Persona name is required.'
    if (!form.personaRole.trim()) return 'Persona role is required.'
    if (!form.personaDescription.trim()) return 'Persona description is required.'
    if (!form.systemPrompt.trim()) return 'System prompt is required.'
    if (!['Green', 'Yellow', 'Red'].includes(form.difficulty)) {
      return 'Difficulty must be Green, Yellow, or Red.'
    }
    if (form.goldenRules.filter((r) => r.trim()).length === 0) {
      return 'At least one Golden Rule is required.'
    }
    return null
  }

  async function handleSave() {
    const validationError = validate()
    if (validationError) {
      showToast(validationError, 'warning')
      return
    }

    const payload: UpsertScenarioRequest = {
      ...form,
      role: form.role.trim(),
      name: form.name.trim(),
      objective: form.objective.trim(),
      personaName: form.personaName.trim(),
      personaRole: form.personaRole.trim(),
      personaDescription: form.personaDescription.trim(),
      systemPrompt: form.systemPrompt.trim(),
      goldenRules: form.goldenRules.map((r) => r.trim()).filter(Boolean),
      durationMinutes:
        form.durationMinutes === null || form.durationMinutes === undefined
          ? null
          : Number(form.durationMinutes),
      status: form.status || 'Active',
      practiceType: form.practiceType === 'Interview' ? 'Interview' : 'RolePlay',
    }

    setSaving(true)
    try {
      if (mode === 'create') {
        const created = await createAdminScenario(payload)
        showToast('Scenario created.', 'success')
        navigate(`/admin/scenarios/${created.id}`)
      } else if (id) {
        await updateAdminScenario(id, payload)
        showToast('Scenario updated.', 'success')
        navigate(`/admin/scenarios/${id}`)
      }
    } catch (err) {
      showToast(getApiErrorMessage(err, 'Unable to save scenario.'), 'error')
    } finally {
      setSaving(false)
    }
  }

  const title =
    mode === 'create' ? 'Create scenario' : mode === 'edit' ? 'Edit scenario' : 'Scenario details'

  if (loading) {
    return <LoadingBlock label="Loading scenario…" />
  }

  if (error) {
    return <EmptyState title="Unable to load scenario" description={error} />
  }

  return (
    <Box>
      <AdminPageHeader
        title={title}
        subtitle={
          mode === 'view'
            ? 'What each field means for the learner and the AI customer.'
            : 'Role is the learner’s job. Persona role is the customer the AI plays. Active scenarios can be scheduled.'
        }
        actions={
          <Stack direction="row" spacing={1}>
            <Button variant="outlined" onClick={() => navigate('/admin/scenarios')}>
              Back to list
            </Button>
            {mode === 'view' && id && (
              <Button variant="contained" onClick={() => navigate(`/admin/scenarios/${id}/edit`)}>
                Edit
              </Button>
            )}
          </Stack>
        }
      />

      <Paper elevation={0} sx={{ p: 3, border: '1px solid', borderColor: 'divider' }}>
        <Stack spacing={2.5}>
          <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
            <TextField
              label="Scenario name"
              required
              fullWidth
              value={form.name}
              disabled={readOnly}
              helperText="The title the learner sees on the practice card."
              onChange={(e) => setForm((f) => ({ ...f, name: e.target.value }))}
            />
            <FormControl fullWidth required disabled={readOnly}>
              <InputLabel id="scenario-role">Role</InputLabel>
              <Select
                labelId="scenario-role"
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
              <FormHelperText>
                {form.practiceType === 'Interview'
                  ? 'The job the candidate is interviewing for. This is not the interviewer the AI plays.'
                  : 'The learner’s job, such as Project Manager. This is not the customer the AI plays.'}
              </FormHelperText>
            </FormControl>
          </Stack>

          <FormControl fullWidth disabled={readOnly}>
            <InputLabel id="practice-type-label">Practice type</InputLabel>
            <Select
              labelId="practice-type-label"
              label="Practice type"
              value={form.practiceType === 'Interview' ? 'Interview' : 'RolePlay'}
              onChange={(e) => setForm((f) => ({ ...f, practiceType: e.target.value }))}
            >
              <MenuItem value="RolePlay">Role play (training and meetings)</MenuItem>
              <MenuItem value="Interview">Interview practice</MenuItem>
            </Select>
            <FormHelperText>
              Role play is the current training and HR meeting behavior. Interview practice applies only to scenarios set to Interview. Existing scenarios stay role play.
            </FormHelperText>
          </FormControl>

          <TextField
            label="Objective"
            required
            fullWidth
            multiline
            minRows={2}
            value={form.objective}
            disabled={readOnly}
            helperText={
              form.practiceType === 'Interview'
                ? 'What the candidate should demonstrate. The interviewer knows this goal but is told not to coach.'
                : 'What the learner should achieve. The AI knows this goal but is told not to coach.'
            }
            onChange={(e) => setForm((f) => ({ ...f, objective: e.target.value }))}
          />

          <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
            <FormControl fullWidth disabled={readOnly}>
              <InputLabel id="difficulty-label">Difficulty</InputLabel>
              <Select
                labelId="difficulty-label"
                label="Difficulty"
                value={form.difficulty}
                onChange={(e) => setForm((f) => ({ ...f, difficulty: e.target.value }))}
              >
                {(difficulties.length > 0
                  ? difficulties
                  : [
                      { code: 'Green', name: 'Green', description: '' },
                      { code: 'Yellow', name: 'Yellow', description: '' },
                      { code: 'Red', name: 'Red', description: '' },
                    ]
                ).map((d) => (
                  <MenuItem key={d.code} value={d.code}>
                    {d.name}
                  </MenuItem>
                ))}
              </Select>
              <FormHelperText>
                Green is patient. Yellow is reasonably demanding. Red is skeptical and presses for details.
              </FormHelperText>
            </FormControl>
            <TextField
              label="Duration (minutes)"
              type="number"
              fullWidth
              value={form.durationMinutes ?? ''}
              disabled={readOnly}
              helperText="Expected practice length. It does not end the session automatically."
              onChange={(e) =>
                setForm((f) => ({
                  ...f,
                  durationMinutes: e.target.value === '' ? null : Number(e.target.value),
                }))
              }
            />
            <FormControl fullWidth disabled={readOnly}>
              <InputLabel id="status-label">Status</InputLabel>
              <Select
                labelId="status-label"
                label="Status"
                value={form.status || 'Active'}
                onChange={(e) => setForm((f) => ({ ...f, status: e.target.value }))}
              >
                <MenuItem value="Active">Active</MenuItem>
                <MenuItem value="Inactive">Inactive</MenuItem>
              </Select>
              <FormHelperText>
                Active can be chosen for a new meeting. Inactive is hidden from those lists.
              </FormHelperText>
            </FormControl>
          </Stack>

          <Typography variant="subtitle1">
            {form.practiceType === 'Interview' ? 'Interviewer' : 'Customer persona'}
          </Typography>
          <Typography variant="body2" color="text.secondary">
            {form.practiceType === 'Interview'
              ? 'This is who the AI becomes. Choosing a persona master fills the interviewer fields. It does not change Role.'
              : 'This is who the AI becomes. Choosing a persona master fills the customer fields. It does not change Role.'}
          </Typography>
          {!readOnly && (
            <FormControl fullWidth>
              <InputLabel id="persona-master">Apply persona master</InputLabel>
              <Select
                labelId="persona-master"
                label="Apply persona master"
                value={form.personaId ?? ''}
                onChange={(e) => {
                  const id = e.target.value
                  const persona = personas.find((p) => p.id === id)
                  if (!persona) {
                    setForm((f) => ({ ...f, personaId: null }))
                    return
                  }
                  const gender = persona.gender || 'Neutral'
                  setForm((f) => ({
                    ...f,
                    personaId: persona.id,
                    personaName: persona.name,
                    personaRole: persona.title,
                    personaDescription: persona.description,
                    personaGender: gender,
                    voiceName: persona.voiceName || defaultVoiceForGender(gender),
                  }))
                }}
              >
                <MenuItem value="">Manual entry</MenuItem>
                {personas.map((p) => (
                  <MenuItem key={p.id} value={p.id}>
                    {p.name} — {p.title}
                  </MenuItem>
                ))}
              </Select>
            </FormControl>
          )}
          <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
            <TextField
              label="Persona name"
              required
              fullWidth
              value={form.personaName}
              disabled={readOnly}
              helperText="The customer’s name, shown during practice."
              onChange={(e) => setForm((f) => ({ ...f, personaName: e.target.value }))}
            />
            <TextField
              label="Persona role"
              required
              fullWidth
              value={form.personaRole}
              disabled={readOnly}
              helperText="The customer’s job, such as VP of Technology. The AI stays in this role."
              onChange={(e) => setForm((f) => ({ ...f, personaRole: e.target.value }))}
            />
          </Stack>
          <TextField
            label="Persona description"
            required
            fullWidth
            multiline
            minRows={2}
            value={form.personaDescription}
            disabled={readOnly}
            helperText="Personality and background. The AI uses this as the customer’s character."
            onChange={(e) => setForm((f) => ({ ...f, personaDescription: e.target.value }))}
          />
          <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
            <FormControl fullWidth required disabled={readOnly}>
              <InputLabel id="scenario-persona-gender">Customer gender</InputLabel>
              <Select
                labelId="scenario-persona-gender"
                label="Customer gender"
                value={form.personaGender || 'Neutral'}
                onChange={(e) => {
                  const gender = String(e.target.value)
                  setForm((f) => ({
                    ...f,
                    personaGender: gender,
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
              <FormHelperText>Chooses the default voice. You can still pick a different voice.</FormHelperText>
            </FormControl>
            <FormControl fullWidth required disabled={readOnly}>
              <InputLabel id="scenario-voice">Azure voice</InputLabel>
              <Select
                labelId="scenario-voice"
                label="Azure voice"
                value={form.voiceName || defaultVoiceForGender(form.personaGender || 'Neutral')}
                onChange={(e) => setForm((f) => ({ ...f, voiceName: String(e.target.value) }))}
              >
                {voices.map((v) => (
                  <MenuItem key={v.voiceName} value={v.voiceName}>
                    {v.label}
                  </MenuItem>
                ))}
              </Select>
              <FormHelperText>The voice the learner hears. This choice is used before the gender default.</FormHelperText>
            </FormControl>
          </Stack>
          {readOnly && (
            <Typography variant="body2" color="text.secondary">
              Voice: {voiceLabel(form.voiceName)}
            </Typography>
          )}

          <TextField
            label="System prompt"
            required
            fullWidth
            multiline
            minRows={4}
            value={form.systemPrompt}
            disabled={readOnly}
            onChange={(e) => setForm((f) => ({ ...f, systemPrompt: e.target.value }))}
            helperText={
              form.practiceType === 'Interview'
                ? 'Number each question (1., 2., ...). Optionally add a line "Expected: key points" under a question. The coach uses it privately to judge answers and never reads it aloud.'
                : 'Situation, objections, and what the customer already knows. This is added to the AI’s instructions.'
            }
          />

          <Box>
            <Stack direction="row" justifyContent="space-between" alignItems="center" sx={{ mb: 1 }}>
              <Box>
                <Typography variant="subtitle1">Golden Rules</Typography>
                <Typography variant="body2" color="text.secondary">
                  {form.practiceType === 'Interview'
                    ? 'Shown to the learner and used to score feedback. The interviewer is told not to explain these rules. A rubric replaces this list.'
                    : 'Shown to the learner and used to score feedback. The customer is told not to explain these rules. A rubric replaces this list.'}
                </Typography>
              </Box>
              {!readOnly && (
                <Button size="small" onClick={addRule}>
                  Add rule
                </Button>
              )}
            </Stack>
            {!readOnly && (
              <FormControl fullWidth sx={{ mb: 1.5 }}>
                <InputLabel id="rubric-master">Apply rubric master</InputLabel>
                <Select
                  labelId="rubric-master"
                  label="Apply rubric master"
                  value={form.rubricId ?? ''}
                  onChange={(e) => {
                    const id = e.target.value
                    const rubric = rubrics.find((r) => r.id === id)
                    if (!rubric) {
                      setForm((f) => ({ ...f, rubricId: null }))
                      return
                    }
                    setForm((f) => ({
                      ...f,
                      rubricId: rubric.id,
                      goldenRules: rubric.rules.length > 0 ? rubric.rules : [''],
                    }))
                  }}
                >
                  <MenuItem value="">Manual entry</MenuItem>
                  {rubrics.map((r) => (
                    <MenuItem key={r.id} value={r.id}>
                      {r.name}
                    </MenuItem>
                  ))}
                </Select>
              </FormControl>
            )}
            {readOnly ? (
              <Stack direction="row" spacing={1} useFlexGap flexWrap="wrap">
                {form.goldenRules.filter(Boolean).map((rule) => (
                  <Chip key={rule} label={rule} />
                ))}
              </Stack>
            ) : (
              <Stack spacing={1.5}>
                {form.goldenRules.map((rule, index) => (
                  <Stack key={index} direction="row" spacing={1}>
                    <TextField
                      fullWidth
                      size="small"
                      label={`Rule ${index + 1}`}
                      value={rule}
                      onChange={(e) => updateRule(index, e.target.value)}
                    />
                    <Button
                      color="error"
                      disabled={form.goldenRules.length <= 1}
                      onClick={() => removeRule(index)}
                    >
                      Remove
                    </Button>
                  </Stack>
                ))}
              </Stack>
            )}
          </Box>

          {!readOnly && (
            <Alert severity="info">
              Fill Role with the learner’s job and Persona role with the customer’s job. Use Active when the scenario should be available for new meetings.
            </Alert>
          )}

          {!readOnly && (
            <Stack direction="row" spacing={1.5} justifyContent="flex-end">
              <Button onClick={() => navigate('/admin/scenarios')} disabled={saving}>
                Cancel
              </Button>
              <Button variant="contained" onClick={() => void handleSave()} disabled={saving}>
                {saving ? 'Saving…' : mode === 'create' ? 'Create' : 'Save changes'}
              </Button>
            </Stack>
          )}
        </Stack>
      </Paper>
    </Box>
  )
}
