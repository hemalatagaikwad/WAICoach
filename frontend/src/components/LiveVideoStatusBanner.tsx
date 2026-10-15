import { useEffect, useState } from 'react'
import { Alert } from '@mui/material'
import { getApiErrorMessage } from '../api/client'
import { getMeetingLiveVideo, type LiveVideoStatus } from '../api/waiCoachApi'

export function LiveVideoStatusBanner({ meetingId }: { meetingId: string | null }) {
  const [status, setStatus] = useState<LiveVideoStatus | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!meetingId) {
      setStatus(null)
      setError(null)
      return
    }

    let stop = false
    const tick = async () => {
      try {
        const next = await getMeetingLiveVideo(meetingId)
        if (stop) return
        setStatus(next)
        setError(null)
      } catch (err) {
        if (stop) return
        setError(getApiErrorMessage(err, 'Live video status is not available yet.'))
      }
    }

    void tick()
    const handle = window.setInterval(() => void tick(), 3000)
    return () => {
      stop = true
      window.clearInterval(handle)
    }
  }, [meetingId])

  if (!meetingId) return null
  if (error && !status) {
    return <Alert severity="warning">{error}</Alert>
  }
  if (!status) return null

  const camera = status.learnerCameraOn ? 'On' : 'Off'
  const coach = status.coachVideoSending
    ? `${status.coachPortraitStyle} portrait${status.coachSpeaking ? ', mouth moving' : ''}`
    : 'waiting for Teams video'

  return (
    <Alert severity="info">
      Learner camera: {camera}
      {status.videoFramesReceived > 0 ? ` (${status.videoFramesReceived} frames)` : ''}. Coach video: {coach}.
    </Alert>
  )
}
