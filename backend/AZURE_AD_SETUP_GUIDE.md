# How to Get Azure AD Credentials for Testing

## Quick Summary
You need 3 values from Azure AD:
1. **TenantId** - Your organization's Azure AD directory ID
2. **ClientId** - The Application (client) ID of your registered app
3. **ClientSecret** - A secret key you create for the app

---

## Step-by-Step Guide

### Step 1: Go to Azure Portal
```
URL: https://portal.azure.com
Login with your Microsoft account or work account
```

### Step 2: Find Your Tenant ID

**Method A: From Home Page**
1. Click on your user profile (top-right corner)
2. Look for "Tenant information" or "View tenant properties"
3. Copy the **Tenant ID** (it looks like: `12345678-1234-1234-1234-123456789012`)

**Method B: From Azure AD**
1. Click "Azure Active Directory" in the left sidebar
2. Go to **Properties**
3. Copy the **Tenant ID** field

**Example:**
```
Tenant ID: f8cdef31-a31e-4b4a-93e4-5f571e91255a
```

---

### Step 3: Create App Registration

1. In Azure AD, click **App registrations** (left sidebar)
2. Click **+ New registration**
3. Fill in:
   - **Name:** `WAI Coach Calendar - Test` (or any name)
   - **Supported account types:** "Accounts in this organizational directory only"
   - **Redirect URI:** Leave blank for now
4. Click **Register**

### Step 4: Copy Client ID

1. After registration, you're on the app overview page
2. Copy the **Application (client) ID** field
3. This is your **ClientId**

**Example:**
```
Client ID: a1b2c3d4-e5f6-7890-abcd-ef1234567890
```

---

### Step 5: Create Client Secret

1. In your app registration, go to **Certificates & secrets** (left sidebar)
2. Click the **Client secrets** tab
3. Click **+ New client secret**
4. Fill in:
   - **Description:** `Test Calendar Integration`
   - **Expires:** Select "24 months" (or your preferred duration)
5. Click **Add**

**⚠️ IMPORTANT:** Copy the **Value** column immediately (NOT the ID column)
- You can only see this value once
- If you miss it, delete and create a new secret

**Example:**
```
Client Secret: ABC~def.ghijk1-2345_LMNOP67890QRSTUVWxyz
```

---

### Step 6: Grant API Permissions

1. In your app registration, go to **API permissions** (left sidebar)
2. Click **+ Add a permission**
3. Select **Microsoft Graph**
4. Choose **Application permissions** (NOT Delegated permissions)
5. Search for and select:
   - `Calendars.ReadWrite`
   - `User.Read.All`
6. Click **Add permissions**
7. **IMPORTANT:** Click **Grant admin consent for [Your Tenant]**
   - Status should change to green with checkmark

---

## Example Configuration

Once you have all 3 values, update `appsettings.json`:

```json
{
  "MicrosoftGraph": {
    "Enabled": true,
    "TenantId": "f8cdef31-a31e-4b4a-93e4-5f571e91255a",
    "ClientId": "a1b2c3d4-e5f6-7890-abcd-ef1234567890",
    "ClientSecret": "ABC~def.ghijk1-2345_LMNOP67890QRSTUVWxyz"
  },
  ...
}
```

---

## Visual Guide: Where to Find Each Value

### Finding Tenant ID
```
Azure Portal
  ↓
Azure Active Directory
  ↓
Properties
  ↓
Tenant ID: [YOUR_VALUE_HERE]
```

### Finding Client ID & Creating Secret
```
Azure Portal
  ↓
Azure Active Directory
  ↓
App registrations
  ↓
Click your app
  ↓
Overview page shows:
  - Application (client) ID: [YOUR_CLIENT_ID]
  
Go to Certificates & secrets
  ↓
Client secrets tab
  ↓
Click "New client secret"
  ↓
Copy the "Value" column: [YOUR_SECRET]
```

---

## Testing Checklist

Before testing in WAI Coach:

- [ ] You have a valid **Tenant ID**
- [ ] You have a valid **Client ID**
- [ ] You have a valid **Client Secret** (copied immediately after creation)
- [ ] Your app registration shows both permissions:
  - [ ] `Calendars.ReadWrite` with green checkmark
  - [ ] `User.Read.All` with green checkmark
- [ ] Admin consent has been granted (green checkmark, not orange)
- [ ] You updated `appsettings.json` with all 3 values
- [ ] You set `"Enabled": true`

---

## Testing Process

1. **Update appsettings.json** with your Azure AD credentials
2. **Restart the API:**
   ```bash
   cd D:\WAICoach\backend\WaiCoach.Api
   dotnet run --launch-profile http
   ```
3. **Go to Admin → Meetings**
4. **Click "Schedule meeting"** and create a test meeting with:
   - A title
   - A participant (user)
   - A scenario
   - A date/time
5. **Click "Save meeting"**
6. **Check Outlook/Teams Calendar:**
   - Open the participant's Outlook or Teams app
   - Check their calendar
   - You should see the new meeting appear automatically

---

## Common Issues & Fixes

### "Failed to acquire token" Error
- ❌ Check: Credentials are wrong
- ✅ Fix: Verify Tenant ID, Client ID, Client Secret in Azure Portal
- ✅ Fix: Make sure secret hasn't expired

### Calendar event not appearing
- ❌ Check: Permissions not granted
- ✅ Fix: Go to API permissions and click "Grant admin consent"
- ✅ Fix: Make sure both permissions show green checkmarks

### "Permission denied" Error
- ❌ Check: Admin consent not granted
- ✅ Fix: Go to API permissions → Grant admin consent for [Tenant]
- ❌ Make sure you're using "Application permissions", not "Delegated permissions"

### Can't find Tenant ID
- ✅ Try: https://portal.azure.com → Azure Active Directory → Properties
- ✅ Try: Click your user profile → Look for "Tenant information"

---

## For Production Use

When moving to production:
1. Store secrets in **Azure Key Vault** (NOT in appsettings.json)
2. Use **Managed Identity** if running on Azure
3. Set secret expiration to 12 months max
4. Rotate secrets regularly
5. Audit calendar event creation in Azure AD logs
