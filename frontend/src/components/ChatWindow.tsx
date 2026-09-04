import { useEffect, useRef } from 'react'
import { CircularProgress, Paper, Stack, Typography } from '@mui/material'
import type { Message } from '../types'
import ChatMessage from './ChatMessage'

interface ChatWindowProps {
  messages: Message[]
  personaName?: string
  isAiTyping?: boolean
}

export default function ChatWindow({
  messages,
  personaName = 'Customer',
  isAiTyping = false,
}: ChatWindowProps) {
  const bottomRef = useRef<HTMLDivElement | null>(null)

  useEffect(() => {
    bottomRef.current?.scrollIntoView({ behavior: 'smooth' })
  }, [messages, isAiTyping])

  return (
    <Paper
      sx={{
        flex: 1,
        p: 2,
        overflowY: 'auto',
        minHeight: { xs: 280, md: 380 },
        display: 'flex',
        flexDirection: 'column',
        gap: 1.5,
      }}
    >
      {messages.map((message) => (
        <ChatMessage key={message.id} message={message} personaName={personaName} />
      ))}

      {isAiTyping && (
        <Stack direction="row" spacing={1} alignItems="center" sx={{ px: 1 }}>
          <CircularProgress size={16} />
          <Typography variant="body2" color="text.secondary">
            {personaName} is typing...
          </Typography>
        </Stack>
      )}

      <div ref={bottomRef} />
    </Paper>
  )
}
