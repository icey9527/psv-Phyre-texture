using ps3_Phyre_texture.Core;

namespace ps3_Phyre_texture;

internal static class CliMode
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0)
            return false;

        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "export" when args.Length >= 3:
                    ExportDirectory(args[1], args[2]);
                    return true;
                case "import" when args.Length >= 4:
                    ImportDirectory(args[1], args[2], args[3]);
                    return true;
                case "selftest" when args.Length >= 2:
                    SelfTest(args[1]);
                    return true;
                case "-h":
                case "--help":
                case "help":
                    PrintHelp();
                    return true;
                default:
                    PrintHelp();
                    exitCode = 2;
                    return true;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            exitCode = 1;
            return true;
        }
    }

    private static void ExportDirectory(string sourceDir, string outDir)
    {
        var (ok, fail) = TextureBatch.ExportDirectoryParallel(sourceDir, outDir, new Progress<string>(Console.WriteLine));
        Console.WriteLine($"Export done. ok={ok}, fail={fail}");
    }

    private static void ImportDirectory(string sourceDir, string importDir, string outputDir)
    {
        var result = TextureBatch.ImportDirectoryParallel(sourceDir, importDir, outputDir, new Progress<string>(Console.WriteLine));
        Console.WriteLine($"Import done. imported={result.Imported}, missing={result.Missing}, same={result.Same}, failed={result.Failed}");
    }

    private static void SelfTest(string listPath)
    {
        if (!File.Exists(listPath))
            throw new FileNotFoundException("找不到 sample_formats.txt", listPath);

        var baseDir = AppContext.BaseDirectory;
        var work = Path.Combine(baseDir, "_selftest_cli");
        var srcRoot = Path.Combine(work, "src");
        var pngRoot = Path.Combine(work, "png");
        var outRoot = Path.Combine(work, "out");
        Directory.CreateDirectory(srcRoot);
        Directory.CreateDirectory(pngRoot);
        Directory.CreateDirectory(outRoot);

        var ok = 0;
        var fail = 0;

        foreach (var line in File.ReadAllLines(listPath))
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#"))
                continue;

            // Support both actual TAB and the common textual placeholder "`t".
            var normalized = line.Replace("`t", "\t");
            var parts = normalized.Split(new[] { '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;

            var fmt = parts[0].Trim();
            var src = parts[1].Trim();
            if (!File.Exists(src))
            {
                Console.WriteLine($"[MISS] {fmt} {src}");
                fail++;
                continue;
            }

            try
            {
                var name = Path.GetFileName(src);
                var tempSrc = Path.Combine(srcRoot, name);
                File.Copy(src, tempSrc, true);

                var (eok, efail) = TextureBatch.ExportDirectoryParallel(srcRoot, pngRoot, new Progress<string>(_ => { }));
                if (efail != 0 || eok == 0)
                    throw new InvalidOperationException($"导出失败: ok={eok}, fail={efail}");

                // No edits: should be all skipped-same.
                var r = TextureBatch.ImportDirectoryParallel(srcRoot, pngRoot, outRoot, new Progress<string>(_ => { }));
                if (r.Failed != 0)
                    throw new InvalidOperationException($"导入失败: failed={r.Failed} missing={r.Missing}");

                ok++;
                Console.WriteLine($"[OK] {fmt} {name} imported={r.Imported} same={r.Same} missing={r.Missing}");
            }
            catch (Exception ex)
            {
                fail++;
                Console.WriteLine($"[FAIL] {fmt} {src} {ex.Message}");
            }
            finally
            {
                foreach (var f in Directory.GetFiles(srcRoot, "*", SearchOption.TopDirectoryOnly))
                    File.Delete(f);
            }
        }

        Console.WriteLine($"SelfTest done. ok={ok}, fail={fail}. WorkDir={work}");
    }

    private static void PrintHelp()
    {
        var exe = Path.GetFileName(Environment.ProcessPath) ?? "psv-Phyre-texture.exe";
        Console.WriteLine("psv-Phyre-texture");
        Console.WriteLine("GUI:    psv-Phyre-texture.exe");
        Console.WriteLine($"Export: {exe} export <phyre-dir> <png-out-dir>");
        Console.WriteLine($"Import: {exe} import <phyre-dir> <png-dir> <patched-phyre-out-dir>");
        Console.WriteLine($"Test:   {exe} selftest <sample_formats.txt>");
        Console.WriteLine("Import file names use: originalName.0.png");
        Console.WriteLine("Subdirectories are preserved in export/import mode. Import only writes changed .dds.phyre / .png.phyre files to the output directory.");
    }

}