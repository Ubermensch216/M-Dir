using System.IO.Compression;
using System.Text;
using MDir.Commands;
using MDir.Features;
using MDir.Integration;
using MDir.Layout;
using MDir.Panes;
using MDir.Settings;
using MDir.Shell;
using Xunit.Abstractions;
using static MDir.Tests.UiTest;

namespace MDir.Tests;

public class FileArchiveTests
{
    [Fact]
    public void SuggestArchivePath_UsesItemNameOrFolderName_AndAvoidsCollisions()
    {
        using var temp = new TempDirectory();
        string file = temp.File("보고서.txt");
        string subDir = temp.File("문서모음");
        File.WriteAllText(file, "hello");
        Directory.CreateDirectory(subDir);

        Assert.Equal(temp.File("보고서.zip"), FileArchive.SuggestArchivePath([file], temp.Path));
        Assert.Equal(temp.File("문서모음.zip"), FileArchive.SuggestArchivePath([subDir], temp.Path));

        string parentName = Path.GetFileName(Path.TrimEndingDirectorySeparator(temp.Path));
        Assert.Equal(temp.File(parentName + ".zip"), FileArchive.SuggestArchivePath([file, subDir], temp.Path));

        File.WriteAllText(temp.File("보고서.zip"), "existing");
        Assert.Equal(temp.File("보고서 (2).zip"), FileArchive.SuggestArchivePath([file], temp.Path));
        Assert.Equal(temp.File("보고서.tar.gz"), FileArchive.SuggestArchivePath([file], temp.Path, ArchiveFormat.TarGz));
    }

    [Fact]
    public void ArchivePathHelpers_HandleZipAndTarGzExtensions()
    {
        Assert.True(FileArchive.IsArchivePath(@"C:\a\test.zip"));
        Assert.True(FileArchive.IsArchivePath(@"C:\a\test.tar.gz"));
        Assert.True(FileArchive.IsArchivePath(@"C:\a\test.tgz"));
        Assert.True(FileArchive.IsArchivePath(@"C:\a\test.tar"));
        Assert.False(FileArchive.IsArchivePath(@"C:\a\test.txt"));

        Assert.Equal(@"C:\a\bundle.tar.gz", FileArchive.ReplaceExtension(@"C:\a\bundle.zip", ArchiveFormat.TarGz));
        Assert.Equal(@"C:\a\bundle.zip", FileArchive.ReplaceExtension(@"C:\a\bundle.tar.gz", ArchiveFormat.Zip));
        Assert.Equal(@"C:\out\bundle", FileArchive.SuggestExtractFolder(@"C:\a\bundle.tar.gz", @"C:\out"));
    }

    [Fact]
    public async Task Zip_RoundTripsFilesNestedFoldersEmptyDirectoriesAndKoreanNames()
    {
        using var temp = new TempDirectory();
        string src = temp.File("src");
        Directory.CreateDirectory(Path.Combine(src, "하위폴더", "빈폴더"));
        File.WriteAllText(Path.Combine(src, "메모.txt"), "안녕하세요 M-Dir", Encoding.UTF8);
        File.WriteAllText(Path.Combine(src, "하위폴더", "data.bin"), "1234567890", Encoding.UTF8);

        string zipPath = temp.File("archive.zip");
        var reports = new List<ArchiveProgress>();
        var progress = new Progress<ArchiveProgress>(p => reports.Add(p));

        ArchiveResult compressed = await FileArchive.CompressAsync(
            [Path.Combine(src, "메모.txt"), Path.Combine(src, "하위폴더")],
            zipPath,
            ArchiveFormat.Zip,
            CompressionLevel.Optimal,
            progress);

        Assert.True(compressed.Success, compressed.Error);
        Assert.True(File.Exists(zipPath));
        Assert.Equal(3, compressed.EntryCount);

        string outDir = temp.File("extracted");
        ArchiveResult extracted = await FileArchive.ExtractAsync(zipPath, outDir);

        Assert.True(extracted.Success, extracted.Error);
        Assert.Equal("안녕하세요 M-Dir", File.ReadAllText(Path.Combine(outDir, "메모.txt"), Encoding.UTF8));
        Assert.Equal("1234567890", File.ReadAllText(Path.Combine(outDir, "하위폴더", "data.bin"), Encoding.UTF8));
        Assert.True(Directory.Exists(Path.Combine(outDir, "하위폴더", "빈폴더")));
    }

    [Fact]
    public async Task TarGz_RoundTripsFilesAndFolders()
    {
        using var temp = new TempDirectory();
        string folder = temp.File("project");
        Directory.CreateDirectory(Path.Combine(folder, "empty"));
        File.WriteAllText(Path.Combine(folder, "readme.md"), "# M-Dir", Encoding.UTF8);

        string archivePath = temp.File("project.tar.gz");
        ArchiveResult compressed = await FileArchive.CompressAsync([folder], archivePath, ArchiveFormat.TarGz, CompressionLevel.Fastest);

        Assert.True(compressed.Success, compressed.Error);
        Assert.True(File.Exists(archivePath));

        string outDir = temp.File("out");
        ArchiveResult extracted = await FileArchive.ExtractAsync(archivePath, outDir);

        Assert.True(extracted.Success, extracted.Error);
        Assert.Equal("# M-Dir", File.ReadAllText(Path.Combine(outDir, "project", "readme.md"), Encoding.UTF8));
        Assert.True(Directory.Exists(Path.Combine(outDir, "project", "empty")));
    }

