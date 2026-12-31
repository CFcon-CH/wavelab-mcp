namespace WaveLab.Mcp.Bridge.Loudness.Meter;

internal readonly record struct BiquadCoefficients(double B0, double B1, double B2, double A1, double A2);

internal struct KWeighting
{
    private Biquad _shelf;
    private Biquad _highPass;

    public KWeighting(BiquadCoefficients[] coefficients)
    {
        _shelf = new(coefficients[0]);
        _highPass = new(coefficients[1]);
    }

    public double Energy(double sample)
    {
        double weighted = _highPass.Filter(_shelf.Filter(sample));
        return weighted * weighted;
    }

    public static BiquadCoefficients[] Coefficients(int rate)
    {
        // ITU-R BS.1770-5, Tables 1 and 2, at 48 kHz.
        var shelf = new BiquadCoefficients(1.53512485958697, -2.69169618940638, 1.19839281085285,
            -1.69065929318241, 0.73248077421585);
        var highPass = new BiquadCoefficients(1, -2, 1, -1.99004745483398, 0.99007225036621);
        if (rate == 48000)
            return [shelf, highPass];
        return [AtRate(shelf, rate), AtRate(highPass, rate)];
    }

    private static BiquadCoefficients AtRate(BiquadCoefficients source, int rate)
    {
        // Equate the bilinear maps at 48 kHz and at Fs, then substitute
        // z48^-1 = (k + zFs^-1)/(1 + k*zFs^-1), k = (48000 - Fs)/(48000 + Fs).
        double k = (48000.0 - rate) / (48000 + rate);
        var (b0, b1, b2) = Transform(source.B0, source.B1, source.B2, k);
        var (a0, a1, a2) = Transform(1, source.A1, source.A2, k);
        return new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    private static (double, double, double) Transform(double c0, double c1, double c2, double k) =>
        (c0 + c1 * k + c2 * k * k, 2 * k * (c0 + c2) + c1 * (1 + k * k), c2 + c1 * k + c0 * k * k);

    private struct Biquad(BiquadCoefficients c)
    {
        private double _first;
        private double _second;

        public double Filter(double input)
        {
            double output = c.B0 * input + _first;
            _first = c.B1 * input - c.A1 * output + _second;
            _second = c.B2 * input - c.A2 * output;
            return output;
        }
    }
}
