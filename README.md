# WAI Coach — Basic POC

AI-powered role-play coaching POC. An employee practices a fictional customer conversation with Claude acting as the customer persona, then receives structured feedback.

## Scope

Included:
- Dashboard
- Scenario selection (Project Manager / Project Kickoff / Green)
- Chat-based AI customer conversation
- Voice practice (Azure Speech STT/TTS) on a separate screen, reusing the same conversation API
- Session transcript storage
- Claude-powered feedback (score, sentiment, strengths, improvements, Golden Rules)

Not included (by design):
- Teams / Graph / Bot
- Notifications, gamification, leaderboards
- HRMS / manager dashboard / multi-role auth

## Solution structure

```
WAICoach/
  backend/
    WaiCoach.sln
    WaiCoach.Api/
      Controllers/
      Data/
      DTOs/
      Entities/
      Options/
      Services/
  frontend/
    src/
      api/
      components/
      pages/
      types/
  README.md
```

## Prerequisites

- .NET 8 SDK
- Node.js 18+ and npm
- SQL Server LocalDB (or SQL Server)
- OpenRouter API key
- Azure AI Speech resource (for STT/TTS test endpoints)

## 1. Configure the OpenRouter API key

Never put the key in React/frontend code. Configure it only on the backend.

### Option A — User secrets (recommended for local POC)

```powershell
cd backend\WaiCoach.Api
dotnet user-secrets set "OpenRouter:ApiKey" "YOUR_OPENROUTER_API_KEY"
```

### Option B — Environment variable

```powershell
$env:OpenRouter__ApiKey = "YOUR_OPENROUTER_API_KEY"
```

Optional settings in `appsettings.json`:

```json
"OpenRouter": {
  "ApiKey": "",
  "Model": "openrouter/free",
  "MaxTokens": 1024,
  "BaseUrl": "https://openrouter.ai/api/v1"
}
```

## 1b. Configure Azure Speech (backend only)

Never put Azure Speech keys in React. Use user secrets / environment variables.

**NuGet package:**

```powershell
dotnet add package Microsoft.CognitiveServices.Speech
```

(Already referenced in `WaiCoach.Api.csproj`.)

**User secrets:**

```powershell
cd backend\WaiCoach.Api
dotnet user-secrets set "AzureSpeech:SubscriptionKey" "YOUR_AZURE_SPEECH_KEY"
dotnet user-secrets set "AzureSpeech:Region" "eastus"
```

**Environment variables:**

```powershell
$env:AzureSpeech__SubscriptionKey = "YOUR_AZURE_SPEECH_KEY"
$env:AzureSpeech__Region = "eastus"
```

**appsettings placeholders:**

```json
"AzureSpeech": {
  "SubscriptionKey": "",
  "Region": "eastus",
  "Language": "en-US",
  "VoiceName": "en-US-JennyNeural"
}
```

**Test endpoints (Swagger / Postman):**

| Method | Route | Body |
|--------|-------|------|
| POST | `/api/voice/speech-to-text` | `multipart/form-data` field `audio` (prefer WAV PCM 16-bit 16 kHz mono) |
| POST | `/api/voice/text-to-speech` | `{ "text": "Hello from WAI Coach" }` → JSON with `audioBase64` |
| POST | `/api/voice/text-to-speech/raw` | same JSON → downloads `audio/mpeg` |

## 2. Create / update the database

Connection string (default LocalDB):

```
Server=(localdb)\mssqllocaldb;Database=WaiCoachDb;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True
```

Update `backend/WaiCoach.Api/appsettings.json` if you use a different SQL Server instance.

Migrations apply automatically on API startup (`Database.Migrate()`).

To apply manually:

```powershell
cd backend\WaiCoach.Api
dotnet ef database update
```

Seeded data:
- Demo user: Alex Morgan (`alex.morgan@example.com`)
- Scenario: Project Kickoff — First Impressions & Trust Building (Green)

## 3. Run the backend

```powershell
# Terminal 1 — ensure SQL is available first (LocalDB example)
sqllocaldb start MSSQLLocalDB

# If LocalDB fails on your machine, start SQL Express (Admin PowerShell) and update ConnectionStrings:DefaultConnection to:
# Server=.\\SQLEXPRESS;Database=WaiCoachDb;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True

cd D:\WAICoach\backend\WaiCoach.Api
dotnet user-secrets set "OpenRouter:ApiKey" "YOUR_OPENROUTER_API_KEY"
dotnet run --launch-profile http
```

API: `http://localhost:5288`  
Swagger: `http://localhost:5288/swagger`

### API endpoints

| Method | Route | Description |
|--------|-------|-------------|
| GET | `/api/dashboard/stats` | Basic session statistics |
| GET | `/api/scenarios` | List scenarios |
| POST | `/api/sessions` | Create practice session |
| GET | `/api/sessions/{id}` | Get session + transcript |
| POST | `/api/sessions/{id}/messages` | Send user message, get AI reply |
| POST | `/api/sessions/{id}/complete` | End session + generate feedback |
| GET | `/api/sessions/{id}/feedback` | Get stored feedback |

## 4. Run the frontend

