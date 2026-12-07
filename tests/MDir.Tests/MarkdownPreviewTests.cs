using System.Drawing.Imaging;
using System.Text;
using MDir.Features;
using MDir.Features.Markdown;
using MDir.Localization;
using MDir.Shell;
using Xunit.Abstractions;
using static MDir.Tests.UiTest;

namespace MDir.Tests;

/// <summary>
/// Unit and UI tests for the M-md-benchmarked Markdown preview feature:
/// parser extensions (Front Matter, headings/TOC, GitHub Alerts, GFM tables, task lists, footnotes,
/// code syntax highlighting, LaTeX math, Mermaid SVG diagrams, relative images, emoji, XSS sanitization),
/// Preview ↔ Source View dual mode, Light/Dark/Sepia themes, zoom, TOC navigation, and in-preview search.
/// </summary>
public class MarkdownPreviewTests(ITestOutputHelper output)
{
    private const string SampleMarkdown = """
        ---
        title: M-md 벤치마킹 테스트 문서
        author: M-Dir
        tags: [Markdown, 미리보기, 소스보기]
        ---

        # M-Dir 마크다운 미리보기

        **M-md**의 미리보기 기능을 벤치마킹한 *내장 마크다운 뷰어*입니다. ~~구버전~~ ==신규 기능== <kbd>Ctrl+F</kbd> :rocket:

        > [!TIP]
        > **미리보기** 모드와 **소스 보기** 모드를 도구 모음에서 즉시 전환할 수 있습니다.

        > [!WARNING]
        > 상대 경로 이미지는 문서 폴더 기준으로 안전하게 해석됩니다.

        ## 주요 기능

        - [x] **실시간 렌더링** (`Light` / `Dark` / `Sepia`)
        - [x] **코드 구문 강조** 및 언어 헤더
        - [ ] 추가 단축키 확인[^1]

        ## 코드 강조

        ```typescript
        interface PreviewState {
          mode: 'preview' | 'source';
          theme: 'auto' | 'light' | 'dark' | 'sepia';
        }

        // 미리보기 상태 요약
        function summarize(state: PreviewState): string {
          return `${state.mode} (${state.theme})`;
        }
        ```

        ## 표와 수식

        | 항목 | 정렬 | 값 |
        |:---|:---:|---:|
        | 속도 | 중앙 | `1ms` |
        | 의존성 | 없음 | **0** |

        인라인 수식 $E = mc^2$ 와 블록 수식:

        $$
        \int_{-\infty}^{\infty} e^{-x^2}\,dx = \sqrt{\pi}
        $$

        ## 다이어그램

        ```mermaid
        flowchart LR
            Edit["Markdown 소스"] --> Parse["파서 렌더링"]
            Parse --> Preview["미리보기 화면"]
        ```

        외부 링크: [GitHub](https://github.com)

        [^1]: 각주 테스트 설명입니다.
        """;

    [Theory]
    [InlineData("README.md", true)]
    [InlineData("notes.MARKDOWN", true)]
    [InlineData("doc.mdown", true)]
    [InlineData("doc.mkd", true)]
    [InlineData("doc.mkdn", true)]
    [InlineData("doc.mdwn", true)]
    [InlineData("notes.txt", false)]
    [InlineData("code.cs", false)]
    public void Extensions_MatchMmdMarkdownList(string name, bool expected)
    {
        Assert.Equal(expected, MarkdownDocument.IsMarkdownPath(name));
        if (expected)
            Assert.True(TextFile.IsKnownText(name));
    }

