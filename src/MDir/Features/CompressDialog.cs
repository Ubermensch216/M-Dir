using System.ComponentModel;
using System.IO.Compression;
using MDir.Localization;

namespace MDir.Features;

/// <summary>
/// Lets the user choose the archive file path, format (ZIP or TAR.GZ) and compression level, then compresses the
/// selected files and folders on a background thread with progress and cancellation.
/// </summary>
internal sealed class CompressDialog : Form
{
    private static readonly (CompressionLevel Level, string Label)[] Levels =
    [
        (CompressionLevel.Optimal, "보통 (권장)"),
        (CompressionLevel.Fastest, "빠르게"),
        (CompressionLevel.SmallestSize, "최대 압축"),
        (CompressionLevel.NoCompression, "압축 안 함"),
    ];

    private readonly IReadOnlyList<string> _sources;
    private readonly TextBox _pathBox = new() { Dock = DockStyle.Fill };
    private readonly Button _browseButton = new() { Text = "찾아보기…", AutoSize = true };
    private readonly ComboBox _formatBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ComboBox _levelBox = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 20, Minimum = 0, Maximum = 100 };
    private readonly Label _status = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = string.Empty };
    private readonly Button _startButton = new() { Text = "압축", AutoSize = true, MinimumSize = new Size(88, 0) };
    private readonly Button _cancelButton = new() { Text = "취소", AutoSize = true, MinimumSize = new Size(88, 0) };
    private CancellationTokenSource? _cancel;
    private bool _running;

    public CompressDialog(IReadOnlyList<string> sources, string destinationFolder)
    {
        _sources = sources;

        Text = "압축";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(540, 250);

        _pathBox.Text = FileArchive.SuggestArchivePath(sources, destinationFolder, ArchiveFormat.Zip);

        _formatBox.Items.AddRange([
            FileArchive.FormatDisplayName(ArchiveFormat.Zip),
            FileArchive.FormatDisplayName(ArchiveFormat.TarGz),
        ]);
        _formatBox.SelectedIndex = 0;

        foreach ((_, string label) in Levels)
            _levelBox.Items.Add(Loc.T(label));
        _levelBox.SelectedIndex = 0;

        string summaryText = BuildSummaryText(sources);
        var summary = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(510, 0),
            Text = summaryText,
            Margin = new Padding(0, 0, 0, 8),
        };

        var pathPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pathPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pathPanel.Controls.Add(_pathBox, 0, 0);
        pathPanel.Controls.Add(_browseButton, 1, 0);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 7, Padding = new Padding(12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 6; i++)
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(summary, 0, 0);
        grid.SetColumnSpan(summary, 2);

        grid.Controls.Add(Caption("압축 파일"), 0, 1);
        grid.Controls.Add(pathPanel, 1, 1);

        grid.Controls.Add(Caption("압축 형식"), 0, 2);
        grid.Controls.Add(_formatBox, 1, 2);

        grid.Controls.Add(Caption("압축 수준"), 0, 3);
        grid.Controls.Add(_levelBox, 1, 3);

        _progress.Margin = new Padding(0, 10, 0, 4);
        grid.Controls.Add(_progress, 0, 4);
        grid.SetColumnSpan(_progress, 2);

        _status.Margin = new Padding(0, 0, 0, 8);
        grid.Controls.Add(_status, 0, 5);
        grid.SetColumnSpan(_status, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 0),
        };
        buttons.Controls.AddRange([_cancelButton, _startButton]);
        grid.Controls.Add(buttons, 0, 6);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = _startButton;
        CancelButton = _cancelButton;

        _formatBox.SelectedIndexChanged += (_, _) => _pathBox.Text = FileArchive.ReplaceExtension(_pathBox.Text, SelectedFormat);
        _browseButton.Click += (_, _) => BrowseOutputPath();
        _startButton.Click += async (_, _) => await RunCompressionAsync();
        _cancelButton.Click += (_, _) => CancelOrClose();
        FormClosing += (_, _) => _cancel?.Cancel();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string ArchivePath
    {
        get => _pathBox.Text.Trim();
        set => _pathBox.Text = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal ArchiveFormat SelectedFormat
    {
        get => _formatBox.SelectedIndex == 1 ? ArchiveFormat.TarGz : ArchiveFormat.Zip;
        set => _formatBox.SelectedIndex = value == ArchiveFormat.TarGz ? 1 : 0;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal CompressionLevel SelectedLevel
    {
        get => Levels[Math.Clamp(_levelBox.SelectedIndex, 0, Levels.Length - 1)].Level;
        set
        {
            int index = Array.FindIndex(Levels, item => item.Level == value);
            if (index >= 0)
                _levelBox.SelectedIndex = index;
        }
    }

    /// <summary>The created archive path once compression succeeded; null otherwise.</summary>
    internal string? CreatedArchivePath { get; private set; }

    /// <summary>The last error message when compression failed; null on success or cancel.</summary>
    internal string? LastError { get; private set; }

    /// <summary>When true, errors are stored in <see cref="LastError"/> instead of showing a message box (used by tests).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Silent { get; set; }

    internal async Task<bool> RunCompressionAsync()
    {
        if (_running)
            return false;

        string target = ArchivePath;
        if (string.IsNullOrWhiteSpace(target))
        {
            ShowError(Loc.T("저장할 압축 파일 경로를 입력하세요."));
            return false;
        }

        if (File.Exists(target) && !Silent)
        {
            DialogResult answer = MessageBox.Show(this,
                Loc.F("'{0}' 파일이 이미 있습니다. 덮어쓸까요?", Path.GetFileName(target)),
                Loc.T("압축"), MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
                return false;
        }

        _running = true;
        LastError = null;
        SetInputsEnabled(false);
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = 0;
        _status.Text = Loc.T("압축 준비 중…");

        _cancel?.Dispose();
        _cancel = new CancellationTokenSource();

        var progress = new Progress<ArchiveProgress>(report =>
        {
            if (IsDisposed)
                return;

            if (report.TotalEntries > 0)
            {
                _progress.Value = Math.Clamp(report.CompletedEntries * 100 / report.TotalEntries, 0, 100);
                _status.Text = string.IsNullOrEmpty(report.CurrentEntry)
                    ? Loc.T("마무리 중…")
                    : Loc.F("압축 중 ({0}/{1}): {2}", report.CompletedEntries + 1, report.TotalEntries, report.CurrentEntry);
            }
        });

        ArchiveResult result = await FileArchive.CompressAsync(_sources, target, SelectedFormat, SelectedLevel, progress, _cancel.Token);
        _running = false;

        if (IsDisposed)
            return false;

        if (result.Success)
        {
            CreatedArchivePath = result.OutputPath;
            _progress.Value = 100;
            _status.Text = Loc.F("완료 ({0:N0}개 항목)", result.EntryCount);
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }

        SetInputsEnabled(true);
        if (result.Cancelled)
        {
            _status.Text = Loc.T("압축이 취소되었습니다.");
            return false;
        }

        _status.Text = string.Empty;
        ShowError(Loc.F("압축하지 못했습니다.\n{0}", result.Error ?? string.Empty));
        return false;
    }

    private void BrowseOutputPath()
    {
        using var dialog = new SaveFileDialog
        {
            Title = Loc.T("압축 파일 저장"),
            Filter = Loc.T("ZIP 파일 (*.zip)|*.zip|TAR.GZ 파일 (*.tar.gz)|*.tar.gz"),
            FilterIndex = SelectedFormat == ArchiveFormat.TarGz ? 2 : 1,
            OverwritePrompt = false,
            FileName = Path.GetFileName(ArchivePath),
            InitialDirectory = Path.GetDirectoryName(ArchivePath) ?? string.Empty,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        SelectedFormat = dialog.FilterIndex == 2 || dialog.FileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            ? ArchiveFormat.TarGz
            : ArchiveFormat.Zip;
        _pathBox.Text = dialog.FileName;
    }

    private void CancelOrClose()
    {
        if (_running)
        {
            _cancel?.Cancel();
            _status.Text = Loc.T("취소하는 중…");
        }
        else
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    private void SetInputsEnabled(bool enabled)
    {
        _pathBox.Enabled = enabled;
        _browseButton.Enabled = enabled;
        _formatBox.Enabled = enabled;
        _levelBox.Enabled = enabled;
        _startButton.Enabled = enabled;
    }

    private void ShowError(string message)
    {
        LastError = message;
        if (!Silent)
            MessageBox.Show(this, message, Loc.T("압축"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static string BuildSummaryText(IReadOnlyList<string> sources)
    {
        string[] names = [.. sources.Take(3).Select(path => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)))];
        string preview = string.Join(", ", names) + (sources.Count > 3 ? " …" : string.Empty);
        return Loc.F("선택한 항목 {0:N0}개: {1}", sources.Count, preview);
    }

    private static Label Caption(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        Margin = new Padding(0, 6, 8, 6),
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _cancel?.Dispose();
        base.Dispose(disposing);
    }
}
