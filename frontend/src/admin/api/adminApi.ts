import { apiClient } from '../../api/client'
import type {
  AdminDashboardSummary,
  AdminReportSummary,
  AdminScenario,
  AdminSessionListItem,
  Enrollment,
  PagedResult,
  ParticipantListItem,
  UpsertParticipantRequest,
  UpsertScenarioRequest,
  ScenarioGoldenRules,
  RoleMaster,
  UpsertRoleRequest,
  PersonaMaster,
  UpsertPersonaRequest,
  RubricMaster,
  UpsertRubricRequest,
  DifficultyMaster,
  CustomerVoiceCatalog,
  MeetingSchedule,
  ScheduleMeetingRequest,
} from '../types'

export async function getAdminDashboardSummary(params?: {
  role?: string
  scenarioId?: string
  from?: string
  to?: string
}): Promise<AdminDashboardSummary> {
  const { data } = await apiClient.get<AdminDashboardSummary>('/api/admin/dashboard/summary', {
    params,
  })
  return data
}

export async function getAdminParticipants(params?: {
  search?: string
  role?: string
  team?: string
  status?: string
  from?: string
  to?: string
  page?: number
  pageSize?: number
}): Promise<PagedResult<ParticipantListItem>> {
  const { data } = await apiClient.get<PagedResult<ParticipantListItem>>(
    '/api/admin/participants',
    { params },
  )
  return data
}

export async function getAdminParticipant(id: string): Promise<ParticipantListItem> {
  const { data } = await apiClient.get<ParticipantListItem>(`/api/admin/participants/${id}`)
  return data
}

export async function createAdminParticipant(
  body: UpsertParticipantRequest,
): Promise<ParticipantListItem> {
  const { data } = await apiClient.post<ParticipantListItem>('/api/admin/participants', body)
  return data
}

export async function updateAdminParticipant(
  id: string,
  body: UpsertParticipantRequest,
): Promise<ParticipantListItem> {
  const { data } = await apiClient.put<ParticipantListItem>(`/api/admin/participants/${id}`, body)
  return data
}

export async function getAdminScenarios(params?: {
  role?: string
  difficulty?: string
  keyword?: string
  status?: string
}): Promise<AdminScenario[]> {
  const { data } = await apiClient.get<AdminScenario[]>('/api/admin/scenarios', { params })
  return data
}

export async function getAdminScenario(id: string): Promise<AdminScenario> {
  const { data } = await apiClient.get<AdminScenario>(`/api/admin/scenarios/${id}`)
  return data
}

export async function createAdminScenario(body: UpsertScenarioRequest): Promise<AdminScenario> {
  const { data } = await apiClient.post<AdminScenario>('/api/admin/scenarios', body)
  return data
}

export async function updateAdminScenario(
  id: string,
  body: UpsertScenarioRequest,
): Promise<AdminScenario> {
  const { data } = await apiClient.put<AdminScenario>(`/api/admin/scenarios/${id}`, body)
  return data
}

export async function deleteAdminScenario(id: string): Promise<void> {
  await apiClient.delete(`/api/admin/scenarios/${id}`)
}

export async function getScenarioGoldenRules(scenarioId: string): Promise<ScenarioGoldenRules> {
  const { data } = await apiClient.get<ScenarioGoldenRules>(
    `/api/admin/scenarios/${scenarioId}/golden-rules`,
  )
  return data
}

export async function updateScenarioGoldenRules(
  scenarioId: string,
  goldenRules: string[],
): Promise<ScenarioGoldenRules> {
  const { data } = await apiClient.put<ScenarioGoldenRules>(
    `/api/admin/scenarios/${scenarioId}/golden-rules`,
    { goldenRules },
  )
  return data
}

export async function getAdminSessions(params?: {
  participantId?: string
  role?: string
  scenarioId?: string
  status?: string
  from?: string
  to?: string
  sort?: string
  page?: number
  pageSize?: number
}): Promise<PagedResult<AdminSessionListItem>> {
  const { data } = await apiClient.get<PagedResult<AdminSessionListItem>>('/api/admin/sessions', {
    params,
  })
  return data
}

export async function getAdminReportSummary(params?: {
  role?: string
  scenarioId?: string
  from?: string
  to?: string
}): Promise<AdminReportSummary> {
  const { data } = await apiClient.get<AdminReportSummary>('/api/admin/reports/summary', {
    params,
  })
  return data
}

async function downloadExport(path: string, params: Record<string, string | undefined>, fileName: string) {
  const response = await apiClient.get(path, {
    params,
    responseType: 'blob',
  })
  const blob = new Blob([response.data], { type: 'text/csv' })
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = fileName
  document.body.appendChild(link)
  link.click()
  link.remove()
  URL.revokeObjectURL(url)
}

export async function exportSessionsCsv(params?: {
  role?: string
  scenarioId?: string
  from?: string
  to?: string
}): Promise<void> {
  await downloadExport('/api/admin/exports/sessions', { ...params, format: 'csv' }, 'sessions-export.csv')
}

export async function exportParticipantsCsv(params?: {
  role?: string
  from?: string
  to?: string
}): Promise<void> {
  await downloadExport(
    '/api/admin/exports/participants',
    { ...params, format: 'csv' },
    'participants-export.csv',
  )
}

export async function exportScenarioUsageCsv(params?: {
  from?: string
  to?: string
}): Promise<void> {
  await downloadExport(
    '/api/admin/exports/scenario-usage',
    { ...params, format: 'csv' },
    'scenario-usage-export.csv',
  )
}

