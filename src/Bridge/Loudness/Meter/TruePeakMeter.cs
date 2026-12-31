using System.Runtime.Intrinsics;

namespace WaveLab.Mcp.Bridge.Loudness.Meter;

internal sealed class TruePeakMeter(int rate, int channels, int blockFrames)
{
    private readonly Vector256<float>[] _taps = Kernel(rate);
    private readonly float[] _left = new float[blockFrames + TapCount(rate) - 1];
    private readonly float[] _right = new float[blockFrames + TapCount(rate) - 1];
    private Vector256<float> _between;
    private double _samplePeak;

    public void Add(ReadOnlySpan<double> samples)
    {
        int frames = samples.Length / channels;
        int history = _taps.Length - 1;
        for (int i = 0; i < frames; i++)
        {
            double left = samples[i * channels];
            _samplePeak = Math.Max(_samplePeak, Math.Abs(left));
            _left[history + i] = (float)left;
        }
        Scan(_left, frames);
        if (channels == 2)
        {
            for (int i = 0; i < frames; i++)
            {
                double right = samples[i * 2 + 1];
                _samplePeak = Math.Max(_samplePeak, Math.Abs(right));
                _right[history + i] = (float)right;
            }
            Scan(_right, frames);
        }
    }

    public LoudnessValue Finish()
    {
        int tail = _taps.Length / 2;
        Array.Clear(_left, _taps.Length - 1, tail);
        Scan(_left, tail);
        if (channels == 2)
        {
            Array.Clear(_right, _taps.Length - 1, tail);
            Scan(_right, tail);
        }
        double peak = _samplePeak;
        for (int phase = 0; phase < Vector256<float>.Count; phase++)
            peak = Math.Max(peak, _between.GetElement(phase));
        return peak == 0 ? LoudnessValue.Missing("silent") : LoudnessValue.Measured(20 * Math.Log10(peak));
    }

    private void Scan(Span<float> signal, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            var first = Vector256<float>.Zero;
            var second = Vector256<float>.Zero;
            var third = Vector256<float>.Zero;
            var fourth = Vector256<float>.Zero;
            var window = signal.Slice(i, _taps.Length);
            for (int tap = 0; tap < window.Length; tap += 4)
            {
                first += Vector256.Create(window[tap]) * _taps[tap];
                second += Vector256.Create(window[tap + 1]) * _taps[tap + 1];
                third += Vector256.Create(window[tap + 2]) * _taps[tap + 2];
                fourth += Vector256.Create(window[tap + 3]) * _taps[tap + 3];
            }
            _between = Vector256.Max(_between, Vector256.Abs((first + second) + (third + fourth)));
        }
        signal.Slice(frames, _taps.Length - 1).CopyTo(signal);
    }

    private static int TapCount(int rate) => rate switch
    {
        44100 => 64,
        48000 => 40,
        _ => 16,
    };

    private static Vector256<float>[] Kernel(int rate)
    {
        int factor = rate <= 48000 ? 8 : rate <= 96000 ? 4 : 2;
        int count = TapCount(rate);
        // Windowed sinc interpolation: time zero is sample count/2 - 1.
        // Every vector holds the fractional phases for one input sample; phase zero is exact.
        var taps = new Vector256<float>[count];
        var phaseGains = Vector256<float>.Zero;
        for (int tap = 0; tap < count; tap++)
        {
            for (int phase = 1; phase < factor; phase++)
            {
                double x = tap - count / 2 + 1 - (double)phase / factor;
                double window = 0.42 + 0.5 * Math.Cos(2 * Math.PI * x / count) +
                    0.08 * Math.Cos(4 * Math.PI * x / count);
                taps[tap] = taps[tap].WithElement(phase - 1, (float)(window * Math.Sin(Math.PI * x) / (Math.PI * x)));
            }
            phaseGains += taps[tap];
        }
        for (int phase = factor - 1; phase < Vector256<float>.Count; phase++)
            phaseGains = phaseGains.WithElement(phase, 1);
        for (int tap = 0; tap < count; tap++)
            taps[tap] /= phaseGains;
        return taps;
    }
}
