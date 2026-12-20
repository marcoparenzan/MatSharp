using MatSharpLib.Interpretation;
using MatSharpLib.Runtime;
using static MatSharpLib.Interpretation.A;

namespace MatSharpLib.Plot;

/// <summary>
/// Sound: <c>audiowrite</c> and <c>audioread</c> for 16-bit PCM WAV files, <c>sound</c> and <c>soundsc</c> to put an audio player under the
/// cell, and the <c>hann</c>, <c>hamming</c> and <c>blackman</c> windows. Samples are one column per channel, between -1 and 1.
/// </summary>
static class AudioFunctions
{
    private const int MaxPlayerSamples = 2_000_000;

    public static void Register(Reg r, PlotSession session)
    {
        r.V("audiowrite", (it, a) =>
        {
            it.DemandHostAccess("audiowrite");
            if (a.Length != 3) throw Err("audiowrite", "Use audiowrite (filename, y, fs); only 16-bit PCM is written.");
            var (samples, channels) = Channels(a[1], "audiowrite");
            File.WriteAllBytes(S(a[0], "audiowrite"), Wave(samples, channels, Rate(a[2], "audiowrite"), 1));
        });

        r.N("audioread", (it, a, nout) =>
        {
            it.DemandHostAccess("audioread");
            if (a.Length != 1) throw Err("audioread", "Use [y, fs] = audioread (filename).");
            var (y, fs) = Read(S(a[0], "audioread"));
            return nout > 1 ? [y, Mat.Scalar(fs)] : [y];
        });

        r.V("sound", (_, a) => Play(session, a, "sound", scale: false));
        r.V("soundsc", (_, a) => Play(session, a, "soundsc", scale: true));

        r.F("hann", a => Window(a, "hann", k => 0.5 - 0.5 * Math.Cos(k)));
        r.F("hamming", a => Window(a, "hamming", k => 0.54 - 0.46 * Math.Cos(k)));
        r.F("blackman", a => Window(a, "blackman", k => 0.42 - 0.5 * Math.Cos(k) + 0.08 * Math.Cos(2 * k)));
    }

    private static Mat Window(MValue[] a, string name, Func<double, double> shape)
    {
        if (a.Length != 1 || a[0] is not Mat { Numel: 1 } m || m.Re[0] < 1 || m.Re[0] != Math.Floor(m.Re[0]) || m.Re[0] > 10_000_000)
            throw Err(name, "The argument is the number of points, a positive integer.");
        int n = (int)m.Re[0];
        var w = new double[n];
        for (int i = 0; i < n; i++) w[i] = n == 1 ? 1 : shape(2 * Math.PI * i / (n - 1));
        return Mat.Col(w);
    }

    private static void Play(PlotSession session, MValue[] a, string name, bool scale)
    {
        if (a.Length is < 1 or > 2) throw Err(name, $"Use {name} (y) or {name} (y, fs).");
        var (samples, channels) = Channels(a[0], name);
        if (samples.Length > MaxPlayerSamples) throw Err(name, "Too many samples for a player in the page; write a file with audiowrite.");
        double peak = 1;
        if (scale)
        {
            peak = samples.Select(Math.Abs).DefaultIfEmpty(0).Max();
            if (peak == 0) peak = 1;
        }
        var bytes = Wave(samples, channels, a.Length > 1 ? Rate(a[1], name) : 8192, peak);
        session.Show($"<audio controls src=\"data:audio/wav;base64,{Convert.ToBase64String(bytes)}\"></audio>");
    }

    private static int Rate(MValue v, string name) =>
        v is Mat { Numel: 1 } m && m.Re[0] >= 1 && m.Re[0] <= 768_000
            ? (int)Math.Round(m.Re[0])
            : throw Err(name, "The sample rate is a number of hertz.");

    // interleaved by frame; a row vector is one channel
    private static (double[] Samples, int Channels) Channels(MValue v, string name)
    {
        if (v is not Mat { IsChar: false, Im: null } m || m.Numel == 0 || m.Dims.Length > 2) throw Err(name, "The samples are a real vector or a matrix with one column per channel.");
        int rows = m.Dims[0], cols = m.Dims[1];
        if (rows == 1) (rows, cols) = (cols, 1);
        if (cols > 8) throw Err(name, "At most 8 channels, one per column.");
        var interleaved = new double[rows * cols];
        for (int i = 0; i < rows; i++)
            for (int c = 0; c < cols; c++) interleaved[i * cols + c] = m.Re[c * rows + i];
        return (interleaved, cols);
    }

    private static byte[] Wave(double[] samples, int channels, int rate, double peak)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        int size = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + size); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
        w.Write("data"u8); w.Write(size);
        foreach (var s in samples) w.Write((short)Math.Clamp(Math.Round(s / peak * 32768), short.MinValue, short.MaxValue));
        w.Flush();
        return stream.ToArray();
    }

    private static (Mat Samples, int Rate) Read(string path)
    {
        var b = File.ReadAllBytes(path);
        if (b.Length < 12 || !b.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !b.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw Err("audioread", $"'{path}' is not a WAV file.");
        int channels = 0, rate = 0, bits = 0;
        for (int at = 12; at + 8 <= b.Length;)
        {
            int length = BitConverter.ToInt32(b, at + 4);
            if (length < 0) break;
            if (b.AsSpan(at, 4).SequenceEqual("fmt "u8) && at + 24 <= b.Length)
            {
                if (BitConverter.ToInt16(b, at + 8) != 1) break;
                channels = BitConverter.ToInt16(b, at + 10);
                rate = BitConverter.ToInt32(b, at + 12);
                bits = BitConverter.ToInt16(b, at + 22);
            }
            else if (b.AsSpan(at, 4).SequenceEqual("data"u8) && channels > 0 && bits == 16)
            {
                int rows = Math.Min(length, b.Length - at - 8) / (2 * channels);
                var y = new double[rows * channels];
                for (int i = 0; i < rows; i++)
                    for (int c = 0; c < channels; c++) y[c * rows + i] = BitConverter.ToInt16(b, at + 8 + (i * channels + c) * 2) / 32768.0;
                return (new Mat([rows, channels], y), rate);
            }
            at += 8 + length + (length & 1);
        }
        throw Err("audioread", $"'{path}': only 16-bit PCM WAV files are read.");
    }
}
