using System.Diagnostics;

namespace Shrike.Core.Recording;

/// <summary>
/// Which of ffmpeg's hardware video encoders this machine actually exposes. Detected once by asking
/// ffmpeg for its encoder list (<c>-encoders</c>) and matching the names we care about; export prefers a
/// hardware encoder (Intel QSV / NVIDIA NVENC / AMD AMF) over the software <c>libx264</c>/<c>libx265</c>
/// path when one is present, because it's far faster and cooler. Software is always the fallback, so
/// export never depends on hardware being there.
/// </summary>
public static class HardwareEncoders
{
    /// <summary>An ffmpeg hardware encoder we know how to drive, newest/preferred first.</summary>
    public sealed record HwEncoder(string Name, ExportCodec Codec, string QualityFlag)
    {
        /// <summary>Args that set the quality target for this encoder at a given CRF-equivalent value.</summary>
        public IEnumerable<string> QualityArgs(int crf) => new[] { QualityFlag, crf.ToString() };
    }

    // In preference order. QSV first (Intel Arc), then NVENC, then AMF. A machine without the matching GPU
    // still sees all of them listed, so Best() verifies each with a test encode before choosing it.
    private static readonly HwEncoder[] Hevc =
    {
        new("hevc_qsv", ExportCodec.H265, "-global_quality"),
        new("hevc_nvenc", ExportCodec.H265, "-cq"),
        new("hevc_amf", ExportCodec.H265, "-qp_p"),
    };

    private static readonly HwEncoder[] Avc =
    {
        new("h264_qsv", ExportCodec.H264, "-global_quality"),
        new("h264_nvenc", ExportCodec.H264, "-cq"),
        new("h264_amf", ExportCodec.H264, "-qp_p"),
    };

    private static HashSet<string>? _available;
    private static readonly Dictionary<string, bool> _works = new();
    private static readonly object _lock = new();

    /// <summary>
    /// The best hardware encoder for a codec that actually runs on this machine, or null to fall back to
    /// software. <c>ffmpeg -encoders</c> lists every encoder the build was compiled with (a static build
    /// lists QSV, NVENC and AMF everywhere), so each listed candidate is confirmed with a one-frame test
    /// encode, in preference order, stopping at the first that succeeds. Results are cached per encoder.
    /// Blocking (~0.5s per candidate on first use): call it off the UI thread.
    /// </summary>
    public static HwEncoder? Best(ExportCodec codec, string? ffmpegPath = null)
    {
        var exe = ffmpegPath ?? Ffmpeg.Locate();
        if (exe is null) return null;
        var set = Available(exe);
        var table = codec switch
        {
            ExportCodec.H265 => Hevc,
            ExportCodec.H264 => Avc,
            _ => Array.Empty<HwEncoder>(),
        };
        return table.FirstOrDefault(e => set.Contains(e.Name) && Works(exe, e.Name));
    }

    /// <summary>Names of hardware encoders ffmpeg reports as built in (not necessarily usable on this
    /// hardware — see <see cref="Best"/>). Cached after first probe.</summary>
    public static HashSet<string> Available(string? ffmpegPath = null)
    {
        lock (_lock)
        {
            if (_available is not null) return _available;
            var exe = ffmpegPath ?? Ffmpeg.Locate();
            _available = exe is null ? new HashSet<string>() : Probe(exe);
            return _available;
        }
    }

    /// <summary>Forget the cached probes (tests).</summary>
    public static void ResetCache()
    {
        lock (_lock) { _available = null; _works.Clear(); }
    }

    /// <summary>Whether <paramref name="encoder"/> can open and encode a frame on this machine's hardware.</summary>
    private static bool Works(string exe, string encoder)
    {
        lock (_lock)
            if (_works.TryGetValue(encoder, out var cached)) return cached;

        bool ok;
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            foreach (var a in new[]
                     {
                         "-hide_banner", "-loglevel", "error", "-f", "lavfi",
                         "-i", "color=black:size=256x256:rate=30", "-frames:v", "1",
                         "-c:v", encoder, "-f", "null", "-",
                     })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) ok = false;
            else
            {
                // Drain both pipes so a chatty failure can't block on a full buffer.
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(10000))
                {
                    try { p.Kill(entireProcessTree: true); } catch { /* ignore */ }
                    ok = false;
                }
                else ok = p.ExitCode == 0;
            }
        }
        catch
        {
            ok = false;
        }

        lock (_lock) _works[encoder] = ok;
        return ok;
    }

    /// <summary>Parse the encoder names we recognise out of <c>ffmpeg -encoders</c>. Public for headless tests.</summary>
    public static HashSet<string> ParseEncoderList(string encodersOutput)
    {
        var known = Hevc.Concat(Avc).Select(e => e.Name).ToHashSet();
        var found = new HashSet<string>();
        foreach (var name in known)
            // Lines look like: " V....D hevc_qsv    HEVC (Intel Quick Sync Video acceleration) (codec hevc)"
            if (encodersOutput.Contains(' ' + name + ' ') || encodersOutput.Contains(' ' + name + '\n'))
                found.Add(name);
        return found;
    }

    private static HashSet<string> Probe(string exe)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "-hide_banner -encoders")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (p is null) return new HashSet<string>();
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return ParseEncoderList(output);
        }
        catch
        {
            return new HashSet<string>();
        }
    }
}
