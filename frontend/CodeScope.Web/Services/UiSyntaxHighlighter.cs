using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeScope.Web.Services;

public static partial class UiSyntaxHighlighter
{
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "public", "private", "protected", "internal", "static", "sealed", "abstract", "virtual",
        "override", "async", "await", "class", "interface", "struct", "record", "enum", "namespace",
        "using", "return", "new", "var", "if", "else", "for", "foreach", "while", "switch", "case",
        "break", "continue", "try", "catch", "finally", "throw", "true", "false", "null", "void",
        "string", "int", "long", "bool", "double", "float", "decimal", "byte", "char", "object",
        "readonly", "const", "this", "base", "get", "set", "init", "required", "Task", "Guid"
    };

    public static string ToHighlightedHtml(string code, string language)
    {
        if (string.IsNullOrEmpty(code)) return string.Empty;
        var lines = code.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder(code.Length * 2);
        for (var i = 0; i < lines.Length; i++)
        {
            var encoded = WebUtility.HtmlEncode(lines[i]);
            var colored = language.Equals("csharp", StringComparison.OrdinalIgnoreCase)
                ? HighlightCSharp(encoded)
                : language.Equals("il", StringComparison.OrdinalIgnoreCase)
                    ? HighlightIl(encoded)
                    : encoded;
            sb.Append($"<div class=\"code-line\"><span class=\"line-no\">{i + 1}</span><span class=\"line-src\">{colored}</span></div>");
        }
        return sb.ToString();
    }

    private static string HighlightCSharp(string encoded)
    {
        if (encoded.TrimStart().StartsWith("//", StringComparison.Ordinal))
            return $"<span class=\"tok-comment\">{encoded}</span>";
        var withStr = StrRegex().Replace(encoded, m => $"<span class=\"tok-str\">{m.Value}</span>");
        return WordRegex().Replace(withStr, m =>
        {
            var lt = withStr.LastIndexOf('<', m.Index);
            var gt = withStr.LastIndexOf('>', m.Index);
            if (lt > gt) return m.Value;
            return Keywords.Contains(m.Value) ? $"<span class=\"tok-kw\">{m.Value}</span>" : m.Value;
        });
    }

    private static string HighlightIl(string encoded) =>
        encoded.TrimStart().StartsWith("//", StringComparison.Ordinal)
            ? $"<span class=\"tok-comment\">{encoded}</span>"
            : IlRegex().Replace(encoded, m => $"<span class=\"tok-kw\">{m.Value}</span>");

    [GeneratedRegex("&quot;.*?&quot;")]
    private static partial Regex StrRegex();

    [GeneratedRegex(@"\b[A-Za-z_][A-Za-z0-9_]*\b")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"\.[a-z][a-z0-9_]*|\bIL_[0-9A-Fa-f]{4}\b")]
    private static partial Regex IlRegex();
}
