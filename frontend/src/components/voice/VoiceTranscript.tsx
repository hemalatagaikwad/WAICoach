import { useEffect, useRef } from 'react'
import { Box, Paper, Typography } from '@mui/material'
import type { Message } from '../../types'

interface VoiceTranscriptProps {
  messages: Message[]
  personaName?: string
}

export default function VoiceTranscript({
  messages,
  personaName = 'Customer',
}: VoiceTranscriptProps) {
  const bottomRef = useRef<HTMLDivElement | null>(null)

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' })
  }, [messages])

  return (
    <Paper
      sx={{
        p: 2,
        minHeight: 280,
        maxHeight: { xs: 360, md: 440 },
        overflowY: 'auto',
        display: 'flex',
        flexDirection: 'column',
        gap: 1.5,
      }}
    >
      {messages.length === 0 && (
        <Typography color="text.secondary">Conversation will appear here.</Typography>
      )}

      {messages.map((message) => {
        const isUser = message.senderType === 'User'
        return (
          <Box
            key={message.id}
            sx={{
              alignSelf: isUser ? 'flex-end' : 'flex-start',
              maxWidth: { xs: '92%', sm: '80%' },
              px: 2,
              py: 1.25,
              borderRadius: 2,
              backgroundColor: isUser ? 'primary.main' : 'rgba(15,76,92,0.08)',
              color: isUser ? 'primary.contrastText' : 'text.primary',
            }}
          >
            <Typography variant="caption" sx={{ opacity: 0.85, display: 'block', mb: 0.25 }}>
              {isUser ? 'You' : `AI · ${personaName}`}
            </Typography>
            <Typography sx={{ whiteSpace: 'pre-wrap' }}>{message.message}</Typography>
          </Box>
        )
      })}
      <div ref={bottomRef} />
    </Paper>
  )
}
