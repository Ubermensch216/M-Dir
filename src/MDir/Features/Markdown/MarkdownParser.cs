using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MDir.Localization;

namespace MDir.Features.Markdown;

/// <summary>An entry in the Markdown document's table of contents (benchmarked from M-md <c>TocItem</c>).</summary>
internal sealed record MarkdownTocItem(int Level, string Slug, string Text, int Line);

/// <summary>Word, character, line count and estimated reading time (benchmarked from M-md <c>RenderStats</c>).</summary>
internal sealed record MarkdownStats(int Words, int Chars, int Lines, int Minutes);

/// <summary>The parsed body HTML, TOC, metadata, and statistics of a Markdown document.</summary>
internal sealed record MarkdownParsed(
    string BodyHtml,
    IReadOnlyList<MarkdownTocItem> Toc,
    IReadOnlyList<(string Key, string Value)> FrontMatter,
    string? Title,
    MarkdownStats Stats,
    bool HasMath,
    bool HasMermaid);

/// <summary>
/// Zero-dependency Markdown → safe HTML parser benchmarked from M-md (<c>src/render/pipeline.ts</c>,
/// <c>src/render/sanitize.ts</c>, <c>src/ui/enhance.ts</c>, <c>src/path.ts</c>):
/// YAML Front Matter, ATX/Setext headings with GitHub-compatible slugs &amp; TOC, GitHub Alerts
/// (<c>&gt; [!NOTE]</c>/<c>TIP</c>/<c>IMPORTANT</c>/<c>WARNING</c>/<c>CAUTION</c>), GFM tables with
/// alignment, task lists, nested lists, blockquotes, fenced/indented code blocks with language headers
/// &amp; syntax highlighting, LaTeX math (<c>$...$</c>, <c>$$...$$</c>), Mermaid SVG diagrams, footnotes,
/// emoji shortcodes, autolinks, relative image resolution, and strict HTML/URL sanitization.
/// </summary>
internal static partial class MarkdownParser
{
    public const string IdPrefix = "user-content-";

