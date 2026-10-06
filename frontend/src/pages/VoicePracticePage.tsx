import { useCallback, useEffect, useRef, useState } from 'react'
import { Alert, Box, Button, CircularProgress, Stack } from '@mui/material'
import { useLocation, useNavigate, useParams } from 'react-router-dom'
import { getApiErrorMessage } from '../api/client'
import {
  completeSession,
  getSession,
  sendMessage,
  speechToText,
  textToSpeech,
} from '../api/waiCoachApi'
import VoiceControls from '../components/voice/VoiceControls'
import VoiceSessionHeader from '../components/voice/VoiceSessionHeader'
import VoiceStatusBanner from '../components/voice/VoiceStatusBanner'
import VoiceTranscript from '../components/voice/VoiceTranscript'
import ChatInput from '../components/ChatInput'
import { useVoiceRecorder } from '../hooks/useVoiceRecorder'
import type { Message, Session, VoicePracticeState } from '../types'
import { feedbackPath, isTeamsPath } from '../utils/appRoutes'

function base64ToBlob(base64: string, contentType: string): Blob {
  const binary = atob(base64)
  const bytes = new Uint8Array(binary.length)
  for (let i = 0; i < binary.length; i += 1) {
    bytes[i] = binary.charCodeAt(i)
  }
  return new Blob([bytes], { type: contentType || 'audio/mpeg' })
}

