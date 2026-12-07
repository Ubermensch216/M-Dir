using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace MDir.Features.Markdown;

/// <summary>
/// Shows a rendered <see cref="MarkdownRenderResult"/> in the built-in WebBrowser control:
/// safe link handling (in-page anchor scroll, external http/https/mailto opened in the system browser,
/// everything else blocked), optical zoom (100% / zoom in / zoom out), TOC jump, live theme reload
/// preserving scroll position, and native forward/backward text search.
/// </summary>
internal sealed class MarkdownView : WebBrowser
{
    private const int OlecmdidOpticalZoom = 63;
    private const int OlecmdexecoptDontPromptUser = 2;
    private const int MinZoom = 50;
    private const int MaxZoom = 300;

    private Uri _expectedUri;
    private bool _loaded;
    private int _zoomPercent = 100;
    private int? _pendingScrollTop;
    private object? _lastSearchRange;
    private string _lastSearchText = string.Empty;

    public MarkdownView(MarkdownRenderResult rendered)
    {
        Rendered = rendered;
        _expectedUri = new Uri(rendered.HtmlPath);
        ScriptErrorsSuppressed = true;
        IsWebBrowserContextMenuEnabled = false;
        AllowWebBrowserDrop = false;
        WebBrowserShortcutsEnabled = true;

        Navigating += OnNavigating;
        DocumentCompleted += OnDocumentCompleted;
        Navigate(_expectedUri);
    }

    public MarkdownRenderResult Rendered { get; private set; }

    internal bool Loaded => _loaded;

    internal int ZoomPercent => _zoomPercent;

    internal MarkdownTheme ResolvedTheme => Rendered.ResolvedTheme;

    /// <summary>Hook for opening external URLs (tests may override to verify without launching a browser).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Action<string>? ExternalLinkHandler { get; set; }

    public void ActualSize()
    {
        _zoomPercent = 100;
        if (_loaded)
            ApplyZoom(_zoomPercent);
    }

    public void ZoomBy(double factor)
    {
        int next = (int)Math.Clamp(Math.Round(_zoomPercent * factor), MinZoom, MaxZoom);
        if (next == _zoomPercent)
            next = factor > 1 ? Math.Min(MaxZoom, _zoomPercent + 10) : Math.Max(MinZoom, _zoomPercent - 10);

        _zoomPercent = next;
        if (_loaded)
            ApplyZoom(_zoomPercent);
    }

    /// <summary>Replaces the rendered HTML (e.g. after switching Light/Dark/Sepia theme) while keeping scroll position and zoom.</summary>
    public void Reload(MarkdownRenderResult rendered)
    {
        _pendingScrollTop = TryGetScrollTop();
        _lastSearchRange = null;
        _loaded = false;
        Rendered = rendered;
        _expectedUri = new Uri(rendered.HtmlPath);
        Navigate(_expectedUri);
    }

    /// <summary>Scrolls to a heading or footnote element by its slug or full element ID.</summary>
    public bool ScrollToSlug(string slug)
    {
        if (!_loaded || Document is null || string.IsNullOrWhiteSpace(slug))
            return false;

        string decoded = SafeDecode(slug.TrimStart('#'));
        HtmlElement? target = Document.GetElementById(MarkdownParser.IdPrefix + decoded)
            ?? Document.GetElementById(decoded);
        if (target is null)
            return false;

        target.ScrollIntoView(alignWithTop: true);
        return true;
    }

