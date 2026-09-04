import { useState, type FormEvent } from 'react'
import { Box, Button, CircularProgress, Stack, TextField } from '@mui/material'

interface ChatInputProps {
  disabled?: boolean
  sending?: boolean
  ending?: boolean
  onSend: (message: string) => Promise<void> | void
  onEndSession: () => Promise<void> | void
}

export default function ChatInput({
  disabled = false,
  sending = false,
  ending = false,
  onSend,
  onEndSession,
}: ChatInputProps) {
  const [input, setInput] = useState('')
  const busy = disabled || sending || ending

  async function handleSubmit(event: FormEvent) {
    event.preventDefault()
    const text = input.trim()
    if (!text || busy) return
    try {
      await onSend(text)
      setInput('')
    } catch {
      // Parent surfaces the error; keep the draft text for retry.
    }
  }

  return (
    <Box component="form" onSubmit={(e) => void handleSubmit(e)}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1.5}>
        <TextField
          fullWidth
          placeholder="Type your response..."
          value={input}
          onChange={(e) => setInput(e.target.value)}
          disabled={busy}
          multiline
          maxRows={4}
        />
        <Button
          type="submit"
          variant="contained"
          disabled={!input.trim() || busy}
          sx={{ minWidth: 110 }}
        >
          {sending ? <CircularProgress size={18} color="inherit" /> : 'Send'}
        </Button>
        <Button
          type="button"
          variant="outlined"
          color="secondary"
          disabled={busy}
          onClick={() => void onEndSession()}
          startIcon={ending ? <CircularProgress size={16} color="inherit" /> : undefined}
          sx={{ minWidth: 140 }}
        >
          {ending ? 'Ending...' : 'End Session'}
        </Button>
      </Stack>
    </Box>
  )
}
