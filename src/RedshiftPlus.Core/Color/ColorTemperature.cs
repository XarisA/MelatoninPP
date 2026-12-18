namespace RedshiftPlus.Core.Color;

/// <summary>
/// RGB channel multipliers derived from a color temperature in Kelvin.
/// </summary>
public readonly record struct ColorAdjustment(double R, double G, double B)
{
    /// <summary>Identity adjustment (no change).</summary>
    public static ColorAdjustment Neutral { get; } = new(1.0, 1.0, 1.0);

    public bool IsNeutral => R >= 1.0 && G >= 1.0 && B >= 1.0;
}

/// <summary>
/// Converts color temperatures (1000–40000 K) into RGB channel multipliers,
/// using the Planckian-locus approximation popularized by Tanner Helland
/// (publicly published algorithm re-implemented
/// </summary>
public static class ColorTemperature
{
    public const int MinKelvin = 1000;
    public const int MaxKelvin = 40000;

    /// <summary>
    /// Raw normalized multipliers for a temperature: the brightest channel is 1.0
    /// and lower channels scale down. Note this is <i>not</i> identity at 6500 K;
    /// use <see cref="FromKelvinRelative"/> for filter-style multipliers
    /// that are identity at the reference (daytime) temperature.
    /// </summary>
    public static ColorAdjustment FromKelvin(double kelvin)
    {
        kelvin = Math.Clamp(kelvin, MinKelvin, MaxKelvin);
        double t = kelvin / 100.0;

        double r, g, b;

        if (t <= 66.0)
        {
            r = 255.0;
        }
        else
        {
            r = 329.698727446 * Math.Pow(t - 60.0, -0.1332047592);
        }

        if (t <= 66.0)
        {
            g = 99.4708025861 * Math.Log(t) - 161.1195681661;
        }
        else
        {
            g = 288.1221695283 * Math.Pow(t - 60.0, -0.0755148492);
        }

        if (t >= 66.0)
        {
            b = 255.0;
        }
        else if (t <= 19.0)
        {
            b = 0.0;
        }
        else
        {
            b = 138.5177312231 * Math.Log(t - 10.0) - 305.0447927307;
        }

        r = Math.Clamp(r, 0.0, 255.0);
        g = Math.Clamp(g, 0.0, 255.0);
        b = Math.Clamp(b, 0.0, 255.0);

        double max = Math.Max(r, Math.Max(g, b));
        return new ColorAdjustment(r / max, g / max, b / max);
    }

    /// <summary>
    /// Filter-style multipliers relative to a reference (daytime) temperature:
    /// exactly identity when <paramref name="kelvin"/> equals
    /// <paramref name="referenceKelvin"/>. This is how the applied filter
    /// stays perfectly neutral during daytime and only tints below the reference.
    /// </summary>
    public static ColorAdjustment FromKelvinRelative(double kelvin, double referenceKelvin)
    {
        var target = FromKelvin(kelvin);
        var reference = FromKelvin(referenceKelvin);

        // Channel-wise division so target == reference => (1,1,1), then renormalize
        // so the STRONGEST channel is 1.0. This mirrors the classic filter
        // behavior: the warmest channel never dims (preserving representable
        // range on hardware ramps), only the cooler channels attenuate.
        double r = target.R / reference.R;
        double g = target.G / reference.G;
        double b = target.B / reference.B;

        double max = Math.Max(r, Math.Max(g, b));
        if (max > 1.0)
        {
            (r, g, b) = (r / max, g / max, b / max);
        }

        return new ColorAdjustment(r, g, b);
    }
}
