using System.Text.RegularExpressions;

namespace WaiCoach.Api.Services.Knowledge;

public static class KnowledgeTextExtractor
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt",
        ".md",
        ".markdown",
        ".html",
        ".htm"
    };

    public static bool IsSupported(string fileName)
    {
        var extension = Path.GetExtension(fileName ?? string.Empty);
        return SupportedExtensions.Contains(extension);
    }

    public static string Extract(string fileName, Stream content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(content);

        if (!IsSupported(fileName))
        {
            throw new KnowledgeIngestionException(
                $"Unsupported file type '{Path.GetExtension(fileName)}'. Upload .txt, .md, or .html for this milestone.");
        }

        using var reader = new StreamReader(content, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var text = reader.ReadToEnd();
        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".html", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".htm", StringComparison.OrdinalIgnoreCase))
        {
            return StripHtml(text);
        }

        return NormalizeWhitespace(text);
    }

    public static string Extract(string fileName, byte[] bytes)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        return Extract(fileName, stream);
    }

    internal static string StripHtml(string html)
    {
        var withoutScripts = Regex.Replace(
            html,
            @"<(script|style)[^>]*>.*?</\1>",
            " ",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var withoutTags = Regex.Replace(withoutScripts, @"<[^>]+>", " ");
        return NormalizeWhitespace(System.Net.WebUtility.HtmlDecode(withoutTags));
    }

    internal static string NormalizeWhitespace(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var collapsed = Regex.Replace(text.Replace("\r\n", "\n"), @"[ \t]+\n", "\n");
        collapsed = Regex.Replace(collapsed, @"\n{3,}", "\n\n");
        return collapsed.Trim();
    }
}

public static class TextChunker
{
    public static IReadOnlyList<string> Chunk(string text, int chunkSizeCharacters, int overlapCharacters)
    {
        if (chunkSizeCharacters <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSizeCharacters));
        }

        if (overlapCharacters < 0 || overlapCharacters >= chunkSizeCharacters)
        {
            throw new ArgumentOutOfRangeException(nameof(overlapCharacters));
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return Array.Empty<string>();
        }

        var normalized = KnowledgeTextExtractor.NormalizeWhitespace(text);
        if (normalized.Length <= chunkSizeCharacters)
        {
            return new[] { normalized };
        }

        var chunks = new List<string>();
        var start = 0;
        while (start < normalized.Length)
        {
            var remaining = normalized.Length - start;
            var length = Math.Min(chunkSizeCharacters, remaining);
            if (start + length < normalized.Length)
            {
                var window = normalized.AsSpan(start, length);
                var lastBreak = LastBreak(window);
                if (lastBreak > chunkSizeCharacters / 4)
                {
                    length = lastBreak;
                }
            }

            var chunk = normalized.Substring(start, length).Trim();
            if (chunk.Length > 0)
            {
                chunks.Add(chunk);
            }

            if (start + length >= normalized.Length)
            {
                break;
            }

            start += Math.Max(1, length - overlapCharacters);
        }

        return chunks;
    }

    private static int LastBreak(ReadOnlySpan<char> window)
    {
        for (var i = window.Length - 1; i >= 0; i--)
        {
            if (window[i] is '\n' or '.' or '!' or '?' or ';' || char.IsWhiteSpace(window[i]))
            {
                return i + 1;
            }
        }

        return window.Length;
    }
}

public sealed class KnowledgeIngestionException : InvalidOperationException
{
    public KnowledgeIngestionException(string message) : base(message)
    {
    }

    public KnowledgeIngestionException(string message, Exception inner) : base(message, inner)
    {
    }
}
