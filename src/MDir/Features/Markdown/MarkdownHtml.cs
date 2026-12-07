using System.Net;
using System.Security.Cryptography;
using System.Text;
using MDir.Localization;

namespace MDir.Features.Markdown;

/// <summary>Colour theme for the Markdown preview (benchmarked from M-md's system/light/dark/sepia themes).</summary>
internal enum MarkdownTheme
{
    /// <summary>Follow M-Dir's current light/dark mode.</summary>
    Auto,
    Light,
    Dark,
    Sepia,
}

/// <summary>A rendered Markdown HTML page written to disk alongside its parsed TOC and stats.</summary>
internal sealed record MarkdownRenderResult(
    string HtmlPath,
    MarkdownParsed Parsed,
    MarkdownTheme ResolvedTheme);

/// <summary>
/// Generates a complete, script-free, IE11-compatible HTML document replicating M-md's typography,
/// theme palettes (<c>src/styles/themes.css</c>) and document styling (<c>src/styles/markdown.css</c>).
/// All colour tokens are resolved at render time so the page looks identical in WinForms WebBrowser
/// without relying on CSS custom properties or <c>color-mix()</c>.
/// </summary>
internal static class MarkdownHtml
{
    private sealed record ThemePalette(
        string Bg,
        string BgSubtle,
        string Fg,
        string FgMuted,
        string FgFaint,
        string Border,
        string BorderStrong,
        string Accent,
        string Link,
        string CodeBg,
        string CodeInlineBg,
        string CodeInlineFg,
        string MarkBg,
        string QuoteBar,
        string TableStripe,
        string Note, string NoteBg,
        string Tip, string TipBg,
        string Important, string ImportantBg,
        string Warning, string WarningBg,
        string Caution, string CautionBg,
        // Syntax highlighting (GitHub Light / GitHub Dark)
        string HlKw,
        string HlStr,
        string HlCom,
        string HlNum,
        string HlFn,
        string HlType,
        string HlTag,
        string HlAttr,
        string HlAdd, string HlAddBg,
        string HlDel, string HlDelBg,
        string HlHdr);

    // Exact colour tokens benchmarked from M-md/src/styles/themes.css
    private static readonly ThemePalette LightPalette = new(
        Bg: "#ffffff", BgSubtle: "#f5f7fa", Fg: "#1f2329", FgMuted: "#5c6470", FgFaint: "#8a929d",
        Border: "#e1e5eb", BorderStrong: "#cfd5de", Accent: "#3b5bdb", Link: "#2f54d8",
        CodeBg: "#f5f7fa", CodeInlineBg: "#eef1f5", CodeInlineFg: "#c0315e", MarkBg: "#fff1a8",
        QuoteBar: "#d3d9e2", TableStripe: "#f9fafb",
        Note: "#2f6fdb", NoteBg: "#f0f5fc",
        Tip: "#1f883d", TipBg: "#eef7f1",
        Important: "#8250df", ImportantBg: "#f6f2fd",
        Warning: "#9a6700", WarningBg: "#faf5eb",
        Caution: "#cf222e", CautionBg: "#fcf0f1",
        HlKw: "#cf222e", HlStr: "#0a3069", HlCom: "#6e7781", HlNum: "#0550ae",
        HlFn: "#8250df", HlType: "#953800", HlTag: "#116329", HlAttr: "#0550ae",
        HlAdd: "#116329", HlAddBg: "#dafbe1", HlDel: "#82071e", HlDelBg: "#ffebe9", HlHdr: "#0550ae");

