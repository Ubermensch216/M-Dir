using System.ComponentModel;
using MDir.Localization;

namespace MDir.Features;

/// <summary>
/// Lets the user choose a target folder and overwrite behaviour, then extracts a supported archive on a background
/// thread with progress and cancellation.
/// </summary>
internal sealed class ExtractDialog : Form
{
    private readonly string _archivePath;
    private readonly TextBox _folderBox = new() { Dock = DockStyle.Fill };
    private readonly Button _browseButton = new() { Text = "찾아보기…", AutoSize = true };
    private readonly CheckBox _overwriteBox = new() { Text = "같은 이름의 파일 덮어쓰기", AutoSize = true, Checked = true };
    private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Height = 20, Minimum = 0, Maximum = 100 };
    private readonly Label _status = new() { AutoSize = true, ForeColor = SystemColors.GrayText, Text = string.Empty };
    private readonly Button _startButton = new() { Text = "압축 풀기", AutoSize = true, MinimumSize = new Size(88, 0) };
    private readonly Button _cancelButton = new() { Text = "취소", AutoSize = true, MinimumSize = new Size(88, 0) };
    private CancellationTokenSource? _cancel;
    private bool _running;

    public ExtractDialog(string archivePath, string destinationFolder)
    {
        _archivePath = archivePath;

        Text = "압축 풀기";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(540, 215);

        _folderBox.Text = FileArchive.SuggestExtractFolder(archivePath, destinationFolder);

        var summary = new Label
        {
            AutoSize = true,
            MaximumSize = new Size(510, 0),
            Text = Loc.F("압축 파일: {0}", Path.GetFileName(archivePath)),
            Margin = new Padding(0, 0, 0, 8),
        };

        var folderPanel = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = Padding.Empty };
        folderPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderPanel.Controls.Add(_folderBox, 0, 0);
        folderPanel.Controls.Add(_browseButton, 1, 0);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 6, Padding = new Padding(12) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 5; i++)
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        grid.Controls.Add(summary, 0, 0);
        grid.SetColumnSpan(summary, 2);

        grid.Controls.Add(new Label { Text = "풀 폴더", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 1);
        grid.Controls.Add(folderPanel, 1, 1);

        _overwriteBox.Margin = new Padding(0, 6, 0, 4);
        grid.Controls.Add(_overwriteBox, 1, 2);

        _progress.Margin = new Padding(0, 8, 0, 4);
        grid.Controls.Add(_progress, 0, 3);
        grid.SetColumnSpan(_progress, 2);

        _status.Margin = new Padding(0, 0, 0, 8);
        grid.Controls.Add(_status, 0, 4);
        grid.SetColumnSpan(_status, 2);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 6, 0, 0),
        };
        buttons.Controls.AddRange([_cancelButton, _startButton]);
        grid.Controls.Add(buttons, 0, 5);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = _startButton;
        CancelButton = _cancelButton;

        _browseButton.Click += (_, _) => BrowseFolder();
        _startButton.Click += async (_, _) => await RunExtractAsync();
        _cancelButton.Click += (_, _) => CancelOrClose();
        FormClosing += (_, _) => _cancel?.Cancel();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal string DestinationFolder
    {
        get => _folderBox.Text.Trim();
        set => _folderBox.Text = value;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool OverwriteExisting
    {
        get => _overwriteBox.Checked;
        set => _overwriteBox.Checked = value;
    }

    /// <summary>The destination folder once extraction succeeded; null otherwise.</summary>
    internal string? ExtractedFolder { get; private set; }

    internal string? LastError { get; private set; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Silent { get; set; }

    internal async Task<bool> RunExtractAsync()
    {
        if (_running)
            return false;

        string target = DestinationFolder;
        if (string.IsNullOrWhiteSpace(target))
        {
            ShowError(Loc.T("압축을 풀 폴더를 입력하세요."));
            return false;
        }

        _running = true;
        LastError = null;
        SetInputsEnabled(false);
        _progress.Style = ProgressBarStyle.Continuous;
        _progress.Value = 0;
        _status.Text = Loc.T("압축 푸는 중…");

        _cancel?.Dispose();
        _cancel = new CancellationTokenSource();

        var progress = new Progress<ArchiveProgress>(report =>
        {
            if (IsDisposed)
                return;

            if (report.TotalEntries > 0)
            {
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = Math.Clamp(report.CompletedEntries * 100 / report.TotalEntries, 0, 100);
                _status.Text = string.IsNullOrEmpty(report.CurrentEntry)
                    ? Loc.T("마무리 중…")
                    : Loc.F("압축 푸는 중 ({0}/{1}): {2}", report.CompletedEntries + 1, report.TotalEntries, report.CurrentEntry);
            }
            else if (!string.IsNullOrEmpty(report.CurrentEntry))
            {
                _progress.Style = ProgressBarStyle.Marquee;
                _status.Text = Loc.F("압축 푸는 중: {0}", report.CurrentEntry);
            }
        });

        ArchiveResult result = await FileArchive.ExtractAsync(_archivePath, target, OverwriteExisting, progress, _cancel.Token);
        _running = false;

        if (IsDisposed)
            return false;

        _progress.Style = ProgressBarStyle.Continuous;
        if (result.Success)
        {
            ExtractedFolder = result.OutputPath;
            _progress.Value = 100;
            _status.Text = Loc.F("완료 ({0:N0}개 항목)", result.EntryCount);
            DialogResult = DialogResult.OK;
            Close();
            return true;
        }

        SetInputsEnabled(true);
        if (result.Cancelled)
        {
            _status.Text = Loc.T("압축 풀기가 취소되었습니다.");
            return false;
        }

        _status.Text = string.Empty;
        ShowError(Loc.F("압축을 풀지 못했습니다.\n{0}", result.Error ?? string.Empty));
        return false;
    }

    private void BrowseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = Loc.T("압축을 풀 폴더 선택"),
            UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(DestinationFolder)
                ? DestinationFolder
                : Path.GetDirectoryName(DestinationFolder) ?? string.Empty,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _folderBox.Text = dialog.SelectedPath;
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
        _folderBox.Enabled = enabled;
        _browseButton.Enabled = enabled;
        _overwriteBox.Enabled = enabled;
        _startButton.Enabled = enabled;
    }

    private void ShowError(string message)
    {
        LastError = message;
        if (!Silent)
            MessageBox.Show(this, message, Loc.T("압축 풀기"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _cancel?.Dispose();
        base.Dispose(disposing);
    }
}
