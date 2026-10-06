# WAI Coach — Production Deployment Admin Request

Use this document when requesting Azure, network, and infrastructure setup from your IT / admin team.

**Status (dev):** Feedback + transcript posting to Teams meeting chat is working. Teams Live Media Worker is deployed on a Windows VM for Join live audio.

**Do not commit secrets.** Replace `[placeholders]` before sharing externally. Never attach `appsettings.Development.json` or files containing keys/tokens.

---

## Executive summary (1 page)

**Project:** WAI Coach — AI role-play coaching integrated with Microsoft Teams.

**What works today:**
- Admin schedules Teams meetings from WAI Coach; events appear in Microsoft 365 calendars.
- Learners use **Join live**; the live media worker joins meeting audio on a Windows VM.
- After sessions, **feedback** and **transcript** post to the **scheduled Teams meeting Chat** tab.
- Feedback summary email can be sent via Graph `Mail.Send`.

**What we need for production:**

| Area | Action |
|------|--------|
| **Azure AD** | Grant Graph application + delegated permissions (see checklist); enable public client flows for meeting chat token |
| **Secrets** | Store ClientSecret, meeting chat refresh token, Speech/OpenAI keys, SQL connection in Key Vault |
| **API hosting** | Public HTTPS URL (replace ngrok) for REST API and Graph/ACS callbacks |
| **Worker VM** | Already deployed; needs production DNS, SSL cert, firewall rules for Teams media ports |
| **Database** | Production SQL Server (Azure SQL or on-prem) |
| **Frontend** | Public HTTPS URL for learner/admin UI |
| **One-time sign-in** | Device-code flow to obtain `MeetingChatDelegatedRefreshToken` for production service account |

**Not required for meeting chat:** Node.js Teams bot, Teams app manifest upload (unless embedding Teams tab).

**Estimated admin/infra effort:** 2–4 business days (excluding security review).

---

## CEO approval email (short — copy and send)

**Subject:** Approval request: WAI Coach UAT environment

---

Dear [CEO Name],

I request your approval to set up a **UAT (User Acceptance Testing) environment** for **WAI Coach** before production go-live. Development is complete and tested locally: admins schedule Teams coaching sessions, learners practice live with an AI customer in Microsoft Teams, and **feedback + transcript** are delivered in the meeting chat and by email.

**Business value**
- Scalable role-play coaching without adding trainers for every session  
- Integrated into Microsoft Teams / Outlook (no new app for learners)  
- Structured feedback and transcripts for quality and compliance  

**Current status**
- Core features working in development  
- Live audio **worker deployed** on our VM for Join live  
- Next step: **UAT environment** for business users and stakeholders to validate before production  

**Cost (to be confirmed by IT / admin team)**

The admin team will provide the official cost estimate for the UAT environment. Main areas:

| Area | Notes |
|------|--------|
| Windows VM | Live Teams audio worker (UAT) |
| API + database + frontend | UAT hosting and SQL |
| Azure Speech | Live session STT/TTS (usage-based) |
| Azure OpenAI | AI conversation and feedback (usage-based) |
| Microsoft 365 / Graph | Uses existing tenant licenses |

**What I am asking you to approve**
1. **UAT environment** setup (not production go-live yet)  
2. Azure infrastructure and services for UAT, as scoped by the admin team (pending their cost estimate)  
3. IT admin time for Azure AD permissions, UAT URLs, and secrets management  
4. A small UAT user group (admin + 2–3 test learners) to run acceptance tests  

**Timeline after approval**
- UAT environment ready: **~1–2 weeks** (once IT completes setup)  
- UAT testing period: **~1–2 weeks**  
- Production go-live: **after UAT sign-off** (separate approval)

Happy to demo the working system or discuss UAT scope with you and the admin team.

Best regards,  
**[Your Name]**  
**[Title]**

---

## Email draft (copy and send — IT / admin team)

**Subject:** WAI Coach — Production deployment: Azure AD, infrastructure, and network setup request

---

Hi Team,

We have completed development and testing of **WAI Coach** — an AI coaching platform integrated with **Microsoft Teams**. Learners join scheduled Teams meetings, practice with a live AI customer, and receive **feedback + session transcript** in the **Teams meeting Chat** after the session ends.

**Current status:**
- Core features work in dev (calendar scheduling, Join live, feedback email, meeting chat feedback + transcript).
- The **Teams Live Media Worker** is deployed on our VM at **`[VM_PUBLIC_IP]:5290`** (Windows x64).
- We need production Azure, network, and secret management before go-live.

Please review the requirements below.

---

### 1. Application overview

| Component | Purpose | Hosting |
|-----------|---------|---------|
| **WAI Coach API** (.NET 8) | REST API, Graph, sessions, feedback | App Service / VM |
| **WAI Coach Frontend** (React) | Learner UI + Admin portal | Static Web App / CDN / IIS |
| **SQL Server** | Sessions, meetings, feedback | Azure SQL or on-prem |
| **Teams Live Media Worker** | Live audio in Teams | **VM** `[VM_PUBLIC_IP]` |
| **Azure Speech** | STT + TTS | Cognitive Services |
| **Azure OpenAI** | Conversation + feedback AI | Azure OpenAI |

