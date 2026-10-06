using System.Net;
using System.Text;
using WaiCoach.Api.DTOs;

namespace WaiCoach.Api.Services;

internal static class MeetingChatHtmlBuilder
{
    internal const int MaxHtmlMessageLength = 12000;

    public static string BuildFeedbackHtml(
        PostMeetingFeedbackContext context,
        string webFeedbackUrl,
        string teamsFeedbackUrl)
    {
        var feedback = context.Feedback;
        var title = string.IsNullOrWhiteSpace(context.MeetingTitle)
            ? "your coaching session"
            : WebUtility.HtmlEncode(context.MeetingTitle.Trim());

        var sb = new StringBuilder();
        sb.Append("<p><strong>WAI Coach feedback is ready</strong> for ");
        sb.Append(title);
        sb.Append(".</p>");
        sb.Append("<p>Score: <strong>");
        sb.Append(feedback.OverallScore);
        sb.Append("/100</strong> · Sentiment: ");
        sb.Append(WebUtility.HtmlEncode(feedback.CustomerSentiment));
        sb.Append("</p>");
        sb.Append("<p><a href=\"");
        sb.Append(WebUtility.HtmlEncode(webFeedbackUrl));
        sb.Append("\">View feedback in browser</a><br/>");
        sb.Append("<a href=\"");
        sb.Append(WebUtility.HtmlEncode(teamsFeedbackUrl));
        sb.Append("\">View feedback in Teams</a></p>");
        return sb.ToString();
    }

    public static IReadOnlyList<string> BuildTranscriptHtmlMessages(
        IReadOnlyList<MessageDto> lines,
        string? scenarioName)
    {
        if (lines.Count == 0)
        {
            return Array.Empty<string>();
        }

        var body = new StringBuilder();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line.Message))
            {
                continue;
            }

            if (body.Length > 0)
            {
                body.Append("<br/><br/>");
            }

            body.Append("<p><strong>");
            body.Append(WebUtility.HtmlEncode(FormatSpeaker(line.SenderType, scenarioName)));
            body.Append("</strong><br/>");
            body.Append(WebUtility.HtmlEncode(line.Message.Trim()));
            body.Append("</p>");
        }

        if (body.Length == 0)
        {
            return Array.Empty<string>();
        }

        var chunks = ChunkHtml(body.ToString(), MaxHtmlMessageLength);
        var messages = new List<string>(chunks.Count);
        for (var i = 0; i < chunks.Count; i++)
        {
            var heading = chunks.Count == 1
                ? "Session transcript"
                : $"Session transcript (part {i + 1}/{chunks.Count})";
            messages.Add($"<p><strong>{heading}</strong></p>{chunks[i]}");
        }

        return messages;
    }

    private static string FormatSpeaker(string senderType, string? scenarioName)
    {
        if (string.Equals(senderType, "User", StringComparison.OrdinalIgnoreCase))
        {
            return "You";
        }

        return string.IsNullOrWhiteSpace(scenarioName)
            ? "Coach"
            : $"Coach ({scenarioName.Trim()})";
    }

    private static IReadOnlyList<string> ChunkHtml(string html, int maxLen)
    {
        if (html.Length <= maxLen)
        {
            return [html];
        }

        var chunks = new List<string>();
        var start = 0;
        while (start < html.Length)
        {
            var end = Math.Min(start + maxLen, html.Length);
            if (end < html.Length)
            {
                var slice = html[start..end];
                var lastBreak = slice.LastIndexOf("<br/><br/>", StringComparison.Ordinal);
                if (lastBreak > maxLen / 3)
                {
                    end = start + lastBreak + 10;
                }
            }

            var chunk = html[start..end].Trim();
            if (chunk.Length > 0)
            {
                chunks.Add(chunk);
            }

            start = end;
        }

        return chunks;
    }
}
