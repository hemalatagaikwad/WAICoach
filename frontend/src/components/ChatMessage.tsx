import { Box, Typography } from '@mui/material'
import type { Message } from '../types'

interface ChatMessageProps {
  message: Message
  personaName?: string
}

export default function ChatMessage({ message, personaName = 'Customer' }: ChatMessageProps) {
  const isUser = message.senderType === 'User'

  return (
    <Box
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
        {isUser ? 'You' : personaName}
      </Typography>
      <Typography sx={{ whiteSpace: 'pre-wrap' }}>{message.message}</Typography>
    </Box>
  )
}
