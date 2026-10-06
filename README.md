# WAI Coach

AI-powered role-play coaching platform for professional communication practice. Employees rehearse realistic customer conversations with an AI persona, then receive structured feedback scored against Golden Rules.

WAI Coach supports **text chat**, **browser voice practice**, **Microsoft Teams meetings**, and **live two-way audio** inside Teams — all driven by the same scenario configuration (role, difficulty, persona, objective, and rubric).

---

## Features

### Learner experience

| Feature | Description |
| --- | --- |
| **Dashboard** | Session stats and progress overview |
| **Scenario selection** | Choose role, scenario, and difficulty (Green / Amber / Red) |
| **Text practice** | Chat with an AI customer persona; full transcript is stored |
| **Voice practice** | Browser microphone → Azure Speech STT → same conversation API → TTS playback |
| **Structured feedback** | Score, sentiment, strengths, improvements, and Golden Rules scorecard |
| **Teams meetings** | Join scheduled coaching sessions from Outlook / Teams calendar |
| **Join live** | WAI Coach joins the Teams meeting with live audio and speaks as the customer |

### Admin portal (`/admin`)

| Area | Capabilities |
| --- | --- |
| **Scenarios** | Create and manage practice scenarios with personas, rubrics, and Golden Rules |
| **Participants** | Manage learners and bulk import |
| **Enrollments** | Assign scenarios to participants |
| **Meetings** | Schedule Teams calendar meetings linked to a scenario |
| **Sessions & feedback** | Review practice history and evaluation results |
| **Reports & exports** | Usage summaries and CSV exports |
| **Masters** | Roles, personas, rubrics, difficulties |

### Optional integrations

- **Microsoft Graph** — calendar events, meeting join, calling callbacks
- **Azure Communication Services** — one-to-one coach calls (Call learner)
- **Teams Live Media Worker** — real-time PCM audio inside Teams meetings (Windows x64 VM)
- **RAG / knowledge bases** — optional company document retrieval for scenario-aware replies

---

## How it works

### Scenario-driven AI

Every practice session is tied to a **Scenario** that defines:

- **Role** — the employee role being coached (e.g. Project Manager)
- **Difficulty** — Green (supportive), Amber (demanding), or Red (skeptical)
- **Persona** — the fictional customer (name, role, personality)
- **Objective** — what the learner should achieve
- **Golden Rules** — criteria used in feedback evaluation
- **System prompt** — additional in-character guidance

The same scenario parameters power text chat, voice practice, and live Teams conversations.

### Practice flow (text or voice)

```
Select scenario → Start session → AI customer opening line
    → Learner responds → AI reply (in character)
    → End session → Feedback generated from transcript + Golden Rules
```

### Teams meeting + Join live flow

```
Admin schedules meeting (participant + scenario)
    → Calendar event created in Microsoft 365
    → Learner joins Teams meeting
    → Click "Join live"
    → API starts practice session using scenario parameters
    → Teams Live Media Worker joins meeting audio (when configured)
    → STT → Conversation AI → TTS loop
    → Meeting ends → Feedback saved
```

**Example scenario (seeded):** *Project Kickoff — First Impressions & Trust Building*  
Role: Project Manager · Difficulty: Green · Customer: John Smith, VP of Technology

---

## Solution structure

```
WAICoach/
├── backend/
│   ├── WaiCoach.sln
│   ├── WaiCoach.Api/                  # ASP.NET Core 8 REST API
│   ├── WaiCoach.TeamsLiveMediaWorker/ # Teams live audio worker (Windows x64)
│   ├── WaiCoach.Api.Tests/
│   ├── WaiCoach.TeamsLiveMediaWorker.Tests/
│   ├── TEAMS_CALENDAR_SETUP.md        # Graph calendar setup guide
│   └── TEAMS_LIVE_MEDIA_PHASE1.md     # Live media worker setup guide
├── frontend/                          # React 19 + Vite + MUI
│   └── src/
│       ├── pages/                     # Learner UI
│       ├── admin/                     # Admin portal
│       ├── api/                       # API client
│       └── components/
└── README.md
```

---

## Prerequisites

| Requirement | Version / notes |
| --- | --- |
| .NET SDK | 8.0+ |
| Node.js | 18+ |
| npm | Latest LTS recommended |
| SQL Server | LocalDB (default) or SQL Server / Express |
| LLM | OpenRouter API key **or** Azure OpenAI endpoint |
| Azure Speech | Required for voice and live audio (STT/TTS) |
| Microsoft Graph | Optional — for Teams calendar and calling |
| Windows x64 VM | Required only for Teams Live Media Worker |

---

## Configuration

**Never commit API keys, client secrets, or connection strings to source control.** Use [ASP.NET user secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets), environment variables, or a local gitignored file such as `appsettings.Development.local.json`.

### Database

Default connection string in `backend/WaiCoach.Api/appsettings.json`:

```
Server=(localdb)\mssqllocaldb;Database=WaiCoachDb;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True
```