export default function VoicePracticePage() {
  const { sessionId } = useParams<{ sessionId: string }>()
  const navigate = useNavigate()
  const location = useLocation()
  const inTeams = isTeamsPath(location.pathname)
  const { isMuted, startListening, stopListening, setMuted, cleanup } = useVoiceRecorder()

  const [session, setSession] = useState<Session | null>(null)
  const [messages, setMessages] = useState<Message[]>([])
  const [loading, setLoading] = useState(true)
  const [voiceState, setVoiceState] = useState<VoicePracticeState>('IDLE')
  const [error, setError] = useState<string | null>(null)
  const [lastRecognized, setLastRecognized] = useState<string | null>(null)
  const [needsManualPlay, setNeedsManualPlay] = useState(false)

  const audioRef = useRef<HTMLAudioElement | null>(null)
  const audioUrlRef = useRef<string | null>(null)

  const stopAudio = useCallback(() => {
    if (audioRef.current) {
      audioRef.current.pause()
      audioRef.current.onended = null
      audioRef.current.onerror = null
    }
    if (audioUrlRef.current) {
      URL.revokeObjectURL(audioUrlRef.current)
      audioUrlRef.current = null
    }
  }, [])

  useEffect(() => {
    let active = true

    async function load() {
      if (!sessionId) return
      try {
        const data = await getSession(sessionId)
        if (!active) return
        setSession(data)
        setMessages(data.messages)
        setVoiceState(data.status === 'Completed' ? 'ENDED' : 'IDLE')
      } catch (err) {
        if (active) {
          setError(getApiErrorMessage(err, 'Unable to load voice practice session.'))
          setVoiceState('ERROR')
        }
      } finally {
        if (active) setLoading(false)
      }
    }

    void load()
    return () => {
      active = false
      cleanup()
      stopAudio()
    }
  }, [sessionId, cleanup, stopAudio])

  /** Plays audio through a single reusable element so repeated turns don't leak URLs. */
  const playAudio = useCallback(
    async (audioBase64: string, contentType: string) => {
      stopAudio()

      const url = URL.createObjectURL(base64ToBlob(audioBase64, contentType))
      audioUrlRef.current = url

      const audio = audioRef.current ?? new Audio()
      audioRef.current = audio
      audio.src = url

      await new Promise<void>((resolve, reject) => {
        audio.onended = () => resolve()
        audio.onerror = () => reject(new Error('Unable to play the AI audio response.'))
        audio.play().then(
          () => undefined,
          (playError: unknown) => reject(playError),
        )
      })
    },
    [stopAudio],
  )

  async function handleStartSpeaking() {
    if (!sessionId) return
    setError(null)
    setLastRecognized(null)
    setNeedsManualPlay(false)
    stopAudio()

    try {
      setVoiceState('LISTENING')
      await startListening()
    } catch (err) {
      cleanup()
      setError(err instanceof Error ? err.message : 'Unable to start the microphone.')
      setVoiceState('ERROR')
    }
  }

  function resolveCustomerVoice(): string | undefined {
    return session?.scenario?.customerVoiceName || session?.scenario?.voiceName || undefined
  }

  async function handleStopSpeaking() {
    if (!sessionId) return

    let recognized = ''
    try {
      setVoiceState('PROCESSING')
      const audioBlob = await stopListening()

      recognized = (await speechToText(audioBlob, 'speech.wav')).trim()
      if (!recognized) {
        throw new Error("Sorry, I couldn't understand your speech. Please try again.")
      }
      setLastRecognized(recognized)
    } catch (err) {
      cleanup()
      setError(
        getApiErrorMessage(
          err,
          err instanceof Error ? err.message : 'Speech recognition failed. Please try again.',
        ),
      )
      setVoiceState('ERROR')
      return
    }

    let aiText = ''
    try {
      // Reuses the existing text conversation API, so history is stored and
      // replayed to the AI customer exactly like the text chat flow.
      setVoiceState('AI_THINKING')
      const conversation = await sendMessage(sessionId, recognized)
      setMessages((prev) => [...prev, conversation.userMessage, conversation.aiMessage])
      aiText = conversation.aiMessage.message
    } catch (err) {
      setError(getApiErrorMessage(err, 'AI response could not be generated. Please try again.'))
      setVoiceState('ERROR')
      return
    }

    try {
      setVoiceState('PLAYING')
      const tts = await textToSpeech(aiText, resolveCustomerVoice())
      await playAudio(tts.audioBase64, tts.contentType)
      setVoiceState('IDLE')
    } catch (err) {
      // The turn already succeeded and is stored; only playback failed.
      setNeedsManualPlay(true)
      setError(
        getApiErrorMessage(
          err,
          'The reply was saved but audio playback was blocked. Tap Play response to hear it.',
        ),
      )
      setVoiceState('IDLE')
    }
  }

  async function handleSendText(text: string) {
    if (!sessionId) return
    setError(null)
    setVoiceState('AI_THINKING')
    try {
      const conversation = await sendMessage(sessionId, text)
      setMessages((prev) => [...prev, conversation.userMessage, conversation.aiMessage])
      const tts = await textToSpeech(conversation.aiMessage.message, resolveCustomerVoice())
      setVoiceState('PLAYING')
      await playAudio(tts.audioBase64, tts.contentType)
      setVoiceState('IDLE')
    } catch (err) {
      setError(getApiErrorMessage(err, 'Failed to send message.'))
      setVoiceState('ERROR')
      throw err
    }
  }

  async function handleManualPlay() {
    const lastAi = [...messages].reverse().find((m) => m.senderType === 'AI')
    if (!lastAi) return

    setError(null)
    try {
      setVoiceState('PLAYING')
      const tts = await textToSpeech(lastAi.message, resolveCustomerVoice())
      await playAudio(tts.audioBase64, tts.contentType)
      setNeedsManualPlay(false)
      setVoiceState('IDLE')
    } catch (err) {
      setError(getApiErrorMessage(err, 'Audio playback failed.'))
      setVoiceState('IDLE')
    }
  }

  async function handleEndSession() {
    if (!sessionId) return
    cleanup()
    stopAudio()
    setError(null)

    try {
      setVoiceState('AI_THINKING')
      await completeSession(sessionId)
      setVoiceState('ENDED')
      navigate(feedbackPath(sessionId, inTeams))
    } catch (err) {
      setError(getApiErrorMessage(err, 'Unable to end session and generate feedback.'))
      setVoiceState('ERROR')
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
      <VoiceSessionHeader scenario={session.scenario} status={session.status} />

      <VoiceStatusBanner state={voiceState} error={error} />

      {lastRecognized && voiceState !== 'LISTENING' && (
        <Alert severity="info">You said: {lastRecognized}</Alert>
      )}

      <VoiceTranscript messages={messages} personaName={session.scenario?.personaName} />

      <ChatInput
        sending={voiceState === 'AI_THINKING'}
        ending={voiceState === 'ENDED'}
        disabled={voiceState === 'LISTENING' || voiceState === 'PROCESSING' || voiceState === 'PLAYING'}
        onSend={handleSendText}
        onEndSession={handleEndSession}
      />

      <VoiceControls
        state={voiceState}
        isMuted={isMuted}
        onStartSpeaking={() => void handleStartSpeaking()}
        onStopSpeaking={() => void handleStopSpeaking()}
        onToggleMute={() => setMuted(!isMuted)}
        onEndSession={() => void handleEndSession()}
      />

      {needsManualPlay && (
        <Box>
          <Button variant="outlined" onClick={() => void handleManualPlay()}>
            Play response
          </Button>
        </Box>
      )}
    </Stack>
  )
}
