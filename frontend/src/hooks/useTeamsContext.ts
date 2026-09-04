import { useEffect, useState } from 'react'

/**
 * Initializes the Teams JS SDK when this page is hosted as a Teams tab.
 * getUserMedia works more reliably after initialize() + manifest devicePermissions.
 */
export function useTeamsContext(): {
  inTeams: boolean
  ready: boolean
  subPageId: string | null
} {
  const [inTeams, setInTeams] = useState(false)
  const [ready, setReady] = useState(false)
  const [subPageId, setSubPageId] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false

    async function init() {
      try {
        const { app } = await import('@microsoft/teams-js')
        await app.initialize()
        app.notifySuccess()
        const context = await app.getContext()
        const meetingId = context.page?.subPageId?.trim() || null
        if (!cancelled) {
          setInTeams(true)
          setSubPageId(meetingId)
          setReady(true)
        }
      } catch {
        if (!cancelled) {
          setInTeams(false)
          setSubPageId(null)
          setReady(true)
        }
      }
    }

    void init()
    return () => {
      cancelled = true
    }
  }, [])

  return { inTeams, ready, subPageId }
}
