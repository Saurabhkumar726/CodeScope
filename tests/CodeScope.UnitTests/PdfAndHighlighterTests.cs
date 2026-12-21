using CodeScope.Application.Services;
using CodeScope.Contracts.V1;
using System.Text;
using Xunit;

namespace CodeScope.UnitTests;

public class PdfAndHighlighterTests
{
    [Fact]
    public void PdfReportGenerator_ProducesValidPdfHeaderAndFooter()
    {
        var run = new AnalysisRunDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Sample.dll", "abc123", "Completed", "full", "0.1.0",
            "Test summary", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [], new Dictionary<string, string>());

        var bytes = PdfReportGenerator.Generate(run, [], new DependencyGraphDto(run.Id, [], [], []), []);
        var text = Encoding.ASCII.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("%%EOF", text);
        Assert.Contains("CODESCOPE STATIC ANALYSIS REPORT", text);
    }

    [Fact]
    public void CodeSyntaxHighlighter_EscapesHtmlAndHighlightsKeywords()
    {
        var html = CodeSyntaxHighlighter.HighlightToHtml("public class <Foo> { var x = \"hi\"; }", "csharp");
        Assert.Contains("tok-kw", html);
        Assert.Contains("tok-str", html);
        Assert.Contains("&lt;Foo&gt;", html);
        Assert.Contains("line-no", html);
    }
}