    /// <summary>
    /// Finds and selects the next (or previous) occurrence of <paramref name="text"/> in the rendered
    /// Markdown preview, wrapping around at the end. Returns false if not found or not yet loaded.
    /// </summary>
    public bool FindNext(string text, bool forward)
    {
        if (!_loaded || string.IsNullOrEmpty(text) || Document?.Body?.DomElement is not { } bodyDom)
            return false;

        try
        {
            dynamic body = bodyDom;
            bool sameQuery = string.Equals(_lastSearchText, text, StringComparison.OrdinalIgnoreCase);
            dynamic range;

            if (sameQuery && _lastSearchRange is not null)
            {
                range = _lastSearchRange;
                // Collapse past the current selection so we move to the next/previous match.
                range.collapse(!forward);
            }
            else
            {
                range = body.createTextRange();
                range.collapse(forward);
            }

            int direction = forward ? 1_000_000 : -1_000_000;
            bool found = (bool)range.findText(text, direction, 0);
            if (!found)
            {
                // Wrap around to the other end of the document.
                range = body.createTextRange();
                range.collapse(forward);
                found = (bool)range.findText(text, direction, 0);
            }

            if (!found)
            {
                _lastSearchRange = null;
                _lastSearchText = string.Empty;
                return false;
            }

            range.select();
            range.scrollIntoView(true);
            _lastSearchRange = range;
            _lastSearchText = text;
            return true;
        }
        catch (Exception ex) when (ex is COMException or TargetInvocationException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            _lastSearchRange = null;
            return false;
        }
    }

    private void OnNavigating(object? sender, WebBrowserNavigatingEventArgs e)
    {
        Uri? url = e.Url;
        if (url is null)
        {
            e.Cancel = true;
            return;
        }

        // Allow loading our own generated preview HTML file (without fragment).
        if (url.IsFile && string.Equals(url.LocalPath, _expectedUri.LocalPath, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrEmpty(url.Fragment))
            {
                e.Cancel = true;
                ScrollToSlug(url.Fragment);
            }

            return;
        }

        // Cancel every other in-pane navigation; open safe external schemes in the default browser.
        e.Cancel = true;
        if (url.Scheme is "http" or "https" or "mailto")
            OpenExternal(url.AbsoluteUri);
    }

    private void OnDocumentCompleted(object? sender, WebBrowserDocumentCompletedEventArgs e)
    {
        if (e.Url is null || !e.Url.IsFile || !string.Equals(e.Url.LocalPath, _expectedUri.LocalPath, StringComparison.OrdinalIgnoreCase))
            return;

        _loaded = true;
        if (_zoomPercent != 100)
            ApplyZoom(_zoomPercent);

        if (_pendingScrollTop is { } scrollTop && scrollTop > 0)
        {
            _pendingScrollTop = null;
            TrySetScrollTop(scrollTop);
        }
    }

    private void OpenExternal(string url)
    {
        if (ExternalLinkHandler is { } handler)
        {
            handler(url);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
        }
    }

    private void ApplyZoom(int percent)
    {
        if (ActiveXInstance is not { } browser)
            return;

        try
        {
            object zoom = percent;
            object? output = null;
            browser.GetType().InvokeMember("ExecWB", BindingFlags.InvokeMethod, null, browser,
                [OlecmdidOpticalZoom, OlecmdexecoptDontPromptUser, zoom, output]);
        }
        catch (Exception ex) when (ex is TargetInvocationException or COMException or MissingMethodException)
        {
        }
    }

    private int? TryGetScrollTop()
    {
        try
        {
            if (!_loaded || Document is null)
                return null;
            HtmlElement? html = Document.GetElementsByTagName("html").Cast<HtmlElement>().FirstOrDefault();
            int top = html?.ScrollTop ?? 0;
            if (top == 0 && Document.Body is not null)
                top = Document.Body.ScrollTop;
            return top;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return null;
        }
    }

    private void TrySetScrollTop(int scrollTop)
    {
        try
        {
            HtmlElement? html = Document?.GetElementsByTagName("html").Cast<HtmlElement>().FirstOrDefault();
            if (html is not null)
                html.ScrollTop = scrollTop;
            if (Document?.Body is not null && (html is null || html.ScrollTop == 0))
                Document.Body.ScrollTop = scrollTop;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
        }
    }

    private static string SafeDecode(string s)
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
}