Migrations apply automatically on API startup. To apply manually:

```powershell
cd backend\WaiCoach.Api
dotnet ef database update
```

**Seeded demo data:**

- User: Alex Morgan (`alex.morgan@example.com`) — Project Manager
- Scenario: Project Kickoff — First Impressions & Trust Building (Green)

### LLM (conversation + feedback)

Configure **either** OpenRouter **or** Azure OpenAI. The API uses whichever is configured via `LlmRequestFactory`.

**OpenRouter (user secrets):**

```powershell
cd backend\WaiCoach.Api
dotnet user-secrets set "OpenRouter:ApiKey" "YOUR_OPENROUTER_API_KEY"
```

**Azure OpenAI (user secrets):**

```powershell
dotnet user-secrets set "AzureOpenAI:ApiKey" "YOUR_AZURE_OPENAI_KEY"
dotnet user-secrets set "AzureOpenAI:Endpoint" "https://YOUR_RESOURCE.openai.azure.com/openai/v1"
dotnet user-secrets set "AzureOpenAI:Model" "YOUR_DEPLOYMENT_NAME"
```

### Azure Speech (voice + live audio)

```powershell
cd backend\WaiCoach.Api
dotnet user-secrets set "AzureSpeech:SubscriptionKey" "YOUR_AZURE_SPEECH_KEY"
dotnet user-secrets set "AzureSpeech:Region" "eastus"
```

Also configure the same keys on the **Teams Live Media Worker** when running live Teams audio.

### Microsoft Graph (Teams calendar & calling — optional)

See [backend/TEAMS_CALENDAR_SETUP.md](backend/TEAMS_CALENDAR_SETUP.md) and [backend/QUICK_REFERENCE.txt](backend/QUICK_REFERENCE.txt).

```powershell
dotnet user-secrets set "MicrosoftGraph:TenantId" "YOUR_TENANT_ID"
dotnet user-secrets set "MicrosoftGraph:ClientId" "YOUR_CLIENT_ID"
dotnet user-secrets set "MicrosoftGraph:ClientSecret" "YOUR_CLIENT_SECRET"
dotnet user-secrets set "MicrosoftGraph:Enabled" "true"
```

For calling callbacks during local development, expose the API with a tunnel (e.g. ngrok) and set `MicrosoftGraph:CallbackBaseUrl`.

### Teams Live Media Worker (optional)

See [backend/TEAMS_LIVE_MEDIA_PHASE1.md](backend/TEAMS_LIVE_MEDIA_PHASE1.md) for certificate, FQDN, port, and Windows x64 requirements.

Set on the API:

```json
"LiveMediaWorker": {
  "NotifyUrl": "http://YOUR_WORKER_HOST:5290"
}
```

### Frontend environment

Create or edit `frontend/.env.development`:

```env
VITE_API_BASE_URL=
```

Leave `VITE_API_BASE_URL` empty to use the Vite dev proxy to `http://localhost:5288`.

For Teams tab embedding, also configure:

```env
VITE_TEAMS_APP_ID=
VITE_TEAMS_BOT_ID=
VITE_TEAMS_TAB_ENTITY_ID=voicePractice
VITE_TEAMS_TAB_BASE_URL=https://your-public-dev-tunnel:5173
```

---

## Running locally

### 1. Start the database

```powershell
sqllocaldb start MSSQLLocalDB
```

If LocalDB is unavailable, use SQL Express and update `ConnectionStrings:DefaultConnection`.

### 2. Start the API

```powershell
cd backend\WaiCoach.Api
dotnet run --launch-profile http
```

| Service | URL |
| --- | --- |
| API | http://localhost:5288 |
| Swagger | http://localhost:5288/swagger |

### 3. Start the frontend

```powershell
cd frontend
npm install
npm run dev
```

| App | URL |
| --- | --- |
| Learner UI | http://localhost:5173 |
| Admin portal | http://localhost:5173/admin |

### 4. (Optional) Start the Teams Live Media Worker

Requires Windows x64, certificate, and network configuration. See [TEAMS_LIVE_MEDIA_PHASE1.md](backend/TEAMS_LIVE_MEDIA_PHASE1.md).

```powershell
cd backend\WaiCoach.TeamsLiveMediaWorker
dotnet run
```

Worker listens on port **5290** and waits for Join live notifications from the API.

---

## User flows

### Text practice

1. Open http://localhost:5173/scenarios
2. Select a scenario and click **Start Practice**
3. Chat with the AI customer on `/practice/{sessionId}`
4. Click **End Session** → view feedback at `/feedback/{sessionId}`

### Voice practice

1. From `/scenarios`, click **Start Voice Practice**
2. Allow microphone access (Chrome/Edge on `localhost`)
3. **Start Speaking** → speak → **Stop Speaking**
4. The app transcribes speech, sends it to the conversation API, and plays the AI reply
5. **End Session** to generate feedback

Voice states: `IDLE` → `LISTENING` → `PROCESSING` → `AI_THINKING` → `PLAYING`