    private static readonly ThemePalette DarkPalette = new(
        Bg: "#16181d", BgSubtle: "#1f2329", Fg: "#e3e6eb", FgMuted: "#a0a8b4", FgFaint: "#6f7783",
        Border: "#2c3038", BorderStrong: "#3a404a", Accent: "#7b96ff", Link: "#8aa4ff",
        CodeBg: "#1d2128", CodeInlineBg: "#272c35", CodeInlineFg: "#f08ab0", MarkBg: "#5c4d10",
        QuoteBar: "#3a404a", TableStripe: "#1a1d22",
        Note: "#5c9dff", NoteBg: "#1b2434",
        Tip: "#3fb950", TipBg: "#192820",
        Important: "#a371f7", ImportantBg: "#252035",
        Warning: "#d29922", WarningBg: "#2b2416",
        Caution: "#f85149", CautionBg: "#301c1f",
        HlKw: "#ff7b72", HlStr: "#a5d6ff", HlCom: "#8b949e", HlNum: "#79c0ff",
        HlFn: "#d2a8ff", HlType: "#ffa657", HlTag: "#7ee787", HlAttr: "#79c0ff",
        HlAdd: "#aff5b4", HlAddBg: "#12261e", HlDel: "#ffdcd7", HlDelBg: "#311b1d", HlHdr: "#79c0ff");

    private static readonly ThemePalette SepiaPalette = new(
        Bg: "#f7f0e1", BgSubtle: "#efe6d3", Fg: "#3d3123", FgMuted: "#6f604c", FgFaint: "#978770",
        Border: "#e1d4b9", BorderStrong: "#d2c2a1", Accent: "#9a5b13", Link: "#8c4d0a",
        CodeBg: "#f0e7d4", CodeInlineBg: "#ebe0c9", CodeInlineFg: "#a3352a", MarkBg: "#f5d97a",
        QuoteBar: "#d8c8a8", TableStripe: "#f3ead8",
        Note: "#2f63b8", NoteBg: "#eae7dc",
        Tip: "#2c7a3a", TipBg: "#e9e9d6",
        Important: "#7a4fc2", ImportantBg: "#efe4df",
        Warning: "#8a5a00", WarningBg: "#f0e5d1",
        Caution: "#b3261e", CautionBg: "#f2e1d4",
        HlKw: "#9e2a2b", HlStr: "#2c6e49", HlCom: "#7f705c", HlNum: "#8a4b08",
        HlFn: "#6c3fb5", HlType: "#7c4408", HlTag: "#2c6e49", HlAttr: "#2f63b8",
        HlAdd: "#2c6e49", HlAddBg: "#e2ecd9", HlDel: "#9e2a2b", HlDelBg: "#f3ded7", HlHdr: "#2f63b8");

    public static MarkdownTheme ResolveTheme(MarkdownTheme theme, bool appIsDark) => theme switch
    {
        MarkdownTheme.Light => MarkdownTheme.Light,
        MarkdownTheme.Dark => MarkdownTheme.Dark,
        MarkdownTheme.Sepia => MarkdownTheme.Sepia,
        _ => appIsDark ? MarkdownTheme.Dark : MarkdownTheme.Light,
    };

    private static ThemePalette PaletteOf(MarkdownTheme resolved) => resolved switch
    {
        MarkdownTheme.Dark => DarkPalette,
        MarkdownTheme.Sepia => SepiaPalette,
        _ => LightPalette,
    };

    public static MarkdownMermaid.Palette MermaidPaletteOf(MarkdownTheme resolved)
    {
        ThemePalette p = PaletteOf(resolved);
        return new MarkdownMermaid.Palette(p.Bg, p.BgSubtle, p.BorderStrong, p.Fg, p.FgMuted, p.FgFaint, p.Accent);
    }

    /// <summary>Builds the complete standalone HTML string for a Markdown source.</summary>
    public static (string Html, MarkdownParsed Parsed, MarkdownTheme ResolvedTheme) BuildHtml(
        string markdown,
        string? baseDirectory,
        MarkdownTheme theme,
        bool appIsDark,
        bool truncated)
    {
        MarkdownTheme resolved = ResolveTheme(theme, appIsDark);
        ThemePalette p = PaletteOf(resolved);
        MarkdownParsed parsed = MarkdownParser.Parse(markdown, baseDirectory, MermaidPaletteOf(resolved));

        var sb = new StringBuilder(parsed.BodyHtml.Length + 6144);
        sb.Append("<!DOCTYPE html><html lang=\"ko\"><head><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\"><meta charset=\"utf-8\"><style>");
        AppendCss(sb, p);
        sb.Append("</style></head><body><article class=\"markdown-body\">");
        sb.Append(parsed.BodyHtml);
        if (truncated)
        {
            sb.Append("<div class=\"truncated-note\">")
                .Append(WebUtility.HtmlEncode(Loc.T("문서가 길어서 앞부분만 표시합니다.")))
                .Append("</div>");
        }

        sb.Append("</article></body></html>");
        return (sb.ToString(), parsed, resolved);
    }