    [Fact]
    public void Parser_RendersFrontMatterAlertsTablesTasksCodeMathMermaidFootnotesAndEmoji()
    {
        MarkdownParsed parsed = MarkdownParser.Parse(
            SampleMarkdown,
            baseDirectory: null,
            MarkdownHtml.MermaidPaletteOf(MarkdownTheme.Light));

        // Front matter & title
        Assert.Equal("M-md 벤치마킹 테스트 문서", parsed.Title);
        Assert.Equal(3, parsed.FrontMatter.Count);
        Assert.Contains("class=\"frontmatter\"", parsed.BodyHtml);
        Assert.Contains("Markdown, 미리보기, 소스보기", parsed.BodyHtml);

        // TOC with Korean heading slugs
        Assert.Equal(5, parsed.Toc.Count);
        Assert.Equal((1, "M-Dir 마크다운 미리보기"), (parsed.Toc[0].Level, parsed.Toc[0].Text));
        Assert.Equal((2, "주요 기능"), (parsed.Toc[1].Level, parsed.Toc[1].Text));

        // GitHub Alerts
        Assert.Contains("class=\"markdown-alert markdown-alert-tip\"", parsed.BodyHtml);
        Assert.Contains("class=\"markdown-alert markdown-alert-warning\"", parsed.BodyHtml);
        Assert.Contains("팁", parsed.BodyHtml);
        Assert.Contains("주의", parsed.BodyHtml);

        // Task lists
        Assert.Contains("class=\"contains-task-list\"", parsed.BodyHtml);
        Assert.Contains("type=\"checkbox\" disabled checked", parsed.BodyHtml);
        Assert.Contains("type=\"checkbox\" disabled>", parsed.BodyHtml);

        // Code block header + syntax highlighting tokens
        Assert.Contains("class=\"code-lang\">typescript</span>", parsed.BodyHtml);
        Assert.Contains("class=\"hl-kw\">interface</span>", parsed.BodyHtml);
        Assert.Contains("class=\"hl-com\">// 미리보기 상태 요약</span>", parsed.BodyHtml);

        // GFM table + alignments
        Assert.Contains("class=\"table-wrap\"", parsed.BodyHtml);
        Assert.Contains("style=\"text-align:center\"", parsed.BodyHtml);
        Assert.Contains("style=\"text-align:right\"", parsed.BodyHtml);

        // Math (inline + display)
        Assert.True(parsed.HasMath);
        Assert.Contains("class=\"math-inline\"", parsed.BodyHtml);
        Assert.Contains("class=\"math-display\"", parsed.BodyHtml);
        Assert.Contains("∫", parsed.BodyHtml);
        Assert.Contains("∞", parsed.BodyHtml);
        Assert.Contains("√", parsed.BodyHtml);
        Assert.Contains("π", parsed.BodyHtml);

        // Mermaid flowchart SVG
        Assert.True(parsed.HasMermaid);
        Assert.Contains("class=\"mermaid-diagram\"", parsed.BodyHtml);
        Assert.Contains("<svg ", parsed.BodyHtml);
        Assert.Contains("Markdown 소스", parsed.BodyHtml);

        // Inline decorations, emoji, external link, footnotes
        Assert.Contains("<del>구버전</del>", parsed.BodyHtml);
        Assert.Contains("<mark>신규 기능</mark>", parsed.BodyHtml);
        Assert.Contains("<kbd>Ctrl+F</kbd>", parsed.BodyHtml);
        Assert.Contains("🚀", parsed.BodyHtml);
        Assert.Contains("class=\"external\"", parsed.BodyHtml);
        Assert.Contains("class=\"footnote-ref\"", parsed.BodyHtml);
        Assert.Contains("각주 테스트 설명입니다.", parsed.BodyHtml);

        // Stats
        Assert.True(parsed.Stats.Words > 20);
        Assert.True(parsed.Stats.Minutes >= 1);
    }