```powershell
# Terminal 2
cd D:\WAICoach\frontend
npm install
npm run dev
```

App: `http://localhost:5173`

Frontend env (`frontend/.env` / `.env.development`):

```
VITE_API_BASE_URL=
```

Empty `VITE_API_BASE_URL` uses the Vite `/api` proxy to `http://localhost:5288` (recommended).  
CORS is also enabled on the API for `http://localhost:5173` if you set an absolute API URL instead.

## 5. Manual integration test procedure (STEP 4)

1. Confirm API is up: open `http://localhost:5288/swagger`.
2. Confirm UI is up: open `http://localhost:5173/dashboard`.
3. **GET scenarios** — go to `/scenarios` and confirm Project Kickoff (Green) loads.
4. **Create session** — click **Start Practice**. You should land on `/practice/{sessionId}` with an opening AI customer message from John Smith.
5. **Send employee message** — type a kickoff reply and click **Send** (button disabled while waiting).
6. **Receive AI customer response** — loading indicator shows, then the AI reply appears in chat.
7. **Store both messages** — refresh the practice page; both User and AI messages remain (loaded via `GET /api/sessions/{id}`).
8. **End session** — click **End Session**.
9. **Generate feedback** — API runs Claude evaluation and stores Feedback.
10. **Retrieve + display feedback** — UI navigates to `/feedback/{sessionId}` and shows score, sentiment, strengths, improvements, Golden Rules scorecard.

Optional API-only checks (PowerShell):

```powershell
# 1) Scenarios
Invoke-RestMethod http://localhost:5288/api/scenarios

# 2) Create session (replace scenario id from step 1)
$session = Invoke-RestMethod -Method Post -Uri http://localhost:5288/api/sessions -ContentType 'application/json' -Body '{"scenarioId":"22222222-2222-2222-2222-222222222222"}'
$session.id

# 3-5) Send message + AI reply + persistence
$msg = Invoke-RestMethod -Method Post -Uri "http://localhost:5288/api/sessions/$($session.id)/messages" -ContentType 'application/json' -Body '{"message":"Thanks for joining. What mattered most in your last vendor engagement?"}'
$msg

# 6-8) Complete + feedback
$feedback = Invoke-RestMethod -Method Post -Uri "http://localhost:5288/api/sessions/$($session.id)/complete"
$stored = Invoke-RestMethod "http://localhost:5288/api/sessions/$($session.id)/feedback"
$stored
```

## 6. Manual voice test procedure

Requires `AzureSpeech:SubscriptionKey` and `AzureSpeech:Region` (section 1b). Use Chrome or Edge on
`http://localhost:5173` — browsers only grant microphone access on `localhost` or HTTPS.

1. Go to `/scenarios` and click **Start Voice Practice**. You land on `/voice-practice/{sessionId}`
   with the opening AI customer message in the transcript and status `IDLE`.
2. Click **Start Speaking** and allow the microphone prompt. Status becomes `LISTENING`.
3. Speak one or two sentences, then click **Stop Speaking**.
4. Status `PROCESSING` — the recording is converted to 16 kHz mono PCM WAV in the browser and sent to
   `POST /api/voice/speech-to-text`. The recognized text appears as "You said: ...".
5. Status `AI_THINKING` — the text goes to the existing `POST /api/sessions/{id}/messages`, so the
   customer reply and full history are stored exactly like the text chat.
6. Status `PLAYING` — the reply is synthesized via `POST /api/voice/text-to-speech` and plays
   automatically. If the browser blocks autoplay, a **Play response** button appears.
7. Status returns to `IDLE`. Repeat steps 2–6; the AI remembers earlier turns.
8. Click **End Session** to generate feedback and navigate to `/feedback/{sessionId}`.

Voice states: `IDLE`, `LISTENING`, `PROCESSING`, `AI_THINKING`, `PLAYING`, `ERROR`, `ENDED`.

## Architecture notes

- `IConversationAiService` handles in-character customer replies.
- `IFeedbackAiService` evaluates the full transcript with a separate prompt and returns structured JSON.
- Claude is called only from the ASP.NET backend via HTTPS.
- Controllers stay thin; EF Core persists users, scenarios, sessions, messages, and feedback.

## Troubleshooting

- **API key missing**: set `OpenRouter:ApiKey` via user secrets.
- **Database errors**: start LocalDB (`sqllocaldb start MSSQLLocalDB`) or SQL Express, then verify `ConnectionStrings:DefaultConnection`.
- **CORS / network errors**: keep frontend on port `5173`; leave `VITE_API_BASE_URL` empty to use the Vite proxy, or point it at `http://localhost:5288`.
- **Empty feedback JSON parse errors**: check backend logs for OpenRouter response content.
- **Voice: "Azure Speech is not configured"**: set `AzureSpeech:SubscriptionKey` / `AzureSpeech:Region` and restart the API.
- **Voice: microphone blocked**: use `http://localhost:5173` (not a LAN IP) and reset the site's microphone permission.
- **Voice: no speech recognized**: speak for at least a second; very short clips are rejected before upload.
- **Voice: audio does not autoplay**: click **Play response**; Chrome requires prior interaction with the page.