Meeting chat feedback/transcript uses Microsoft Graph **delegated** permissions — **no Node.js bot required**.

---

### 2. Azure AD app registration

App name: **`[WAI Coach App Name]`**

#### Application permissions (admin consent)

| Permission | Purpose |
|------------|---------|
| `Calendars.ReadWrite` | Create Teams calendar meetings |
| `User.Read.All` | Resolve user mailboxes |
| `OnlineMeetings.Read.All` | Resolve meeting chat thread IDs |
| `Mail.Send` | Post-meeting feedback email |
| `Calls.JoinGroupCall.All` | Join Teams meetings (live audio) |
| `Calls.Initiate.All` | Initiate/join calls |
| `Calls.AccessMedia.All` | Access meeting audio |

#### Delegated permissions (admin consent)

| Permission | Purpose |
|------------|---------|
| `ChatMessage.Send` | Post feedback + transcript to meeting Chat |
| `offline_access` | Refresh token for meeting chat |

#### App settings

| Setting | Value |
|---------|--------|
| Allow public client flows | **Yes** (meeting chat device-code sign-in) |
| Client secret | 12–24 month expiry + rotation alerts |
| Azure Bot | Calling enabled, linked to same Client ID |

**Reference (dev app — confirm prod strategy):**
- Tenant ID: `[TENANT_ID]`
- Client ID: `[CLIENT_ID]`

---

### 3. Meeting chat refresh token (one-time)

1. Admin or service account signs in via device code (`ChatMessage.Send` + `offline_access`).
2. Store refresh token in Key Vault / secure app config — **not** in git.
3. Set production: `MicrosoftGraph:MeetingChatDelegatedRefreshToken`.

Recommended account: dedicated service mailbox, e.g. `waicoach-service@[domain]`.

**Important:** Token exchange for meeting chat is **public client** (do not send `client_secret` on refresh).

See [TEAMS_CALENDAR_SETUP.md](./TEAMS_CALENDAR_SETUP.md) for dev flow; production should use the same scopes with a service account.

---

### 4. Infrastructure

#### Already deployed

| Item | Details |
|------|---------|
| Live Media Worker VM | `[VM_PUBLIC_IP]` |
| Worker HTTP | Port `5290` (API → worker) |
| Media | TCP/UDP `8445`, UDP `8446–9445` |
| Worker FQDN | `[SERVICE_FQDN]` |

#### Still needed

| Item | Example |
|------|---------|
| Public HTTPS API URL | `https://api.[domain]` |
| Graph/ACS callback base | `MicrosoftGraph:CallbackBaseUrl` |
| Worker notification URL | `https://[SERVICE_FQDN]/api/live-media/calling` |
| SSL certificate | VM LocalMachine\My, matches FQDN |
| SQL Server | Production connection string |
| Key Vault | All secrets |
| Frontend URL | `https://app.[domain]` |

#### Production config (API)

```
MicrosoftGraph:TenantId
MicrosoftGraph:ClientId
MicrosoftGraph:ClientSecret
MicrosoftGraph:CallbackBaseUrl
MicrosoftGraph:MeetingChatDelegatedRefreshToken
MicrosoftGraph:FeedbackMailFromUserEmail
MicrosoftGraph:PostFeedbackToMeetingChat=true
MicrosoftGraph:SendFeedbackEmail=true

LiveMediaWorker:NotifyUrl=http://[VM_INTERNAL_IP]:5290

AzureSpeech:SubscriptionKey, Region
AzureOpenAI:ApiKey, Endpoint, Model
ConnectionStrings:DefaultConnection
App:PublicBaseUrl
```

#### Production config (Worker VM)

```
TeamsMedia:NotificationUrl
TeamsMedia:CertificateThumbprint
TeamsMedia:ServiceFqdn
TeamsMedia:InstancePublicIpAddress
TeamsMedia:EnableLiveTeamsMedia=true
TeamsMedia:ApiBaseUrl
TeamsMedia:ListenUrl=http://0.0.0.0:5290
```

---

### 5. Network / security

- [ ] DNS: `[SERVICE_FQDN]` → VM public IP
- [ ] HTTPS (443) to API and worker reverse proxy
- [ ] TCP/UDP media ports on VM (8445, 8446–9445 UDP)
- [ ] Outbound HTTPS to Microsoft Graph, Azure Speech, Azure OpenAI
- [ ] API → worker on port 5290 (internal)
- [ ] Key Vault / App Configuration for secrets
- [ ] Client secret expiry monitoring

---

### 6. Optional (not blocking meeting chat)

| Feature | Requirement |
|---------|-------------|
| Teams tab manifest | Teams admin center upload |
| Node.js bot | 1:1 bot chat only (optional) |
| Azure Communication Services | “Call learner” path only |

---

### 7. Effort estimate