### Teams meeting with Join live

1. Admin: `/admin/meetings` → schedule a meeting (participant + scenario)
2. Learner: join the Teams meeting from calendar
3. Open the meeting join page or admin/learner UI → click **Join live**
4. WAI Coach starts a session using the meeting's scenario and joins live audio (when the worker is configured)
5. Speak naturally; the AI customer responds in voice
6. End the meeting → feedback is generated from the stored transcript

---

## API overview

### Core practice

| Method | Route | Description |
| --- | --- | --- |
| GET | `/api/scenarios` | List available scenarios |
| POST | `/api/sessions` | Create practice session |
| GET | `/api/sessions/{id}` | Get session and transcript |
| POST | `/api/sessions/{id}/messages` | Send learner message, get AI reply |
| POST | `/api/sessions/{id}/complete` | End session and generate feedback |
| GET | `/api/sessions/{id}/feedback` | Get stored feedback |

### Voice

| Method | Route | Description |
| --- | --- | --- |
| POST | `/api/voice/speech-to-text` | Upload audio → transcript |
| POST | `/api/voice/text-to-speech` | Text → base64 audio |
| POST | `/api/voice/text-to-speech/raw` | Text → MPEG download |

### Meetings

| Method | Route | Description |
| --- | --- | --- |
| POST | `/api/meetings` | Schedule a Teams meeting |
| GET | `/api/meetings/{id}` | Get meeting details |
| POST | `/api/meetings/{id}/join-live` | Start session + join live Teams audio |
| POST | `/api/meetings/{id}/call-learner` | One-to-one ACS coach call |
| POST | `/api/meetings/{id}/connect-ai` | Add AI to meeting (speak-only) |
| POST | `/api/meetings/{id}/complete` | Mark meeting complete |

Admin routes are under `/api/admin/*`. Full details are available in Swagger.

---

## Architecture

```
┌─────────────┐     ┌──────────────────┐     ┌─────────────────────┐
│  React UI   │────▶│   WaiCoach.Api   │────▶│  SQL Server (EF)    │
│  (Vite)     │     │  ASP.NET Core 8  │     │  Scenarios, Sessions│
└─────────────┘     └────────┬─────────┘     └─────────────────────┘
                             │
              ┌──────────────┼──────────────┐
              ▼              ▼              ▼
     ┌────────────┐  ┌─────────────┐  ┌──────────────┐
     │ OpenRouter │  │ Azure Speech│  │ MS Graph /   │
     │ Azure OAI  │  │ STT + TTS   │  │ ACS Calling  │
     └────────────┘  └─────────────┘  └──────────────┘
                             │
                             ▼
                  ┌──────────────────────┐
                  │ TeamsLiveMediaWorker │
                  │ STT → API → TTS loop │
                  │ (Windows x64, Teams) │
                  └──────────────────────┘
```

**Key services:**

- `ConversationAiService` — in-character customer replies using scenario parameters
- `FeedbackAiService` — transcript evaluation against Golden Rules
- `PracticeSessionService` — session lifecycle, messages, and feedback
- `MeetingVoiceCallService` — Teams/ACS calling and Join live orchestration
- `LiveAudioPipeline` (worker) — real-time Teams PCM audio loop

The live worker does **not** implement a separate AI engine. It sends transcripts to the existing API conversation endpoints so text, voice, and live modes share the same logic.

---

## Running tests

```powershell
cd backend
dotnet test WaiCoach.sln
```

---

## Troubleshooting

| Issue | Fix |
| --- | --- |
| **LLM not configured** | Set `OpenRouter:ApiKey` or `AzureOpenAI:ApiKey` + `Endpoint` via user secrets |
| **Database errors** | Start LocalDB or SQL Express; verify `ConnectionStrings:DefaultConnection` |
| **CORS / network errors** | Keep frontend on port 5173; leave `VITE_API_BASE_URL` empty for the Vite proxy |
| **Azure Speech not configured** | Set `AzureSpeech:SubscriptionKey` and `Region`; restart the API |
| **Microphone blocked** | Use `http://localhost:5173` (not a LAN IP); reset browser microphone permission |
| **Join live fails (503)** | Check Teams Live Media Worker is running, ports are open, and certificate/FQDN match — see [TEAMS_LIVE_MEDIA_PHASE1.md](backend/TEAMS_LIVE_MEDIA_PHASE1.md) |
| **Calendar events not created** | Verify Graph credentials and admin consent — see [TEAMS_CALENDAR_SETUP.md](backend/TEAMS_CALENDAR_SETUP.md) |
| **Empty feedback / JSON errors** | Check API logs for LLM response errors |

---

## Related documentation

- [Teams calendar setup](backend/TEAMS_CALENDAR_SETUP.md)
- [Teams live media worker setup](backend/TEAMS_LIVE_MEDIA_PHASE1.md)
- [Azure AD quick reference](backend/QUICK_REFERENCE.txt)

---

## License

Internal / proprietary — contact the project maintainers for usage terms.
