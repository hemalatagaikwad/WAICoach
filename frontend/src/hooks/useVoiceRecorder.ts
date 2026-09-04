import { useCallback, useRef, useState } from 'react'
import { blobToWav } from '../utils/wavEncoder'

interface UseVoiceRecorderResult {
  isRecording: boolean
  isMuted: boolean
  startListening: () => Promise<void>
  stopListening: () => Promise<Blob>
  setMuted: (muted: boolean) => void
  cleanup: () => void
}

function pickMimeType(): string | undefined {
  const candidates = [
    'audio/webm;codecs=opus',
    'audio/webm',
    'audio/mp4',
    'audio/ogg',
  ]

  for (const type of candidates) {
    if (typeof MediaRecorder !== 'undefined' && MediaRecorder.isTypeSupported(type)) {
      return type
    }
  }

  return undefined
}

export function useVoiceRecorder(): UseVoiceRecorderResult {
  const [isRecording, setIsRecording] = useState(false)
  const [isMuted, setIsMuted] = useState(false)

  const mediaStreamRef = useRef<MediaStream | null>(null)
  const mediaRecorderRef = useRef<MediaRecorder | null>(null)
  const chunksRef = useRef<BlobPart[]>([])
  const stopResolverRef = useRef<((blob: Blob) => void) | null>(null)

  const releaseStream = useCallback(() => {
    mediaStreamRef.current?.getTracks().forEach((track) => track.stop())
    mediaStreamRef.current = null
  }, [])

  const cleanup = useCallback(() => {
    const recorder = mediaRecorderRef.current
    if (recorder && recorder.state !== 'inactive') {
      // Detach handlers so a discarded recording never resolves a pending turn.
      recorder.ondataavailable = null
      recorder.onstop = null
      recorder.stop()
    }
    mediaRecorderRef.current = null
    stopResolverRef.current = null
    chunksRef.current = []
    releaseStream()
    setIsRecording(false)
  }, [releaseStream])

  const startListening = useCallback(async () => {
    if (!navigator.mediaDevices?.getUserMedia) {
      throw new Error('No microphone available in this browser. Use Chrome or Edge over http://localhost.')
    }

    if (mediaRecorderRef.current && mediaRecorderRef.current.state === 'recording') {
      return
    }

    if (typeof MediaRecorder === 'undefined') {
      throw new Error('Audio recording is not supported in this browser.')
    }

    let stream: MediaStream
    try {
      stream = await navigator.mediaDevices.getUserMedia({
        audio: {
          channelCount: 1,
          echoCancellation: true,
          noiseSuppression: true,
        },
      })
    } catch (err) {
      const name = err instanceof DOMException ? err.name : ''
      if (name === 'NotAllowedError' || name === 'PermissionDeniedError' || name === 'SecurityError') {
        throw new Error(
          'Microphone permission is required. Allow the mic for this tab (in Teams: App permissions → Media).',
        )
      }
      if (name === 'NotFoundError' || name === 'DevicesNotFoundError') {
        throw new Error('No microphone available. Please connect a microphone and try again.')
      }
      throw new Error('Unable to access the microphone. Please try again.')
    }

    mediaStreamRef.current = stream
    chunksRef.current = []
    setIsMuted(false)

    const mimeType = pickMimeType()
    const recorder = mimeType
      ? new MediaRecorder(stream, { mimeType })
      : new MediaRecorder(stream)

    mediaRecorderRef.current = recorder

    recorder.ondataavailable = (event) => {
      if (event.data.size > 0) {
        chunksRef.current.push(event.data)
      }
    }

    recorder.onstop = () => {
      const rawBlob = new Blob(chunksRef.current, {
        type: recorder.mimeType || 'audio/webm',
      })
      chunksRef.current = []

      const resolve = stopResolverRef.current
      stopResolverRef.current = null

      // Release the mic only after the final chunk has been flushed.
      releaseStream()
      mediaRecorderRef.current = null

      void (async () => {
        try {
          // Azure STT is fed 16 kHz mono PCM; browsers record Opus/WebM.
          const wav = await blobToWav(rawBlob, 16000)
          resolve?.(wav)
        } catch {
          resolve?.(rawBlob)
        }
      })()
    }

    recorder.start(250)
    setIsRecording(true)
  }, [releaseStream])

  const stopListening = useCallback(async () => {
    const recorder = mediaRecorderRef.current
    if (!recorder || recorder.state === 'inactive') {
      throw new Error('Microphone is not recording. Tap Start Speaking first.')
    }

    const blobPromise = new Promise<Blob>((resolve) => {
      stopResolverRef.current = resolve
    })

    recorder.requestData()
    recorder.stop()
    setIsRecording(false)

    const blob = await blobPromise
    if (blob.size < 1024) {
      throw new Error("Sorry, I couldn't capture any speech. Please speak a little longer and try again.")
    }

    return blob
  }, [])

  const setMuted = useCallback((muted: boolean) => {
    setIsMuted(muted)
    mediaStreamRef.current?.getAudioTracks().forEach((track) => {
      track.enabled = !muted
    })
  }, [])

  return {
    isRecording,
    isMuted,
    startListening,
    stopListening,
    setMuted,
    cleanup,
  }
}
