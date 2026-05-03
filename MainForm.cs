using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Threading;
using System.Xml.Linq;
using ps3_Phyre_texture.Core;

namespace ps3_Phyre_texture;

internal sealed class TextureListItem
{
    public required string Path { get; init; }
    public bool IsDirectory { get; init; }
    public bool IsParentDirectory { get; init; }
    public PhyreTextureFile? File { get; set; }
    public PhyreTextureEntry? Entry { get; set; }
    public string? Error { get; set; }
}

public sealed class MainForm : Form
{
    private readonly MenuStrip _menu = new();
    private readonly ListView _grid = new();
    private readonly PictureBox _preview = new();
    private readonly StatusStrip _status = new();
    private readonly ToolStripStatusLabel _statusLeft = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ToolStripStatusLabel _statusRight = new() { AutoSize = false, Width = 220, TextAlign = ContentAlignment.MiddleRight };
    private readonly List<TextureListItem> _items = new();
    private SplitContainer? _split;
    private string? _loadedRoot;

    public MainForm()
    {
        Text = "psv-Phyre-texture";
        Width = 1320;
        Height = 820;
        MinimumSize = new Size(960, 620);
        StartPosition = FormStartPosition.CenterScreen;
        InitializeUi();
    }

    private void InitializeUi()
    {
        SuspendLayout();

        var fileMenu = new ToolStripMenuItem("文件(&F)");
        fileMenu.DropDownItems.Add("打开目录(&O)...", null, (_, _) => ChooseFolder());
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add("批量导出 PNG(&E)...", null, async (_, _) => await ExportAllAsync());
        fileMenu.DropDownItems.Add("按文件名批量导入到输出目录(&I)...", null, async (_, _) => await BatchImportAsync());
        fileMenu.DropDownItems.Add(new ToolStripSeparator());
        fileMenu.DropDownItems.Add("退出(&X)", null, (_, _) => Close());

        var toolsMenu = new ToolStripMenuItem("转换(&T)");
        toolsMenu.DropDownItems.Add("递归批量导出...", null, async (_, _) => await ExportAllAsync());
        toolsMenu.DropDownItems.Add("递归批量导入到输出目录...", null, async (_, _) => await BatchImportAsync());

        _menu.Items.Add(fileMenu);
        _menu.Items.Add(toolsMenu);
        MainMenuStrip = _menu;

        _grid.Dock = DockStyle.Fill;
        _grid.View = View.Details;
        _grid.FullRowSelect = true;
        _grid.HideSelection = false;
        _grid.GridLines = true;
        _grid.MultiSelect = false;
        _grid.HeaderStyle = ColumnHeaderStyle.None;
        _grid.Columns.Add("文件名", 320);
        _grid.SelectedIndexChanged += (_, _) => ShowSelected();
        _grid.DoubleClick += (_, _) => OpenSelectedDirectory();
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter)
                return;
            OpenSelectedDirectory();
            e.Handled = true;
        };
        _grid.ContextMenuStrip = BuildGridContextMenu();

        var leftPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 6, 3, 6) };
        leftPanel.Controls.Add(_grid);

        _preview.Dock = DockStyle.Fill;
        _preview.BackColor = Color.FromArgb(28, 28, 28);
        _preview.SizeMode = PictureBoxSizeMode.Zoom;

        var rightPanel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(3, 6, 6, 6) };
        rightPanel.Controls.Add(_preview);

        _split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Vertical };
        _split.Panel1.Controls.Add(leftPanel);
        _split.Panel2.Controls.Add(rightPanel);

        _status.Items.Add(_statusLeft);
        _status.Items.Add(_statusRight);

        Controls.Add(_split);
        Controls.Add(_status);
        Controls.Add(_menu);

        UpdateStatus("选择一个包含 *.dds.phyre 或 *.png.phyre 的目录。", "");
        ResumeLayout(false);
        PerformLayout();
    }

    private ContextMenuStrip BuildGridContextMenu()
    {
        var menu = new ContextMenuStrip();
        var openDir = menu.Items.Add("进入目录", null, (_, _) => OpenSelectedDirectory());
        var export = menu.Items.Add("导出当前 PNG...", null, (_, _) => ExportSelected());
        var import = menu.Items.Add("导入当前 PNG...", null, (_, _) => ImportSelected());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("复制文件名", null, (_, _) =>
        {
            var item = SelectedItem();
            if (item is not null)
                Clipboard.SetText(Path.GetFileName(item.Path));
        });
        menu.Opening += (_, _) =>
        {
            var item = SelectedItem();
            var isDirectory = item?.IsDirectory == true;
            openDir.Visible = isDirectory;
            export.Visible = !isDirectory;
            import.Visible = !isDirectory;
        };
        return menu;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_split is null)
            return;

        var width = _split.ClientSize.Width;
        if (width <= 720)
            return;
        _split.Panel1MinSize = 160;
        _split.Panel2MinSize = 420;
        _split.SplitterDistance = Math.Min(300, width - _split.Panel2MinSize);
    }

    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "选择 .dds.phyre / .png.phyre 所在目录" };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        LoadFolder(dialog.SelectedPath);
    }

    private void LoadFolder(string folder)
    {
        ClearPreview();
        _items.Clear();
        _grid.Items.Clear();
        _loadedRoot = folder;

        foreach (var item in LoadItems(folder, recursive: false))
        {
            _items.Add(item);
            _grid.Items.Add(MakeRow(item));
        }

        AutoSizeGridColumns();
        var dirCount = _items.Count(x => x.IsDirectory && !x.IsParentDirectory);
        var fileCount = _items.Count(x => !x.IsDirectory);
        UpdateStatus($"已加载当前目录：{dirCount} 个子目录，{fileCount} 个纹理文件。", folder);
        if (_grid.Items.Count > 0)
            _grid.Items[0].Selected = true;
    }

    private static List<TextureListItem> LoadItems(string folder, bool recursive)
    {
        var items = new List<TextureListItem>();
        if (!recursive)
        {
            var parent = Directory.GetParent(folder);
            if (parent is not null)
                items.Add(new TextureListItem { Path = parent.FullName, IsDirectory = true, IsParentDirectory = true });

            foreach (var path in Directory.EnumerateDirectories(folder).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                items.Add(new TextureListItem { Path = path, IsDirectory = true });
        }

        var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var path in Directory.EnumerateFiles(folder, "*", searchOption).Where(path => path.EndsWith(".dds.phyre", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png.phyre", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            var item = new TextureListItem { Path = path };
            try
            {
                item.File = PhyreTextureFile.Load(path);
                item.Entry = item.File.Textures[0];
            }
            catch (Exception ex)
            {
                item.Error = ex.Message;
            }
            items.Add(item);
        }
        return items;
    }

    private ListViewItem MakeRow(TextureListItem item)
    {
        var fileName = item.IsParentDirectory ? ".." : item.IsDirectory ? Path.GetFileName(item.Path) + "\\" : Path.GetFileName(item.Path);
        var row = new ListViewItem(fileName) { Tag = item };
        if (item.IsDirectory)
        {
            row.ForeColor = Color.SteelBlue;
            row.Font = new Font(_grid.Font, FontStyle.Bold);
        }
        else if (item.Entry is null)
        {
            row.ForeColor = Color.DarkGray;
        }
        return row;
    }

    private void AutoSizeGridColumns()
    {
        if (_grid.Columns.Count >= 1)
            _grid.Columns[0].Width = -2;
    }

    private TextureListItem? SelectedItem()
    {
        return _grid.SelectedItems.Count == 0 ? null : _grid.SelectedItems[0].Tag as TextureListItem;
    }

    private void ShowSelected()
    {
        ClearPreview();
        var item = SelectedItem();
        if (item?.IsDirectory == true)
        {
            UpdateStatus(item.IsParentDirectory ? "上一级目录：双击进入。" : "子目录：双击进入。", item.Path);
            return;
        }

        if (item?.File is null || item.Entry is null)
        {
            UpdateStatus(item?.Error ?? "未选择。", "");
            return;
        }

        try
        {
            using var decoded = TextureCodec.DecodeToBitmap(item.File, item.Entry);
            var shown = (Bitmap)decoded.Clone();
            shown.RotateFlip(RotateFlipType.RotateNoneFlipY);
            _preview.Image = shown;
            var swz = DescribeGxmSwizzle(item.Entry);
            UpdateStatus($"{Path.GetFileName(item.Path)} | {item.Entry.Width}x{item.Entry.Height} | 0x{item.Entry.Format:X2} {item.Entry.FormatName} | swz={swz} | flags1=0x{item.Entry.GxtFlags1:X8} | payload 0x{item.Entry.PlatformSize:X}", "");
        }
        catch (Exception ex)
        {
            UpdateStatus($"预览失败：{ex.Message}", Path.GetFileName(item.Path));
        }
    }

    private void OpenSelectedDirectory()
    {
        var item = SelectedItem();
        if (item?.IsDirectory != true)
            return;
        if (!Directory.Exists(item.Path))
            return;
        LoadFolder(item.Path);
    }

    private void ExportSelected()
    {
        var item = SelectedItem();
        if (item?.File is null || item.Entry is null)
            return;

        using var dialog = new SaveFileDialog
        {
            Title = "导出当前 PNG",
            Filter = "PNG|*.png",
            FileName = TextureCodec.ExportName(item.Path, item.Entry.Index)
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            TextureBatch.ExportOne(item.File, item.Entry, dialog.FileName);
            UpdateStatus($"导出完成：{dialog.FileName}", "");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导出失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task ExportAllAsync()
    {
        using var sourceDialog = new FolderBrowserDialog { Description = "选择要递归导出的 .dds.phyre / .png.phyre 根目录" };
        if (sourceDialog.ShowDialog(this) != DialogResult.OK)
            return;

        using var outDialog = new FolderBrowserDialog { Description = "选择 PNG 输出目录（会保持源目录的子目录结构）" };
        if (outDialog.ShowDialog(this) != DialogResult.OK)
            return;

        UpdateStatus("递归扫描并多线程导出中...", sourceDialog.SelectedPath);
        var progress = new Progress<string>(text => UpdateStatus(text, outDialog.SelectedPath));
        var (ok, fail) = await Task.Run(() => TextureBatch.ExportDirectoryParallel(sourceDialog.SelectedPath, outDialog.SelectedPath, progress));
        UpdateStatus($"批量导出完成：成功 {ok}，失败 {fail}。", outDialog.SelectedPath);
    }

    private void ImportSelected()
    {
        var item = SelectedItem();
        if (item?.File is null || item.Entry is null)
            return;

        using var dialog = new OpenFileDialog
        {
            Title = "选择要导入的 PNG",
            Filter = "PNG|*.png"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            var result = TextureBatch.ImportInto(item.File, item.Entry, dialog.FileName);
            if (result == ImportResult.SkippedSamePixels)
            {
                UpdateStatus("导入跳过：像素完全一致。", Path.GetFileName(item.Path));
                return;
            }

            item.File.SaveWithOneTimeBackup();
            item.File = PhyreTextureFile.Load(item.Path);
            item.Entry = item.File.Textures[0];
            ShowSelected();
            UpdateStatus($"导入完成：{Path.GetFileName(item.Path)}", "已创建 .bak 备份");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导入失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task BatchImportAsync()
    {
        using var sourceDialog = new FolderBrowserDialog { Description = "选择原始 .dds.phyre / .png.phyre 根目录（只读）" };
        if (sourceDialog.ShowDialog(this) != DialogResult.OK)
            return;

        using var importDialog = new FolderBrowserDialog { Description = "选择修改后的 PNG 根目录（子目录结构需与导出一致）" };
        if (importDialog.ShowDialog(this) != DialogResult.OK)
            return;

        using var outputDialog = new FolderBrowserDialog { Description = "选择输出目录（只输出修改后的 .dds.phyre / .png.phyre）" };
        if (outputDialog.ShowDialog(this) != DialogResult.OK)
            return;

        if (IsSameOrChildPath(sourceDialog.SelectedPath, outputDialog.SelectedPath))
        {
            MessageBox.Show(this, "输出目录不能等于或位于原始纹理根目录里面，否则递归扫描时可能把输出文件再次扫进去。", "目录选择不安全", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        UpdateStatus("递归扫描并多线程导入到输出目录中...", sourceDialog.SelectedPath);
        var progress = new Progress<string>(text => UpdateStatus(text, outputDialog.SelectedPath));
        var result = await Task.Run(() => TextureBatch.ImportDirectoryParallel(sourceDialog.SelectedPath, importDialog.SelectedPath, outputDialog.SelectedPath, progress));
        UpdateStatus($"批量导入完成：输出 {result.Imported}，缺失 {result.Missing}，相同 {result.Same}，失败 {result.Failed}。", outputDialog.SelectedPath);
    }

    private void ClearPreview()
    {
        _preview.Image?.Dispose();
        _preview.Image = null;
    }

    private static string DescribeGxmSwizzle(PhyreTextureEntry entry)
    {
        var swz = entry.FormatWord & 0x00007000u;
        return swz switch
        {
            0x00000000u => "ABGR",
            0x00001000u => "ARGB",
            0x00002000u => "RGBA",
            0x00003000u => "BGRA",
            0x00004000u => "1BGR",
            0x00005000u => "1RGB",
            0x00006000u => "RGB1",
            0x00007000u => "BGR1",
            _ => $"0x{swz:X4}"
        };
    }

    private void UpdateStatus(string left, string right)
    {
        _statusLeft.Text = left;
        _statusRight.Text = right;
    }

    private void ReplaceGrid(string root, List<TextureListItem> items)
    {
        ClearPreview();
        _loadedRoot = root;
        _items.Clear();
        _items.AddRange(items);
        _grid.Items.Clear();
        foreach (var item in _items)
            _grid.Items.Add(MakeRow(item));
        AutoSizeGridColumns();
        if (_grid.Items.Count > 0)
            _grid.Items[0].Selected = true;
    }

    private static bool IsSameOrChildPath(string parent, string child)
    {
        var parentFull = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var childFull = Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return childFull.StartsWith(parentFull, StringComparison.OrdinalIgnoreCase);
    }
}

internal enum ImportResult
{
    Imported,
    SkippedSamePixels
}

internal readonly record struct BatchImportResult(int Imported, int Missing, int Same, int Failed);

internal static class TextureBatch
{
    private static readonly ParallelOptions IoParallelOptions = new()
    {
        MaxDegreeOfParallelism = Math.Max(2, Math.Min(Environment.ProcessorCount, 6))
    };

    public static (int Ok, int Fail) ExportDirectoryParallel(string sourceRoot, string outDir, IProgress<string>? progress = null)
    {
        Directory.CreateDirectory(outDir);
        var ok = 0;
        var fail = 0;
        var seen = 0;
        var manifestEntries = new ConcurrentBag<TextureManifestEntry>();
        var failures = new ConcurrentQueue<string>();

        Parallel.ForEach(Directory.EnumerateFiles(sourceRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, ReturnSpecialDirectories = false, MatchCasing = MatchCasing.CaseInsensitive }).Where(path => path.EndsWith(".dds.phyre", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png.phyre", StringComparison.OrdinalIgnoreCase)), IoParallelOptions, path =>
        {
            var current = Interlocked.Increment(ref seen);
            try
            {
                var file = PhyreTextureFile.Load(path);
                var entry = file.Textures[0];
                var outPath = ExportPathFor(path, entry, sourceRoot, outDir);
                ExportOne(file, entry, outPath);
                manifestEntries.Add(TextureExportManifest.CreateEntry(sourceRoot, outDir, path, outPath, entry));
                Interlocked.Increment(ref ok);
                if (current <= 5 || (current % 10) == 0)
                    progress?.Report($"导出中：已完成 {Volatile.Read(ref ok) + Volatile.Read(ref fail)}，成功 {Volatile.Read(ref ok)}，失败 {Volatile.Read(ref fail)}");
            }
            catch (Exception ex)
            {
                failures.Enqueue($"{path}\n  {ex.GetType().Name}: {ex.Message}");
                Interlocked.Increment(ref fail);
            }
        });

        TextureExportManifest.Save(outDir, manifestEntries);
        if (!failures.IsEmpty)
        {
            var failPath = Path.Combine(outDir, "export_failures.txt");
            File.WriteAllLines(failPath, failures);
        }
        progress?.Report($"导出完成：已扫描 {seen}，成功 {ok}，失败 {fail}，已写入 {TextureExportManifest.FileName}");
        return (ok, fail);
    }

    public static BatchImportResult ImportDirectoryParallel(string sourceRoot, string importRoot, string outputRoot, IProgress<string>? progress = null)
    {
        Directory.CreateDirectory(outputRoot);
        var imported = 0;
        var missing = 0;
        var same = 0;
        var failed = 0;
        var seen = 0;
        var manifest = TextureExportManifest.Load(importRoot);
        if (manifest.Count > 0)
            progress?.Report($"已读取导出索引：{TextureExportManifest.FileName}，会先用 PNG MD5 跳过未修改文件。");

        Parallel.ForEach(Directory.EnumerateFiles(sourceRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, ReturnSpecialDirectories = false, MatchCasing = MatchCasing.CaseInsensitive }).Where(path => path.EndsWith(".dds.phyre", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".png.phyre", StringComparison.OrdinalIgnoreCase)), IoParallelOptions, path =>
        {
            var current = Interlocked.Increment(ref seen);
            try
            {
                PhyreTextureFile file;
                PhyreTextureEntry entry;
                string importPath;
                var sourceRelativePath = TextureExportManifest.NormalizeRelativePath(Path.GetRelativePath(sourceRoot, path));
                if (manifest.TryGetBySource(sourceRelativePath, out var manifestEntry))
                {
                    importPath = Path.Combine(importRoot, TextureExportManifest.ToLocalPath(manifestEntry.PngRelativePath));
                    if (!File.Exists(importPath))
                    {
                        Interlocked.Increment(ref missing);
                        return;
                    }
                    if (TextureExportManifest.IsPngUnchanged(importPath, manifestEntry.PngMd5))
                    {
                        Interlocked.Increment(ref same);
                        return;
                    }

                    file = PhyreTextureFile.Load(path);
                    entry = file.Textures[0];
                }
                else
                {
                    file = PhyreTextureFile.Load(path);
                    entry = file.Textures[0];
                    importPath = ExportPathFor(path, entry, sourceRoot, importRoot);
                }

                if (!File.Exists(importPath))
                {
                    Interlocked.Increment(ref missing);
                    return;
                }

                var result = ImportInto(file, entry, importPath);
                if (result == ImportResult.SkippedSamePixels)
                {
                    Interlocked.Increment(ref same);
                    return;
                }

                var outputPath = OutputPathFor(path, sourceRoot, outputRoot);
                file.SaveAs(outputPath);
                Interlocked.Increment(ref imported);
                if (current <= 5 || (current % 10) == 0)
                    progress?.Report($"导入中：已完成 {Volatile.Read(ref imported) + Volatile.Read(ref missing) + Volatile.Read(ref same) + Volatile.Read(ref failed)}，输出 {Volatile.Read(ref imported)}，缺失 {Volatile.Read(ref missing)}，相同 {Volatile.Read(ref same)}，失败 {Volatile.Read(ref failed)}");
            }
            catch
            {
                Interlocked.Increment(ref failed);
            }
        });

        progress?.Report($"导入完成：已扫描 {seen}，输出 {imported}，缺失 {missing}，相同 {same}，失败 {failed}");
        return new BatchImportResult(imported, missing, same, failed);
    }
    public static (int Ok, int Fail) ExportLoaded(IEnumerable<TextureListItem> items, string outDir, string sourceRoot)
    {
        var ok = 0;
        var fail = 0;
        foreach (var item in items)
        {
            try
            {
                ExportOne(item.File!, item.Entry!, ExportPathFor(item.Path, item.Entry!, sourceRoot, outDir));
                ok++;
            }
            catch
            {
                fail++;
            }
        }
        return (ok, fail);
    }

    public static void ExportOne(PhyreTextureFile file, PhyreTextureEntry entry, string outPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        using var bitmap = TextureCodec.DecodeToBitmap(file, entry);
        bitmap.RotateFlip(RotateFlipType.RotateNoneFlipY);
        bitmap.Save(outPath, ImageFormat.Png);
    }

    public static BatchImportResult ImportLoaded(IEnumerable<TextureListItem> items, string importDir, string sourceRoot)
    {
        var imported = 0;
        var missing = 0;
        var same = 0;
        var failed = 0;

        foreach (var item in items)
        {
            try
            {
                var png = ExportPathFor(item.Path, item.Entry!, sourceRoot, importDir);
                if (!File.Exists(png))
                {
                    missing++;
                    continue;
                }

                var result = ImportInto(item.File!, item.Entry!, png);
                if (result == ImportResult.SkippedSamePixels)
                {
                    same++;
                    continue;
                }
                item.File!.SaveWithOneTimeBackup();
                imported++;
            }
            catch
            {
                failed++;
            }
        }

        return new BatchImportResult(imported, missing, same, failed);
    }

    public static ImportResult ImportInto(PhyreTextureFile file, PhyreTextureEntry entry, string importPath)
    {
        if (!importPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("导入只支持 PNG。");

        using var importedForCompare = new Bitmap(importPath);
        using var originalDisplay = TextureCodec.DecodeToBitmap(file, entry);
        originalDisplay.RotateFlip(RotateFlipType.RotateNoneFlipY);
        if (BitmapMd5(originalDisplay) == BitmapMd5(importedForCompare))
            return ImportResult.SkippedSamePixels;

        using var image = new Bitmap(importPath);
        image.RotateFlip(RotateFlipType.RotateNoneFlipY);
        if (entry.Mipmap > 1)
        {
            var encodedMipChain = TextureCodec.EncodeMipChainFromBitmap(image, entry);
            file.ReplacePayload(entry, encodedMipChain);
        }
        else
        {
            var encoded = TextureCodec.EncodeFromBitmap(image, entry);
            file.ReplaceBaseLevelPayload(entry, encoded);
        }
        return ImportResult.Imported;
    }

    private static string ExportPathFor(string phyrePath, PhyreTextureEntry entry, string sourceRoot, string targetRoot)
    {
        var sourceDir = Path.GetDirectoryName(phyrePath) ?? "";
        var relativeDir = "";
        if (!string.IsNullOrEmpty(sourceRoot))
            relativeDir = Path.GetRelativePath(sourceRoot, sourceDir);
        if (relativeDir == ".")
            relativeDir = "";
        return Path.Combine(targetRoot, relativeDir, TextureCodec.ExportName(phyrePath, entry.Index));
    }

    private static string OutputPathFor(string phyrePath, string sourceRoot, string outputRoot)
    {
        var relative = Path.GetRelativePath(sourceRoot, phyrePath);
        return Path.Combine(outputRoot, relative);
    }

    private static string BitmapMd5(Bitmap bitmap)
    {
        using var normalized = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(normalized))
            g.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);

        var rect = new Rectangle(0, 0, normalized.Width, normalized.Height);
        var data = normalized.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            var bytes = new byte[stride * normalized.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return Convert.ToHexString(MD5.HashData(bytes));
        }
        finally
        {
            normalized.UnlockBits(data);
        }
    }
}

internal sealed record TextureManifestEntry(
    string SourceRelativePath,
    string PngRelativePath,
    string PngMd5,
    int Width,
    int Height,
    byte Format,
    int Mipmap);

internal sealed class TextureExportManifest
{
    public const string FileName = "dds.xml";

    private readonly Dictionary<string, TextureManifestEntry> _bySource;

    private TextureExportManifest(IEnumerable<TextureManifestEntry> entries)
    {
        _bySource = entries
            .GroupBy(x => NormalizeRelativePath(x.SourceRelativePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
    }

    public int Count => _bySource.Count;

    public bool TryGetBySource(string sourceRelativePath, out TextureManifestEntry entry)
    {
        return _bySource.TryGetValue(NormalizeRelativePath(sourceRelativePath), out entry!);
    }

    public static TextureManifestEntry CreateEntry(string sourceRoot, string outRoot, string phyrePath, string pngPath, PhyreTextureEntry entry)
    {
        return new TextureManifestEntry(
            NormalizeRelativePath(Path.GetRelativePath(sourceRoot, phyrePath)),
            NormalizeRelativePath(Path.GetRelativePath(outRoot, pngPath)),
            FileMd5(pngPath),
            entry.Width,
            entry.Height,
            entry.Format,
            (int)entry.Mipmap);
    }

    public static TextureExportManifest Load(string root)
    {
        var path = Path.Combine(root, FileName);
        if (!File.Exists(path))
            return new TextureExportManifest(Array.Empty<TextureManifestEntry>());

        try
        {
            var doc = XDocument.Load(path);
            var entries = doc.Root?
                .Element("entries")?
                .Elements("texture")
                .Select(x => new TextureManifestEntry(
                    NormalizeRelativePath((string?)x.Attribute("source") ?? ""),
                    NormalizeRelativePath((string?)x.Attribute("png") ?? ""),
                    ((string?)x.Attribute("md5") ?? "").ToUpperInvariant(),
                    (int?)x.Attribute("width") ?? 0,
                    (int?)x.Attribute("height") ?? 0,
                    ParseHexByte((string?)x.Attribute("format")),
                    (int?)x.Attribute("mipmap") ?? 1))
                .Where(x => !string.IsNullOrWhiteSpace(x.SourceRelativePath) && !string.IsNullOrWhiteSpace(x.PngRelativePath) && !string.IsNullOrWhiteSpace(x.PngMd5))
                .ToArray() ?? Array.Empty<TextureManifestEntry>();
            return new TextureExportManifest(entries);
        }
        catch
        {
            // 索引只用于加速；损坏时回退到逐个解析，不影响导入能力。
            return new TextureExportManifest(Array.Empty<TextureManifestEntry>());
        }
    }

    public static void Save(string outRoot, IEnumerable<TextureManifestEntry> entries)
    {
        Directory.CreateDirectory(outRoot);
        var ordered = entries
            .OrderBy(x => x.PngRelativePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var doc = new XDocument(
            new XElement("PhyreTextureExportManifest",
                new XAttribute("version", "1"),
                new XAttribute("createdUtc", DateTime.UtcNow.ToString("O")),
                new XElement("entries",
                    ordered.Select(x => new XElement("texture",
                        new XAttribute("source", x.SourceRelativePath),
                        new XAttribute("png", x.PngRelativePath),
                        new XAttribute("md5", x.PngMd5),
                        new XAttribute("width", x.Width),
                        new XAttribute("height", x.Height),
                        new XAttribute("format", $"0x{x.Format:X2}"),
                        new XAttribute("mipmap", x.Mipmap))))));
        doc.Save(Path.Combine(outRoot, FileName));
    }

    public static bool IsPngUnchanged(string pngPath, string exportedMd5)
    {
        return string.Equals(FileMd5(pngPath), exportedMd5, StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeRelativePath(string path)
    {
        return path.Replace('\\', '/');
    }

    public static string ToLocalPath(string relativePath)
    {
        return relativePath.Replace('/', Path.DirectorySeparatorChar);
    }

    private static string FileMd5(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(MD5.HashData(stream));
    }

    private static byte ParseHexByte(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return 0;
        value = value.Trim();
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            value = value[2..];
        return byte.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out var parsed) ? parsed : (byte)0;
    }
}
