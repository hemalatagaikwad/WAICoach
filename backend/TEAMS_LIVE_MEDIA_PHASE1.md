# Teams Live Media — Phase 1

Production-ready **real-time Teams audio** (no video, avatar, Voice Live, or RAG).

## Implementation assessment (before Phase 1 work)

| Area | Status | Notes |
| --- | --- | --- |
| TeamsLiveMediaWorker host | Already implemented | ASP.NET worker on port 5290, `/internal/join/{id}`, `/health` |
| TeamsCallService join | Partially implemented | Graph Communications join existed; no notification processing, no disconnect, no cert diagnostics |
| IAudioSocket | Partially implemented | Receive/send PCM existed but ran work on the media callback thread |
| StreamingSpeechSession | Partially implemented | Final transcripts only; limited error/silence handling |
| SpeechToTextService | Already implemented | Local/batch STT for test turns |
| ConversationAiService | Already implemented | Worker calls existing API `POST /api/sessions/{id}/messages?skipTeamsSpeak=true` |
| PracticeSessionService | Already implemented | Unchanged |
| Azure OpenAI | Already implemented | Via API `ConversationAiService` / `LlmRequestFactory` |
| Azure Speech TTS | Partially implemented | Full-buffer `SpeakTextAsync`; live path now streams PCM chunks |
| Join live / calendar meeting | Already implemented | API `POST /api/meetings/{id}/join-live` notifies the worker |
| EnableLiveTeamsMedia | Partially implemented | Default `false` in appsettings; now also `EnableLiveTeamsMedia=true` env alias |
| Microsoft.Graph.Communications.Calls.Media | Already referenced | `1.2.0.10563` plus `Microsoft.Skype.Bots.Media` `1.27.0.2-alpha` |
| Audio socket config | Already implemented | `AudioFormat.Pcm16K`, `StreamDirection.Sendrecv` |
| Certificate | Partially implemented | Thumbprint was configured; store inspection + docs added |
| DI / configuration | Partially implemented | Worker now re-applies env vars after local JSON so flags/secrets can override files |

**Why `EnableLiveTeamsMedia` defaults to false:** Graph **application-hosted** media (`Microsoft.Skype.Bots.Media`) loads native Windows x64 libraries and needs a machine certificate, public FQDN, reachable `NotificationUrl`, and open media ports. Initializing that stack on a laptop without those pieces throws. The worker still runs local STT → AI → TTS tests when live media is off. Existing API **1:1 Call learner** and **Add AI** (service-hosted Graph/ACS) are a different path and were not replaced.

## Required to run TeamsLiveMediaWorker

Inspected from this repo (not assumed):

### Windows x64

`WaiCoach.TeamsLiveMediaWorker.csproj` sets `<PlatformTarget>x64</PlatformTarget>`. `Microsoft.Skype.Bots.Media` is a Windows native media platform. Live RTP will not start on Linux/macOS or 32-bit Windows.

### Certificate

When live media is on, `TeamsMedia:CertificateThumbprint` is required. At startup the worker looks in **LocalMachine\\My**.

Required in practice (Microsoft application-hosted media):

- Certificate in `LocalMachine\\My` with a **private key**
- Subject / SAN matching `TeamsMedia:ServiceFqdn`
- The account that runs the worker must be able to **read the private key**
- Graph `NotificationUrl` must be **HTTPS** with a cert Graph trusts (often the same public name)

The process identity needs private-key read permission (MMC → certificate → Manage Private Keys). This project does not grant that ACL for you.

### Environment variables / configuration

Do not put secrets in source control. Use `appsettings.Development.local.json` (gitignored), user secrets on the API, or environment variables.

| Setting | Env var | Purpose |
| --- | --- | --- |
| Enable live RTP | `EnableLiveTeamsMedia=true` or `TeamsMedia__EnableLiveTeamsMedia=true` | Turns on application-hosted media |
| Disable live RTP | `EnableLiveTeamsMedia=false` (default) | Worker stays in session/API mode without RTP |
| API origin | `TeamsMedia__ApiBaseUrl` | Default `http://localhost:5288` |
| Graph callback | `TeamsMedia__NotificationUrl` | Public HTTPS URL Graph posts to (path mapped on the worker, default `/api/calling`) |
| Cert | `TeamsMedia__CertificateThumbprint` | LocalMachine\\My thumbprint |
| FQDN | `TeamsMedia__ServiceFqdn` | Media platform instance DNS name |
| Public IP | `TeamsMedia__InstancePublicIpAddress` | Optional; empty = `0.0.0.0` |
| Media ports | `TeamsMedia__MediaInternalPort` / `TeamsMedia__MediaPublicPort` | Default `8445` |
| Graph app | `MicrosoftGraph__TenantId`, `MicrosoftGraph__ClientId`, `MicrosoftGraph__ClientSecret` | Same app as calling bot |
| Speech | `AzureSpeech__SubscriptionKey`, `AzureSpeech__Region`, `AzureSpeech__VoiceName` | STT + TTS |
| OpenAI | Configured on **WaiCoach.Api** (`AzureOpenAI` / `OpenRouter`) | Worker does not call the LLM directly |

The worker also loads `WaiCoach.Api/appsettings.{Environment}.local.json` when it can find it, then reapplies environment variables so `EnableLiveTeamsMedia=true` still wins.

