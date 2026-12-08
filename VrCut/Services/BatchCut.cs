using System.Diagnostics;
using Core = VrView.Core;

namespace VrCut.Services;

/// <summary>
/// Command-line mode: cuts, one after another, every video of a folder (and its subfolders) that has parts
/// marked for removal in the viewer's vrview.json, as the window would, and replaces the originals.
/// <code>VrCut cortar &lt;carpeta&gt; [--prueba] [--copia]</code>
/// A phone folder (/sdcard/…) is used through adb; anything else is a folder of this computer.
/// </summary>
public static class BatchCut
{
    private const long SpaceMargin = 256L << 20;

    public static async Task<int> RunAsync(string[] args)
    {
        string? folder = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        bool dryRun = args.Contains("--prueba");
        bool keepOriginal = args.Contains("--copia");
        if (folder is null)
        {
            Console.WriteLine("Uso: VrCut cortar <carpeta> [--prueba] [--copia]");
            Console.WriteLine("  Corta todos los videos con partes marcadas para quitar en el vrview.json del visor.");
            Console.WriteLine("  --prueba  solo lista lo que cortaría, sin tocar nada");
            Console.WriteLine("  --copia   guarda cut_<nombre> en lugar de reemplazar el original");
            return 2;
        }
        foreach (var tool in new[] { "ffmpeg", "ffprobe" })
            if (ProcessRunner.Find(tool) is null)
            {
                Log($"❌ Falta instalar {tool}.");
                return 1;
            }

        bool onPhone = !Directory.Exists(folder);
        if (onPhone && await AdbService.GetDeviceAsync() is null)
        {
            Log("❌ No hay teléfono conectado por adb (o la carpeta no existe en esta computadora).");
            return 1;
        }
        folder = onPhone ? folder.TrimEnd('/') : Path.GetFullPath(folder);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            Log("⏹ Se detendrá al terminar el paso actual…");
            cts.Cancel();
        };
        string temp = TempFiles.FolderFor(Environment.ProcessId);
        try
        {
            return await RunCoreAsync(folder, onPhone, dryRun, keepOriginal, temp, cts.Token);
        }
        finally
        {
            TempFiles.TryDelete(temp);
        }
    }

    private sealed record Job(string Key, string Path, Core.VideoState State, long RemovedMs);

    private static async Task<int> RunCoreAsync(string folder, bool onPhone, bool dryRun, bool keepOriginal, string temp,
        CancellationToken ct)
    {
        var found = await FolderSettingsFinder.FindAsync(folder, onPhone, Path.Combine(temp, "meta"));
        if (found is not { } meta)
        {
            Log($"No hay {Core.FolderSettings.FileName} en {folder} ni en las carpetas de arriba.");
            return 0;
        }
        string Join(string relative) => onPhone
            ? meta.Folder.TrimEnd('/') + "/" + relative
            : Path.Combine(meta.Folder, relative.Replace('/', Path.DirectorySeparatorChar));

        var jobs = meta.Settings.VideosIn(meta.Relative)
            .Where(v => v.Entry.Cuts?.Ranges is { Count: > 0 })
            .Select(v => new Job(v.Key, Join(v.Key), meta.Settings.GetVideo(v.Key)!, Core.FolderSettings.RemovedMsOf(v.Entry)))
            .ToList();
        Log($"📄 {meta.Folder}/{Core.FolderSettings.FileName}: {jobs.Count} video(s) con cortes en {folder}");
        if (jobs.Count == 0)
            return 0;

        // Sizes, and which videos are still there.
        var sizes = onPhone
            ? (await AdbService.StatAsync(jobs.Select(j => j.Path))).ToDictionary(r => r.FullPath, r => r.Size)
            : jobs.Where(j => File.Exists(j.Path)).ToDictionary(j => j.Path, j => new FileInfo(j.Path).Length);
        var missing = jobs.Where(j => !sizes.ContainsKey(j.Path)).ToList();
        foreach (var j in missing)
            Log($"   ⚠ ya no existe: {j.Key}");
        // Smallest first: with little free space on the phone, each replaced video makes room for the next.
        jobs = jobs.Where(j => sizes.ContainsKey(j.Path)).OrderBy(j => sizes[j.Path]).ToList();

        long totalSize = jobs.Sum(j => sizes[j.Path]);
        long totalRemoved = jobs.Sum(j => j.RemovedMs);
        foreach (var j in jobs)
            Log($"   ✂ {j.Key}  ({MainWindow.FormatSize(sizes[j.Path])}, {j.State.Cuts.Count} corte(s), −{MainWindow.FormatDuration(j.RemovedMs)})");
        Log($"Total: {jobs.Count} video(s), {MainWindow.FormatSize(totalSize)}, se quitarán {MainWindow.FormatDuration(totalRemoved)}.");
        if (dryRun)
        {
            Log("Modo prueba: no se cortó nada.");
            return 0;
        }

        int done = 0, failed = 0, skipped = 0;
        long savedBytes = 0, savedMs = 0;
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < jobs.Count; i++)
        {
            if (ct.IsCancellationRequested)
                break;
            var job = jobs[i];
            Log($"[{i + 1}/{jobs.Count}] {job.Key}");
            try
            {
                var result = await CutOneAsync(job, meta.Folder, onPhone, keepOriginal, temp, ct);
                if (result is null)
                {
                    skipped++;
                    continue;
                }
                done++;
                savedBytes += result.Value.Saved;
                savedMs += result.Value.RemovedMs;
            }
            catch (OperationCanceledException)
            {
                Log("   ⏹ detenido; este video quedó como estaba.");
                break;
            }
            catch (Exception ex)
            {
                failed++;
                Log($"   ❌ {ex.Message.Split('\n')[0]}");
            }
            finally
            {
                TempFiles.TryDelete(Path.Combine(temp, "src"));
                TempFiles.TryDelete(Path.Combine(temp, "work"));
                TempFiles.TryDelete(Path.Combine(temp, "out"));
            }
        }

        Log($"🏁 Cortados: {done}, saltados: {skipped}, con error: {failed}. Se quitaron {MainWindow.FormatDuration(savedMs)} " +
            $"y se liberaron {MainWindow.FormatSize(Math.Max(0, savedBytes))} en {clock.Elapsed:h\\:mm\\:ss}.");
        return failed > 0 ? 1 : 0;
    }

    private static async Task<(long Saved, long RemovedMs)?> CutOneAsync(Job job, string jsonFolder, bool onPhone, bool keepOriginal,
        string temp, CancellationToken ct)
    {
        string name = job.Path[(job.Path.LastIndexOfAny(['/', '\\']) + 1)..];
        string outName = keepOriginal ? "cut_" + name : name;

        // The video, on this computer.
        string source = job.Path;
        if (onPhone)
        {
            source = Path.Combine(temp, "src", name);
            Directory.CreateDirectory(Path.GetDirectoryName(source)!);
            Log("   ⬇ copiando del teléfono…");
            await AdbService.PullAsync(job.Path, source, ct);
        }

        var info = await FfmpegService.GetInfoAsync(source);
        long durationMs = (long)Math.Round(info.Duration * 1000);
        if (!Core.CutList.BelongsTo(job.State.CutsDurationMs, durationMs))
        {
            Log("   ⚠ saltado: los cortes eran para otra versión del archivo (cambió la duración).");
            return null;
        }
        var keyframes = await FfmpegService.GetKeyframesAsync(source, info.StartTime, ct);
        var cuts = job.State.Cuts
            .Select(c => CutEngine.Snap(c.FromMs / 1000.0, c.ToMs / 1000.0, info.Duration, keyframes, snap: true))
            .OfType<(double From, double To)>()
            .Select(c => new CutRange(c.From, c.To))
            .ToList();
        if (cuts.Count == 0)
        {
            Log("   ⚠ saltado: los cortes son demasiado cortos.");
            return null;
        }
        var keep = CutEngine.ComputeKeepRanges(cuts, info.Duration);

        string output = onPhone || keepOriginal
            ? Path.Combine(onPhone ? Path.Combine(temp, "out") : Path.GetDirectoryName(source)!, outName)
            : source;
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        long inSize = new FileInfo(source).Length;
        var progress = new Progress<(double Fraction, string Message)>(_ => { });
        Log($"   ✂ cortando {cuts.Count} parte(s)…");
        await CutEngine.ExportAsync(source, output, keep, Path.Combine(temp, "work"), progress, ct);
        long outSize = new FileInfo(output).Length;

        if (onPhone)
        {
            string target = keepOriginal ? job.Path[..(job.Path.LastIndexOf('/') + 1)] + outName : job.Path;
            string dir = job.Path[..job.Path.LastIndexOf('/')];
            long free = await AdbService.FreeBytesAsync(dir);
            if (!keepOriginal && free >= 0 && free < outSize + SpaceMargin)
            {
                // No room for both: the original goes first; its copy here puts it back if sending fails.
                Log($"   ⬆ enviando al teléfono (solo hay {MainWindow.FormatSize(free)} libres: se borra antes el original)…");
                await AdbService.DeleteAsync(job.Path);
                try
                {
                    await AdbService.ReplaceAsync(output, target, CancellationToken.None);
                }
                catch
                {
                    Log("   ↩ no se pudo enviar; devolviendo el original al teléfono…");
                    await AdbService.ReplaceAsync(source, job.Path, CancellationToken.None);
                    throw;
                }
            }
            else
            {
                if (free >= 0 && free < outSize + SpaceMargin)
                    throw new IOException($"no hay espacio en el teléfono para la copia ({MainWindow.FormatSize(free)} libres).");
                Log("   ⬆ enviando al teléfono…");
                await AdbService.ReplaceAsync(output, target, CancellationToken.None);
            }
        }

        // The viewer's file: spots and position follow the cuts, the applied cuts are cleared.
        var removed = Core.CutList.Complement(
            keep.Select(k => new Core.CutRange((long)Math.Round(k.From * 1000), (long)Math.Round(k.To * 1000))), durationMs);
        var viewer = new ViewerMetadata
        {
            Folder = jsonFolder, Key = job.Key, OnPhone = onPhone, Settings = new Core.FolderSettings(),
        };
        string targetKey = keepOriginal ? viewer.SiblingKey(outName) : job.Key;
        var edit = await ViewerMetadataService.ApplyEditAsync(viewer, targetKey, removed, Path.Combine(temp, "meta"), CancellationToken.None);
        long removedMs = removed.Sum(r => r.LengthMs);
        Log($"   ✅ {MainWindow.FormatSize(inSize)} → {MainWindow.FormatSize(outSize)}, −{MainWindow.FormatDuration(removedMs)}, " +
            $"{edit.Spots} marca(s) reacomodadas");
        return (inSize - outSize, removedMs);
    }

    private static void Log(string text) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} {text}");
}
