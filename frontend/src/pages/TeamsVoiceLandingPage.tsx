import ScenarioSelection from '../components/ScenarioSelection'

export default function TeamsVoiceLandingPage() {
  return (
    <ScenarioSelection
      voiceOnly
      title="Voice practice"
      description="Choose a scenario, then speak with the AI coach. Replies are stored on the same session as text chat."
      getVoicePath={(sessionId) => `/teams/voice/${sessionId}`}
    />
  )
}
