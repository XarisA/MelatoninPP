namespace RedshiftPlus.Core.Gamma;

using RedshiftPlus.Core.Color;

/// <summary>
/// A hardware gamma ramp: three channels of 256 16-bit entries each.
/// Must remain a blittable layout for P/Invoke (3*256 WORDs).
/// </summary>
public sealed class GammaRamp
{
    public const int Entries = 256;

    /// <summary>Flat layout: [R*256, G*256, B*256], each entry 0..65535.</summary>
    public ushort[] Data { get; }

    public GammaRamp() => Data = new ushort[Entries * 3];

    public GammaRamp(ushort[] data)
    {
        if (data is null || data.Length != Entries * 3)
            throw new ArgumentException($"Expected {Entries * 3} entries.", nameof(data));
        Data = data;
    }

    public void SetChannel(int channel, ushort[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (channel is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(channel));
        if (values.Length != Entries) throw new ArgumentException(nameof(values));
        Array.Copy(values, 0, Data, channel * Entries, Entries);
    }

    public ushort[] GetChannel(int channel)
    {
        var result = new ushort[Entries];
        Array.Copy(Data, channel * Entries, result, 0, Entries);
        return result;
    }

    public bool IsLinear
    {
        get
        {
            for (int i = 0; i < Entries; i++)
            {
                ushort expected = (ushort)(i * 257); // i/255 * 65535, i.e. 0x0101*i
                for (int c = 0; c < 3; c++)
                {
                    if (Data[c * Entries + i] != expected)
                        return false;
                }
            }
            return true;
        }
    }

    public static GammaRamp Linear()
    {
        var ramp = new GammaRamp();
        FillLinear(ramp);
        return ramp;
    }

    public static GammaRamp FromAdjustment(in ColorAdjustment adjustment)
    {
        var ramp = new GammaRamp();
        for (int i = 0; i < Entries; i++)
        {
            ushort v = (ushort)(i * 257);
            ramp.Data[0 * Entries + i] = Scale(v, adjustment.R);
            ramp.Data[1 * Entries + i] = Scale(v, adjustment.G);
            ramp.Data[2 * Entries + i] = Scale(v, adjustment.B);
        }
        return ramp;
    }

    private static void FillLinear(GammaRamp ramp)
    {
        for (int i = 0; i < Entries; i++)
        {
            ushort v = (ushort)(i * 257);
            for (int c = 0; c < 3; c++)
                ramp.Data[c * Entries + i] = v;
        }
    }

    private static ushort Scale(ushort value, double multiplier) =>
        (ushort)Math.Round(Math.Clamp(value * multiplier, 0.0, 65535.0));

    /// <summary>Linear interpolation between two ramps (used for smooth transitions).</summary>
    public static GammaRamp Lerp(GammaRamp from, GammaRamp to, double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        var result = new GammaRamp();
        for (int i = 0; i < result.Data.Length; i++)
        {
            double v = from.Data[i] + (to.Data[i] - from.Data[i]) * amount;
            result.Data[i] = (ushort)Math.Round(v);
        }
        return result;
    }
}
