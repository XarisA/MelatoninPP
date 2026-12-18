namespace RedshiftPlus.Tests;

using RedshiftPlus.Core.Color;
using RedshiftPlus.Core.Gamma;
using Xunit;

public class ColorTemperatureTests
{
    [Fact]
    public void FromKelvinRelative_AtReference_IsIdentity()
    {
        var adj = ColorTemperature.FromKelvinRelative(6500, 6500);
        Assert.True(adj.IsNeutral);
    }

    [Fact]
    public void FromKelvinRelative_NeverBrightens()
    {
        for (int k = 1000; k <= 10000; k += 500)
        {
            var adj = ColorTemperature.FromKelvinRelative(k, 6500);
            Assert.True(adj.R <= 1.0 + 1e-9, $"R at {k}K");
            Assert.True(adj.G <= 1.0 + 1e-9, $"G at {k}K");
            Assert.True(adj.B <= 1.0 + 1e-9, $"B at {k}K");
        }
    }

    [Fact]
    public void FromKelvinRelative_LowerKelvin_AttenuatesBlueMoreThanRed()
    {
        var warm = ColorTemperature.FromKelvinRelative(3200, 6500);
        var mild = ColorTemperature.FromKelvinRelative(5000, 6500);

        Assert.True(warm.B < mild.B, "warmer temp must attenuate blue more");
        Assert.Equal(1.0, warm.R, 3); // red channel untouched in the warm direction
    }

    [Fact]
    public void FromKelvinRelative_4300K_MatchesKnownReferenceValues()
    {
        // Behavioral anchor values computed independently from the published Planckian-locus formula
        var adj = ColorTemperature.FromKelvinRelative(4300, 6500);

        Assert.InRange(adj.R, 0.99, 1.01);
        Assert.InRange(adj.G, 0.83, 0.91);
        Assert.InRange(adj.B, 0.71, 0.81);
    }

    [Fact]
    public void FromKelvin_ClampsOutOfRange()
    {
        Assert.Equal(
            ColorTemperature.FromKelvin(1000),
            ColorTemperature.FromKelvin(500));
        Assert.Equal(
            ColorTemperature.FromKelvin(40000),
            ColorTemperature.FromKelvin(50000));
    }
}

public class GammaRampTests
{
    [Fact]
    public void LinearRamp_IsDetectedAsLinear()
    {
        Assert.True(GammaRamp.Linear().IsLinear);
    }

    [Fact]
    public void FromAdjustment_ScalesChannels()
    {
        var ramp = GammaRamp.FromAdjustment(new ColorAdjustment(1.0, 0.5, 0.25));

        Assert.Equal(65535, ramp.Data[0 * 256 + 255]);
        Assert.Equal((ushort)Math.Round(65535 * 0.5), ramp.Data[1 * 256 + 255]);
        Assert.Equal((ushort)Math.Round(65535 * 0.25), ramp.Data[2 * 256 + 255]);
    }

    [Fact]
    public void FromAdjustment_ScalingIsMonotonic()
    {
        var ramp = GammaRamp.FromAdjustment(new ColorAdjustment(1.0, 0.6, 0.3));

        for (int c = 0; c < 3; c++)
        {
            ushort prev = 0;
            int offset = c * 256;
            for (int i = 0; i < 256; i++)
            {
                Assert.True(ramp.Data[offset + i] >= prev,
                    $"channel {c} not monotonic at {i}");
                prev = ramp.Data[offset + i];
            }
        }
    }

    [Fact]
    public void Lerp_Interpolates_EndpointsExactly()
    {
        var from = GammaRamp.Linear();
        var to = GammaRamp.FromAdjustment(new ColorAdjustment(1.0, 0.6, 0.3));

        var mid = GammaRamp.Lerp(from, to, 0.5);
        Assert.Equal((from.Data[0] + to.Data[0]) / 2, mid.Data[0]); // even entry halved exactly
        Assert.Equal((from.Data[511] + to.Data[511]) / 2, mid.Data[511]);

        var done = GammaRamp.Lerp(from, to, 1.0);
        Assert.Equal(to.Data[100], done.Data[100]);
    }

    [Fact]
    public void Lerp_ExtrapolationIsClamped()
    {
        var from = GammaRamp.Linear();
        var to = GammaRamp.FromAdjustment(new ColorAdjustment(0.5, 0.5, 0.5));

        var beyond = GammaRamp.Lerp(from, to, 5.0);
        Assert.Equal(to.Data[42], beyond.Data[42]);
    }
}
