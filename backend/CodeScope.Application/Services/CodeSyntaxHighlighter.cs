using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeScope.Application.Services;

public static partial class CodeSyntaxHighlighter
{
    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "sealed", "abstract", "virtual",
        "override", "async", "await", "class", "interface", "struct", "record", "enum", "namespace",
        "using", "return", "new", "var", "if", "else", "for", "foreach", "while", "switch", "case",
        "break", "continue", "try", "catch", "finally", "throw", "true", "false", "null", "void",
        "string", "int", "long", "bool", "double", "float", "decimal", "byte", "char", "object",
        "readonly", "const", "this", "base", "get", "set", "init", "required", "in", "out", "ref",
        "Task", "Guid", "DateTimeOffset", "CancellationToken"
    };

    public static string HighlightToHtml(string code, string language)
    {
        if (string.IsNullOrEmpty(code))
            return string.Empty;

        var lines = code.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(code.Length * 2);

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNo = i + 1;
            var encoded = WebUtility.HtmlEncode(lines[i]);
            var highlighted = language.Equals("csharp", StringComparison.OrdinalIgnoreCase)
                ? HighlightCSharpLine(encoded)
                : language.Equals("il", StringComparison.OrdinalIgnoreCase)
                    ? HighlightIlLine(encoded)
                    : encoded;

            sb.Append($"<div class=\"code-line\"><span class=\"line-no\">{lineNo}</span><span class=\"line-src\">{highlighted}</span></div>");
        }

        return sb.ToString();
    }

    private static string HighlightCSharpLine(string encodedLine)
    {
        var trimmed = encodedLine.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
            return $"<span class=\"tok-comment\">{encodedLine}</span>";

        // Highlight string literals first, then keywords outside spans
        var result = StringLiteralRegex().Replace(encodedLine, m => $"<span class=\"tok-str\">{m.Value}</span>");
        return WordRegex().Replace(result, m =>
        {
            if (m.Value is "span" or "class" && result.IndexOf("<span", StringComparison.Ordinal) >= 0)
            {
                // Avoid coloring HTML tag attributes
                var idx = m.Index;
                var lastLt = result.LastIndexOf('<', idx);
                var lastGt = result.LastIndexOf('>', idx);
                if (lastLt > lastGt) return m.Value;
            }
            var beforeLt = result.LastIndexOf('<', m.Index);
            var beforeGt = result.LastIndexOf('>', m.Index);
            if (beforeLt > beforeGt) return m.Value;

            return CSharpKeywords.Contains(m.Value)
                ? $"<span class=\"tok-kw\">{m.Value}</span>"
                : m.Value;
        });
    }

    private static string HighlightIlLine(string encodedLine)
    {
        var trimmed = encodedLine.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
            return $"<span class=\"tok-comment\">{encodedLine}</span>";

        return IlDirectiveRegex().Replace(encodedLine, m => $"<span class=\"tok-kw\">{m.Value}</span>");
    }

    [GeneratedRegex("&quot;.*?&quot;")]
    private static partial Regex StringLiteralRegex();

    [GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\b")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"\.[a-z][a-z0-9_]*|\bIL_[0-9A-Fa-f]{4}\b")]
    private static partial Regex IlDirectiveRegex();
}
