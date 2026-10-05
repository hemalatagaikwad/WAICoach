// const { ActivityTypes } = require("@microsoft/agents-activity");
// const { AgentApplication, MemoryStorage } = require("@microsoft/agents-hosting");
// const { AzureOpenAI, OpenAI } = require("openai");
// const fs = require("fs");
// const path = require("path");

// const config = require("./config");

// const client = new OpenAI({
//   apiKey: config.openAIKey,
// });
// const systemPrompt = "You are an AI agent that can chat with users.";

// function isSupportsFilesEnabled() {
//   const candidates = [
//     path.resolve(process.cwd(), "appPackage/manifest.json"),
//     path.resolve(__dirname, "../appPackage/manifest.json"),
//     path.resolve(__dirname, "../../appPackage/manifest.json"),
//   ];
//   for (const manifestPath of candidates) {
//     if (fs.existsSync(manifestPath)) {
//       try {
//         const manifest = JSON.parse(fs.readFileSync(manifestPath, "utf-8"));
//         const bots = manifest.bots;
//         if (Array.isArray(bots)) {
//           return bots.some((bot) => bot.supportsFiles === true);
//         }
//       } catch {
//         // Ignore parse errors and try next candidate
//       }
//     }
//   }
//   return false;
// }

// // Define storage and application
// const storage = new MemoryStorage();
// const agentApp = new AgentApplication({
//   storage,
// });

// const supportsFilesWarning = isSupportsFilesEnabled()
//   ? `⚠️ Notice: The "supportsFiles" option is currently enabled in the app manifest, ` +
//     `but file attachment handling is not a supported feature for Custom Engine Agents at this time. ` +
//     `Please refer to the known issues documentation for more details: ` +
//     `https://learn.microsoft.com/en-us/microsoft-365/copilot/extensibility/known-issues#custom-engine-agents`
//   : "";
// let supportsFilesWarned = false;

// agentApp.onConversationUpdate("membersAdded", async (context) => {
//   await context.sendActivity(`Hi there! I'm an agent to chat with you.`);
//   if (supportsFilesWarning && !supportsFilesWarned) {
//     supportsFilesWarned = true;
//     await context.sendActivity(supportsFilesWarning);
//   }
// });

// // Listen for ANY message to be received. MUST BE AFTER ANY OTHER MESSAGE HANDLERS
// agentApp.onActivity(ActivityTypes.Message, async (context) => {
//   if (supportsFilesWarning && !supportsFilesWarned) {
//     supportsFilesWarned = true;
//     await context.sendActivity(supportsFilesWarning);
//   }
//   // Echo back users request
//   const result = await client.chat.completions.create({
//     messages: [
//       {
//         role: "system",
//         content: systemPrompt,
//       },
//       {
//         role: "user",
//         content: context.activity.text,
//       },
//     ],
//     model: config.openAIModelName
//   });
//   let answer = "";
//   for (const choice of result.choices) {
//     answer += choice.message.content;
//   }
//   await context.sendActivity(answer);
// });

// module.exports = {
//   agentApp,
// };

const { ActivityTypes } = require("@microsoft/agents-activity");
const { AgentApplication, CardFactory, MemoryStorage, MessageFactory } = require("@microsoft/agents-hosting");
const fs = require("fs");
const path = require("path");
const axios = require("axios");

const config = require("./config");

function isSupportsFilesEnabled() {
  const candidates = [
    path.resolve(process.cwd(), "appPackage/manifest.json"),
    path.resolve(__dirname, "../appPackage/manifest.json"),
    path.resolve(__dirname, "../../appPackage/manifest.json"),
  ];
  for (const manifestPath of candidates) {
    if (fs.existsSync(manifestPath)) {
      try {
        const manifest = JSON.parse(fs.readFileSync(manifestPath, "utf-8"));
        const bots = manifest.bots;
        if (Array.isArray(bots)) {
          return bots.some((bot) => bot.supportsFiles === true);
        }
      } catch {
        // Ignore parse errors and try next candidate
      }
    }
  }
  return false;
}

