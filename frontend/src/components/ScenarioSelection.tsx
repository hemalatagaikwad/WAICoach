import { useEffect, useState } from 'react'
import { Alert, Box, CircularProgress, Stack, Typography } from '@mui/material'
import { useNavigate } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { createSession, getScenarios } from '../api/waiCoachApi'
import type { Scenario } from '../types'
import ScenarioCard from './ScenarioCard'

type StartMode = 'text' | 'voice' | null

interface ScenarioSelectionProps {
  title?: string
  description?: string
  voiceOnly?: boolean
  getTextPath?: (sessionId: string) => string
  getVoicePath?: (sessionId: string) => string
}

export default function ScenarioSelection({
  title = 'Scenario Selection',
  description = 'Choose a role, scenario, and difficulty, then start text or voice practice.',
  voiceOnly = false,
  getTextPath,
  getVoicePath,
}: ScenarioSelectionProps) {
  const navigate = useNavigate()
  const [scenarios, setScenarios] = useState<Scenario[]>([])
  const [selected, setSelected] = useState<Scenario | null>(null)
  const [loading, setLoading] = useState(true)
  const [startingMode, setStartingMode] = useState<StartMode>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      try {
        const data = await getScenarios()
        if (!active) return
        setScenarios(data)
        setSelected(data[0] ?? null)
      } catch (err) {
        if (active) setError(getApiErrorMessage(err, 'Unable to load scenarios.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [])

  async function handleStart(mode: 'text' | 'voice') {
    if (!selected) return
    setStartingMode(mode)
    setError(null)
    try {
      const session = await createSession(selected.id)
      if (mode === 'voice') {
        navigate(getVoicePath ? getVoicePath(session.id) : `/voice-practice/${session.id}`)
        return
      }
      navigate(getTextPath ? getTextPath(session.id) : `/practice/${session.id}`)
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to start practice session.'))
      setStartingMode(null)
    }
  }

  if (loading) {
    return (
      <Box display="flex" justifyContent="center" py={6}>
        <CircularProgress />
      </Box>
    )
  }

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="h3" gutterBottom>
          {title}
        </Typography>
        <Typography color="text.secondary">{description}</Typography>
      </Box>

      {error && <Alert severity="error">{error}</Alert>}

      {scenarios.length === 0 && !error && (
        <Alert severity="info">No scenarios are available yet.</Alert>
      )}

      <Stack spacing={2}>
        {scenarios.map((scenario) => (
          <ScenarioCard
            key={scenario.id}
            scenario={scenario}
            selected={selected?.id === scenario.id}
            onSelect={setSelected}
            actionLabel={
              selected?.id === scenario.id
                ? voiceOnly
                  ? 'Start Voice Practice'
                  : 'Start Practice'
                : undefined
            }
            onAction={
              selected?.id === scenario.id
                ? () => void handleStart(voiceOnly ? 'voice' : 'text')
                : undefined
            }
            actionDisabled={startingMode !== null}
            actionLoading={
              startingMode === (voiceOnly ? 'voice' : 'text') && selected?.id === scenario.id
            }
            secondaryActionLabel={
              !voiceOnly && selected?.id === scenario.id ? 'Start Voice Practice' : undefined
            }
            onSecondaryAction={
              !voiceOnly && selected?.id === scenario.id
                ? () => void handleStart('voice')
                : undefined
            }
            secondaryActionLoading={startingMode === 'voice' && selected?.id === scenario.id}
          />
        ))}
      </Stack>
    </Stack>
  )
}