    private static void AppendCss(StringBuilder sb, ThemePalette p)
    {
        sb.Append($"html,body{{margin:0;padding:0;background:{p.Bg};color:{p.Fg};}}");
        sb.Append("body{-ms-overflow-style:scrollbar;}");
        sb.Append($".markdown-body{{max-width:860px;margin:0 auto;padding:24px 28px 64px;font-family:'Pretendard Variable','Pretendard','Malgun Gothic','Segoe UI',sans-serif;font-size:15px;line-height:1.75;color:{p.Fg};word-break:keep-all;word-wrap:break-word;}}");
        sb.Append(".markdown-body>:first-child{margin-top:0 !important;}");

        // Headings
        sb.Append("h1,h2,h3,h4,h5,h6{position:relative;margin:1.75em 0 0.65em;font-weight:700;line-height:1.35;letter-spacing:-0.015em;}");
        sb.Append($"h1{{font-size:1.9em;margin-top:0.25em;padding-bottom:0.32em;border-bottom:1px solid {p.Border};letter-spacing:-0.025em;}}");
        sb.Append($"h2{{font-size:1.45em;padding-bottom:0.28em;border-bottom:1px solid {p.Border};}}");
        sb.Append("h3{font-size:1.22em;}h4{font-size:1.06em;}h5{font-size:1em;}");
        sb.Append($"h6{{font-size:0.9em;color:{p.FgMuted};}}");
        sb.Append($".header-anchor{{position:absolute;left:-1.05em;width:1em;color:{p.FgFaint};font-weight:400;text-decoration:none;opacity:0;}}");
        sb.Append("h1:hover .header-anchor,h2:hover .header-anchor,h3:hover .header-anchor,h4:hover .header-anchor,h5:hover .header-anchor,h6:hover .header-anchor{opacity:1;}");
        sb.Append($".header-anchor:hover{{color:{p.Accent};}}");

        // Block spacing
        sb.Append("p,ul,ol,dl,blockquote,.table-wrap,.code-block,pre,details,.frontmatter,.markdown-alert,.math-display,.mermaid-diagram{margin:0 0 1.1em;}");

        // Links & inline semantics
        sb.Append($"a{{color:{p.Link};text-decoration:none;}}a:hover{{text-decoration:underline;}}");
        sb.Append("a.external:after{content:'\\2197';display:inline-block;margin-left:0.12em;font-size:0.75em;vertical-align:0.15em;opacity:0.65;}");
        sb.Append("strong{font-weight:700;}");
        sb.Append($"mark{{background:{p.MarkBg};color:inherit;padding:0 0.18em;border-radius:3px;}}");
        sb.Append($"hr{{height:0;margin:2.2em 0;border:0;border-top:2px solid {p.Border};}}");
        sb.Append("sup,sub{line-height:0;}");
        sb.Append($"kbd{{display:inline-block;min-width:1.5em;padding:0.05em 0.42em;border:1px solid {p.BorderStrong};border-bottom-width:2px;border-radius:5px;background:{p.BgSubtle};font-family:'JetBrains Mono','D2Coding',Consolas,'Malgun Gothic',monospace;font-size:0.8em;line-height:1.5;text-align:center;vertical-align:0.08em;}}");

        // Lists & task lists
        sb.Append("ul,ol{padding-left:1.65em;}");
        sb.Append("li+li{margin-top:0.28em;}");
        sb.Append("li>ul,li>ol{margin:0.28em 0 0;}");
        sb.Append(".contains-task-list{padding-left:0.35em;}");
        sb.Append(".task-list-item{list-style:none;}");
        sb.Append(".task-list-item-checkbox{width:1.05em;height:1.05em;margin:0 0.48em 0 0;vertical-align:-0.14em;}");
        sb.Append($".task-done>.task-label{{color:{p.FgMuted};}}");

        // Blockquotes & GitHub Alerts
        sb.Append($"blockquote{{padding:0.15em 1.05em;border-left:4px solid {p.QuoteBar};color:{p.FgMuted};}}");
        sb.Append("blockquote>:last-child{margin-bottom:0;}");
        sb.Append($".markdown-alert{{padding:0.75em 1.05em;border-left:4px solid {p.Note};border-radius:0 8px 8px 0;background:{p.NoteBg};}}");
        sb.Append(".markdown-alert>:last-child{margin-bottom:0;}");
        sb.Append($".markdown-alert-title{{font-weight:700;margin:0 0 0.35em;color:{p.Note};}}");
        sb.Append(".markdown-alert-title svg{vertical-align:-0.18em;margin-right:0.45em;fill:currentColor;}");
        sb.Append($".markdown-alert-tip{{border-left-color:{p.Tip};background:{p.TipBg};}}.markdown-alert-tip .markdown-alert-title{{color:{p.Tip};}}");
        sb.Append($".markdown-alert-important{{border-left-color:{p.Important};background:{p.ImportantBg};}}.markdown-alert-important .markdown-alert-title{{color:{p.Important};}}");
        sb.Append($".markdown-alert-warning{{border-left-color:{p.Warning};background:{p.WarningBg};}}.markdown-alert-warning .markdown-alert-title{{color:{p.Warning};}}");
        sb.Append($".markdown-alert-caution{{border-left-color:{p.Caution};background:{p.CautionBg};}}.markdown-alert-caution .markdown-alert-title{{color:{p.Caution};}}");

        // Code blocks & inline code
        sb.Append("code,pre{font-family:'JetBrains Mono','D2Coding',Consolas,'Malgun Gothic',monospace;}");
        sb.Append($":not(pre)>code{{padding:0.15em 0.4em;border-radius:5px;background:{p.CodeInlineBg};color:{p.CodeInlineFg};font-size:0.86em;word-break:break-word;}}");
        sb.Append("a>code{color:inherit;}");
        sb.Append($".code-block{{border:1px solid {p.Border};border-radius:9px;background:{p.CodeBg};overflow:hidden;}}");
        sb.Append($".code-head{{height:28px;line-height:28px;padding:0 12px;border-bottom:1px solid {p.Border};color:{p.FgFaint};font-size:11.5px;font-family:'Pretendard Variable','Malgun Gothic','Segoe UI',sans-serif;}}");
        sb.Append(".code-lang{text-transform:lowercase;letter-spacing:0.02em;}");
        sb.Append($".code-block pre{{margin:0;padding:0.95em 1.15em;overflow-x:auto;background:{p.CodeBg};font-size:0.85em;line-height:1.62;word-break:normal;word-wrap:normal;white-space:pre;}}");
        sb.Append("pre code{padding:0;background:none;color:inherit;font-size:inherit;}");

        // Syntax highlighting tokens
        sb.Append($".hl-kw{{color:{p.HlKw};}}.hl-str{{color:{p.HlStr};}}.hl-com{{color:{p.HlCom};font-style:italic;}}.hl-num{{color:{p.HlNum};}}");
        sb.Append($".hl-fn{{color:{p.HlFn};}}.hl-type{{color:{p.HlType};}}.hl-tag{{color:{p.HlTag};}}.hl-attr{{color:{p.HlAttr};}}");
        sb.Append($".hl-add{{display:inline-block;width:100%;color:{p.HlAdd};background:{p.HlAddBg};}}");
        sb.Append($".hl-del{{display:inline-block;width:100%;color:{p.HlDel};background:{p.HlDelBg};}}");
        sb.Append($".hl-hdr{{color:{p.HlHdr};font-weight:700;}}");

        // Tables
        sb.Append($".table-wrap{{overflow-x:auto;border:1px solid {p.Border};border-radius:9px;}}");
        sb.Append("table{width:100%;border-collapse:collapse;font-size:0.94em;line-height:1.55;}");
        sb.Append($"th,td{{padding:0.55em 0.9em;border-bottom:1px solid {p.Border};text-align:left;}}");
        sb.Append($"thead th{{background:{p.BgSubtle};font-weight:700;white-space:nowrap;}}");
        sb.Append($"tbody tr:nth-child(even){{background:{p.TableStripe};}}");
        sb.Append("tbody tr:last-child td{border-bottom:0;}");
        sb.Append($"th+th,td+td{{border-left:1px solid {p.Border};}}");

        // Images
        sb.Append("img{max-width:100%;height:auto;border-radius:6px;vertical-align:middle;}");
        sb.Append($".img-broken{{display:inline-block;padding:0.55em 0.9em;border:1px dashed {p.BorderStrong};border-radius:8px;color:{p.FgFaint};font-size:0.85em;}}");

        // Details & Front Matter
        sb.Append($"details{{display:block;padding:0.6em 1em;border:1px solid {p.Border};border-radius:9px;}}");
        sb.Append("details>summary{display:block;font-weight:600;margin-bottom:0.45em;cursor:pointer;}");
        sb.Append("details>:last-child{margin-bottom:0;}");
        sb.Append($".frontmatter{{display:block;padding:0.65em 1em;border:1px solid {p.Border};border-radius:9px;background:{p.BgSubtle};font-size:0.9em;}}");
        sb.Append($".frontmatter-title{{color:{p.FgMuted};font-size:0.92em;font-weight:600;margin-bottom:0.45em;}}");
        sb.Append(".frontmatter table{font-size:1em;width:auto;}");
        sb.Append(".frontmatter tr,.frontmatter tbody tr:nth-child(even){background:none;}");
        sb.Append(".frontmatter th,.frontmatter td{padding:0.22em 0.9em 0.22em 0;border:0;background:none;}");
        sb.Append($".frontmatter th{{white-space:nowrap;color:{p.FgMuted};font-weight:600;}}");

        // Math
        sb.Append(".math-inline,.math-display{font-family:'Cambria Math','Times New Roman',serif;}");
        sb.Append(".math-inline{font-size:1.05em;padding:0 1px;}");
        sb.Append(".math-display{text-align:center;font-size:1.18em;padding:0.45em 0;overflow-x:auto;}");
        sb.Append(".math-inline var,.math-display var{font-style:italic;}");
        sb.Append(".m-rm{font-style:normal;}.m-op-bin{padding:0 0.18em;}");
        sb.Append(".m-bigop{font-size:1.25em;vertical-align:middle;}.m-bigop-lg{font-size:1.65em;}");
        sb.Append(".m-scripts{display:inline-table;vertical-align:middle;font-size:0.72em;line-height:1.05;margin-left:1px;text-align:left;}");
        sb.Append(".m-sup,.m-sub{display:table-row;}");
        sb.Append(".m-frac{display:inline-table;vertical-align:middle;text-align:center;font-size:0.88em;line-height:1.15;margin:0 2px;}");
        sb.Append(".m-num{display:table-row;border-bottom:1px solid currentColor;padding:0 3px;}");
        sb.Append(".m-den{display:table-row;padding:0 3px;}");
        sb.Append(".m-binom{display:inline-table;vertical-align:middle;text-align:center;font-size:0.86em;line-height:1.1;}");
        sb.Append(".m-binom-top,.m-binom-bot{display:table-row;padding:0 2px;}");
        sb.Append(".m-rad{border-top:1px solid currentColor;padding:0 2px;}");
        sb.Append(".m-root-idx{font-size:0.7em;margin-right:-2px;}");
        sb.Append(".m-over{text-decoration:overline;}.m-under{text-decoration:underline;}");
        sb.Append(".m-box{border:1px solid currentColor;padding:1px 4px;}");
        sb.Append(".m-matrix{display:inline-table;vertical-align:middle;margin:0 2px;}");
        sb.Append(".m-mrow{display:table-row;}.m-mcell{display:table-cell;padding:1px 6px;text-align:center;}");
        sb.Append(".m-delim{font-size:1.4em;vertical-align:middle;}");

        // Mermaid diagrams
        sb.Append($".mermaid-diagram{{text-align:center;padding:1em;border:1px solid {p.Border};border-radius:9px;background:{p.Bg};overflow-x:auto;}}");
        sb.Append(".mermaid-diagram svg{max-width:100%;height:auto;font-family:'Pretendard Variable','Malgun Gothic','Segoe UI',sans-serif;}");

        // Footnotes & truncation note
        sb.Append($".footnotes{{margin-top:1.4em;color:{p.FgMuted};font-size:0.88em;}}");
        sb.Append(".footnotes-sep{margin:2.2em 0 1em;}");
        sb.Append(".footnote-ref a{font-size:0.8em;text-decoration:none;}");
        sb.Append(".footnote-backref{text-decoration:none;}");
        sb.Append($".truncated-note{{margin-top:2em;padding:0.65em 1em;border:1px dashed {p.BorderStrong};border-radius:8px;text-align:center;color:{p.FgMuted};font-size:0.88em;}}");
    }
}

