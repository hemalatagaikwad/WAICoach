export interface Scenario {
  id: string
  role: string
  name: string
  objective: string
  difficulty: string
  personaName: string
  personaRole: string
  personaDescription: string
  personaGender?: string
  voiceName?: string | null
  customerVoiceName?: string
  goldenRules: string[]
}

export interface Message {
  id: string
  senderType: 'User' | 'AI' | string
  message: string
  createdAt: string
}

export interface Session {
  id: string
  userId: string
  scenarioId: string
  startedAt: string
  endedAt?: string | null
  status: string
  scenario?: Scenario
  messages: Message[]
}

export interface SendMessageResponse {
  userMessage: Message
  aiMessage: Message
}

export interface GoldenRuleResult {
  rule: string
  result: string
  comment: string
}

export interface QuestionReview {
  index: number
  question: string
  learnerAnswer: string
  verdict: string
  reason: string
  betterAnswer: string
}

export interface Feedback {
  id: string
  sessionId: string
  overallScore: number
  customerSentiment: string
  strengths: string[]
  improvements: string[]
  goldenRules: GoldenRuleResult[]
  /** Interview scenarios only. Missing or empty for role play. */
  questionReviews?: QuestionReview[]
  createdAt: string
}

export interface DashboardStats {
  userName: string
  totalSessions: number
  completedSessions: number
  averageScore: number | null
}

export interface MeetingSchedule {
  id: string
  title: string
  scheduledAt: string
  scenarioId: string
  scenarioName: string
  userId: string
  userName: string
  attendeeEmail?: string | null
  agenda?: string | null
  status: string
  sessionId?: string | null
  hasFeedback?: boolean
  calendarEventId?: string | null
  joinUrl?: string | null
  appJoinUrl?: string | null
  onlineMeetingId?: string | null
  acsCallConnectionId?: string | null
  twoWayPeerCall?: boolean
  /** NotJoined | SessionStarted | InMeeting | LiveAudio | OneToOneCall | Ended */
  joinState?: string
  hasTeamsMeeting?: boolean
  createdAt: string
}

export interface LiveWorkerStatus {
  attached: boolean
  established: boolean
  joining: boolean
  meetingId?: string | null
  lastMeetingId?: string | null
  lastCallState?: string | null
}

export interface JoinStatus {
  meeting: MeetingSchedule
  /** not-joined | starting-coach-session | connecting-live-audio | starting-one-to-one-call | live-audio-attached | in-meeting | one-to-one-call | ended */
  stage: string
  joinInProgress: boolean
  liveConfigured?: boolean | null
  liveWorker?: LiveWorkerStatus | null
}

export interface CurrentUser {
  id: string
  name: string
  email: string
  role: string
}

export type VoicePracticeState =
  | 'IDLE'
  | 'LISTENING'
  | 'PROCESSING'
  | 'AI_THINKING'
  | 'PLAYING'
  | 'ERROR'
  | 'ENDED'

export interface SpeechToTextResponse {
  text: string
}

export interface TextToSpeechResponse {
  contentType: string
  audioBase64: string
  byteLength: number
}