// Define storage and application
const storage = new MemoryStorage();
const agentApp = new AgentApplication({
  storage,
});

const supportsFilesWarning = isSupportsFilesEnabled()
  ? `⚠️ Notice: The "supportsFiles" option is currently enabled in the app manifest...`
  : "";
let supportsFilesWarned = false;
const conversationStates = new Map();
const conversationReferences = new Map();
const meetingConversationReferences = new Map();
const DEFAULT_TEAMS_SERVICE_URL = "https://smba.trafficmanager.net/teams/";

const MEETING_ID_PATTERN = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;

function firstGuid(...values) {
  for (const value of values) {
    if (typeof value !== "string") {
      continue;
    }
    const match = value.match(MEETING_ID_PATTERN);
    if (match) {
      return match[0];
    }
  }
  return null;
}

function extractMeetingIdFromActivity(context) {
  const activity = context.activity || {};
  const value = activity.value || {};
  const channelData = activity.channelData || {};
  const teamsContext = channelData.context || channelData.teamsContext || {};
  return firstGuid(
    value.meetingId,
    value.subEntityId,
    channelData.subEntityId,
    channelData.subPageId,
    teamsContext.subEntityId,
    teamsContext.subPageId,
    teamsContext.page?.subPageId
  );
}

function rememberConversationReference(context) {
  const conversationId = context.activity.conversation?.id;
  if (!conversationId || typeof context.activity.getConversationReference !== "function") {
    return null;
  }

  const reference = context.activity.getConversationReference();
  conversationReferences.set(conversationId, reference);

  const meetingId = extractMeetingIdFromActivity(context);
  const conversationType = context.activity.conversation?.conversationType;
  if (meetingId || conversationType === "groupChat") {
    const key = meetingId || conversationId;
    meetingConversationReferences.set(key, reference);
    if (meetingId) {
      meetingConversationReferences.set(meetingId.toLowerCase(), reference);
    }
  }

  return reference;
}

function getConversationState(context) {
  const conversationId = context.activity.conversation?.id;
  rememberConversationReference(context);
  if (!conversationStates.has(conversationId)) {
    conversationStates.set(conversationId, {
      ended: false,
      sessionId: null,
      meetingId: extractMeetingIdFromActivity(context),
    });
  } else if (!conversationStates.get(conversationId).meetingId) {
    conversationStates.get(conversationId).meetingId = extractMeetingIdFromActivity(context);
  }
  return conversationStates.get(conversationId);
}

async function getSessionFeedback(sessionId) {
  if (!config.waiCoachApiUrl || !sessionId) {
    throw new Error("WAI Coach API is not configured");
  }

  const apiUrl = config.waiCoachApiUrl.replace(/\/$/, "");
  const response = await axios.get(
    `${apiUrl}/api/sessions/${sessionId}/feedback`,
    { timeout: 30000 }
  );
  return response.data;
}

async function sessionIsOpen(sessionId) {
  if (!sessionId) {
    return false;
  }
  try {
    const session = await axios.get(`${apiBaseUrl()}/api/sessions/${sessionId}`, { timeout: 30000 });
    return !!session.data && !/^completed$/i.test(session.data.status || "");
  } catch {
    return false;
  }
}

async function listMeetings() {
  const response = await axios.get(`${apiBaseUrl()}/api/meetings`, { timeout: 30000 });
  return response.data || [];
}

function pickActiveMeeting(meetings, preferredId) {
  const open = (meetings || []).filter((meeting) => !/^completed$/i.test(meeting.status || ""));
  if (preferredId) {
    const exact = open.find((meeting) => meeting.id === preferredId);
    if (exact) {
      return exact;
    }
  }
  const newestFirst = [...open].sort(
    (left, right) => new Date(right.createdAt || 0) - new Date(left.createdAt || 0)
  );
  return (
    newestFirst.find((meeting) => /^inprogress$/i.test(meeting.status || "") && meeting.sessionId) ||
    newestFirst.find((meeting) => meeting.sessionId) ||
    newestFirst[0] ||
    null
  );
}

