using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace PopWwGui;

public partial class MainWindow : Window
{
    private Process? _process;
    private bool _cancelled;
    private bool _busy;
    private bool English => LanguageBox.SelectedIndex == 1;
    private string T(string vietnamese, string english) => English ? english : vietnamese;

    public MainWindow()
    {
        InitializeComponent();
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\Prince of Persia The Warrior Within";
        if (Directory.Exists(game)) GamePath.Text = game;
        string bundledFont = Path.Combine(AppContext.BaseDirectory, "default-font");
        if (File.Exists(Path.Combine(bundledFont, "encoding.tsv"))) FontInputPath.Text = bundledFont;
        string? root = FindRepoRoot();
        if (root is not null)
        {
            string ttf = Path.Combine(root, "UTM-Trajan-Pro-Bold.ttf");
            if (File.Exists(ttf)) TtfPath.Text = ttf;
            string edited = Path.Combine(root, "ban_dich");
            if (File.Exists(Path.Combine(edited, "english_text.tsv"))) EditedPath.Text = edited;
            string original = Path.Combine(root, "backup_before_english_import", "prince.bf");
            if (File.Exists(original)) ArchivePath.Text = original;
        }
        Closing += Window_Closing;
        ApplyLanguage();
    }

    private void LanguageBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (IsInitialized) ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        Title = T("Prince of Persia: Warrior Within — Công cụ Việt hóa", "Prince of Persia: Warrior Within — Localization Tool");
        HeadingText.Text = T("Công cụ Việt hóa Warrior Within", "Warrior Within Localization Tool");
        IntroText.Text = T("Xuất dữ liệu, tạo font từ TTF và nhập text + font trực tiếp vào game. Công cụ không mở game.",
            "Export text, build a font from TTF, and import text and fonts into the game. This tool never launches the game.");
        GameLabel.Text = T("Thư mục game", "Game folder");
        ArchiveLabel.Text = T("prince.bf nguồn", "Source prince.bf");
        ArchivePath.ToolTip = T("Để trống để dùng prince.bf trong thư mục game. Chọn bản sao gốc nếu archive hiện tại đã được dịch.",
            "Leave blank to use prince.bf in the game folder. Select an original backup if the installed archive is already translated.");
        foreach (var button in new[] { BrowseGameButton, BrowseArchiveButton, BrowseExportButton,
                     BrowseTtfButton, BrowseBundleOutputButton, BrowseEditedButton, BrowseEncodingButton })
            button.Content = T("Chọn...", "Browse...");
        ExportTab.Header = T("1. Xuất dữ liệu", "1. Export data");
        ExportIntro.Text = T("Xuất bảng dịch menu, phụ đề, POPData; ảnh atlas, CSV tọa độ và các dữ liệu khảo sát.",
            "Export menu, subtitle and POPData tables, the font atlas, glyph coordinates and research data.");
        ExportLabel.Text = T("Thư mục xuất", "Output folder");
        ExportHint.Text = T("Thư mục đích phải trống. Sửa cột translation trong các tệp TSV sau khi xuất.",
            "The output folder must be empty. Edit the translation column in the exported TSV files.");
        ExportButton.Content = T("Xuất text + font", "Export text + font");
        FontTab.Header = T("2. Tạo font từ TTF", "2. Build font from TTF");
        FontIntro.Text = T("Tạo atlas 1024 × 256, FONTDESC, bảng mã Unicode → byte game và ảnh xem từ TTF.",
            "Build a 1024 × 256 atlas, FONTDESC, Unicode-to-game-byte mapping and preview from a TTF.");
        TtfLabel.Text = T("Tệp TTF", "TTF file");
        BundleOutputLabel.Text = T("Thư mục bundle mới", "New font bundle folder");
        FontHint.Text = T("Bộ font phải có đủ 134 ký tự Việt. Bản dịch TSV vẫn viết Unicode bình thường.",
            "The font must contain all 134 Vietnamese characters. Write translations as normal Unicode in the TSV files.");
        BuildFontButton.Content = T("Tạo atlas và bảng mã", "Build atlas and mapping");
        ImportTab.Header = T("3. Nhập bản dịch", "3. Import translation");
        ImportIntro.Text = T("Nhập TSV tiếng Việt cùng font mới và cài trực tiếp vào thư mục game. File cũ được sao lưu tự động.",
            "Import translated TSV files and a font directly into the game folder. Existing files are backed up automatically.");
        EditedLabel.Text = T("Thư mục TSV đã sửa", "Edited TSV folder");
        FontInputLabel.Text = T("Font mới (thư mục bundle hoặc atlas.png; bỏ trống nếu chỉ nhập text)",
            "New font (bundle folder or atlas.png; leave blank for text only)");
        EncodingLabel.Text = T("Bảng mã encoding.tsv (để trống để lấy từ bundle hoặc thư mục TSV/fonts)",
            "Encoding table (leave blank to use the bundle or TSV/fonts/encoding.tsv)");
        ImportHint.Text = T("Nếu prince.bf trong game đã có bản dịch, chọn bản prince.bf nguồn chưa dịch ở phía trên. Bản đang cài sẽ được sao lưu.",
            "If the installed prince.bf is already translated, select an untranslated source archive above. The installed file will be backed up.");
        InstallHint.Text = T("Cài vào thư mục game ở phía trên; sao lưu file cũ trước khi thay.",
            "Install to the selected game folder, backing up files before replacement.");
        ImportButton.Content = T("Nhập trực tiếp vào game", "Import directly into game");
        CancelButton.Content = T("Hủy", "Cancel");
        if (!_busy) StatusText.Text = T("Sẵn sàng", "Ready");
    }

    private static string? FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "PopWwTool", "PopWwTool.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    private static string? PickFolder(string current, string description)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        return dialog.ShowDialog() == Forms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    private static string? PickFile(string current, string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = filter, CheckFileExists = true };
        if (File.Exists(current)) dialog.FileName = current;
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private void BrowseGame_Click(object sender, RoutedEventArgs e) =>
        GamePath.Text = PickFolder(GamePath.Text, T("Chọn thư mục cài đặt Warrior Within", "Select the Warrior Within installation folder")) ?? GamePath.Text;
    private void BrowseArchive_Click(object sender, RoutedEventArgs e) =>
        ArchivePath.Text = PickFile(ArchivePath.Text, "Prince archive|*.bf|All files|*.*") ?? ArchivePath.Text;
    private void BrowseExport_Click(object sender, RoutedEventArgs e) =>
        ExportPath.Text = PickFolder(ExportPath.Text, T("Chọn thư mục trống để xuất", "Select an empty export folder")) ?? ExportPath.Text;
    private void BrowseTtf_Click(object sender, RoutedEventArgs e) =>
        TtfPath.Text = PickFile(TtfPath.Text, "TrueType font|*.ttf|All files|*.*") ?? TtfPath.Text;
    private void BrowseBundleOutput_Click(object sender, RoutedEventArgs e) =>
        BundleOutputPath.Text = PickFolder(BundleOutputPath.Text, T("Chọn thư mục trống cho font bundle", "Select an empty font bundle folder")) ?? BundleOutputPath.Text;
    private void BrowseEdited_Click(object sender, RoutedEventArgs e) =>
        EditedPath.Text = PickFolder(EditedPath.Text, T("Chọn thư mục chứa các bảng TSV", "Select the folder containing the TSV tables")) ?? EditedPath.Text;
    private void BrowseBundle_Click(object sender, RoutedEventArgs e) =>
        FontInputPath.Text = PickFolder(FontInputPath.Text, T("Chọn thư mục bundle font", "Select a font bundle folder")) ?? FontInputPath.Text;
    private void BrowseAtlas_Click(object sender, RoutedEventArgs e) =>
        FontInputPath.Text = PickFile(FontInputPath.Text, "Atlas PNG|*.png|All files|*.*") ?? FontInputPath.Text;
    private void BrowseEncoding_Click(object sender, RoutedEventArgs e) =>
        EncodingPath.Text = PickFile(EncodingPath.Text, "Encoding table|*.tsv|All files|*.*") ?? EncodingPath.Text;
    private string RequiredFile(string value, string label)
    {
        if (string.IsNullOrWhiteSpace(value) || !File.Exists(value))
            throw new InvalidOperationException($"{label}: {T("không tìm thấy tệp", "file not found")}.");
        return Path.GetFullPath(value);
    }

    private string RequiredFolder(string value, string label)
    {
        if (string.IsNullOrWhiteSpace(value) || !Directory.Exists(value))
            throw new InvalidOperationException($"{label}: {T("không tìm thấy thư mục", "folder not found")}.");
        return Path.GetFullPath(value);
    }

    private string GameDirectory()
    {
        string game = RequiredFolder(GamePath.Text.Trim(), T("Thư mục game", "Game folder"));
        if (!File.Exists(Path.Combine(game, "POPData.BF")) || !Directory.Exists(Path.Combine(game, "Menu")))
            throw new InvalidOperationException(T("Thư mục game thiếu POPData.BF hoặc Menu.", "The game folder is missing POPData.BF or Menu."));
        return game;
    }

    private string SourceArchive(string game)
    {
        string path = string.IsNullOrWhiteSpace(ArchivePath.Text)
            ? Path.Combine(game, "prince.bf") : ArchivePath.Text.Trim();
        return RequiredFile(path, T("prince.bf nguồn", "Source prince.bf"));
    }

    private static bool IsInside(string path, string parent)
    {
        string relative = Path.GetRelativePath(parent, path);
        return relative == "." || (!relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && relative != ".." && !Path.IsPathRooted(relative));
    }

    private string EmptyOutput(string path, string? protectedGame)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException(T("Hãy chọn thư mục kết quả.", "Select an output folder."));
        path = Path.GetFullPath(path.Trim());
        if (protectedGame is not null && IsInside(path, protectedGame))
            throw new InvalidOperationException(T("Thư mục kết quả không được nằm trong thư mục game.", "The output folder cannot be inside the game folder."));
        if (Directory.Exists(path) && Directory.EnumerateFileSystemEntries(path).Any())
            throw new InvalidOperationException(T("Thư mục kết quả đã có dữ liệu. Hãy chọn thư mục trống.", "The output folder is not empty. Select an empty folder."));
        if (File.Exists(path)) throw new InvalidOperationException(T("Đường dẫn kết quả đang là một tệp.", "The output path is a file."));
        return path;
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            string game = GameDirectory();
            string archive = SourceArchive(game);
            string output = EmptyOutput(ExportPath.Text, game);
            await RunToolAsync("PopWwTool", ["export-project", game, archive, output], output);
        }
        catch (Exception ex) { Fail(ex); }
    }

    private async void BuildFont_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            string ttf = RequiredFile(TtfPath.Text.Trim(), "TTF");
            string output = EmptyOutput(BundleOutputPath.Text, Directory.Exists(GamePath.Text) ? Path.GetFullPath(GamePath.Text) : null);
            if (await RunToolAsync("FontBuilder", [ttf, output, "game-byte"], output) &&
                File.Exists(Path.Combine(output, "encoding.tsv"))) FontInputPath.Text = output;
        }
        catch (Exception ex) { Fail(ex); }
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            string game = GameDirectory();
            string archive = SourceArchive(game);
            string edited = RequiredFolder(EditedPath.Text.Trim(), T("Thư mục TSV", "TSV folder"));
            RequiredFile(Path.Combine(edited, "english_text.tsv"), "english_text.tsv");
            if (GameInstaller.IsGameRunning())
                throw new InvalidOperationException(T("Hãy đóng POP2.exe trước khi nhập bản dịch.", "Close POP2.exe before importing the translation."));
            string font = string.IsNullOrWhiteSpace(FontInputPath.Text) ? "-" : Path.GetFullPath(FontInputPath.Text.Trim());
            if (font != "-" && !Directory.Exists(font) && !File.Exists(font))
                throw new InvalidOperationException(T("Không tìm thấy bundle font hoặc atlas PNG.", "Font bundle or atlas PNG not found."));
            string mapping = string.IsNullOrWhiteSpace(EncodingPath.Text) ? "-" : RequiredFile(EncodingPath.Text.Trim(), "encoding.tsv");
            if (font == "-" && mapping == "-" && !File.Exists(Path.Combine(edited, "fonts", "encoding.tsv")))
                throw new InvalidOperationException(T("Cần bảng mã encoding.tsv cho font Việt.", "The Vietnamese font requires an encoding.tsv mapping."));
            string output = Directory.CreateTempSubdirectory("PopWwGui-import-").FullName;
            bool installed = false;
            try
            {
                installed = await RunToolAsync("PopWwTool",
                    ["import-project", game, archive, edited, mapping, font, output], output,
                    async () =>
                    {
                        StatusText.Text = T("Đang cài vào game...", "Installing into the game...");
                        CancelButton.IsEnabled = false;
                        bool english = English;
                        string backup = await Task.Run(() => GameInstaller.Install(output, game,
                            message => Dispatcher.BeginInvoke(() => AppendLog(message)), english));
                        AppendLog(T("Bản sao lưu: ", "Backup: ") + backup);
                    }, game);
            }
            finally
            {
                if (installed)
                {
                    try { Directory.Delete(output, recursive: true); }
                    catch (IOException ex) { AppendLog(T("Không xóa được file tạm: ", "Could not delete temporary files: ") + ex.Message); }
                }
                else AppendLog(T("Nếu cần kiểm tra file tạm: ", "Temporary files for inspection: ") + output);
            }
        }
        catch (Exception ex) { Fail(ex); }
    }

    private ProcessStartInfo CreateStartInfo(string tool)
    {
        string bundled = Path.Combine(AppContext.BaseDirectory, "tools", tool, tool + ".exe");
        if (File.Exists(bundled))
            return new ProcessStartInfo(bundled);
        string? root = FindRepoRoot();
        string framework = tool == "FontBuilder" ? "net8.0-windows" : "net8.0";
        string? dll = root is null ? null : Path.Combine(root, "src", tool, "bin", "Release", framework, tool + ".dll");
        if (dll is null || !File.Exists(dll))
            throw new FileNotFoundException(T($"Không tìm thấy {tool}. Hãy dùng bản phát hành có thư mục tools.",
                $"{tool} was not found. Use a release package containing the tools folder."));
        var info = new ProcessStartInfo("dotnet");
        info.ArgumentList.Add(dll);
        return info;
    }

    private async Task<bool> RunToolAsync(string tool, IReadOnlyList<string> args, string output,
        Func<Task>? afterSuccess = null, string? successPath = null)
    {
        _busy = true;
        _cancelled = false;
        Tabs.IsEnabled = false;
        LanguageBox.IsEnabled = false;
        CancelButton.IsEnabled = true;
        Progress.IsIndeterminate = true;
        StatusText.Text = T("Đang xử lý...", "Working...");
        LogText.Clear();
        AppendLog($"{tool}: {string.Join(" ", args.Select(a => a.Contains(' ') ? "\"" + a + "\"" : a))}");
        bool succeeded = false;
        try
        {
            var info = CreateStartInfo(tool);
            foreach (string arg in args) info.ArgumentList.Add(arg);
            info.UseShellExecute = false;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.CreateNoWindow = true;
            info.WorkingDirectory = AppContext.BaseDirectory;
            using var process = new Process { StartInfo = info };
            _process = process;
            process.OutputDataReceived += (_, eventArgs) => { if (eventArgs.Data is not null) Dispatcher.BeginInvoke(() => AppendLog(eventArgs.Data)); };
            process.ErrorDataReceived += (_, eventArgs) => { if (eventArgs.Data is not null) Dispatcher.BeginInvoke(() => AppendLog(eventArgs.Data)); };
            if (!process.Start()) throw new InvalidOperationException(T($"Không khởi động được {tool}.", $"Could not start {tool}."));
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync();
            if (_cancelled)
            {
                StatusText.Text = T("Đã hủy", "Cancelled");
                AppendLog(T("Tác vụ đã hủy. Thư mục kết quả có thể chứa dữ liệu dở dang.",
                    "Task cancelled. The output folder may contain incomplete files."));
            }
            else if (process.ExitCode == 0)
            {
                _process = null;
                if (afterSuccess is not null) await afterSuccess();
                StatusText.Text = T("Hoàn tất", "Complete");
                AppendLog(T("Hoàn tất: ", "Complete: ") + (successPath ?? output));
                succeeded = true;
            }
            else
            {
                StatusText.Text = T("Có lỗi", "Error");
                AppendLog(T($"{tool} kết thúc với mã lỗi {process.ExitCode}.",
                    $"{tool} exited with code {process.ExitCode}."));
            }
        }
        finally
        {
            _process = null;
            _busy = false;
            Tabs.IsEnabled = true;
            LanguageBox.IsEnabled = true;
            CancelButton.IsEnabled = false;
            Progress.IsIndeterminate = false;
        }
        return succeeded;
    }

    private void AppendLog(string line)
    {
        if (LogText.Text.Length > 100_000) LogText.Text = LogText.Text[^80_000..];
        LogText.AppendText(line + Environment.NewLine);
        LogText.ScrollToEnd();
    }

    private void Fail(Exception ex)
    {
        StatusText.Text = T("Có lỗi", "Error");
        AppendLog(T("LỖI: ", "ERROR: ") + ex.Message);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _cancelled = true;
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_busy && _process is null)
        {
            e.Cancel = true;
            AppendLog(T("Hãy đợi cài đặt hoàn tất trước khi đóng cửa sổ.", "Wait for installation to finish before closing the window."));
            return;
        }
        if (_process is { HasExited: false })
        {
            _cancelled = true;
            try { _process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        }
    }
}