| Task | Hours |
|------|-------|
| Graph permissions + admin consent | 1–2 |
| Azure Bot + Calling | 1–2 |
| Production SQL | 2–4 |
| Public HTTPS (API) | 4–8 |
| SSL + DNS (worker) | 2–4 |
| Firewall / NSG (Teams media) | 2–4 |
| Key Vault + secrets | 2–4 |
| Meeting chat token sign-in | 0.5 |
| Smoke test | 2–4 |
| **Total** | **~2–4 business days** |

---

### 8. Verification (UAT)

1. Schedule meeting → appears in Teams calendar  
2. Join live → AI speaks in meeting  
3. End meeting → feedback email  
4. End meeting → feedback + transcript in **meeting Chat** tab  

---

### 9. Questions for admin team

1. Existing Azure AD app for prod, or new registration?  
2. Who performs meeting chat device-code sign-in?  
3. Hosting for API + frontend?  
4. Production URLs for API, app, worker callbacks?  
5. Go-live date and change-management steps?  

Thanks,  
**[Your Name]** · **[Email]** · **[Phone]**

---

## Admin checklist (ticket / portal)

Copy into your IT ticket as acceptance criteria.

### Azure AD & Graph

- [ ] App registration exists (or new prod app created)
- [ ] Application permissions granted + admin consent:
  - [ ] `Calendars.ReadWrite`
  - [ ] `User.Read.All`
  - [ ] `OnlineMeetings.Read.All`
  - [ ] `Mail.Send`
  - [ ] `Calls.JoinGroupCall.All`
  - [ ] `Calls.Initiate.All`
  - [ ] `Calls.AccessMedia.All`
- [ ] Delegated permissions granted + admin consent:
  - [ ] `ChatMessage.Send`
  - [ ] `offline_access`
- [ ] **Allow public client flows = Yes**
- [ ] Client secret created; expiry date documented
- [ ] Azure Bot resource: **Calling enabled**, linked to app Client ID
- [ ] Meeting chat refresh token obtained and stored securely
- [ ] Service mailbox identified for `FeedbackMailFromUserEmail`

### Infrastructure

- [ ] Production SQL provisioned; backup policy set
- [ ] API hosted with public HTTPS
- [ ] Frontend hosted with public HTTPS
- [ ] `CallbackBaseUrl` points to production API (not ngrok)
- [ ] Worker VM DNS + SSL certificate installed
- [ ] Worker `NotificationUrl` reachable from Microsoft Graph
- [ ] `LiveMediaWorker:NotifyUrl` set on API (internal VM:5290)
- [ ] Secrets in Key Vault / App Configuration (no secrets in repo)

### Network (Worker VM)

- [ ] Inbound 443 (HTTPS reverse proxy)
- [ ] TCP/UDP 8445 (media)
- [ ] UDP 8446–9445 (RTP range per worker config)
- [ ] Outbound to Graph, Speech, OpenAI endpoints
- [ ] Worker service account can read certificate private key

### Azure services

- [ ] Azure Speech (STT + TTS) — key + region
- [ ] Azure OpenAI (or approved LLM) — endpoint + deployment
- [ ] Optional: Azure Communication Services (Call learner only)

### Post-deploy smoke test

- [ ] Calendar event created on schedule
- [ ] Join live audio works
- [ ] Feedback email delivered
- [ ] Feedback + transcript in Teams meeting **Chat** tab
- [ ] API `/health` or swagger reachable
- [ ] Worker `/health` reachable

---

## Architecture diagram

```
Learner Browser / Teams
        │
        ▼
┌───────────────────┐     HTTPS      ┌─────────────────────┐
│  WAI Coach API    │◄──────────────►│  Microsoft Graph    │
│  (App Service/VM) │                │  (Calendar, Mail,   │
└─────────┬─────────┘                │   Calling, Chat)    │
          │                          └─────────────────────┘
          │ HTTP :5290
          ▼
┌───────────────────┐     Teams RTP  ┌─────────────────────┐
│ Live Media Worker │◄──────────────►│  Teams Meeting      │
│ (Windows VM)      │                │  (Join live audio)  │
└───────────────────┘                └─────────────────────┘
          │
          ▼
   Azure Speech (STT/TTS)
          │
          ▼
   Azure OpenAI (via API)
          │
          ▼
   SQL Server (sessions, feedback)
```

---

## Related documentation

- [TEAMS_CALENDAR_SETUP.md](./TEAMS_CALENDAR_SETUP.md) — Graph calendar + meeting chat token
- [TEAMS_LIVE_MEDIA_PHASE1.md](./TEAMS_LIVE_MEDIA_PHASE1.md) — Worker VM, cert, ports
- [AZURE_AD_SETUP_GUIDE.md](./AZURE_AD_SETUP_GUIDE.md) — App registration basics
- [README.md](../README.md) — Full solution overview

---

## Placeholder reference (fill before sending)

| Placeholder | Example / your value |
|-------------|----------------------|
| `[VM_PUBLIC_IP]` | e.g. `20.219.33.93` |
| `[VM_INTERNAL_IP]` | Same or private IP for API→worker |
| `[SERVICE_FQDN]` | e.g. `waicoach.resourceprojects.in` |
| `[TENANT_ID]` | Azure AD tenant GUID |
| `[CLIENT_ID]` | App registration client ID |
| `[Your Name]` | Sender name |