    [Fact]
    public async Task Compress_SkipsOutputFilePlacedInsideSourceFolder()
    {
        using var temp = new TempDirectory();
        string folder = temp.File("work");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a.txt"), "alpha");
        string archiveInside = Path.Combine(folder, "work.zip");

        ArchiveResult result = await FileArchive.CompressAsync([folder], archiveInside);

        Assert.True(result.Success, result.Error);
        using var zip = ZipFile.OpenRead(archiveInside);
        Assert.Single(zip.Entries);
        Assert.Equal("work/a.txt", zip.Entries[0].FullName);
    }

    [Fact]
    public async Task Extract_RejectsPathTraversalEntries()
    {
        using var temp = new TempDirectory();
        string badZip = temp.File("evil.zip");
        using (var zip = ZipFile.Open(badZip, ZipArchiveMode.Create))
        {
            ZipArchiveEntry entry = zip.CreateEntry("../escape.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("nope");
        }

        string dest = temp.File("safe");
        ArchiveResult result = await FileArchive.ExtractAsync(badZip, dest);

        Assert.False(result.Success);
        Assert.False(File.Exists(temp.File("escape.txt")));
    }

    [Fact]
    public async Task Compress_CancellationLeavesNoPartialArchive()
    {
        using var temp = new TempDirectory();
        string file = temp.File("one.txt");
        File.WriteAllText(file, "content");
        string archivePath = temp.File("cancelled.zip");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FileArchive.CompressAsync([file], archivePath, cancellation: cts.Token));
        Assert.False(File.Exists(archivePath));
    }
}

public class ToolbarAndArchiveWindowTests(ITestOutputHelper output)
{
    private static TempDirectory CreateRoot()
    {
        var root = new TempDirectory();
        Directory.CreateDirectory(root.File("pane1"));
        Directory.CreateDirectory(root.File("pane2"));
        File.WriteAllText(root.File(@"pane1\alpha.txt"), "alpha content");
        File.WriteAllText(root.File(@"pane1\beta.txt"), "beta content");
        File.WriteAllText(root.File(@"pane2\gamma.txt"), "gamma content");
        return root;
    }

    private static Workspace TwoPanes(TempDirectory root)
    {
        Workspace basis = Workspace.CreateDefault(ShellLocation.Parse(root.File("pane1"))!);
        PaneLayout layout = PaneLayout.FromId(2)!;
        return new Workspace
        {
            Layout = layout,
            Ratios = layout.DefaultRatios,
            Panes = [basis.Panes[0], basis.Panes[0] with { Tabs = [new TabState(ShellLocation.Parse(root.File("pane2"))!, FolderViewMode.Details, 16)] }, .. basis.Panes.Skip(2)],
        };
    }

    private static MainForm CreateForm(Workspace workspace, List<string>? errors = null) =>
        new(null, workspace, null, null)
        {
            Size = new Size(1280, 800),
            SilentFileOperations = true,
            FileClipboard = new FakeClipboard(),
            ProcessLauncher = new FakeLauncher(),
            ReportError = message => errors?.Add(message),
        };

    private static void Pump(Task task)
    {
        DateTime deadline = DateTime.UtcNow + StepTimeout;
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("dialog task did not finish");

            Application.DoEvents();
            Thread.Sleep(10);
        }

        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void MainToolbar_Is15PercentLarger_AndUsesUpdatedTreePreviewAndArchiveIcons()
    {
        using TempDirectory root = CreateRoot();
        Run(() => CreateForm(TwoPanes(root)), async form =>
        {
            await WaitUntil(() => form.Panes[0].Browser.ItemCount == 2 && form.Panes[1].Browser.ItemCount == 1, "panes listed");

            Assert.Equal(11.5f, Glyphs.BaseSize, 2);
            Assert.Equal(((char)0xF168).ToString(), Glyphs.TreePane);
            Assert.Equal(((char)0xE8A1).ToString(), Glyphs.PreviewPane);
            Assert.Equal(((char)0xF012).ToString(), Glyphs.Archive);

            ToolStrip toolbar = form.Toolbar!;
            ToolStripButton Button(string id) => toolbar.Items.OfType<ToolStripButton>().Single(b => (b.Tag as Command)?.Id == id);

            Assert.Equal(Glyphs.TreePane, Button("view.tree").Text);
            Assert.Equal(Glyphs.PreviewPane, Button("view.preview").Text);
            Assert.Equal(Glyphs.Archive, Button("tools.compress").Text);
            Assert.Equal(11.5f, Button("view.tree").Font.Size, 1);
            Assert.True(toolbar.Height >= 28, $"expected enlarged toolbar height >= 28px, got {toolbar.Height}px");

            output.WriteLine($"Toolbar height (light): {toolbar.Height}px, Pane left toolbar height: {form.Panes[0].LeftToolbar.Height}px");
            output.WriteLine($"Screenshot light: {SaveScreenshot(form, "toolbar-light.png")}");

            form.SetColorMode(AppColorMode.Dark);
            await Task.Delay(150);
            output.WriteLine($"Screenshot dark: {SaveScreenshot(form, "toolbar-dark.png")}");
            form.SetColorMode(AppColorMode.Light);
        });
    }