export async function getAdminEnrollments(params?: {
  participantId?: string
  scenarioId?: string
  status?: string
  page?: number
  pageSize?: number
}): Promise<PagedResult<Enrollment>> {
  const { data } = await apiClient.get<PagedResult<Enrollment>>('/api/admin/enrollments', {
    params,
  })
  return data
}

export async function createAdminEnrollment(body: {
  participantId: string
  scenarioId: string
}): Promise<Enrollment> {
  const { data } = await apiClient.post<Enrollment>('/api/admin/enrollments', body)
  return data
}

export async function updateAdminEnrollment(
  id: string,
  status: string,
): Promise<Enrollment> {
  const { data } = await apiClient.put<Enrollment>(`/api/admin/enrollments/${id}`, { status })
  return data
}

export async function deleteAdminEnrollment(id: string): Promise<void> {
  await apiClient.delete(`/api/admin/enrollments/${id}`)
}

export async function deleteAdminParticipant(id: string): Promise<{ softDeleted?: boolean; message?: string } | void> {
  const { data, status } = await apiClient.delete<{ softDeleted?: boolean; message?: string }>(
    `/api/admin/participants/${id}`,
  )
  if (status === 204) return
  return data
}

export async function getAdminRoles(params?: { activeOnly?: boolean }): Promise<RoleMaster[]> {
  const { data } = await apiClient.get<RoleMaster[]>('/api/admin/roles', { params })
  return data
}

export async function getMeetingSchedules(): Promise<MeetingSchedule[]> {
  const { data } = await apiClient.get<MeetingSchedule[]>('/api/meetings')
  return data
}

export async function createMeetingSchedule(body: ScheduleMeetingRequest): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>('/api/meetings', body)
  return data
}

export async function getMeetingSchedule(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.get<MeetingSchedule>(`/api/meetings/${id}`)
  return data
}

export async function updateMeetingSchedule(
  id: string,
  scheduledAt: string,
): Promise<MeetingSchedule> {
  const { data } = await apiClient.put<MeetingSchedule>(`/api/meetings/${id}`, { scheduledAt })
  return data
}

export async function startMeetingSchedule(id: string): Promise<MeetingSchedule> {
  const { data } = await apiClient.post<MeetingSchedule>(`/api/meetings/${id}/start`)
  return data
}

export async function completeMeetingSchedule(id: string): Promise<MeetingSchedule> {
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

export async function createAdminRole(body: UpsertRoleRequest): Promise<RoleMaster> {
  const { data } = await apiClient.post<RoleMaster>('/api/admin/roles', body)
  return data
}

export async function updateAdminRole(id: string, body: UpsertRoleRequest): Promise<RoleMaster> {
  const { data } = await apiClient.put<RoleMaster>(`/api/admin/roles/${id}`, body)
  return data
}

export async function deleteAdminRole(id: string): Promise<{ softDeleted?: boolean; message?: string } | void> {
  const { data, status } = await apiClient.delete<{ softDeleted?: boolean; message?: string }>(
    `/api/admin/roles/${id}`,
  )
  if (status === 204) return
  return data
}

export async function getAdminPersonas(params?: {
  roleId?: string
  activeOnly?: boolean
  search?: string
}): Promise<PersonaMaster[]> {
  const { data } = await apiClient.get<PersonaMaster[]>('/api/admin/personas', { params })
  return data
}

export async function createAdminPersona(body: UpsertPersonaRequest): Promise<PersonaMaster> {
  const { data } = await apiClient.post<PersonaMaster>('/api/admin/personas', body)
  return data
}

export async function updateAdminPersona(
  id: string,
  body: UpsertPersonaRequest,
): Promise<PersonaMaster> {
  const { data } = await apiClient.put<PersonaMaster>(`/api/admin/personas/${id}`, body)
  return data
}

export async function deleteAdminPersona(id: string): Promise<{ softDeleted?: boolean; message?: string } | void> {
  const { data, status } = await apiClient.delete<{ softDeleted?: boolean; message?: string }>(
    `/api/admin/personas/${id}`,
  )
  if (status === 204) return
  return data
}

export async function getAdminRubrics(params?: {
  roleId?: string
  activeOnly?: boolean
  search?: string
}): Promise<RubricMaster[]> {
  const { data } = await apiClient.get<RubricMaster[]>('/api/admin/rubrics', { params })
  return data
}

export async function createAdminRubric(body: UpsertRubricRequest): Promise<RubricMaster> {
  const { data } = await apiClient.post<RubricMaster>('/api/admin/rubrics', body)
  return data
}

export async function updateAdminRubric(id: string, body: UpsertRubricRequest): Promise<RubricMaster> {
  const { data } = await apiClient.put<RubricMaster>(`/api/admin/rubrics/${id}`, body)
  return data
}

export async function deleteAdminRubric(id: string): Promise<{ softDeleted?: boolean; message?: string } | void> {
  const { data, status } = await apiClient.delete<{ softDeleted?: boolean; message?: string }>(
    `/api/admin/rubrics/${id}`,
  )
  if (status === 204) return
  return data
}

export async function getAdminDifficulties(): Promise<DifficultyMaster[]> {
  const { data } = await apiClient.get<DifficultyMaster[]>('/api/admin/difficulties')
  return data
}

export async function getAdminVoiceCatalog(): Promise<CustomerVoiceCatalog> {
  const { data } = await apiClient.get<CustomerVoiceCatalog>('/api/admin/voices')
  return data
}
