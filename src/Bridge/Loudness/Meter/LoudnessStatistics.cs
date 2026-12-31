using System.Runtime.InteropServices;

namespace WaveLab.Mcp.Bridge.Loudness.Meter;

internal static class LoudnessStatistics
{
    private const double Offset = -0.691;
    private static readonly double AbsoluteGate = Math.Pow(10, (-70 - Offset) / 10);

    public static LoudnessValue Maximum(double energy, bool complete)
    {
        if (!complete)
            return LoudnessValue.Missing("too_short");
        return energy == 0 ? LoudnessValue.Missing("silent") : LoudnessValue.Measured(ToLufs(energy));
    }

    public static LoudnessValue Integrated(List<double> blocks)
    {
        var values = CollectionsMarshal.AsSpan(blocks);
        var admitted = Select(values, Math.BitIncrement(AbsoluteGate));
        if (admitted.IsEmpty)
            return Unavailable(values);
        double relativeGate = Mean(admitted) * 0.1;
        admitted = Select(admitted, Math.BitIncrement(relativeGate));
        return LoudnessValue.Measured(ToLufs(Mean(admitted)));
    }

    public static LoudnessValue Range(List<double> windows)
    {
        var values = CollectionsMarshal.AsSpan(windows);
        var admitted = Select(values, AbsoluteGate);
        if (admitted.IsEmpty)
            return Unavailable(values);
        admitted = Select(admitted, Mean(admitted) * 0.01);
        admitted.Sort();
        int last = admitted.Length - 1;
        int low = (int)((last * 10L + 50) / 100);
        int high = (int)((last * 95L + 50) / 100);
        return LoudnessValue.Measured(10 * Math.Log10(admitted[high] / admitted[low]));
    }

    private static Span<double> Select(Span<double> values, double threshold)
    {
        int count = 0;
        foreach (double value in values)
        {
            if (value >= threshold)
                values[count++] = value;
        }
        return values[..count];
    }

    private static LoudnessValue Unavailable(ReadOnlySpan<double> values)
    {
        if (values.IsEmpty)
            return LoudnessValue.Missing("too_short");
        foreach (double value in values)
        {
            if (value > 0)
                return LoudnessValue.Missing("below_gate");
        }
        return LoudnessValue.Missing("silent");
    }

    private static double Mean(ReadOnlySpan<double> values)
    {
        double sum = 0;
        foreach (double value in values)
            sum += value;
        return sum / values.Length;
    }

    private static double ToLufs(double energy) => Offset + 10 * Math.Log10(energy);
}
