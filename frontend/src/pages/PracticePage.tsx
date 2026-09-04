import { useEffect, useState } from 'react'
import { Alert, Box, CircularProgress, Stack } from '@mui/material'
import { useLocation, useNavigate, useParams } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import { completeMeeting, completeSession, getSession, sendMessage } from '../api/waiCoachApi'
import { feedbackPath, isTeamsPath } from '../utils/appRoutes'
import type { Message, Session } from '../types'
import ChatInput from '../components/ChatInput'
import ChatWindow from '../components/ChatWindow'
import SessionHeader from '../components/SessionHeader'

export default function PracticePage() {
  const { sessionId, meetingId } = useParams<{ sessionId: string; meetingId?: string }>()
  const navigate = useNavigate()
  const location = useLocation()
  const inTeams = isTeamsPath(location.pathname)
  const [session, setSession] = useState<Session | null>(null)
  const [messages, setMessages] = useState<Message[]>([])
  const [loading, setLoading] = useState(true)
  const [sending, setSending] = useState(false)
  const [ending, setEnding] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let active = true

    async function load() {
      if (!sessionId) return
      try {
        const data = await getSession(sessionId)
        if (!active) return
        setSession(data)
        setMessages(data.messages)
      } catch (err) {
        if (active) setError(getApiErrorMessage(err, 'Unable to load practice session.'))
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
    }
  }, [sessionId])

  async function handleSend(text: string) {
    if (!sessionId || sending) return
    setSending(true)
    setError(null)
    try {
      const response = await sendMessage(sessionId, text)
      if (!response?.userMessage || !response?.aiMessage) {
        throw new Error('The API did not return an AI reply.')
      }
      setMessages((prev) => [...prev, response.userMessage, response.aiMessage])
    } catch (err) {
      setError(getApiErrorMessage(err, 'Failed to send message.'))
      throw err
    } finally {
      setSending(false)
    }
  }

  async function handleEndSession() {
    if (!sessionId || ending) return
    setEnding(true)
    setError(null)
    try {
      if (meetingId) {
        await completeMeeting(meetingId)
      } else {
        await completeSession(sessionId)
      }
      navigate(feedbackPath(sessionId, inTeams))
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to end session and generate feedback.'))
      setEnding(false)
    }
  }

  if (loading) {
    return (
      <Box display="flex" justifyContent="center" py={6}>
        <CircularProgress />
      </Box>
    )
  }

  if (!session) {
    return <Alert severity="error">{error ?? 'Session not found.'}</Alert>
  }

  return (
    <Stack spacing={2} sx={{ minHeight: { md: 'calc(100vh - 160px)' } }}>
      <SessionHeader scenario={session.scenario} status={session.status} />
      {inTeams ? (
        <Alert severity="info">
          Type in the box on this page, then click End session. That saves feedback on this
          scheduled meeting. Do not use a different Teams chat — that creates a separate session.
        </Alert>
      ) : null}
      {error && <Alert severity="error">{error}</Alert>}
      <ChatWindow
        messages={messages}
        personaName={session.scenario?.personaName}
        isAiTyping={sending}
      />
      <ChatInput
        sending={sending}
        ending={ending}
        onSend={handleSend}
        onEndSession={handleEndSession}
      />
    </Stack>
  )
}