    private static readonly Dictionary<string, (string CssClass, string KoreanTitle, string SvgPath)> Alerts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NOTE"] = ("markdown-alert-note", "참고",
            "M0 8a8 8 0 1 1 16 0A8 8 0 0 1 0 8Zm8-6.5a6.5 6.5 0 1 0 0 13 6.5 6.5 0 0 0 0-13ZM6.5 7.75A.75.75 0 0 1 7.25 7h1a.75.75 0 0 1 .75.75v2.75h.25a.75.75 0 0 1 0 1.5h-2a.75.75 0 0 1 0-1.5h.25v-2h-.25a.75.75 0 0 1-.75-.75ZM8 6a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z"),
        ["TIP"] = ("markdown-alert-tip", "팁",
            "M8 1.5c-2.363 0-4 1.69-4 3.75 0 .984.424 1.625.984 2.304l.214.253c.223.264.47.556.673.848.284.411.537.896.621 1.49a.75.75 0 0 1-1.484.211c-.04-.282-.163-.547-.37-.847a8.456 8.456 0 0 0-.542-.68c-.084-.1-.173-.205-.268-.32C3.201 7.75 2.5 6.766 2.5 5.25 2.5 2.31 4.863 0 8 0s5.5 2.31 5.5 5.25c0 1.516-.701 2.5-1.328 3.259-.095.115-.184.22-.268.319-.207.245-.383.453-.541.681-.208.3-.33.565-.37.847a.751.751 0 0 1-1.485-.212c.084-.593.337-1.078.621-1.489.203-.292.45-.584.673-.848.075-.088.147-.173.213-.253.561-.679.985-1.32.985-2.304 0-2.06-1.637-3.75-4-3.75ZM5.75 12h4.5a.75.75 0 0 1 0 1.5h-4.5a.75.75 0 0 1 0-1.5ZM6 15.25a.75.75 0 0 1 .75-.75h2.5a.75.75 0 0 1 0 1.5h-2.5a.75.75 0 0 1-.75-.75Z"),
        ["IMPORTANT"] = ("markdown-alert-important", "중요",
            "M0 1.75C0 .784.784 0 1.75 0h12.5C15.216 0 16 .784 16 1.75v9.5A1.75 1.75 0 0 1 14.25 13H8.06l-2.573 2.573A1.458 1.458 0 0 1 3 14.543V13H1.75A1.75 1.75 0 0 1 0 11.25Zm1.75-.25a.25.25 0 0 0-.25.25v9.5c0 .138.112.25.25.25h2a.75.75 0 0 1 .75.75v2.19l2.72-2.72a.749.749 0 0 1 .53-.22h6.5a.25.25 0 0 0 .25-.25v-9.5a.25.25 0 0 0-.25-.25Zm7 2.25v2.5a.75.75 0 0 1-1.5 0v-2.5a.75.75 0 0 1 1.5 0ZM9 9a1 1 0 1 1-2 0 1 1 0 0 1 2 0Z"),
        ["WARNING"] = ("markdown-alert-warning", "주의",
            "M6.457 1.047c.659-1.234 2.427-1.234 3.086 0l6.082 11.378A1.75 1.75 0 0 1 14.082 15H1.918a1.75 1.75 0 0 1-1.543-2.575Zm1.763.707a.25.25 0 0 0-.44 0L1.698 13.132a.25.25 0 0 0 .22.368h12.164a.25.25 0 0 0 .22-.368Zm.53 3.996v2.5a.75.75 0 0 1-1.5 0v-2.5a.75.75 0 0 1 1.5 0ZM9 11a1 1 0 1 1-2 0 1 1 0 0 1 2 0Z"),
        ["CAUTION"] = ("markdown-alert-caution", "경고",
            "M4.47.22A.749.749 0 0 1 5 0h6c.199 0 .389.079.53.22l4.25 4.25c.141.14.22.331.22.53v6a.749.749 0 0 1-.22.53l-4.25 4.25A.749.749 0 0 1 11 16H5a.749.749 0 0 1-.53-.22L.22 11.53A.749.749 0 0 1 0 11V5c0-.199.079-.389.22-.53Zm.84 1.28L1.5 5.31v5.38l3.81 3.81h5.38l3.81-3.81V5.31L10.69 1.5ZM8 4a.75.75 0 0 1 .75.75v3.5a.75.75 0 0 1-1.5 0v-3.5A.75.75 0 0 1 8 4Zm0 8a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z"),
    };

    private static readonly Dictionary<string, string> Emojis = new(StringComparer.OrdinalIgnoreCase)
    {
        ["smile"] = "😄", ["grinning"] = "😀", ["joy"] = "😂", ["wink"] = "😉", ["blush"] = "😊",
        ["thinking"] = "🤔", ["sunglasses"] = "😎", ["thumbsup"] = "👍", ["+1"] = "👍", ["thumbsdown"] = "👎", ["-1"] = "👎",
        ["clap"] = "👏", ["wave"] = "👋", ["ok_hand"] = "👌", ["pray"] = "🙏", ["muscle"] = "💪",
        ["heart"] = "❤️", ["star"] = "⭐", ["sparkles"] = "✨", ["fire"] = "🔥", ["zap"] = "⚡",
        ["rocket"] = "🚀", ["tada"] = "🎉", ["trophy"] = "🏆", ["bulb"] = "💡", ["memo"] = "📝",
        ["book"] = "📖", ["books"] = "📚", ["bookmark"] = "🔖", ["pushpin"] = "📌", ["link"] = "🔗",
        ["check"] = "✔️", ["white_check_mark"] = "✅", ["heavy_check_mark"] = "✔️", ["x"] = "❌",
        ["warning"] = "⚠️", ["no_entry"] = "⛔", ["stop_sign"] = "🛑", ["information_source"] = "ℹ️", ["info"] = "ℹ️",
        ["question"] = "❓", ["exclamation"] = "❗", ["bangbang"] = "‼️", ["bug"] = "🐛", ["wrench"] = "🔧",
        ["hammer"] = "🔨", ["gear"] = "⚙️", ["lock"] = "🔒", ["unlock"] = "🔓", ["key"] = "🔑",
        ["mag"] = "🔍", ["eyes"] = "👀", ["computer"] = "💻", ["keyboard"] = "⌨️", ["package"] = "📦",
        ["folder"] = "📁", ["file_folder"] = "📁", ["open_file_folder"] = "📂", ["page_facing_up"] = "📄",
        ["clipboard"] = "📋", ["calendar"] = "📅", ["clock"] = "🕒", ["hourglass"] = "⏳", ["bell"] = "🔔",
        ["speech_balloon"] = "💬", ["loudspeaker"] = "📢", ["email"] = "📧", ["inbox_tray"] = "📥", ["outbox_tray"] = "📤",
        ["arrow_right"] = "➡️", ["arrow_left"] = "⬅️", ["arrow_up"] = "⬆️", ["arrow_down"] = "⬇️",
        ["green_circle"] = "🟢", ["yellow_circle"] = "🟡", ["red_circle"] = "🔴", ["blue_circle"] = "🔵",
    };

    private static readonly HashSet<string> AllowedHtmlTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "b", "blockquote", "br", "caption", "cite", "code", "col", "colgroup",
        "dd", "del", "details", "div", "dl", "dt", "em", "figcaption", "figure",
        "h1", "h2", "h3", "h4", "h5", "h6", "hr", "i", "img", "ins", "kbd",
        "li", "mark", "ol", "p", "pre", "q", "rp", "rt", "ruby", "s", "samp",
        "section", "small", "span", "strong", "sub", "summary", "sup",
        "table", "tbody", "td", "tfoot", "th", "thead", "tr", "u", "ul", "var", "wbr",
    };

    private static readonly HashSet<string> ForbiddenHtmlBlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "iframe", "object", "embed", "form", "textarea", "select", "option", "button", "dialog", "base", "link", "meta",
    };

    /// <summary>Computes word, character, line count and estimated reading minutes (benchmarked from M-md <c>computeStats</c>).</summary>
    public static MarkdownStats ComputeStats(string source)
    {
        string plain = FencedCodeStripRegex().Replace(source, " ");
        int words = WordRegex().Matches(plain).Count;
        int chars = 0;
        foreach (char c in plain)
        {
            if (!char.IsWhiteSpace(c))
                chars++;
        }

        int lines = source.Length == 0 ? 1 : source.Split('\n').Length;
        int minutes = Math.Max(1, (int)Math.Round(words / 220.0, MidpointRounding.AwayFromZero));
        return new MarkdownStats(words, chars, lines, minutes);
    }

    /// <summary>Extracts YAML Front Matter from the top of a Markdown document.</summary>
    public static (string Body, List<(string Key, string Value)> Meta, int LineOffset) ExtractFrontMatter(string source)
    {
        string normalized = source.TrimStart('\uFEFF').Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        Match m = FrontMatterRegex().Match(normalized);
        if (!m.Success)
            return (normalized, [], 0);

        List<(string Key, string Value)> entries = ParseSimpleYaml(m.Groups[1].Value);
        if (entries.Count == 0)
            return (normalized, [], 0);

        int lineOffset = m.Value.Count(c => c == '\n');
        return (normalized[m.Length..], entries, lineOffset);
    }

    private static List<(string Key, string Value)> ParseSimpleYaml(string yaml)
    {
        var result = new List<(string Key, string Value)>();
        string[] lines = yaml.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string raw = lines[i];
            string trimmed = raw.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                continue;

            if (char.IsWhiteSpace(raw[0]))
                continue;

            int colon = raw.IndexOf(':');
            if (colon <= 0)
                return [];

            string key = raw[..colon].Trim().Trim('"', '\'');
            if (key.Length == 0)
                return [];

            string rest = raw[(colon + 1)..].Trim();
            if (rest.Length == 0)
            {
                // Multi-line YAML sequence or indented block
                var items = new List<string>();
                while (i + 1 < lines.Length)
                {
                    string next = lines[i + 1];
                    string nextTrim = next.Trim();
                    if (nextTrim.Length == 0)
                    {
                        i++;
                        continue;
                    }

                    if (!char.IsWhiteSpace(next[0]) && !nextTrim.StartsWith("- ", StringComparison.Ordinal))
                        break;

                    i++;
                    if (nextTrim.StartsWith("- ", StringComparison.Ordinal))
                        items.Add(UnquoteYaml(nextTrim[2..].Trim()));
                    else
                        items.Add(UnquoteYaml(nextTrim));
                }

                result.Add((key, string.Join(", ", items)));
            }
            else if (rest.StartsWith('[') && rest.EndsWith(']'))
            {
                string inner = rest[1..^1];
                IEnumerable<string> items = inner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(UnquoteYaml);
                result.Add((key, string.Join(", ", items)));
            }
            else
            {
                result.Add((key, UnquoteYaml(rest)));
            }
        }

        return result;
    }

    private static string UnquoteYaml(string s)
    {
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '\'' && s[^1] == '\'')))
            return s[1..^1];
        return s;
    }

    /// <summary>Parses <paramref name="source"/> into safe HTML, TOC entries, Front Matter, and stats.</summary>
    public static MarkdownParsed Parse(string source, string? baseDirectory, MarkdownMermaid.Palette mermaidPalette)
    {
        MarkdownStats stats = ComputeStats(source);
        (string body, List<(string Key, string Value)> meta, int lineOffset) = ExtractFrontMatter(source);
        var ctx = new ParseContext(baseDirectory, mermaidPalette);
        string[] lines = body.Split('\n');
        List<string> cleaned = ctx.ExtractDefinitions(lines);

        var html = new StringBuilder(Math.Max(1024, body.Length * 2));
        if (meta.Count > 0)
        {
            html.Append("<div class=\"frontmatter\"><div class=\"frontmatter-title\">").Append(WebUtility.HtmlEncode(Loc.T("문서 정보"))).Append("</div><table>");
            foreach ((string k, string v) in meta)
                html.Append("<tr><th>").Append(WebUtility.HtmlEncode(k)).Append("</th><td>").Append(WebUtility.HtmlEncode(v)).Append("</td></tr>");
            html.Append("</table></div>\n");
        }

        ctx.RenderBlocks(cleaned, 0, cleaned.Count, lineOffset, html);
        ctx.RenderFootnotes(html);

        string? metaTitle = meta.FirstOrDefault(e => string.Equals(e.Key, "title", StringComparison.OrdinalIgnoreCase)).Value;
        string? title = !string.IsNullOrWhiteSpace(metaTitle)
            ? metaTitle
            : ctx.Toc.FirstOrDefault(t => t.Level == 1)?.Text;

        return new MarkdownParsed(
            html.ToString(),
            ctx.Toc,
            meta,
            title,
            stats,
            ctx.HasMath,
            ctx.HasMermaid);
    }

    /// <summary>GitHub-compatible heading slugger (matching M-md's <c>github-slugger</c>).</summary>
    internal static string Slugify(string heading, Dictionary<string, int> counts)
    {
        var sb = new StringBuilder(heading.Length);
        foreach (char c in heading.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
                sb.Append(c);
            else if (c == ' ')
                sb.Append('-');
        }

        string slug = sb.Length > 0 ? sb.ToString() : "section";
        if (counts.TryGetValue(slug, out int seen))
        {
            counts[slug] = seen + 1;
            return $"{slug}-{seen}";
        }

        counts[slug] = 1;
        return slug;
    }

    /// <summary>Resolves a relative image path against the Markdown file's folder (matching M-md <c>resolveRef</c>).</summary>
    internal static (string? Url, string? BrokenReason) ResolveImageSource(string rawSrc, string? baseDir)
    {
        string raw = rawSrc.Trim();
        if (raw.Length == 0)
            return (null, Loc.T("이미지를 찾을 수 없습니다: "));

        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            return (raw, null);
        }

        if (HasUriScheme(raw) && !raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return (null, Loc.T("지원하지 않는 이미지 주소입니다"));

        if (string.IsNullOrEmpty(baseDir))
            return (null, Loc.F("이미지를 찾을 수 없습니다: {0}", raw));

        string candidate;
        if (raw.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri? fileUri) || !fileUri.IsFile)
                return (null, Loc.T("지원하지 않는 이미지 주소입니다"));
            candidate = fileUri.LocalPath;
        }
        else
        {
            string decoded = SafeDecodeUri(raw);
            int queryOrHash = decoded.IndexOfAny(['?', '#']);
            if (queryOrHash >= 0)
                decoded = decoded[..queryOrHash];

            string rel = decoded.Replace('/', '\\');
            try
            {
                candidate = Path.IsPathRooted(rel) ? Path.GetFullPath(rel) : Path.GetFullPath(Path.Combine(baseDir, rel));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return (null, Loc.F("이미지를 찾을 수 없습니다: {0}", raw));
            }
        }

        if (File.Exists(candidate))
            return (new Uri(candidate).AbsoluteUri, null);

        return (null, Loc.F("이미지를 찾을 수 없습니다: {0}", candidate));
    }

    internal static bool HasUriScheme(string href)
    {
        Match m = UriSchemeRegex().Match(href);
        return m.Success && m.Groups[1].Length > 1;
    }

    private static string SafeDecodeUri(string s)
    {
        try
        {
            return Uri.UnescapeDataString(s);
        }
        catch (UriFormatException)
        {
            return s;
        }
    }

    private sealed class ParseContext(string? baseDir, MarkdownMermaid.Palette mermaidPalette)
    {
        private readonly Dictionary<string, (string Url, string Title)> _linkDefs = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _footnoteDefs = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _usedFootnotes = [];
        private readonly Dictionary<string, int> _footnoteNumbers = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _slugCounts = new(StringComparer.Ordinal);

        public List<MarkdownTocItem> Toc { get; } = [];
        public bool HasMath { get; private set; }
        public bool HasMermaid { get; private set; }

        /// <summary>Extracts reference link definitions and footnote definitions outside fenced code blocks.</summary>
        public List<string> ExtractDefinitions(string[] lines)
        {
            var output = new List<string>(lines.Length);
            bool inFence = false;
            char fenceChar = '\0';
            int fenceLen = 0;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (IsFenceLine(line, out char fc, out int fl, out _))
                {
                    if (!inFence)
                    {
                        inFence = true;
                        fenceChar = fc;
                        fenceLen = fl;
                    }
                    else if (fc == fenceChar && fl >= fenceLen && line.Trim().TrimStart(fc).Length == 0)
                    {
                        inFence = false;
                    }

                    output.Add(line);
                    continue;
                }

                if (inFence)
                {
                    output.Add(line);
                    continue;
                }

                // Footnote definition: [^id]: text (with optional indented continuation lines)
                Match fn = FootnoteDefRegex().Match(line);
                if (fn.Success)
                {
                    string id = fn.Groups[1].Value;
                    var defLines = new List<string> { fn.Groups[2].Value };
                    while (i + 1 < lines.Length)
                    {
                        string next = lines[i + 1];
                        if (next.StartsWith("    ", StringComparison.Ordinal) || next.StartsWith('\t'))
                        {
                            defLines.Add(next.StartsWith('\t') ? next[1..] : next[4..]);
                            i++;
                        }
                        else if (string.IsNullOrWhiteSpace(next) && i + 2 < lines.Length && (lines[i + 2].StartsWith("    ", StringComparison.Ordinal) || lines[i + 2].StartsWith('\t')))
                        {
                            defLines.Add(string.Empty);
                            i++;
                        }
                        else
                        {
                            break;
                        }
                    }

                    _footnoteDefs[id] = string.Join('\n', defLines);
                    output.Add(string.Empty);
                    continue;
                }

                // Link reference definition: [label]: url "title"
                Match ld = LinkDefRegex().Match(line);
                if (ld.Success)
                {
                    string label = NormalizeLinkLabel(ld.Groups[1].Value);
                    string url = ld.Groups[2].Value.Trim();
                    if (url.StartsWith('<') && url.EndsWith('>'))
                        url = url[1..^1];
                    string title = ld.Groups[3].Success ? ld.Groups[3].Value : string.Empty;
                    _linkDefs.TryAdd(label, (url, title));
                    output.Add(string.Empty);
                    continue;
                }

                output.Add(line);
            }

            return output;
        }

        public void RenderBlocks(IReadOnlyList<string> lines, int start, int end, int lineOffset, StringBuilder sb)
        {
            int i = start;
            while (i < end)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line))
                {
                    i++;
                    continue;
                }

                // 1. Fenced code block (``` or ~~~)
                if (IsFenceLine(line, out char fenceChar, out int fenceLen, out string info))
                {
                    int bodyStart = i + 1;
                    int j = bodyStart;
                    while (j < end)
                    {
                        string candidate = lines[j].Trim();
                        if (candidate.Length >= fenceLen && candidate.All(c => c == fenceChar))
                            break;
                        j++;
                    }

                    string code = string.Join('\n', Slice(lines, bodyStart, j));
                    RenderFencedBlock(code, info, sb);
                    i = j < end ? j + 1 : end;
                    continue;
                }

                // 2. Display math block $$ ... $$
                string trimmed = line.Trim();
                if (trimmed.StartsWith("$$", StringComparison.Ordinal))
                {
                    HasMath = true;
                    if (trimmed.Length >= 4 && trimmed.EndsWith("$$", StringComparison.Ordinal))
                    {
                        sb.Append(MarkdownMath.RenderDisplay(trimmed[2..^2]));
                        i++;
                        continue;
                    }

                    var mathLines = new List<string>();
                    string firstRest = trimmed[2..];
                    if (firstRest.Length > 0)
                        mathLines.Add(firstRest);
                    int j = i + 1;
                    while (j < end)
                    {
                        string t = lines[j].Trim();
                        if (t.EndsWith("$$", StringComparison.Ordinal))
                        {
                            string before = t[..^2];
                            if (before.Length > 0)
                                mathLines.Add(before);
                            j++;
                            break;
                        }

                        mathLines.Add(lines[j]);
                        j++;
                    }

                    sb.Append(MarkdownMath.RenderDisplay(string.Join('\n', mathLines)));
                    i = j;
                    continue;
                }

                // 3. ATX Heading (# .. ######)
                Match atx = AtxHeadingRegex().Match(line);
                if (atx.Success)
                {
                    int level = atx.Groups[1].Length;
                    string content = StripClosingHashes(atx.Groups[2].Value.Trim());
                    RenderHeading(level, content, lineOffset + i + 1, sb);
                    i++;
                    continue;
                }

                // 4. Horizontal rule (---, ***, ___)
                if (IsHorizontalRule(line))
                {
                    sb.Append("<hr>\n");
                    i++;
                    continue;
                }

                // 5. Blockquote & GitHub Alerts (> ...)
                if (IsBlockquoteLine(line))
                {
                    int j = i;
                    var quoteLines = new List<string>();
                    while (j < end && (IsBlockquoteLine(lines[j]) || (quoteLines.Count > 0 && !string.IsNullOrWhiteSpace(lines[j]) && !StartsOtherBlock(lines, j, end))))
                    {
                        quoteLines.Add(StripBlockquotePrefix(lines[j]));
                        j++;
                    }

                    RenderBlockquoteOrAlert(quoteLines, lineOffset + i, sb);
                    i = j;
                    continue;
                }

                // 6. GFM Pipe Table
                if (i + 1 < end && TryParseTableSeparator(lines[i + 1], out List<string> alignments) && LooksLikeTableRow(line))
                {
                    int j = i + 2;
                    var rows = new List<List<string>>();
                    while (j < end && !string.IsNullOrWhiteSpace(lines[j]) && lines[j].Contains('|'))
                    {
                        rows.Add(SplitTableRow(lines[j]));
                        j++;
                    }

                    RenderTable(SplitTableRow(line), alignments, rows, sb);
                    i = j;
                    continue;
                }

                // 7. Unordered / Ordered / Task List
                if (TryMatchListItem(line, out bool ordered, out int startNum, out int indent, out _))
                {
                    i = RenderList(lines, i, end, ordered, startNum, indent, lineOffset, sb);
                    continue;
                }

                // 8. Indented code block (4 spaces or tab)
                if (line.StartsWith("    ", StringComparison.Ordinal) || line.StartsWith('\t'))
                {
                    var codeLines = new List<string>();
                    int j = i;
                    while (j < end)
                    {
                        string l = lines[j];
                        if (l.StartsWith("    ", StringComparison.Ordinal))
                            codeLines.Add(l[4..]);
                        else if (l.StartsWith('\t'))
                            codeLines.Add(l[1..]);
                        else if (string.IsNullOrWhiteSpace(l))
                            codeLines.Add(string.Empty);
                        else
                            break;
                        j++;
                    }

                    while (codeLines.Count > 0 && codeLines[^1].Length == 0)
                        codeLines.RemoveAt(codeLines.Count - 1);
                    RenderFencedBlock(string.Join('\n', codeLines), string.Empty, sb);
                    i = j;
                    continue;
                }

                // 9. Raw HTML block (<details>, <div>, <table>, <!-- comment -->, forbidden tag skip)
                if (trimmed.StartsWith("<!--", StringComparison.Ordinal))
                {
                    int j = i;
                    while (j < end && !lines[j].Contains("-->", StringComparison.Ordinal))
                        j++;
                    i = j < end ? j + 1 : end;
                    continue;
                }

                Match rawOpen = HtmlBlockStartRegex().Match(trimmed);
                if (rawOpen.Success)
                {
                    string tag = rawOpen.Groups[1].Value;
                    if (ForbiddenHtmlBlockTags.Contains(tag))
                    {
                        string closeMarker = $"</{tag}";
                        int j = i;
                        while (j < end && !lines[j].Contains(closeMarker, StringComparison.OrdinalIgnoreCase))
                            j++;
                        i = j < end ? j + 1 : end;
                        continue;
                    }

                    if (tag.Equals("details", StringComparison.OrdinalIgnoreCase) || tag.Equals("div", StringComparison.OrdinalIgnoreCase))
                    {
                        i = RenderRawContainerBlock(lines, i, end, tag, lineOffset, sb);
                        continue;
                    }
                }

                // 10. Setext heading (next line === or ---)
                if (i + 1 < end && SetextUnderlineRegex().IsMatch(lines[i + 1]))
                {
                    int level = lines[i + 1].TrimStart()[0] == '=' ? 1 : 2;
                    RenderHeading(level, trimmed, lineOffset + i + 1, sb);
                    i += 2;
                    continue;
                }

                // 11. Paragraph
                var paraLines = new List<string> { line };
                int p = i + 1;
                while (p < end && !string.IsNullOrWhiteSpace(lines[p]))
                {
                    if (SetextUnderlineRegex().IsMatch(lines[p]))
                    {
                        int level = lines[p].TrimStart()[0] == '=' ? 1 : 2;
                        RenderHeading(level, string.Join(' ', paraLines.Select(l => l.Trim())), lineOffset + i + 1, sb);
                        p++;
                        paraLines.Clear();
                        break;
                    }

                    if (StartsOtherBlock(lines, p, end))
                        break;

                    paraLines.Add(lines[p]);
                    p++;
                }

                if (paraLines.Count > 0)
                {
                    string joined = JoinParagraphLines(paraLines);
                    sb.Append("<p>").Append(RenderInline(joined)).Append("</p>\n");
                }

                i = p;
            }
        }

        private int RenderRawContainerBlock(IReadOnlyList<string> lines, int start, int end, string tag, int lineOffset, StringBuilder sb)
        {
            string openLine = lines[start].Trim();
            string closeTag = $"</{tag}>";

            // Single-line container
            if (openLine.Contains(closeTag, StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(SanitizeInlineHtmlFragment(openLine)).Append('\n');
                return start + 1;
            }

            // Emit sanitized opening tag (and optional <summary>...</summary> on the same or next line)
            int gt = openLine.IndexOf('>');
            string openTag = gt >= 0 ? openLine[..(gt + 1)] : openLine;
            sb.Append(SanitizeSingleTag(openTag)).Append('\n');

            var inner = new List<string>();
            if (gt >= 0 && gt + 1 < openLine.Length)
                inner.Add(openLine[(gt + 1)..]);

            int depth = 1;
            int j = start + 1;
            while (j < end)
            {
                string l = lines[j];
                if (l.Contains($"<{tag}", StringComparison.OrdinalIgnoreCase))
                    depth++;
                if (l.Contains(closeTag, StringComparison.OrdinalIgnoreCase))
                {
                    depth--;
                    if (depth == 0)
                    {
                        int idx = l.IndexOf(closeTag, StringComparison.OrdinalIgnoreCase);
                        if (idx > 0)
                            inner.Add(l[..idx]);
                        j++;
                        break;
                    }
                }

                inner.Add(l);
                j++;
            }

            // Render <summary> line cleanly if present at the top of <details>
            int innerStart = 0;
            while (innerStart < inner.Count && string.IsNullOrWhiteSpace(inner[innerStart]))
                innerStart++;
            if (tag.Equals("details", StringComparison.OrdinalIgnoreCase) && innerStart < inner.Count
                && inner[innerStart].TrimStart().StartsWith("<summary", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(SanitizeInlineHtmlFragment(inner[innerStart].Trim())).Append('\n');
                innerStart++;
            }

            if (innerStart < inner.Count)
                RenderBlocks(inner, innerStart, inner.Count, lineOffset + start + 1, sb);

            sb.Append("</").Append(tag.ToLowerInvariant()).Append(">\n");
            return j;
        }

        private void RenderHeading(int level, string rawText, int lineNumber, StringBuilder sb)
        {
            string plain = StripInlineMarkdown(rawText);
            string slug = Slugify(plain, _slugCounts);
            Toc.Add(new MarkdownTocItem(level, slug, plain, lineNumber));
            string id = IdPrefix + slug;
            sb.Append("<h").Append(level).Append(" id=\"").Append(WebUtility.HtmlEncode(id)).Append("\">");
            sb.Append("<a class=\"header-anchor\" href=\"#").Append(WebUtility.HtmlEncode(slug)).Append("\" aria-hidden=\"true\">#</a>");
            sb.Append(RenderInline(rawText));
            sb.Append("</h").Append(level).Append(">\n");
        }

        private void RenderFencedBlock(string code, string info, StringBuilder sb)
        {
            string langRaw = MarkdownHighlighter.ExtractLangTag(info);
            string langLower = langRaw.ToLowerInvariant();

            if (langLower == "mermaid")
            {
                HasMermaid = true;
                sb.Append(MarkdownMermaid.Render(code, mermaidPalette));
                return;
            }

            if (langLower is "math" or "latex" or "katex")
            {
                HasMath = true;
                sb.Append(MarkdownMath.RenderDisplay(code));
                return;
            }

            string highlighted = MarkdownHighlighter.Highlight(code, info);
            string label = langRaw.Length > 0 ? WebUtility.HtmlEncode(langLower) : string.Empty;
            sb.Append("<div class=\"code-block\">");
            if (label.Length > 0)
                sb.Append("<div class=\"code-head\"><span class=\"code-lang\">").Append(label).Append("</span></div>");
            sb.Append("<pre><code>").Append(highlighted).Append("</code></pre></div>\n");
        }

        private void RenderBlockquoteOrAlert(List<string> quoteLines, int lineOffset, StringBuilder sb)
        {
            if (quoteLines.Count > 0)
            {
                Match alert = AlertHeaderRegex().Match(quoteLines[0].Trim());
                if (alert.Success && Alerts.TryGetValue(alert.Groups[1].Value, out var meta))
                {
                    sb.Append("<div class=\"markdown-alert ").Append(meta.CssClass).Append("\">");
                    sb.Append("<p class=\"markdown-alert-title\"><svg viewBox=\"0 0 16 16\" width=\"16\" height=\"16\" aria-hidden=\"true\"><path d=\"")
                        .Append(meta.SvgPath).Append("\"/></svg><span>")
                        .Append(WebUtility.HtmlEncode(Loc.T(meta.KoreanTitle))).Append("</span></p>\n");
                    if (quoteLines.Count > 1)
                        RenderBlocks(quoteLines, 1, quoteLines.Count, lineOffset + 1, sb);
                    sb.Append("</div>\n");
                    return;
                }
            }

            sb.Append("<blockquote>\n");
            RenderBlocks(quoteLines, 0, quoteLines.Count, lineOffset, sb);
            sb.Append("</blockquote>\n");
        }

        private void RenderTable(List<string> headers, List<string> alignments, List<List<string>> rows, StringBuilder sb)
        {
            int cols = Math.Max(headers.Count, alignments.Count);
            sb.Append("<div class=\"table-wrap\"><table><thead><tr>");
            for (int c = 0; c < cols; c++)
            {
                string align = c < alignments.Count ? alignments[c] : string.Empty;
                sb.Append("<th").Append(AlignAttr(align)).Append('>');
                if (c < headers.Count)
                    sb.Append(RenderInline(headers[c]));
                sb.Append("</th>");
            }

            sb.Append("</tr></thead><tbody>");
            foreach (List<string> row in rows)
            {
                sb.Append("<tr>");
                for (int c = 0; c < cols; c++)
                {
                    string align = c < alignments.Count ? alignments[c] : string.Empty;
                    sb.Append("<td").Append(AlignAttr(align)).Append('>');
                    if (c < row.Count)
                        sb.Append(RenderInline(row[c]));
                    sb.Append("</td>");
                }

                sb.Append("</tr>");
            }

            sb.Append("</tbody></table></div>\n");
        }

        private static string AlignAttr(string align) => align.Length > 0 ? $" style=\"text-align:{align}\"" : string.Empty;

        private int RenderList(IReadOnlyList<string> lines, int start, int end, bool ordered, int startNum, int baseIndent, int lineOffset, StringBuilder sb)
        {
            var items = new List<(bool? Checked, List<string> BodyLines)>();
            int i = start;
            bool hasTasks = false;

            while (i < end)
            {
                if (string.IsNullOrWhiteSpace(lines[i]))
                {
                    // Look ahead: if next non-blank line continues this list at >= baseIndent, keep going.
                    int peek = i + 1;
                    while (peek < end && string.IsNullOrWhiteSpace(lines[peek]))
                        peek++;
                    if (peek >= end)
                        break;
                    if (TryMatchListItem(lines[peek], out bool nextOrd, out _, out int nextInd, out _) && nextInd == baseIndent && nextOrd == ordered)
                    {
                        i = peek;
                        continue;
                    }

                    if (LeadingSpaces(lines[peek]) > baseIndent)
                    {
                        if (items.Count > 0)
                            items[^1].BodyLines.Add(string.Empty);
                        i++;
                        continue;
                    }

                    break;
                }

                if (TryMatchListItem(lines[i], out bool itemOrd, out _, out int itemInd, out string content) && itemInd == baseIndent && itemOrd == ordered)
                {
                    bool? taskChecked = null;
                    if (!ordered && content.Length >= 4 && content[0] == '[' && content[2] == ']' && content[3] == ' ' && content[1] is ' ' or 'x' or 'X')
                    {
                        taskChecked = content[1] is 'x' or 'X';
                        content = content[4..];
                        hasTasks = true;
                    }

                    items.Add((taskChecked, [content]));
                    i++;
                    continue;
                }

                int lead = LeadingSpaces(lines[i]);
                if (items.Count > 0 && lead > baseIndent)
                {
                    int strip = Math.Min(lead, baseIndent + 2);
                    items[^1].BodyLines.Add(StripLeadingColumns(lines[i], strip));
                    i++;
                    continue;
                }

                break;
            }

            string tag = ordered ? "ol" : "ul";
            sb.Append('<').Append(tag);
            if (ordered && startNum != 1)
                sb.Append(" start=\"").Append(startNum).Append('"');
            if (hasTasks)
                sb.Append(" class=\"contains-task-list\"");
            sb.Append(">\n");

            foreach ((bool? taskChecked, List<string> bodyLines) in items)
            {
                if (taskChecked is { } isChecked)
                {
                    string liCls = isChecked ? "task-list-item task-done" : "task-list-item";
                    sb.Append("<li class=\"").Append(liCls).Append("\"><input class=\"task-list-item-checkbox\" type=\"checkbox\" disabled");
                    if (isChecked)
                        sb.Append(" checked");
                    sb.Append("><span class=\"task-label\">");
                    RenderListItemContent(bodyLines, lineOffset + start, sb);
                    sb.Append("</span></li>\n");
                }
                else
                {
                    sb.Append("<li>");
                    RenderListItemContent(bodyLines, lineOffset + start, sb);
                    sb.Append("</li>\n");
                }
            }

            sb.Append("</").Append(tag).Append(">\n");
            return i;
        }

        private void RenderListItemContent(List<string> bodyLines, int lineOffset, StringBuilder sb)
        {
            if (bodyLines.Count == 1)
            {
                sb.Append(RenderInline(bodyLines[0]));
                return;
            }

            // Check if subsequent lines contain a nested list or block element.
            int firstSubBlock = -1;
            for (int k = 1; k < bodyLines.Count; k++)
            {
                if (string.IsNullOrWhiteSpace(bodyLines[k]) || StartsOtherBlock(bodyLines, k, bodyLines.Count) || TryMatchListItem(bodyLines[k], out _, out _, out _, out _))
                {
                    firstSubBlock = k;
                    break;
                }
            }

            if (firstSubBlock < 0)
            {
                sb.Append(RenderInline(JoinParagraphLines(bodyLines)));
                return;
            }

            sb.Append(RenderInline(JoinParagraphLines(bodyLines.GetRange(0, firstSubBlock))));
            sb.Append('\n');
            RenderBlocks(bodyLines, firstSubBlock, bodyLines.Count, lineOffset, sb);
        }

        public void RenderFootnotes(StringBuilder sb)
        {
            if (_usedFootnotes.Count == 0)
                return;

            sb.Append("<hr class=\"footnotes-sep\">\n<section class=\"footnotes\"><ol class=\"footnotes-list\">\n");
            for (int idx = 0; idx < _usedFootnotes.Count; idx++)
            {
                string id = _usedFootnotes[idx];
                int num = idx + 1;
                string fnId = $"{IdPrefix}fn-{num}";
                string refId = $"{IdPrefix}fnref-{num}";
                sb.Append("<li id=\"").Append(fnId).Append("\" class=\"footnote-item\">");
                if (_footnoteDefs.TryGetValue(id, out string? body))
                    sb.Append(RenderInline(body.Replace('\n', ' ')));
                sb.Append(" <a href=\"#").Append(refId).Append("\" class=\"footnote-backref\">↩</a></li>\n");
            }

            sb.Append("</ol></section>\n");
        }

        // ---- Inline Renderer --------------------------------------------------------------------------------------

        public string RenderInline(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length + 32);
            int i = 0;
            int n = text.Length;

            while (i < n)
            {
                char c = text[i];

                // Hard line break marker injected by JoinParagraphLines
                if (c == '\u000B')
                {
                    sb.Append("<br>\n");
                    i++;
                    continue;
                }

                // Backslash escape
                if (c == '\\' && i + 1 < n && IsAsciiPunctuation(text[i + 1]))
                {
                    sb.Append(WebUtility.HtmlEncode(text[i + 1].ToString()));
                    i += 2;
                    continue;
                }

                // Inline code span (`...` or ``...``)
                if (c == '`')
                {
                    int ticks = 0;
                    while (i + ticks < n && text[i + ticks] == '`')
                        ticks++;
                    int close = FindClosingBackticks(text, i + ticks, ticks);
                    if (close >= 0)
                    {
                        string inner = text[(i + ticks)..close];
                        if (inner.Length >= 2 && inner[0] == ' ' && inner[^1] == ' ' && inner.Trim().Length > 0)
                            inner = inner[1..^1];
                        sb.Append("<code>").Append(WebUtility.HtmlEncode(inner)).Append("</code>");
                        i = close + ticks;
                        continue;
                    }

                    sb.Append(new string('`', ticks));
                    i += ticks;
                    continue;
                }

                // Inline math $...$ or $$...$$
                if (c == '$')
                {
                    if (i + 1 < n && text[i + 1] == '$')
                    {
                        int close = text.IndexOf("$$", i + 2, StringComparison.Ordinal);
                        if (close > i + 2)
                        {
                            HasMath = true;
                            sb.Append(MarkdownMath.RenderInline(text[(i + 2)..close]));
                            i = close + 2;
                            continue;
                        }
                    }
                    else if (TryScanInlineMath(text, i, out int closeDollar))
                    {
                        HasMath = true;
                        sb.Append(MarkdownMath.RenderInline(text[(i + 1)..closeDollar]));
                        i = closeDollar + 1;
                        continue;
                    }
                }

                // Image ![alt](url "title")
                if (c == '!' && i + 1 < n && text[i + 1] == '[' && TryParseLinkOrImage(text, i + 1, out string alt, out string imgUrl, out string imgTitle, out int imgEnd))
                {
                    sb.Append(BuildImageTag(alt, imgUrl, imgTitle));
                    i = imgEnd;
                    continue;
                }

                // Footnote reference [^id]
                if (c == '[' && i + 2 < n && text[i + 1] == '^')
                {
                    int close = text.IndexOf(']', i + 2);
                    if (close > i + 2)
                    {
                        string fnId = text[(i + 2)..close];
                        if (_footnoteDefs.ContainsKey(fnId))
                        {
                            if (!_footnoteNumbers.TryGetValue(fnId, out int num))
                            {
                                _usedFootnotes.Add(fnId);
                                num = _usedFootnotes.Count;
                                _footnoteNumbers[fnId] = num;
                            }

                            sb.Append("<sup class=\"footnote-ref\"><a href=\"#").Append(IdPrefix).Append("fn-").Append(num)
                                .Append("\" id=\"").Append(IdPrefix).Append("fnref-").Append(num).Append("\">[")
                                .Append(num).Append("]</a></sup>");
                            i = close + 1;
                            continue;
                        }
                    }
                }

                // Link [label](url "title") or [label][ref]
                if (c == '[' && TryParseLinkOrImage(text, i, out string label, out string url, out string title, out int linkEnd))
                {
                    sb.Append(BuildLinkTag(RenderInline(label), url, title));
                    i = linkEnd;
                    continue;
                }

                // Autolink <https://...> or <email@host> or inline HTML tag
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close > i + 1)
                    {
                        string inside = text[(i + 1)..close];
                        if (AutolinkUrlRegex().IsMatch(inside))
                        {
                            sb.Append(BuildLinkTag(WebUtility.HtmlEncode(inside), inside, string.Empty));
                            i = close + 1;
                            continue;
                        }

                        if (AutolinkEmailRegex().IsMatch(inside))
                        {
                            sb.Append(BuildLinkTag(WebUtility.HtmlEncode(inside), "mailto:" + inside, string.Empty));
                            i = close + 1;
                            continue;
                        }

                        string rawTag = text[i..(close + 1)];
                        if (TrySanitizeInlineTag(rawTag, out string safeTag, out string? skipUntilClose))
                        {
                            sb.Append(safeTag);
                            i = close + 1;
                            if (skipUntilClose is not null)
                            {
                                int endForbidden = text.IndexOf(skipUntilClose, i, StringComparison.OrdinalIgnoreCase);
                                i = endForbidden < 0 ? n : endForbidden + skipUntilClose.Length;
                            }

                            continue;
                        }
                    }
                }

                // Bold + Italic ***text***
                if ((c == '*' || c == '_') && i + 2 < n && text[i + 1] == c && text[i + 2] == c)
                {
                    string delim = new(c, 3);
                    int close = FindEmphasisClose(text, i + 3, delim, c == '_');
                    if (close > i + 3)
                    {
                        sb.Append("<strong><em>").Append(RenderInline(text[(i + 3)..close])).Append("</em></strong>");
                        i = close + 3;
                        continue;
                    }
                }

                // Bold **text** or __text__
                if ((c == '*' || c == '_') && i + 1 < n && text[i + 1] == c && !(c == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1])))
                {
                    string delim = new(c, 2);
                    int close = FindEmphasisClose(text, i + 2, delim, c == '_');
                    if (close > i + 2)
                    {
                        sb.Append("<strong>").Append(RenderInline(text[(i + 2)..close])).Append("</strong>");
                        i = close + 2;
                        continue;
                    }
                }

                // Strikethrough ~~text~~
                if (c == '~' && i + 1 < n && text[i + 1] == '~')
                {
                    int close = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                    if (close > i + 2)
                    {
                        sb.Append("<del>").Append(RenderInline(text[(i + 2)..close])).Append("</del>");
                        i = close + 2;
                        continue;
                    }
                }

                // Highlight ==text==
                if (c == '=' && i + 1 < n && text[i + 1] == '=')
                {
                    int close = text.IndexOf("==", i + 2, StringComparison.Ordinal);
                    if (close > i + 2)
                    {
                        sb.Append("<mark>").Append(RenderInline(text[(i + 2)..close])).Append("</mark>");
                        i = close + 2;
                        continue;
                    }
                }

                // Italic *text* or _text_
                if ((c == '*' || c == '_') && i + 1 < n && !char.IsWhiteSpace(text[i + 1]) && !(c == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1])))
                {
                    int close = FindSingleEmphasisClose(text, i + 1, c);
                    if (close > i + 1)
                    {
                        sb.Append("<em>").Append(RenderInline(text[(i + 1)..close])).Append("</em>");
                        i = close + 1;
                        continue;
                    }
                }

                // Emoji shortcode :name:
                if (c == ':' && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))
                {
                    int close = text.IndexOf(':', i + 1);
                    if (close > i + 1 && close - i <= 32)
                    {
                        string code = text[(i + 1)..close];
                        if (Emojis.TryGetValue(code, out string? emoji))
                        {
                            sb.Append(emoji);
                            i = close + 1;
                            continue;
                        }
                    }
                }

                // Bare GFM autolink (https://... or http://...)
                if (c is 'h' or 'H' && (i == 0 || char.IsWhiteSpace(text[i - 1]) || text[i - 1] is '(' or '['))
                {
                    Match bare = BareUrlRegex().Match(text, i);
                    if (bare.Success && bare.Index == i)
                    {
                        string found = TrimUrlTrailingPunct(bare.Value);
                        sb.Append(BuildLinkTag(WebUtility.HtmlEncode(found), found, string.Empty));
                        i += found.Length;
                        continue;
                    }
                }

                sb.Append(c switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '"' => "&quot;",
                    _ => c.ToString(),
                });
                i++;
            }

            return sb.ToString();
        }

        private bool TryParseLinkOrImage(string text, int openBracket, out string label, out string url, out string title, out int endIndex)
        {
            label = url = title = string.Empty;
            endIndex = openBracket;

            int closeBracket = FindMatchingBracket(text, openBracket);
            if (closeBracket < 0)
                return false;

            label = text[(openBracket + 1)..closeBracket];
            int next = closeBracket + 1;

            // Inline link: [label](url "title")
            if (next < text.Length && text[next] == '(')
            {
                int closeParen = FindMatchingParen(text, next);
                if (closeParen < 0)
                    return false;

                ParseLinkDestination(text[(next + 1)..closeParen].Trim(), out url, out title);
                endIndex = closeParen + 1;
                return true;
            }

            // Reference link: [label][ref] or [label][]
            if (next < text.Length && text[next] == '[')
            {
                int closeRef = text.IndexOf(']', next + 1);
                if (closeRef >= 0)
                {
                    string refKey = closeRef == next + 1 ? label : text[(next + 1)..closeRef];
                    if (_linkDefs.TryGetValue(NormalizeLinkLabel(refKey), out var def))
                    {
                        url = def.Url;
                        title = def.Title;
                        endIndex = closeRef + 1;
                        return true;
                    }
                }
            }

            // Shortcut reference link: [label]
            if (_linkDefs.TryGetValue(NormalizeLinkLabel(label), out var shortcut))
            {
                url = shortcut.Url;
                title = shortcut.Title;
                endIndex = closeBracket + 1;
                return true;
            }

            return false;
        }

        private string BuildLinkTag(string innerHtml, string rawUrl, string title)
        {
            string url = rawUrl.Trim();
            if (!IsSafeHref(url))
                return innerHtml;

            bool isExternal = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
                || url.StartsWith("tel:", StringComparison.OrdinalIgnoreCase);

            var tag = new StringBuilder("<a href=\"").Append(WebUtility.HtmlEncode(url)).Append('"');
            if (isExternal)
                tag.Append(" class=\"external\"");
            string effectiveTitle = title.Length > 0 ? title : (isExternal ? url : string.Empty);
            if (effectiveTitle.Length > 0)
                tag.Append(" title=\"").Append(WebUtility.HtmlEncode(effectiveTitle)).Append('"');
            tag.Append('>').Append(innerHtml).Append("</a>");
            return tag.ToString();
        }

        private string BuildImageTag(string alt, string rawSrc, string title)
        {
            (string? resolved, string? broken) = ResolveImageSource(rawSrc, baseDir);
            if (resolved is null)
            {
                string label = alt.Length > 0 ? alt : (broken ?? rawSrc);
                string tip = broken ?? rawSrc;
                return $"<span class=\"img-broken\" title=\"{WebUtility.HtmlEncode(tip)}\">{WebUtility.HtmlEncode(label)}</span>";
            }

            var tag = new StringBuilder("<img src=\"").Append(WebUtility.HtmlEncode(resolved))
                .Append("\" alt=\"").Append(WebUtility.HtmlEncode(alt)).Append('"');
            if (title.Length > 0)
                tag.Append(" title=\"").Append(WebUtility.HtmlEncode(title)).Append('"');
            tag.Append('>');
            return tag.ToString();
        }

        private string SanitizeInlineHtmlFragment(string html)
        {
            var sb = new StringBuilder(html.Length);
            int i = 0;
            while (i < html.Length)
            {
                int lt = html.IndexOf('<', i);
                if (lt < 0)
                {
                    sb.Append(WebUtility.HtmlEncode(html[i..]));
                    break;
                }

                if (lt > i)
                    sb.Append(WebUtility.HtmlEncode(html[i..lt]));
                int gt = html.IndexOf('>', lt + 1);
                if (gt < 0)
                {
                    sb.Append(WebUtility.HtmlEncode(html[lt..]));
                    break;
                }

                string rawTag = html[lt..(gt + 1)];
                if (TrySanitizeInlineTag(rawTag, out string safeTag, out string? skipUntil))
                {
                    sb.Append(safeTag);
                    i = gt + 1;
                    if (skipUntil is not null)
                    {
                        int endIdx = html.IndexOf(skipUntil, i, StringComparison.OrdinalIgnoreCase);
                        i = endIdx < 0 ? html.Length : endIdx + skipUntil.Length;
                    }
                }
                else
                {
                    sb.Append(WebUtility.HtmlEncode(rawTag));
                    i = gt + 1;
                }
            }

            return sb.ToString();
        }

        private string SanitizeSingleTag(string rawTag) =>
            TrySanitizeInlineTag(rawTag, out string safe, out _) ? safe : WebUtility.HtmlEncode(rawTag);

        private bool TrySanitizeInlineTag(string rawTag, out string safeTag, out string? skipUntilClose)
        {
            safeTag = string.Empty;
            skipUntilClose = null;
            Match m = HtmlTagRegex().Match(rawTag);
            if (!m.Success)
                return false;

            bool closing = m.Groups[1].Value == "/";
            string name = m.Groups[2].Value.ToLowerInvariant();
            string attrsRaw = m.Groups[3].Value;
            bool selfClosing = m.Groups[4].Value == "/";

            if (ForbiddenHtmlBlockTags.Contains(name))
            {
                safeTag = string.Empty;
                if (!closing && !selfClosing)
                    skipUntilClose = $"</{name}>";
                return true;
            }

            if (!AllowedHtmlTags.Contains(name))
                return false;

            if (closing)
            {
                safeTag = $"</{name}>";
                return true;
            }

            if (name == "img")
            {
                string src = ExtractAttr(attrsRaw, "src") ?? string.Empty;
                string alt = ExtractAttr(attrsRaw, "alt") ?? string.Empty;
                string title = ExtractAttr(attrsRaw, "title") ?? string.Empty;
                string? width = ExtractSafeDimension(attrsRaw, "width");
                string? height = ExtractSafeDimension(attrsRaw, "height");
                (string? resolved, string? broken) = ResolveImageSource(src, baseDir);
                if (resolved is null)
                {
                    string label = alt.Length > 0 ? alt : (broken ?? src);
                    safeTag = $"<span class=\"img-broken\" title=\"{WebUtility.HtmlEncode(broken ?? src)}\">{WebUtility.HtmlEncode(label)}</span>";
                    return true;
                }

                var img = new StringBuilder("<img src=\"").Append(WebUtility.HtmlEncode(resolved))
                    .Append("\" alt=\"").Append(WebUtility.HtmlEncode(alt)).Append('"');
                if (title.Length > 0)
                    img.Append(" title=\"").Append(WebUtility.HtmlEncode(title)).Append('"');
                if (width is not null)
                    img.Append(" width=\"").Append(WebUtility.HtmlEncode(width)).Append('"');
                if (height is not null)
                    img.Append(" height=\"").Append(WebUtility.HtmlEncode(height)).Append('"');
                img.Append('>');
                safeTag = img.ToString();
                return true;
            }

            var outTag = new StringBuilder("<").Append(name);
            foreach (Match am in HtmlAttrRegex().Matches(attrsRaw))
            {
                string aName = am.Groups[1].Value.ToLowerInvariant();
                string aVal = am.Groups[2].Success ? am.Groups[2].Value
                    : am.Groups[3].Success ? am.Groups[3].Value
                    : am.Groups[4].Value;

                if (aName.StartsWith("on", StringComparison.Ordinal) || aName is "style" or "srcdoc" or "formaction")
                    continue;

                if (aName == "href")
                {
                    if (!IsSafeHref(aVal))
                        continue;
                    outTag.Append(" href=\"").Append(WebUtility.HtmlEncode(aVal)).Append('"');
                }
                else if (aName is "align" or "colspan" or "rowspan" or "title" or "alt" or "open" or "start" or "width" or "height")
                {
                    if (aName == "open")
                        outTag.Append(" open");
                    else
                        outTag.Append(' ').Append(aName).Append("=\"").Append(WebUtility.HtmlEncode(aVal)).Append('"');
                }
            }

            outTag.Append(selfClosing ? " />" : ">");
            safeTag = outTag.ToString();
            return true;
        }
    }

    // ---- Static Parsing Helpers -----------------------------------------------------------------------------------

    private static bool IsSafeHref(string url)
    {
        string trimmed = url.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith('#'))
            return true;

        if (!HasUriScheme(trimmed))
            return true;

        return trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("tel:", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsFenceLine(string line, out char fenceChar, out int fenceLen, out string info)
    {
        fenceChar = '\0';
        fenceLen = 0;
        info = string.Empty;

        int i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
            i++;
        if (i >= line.Length || line[i] is not ('`' or '~'))
            return false;

        char fc = line[i];
        int j = i;
        while (j < line.Length && line[j] == fc)
            j++;
        int len = j - i;
        if (len < 3)
            return false;

        string rest = line[j..].Trim();
        if (fc == '`' && rest.Contains('`'))
            return false;

        fenceChar = fc;
        fenceLen = len;
        info = rest;
        return true;
    }

    private static bool IsHorizontalRule(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.Length < 3)
            return false;
        char first = trimmed[0];
        if (first is not ('-' or '*' or '_'))
            return false;

        int count = 0;
        foreach (char c in trimmed)
        {
            if (c == first)
                count++;
            else if (c is not (' ' or '\t'))
                return false;
        }

        return count >= 3;
    }

    private static bool IsBlockquoteLine(string line)
    {
        int i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
            i++;
        return i < line.Length && line[i] == '>';
    }

    private static string StripBlockquotePrefix(string line)
    {
        int i = 0;
        while (i < line.Length && i < 3 && line[i] == ' ')
            i++;
        if (i < line.Length && line[i] == '>')
        {
            i++;
            if (i < line.Length && line[i] == ' ')
                i++;
        }

        return line[i..];
    }

    private static bool LooksLikeTableRow(string line) => line.Contains('|');

    private static bool TryParseTableSeparator(string line, out List<string> alignments)
    {
        alignments = [];
        string trimmed = line.Trim();
        if (!trimmed.Contains('|') && !trimmed.Contains('-'))
            return false;
        if (!trimmed.Contains('-'))
            return false;

        List<string> cells = SplitTableRow(trimmed);
        if (cells.Count == 0)
            return false;

        foreach (string rawCell in cells)
        {
            string cell = rawCell.Trim();
            if (cell.Length == 0)
                return false;

            bool left = cell.StartsWith(':');
            bool right = cell.EndsWith(':');
            string middle = cell.Trim(':');
            if (middle.Length < 1 || !middle.All(c => c == '-'))
                return false;

            alignments.Add((left, right) switch
            {
                (true, true) => "center",
                (false, true) => "right",
                (true, false) => "left",
                _ => string.Empty,
            });
        }

        return true;
    }

    private static List<string> SplitTableRow(string line)
    {
        string trimmed = line.Trim();
        if (trimmed.StartsWith('|'))
            trimmed = trimmed[1..];
        if (trimmed.EndsWith('|') && !trimmed.EndsWith(@"\|", StringComparison.Ordinal))
            trimmed = trimmed[..^1];

        var cells = new List<string>();
        var current = new StringBuilder();
        bool inCode = false;
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c == '`')
            {
                inCode = !inCode;
                current.Append(c);
            }
            else if (c == '\\' && i + 1 < trimmed.Length && trimmed[i + 1] == '|')
            {
                current.Append('|');
                i++;
            }
            else if (c == '|' && !inCode)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString().Trim());
        return cells;
    }

    private static bool TryMatchListItem(string line, out bool ordered, out int startNumber, out int indent, out string content)
    {
        ordered = false;
        startNumber = 1;
        indent = LeadingSpaces(line);
        content = string.Empty;

        int i = 0;
        while (i < line.Length && line[i] is ' ' or '\t')
            i++;
        if (i >= line.Length)
            return false;

        if (line[i] is '-' or '*' or '+' && i + 1 < line.Length && line[i + 1] is ' ' or '\t')
        {
            // Avoid mistaking a horizontal rule "---" for an unordered list item.
            if (IsHorizontalRule(line))
                return false;
            content = line[(i + 2)..];
            return true;
        }

        int d = i;
        while (d < line.Length && char.IsAsciiDigit(line[d]) && d - i < 9)
            d++;
        if (d > i && d + 1 < line.Length && line[d] is '.' or ')' && line[d + 1] is ' ' or '\t')
        {
            ordered = true;
            _ = int.TryParse(line[i..d], out startNumber);
            content = line[(d + 2)..];
            return true;
        }

        return false;
    }

    private static bool StartsOtherBlock(IReadOnlyList<string> lines, int index, int end)
    {
        string line = lines[index];
        string trimmed = line.Trim();
        if (IsFenceLine(line, out _, out _, out _)
            || trimmed.StartsWith("$$", StringComparison.Ordinal)
            || AtxHeadingRegex().IsMatch(line)
            || IsHorizontalRule(line)
            || IsBlockquoteLine(line)
            || TryMatchListItem(line, out _, out _, out _, out _))
        {
            return true;
        }

        if (index + 1 < end && LooksLikeTableRow(line) && TryParseTableSeparator(lines[index + 1], out _))
            return true;

        return false;
    }

    private static string JoinParagraphLines(List<string> lines)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            string l = lines[i];
            bool hardBreak = l.EndsWith("  ", StringComparison.Ordinal) || (l.EndsWith('\\') && !l.EndsWith(@"\\", StringComparison.Ordinal));
            string trimmed = hardBreak && l.EndsWith('\\') ? l[..^1].TrimStart() : l.Trim();
            if (i > 0)
                sb.Append(' ');
            sb.Append(trimmed);
            if (hardBreak && i + 1 < lines.Count)
                sb.Append('\u000B');
        }

        return sb.ToString();
    }

    private static int LeadingSpaces(string line)
    {
        int cols = 0;
        foreach (char c in line)
        {
            if (c == ' ')
                cols++;
            else if (c == '\t')
                cols += 4;
            else
                break;
        }

        return cols;
    }

    private static string StripLeadingColumns(string line, int columns)
    {
        int removed = 0;
        int i = 0;
        while (i < line.Length && removed < columns)
        {
            if (line[i] == ' ')
                removed++;
            else if (line[i] == '\t')
                removed += 4;
            else
                break;
            i++;
        }

        return line[i..];
    }

    private static string StripClosingHashes(string s)
    {
        int end = s.Length;
        while (end > 0 && s[end - 1] == '#')
            end--;
        if (end == s.Length)
            return s;
        if (end == 0 || s[end - 1] is ' ' or '\t')
            return s[..end].TrimEnd();
        return s;
    }

    private static string StripInlineMarkdown(string s)
    {
        string plain = StripLinksRegex().Replace(s, "$1");
        plain = StripHtmlTagsRegex().Replace(plain, string.Empty);
        plain = plain.Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("__", string.Empty, StringComparison.Ordinal)
            .Replace("~~", string.Empty, StringComparison.Ordinal)
            .Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal);
        return plain.Trim();
    }

    private static string NormalizeLinkLabel(string label) =>
        MultiWhitespaceRegex().Replace(label.Trim(), " ").ToLowerInvariant();

    private static int FindClosingBackticks(string text, int start, int count)
    {
        int i = start;
        while (i < text.Length)
        {
            if (text[i] == '`')
            {
                int run = 0;
                while (i + run < text.Length && text[i + run] == '`')
                    run++;
                if (run == count)
                    return i;
                i += run;
            }
            else
            {
                i++;
            }
        }

        return -1;
    }

    private static bool TryScanInlineMath(string text, int open, out int close)
    {
        close = -1;
        if (open + 2 >= text.Length)
            return false;
        if (char.IsWhiteSpace(text[open + 1]))
            return false;

        for (int i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '$')
            {
                if (i == open + 1 || char.IsWhiteSpace(text[i - 1]))
                    return false;
                if (i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
                    return false;
                close = i;
                return true;
            }
        }

        return false;
    }

    private static int FindMatchingBracket(string text, int open)
    {
        int depth = 1;
        for (int i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '`')
            {
                int closeTick = text.IndexOf('`', i + 1);
                if (closeTick > i)
                {
                    i = closeTick;
                    continue;
                }
            }

            if (text[i] == '[')
                depth++;
            else if (text[i] == ']')
            {
                depth--;
                if (depth == 0)
                    return i;
            }
        }

        return -1;
    }

    private static int FindMatchingParen(string text, int open)
    {
        int depth = 1;
        bool inQuote = false;
        char quote = '\0';
        for (int i = open + 1; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (inQuote)
            {
                if (c == quote)
                    inQuote = false;
                continue;
            }

            if (c is '"' or '\'')
            {
                inQuote = true;
                quote = c;
            }
            else if (c == '(')
                depth++;
            else if (c == ')')
            {
                depth--;
                if (depth == 0)
                    return i;
            }
        }

        return -1;
    }

    private static void ParseLinkDestination(string raw, out string url, out string title)
    {
        url = raw;
        title = string.Empty;
        if (raw.Length == 0)
            return;

        if (raw[0] == '<')
        {
            int close = raw.IndexOf('>');
            if (close > 0)
            {
                url = raw[1..close];
                title = UnquoteYaml(raw[(close + 1)..].Trim());
                return;
            }
        }

        int space = raw.IndexOfAny([' ', '\t']);
        if (space > 0)
        {
            string rest = raw[(space + 1)..].Trim();
            if (rest.Length >= 2 && ((rest[0] == '"' && rest[^1] == '"') || (rest[0] == '\'' && rest[^1] == '\'')))
            {
                url = raw[..space];
                title = rest[1..^1];
            }
        }
    }

    private static int FindEmphasisClose(string text, int start, string delim, bool wordBoundary)
    {
        int pos = start;
        while (pos < text.Length)
        {
            int idx = text.IndexOf(delim, pos, StringComparison.Ordinal);
            if (idx < 0)
                return -1;
            if (idx > start && !char.IsWhiteSpace(text[idx - 1])
                && (!wordBoundary || idx + delim.Length >= text.Length || !char.IsLetterOrDigit(text[idx + delim.Length])))
            {
                return idx;
            }

            pos = idx + 1;
        }

        return -1;
    }

    private static int FindSingleEmphasisClose(string text, int start, char marker)
    {
        for (int i = start; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                continue;
            }

            if (text[i] == '`')
            {
                int tick = text.IndexOf('`', i + 1);
                if (tick > i)
                {
                    i = tick;
                    continue;
                }
            }

            if (text[i] == marker && i > start && !char.IsWhiteSpace(text[i - 1]))
            {
                if (i + 1 < text.Length && text[i + 1] == marker)
                {
                    i++;
                    continue;
                }

                if (marker == '_' && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))
                    continue;

                return i;
            }
        }

        return -1;
    }

    private static string TrimUrlTrailingPunct(string url)
    {
        while (url.Length > 0 && url[^1] is '.' or ',' or ';' or ':' or '!' or '?')
            url = url[..^1];
        while (url.EndsWith(')') && url.Count(c => c == ')') > url.Count(c => c == '('))
            url = url[..^1];
        return url;
    }

    private static string? ExtractAttr(string attrsRaw, string name)
    {
        foreach (Match m in HtmlAttrRegex().Matches(attrsRaw))
        {
            if (string.Equals(m.Groups[1].Value, name, StringComparison.OrdinalIgnoreCase))
                return m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value;
        }

        return null;
    }

    private static string? ExtractSafeDimension(string attrsRaw, string name)
    {
        string? val = ExtractAttr(attrsRaw, name)?.Trim();
        if (string.IsNullOrEmpty(val))
            return null;
        return DimensionRegex().IsMatch(val) ? val : null;
    }

    private static bool IsAsciiPunctuation(char c) =>
        c is '\\' or '`' or '*' or '_' or '{' or '}' or '[' or ']' or '(' or ')' or '#' or '+' or '-' or '.' or '!' or '~' or '|' or '$' or '<' or '>' or '=';

    private static IEnumerable<string> Slice(IReadOnlyList<string> lines, int start, int end)
    {
        for (int i = start; i < end; i++)
            yield return lines[i];
    }

    [GeneratedRegex(@"^---[ \t]*\n([\s\S]*?)\n(?:---|\.\.\.)[ \t]*(?:\n|$)")]
    private static partial Regex FrontMatterRegex();

    [GeneratedRegex(@"```[\s\S]*?```")]
    private static partial Regex FencedCodeStripRegex();

    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'’_-]*")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"^ {0,3}(#{1,6})(?:[ \t]+(.*)|[ \t]*)$")]
    private static partial Regex AtxHeadingRegex();

    [GeneratedRegex(@"^ {0,3}(=+|-+)[ \t]*$")]
    private static partial Regex SetextUnderlineRegex();

    [GeneratedRegex(@"^\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]$", RegexOptions.IgnoreCase)]
    private static partial Regex AlertHeaderRegex();

    [GeneratedRegex(@"^ {0,3}\[\^([^\s\]]+)\]:[ \t]*(.*)$")]
    private static partial Regex FootnoteDefRegex();

    [GeneratedRegex(@"^ {0,3}\[([^\]]+)\]:[ \t]*(\S+)(?:[ \t]+(?:""([^""]*)""|'([^']*)'))?[ \t]*$")]
    private static partial Regex LinkDefRegex();

    [GeneratedRegex(@"^<([A-Za-z][A-Za-z0-9]*)[\s>]")]
    private static partial Regex HtmlBlockStartRegex();

    [GeneratedRegex(@"^<(/?)([A-Za-z][A-Za-z0-9]*)((?:\s+[^<>]*)?)(/?)>$")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"([A-Za-z_:][A-Za-z0-9_.:-]*)(?:\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s""'=<>`]+)))?")]
    private static partial Regex HtmlAttrRegex();

    [GeneratedRegex(@"^([a-zA-Z][a-zA-Z0-9+.-]*):")]
    private static partial Regex UriSchemeRegex();

    [GeneratedRegex(@"^(?:https?|mailto|ftp):[^\s<>]+$", RegexOptions.IgnoreCase)]
    private static partial Regex AutolinkUrlRegex();

    [GeneratedRegex(@"^[^\s@<>]+@[^\s@<>]+\.[^\s@<>]+$")]
    private static partial Regex AutolinkEmailRegex();

    [GeneratedRegex(@"https?://[^\s<>""'`]+", RegexOptions.IgnoreCase)]
    private static partial Regex BareUrlRegex();

    [GeneratedRegex(@"!?\[([^\]]*)\]\([^)]*\)")]
    private static partial Regex StripLinksRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex StripHtmlTagsRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();

    [GeneratedRegex(@"^\d+(?:%|px)?$")]
    private static partial Regex DimensionRegex();
}
