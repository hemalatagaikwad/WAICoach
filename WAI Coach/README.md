# Overview of the Basic Custom Engine Agent template

This app template is built on top of [Microsoft 365 Agents SDK](https://github.com/Microsoft/Agents).
It showcases an agent that responds to user questions like ChatGPT. This enables your users to talk with the agent using your custome engine.

## Get started with the template

> **Prerequisites**
>
> To run the template in your local dev machine, you will need:
>
> - [Node.js](https://nodejs.org/), supported versions: 22.
> - [Microsoft 365 Agents Toolkit Visual Studio Code Extension](https://aka.ms/teams-toolkit) latest version or [Microsoft 365 Agents Toolkit CLI](https://aka.ms/teamsfx-toolkit-cli).
> - An account with [OpenAI](https://platform.openai.com/).

> For local debugging using Microsoft 365 Agents Toolkit CLI, you need to do some extra steps described in [Set up your Microsoft 365 Agents Toolkit CLI for local debugging](https://aka.ms/teamsfx-cli-debugging).

1. First, select the Microsoft 365 Agents Toolkit icon on the left in the VS Code toolbar.
1. Add the WAI Coach backend settings to the runtime config used by your workflow:
	- `.localConfigs.playground` for Agents Playground
	- `.localConfigs` for Teams

	```text
	WAI_COACH_API_URL=<your-backend-url>
	WAI_COACH_SESSION_ID=<your-session-uuid>
	WAI_COACH_FRONTEND_URL=<https-frontend-url>
	```

	`WAI_COACH_SESSION_ID` must be a real session created by the WAI Coach backend. The agent no longer uses a hardcoded test session.

	For spoken practice in Teams:
	- Run the WAI Coach frontend (`npm run dev` in `frontend`, port 5173) with Azure Speech configured on the API.
	- Tunnel that frontend over HTTPS and set `TAB_ENDPOINT` / `TAB_DOMAIN` in `env/.env.local` (same host as `WAI_COACH_FRONTEND_URL`).
	- Keep `VITE_API_BASE_URL` empty so the Vite `/api` proxy is used inside the Teams tab.
	- In the agent chat, send `voice` to open the Voice practice tab. Speak there (mic → STT → same session chat → TTS).
1. Press F5 to start debugging which launches your agent in Microsoft 365 Agents Playground using a web browser. Select `Debug in Microsoft 365 Agents Playground`.
1. You can send any message to get a response from the agent.

**Congratulations**! You are running an agent that can now interact with users in Microsoft 365 Agents Playground:

![Basic AI Agent](https://github.com/user-attachments/assets/984af126-222b-4c98-9578-0744790b103a)

## What's included in the template

| Folder       | Contents                                            |
| - | - |
| `.vscode`    | VSCode files for debugging                          |
| `appPackage` | Templates for the application manifest        |
| `env`        | Environment files                                   |
| `infra`      | Templates for provisioning Azure resources          |
| `src`        | The source code for the application                 |

The following files can be customized and demonstrate an example implementation to get you started.

| File                                 | Contents                                           |
| - | - |
|`src/index.js`| Sets up the agent server.|
|`src/adapter.js`| Sets up the agent adapter.|
|`src/config.js`| Defines the environment variables.|
|`src/agent.js`| Handles business logics for the Basic Custom Engine Agent.|

The following are Microsoft 365 Agents Toolkit specific project files. You can [visit a complete guide on Github](https://github.com/OfficeDev/TeamsFx/wiki/Teams-Toolkit-Visual-Studio-Code-v5-Guide#overview) to understand how Microsoft 365 Agents Toolkit works.

| File                                 | Contents                                           |
| - | - |
|`m365agents.yml`|This is the main Microsoft 365 Agents Toolkit project file. The project file defines two primary things:  Properties and configuration Stage definitions. |
|`m365agents.local.yml`|This overrides `m365agents.yml` with actions that enable local execution and debugging.|
|`m365agents.playground.yml`| This overrides `m365agents.yml` with actions that enable local execution and debugging in Microsoft 365 Agents Playground.|

## Additional information and references

- [Microsoft 365 Agents Toolkit Documentations](https://docs.microsoft.com/microsoftteams/platform/toolkit/teams-toolkit-fundamentals)
- [Microsoft 365 Agents Toolkit CLI](https://aka.ms/teamsfx-toolkit-cli)
- [Microsoft 365 Agents Toolkit Samples](https://github.com/OfficeDev/TeamsFx-Samples)

## Known issue
- The agent is currently not working in any Teams group chats or Teams channels when the stream response is enabled.
