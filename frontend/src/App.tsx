import { CssBaseline, ThemeProvider } from '@mui/material'
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import Layout from './components/Layout'
import TeamsLayout from './components/TeamsLayout'
import TeamsVoiceLandingPage from './pages/TeamsVoiceLandingPage'
import TeamsChatLandingPage from './pages/TeamsChatLandingPage'
import DashboardPage from './pages/DashboardPage'
import ScenarioSelectionPage from './pages/ScenarioSelectionPage'
import PracticePage from './pages/PracticePage'
import VoicePracticePage from './pages/VoicePracticePage'
import FeedbackPage from './pages/FeedbackPage'
import LearnerMeetingsPage from './pages/LearnerMeetingsPage'
import JoinMeetingPage from './pages/JoinMeetingPage'
import theme from './theme'
import AdminGuard from './admin/AdminGuard'
import AdminLayout from './admin/AdminLayout'
import AdminDashboardPage from './admin/pages/AdminDashboardPage'
import ParticipantsPage from './admin/pages/ParticipantsPage'
import ScenariosPage from './admin/pages/ScenariosPage'
import ScenarioFormPage from './admin/pages/ScenarioFormPage'
import SessionsPage from './admin/pages/SessionsPage'
import MeetingsPage from './admin/pages/MeetingsPage'
import AdminFeedbackDetailPage from './admin/pages/AdminFeedbackDetailPage'
import AdminFeedbackListPage from './admin/pages/AdminFeedbackListPage'
import ReportsPage from './admin/pages/ReportsPage'
import RolesPage from './admin/pages/RolesPage'
import PersonasPage from './admin/pages/PersonasPage'
import RubricsPage from './admin/pages/RubricsPage'
import DifficultiesPage from './admin/pages/DifficultiesPage'
import EnrollmentsPage from './admin/pages/EnrollmentsPage'

export default function App() {
  return (
    <ThemeProvider theme={theme}>
      <CssBaseline />
      <BrowserRouter>
        <Routes>
          <Route element={<Layout />}>
            <Route path="/" element={<Navigate to="/dashboard" replace />} />
            <Route path="/dashboard" element={<DashboardPage />} />
            <Route path="/scenarios" element={<ScenarioSelectionPage />} />
            <Route path="/practice/:sessionId" element={<PracticePage />} />
            <Route path="/voice-practice/:sessionId" element={<VoicePracticePage />} />
            <Route path="/feedback/:sessionId" element={<FeedbackPage />} />
            <Route path="/meetings" element={<LearnerMeetingsPage />} />
            <Route path="/join/:meetingId" element={<JoinMeetingPage />} />
            <Route path="/join/:meetingId/chat/:sessionId" element={<PracticePage />} />
          </Route>

          <Route path="/teams" element={<TeamsLayout />}>
            <Route index element={<Navigate to="/teams/chat" replace />} />
            <Route path="join/:meetingId" element={<JoinMeetingPage />} />
            <Route path="join/:meetingId/chat/:sessionId" element={<PracticePage />} />
            <Route path="practice/:sessionId" element={<PracticePage />} />
            <Route path="chat" element={<TeamsChatLandingPage />} />
            <Route path="chat/:sessionId" element={<PracticePage />} />
            <Route path="voice" element={<TeamsVoiceLandingPage />} />
            <Route path="voice/:sessionId" element={<VoicePracticePage />} />
            <Route path="feedback/:sessionId" element={<FeedbackPage />} />
          </Route>

          <Route path="/admin" element={<AdminGuard />}>
            <Route element={<AdminLayout />}>
              <Route index element={<AdminDashboardPage />} />
              <Route path="roles" element={<RolesPage />} />
              <Route path="personas" element={<PersonasPage />} />
              <Route path="scenarios" element={<ScenariosPage />} />
              <Route path="scenarios/new" element={<ScenarioFormPage mode="create" />} />
              <Route path="scenarios/:id/edit" element={<ScenarioFormPage mode="edit" />} />
              <Route path="scenarios/:id" element={<ScenarioFormPage mode="view" />} />
              <Route path="rubrics" element={<RubricsPage />} />
              <Route path="golden-rules" element={<Navigate to="/admin/rubrics" replace />} />
              <Route path="difficulties" element={<DifficultiesPage />} />
              <Route path="participants" element={<ParticipantsPage />} />
              <Route path="enrollments" element={<EnrollmentsPage />} />
              <Route path="sessions" element={<SessionsPage />} />
              <Route path="meetings" element={<MeetingsPage />} />
              <Route path="feedback" element={<AdminFeedbackListPage />} />
              <Route path="feedback/:sessionId" element={<AdminFeedbackDetailPage />} />
              <Route path="reports" element={<ReportsPage />} />
            </Route>
          </Route>

          <Route path="*" element={<Navigate to="/dashboard" replace />} />
        </Routes>
      </BrowserRouter>
    </ThemeProvider>
  )
}
