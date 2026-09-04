import {
  Box,
  Button,
  Chip,
  List,
  ListItem,
  ListItemText,
  Paper,
  Stack,
  Typography,
} from '@mui/material'
import type { Scenario } from '../types'

interface ScenarioCardProps {
  scenario: Scenario
  selected?: boolean
  onSelect?: (scenario: Scenario) => void
  actionLabel?: string
  onAction?: () => void
  actionDisabled?: boolean
  actionLoading?: boolean
  secondaryActionLabel?: string
  onSecondaryAction?: () => void
  secondaryActionLoading?: boolean
}

export default function ScenarioCard({
  scenario,
  selected = false,
  onSelect,
  actionLabel,
  onAction,
  actionDisabled,
  actionLoading,
  secondaryActionLabel,
  onSecondaryAction,
  secondaryActionLoading,
}: ScenarioCardProps) {
  return (
    <Paper
      onClick={onSelect ? () => onSelect(scenario) : undefined}
      sx={{
        p: 3,
        cursor: onSelect ? 'pointer' : 'default',
        outline: selected ? '2px solid' : '1px solid',
        outlineColor: selected ? 'primary.main' : 'transparent',
        transition: 'outline-color 0.15s ease',
      }}
    >
      <Stack spacing={2}>
        <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap>
          <Chip label={`Role: ${scenario.role}`} color="primary" size="small" />
          <Chip label={`Difficulty: ${scenario.difficulty}`} color="success" size="small" />
        </Stack>

        <Typography variant="h4">{scenario.name}</Typography>
        <Typography color="text.secondary">{scenario.objective}</Typography>

        <Box>
          <Typography variant="subtitle1" fontWeight={700}>
            Customer persona
          </Typography>
          <Typography>
            {scenario.personaName} — {scenario.personaRole}
          </Typography>
          <Typography color="text.secondary">{scenario.personaDescription}</Typography>
        </Box>

        <Box>
          <Typography variant="subtitle1" fontWeight={700}>
            Golden Rules
          </Typography>
          <List dense>
            {scenario.goldenRules.map((rule) => (
              <ListItem key={rule} sx={{ py: 0.25, px: 0 }}>
                <ListItemText primary={rule} />
              </ListItem>
            ))}
          </List>
        </Box>

        {(actionLabel || secondaryActionLabel) && (
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
            {actionLabel && onAction && (
              <Button
                variant="contained"
                size="large"
                disabled={actionDisabled || actionLoading || secondaryActionLoading}
                onClick={(e) => {
                  e.stopPropagation()
                  onAction()
                }}
              >
                {actionLoading ? 'Starting...' : actionLabel}
              </Button>
            )}
            {secondaryActionLabel && onSecondaryAction && (
              <Button
                variant="outlined"
                size="large"
                disabled={actionDisabled || actionLoading || secondaryActionLoading}
                onClick={(e) => {
                  e.stopPropagation()
                  onSecondaryAction()
                }}
              >
                {secondaryActionLoading ? 'Starting...' : secondaryActionLabel}
              </Button>
            )}
          </Stack>
        )}
      </Stack>
    </Paper>
  )
}
