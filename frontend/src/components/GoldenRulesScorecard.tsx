import { Box, Chip, Paper, Stack, Typography } from '@mui/material'
import type { GoldenRuleResult } from '../types'

interface GoldenRulesScorecardProps {
  rules: GoldenRuleResult[]
  title?: string
}

export default function GoldenRulesScorecard({
  rules,
  title = 'Golden Rules scorecard',
}: GoldenRulesScorecardProps) {
  return (
    <Paper sx={{ p: 3 }}>
      <Typography variant="h5" gutterBottom>
        {title}
      </Typography>
      <Stack spacing={2}>
        {rules.map((rule) => (
          <Box
            key={rule.rule}
            sx={{
              p: 2,
              borderRadius: 2,
              backgroundColor: 'rgba(15,76,92,0.05)',
            }}
          >
            <Stack
              direction={{ xs: 'column', sm: 'row' }}
              justifyContent="space-between"
              spacing={1}
              mb={0.5}
            >
              <Typography fontWeight={700}>{rule.rule}</Typography>
              <Chip
                size="small"
                label={rule.result}
                color={
                  rule.result === 'Met'
                    ? 'success'
                    : rule.result === 'Partially Met'
                      ? 'warning'
                      : 'error'
                }
              />
            </Stack>
            <Typography color="text.secondary">{rule.comment}</Typography>
          </Box>
        ))}
      </Stack>
    </Paper>
  )
}