/// <summary>
/// Recognises Markdown extensions (benchmarked from M-md <c>MD_EXTENSIONS</c>) and writes rendered HTML pages
/// into <c>%TEMP%\M-Dir\md-view</c> so WinForms WebBrowser can resolve local relative images cleanly.
/// </summary>
internal static class MarkdownDocument
{
    private const int RenderVersion = 1;
    private static readonly TimeSpan CacheAge = TimeSpan.FromDays(3);
    private static int _pruned;

    private static readonly HashSet<string> MarkdownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".markdown", ".mdown", ".mkd", ".mkdn", ".mdwn",
    };

    internal static string CacheFolder { get; set; } = Path.Combine(Path.GetTempPath(), "M-Dir", "md-view");

    public static bool IsMarkdownPath(string path) => MarkdownExtensions.Contains(Path.GetExtension(path));

    /// <summary>Renders decoded Markdown text to an HTML file on disk and returns its path, TOC, and stats.</summary>
    public static MarkdownRenderResult Render(string sourcePath, TextPreviewData data, MarkdownTheme theme, bool appIsDark)
    {
        string? baseDir = Path.GetDirectoryName(sourcePath);
        (string html, MarkdownParsed parsed, MarkdownTheme resolved) = MarkdownHtml.BuildHtml(
            data.Text,
            baseDir,
            theme,
            appIsDark,
            data.Truncated);

        Prune();
        Directory.CreateDirectory(CacheFolder);
        string key = $"{sourcePath.ToUpperInvariant()}|{data.FileLength}|{resolved}|{Loc.Language}|{RenderVersion}|{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html)))[..16]}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];
        string htmlPath = Path.Combine(CacheFolder, $"md-{hash}.html");

        if (!File.Exists(htmlPath))
        {
            string temp = htmlPath + ".part-" + Guid.NewGuid().ToString("N")[..6];
            File.WriteAllText(temp, html, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            try
            {
                File.Move(temp, htmlPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                htmlPath = temp;
            }
        }

        return new MarkdownRenderResult(htmlPath, parsed, resolved);
    }

    private static void Prune()
    {
        if (Interlocked.Exchange(ref _pruned, 1) != 0 || !Directory.Exists(CacheFolder))
            return;

        DateTime limit = DateTime.UtcNow - CacheAge;
        foreach (FileInfo file in new DirectoryInfo(CacheFolder).EnumerateFiles("*.html*"))
        {
            try
            {
                if (file.LastWriteTimeUtc < limit)
                    file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }
}
