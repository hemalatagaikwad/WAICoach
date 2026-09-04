const config = {
  openAIKey: process.env.OPENAI_API_KEY || process.env.AZURE_OPENAI_API_KEY,
  openAIModelName: process.env.AZURE_OPENAI_MODEL || "gpt-5-mini",
  openAIBaseUrl: process.env.OPENAI_BASE_URL || process.env.AZURE_OPENAI_ENDPOINT,
  waiCoachApiUrl: process.env.WAI_COACH_API_URL,
  waiCoachSessionId: process.env.WAI_COACH_SESSION_ID,
  waiCoachFrontendUrl: process.env.WAI_COACH_FRONTEND_URL,
  teamsTabUrl: process.env.TAB_ENDPOINT || process.env.WAI_COACH_FRONTEND_URL,
  teamsAppId: process.env.TEAMS_APP_ID,
};

module.exports = config;