### Ports / network

From `appsettings.json` / options:

- Worker HTTP: `http://localhost:5290` (`Urls` / `TeamsMedia:ListenUrl`)
- Graph notifications: public HTTPS `NotificationUrl` forwarded to the worker (`/api/calling` or the path on that URL)
- Media instance: `MediaInternalPort` / `MediaPublicPort` (default 8445)
- API: `TeamsMedia:ApiBaseUrl`

### Graph notification JWT (Phase 2A)

Inbound `/api/calling` notifications are validated (signature, issuer, audience, lifetime, tenant, appid). Configure:

| Setting | Env var | Purpose |
| --- | --- | --- |
| Tenant | `MicrosoftGraph__TenantId` | Must match JWT `tid` / tenantid claim |
| Audience | `MicrosoftGraph__ClientId` | Bot app ID; must match JWT `aud` (and `appid`/`azp` when required) |
| Issuers | `MicrosoftGraph__NotificationIssuers` | Allowed `iss` values |
| OpenID metadata | `MicrosoftGraph__OpenIdConfigurationUrl` | JWKS for signature validation |
| Extra audiences | `MicrosoftGraph__NotificationAudiences` | Optional extra `aud` values |
| Require appid | `MicrosoftGraph__RequireAppIdClaim` | Default `true` |
| Clock skew | `MicrosoftGraph__ClockSkewSeconds` | Default `60` |

Do not log raw JWTs. There is no “accept any Bearer token” bypass.

Firewall must allow Graph to reach `NotificationUrl` and Teams media to reach the instance public IP/FQDN and media port. Exact extra RTP port ranges are owned by the Skype media platform, not listed in this repo.

### Azure resources

- Azure AD app / Azure Bot (calling enabled) using `MicrosoftGraph:ClientId`
- Azure Speech (STT + neural TTS)
- Azure OpenAI or OpenRouter (on the API)
- SQL Server for practice sessions (API)

### Teams / Graph application permissions

Documented in this repo for the existing calling bot (`GraphCalendarService`):

- `Calls.JoinGroupCall.All`
- `Calls.Initiate.All`
- `Calls.AccessMedia.All`
- `OnlineMeetings.Read.All`

Calendar scheduling (unchanged) also uses `Calendars.ReadWrite` and `User.Read.All`. Admin consent is required. The Azure Bot must have **Calling** enabled. Application-hosted media additionally requires the certificate/FQDN/media platform settings above.

Do not use **Add AI** (service-hosted Graph join) and this worker on the same meeting at the same time — that would be two bots.

### NuGet packages (worker)

From `WaiCoach.TeamsLiveMediaWorker.csproj`:

- `Microsoft.Graph.Communications.Calls.Media` 1.2.0.10563
- `Microsoft.Skype.Bots.Media` 1.27.0.2-alpha
- `Microsoft.CognitiveServices.Speech` 1.43.0
- `Microsoft.Identity.Client` 4.66.2
- `System.IdentityModel.Tokens.Jwt` 8.2.1
- `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.2.1
- `Microsoft.Extensions.Hosting` / `Http` 8.0.1

### Worker startup command

```powershell
cd d:\WAICoach\backend
$env:EnableLiveTeamsMedia = "false"   # or "true" on a provisioned Windows x64 host
dotnet run --project .\WaiCoach.TeamsLiveMediaWorker\WaiCoach.TeamsLiveMediaWorker.csproj
```

Also start `WaiCoach.Api`. Join a scheduled meeting with **Join live** (not Call learner).

## How to test with Teams

1. Windows x64 VM/host with the media certificate and public FQDN/ports.
2. Set `EnableLiveTeamsMedia=true` plus Graph, Speech, `NotificationUrl`, thumbprint, FQDN.
3. Start API + worker. Confirm logs: `EnableLiveTeamsMedia=True`, `Teams media certificate found`, `Media socket connected`.
4. Schedule a meeting, open it in Teams, click **Join live**.
5. Speak; logs should show `Audio received`, `Final transcript received`, `AI request`, `TTS started/completed`, `Audio sent to Teams`.
6. You should hear the AI customer. Hang up; logs should show `Call disconnected` and the worker should not crash.

Local machines without certs: keep `EnableLiveTeamsMedia=false` and run unit tests (`dotnet test WaiCoach.TeamsLiveMediaWorker.Tests`). A fake audio transport covers the pipeline without Teams.

## Known Phase 1 limitations

- **No barge-in.** Incoming STT is muted while TTS plays so the bot does not transcribe its own voice (no AEC on this socket).
- **TTS is chunked, not token-streaming.** Azure Speech neural TTS is sent with `PushAudioOutputStream` as PCM becomes available; it is not word-by-word. If that fails, the worker falls back to buffered `SpeakTextAsync`.
- **Live RTP cannot be proven in this repo without Microsoft Teams infrastructure and a media certificate.** Unit tests use a fake audio socket.
- Video, avatar, H.264, Voice Live, and RAG are out of scope.

## Remaining work for Phase 2

- Incoming/outgoing video and avatar / talking-head
- H.264 encoder
- Azure Voice Live
- RAG / vector database / company knowledge
- Barge-in with echo cancellation
- Optional mixed meeting audio (`ReceiveUnmixedMeetingAudio`)