async function joinNamedMeeting(meetingId) {
  const meeting = await fetchMeeting(meetingId);
  const joined = await joinMeetingSession(meeting.id, meeting.userId);
  if (!joined.sessionId) {
    throw new Error("The meeting does not have a coaching session yet.");
  }
  return { meeting, joined };
}

async function fetchActiveMeeting() {
  try {
    const response = await axios.get(`${apiBaseUrl()}/api/meetings/active`, { timeout: 30000 });
    return response.data || null;
  } catch {
    return null;
  }
}

async function attachToExistingMeetingSession(context) {
  const conversationState = getConversationState(context);
  const fromActivity = extractMeetingIdFromActivity(context);
  if (fromActivity) {
    conversationState.meetingId = fromActivity;
  }

  if (!conversationState.meetingId) {
    const active = await fetchActiveMeeting();
    if (active?.id) {
      conversationState.meetingId = active.id;
    }
  }

  if (conversationState.meetingId) {
    const { meeting, joined } = await joinNamedMeeting(conversationState.meetingId);
    conversationState.meetingId = meeting.id;
    conversationState.sessionId = joined.sessionId;
    return joined.sessionId;
  }

  const meeting = pickActiveMeeting(await listMeetings());
  if (!meeting) {
    throw new Error("No active meeting was found. Open the scheduled meeting, then type here in the Chat tab.");
  }

  const { joined } = await joinNamedMeeting(meeting.id);
  conversationState.meetingId = meeting.id;
  conversationState.sessionId = joined.sessionId;
  return joined.sessionId;
}

async function ensureConversationSession(context) {
  return attachToExistingMeetingSession(context);
}

async function completeActiveSession(context) {
  const conversationState = getConversationState(context);
  if (!conversationState.meetingId || !conversationState.sessionId) {
    await attachToExistingMeetingSession(context);
  }

  const meetingId = conversationState.meetingId;
  const sessionId = conversationState.sessionId;
  if (!meetingId || !sessionId) {
    throw new Error("No meeting session is attached. Open the scheduled meeting and click Chat with AI.");
  }

  const apiUrl = config.waiCoachApiUrl.replace(/\/$/, "");
  try {
    const meeting = await axios.post(`${apiUrl}/api/meetings/${meetingId}/complete`, {}, { timeout: 30000 });
    const feedbackSessionId = meeting.data?.sessionId || sessionId;
    return getSessionFeedback(feedbackSessionId);
  } catch (error) {
    if (error.response?.data?.message !== "Session is already completed.") {
      throw error;
    }
    return getSessionFeedback(sessionId);
  }
}

