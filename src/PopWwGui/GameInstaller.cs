using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PopWwGui;

internal static class GameInstaller
{
    private sealed record Item(string Source, string Target, string Backup, string Incoming);

    public static bool IsGameRunning() => Process.GetProcessesByName("POP2").Length != 0;

    public static string Install(string stagedOutput, string game, Action<string> log, bool english = false)
    {
        string T(string vi, string en) => english ? en : vi;
        if (IsGameRunning()) throw new InvalidOperationException(T("Hãy đóng POP2.exe trước khi nhập bản dịch.", "Close POP2.exe before importing the translation."));
        stagedOutput = Path.GetFullPath(stagedOutput);
        game = Path.GetFullPath(game);
        string backupRoot = Path.Combine(game, "POP-WW-backups",
            DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        var files = new List<(string source, string relative)>();
        foreach (string name in new[] { "POP2.exe", "prince.bf", "POPData.BF" })
        {
            string source = Path.Combine(stagedOutput, name);
            if (File.Exists(source)) files.Add((source, name));
        }
        string menu = Path.Combine(stagedOutput, "Menu");
        if (Directory.Exists(menu))
            foreach (string source in Directory.EnumerateFiles(menu, "*.MGM"))
                files.Add((source, Path.Combine("Menu", Path.GetFileName(source))));
        if (files.Count == 0) throw new InvalidDataException(T("Bộ nhập không tạo file nào để cài.", "The importer produced no files to install."));

        var items = files.Select(f => new Item(f.source, Path.Combine(game, f.relative),
            Path.Combine(backupRoot, f.relative),
            Path.Combine(game, f.relative) + ".popww-" + Guid.NewGuid().ToString("N") + ".incoming")).ToList();
        var installed = new List<Item>();
        try
        {
            foreach (Item item in items)
            {
                if (!File.Exists(item.Target)) throw new FileNotFoundException(T("Thiếu file game", "Game file missing"), item.Target);
                Directory.CreateDirectory(Path.GetDirectoryName(item.Backup)!);
                File.Copy(item.Source, item.Incoming, overwrite: false);
                if (!SameHash(item.Source, item.Incoming))
                    throw new IOException(T("Kiểm tra bản sao thất bại: ", "File copy verification failed: ") + item.Target);
                log(T("Đã chuẩn bị: ", "Prepared: ") + Path.GetFileName(item.Target));
            }
            if (IsGameRunning()) throw new InvalidOperationException(T("POP2.exe vừa được mở; dừng trước khi thay file.", "POP2.exe was opened; close it before replacing files."));
            foreach (Item item in items)
            {
                File.Replace(item.Incoming, item.Target, item.Backup);
                installed.Add(item);
                log(T("Đã cài: ", "Installed: ") + item.Target);
            }
            File.WriteAllText(Path.Combine(backupRoot, "install_report.txt"),
                "Backup created before direct import." + Environment.NewLine +
                string.Join(Environment.NewLine, items.Select(i => i.Target)) + Environment.NewLine,
                new UTF8Encoding(false));
            return backupRoot;
        }
        catch
        {
            var rollbackErrors = new List<string>();
            foreach (Item item in installed.AsEnumerable().Reverse())
            {
                try
                {
                    string rollback = item.Target + ".popww-rollback-" + Guid.NewGuid().ToString("N");
                    File.Copy(item.Backup, rollback);
                    File.Replace(rollback, item.Target, null);
                    log(T("Đã khôi phục: ", "Restored: ") + item.Target);
                }
                catch (Exception ex) { rollbackErrors.Add(item.Target + ": " + ex.Message); }
            }
            if (rollbackErrors.Count != 0)
                throw new IOException(T("Cài đặt lỗi và không thể tự khôi phục một số file. Bản sao lưu: ",
                    "Installation failed and some files could not be restored automatically. Backup: ") +
                    backupRoot + Environment.NewLine + string.Join(Environment.NewLine, rollbackErrors));
            throw;
        }
        finally
        {
            foreach (Item item in items)
                if (File.Exists(item.Incoming)) File.Delete(item.Incoming);
        }
    }

    private static bool SameHash(string source, string copied)
    {
        using var first = File.OpenRead(source);
        using var second = File.OpenRead(copied);
        return first.Length == second.Length &&
            SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
    }
}
