export interface PagedResult<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
}

export interface RoleProgress {
  role: string
  participants: number
  completedSessions: number
  averageScore: number | null
}

export interface RecentSession {
  sessionId: string
  participantName: string
  role: string
  scenarioName: string
  startedAt: string
  status: string
  overallScore: number | null
}

export interface TrendPoint {
  date: string
  averageScore: number | null
  completedSessions: number
  totalSessions: number
}

export interface AdminDashboardSummary {
  totalParticipants: number
  activeParticipants: number
  sessionsCompleted: number
  averageScore: number | null
  completionRate: number
  roleProgress: RoleProgress[]
  recentSessions: RecentSession[]
  scoreTrend: TrendPoint[]
}

export interface ParticipantListItem {
  id: string
  name: string
  email: string
  role: string
  team: string
  enrollmentStatus: string
  sessionsCompleted: number
  averageScore: number | null
  lastSessionAt: string | null
  status: string
}

export interface UpsertParticipantRequest {
  name: string
  email: string
  role: string
  team?: string
  status?: string
}

export interface AdminScenario {
  id: string
  role: string
  name: string
  objective: string
  difficulty: string
  personaName: string
  personaRole: string
  personaDescription: string
  systemPrompt: string
  goldenRules: string[]
  durationMinutes: number | null
  status: string
  communicationStyle: string
  personaGender: string
  voiceName?: string | null
  personaId?: string | null
  rubricId?: string | null
}

export interface UpsertScenarioRequest {
  role: string
  name: string
  objective: string
  difficulty: string
  personaName: string
  personaRole: string
  personaDescription: string
  systemPrompt: string
  goldenRules: string[]
  durationMinutes?: number | null
  status?: string
  communicationStyle?: string
  personaGender?: string
  voiceName?: string | null
  personaId?: string | null
  rubricId?: string | null
}

export interface ScenarioGoldenRules {
  scenarioId: string
  role: string
  scenarioName: string
  goldenRules: string[]
}

export interface RoleMaster {
  id: string
  name: string
  description: string
  isActive: boolean
}

export interface UpsertRoleRequest {
  name: string
  description?: string
  isActive?: boolean
}

export interface CustomerGenderOption {
  code: string
  label: string
  defaultVoiceName: string
}

export interface CustomerVoiceOption {
  voiceName: string
  label: string
  gender: string
}

export interface CustomerVoiceCatalog {
  genders: CustomerGenderOption[]
  voices: CustomerVoiceOption[]
}

export interface PersonaMaster {
  id: string
  name: string
  title: string
  description: string
  communicationStyle: string
  gender: string
  voiceName?: string | null
  roleId: string | null
  roleName?: string | null
  isActive: boolean
}

export interface UpsertPersonaRequest {
  name: string
  title: string
  description: string
  communicationStyle?: string
  gender?: string
  voiceName?: string | null
  roleId?: string | null
  isActive?: boolean
}

export interface RubricMaster {
  id: string
  name: string
  description: string
  rules: string[]
  roleId: string | null
  roleName?: string | null
  isActive: boolean
}

export interface UpsertRubricRequest {
  name: string
  description?: string
  rules: string[]
  roleId?: string | null
  isActive?: boolean
}

export interface DifficultyMaster {
  code: string
  name: string
  description: string
}

export interface AdminSessionListItem {
  sessionId: string
  participantId: string
  participantName: string
  role: string
  scenarioId: string
  scenarioName: string
  startedAt: string
  endedAt: string | null
  durationMinutes: number | null
  status: string
  overallScore: number | null
  customerSentiment: string | null
}

export interface AdminReportSummary {
  scoreTrend: TrendPoint[]
  completionTrend: TrendPoint[]
  scenarioUsage: {
    scenarioId: string
    scenarioName: string
    sessionCount: number
    completedCount: number
    averageScore: number | null
  }[]
  rolePerformance: RoleProgress[]
}

export interface Enrollment {
  id: string
  participantId: string
  participantName: string
  scenarioId: string
  scenarioName: string
  status: string
  enrolledAt: string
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
  hasTeamsMeeting?: boolean
  createdAt: string
}

export interface ScheduleMeetingRequest {
  title: string
  scheduledAt: string
  scenarioId: string
  userId: string
  attendeeEmail?: string | null
  agenda?: string | null
}
