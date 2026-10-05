# Teams Calendar Integration Setup

## Overview
WAI Coach can automatically create calendar events in Microsoft Teams/Outlook when you schedule meetings. This requires Azure AD application registration and OAuth configuration.

## Step 1: Register Application in Azure AD

1. Go to [Azure Portal](https://portal.azure.com)
2. Navigate to **Azure Active Directory** → **App registrations** → **New registration**
3. Fill in the details:
   - **Name:** WAI Coach Calendar Integration
   - **Supported account types:** Accounts in your organizational directory only
   - **Redirect URI:** (leave blank for now)
4. Click **Register**

## Step 2: Create Client Secret

1. In your app registration, go to **Certificates & secrets**
2. Click **New client secret**
3. Enter description: "Calendar API Access"
4. Set expiration to 24 months
5. Click **Add** and **copy the secret value immediately** (you won't see it again)

## Step 3: Grant API Permissions

1. In your app registration, go to **API permissions**
2. Click **Add a permission** → **Microsoft Graph**
3. Select **Application permissions**
4. Search for and add these **Application** permissions:
   - `Calendars.ReadWrite` - Create and modify calendar events
   - `User.Read.All` - Read user information
   - `OnlineMeetings.Read.All` - Resolve Teams meeting chat thread ids
   - `Mail.Send` - Optional: send feedback summary email
5. Click **Add a permission** again → **Microsoft Graph** → **Delegated permissions**
6. Add `ChatMessage.Send` - Post feedback and transcript into the meeting chat (requires one-time organizer sign-in; see Troubleshooting)
7. Click **Grant admin consent**

Meeting chat feedback is **not** sent with Graph app-only permissions. Microsoft only allows normal meeting chat messages through **delegated** `ChatMessage.Send`. WAI Coach posts as the meeting organizer using a stored refresh token (`MicrosoftGraph:MeetingChatDelegatedRefreshToken`). No separate Teams bot process is required.

## Step 4: Configure WAI Coach

Add the following to your `appsettings.json`:

```json
{
  "MicrosoftGraph": {
    "Enabled": true,
    "TenantId": "your-tenant-id",
    "ClientId": "your-client-id",
    "ClientSecret": "your-client-secret"
  }
}
```

### Where to find these values:

- **TenantId:** In Azure AD → **Overview** (look for "Tenant ID")
- **ClientId:** In your app registration → **Overview** (look for "Application (client) ID")
- **ClientSecret:** The secret you created in Step 2

## Step 5: Enable Calendar Events

Once configured, when you create a meeting schedule:

1. Go to Admin → Meetings → **Schedule meeting**
2. Fill in the meeting details
3. The system will automatically:
   - Create a calendar event in the participant's Teams calendar
   - Send calendar invitations
   - Set reminders for 15 minutes before the meeting
   - Include the scenario description in the event details

## Verification

To verify it's working:

1. After scheduling a meeting, check the participant's Outlook/Teams calendar
2. You should see the meeting event automatically created
3. Check backend logs for messages like: `Created calendar event {EventId} for user {Email}`

## Troubleshooting

### Feedback or transcript not appearing in Teams meeting chat
- **Delegated permission:** In Azure AD → App registration → API permissions, add **Delegated** `ChatMessage.Send`, then grant admin consent if required.
- **One-time sign-in (Development):**
  1. `POST /api/diagnostics/meeting-chat-delegated-auth/device-code`
  2. Open the verification URL and enter the user code as the meeting organizer
  3. `POST /api/diagnostics/meeting-chat-delegated-auth/token` with `{ "deviceCode": "..." }`
  4. Paste `refreshToken` into `MicrosoftGraph:MeetingChatDelegatedRefreshToken` in `appsettings.Development.json`
  5. Restart the API
- **Test locally (Development):** `POST /api/diagnostics/test-feedback-meeting-chat?meetingId={guid}&liveJoin=true`
- **Check meeting data:** `joinUrl` must be a native `teams.microsoft.com/.../meetup-join/...` link.
- **Check API logs:** Look for `Posted Graph meeting chat message(s)` or Graph permission warnings.
- **No Node bot required:** You do not need to run the `WAI Coach` agent for meeting chat posting.

### Calendar events not appearing
- **Verify Azure AD configuration:** Check that `Enabled` is set to `true` and credentials are correct
- **Check user email:** The user must have a valid email address in the system
- **Check permissions:** Ensure admin consent was granted for API permissions
- **Review logs:** Look for error messages in the API logs

### "Failed to acquire access token"
- Verify `TenantId`, `ClientId`, and `ClientSecret` are correct
- Check that the app registration is active in Azure AD
- Ensure the client secret hasn't expired

### "Invalid object name 'MeetingSchedules'"
- Run: `dotnet ef database update`
- This ensures the MeetingSchedules table exists with the CalendarEventId column

## Disable Calendar Integration

To disable Teams calendar integration without removing the code:

Change `appsettings.json`:
```json
"MicrosoftGraph": {
  "Enabled": false,
  ...
}
```

Meetings will still be scheduled in WAI Coach, but calendar events won't be created.

## Architecture

The calendar integration uses:
- **GraphCalendarService:** Handles OAuth token management and calendar API calls
- **IGraphCalendarService:** Dependency-injected interface for flexibility
- **MeetingSchedulesController:** Automatically calls calendar service when creating meetings
- **CalendarEventId:** Stored in the database to track which events were created

The implementation is non-blocking—if calendar event creation fails, the meeting is still scheduled in WAI Coach. Failures are logged but don't prevent meeting creation.
