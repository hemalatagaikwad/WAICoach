import ScenarioSelection from '../components/ScenarioSelection'

export default function TeamsChatLandingPage() {
  return (
    <ScenarioSelection
      title="Chat with AI"
      description="Choose a scenario, then type with the AI coach. Use Voice practice only if you want the microphone."
      getTextPath={(sessionId) => `/teams/chat/${sessionId}`}
      getVoicePath={(sessionId) => `/teams/voice/${sessionId}`}
    />
  )
}
