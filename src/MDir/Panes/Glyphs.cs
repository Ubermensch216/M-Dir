namespace MDir.Panes;

/// <summary>Icon-font glyphs for toolbar buttons (Segoe Fluent Icons on Windows 11, MDL2 Assets on 10).</summary>
internal static class Glyphs
{
    private const string FluentFont = "Segoe Fluent Icons";
    private const string FallbackFont = "Segoe MDL2 Assets";

    /// <summary>Default toolbar glyph size in points (15% larger than the original 10pt baseline).</summary>
    public const float BaseSize = 11.5f;

    private static readonly string FontName = ResolveFontName();
    private static readonly Dictionary<int, Font> ScaledFonts = [];

    // Code points are private-use characters, written as casts so they stay visible in the source.
    public static readonly string Back = ((char)0xE72B).ToString();
    public static readonly string Forward = ((char)0xE72A).ToString();
    public static readonly string Up = ((char)0xE74A).ToString();
    public static readonly string Refresh = ((char)0xE72C).ToString();
    public static readonly string ViewList = ((char)0xE8FD).ToString();
    public static readonly string ChevronDown = ((char)0xE70D).ToString();
    public static readonly string Add = ((char)0xE710).ToString();
    public static readonly string Close = ((char)0xE711).ToString();
    public static readonly string Favorite = ((char)0xE734).ToString();
    public static readonly string NewFolder = ((char)0xE8F4).ToString();

    /// <summary>A folder with a zipper: archive / compress.</summary>
    public static readonly string Archive = ((char)0xF012).ToString();

    /// <summary>A folder with an arrow: extract archive.</summary>
    public static readonly string Extract = ((char)0xE8DE).ToString();

    /// <summary>A hierarchical tree list: the folder tree.</summary>
    public static readonly string TreePane = ((char)0xF168).ToString();

    /// <summary>A preview card with an image and text lines: the preview pane.</summary>
    public static readonly string PreviewPane = ((char)0xE8A1).ToString();

    /// <summary>Four tiles: the pane layouts.</summary>
    public static readonly string Layouts = ((char)0xE8A9).ToString();

    public static Font Font { get; } = ForScale(1f);

    /// <summary>Returns a cached glyph font scaled by <paramref name="scale"/> (e.g. 1.0, 1.25, 1.5).</summary>
    public static Font ForScale(float scale)
    {
        int key = Math.Max(50, (int)Math.Round(BaseSize * scale * 10f));
        lock (ScaledFonts)
        {
            if (!ScaledFonts.TryGetValue(key, out Font? font))
            {
                font = new Font(FontName, key / 10f);
                ScaledFonts[key] = font;
            }

            return font;
        }
    }

    public static ToolStripButton CreateButton(string glyph, string toolTip, EventHandler onClick) =>
        new(glyph, null, onClick) { Font = Font, ToolTipText = toolTip, DisplayStyle = ToolStripItemDisplayStyle.Text };

    private static string ResolveFontName()
    {
        using var probe = new Font(FluentFont, BaseSize);
        return probe.Name == FluentFont ? FluentFont : FallbackFont;
    }
}
