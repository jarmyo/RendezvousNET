using System.Text;

namespace VrCut.Services;

public sealed class CutRange(double from, double to)
{
    public double From { get; } = from;
    public double To { get; } = to;
    public string Text => $"{TimeFormat.Format(From)}  →  {TimeFormat.Format(To)}   ({TimeFormat.Format(To - From)})";
}

public static class TimeFormat
{
    public static string Format(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss\.f") : ts.ToString(@"mm\:ss\.f");
    }
}

public static class CutEngine
{
    /// <summary>
    /// A part to remove, made exportable: ends near the start or the end reach them, and (with
    /// <paramref name="snap"/>) its end moves forward to the next keyframe, because with stream copy the next
    /// kept part must start on one; snapping forward leaves nothing of the removed scene in the output.
    /// Null when the part is too short.
    /// </summary>
    public static (double From, double To)? Snap(double a, double b, double duration, double[] keyframes, bool snap)
    {
        double from = Math.Min(a, b), to = Math.Max(a, b);
        if (from < 0.05)
            from = 0;
        if (to > duration - 0.05)
            to = duration;
        else if (snap && keyframes.Length > 0)
            to = keyframes.FirstOrDefault(k => k >= to - 0.001, duration);
        return to - from < 0.05 ? null : (from, to);
    }

    public static List<(double From, double To)> ComputeKeepRanges(IEnumerable<CutRange> cuts, double duration)
    {
        var keep = new List<(double, double)>();
        double pos = 0;
        foreach (var c in cuts.OrderBy(c => c.From))
        {
            if (c.From > pos + 0.05)
                keep.Add((pos, c.From));
            pos = Math.Max(pos, Math.Min(c.To, duration));
        }
        if (duration > pos + 0.05)
            keep.Add((pos, duration));
        return keep;
    }

    /// <summary>
    /// Copies the kept ranges without re-encoding and joins them into <paramref name="output"/>.
    /// </summary>
    public static async Task ExportAsync(string input, string output, List<(double From, double To)> keep,
        string workDir, IProgress<(double Fraction, string Message)> progress, CancellationToken ct)
    {
        if (keep.Count == 0)
            throw new InvalidOperationException("Los cortes eliminan todo el video.");

        Directory.CreateDirectory(workDir);
        var segments = new List<string>();
        try
        {
            for (int i = 0; i < keep.Count; i++)
            {
                var (from, to) = keep[i];
                progress.Report(((double)i / (keep.Count + 1), $"Copiando parte {i + 1} de {keep.Count}…"));
                // A tiny offset keeps ffmpeg from seeking back to the previous keyframe due to rounding.
                double start = from > 0 ? from + 0.0005 : 0;
                string seg = Path.Combine(workDir, $"seg{i:D3}.mp4");
                string errors = await ProcessRunner.RunForErrorsAsync("ffmpeg",
                [
                    "-hide_banner", "-loglevel", "error", "-y",
                    "-ss", FfmpegService.Num(start), "-i", input, "-t", FfmpegService.Num(to - start),
                    "-map", "0:v", "-map", "0:a?", "-c", "copy", "-map_metadata", "0",
                    "-avoid_negative_ts", "make_zero", "-strict", "unofficial", seg
                ], ct);
                segments.Add(seg);
                await VerifyAsync(seg, to - start, errors, $"la parte {i + 1}");
            }

            progress.Report(((double)keep.Count / (keep.Count + 1), "Uniendo partes…"));
            string list = Path.Combine(workDir, "list.txt");
            await File.WriteAllLinesAsync(list,
                segments.Select(s => $"file '{s.Replace("'", @"'\''")}'"), new UTF8Encoding(false), ct);

            string tmpOut = output + ".part.mp4";
            string joinErrors = await ProcessRunner.RunForErrorsAsync("ffmpeg",
            [
                "-hide_banner", "-loglevel", "error", "-y",
                "-f", "concat", "-safe", "0", "-i", list,
                // Only picture and sound: the parts may carry a timecode track ("tmcd", made by the MP4 muxer
                // from the original's timecode tag) that the joined file cannot copy; it is made again anyway.
                "-map", "0:v", "-map", "0:a?", "-c", "copy", "-map_metadata", "0",
                "-movflags", "+faststart", "-strict", "unofficial", tmpOut
            ], ct);
            try
            {
                await VerifyAsync(tmpOut, keep.Sum(k => k.To - k.From), joinErrors, "el video unido");
            }
            catch
            {
                File.Delete(tmpOut);
                throw;
            }

            if (new FileInfo(tmpOut).Length >= new FileInfo(input).Length)
            {
                File.Delete(tmpOut);
                throw new InvalidOperationException("El resultado no es más pequeño que el original; se canceló.");
            }

            File.Move(tmpOut, output, overwrite: true);
        }
        finally
        {
            foreach (var s in segments)
                File.Delete(s);
        }
    }

    /// <summary>How much shorter than asked a copied part may be (the last frames and the sound's padding).</summary>
    private const double MissingSeconds = 1.0;

    /// <summary>
    /// ffmpeg ends with success when the input stops being readable halfway ("partial file"): the result plays,
    /// but its end is missing. Nothing may replace an original before its length is checked.
    /// </summary>
    private static async Task VerifyAsync(string file, double expected, string errors, string what)
    {
        double actual = (await FfmpegService.GetInfoAsync(file)).Duration;
        if (actual < expected - MissingSeconds)
            throw new InvalidDataException(
                $"Corte incompleto ({what}): dura {TimeFormat.Format(actual)} y debía durar {TimeFormat.Format(expected)}; el original no se tocó."
                + (errors.Length > 0 ? " ffmpeg: " + errors.Split('\n')[0] : ""));
        if (errors.Contains("partial file", StringComparison.OrdinalIgnoreCase)
            || errors.Contains("Input/output error", StringComparison.OrdinalIgnoreCase)
            || errors.Contains("corrupt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"ffmpeg no pudo leer bien {what}: {errors.Split('\n')[0]}; el original no se tocó.");
    }
}