    [Fact]
    public void PaneToolbar_HasRequestedIconOrder_AndActionsWorkPerPane()
    {
        using TempDirectory root = CreateRoot();
        Run(() => CreateForm(TwoPanes(root)), async form =>
        {
            await WaitUntil(() => form.Panes[0].Browser.ItemCount == 2 && form.Panes[1].Browser.ItemCount == 1, "panes listed");

            foreach (PaneControl pane in form.Panes)
            {
                ToolStripItem[] left = [.. pane.LeftToolbar.Items.Cast<ToolStripItem>()];
                Assert.Equal(8, left.Length);
                Assert.Equal(Glyphs.Back, left[0].Text);
                Assert.Equal(Glyphs.Forward, left[1].Text);
                Assert.Equal(Glyphs.Up, left[2].Text);
                Assert.IsType<ToolStripSeparator>(left[3]);
                Assert.Equal(Glyphs.Add, left[4].Text);
                Assert.Equal(Glyphs.NewFolder, left[5].Text);
                Assert.IsType<ToolStripSeparator>(left[6]);
                Assert.Equal(Glyphs.Refresh, left[7].Text);

                ToolStripItem[] right = [.. pane.RightToolbar.Items.Cast<ToolStripItem>()];
                Assert.DoesNotContain(right, item => item.Text == Glyphs.Refresh);
                Assert.Contains(right, item => item.Text == Glyphs.Archive);
            }

            // New tab button on pane 2 adds a tab to pane 2 (even while pane 1 is active).
            PaneControl pane2 = form.Panes[1];
            Assert.Single(pane2.Tabs);
            pane2.NewTabButton.PerformClick();
            Assert.Equal(2, pane2.Tabs.Count);
            Assert.Single(form.Panes[0].Tabs);

            // New folder button on pane 2 creates a folder in pane 2's directory.
            Assert.True(pane2.NewFolderButton.Enabled);
            pane2.NewFolderButton.PerformClick();
            await WaitUntil(() => Directory.Exists(root.File(@"pane2\새 폴더")), "new folder created in pane 2");
        });
    }

    [Fact]
    public void CompressButtonAndExtractCommand_WorkThroughMainForm()
    {
        using TempDirectory root = CreateRoot();
        var errors = new List<string>();
        Run(() => CreateForm(TwoPanes(root), errors), async form =>
        {
            await WaitUntil(() => form.Panes[0].Browser.ItemCount == 2, "pane 1 listed");
            PaneControl pane1 = form.Panes[0];

            Assert.False(pane1.CompressButton.Enabled);
            pane1.Browser.SelectAll();
            await WaitUntil(() => pane1.Browser.SelectedCount == 2 && pane1.CompressButton.Enabled, "selection enabled compress button");

            string expectedZip = root.File(@"pane1\bundle.zip");
            form.RunDialog = dialog =>
            {
                var compress = (CompressDialog)dialog;
                compress.ArchivePath = expectedZip;
                Pump(compress.RunCompressionAsync());
                return compress.CreatedArchivePath is not null ? DialogResult.OK : DialogResult.Cancel;
            };

            pane1.CompressButton.PerformClick();

            Assert.Empty(errors);
            Assert.True(File.Exists(expectedZip), "zip file created from pane compress button");
            await WaitUntil(() => pane1.Browser.ItemCount == 3, "zip appears in pane 1");

            // Now select the created zip and extract it using tools.extract.
            Assert.True(await pane1.Browser.SelectPathAsync(expectedZip, TimeSpan.FromSeconds(5)));
            await WaitUntil(() => form.Commands.Get("tools.extract").IsEnabled, "extract enabled for zip");

            string extractDir = root.File(@"pane1\unpacked");
            form.RunDialog = dialog =>
            {
                var extract = (ExtractDialog)dialog;
                extract.DestinationFolder = extractDir;
                Pump(extract.RunExtractAsync());
                return extract.ExtractedFolder is not null ? DialogResult.OK : DialogResult.Cancel;
            };

            Assert.True(form.RunCommand("tools.extract"));

            Assert.Empty(errors);
            Assert.Equal("alpha content", File.ReadAllText(Path.Combine(extractDir, "alpha.txt")));
            Assert.Equal("beta content", File.ReadAllText(Path.Combine(extractDir, "beta.txt")));
        });
    }
}
