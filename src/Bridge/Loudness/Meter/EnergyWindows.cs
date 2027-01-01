namespace WaveLab.Mcp.Bridge.Loudness.Meter;

internal sealed class EnergyWindows(long frames, int hop, Action<long, LoudnessValue, LoudnessValue>? observe)
{
    private const int IntegratedHops = 40;
    private const int RangeHops = 300;
    internal const int TailHops = 150;
    private const int GateStep = 10;
    private readonly double[] _ring = new double[RangeHops];
    private readonly List<double> _integrated = new(WindowCount(frames / hop, IntegratedHops));
    private readonly List<double> _range = new(WindowCount(frames / hop + TailHops, RangeHops));
    private double _momentary;
    private double _shortTerm;
    private long _ticks;
    private int _next;

    public void Add(double energy)
    {
        Advance(energy);
        bool atGateStep = _ticks % GateStep == 0;
        double momentary = 0;
        double shortTerm = 0;
        if (_ticks >= IntegratedHops)
        {
            momentary = Mean(IntegratedHops);
            _momentary = Math.Max(_momentary, momentary);
            if (atGateStep)
                _integrated.Add(momentary);
        }
        if (_ticks >= RangeHops)
        {
            shortTerm = Mean(RangeHops);
            _shortTerm = Math.Max(_shortTerm, shortTerm);
            if (atGateStep)
                _range.Add(shortTerm);
        }
        observe?.Invoke(_ticks * hop, LoudnessStatistics.Maximum(momentary, _ticks >= IntegratedHops),
            LoudnessStatistics.Maximum(shortTerm, _ticks >= RangeHops));
    }

    public void AddRangeTail(double energy)
    {
        Advance(energy);
        if (_ticks % GateStep == 0)
            _range.Add(Mean(RangeHops));
    }

    public LoudnessResult Finish(LoudnessValue peak, LoudnessSource source) =>
        new(LoudnessStatistics.Integrated(_integrated),
            LoudnessStatistics.Maximum(_momentary, frames / hop >= IntegratedHops),
            LoudnessStatistics.Maximum(_shortTerm, frames / hop >= RangeHops), LoudnessStatistics.Range(_range), peak, source);

    private void Advance(double energy)
    {
        _ring[_next++] = energy;
        if (_next == RangeHops)
            _next = 0;
        _ticks++;
    }

    private double Mean(int width)
    {
        if (width <= _next)
            return Sum(_ring.AsSpan(_next - width, width)) / (width * hop);
        return (Sum(_ring.AsSpan(RangeHops - (width - _next))) + Sum(_ring.AsSpan(0, _next))) / (width * hop);
    }

    private static double Sum(ReadOnlySpan<double> buckets)
    {
        // Sum the current nonnegative buckets instead of subtracting old buckets from a running total.
        double total = 0;
        foreach (double bucket in buckets)
            total += bucket;
        return total;
    }

    private static int WindowCount(long ticks, int width) => (int)Math.Max(0, (ticks - width + GateStep) / GateStep);
}