const VOICE_COMMANDS = ["voice", "start voice", "voice practice", "speak", "talk"];
const AUDIO_NAME_PATTERN = /\.(wav|mp3|m4a|ogg|webm|wma|aac)$/i;
const JOIN_MEETING_PATTERN =
  /^(?:join|joinchat)\s+([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/i;

function apiBaseUrl() {
  return (config.waiCoachApiUrl || "").replace(/\/$/, "");
}

async function fetchMeeting(meetingId) {
  const response = await axios.get(`${apiBaseUrl()}/api/meetings/${meetingId}`, { timeout: 30000 });
  return response.data;
}

async function joinMeetingSession(meetingId, userId) {
  const response = await axios.post(
    `${apiBaseUrl()}/api/meetings/${meetingId}/join`,
    {},
    { params: userId ? { userId } : undefined, timeout: 30000 }
  );
  return response.data;
}

function meetingVoiceOpenUrl(meetingId) {
  const tabBase = (config.teamsTabUrl || "").replace(/\/$/, "");
  const joinPage = tabBase ? `${tabBase}/teams/join/${meetingId}` : null;
  if (config.teamsAppId && joinPage) {
    const params = new URLSearchParams({
      webUrl: joinPage,
      label: "Talk with microphone",
      context: JSON.stringify({ subEntityId: meetingId }),
    });
    return `https://teams.microsoft.com/l/entity/${config.teamsAppId}/voicePractice?${params.toString()}`;
  }
  return joinPage;
}

async function sendMeetingModeCard(context, meeting) {
  const voiceUrl = meetingVoiceOpenUrl(meeting.id);
  const card = {
    type: "AdaptiveCard",
    $schema: "http://adaptivecards.io/schemas/adaptive-card.json",
    version: "1.5",
    body: [
      {
        type: "TextBlock",
        text: meeting.title || "Coaching meeting",
        weight: "Bolder",
        size: "Medium",
      },
      {
        type: "TextBlock",
        text: meeting.scenarioName
          ? `Scenario: ${meeting.scenarioName}. Type in this chat to continue, or open the microphone tab.`
          : "Type in this chat to continue, or open the microphone tab.",
        wrap: true,
      },
    ],
    actions: [
      {
        type: "Action.Submit",
        title: "Chat with AI",
        data: {
          action: "joinChat",
          meetingId: meeting.id,
          msteams: {
            type: "messageBack",
            displayText: "Chat with AI",
            text: `joinchat ${meeting.id}`,
          },
        },
      },
      ...(voiceUrl
        ? [
            {
              type: "Action.OpenUrl",
              title: "Talk with microphone",
              url: voiceUrl,
            },
          ]
        : []),
    ],
  };

  await context.sendActivity(MessageFactory.attachment(CardFactory.adaptiveCard(card)));
}

async function startMeetingChat(context, meetingId) {
  const conversationState = getConversationState(context);
  const { meeting, joined } = await joinNamedMeeting(meetingId);

  conversationState.meetingId = meeting.id;
  conversationState.sessionId = joined.sessionId;
  conversationState.ended = false;

  const session = await axios.get(`${apiBaseUrl()}/api/sessions/${joined.sessionId}`, {
    timeout: 30000,
  });
  const opening = (session.data.messages || []).find((item) => item.senderType === "AI");
  await context.sendActivity(
    opening?.message || "The AI customer is ready. Type your reply here in Teams."
  );
}

function getVoicePracticeUrl() {
  const frontend = (config.teamsTabUrl || "").replace(/\/$/, "");
  return frontend ? `${frontend}/teams/voice` : null;
}

function getVoicePracticeOpenUrl() {
  const webUrl = getVoicePracticeUrl();
  if (config.teamsAppId) {
    const query = webUrl
      ? `?webUrl=${encodeURIComponent(webUrl)}&label=${encodeURIComponent("Voice practice")}`
      : "";
    return `https://teams.microsoft.com/l/entity/${config.teamsAppId}/voicePractice${query}`;
  }
  return null;
}

async function sendVoicePracticeCard(context, introText) {
  const openUrl = getVoicePracticeOpenUrl();
  const text =
    introText ||
    "Use the Voice practice tab to speak with the coach. The conversation is saved on the same WAI Coach session.";

  if (!openUrl) {
    await context.sendActivity(
      `${text}\n\nVoice practice is not configured for Teams. Set TEAMS_APP_ID and TAB_ENDPOINT.`
    );
    return;
  }

  const card = {
    type: "AdaptiveCard",
    $schema: "http://adaptivecards.io/schemas/adaptive-card.json",
    version: "1.5",
    body: [
      {
        type: "TextBlock",
        text: "Voice practice",
        weight: "Bolder",
        size: "Medium",
      },
      {
        type: "TextBlock",
        text,
        wrap: true,
      },
    ],
    actions: [
      {
        type: "Action.OpenUrl",
        title: "Open voice practice",
        url: openUrl,
      },
    ],
  };

  await context.sendActivity(MessageFactory.attachment(CardFactory.adaptiveCard(card)));
}

function isAudioAttachment(attachment) {
  const type = (attachment?.contentType || "").toLowerCase();
  const name = attachment?.name || "";
  return type.startsWith("audio/") || AUDIO_NAME_PATTERN.test(name);
}

async function tryRecognizeSpeechFromAttachments(context) {
  const attachments = context.activity.attachments || [];
  const audio = attachments.find(isAudioAttachment);
  if (!audio?.contentUrl) {
    return "";
  }

  if (!config.waiCoachApiUrl) {
    throw new Error("WAI Coach API is not configured");
  }

  const download = await axios.get(audio.contentUrl, {
    responseType: "arraybuffer",
    timeout: 30000,
  });
  const bytes = Buffer.from(download.data);
  const form = new FormData();
  const fileName = audio.name || "speech.wav";
  form.append(
    "audio",
    new Blob([bytes], { type: audio.contentType || "application/octet-stream" }),
    fileName
  );

  const apiUrl = config.waiCoachApiUrl.replace(/\/$/, "");
  const response = await axios.post(`${apiUrl}/api/voice/speech-to-text`, form, {
    timeout: 30000,
  });
  return (response.data?.text || "").trim();
}

function formatSessionFeedback(feedback) {
  const strengths = (feedback.strengths || []).map((item) => `- ${item}`).join("\n");
  const improvements = (feedback.improvements || []).map((item) => `- ${item}`).join("\n");
  const goldenRules = (feedback.goldenRules || [])
    .map((item) => `**${item.rule}** (${item.result})\n${item.comment}`)
    .join("\n\n");

  return [
    "## Session feedback",
    `**Overall score:** ${feedback.overallScore}/10`,
    `**Customer sentiment:** ${feedback.customerSentiment}`,
    "",
    "### What went well",
    strengths || "No strengths were provided.",
    "",
    "### Opportunities to improve",
    improvements || "No improvement opportunities were provided.",
    "",
    "### Golden Rules scorecard",
    goldenRules || "No scorecard details were provided.",
  ].join("\n");
}

function buildMeetingConversationReference(payload) {
  const threadId = payload?.threadId;
  const tenantId = payload?.tenantId;
  if (!threadId || !tenantId || !config.clientId) {
    return null;
  }

  return {
    serviceUrl: DEFAULT_TEAMS_SERVICE_URL,
    channelId: "msteams",
    bot: {
      id: config.clientId,
      name: "WAI Coach",
    },
    conversation: {
      id: threadId,
      conversationType: "groupChat",
      tenantId,
      isGroup: true,
    },
    activityId: payload.messageId || "0",
  };
}

function resolveMeetingConversationReference(payload) {
  const meetingId = payload?.meetingId;
  const sessionId = payload?.sessionId;

  if (meetingId) {
    const byMeeting =
      meetingConversationReferences.get(meetingId) ||
      meetingConversationReferences.get(String(meetingId).toLowerCase());
    if (byMeeting) {
      return byMeeting;
    }
  }

  if (sessionId) {
    const match = [...conversationStates.entries()].find(
      ([, state]) => state.sessionId === sessionId
    );
    if (match) {
      const reference = conversationReferences.get(match[0]);
      if (reference) {
        return reference;
      }
    }
  }

  return buildMeetingConversationReference(payload);
}

const TEAMS_MESSAGE_CHUNK_SIZE = 4000;

function transcriptSpeakerLabel(senderType, scenarioName) {
  if (!senderType || senderType.toLowerCase() === "user") {
    return "**You:**";
  }

  return scenarioName ? `**Coach (${scenarioName}):**` : "**Coach:**";
}

function buildTranscriptBody(transcriptLines, scenarioName) {
  if (!Array.isArray(transcriptLines) || transcriptLines.length === 0) {
    return "";
  }

  return transcriptLines
    .map((line) => {
      const text = (line?.message || line?.text || "").trim();
      if (!text) {
        return null;
      }

      return `${transcriptSpeakerLabel(line.senderType, scenarioName)}\n${text}`;
    })
    .filter(Boolean)
    .join("\n\n");
}

function chunkTranscriptText(text, maxLen = TEAMS_MESSAGE_CHUNK_SIZE) {
  if (!text) {
    return [];
  }

  if (text.length <= maxLen) {
    return [text];
  }

  const chunks = [];
  let start = 0;
  while (start < text.length) {
    let end = Math.min(start + maxLen, text.length);
    if (end < text.length) {
      const slice = text.slice(start, end);
      const lastBreak = slice.lastIndexOf("\n\n");
      if (lastBreak > maxLen * 0.4) {
        end = start + lastBreak + 2;
      }
    }

    const chunk = text.slice(start, end).trim();
    if (chunk) {
      chunks.push(chunk);
    }
    start = end;
  }

  return chunks;
}

function buildTranscriptMessages(transcriptLines, scenarioName) {
  const body = buildTranscriptBody(transcriptLines, scenarioName);
  if (!body) {
    return [];
  }

  const chunks = chunkTranscriptText(body);
  if (chunks.length === 1) {
    return [`**Session transcript**\n\n${chunks[0]}`];
  }

  return chunks.map(
    (chunk, index) => `**Session transcript (${index + 1}/${chunks.length})**\n\n${chunk}`
  );
}

function formatMeetingChatFeedback(payload) {
  if (payload?.summaryText) {
    return payload.summaryText;
  }

  const feedback = payload?.feedback;
  const title = payload?.meetingTitle || "your coaching session";
  if (!feedback) {
    return `**WAI Coach feedback is ready** for ${title}.`;
  }

  const lines = [
    `**WAI Coach feedback is ready** for ${title}.`,
    `Score: **${feedback.overallScore}/100** · Sentiment: ${feedback.customerSentiment}`,
  ];
  if (payload.webFeedbackUrl) {
    lines.push(`[View feedback in browser](${payload.webFeedbackUrl})`);
  }
  if (payload.teamsFeedbackUrl) {
    lines.push(`[View feedback in Teams](${payload.teamsFeedbackUrl})`);
  }
  return lines.join("\n\n");
}

async function sendProactiveMeetingChatFeedback(payload) {
  const sessionId = payload?.sessionId;
  const threadId = payload?.threadId;
  if (!sessionId || !threadId) {
    return { delivered: false, reason: "sessionId and threadId are required" };
  }
  if (!config.clientId) {
    return { delivered: false, reason: "The bot clientId is not configured." };
  }

  const reference = resolveMeetingConversationReference(payload);
  if (!reference) {
    return {
      delivered: false,
      reason: "Could not build a Teams meeting chat conversation reference.",
    };
  }

  const includeFeedback = payload?.includeFeedback !== false;
  const includeTranscript = payload?.includeTranscript === true;

  if (includeFeedback) {
    await agentApp.sendProactiveActivity(
      config.clientId,
      reference,
      formatMeetingChatFeedback(payload)
    );
  }

  let transcriptMessages = [];
  if (includeTranscript) {
    transcriptMessages = buildTranscriptMessages(
      payload?.transcriptLines,
      payload?.scenarioName || payload?.meetingTitle
    );
    for (const transcriptMessage of transcriptMessages) {
      await agentApp.sendProactiveActivity(config.clientId, reference, transcriptMessage);
    }
  }

  if (!includeFeedback && transcriptMessages.length === 0) {
    return { delivered: false, reason: "No meeting chat content was requested." };
  }

  const meetingKey = payload.meetingId ? String(payload.meetingId).toLowerCase() : null;
  if (meetingKey) {
    meetingConversationReferences.set(meetingKey, reference);
  }

  return {
    delivered: true,
    transcriptMessages: transcriptMessages.length,
  };
}

async function sendProactiveFeedback(payload) {
  const sessionId = payload?.sessionId;
  if (!sessionId || !payload?.feedback) {
    return { delivered: false, reason: "sessionId and feedback are required" };
  }

  const match = [...conversationStates.entries()].find(
    ([, state]) => state.sessionId === sessionId
  );
  if (!match) {
    return {
      delivered: false,
      reason: "No Teams chat is attached to this session. Open or message WAI Coach once before the call ends.",
    };
  }

  const [conversationId] = match;
  const reference = conversationReferences.get(conversationId);
  if (!reference) {
    return { delivered: false, reason: "The Teams conversation reference is not available." };
  }
  if (!config.clientId) {
    return { delivered: false, reason: "The bot clientId is not configured." };
  }

  const link = payload.feedbackUrl
    ? `\n\n[Open the full scorecard](${payload.feedbackUrl})`
    : "";
  await agentApp.sendProactiveActivity(
    config.clientId,
    reference,
    `${formatSessionFeedback(payload.feedback)}${link}`
  );

  const state = conversationStates.get(conversationId);
  if (state) {
    state.ended = true;
  }
  return { delivered: true };
}

async function sendSessionFeedback(context) {
  const conversationState = getConversationState(context);
  const sessionId = conversationState.sessionId;
  if (!sessionId) {
    throw new Error("No meeting session is attached.");
  }
  const feedback = await getSessionFeedback(sessionId);
  await context.sendActivity(formatSessionFeedback(feedback));
}

async function handleJoinChatSubmit(context) {
  const raw = context.activity.value;
  const submitted = raw?.action
    ? raw
    : raw?.data || raw?.action?.data;
  if (submitted?.action !== "joinChat" || !submitted.meetingId) {
    return false;
  }

  try {
    await startMeetingChat(context, submitted.meetingId);
  } catch (error) {
    console.error("WAI Coach meeting chat join error:", error.message);
    await context.sendActivity("Sorry, I could not start this meeting chat. Please try again.");
  }
  return true;
}

agentApp.onConversationUpdate("membersAdded", async (context) => {
  try {
    const conversationState = getConversationState(context);
    await attachToExistingMeetingSession(context);
    if (conversationState.meetingId) {
      await startMeetingChat(context, conversationState.meetingId);
      return;
    }
  } catch (error) {
    console.error("WAI Coach attach on membersAdded:", error.message);
  }
  await context.sendActivity(
    "Hello! Open your scheduled meeting first, then type here in this Chat tab. I will use that meeting session."
  );
});

agentApp.onActivity(ActivityTypes.Invoke, async (context) => {
  await handleJoinChatSubmit(context);
});

agentApp.onActivity(ActivityTypes.Message, async (context) => {
  if (await handleJoinChatSubmit(context)) {
    return;
  }

  let userText = (context.activity.text || "").replace(/<at>[\s\S]*?<\/at>/gi, "").trim();
  let fromSpeech = false;

  if (!userText) {
    try {
      const spoken = await tryRecognizeSpeechFromAttachments(context);
      if (spoken) {
        userText = spoken;
        fromSpeech = true;
      }
    } catch (error) {
      console.error("WAI Coach speech attachment error:", error.message);
      await context.sendActivity(
        "I could not read that audio clip. Open Voice practice to speak, or type your reply."
      );
      await sendVoicePracticeCard(context);
      return;
    }
  }

  if (!userText) {
    await context.sendActivity(
      "I did not get a message. Type your reply here, or send `voice` to open the microphone tab."
    );
    return;
  }

  const normalizedText = userText.toLowerCase();
  const conversationState = getConversationState(context);
  const joinMatch = userText.match(JOIN_MEETING_PATTERN);

  if (joinMatch) {
    try {
      const meeting = await fetchMeeting(joinMatch[1]);
      const wantsChatNow = /^joinchat\s+/i.test(userText);
      if (wantsChatNow) {
        await startMeetingChat(context, meeting.id);
      } else {
        await startMeetingChat(context, meeting.id);
        await sendMeetingModeCard(context, meeting);
      }
    } catch (error) {
      console.error("WAI Coach meeting card error:", error.message);
      await context.sendActivity(
        `Sorry, I could not start that meeting. ${error.response?.data?.message || error.message}`
      );
    }
    return;
  }

  if (VOICE_COMMANDS.includes(normalizedText)) {
    await sendVoicePracticeCard(
      context,
      "Open Voice practice to use your microphone. I will transcribe your speech, send it through the same coaching chat, and play the AI reply as audio."
    );
    return;
  }

  if (["end", "end chat", "quit", "goodbye"].includes(normalizedText)) {
    conversationState.ended = true;
    try {
      const feedback = await completeActiveSession(context);
      await context.sendActivity(formatSessionFeedback(feedback));
    } catch (error) {
      console.error("WAI Coach feedback API error:", error.message);
      await context.sendActivity("Your session has ended, but feedback could not be loaded. Please try again.");
    }
    return;
  }

  if (["start", "restart", "start over"].includes(normalizedText)) {
    conversationState.ended = false;
    try {
      const sessionId = await attachToExistingMeetingSession(context);
      conversationState.sessionId = sessionId;
      await context.sendActivity("Welcome back. I resumed your existing meeting session.");
    } catch (error) {
      console.error("WAI Coach start session API error:", error.message);
      await context.sendActivity(
        `Sorry, I could not resume the meeting session. ${error.response?.data?.message || error.message}`
      );
    }
    return;
  }

  if (conversationState.ended) {
    await context.sendActivity("This chat has ended. Send `start` to begin a new coaching chat.");
    return;
  }

  if (!config.waiCoachApiUrl) {
    console.error("WAI Coach API is not configured. Set WAI_COACH_API_URL.");
    await context.sendActivity("Sorry, WAI Coach is not configured yet. Set WAI_COACH_API_URL on the agent.");
    return;
  }

  let activeSessionId = conversationState.sessionId;
  if (
    !conversationState.meetingId ||
    !activeSessionId ||
    !(await sessionIsOpen(activeSessionId))
  ) {
    try {
      activeSessionId = await attachToExistingMeetingSession(context);
      conversationState.sessionId = activeSessionId;
    } catch (error) {
      console.error("WAI Coach ensure session error:", error.message);
      await context.sendActivity(
        `I could not attach to the meeting session. ${error.response?.data?.message || error.message}`
      );
      return;
    }
  }

  try {
    const apiUrl = config.waiCoachApiUrl.replace(/\/$/, "");
    const response = await axios.post(`${apiUrl}/api/sessions/${activeSessionId}/messages`, { message: userText }, { timeout: 30000 });

    const aiReplyText = response.data?.aiMessage?.message;
    if (!aiReplyText) {
      throw new Error("WAI Coach API returned no AI message");
    }

    if (fromSpeech) {
      await context.sendActivity(`I heard: "${userText}"`);
    }
    await context.sendActivity(aiReplyText);
    if (fromSpeech) {
      await sendVoicePracticeCard(
        context,
        "To hear spoken replies and keep talking with the microphone, open Voice practice."
      );
    }

  } catch (error) {
    console.error("WAI Coach backend API error:", error.message);
    if (error.response?.data?.message === "Session is already completed.") {
      conversationState.sessionId = null;
      conversationState.ended = true;
      await context.sendActivity(
        "This meeting session is already completed. Open the meeting feedback from WAI Coach instead of starting a new chat."
      );
      return;
    }
    await context.sendActivity(
      `Sorry, there was a problem contacting the system. ${error.response?.data?.detail || error.response?.data?.message || error.message}`
    );
  }
});

module.exports = {
  agentApp,
  sendProactiveFeedback,
  sendProactiveMeetingChatFeedback,
};