    [Fact]
    public void Parser_SanitizesDangerousHtmlAndScripts()
    {
        const string hostile = """
            # 안전 테스트

            <script>alert('xss')</script>
            <iframe src="https://evil.example"></iframe>
            <a href="javascript:alert(1)" onclick="steal()">악성 링크</a>
            <img src="http://insecure.example/a.png" onerror="boom()">
            <p onclick="bad()">정상 텍스트</p>
            """;

        MarkdownParsed parsed = MarkdownParser.Parse(hostile, null, MarkdownHtml.MermaidPaletteOf(MarkdownTheme.Light));

        Assert.DoesNotContain("<script", parsed.BodyHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert('xss')", parsed.BodyHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<iframe", parsed.BodyHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", parsed.BodyHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick=", parsed.BodyHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror=", parsed.BodyHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("정상 텍스트", parsed.BodyHtml);
        Assert.Contains("class=\"img-broken\"", parsed.BodyHtml);
    }

    [Fact]
    public void Parser_ResolvesRelativeLocalImagesAndMarksMissingOnesBroken()
    {
        using var dir = new TempDirectory();
        Directory.CreateDirectory(dir.File("assets"));
        using (var bmp = new Bitmap(24, 24))
        {
            using Graphics g = Graphics.FromImage(bmp);
            g.Clear(Color.CornflowerBlue);
            bmp.Save(dir.File(@"assets\ok.png"), ImageFormat.Png);
        }

        const string md = "![존재](assets/ok.png)\n\n![없음](assets/missing.png)";
        MarkdownParsed parsed = MarkdownParser.Parse(md, dir.Path, MarkdownHtml.MermaidPaletteOf(MarkdownTheme.Light));

        string expectedUri = new Uri(dir.File(@"assets\ok.png")).AbsoluteUri;
        Assert.Contains($"src=\"{expectedUri}\"", parsed.BodyHtml);
        Assert.Contains("class=\"img-broken\"", parsed.BodyHtml);
        Assert.Contains("없음", parsed.BodyHtml);
    }

    [Fact]
    public void Math_RendersStackedFractionsRootsMatricesAndSubSup()
    {
        string html = MarkdownMath.RenderDisplay(@"\frac{-b \pm \sqrt{b^2 - 4ac}}{2a} = \begin{pmatrix} 1 & 0 \\ 0 & 1 \end{pmatrix}");

        Assert.Contains("class=\"m-frac\"", html);
        Assert.Contains("class=\"m-num\"", html);
        Assert.Contains("class=\"m-den\"", html);
        Assert.Contains("±", html);
        Assert.Contains("√<span class=\"m-rad\">", html);
        Assert.Contains("class=\"m-matrix\"", html);
    }

    [Fact]
    public void Mermaid_RendersSequenceDiagramToSvg_AndFallsBackGracefullyForUnknownTypes()
    {
        MarkdownMermaid.Palette pal = MarkdownHtml.MermaidPaletteOf(MarkdownTheme.Dark);
        string seq = MarkdownMermaid.Render("sequenceDiagram\n  participant U as 사용자\n  participant A as M-Dir\n  U->>A: 파일 선택\n  A-->>U: 미리보기 표시", pal);
        Assert.Contains("<svg ", seq);
        Assert.Contains("사용자", seq);
        Assert.Contains("미리보기 표시", seq);

        string fallback = MarkdownMermaid.Render("pie title Pets\n  \"Dogs\" : 10", pal);
        Assert.Contains("mermaid-fallback", fallback);
        Assert.Contains("pie title Pets", fallback);
    }

    [Fact]
    public void PreviewPane_SupportsMarkdownPreviewAndSourceModes_ThemeZoomTocFindAndPersistence()
    {
        using var dir = new TempDirectory();
        string oldCache = MarkdownDocument.CacheFolder;
        MarkdownDocument.CacheFolder = dir.File("md-cache");
        try
        {
            string mdPath = dir.File("guide.md");
            string md2Path = dir.File("second.markdown");
            File.WriteAllText(mdPath, SampleMarkdown, new UTF8Encoding(false));
            File.WriteAllText(md2Path, "# 두 번째 문서\n\n본문 텍스트입니다.", new UTF8Encoding(false));

            PreviewPane? pane = null;
            Run(() =>
            {
                var form = new Form { Width = 720, Height = 640, StartPosition = FormStartPosition.CenterScreen, Text = "M-Dir Markdown preview test" };
                pane = new PreviewPane { Dock = DockStyle.Fill };
                form.Controls.Add(pane);
                return form;
            }, async form =>
            {
                // 1. Default mode is Preview (rendered Markdown).
                await pane!.ShowAsync(ShellLocation.Parse(mdPath)!, 1);
                Assert.Equal(PreviewKind.Markdown, pane.Kind);
                Assert.False(pane.MarkdownSourceMode);
                Assert.True(pane.MarkdownBarVisible);
                Assert.False(pane.TextBarVisible);
                Assert.Contains("내장 마크다운 뷰어", pane.Detail);
                Assert.Contains("단어", pane.Detail);

                var mdView = Assert.IsType<MarkdownView>(pane.View);
                await WaitUntil(() => mdView.Loaded, "markdown preview loaded");
                Assert.Equal(MarkdownTheme.Light, mdView.ResolvedTheme);
                Assert.Contains("M-Dir 마크다운 미리보기", mdView.Document!.Body!.InnerText);
                Assert.Contains("각주 테스트 설명입니다.", mdView.Document.Body.InnerText);
                await Task.Delay(250);
                output.WriteLine($"Light screenshot: {SaveScreenshot(form, "preview-markdown-light.png")}");

                // 2. Zoom controls & TOC jump & Find in Preview.
                mdView.ZoomBy(1.25);
                Assert.Equal(125, mdView.ZoomPercent);
                mdView.ActualSize();
                Assert.Equal(100, mdView.ZoomPercent);
                Assert.True(mdView.ScrollToSlug("코드-강조"));
                await Task.Delay(200);
                output.WriteLine($"Lower Light screenshot: {SaveScreenshot(form, "preview-markdown-lower.png")}");
                Assert.True(mdView.ScrollToSlug("표와-수식"));
                Assert.True(pane.FindNext("벤치마킹", forward: true));
                Assert.False(pane.FindNext("존재하지않는단어xyz", forward: true));

                // 3. Switch theme to Dark & Sepia.
                pane.SetMarkdownTheme(MarkdownTheme.Dark);
                await WaitUntil(() => mdView.Loaded && mdView.ResolvedTheme == MarkdownTheme.Dark, "dark theme loaded");
                await Task.Delay(250);
                output.WriteLine($"Dark screenshot: {SaveScreenshot(form, "preview-markdown-dark.png")}");

                pane.SetMarkdownTheme(MarkdownTheme.Sepia);
                await WaitUntil(() => mdView.Loaded && mdView.ResolvedTheme == MarkdownTheme.Sepia, "sepia theme loaded");
                await Task.Delay(250);
                output.WriteLine($"Sepia screenshot: {SaveScreenshot(form, "preview-markdown-sepia.png")}");

                // 4. Switch to Source View mode on the same file.
                pane.SetMarkdownSourceMode(true);
                Assert.True(pane.MarkdownSourceMode);
                Assert.Equal(PreviewKind.Text, pane.Kind);
                Assert.True(pane.MarkdownBarVisible);
                Assert.Contains("소스 보기", pane.Detail);
                var box = Assert.IsType<TextBox>(pane.View);
                Assert.Contains("# M-Dir 마크다운 미리보기", box.Text);
                Assert.True(pane.FindNext("flowchart", forward: true));
                Assert.Equal("flowchart", box.SelectedText);
                pane.SetWordWrap(true);
                Assert.True(pane.WordWrapOn);
                await Task.Delay(150);
                output.WriteLine($"Source screenshot: {SaveScreenshot(form, "preview-markdown-source.png")}");

                // 5. Mode persists across Markdown file selections.
                await pane.ShowAsync(ShellLocation.Parse(md2Path)!, 1);
                Assert.Equal(PreviewKind.Text, pane.Kind);
                Assert.Contains("# 두 번째 문서", ((TextBox)pane.View!).Text);

                // 6. Switching back to Preview renders the second file immediately.
                pane.SetMarkdownSourceMode(false);
                Assert.Equal(PreviewKind.Markdown, pane.Kind);
                var secondView = Assert.IsType<MarkdownView>(pane.View);
                await WaitUntil(() => secondView.Loaded, "second markdown preview loaded");
                Assert.Contains("두 번째 문서", secondView.Document!.Body!.InnerText);
            });
        }
        finally
        {
            MarkdownDocument.CacheFolder = oldCache;
        }
    }

    [Fact]
    public void PreviewPane_HugeMarkdownFile_TruncatesCleanlyInBothModes()
    {
        using var dir = new TempDirectory();
        string oldCache = MarkdownDocument.CacheFolder;
        MarkdownDocument.CacheFolder = dir.File("md-cache");
        try
        {
            string hugePath = dir.File("huge.md");
            File.WriteAllText(hugePath, "# Huge\n\n" + new string('y', TextFile.DefaultLimit + 5000));

            PreviewPane? pane = null;
            Run(() =>
            {
                var form = new Form { Width = 600, Height = 450, StartPosition = FormStartPosition.CenterScreen };
                pane = new PreviewPane { Dock = DockStyle.Fill };
                form.Controls.Add(pane);
                return form;
            }, async _ =>
            {
                await pane!.ShowAsync(ShellLocation.Parse(hugePath)!, 1);
                Assert.Equal(PreviewKind.Markdown, pane.Kind);
                Assert.Contains("앞부분", pane.Detail);

                pane.SetMarkdownSourceMode(true);
                Assert.Equal(PreviewKind.Text, pane.Kind);
                Assert.Equal(TextFile.DefaultLimit + 2, ((TextBox)pane.View!).Text.Length);
                Assert.Contains("앞부분", pane.Detail);
            });
        }
        finally
        {
            MarkdownDocument.CacheFolder = oldCache;
        }
    }
}
