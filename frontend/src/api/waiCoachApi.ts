import { apiClient } from './client'
import { getCurrentUserId } from '../currentUser'
import type {
  CurrentUser,
  DashboardStats,
  Feedback,
  MeetingSchedule,
  Scenario,
  SendMessageResponse,
  Session,
  SpeechToTextResponse,
  TextToSpeechResponse,
} from '../types'

/** All AI / speech traffic goes through these backend endpoints — never call Azure/Claude from React. */

export async function getDashboardStats(): Promise<DashboardStats> {
  const { data } = await apiClient.get<DashboardStats>('/api/dashboard/stats')
  return data
}

export async function getCurrentUser(): Promise<CurrentUser> {
  const { data } = await apiClient.get<CurrentUser>('/api/users/me')
  return data
}

export async function getUsers(): Promise<CurrentUser[]> {
  const { data } = await apiClient.get<CurrentUser[]>('/api/users')
  return data
}

export async function getMyMeetings(): Promise<MeetingSchedule[]> {
  const { data } = await apiClient.get<MeetingSchedule[]>('/api/users/me/meetings')
  return data
}

export async function getMeeting(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.get<MeetingSchedule>(`/api/meetings/${id}`)
  return data
}

export async function joinMeeting(id: string, userId?: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>(`/api/meetings/${id}/join`, null, {
    params: userId ? { userId } : undefined,
  })
  return data
}

export async function completeMeeting(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>(`/api/meetings/${id}/complete`)
  return data
}

export async function connectMeetingAi(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>(`/api/meetings/${id}/connect-ai`)
  return data
}

export async function callMeetingLearner(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>(`/api/meetings/${id}/call-learner`)
  return data
}

export async function joinMeetingLive(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>(`/api/meetings/${id}/join-live`)
  return data
}

export interface LiveVideoStatus {
  learnerCameraOn: boolean
  videoFramesReceived: number
  coachPortraitStyle: string
  coachSpeaking: boolean
  coachVideoSending: boolean
}

export async function getMeetingLiveVideo(id: string): Promise<LiveVideoStatus> {
  const { data } = await apiClient.get<LiveVideoStatus>(`/api/meetings/${id}/live-video`)
  return data
}

export async function getScenarios(): Promise<Scenario[]> {
  const { data } = await apiClient.get<Scenario[]>('/api/scenarios')
  return data
}

export async function createSession(scenarioId: string): Promise<Session> {
  const { data } = await apiClient.post<Session>('/api/sessions', {
    scenarioId,
    userId: getCurrentUserId(),
  })
  return data
}

export async function getSession(sessionId: string): Promise<Session> {
  const { data } = await apiClient.get<Session>(`/api/sessions/${sessionId}`)
  return data
}

export async function sendMessage(
  sessionId: string,
  message: string,
): Promise<SendMessageResponse> {
  const { data } = await apiClient.post<SendMessageResponse>(
    `/api/sessions/${sessionId}/messages`,
    { message },
  )
  return data
}

export async function completeSession(sessionId: string): Promise<Feedback> {
  const { data } = await apiClient.post<Feedback>(`/api/sessions/${sessionId}/complete`)
  return data
}

export async function getFeedback(sessionId: string): Promise<Feedback> {
  const { data } = await apiClient.get<Feedback>(`/api/sessions/${sessionId}/feedback`)
  return data
}

export async function speechToText(audioBlob: Blob, fileName = 'speech.wav'): Promise<string> {
  const form = new FormData()
  form.append('audio', audioBlob, fileName)

  // Do not set Content-Type manually — the browser must include the multipart boundary.
  const { data } = await apiClient.post<SpeechToTextResponse>('/api/voice/speech-to-text', form)

  return data.text
}

export async function textToSpeech(text: string, voiceName?: string): Promise<TextToSpeechResponse> {
  const { data } = await apiClient.post<TextToSpeechResponse>('/api/voice/text-to-speech', {
    text,
    voiceName: voiceName || undefined,
  })
  return data
}
