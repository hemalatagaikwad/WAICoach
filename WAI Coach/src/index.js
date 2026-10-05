require("./proxy");
const express = require("express");
const { startServer } = require("@microsoft/agents-hosting-express");
const { agentApp, sendProactiveFeedback, sendProactiveMeetingChatFeedback } = require("./agent");
const config = require("./config");

startServer(agentApp, {
  beforeListen: (app) => {
    app.use(express.json());
    function authorizeNotification(req, res) {
      if (
        config.notificationSecret &&
        req.get("X-WAI-Coach-Secret") !== config.notificationSecret
      ) {
        res.status(401).json({ message: "Unauthorized" });
        return false;
      }
      return true;
    }

    app.post("/api/proactive-feedback", async (req, res) => {
      if (!authorizeNotification(req, res)) {
        return;
      }

      try {
        const result = await sendProactiveFeedback(req.body);
        res.status(result.delivered ? 202 : 409).json(result);
      } catch (error) {
        console.error("WAI Coach proactive feedback error:", error);
        res.status(500).json({ message: error.message });
      }
    });

    app.post("/api/proactive-meeting-chat-feedback", async (req, res) => {
      if (!authorizeNotification(req, res)) {
        return;
      }

      try {
        const result = await sendProactiveMeetingChatFeedback(req.body);
        res.status(result.delivered ? 202 : 409).json(result);
      } catch (error) {
        console.error("WAI Coach proactive meeting chat feedback error:", error);
        res.status(500).json({ message: error.message });
      }
    });
  },
});
