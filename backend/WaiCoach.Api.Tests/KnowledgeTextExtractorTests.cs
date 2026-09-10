using System.Text;
using WaiCoach.Api.Services.Knowledge;

namespace WaiCoach.Api.Tests;

public class KnowledgeTextExtractorTests
{
    [Fact]
    public void Extract_PlainText_ReturnsNormalizedContent()
    {
        var bytes = Encoding.UTF8.GetBytes("Acme refunds  ships in 2 days.\r\n\r\n\r\nContact billing.");
        var text = KnowledgeTextExtractor.Extract("policy.txt", bytes);

        Assert.Contains("Acme refunds", text);
        Assert.DoesNotContain("\r\n", text);
        Assert.DoesNotContain("\n\n\n", text);
    }

    [Fact]
    public void Extract_Markdown_KeepsBodyText()
    {
        var bytes = Encoding.UTF8.GetBytes("# Pricing\nEnterprise seats cost $40.");
        var text = KnowledgeTextExtractor.Extract("pricing.md", bytes);

        Assert.Contains("Pricing", text);
        Assert.Contains("$40", text);
    }

    [Fact]
    public void Extract_Html_StripsTagsAndScripts()
    {
        var html = "<html><head><style>p{color:red}</style><script>alert(1)</script></head><body><h1>Warranty</h1><p>12 months &amp; parts.</p></body></html>";
        var text = KnowledgeTextExtractor.Extract("warranty.html", Encoding.UTF8.GetBytes(html));

        Assert.Contains("Warranty", text);
        Assert.Contains("12 months & parts.", text);
        Assert.DoesNotContain("<h1>", text);
        Assert.DoesNotContain("alert", text);
    }

    [Fact]
    public void Extract_UnsupportedType_Throws()
    {
        Assert.Throws<KnowledgeIngestionException>(
            () => KnowledgeTextExtractor.Extract("scan.pdf", Encoding.UTF8.GetBytes("binary")));
    }
}

public class TextChunkerTests
{
    [Fact]
    public void Chunk_ShortText_ReturnsSingleChunk()
    {
        var chunks = TextChunker.Chunk("Hello world.", chunkSizeCharacters: 80, overlapCharacters: 10);
        Assert.Single(chunks);
        Assert.Equal("Hello world.", chunks[0]);
    }

    [Fact]
    public void Chunk_LongText_SplitsWithOverlap()
    {
        var text = string.Join(' ', Enumerable.Range(1, 40).Select(i => $"word{i}"));
        var chunks = TextChunker.Chunk(text, chunkSizeCharacters: 40, overlapCharacters: 8);

        Assert.True(chunks.Count >= 3);
        Assert.All(chunks, chunk => Assert.True(chunk.Length <= 40));
        Assert.Contains(chunks, c => c.Contains("word1"));
        Assert.Contains(chunks, c => c.Contains("word40"));
    }

    [Fact]
    public void Chunk_Empty_ReturnsEmpty()
    {
        Assert.Empty(TextChunker.Chunk("   ", 80, 10));
    }
}
