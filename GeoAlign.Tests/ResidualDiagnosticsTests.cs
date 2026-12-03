using GeoAlign.Core;
using NUnit.Framework;

namespace GeoAlign.Tests;

[TestFixture]
public sealed class ResidualDiagnosticsTests
{
    [Test]
    public void WarningThreshold_UsesRelativeRmseRule()
    {
        Assert.That(ResidualDiagnostics.WarningThreshold(0.6783, 5),
            Is.EqualTo(1.01745).Within(1e-10));
    }

    [Test]
    public void WarningThreshold_RequiresPositiveFiniteRmseAndThreePoints()
    {
        Assert.That(ResidualDiagnostics.WarningThreshold(null, 5), Is.Null);
        Assert.That(ResidualDiagnostics.WarningThreshold(0, 5), Is.Null);
        Assert.That(ResidualDiagnostics.WarningThreshold(double.NaN, 5), Is.Null);
        Assert.That(ResidualDiagnostics.WarningThreshold(double.PositiveInfinity, 5), Is.Null);
        Assert.That(ResidualDiagnostics.WarningThreshold(1, 2), Is.Null);
    }

    [Test]
    public void IsWarning_DoesNotMarkExcludedOrUnmatchedPoints()
    {
        var high = new TransformedPoint("A", new(0, 0), new(0, 0), new Point2D(1.2, 0), true);
        var low = high with { Reference = new Point2D(0.5, 0) };
        var equal = high with { Reference = new Point2D(1, 0) };
        Assert.That(ResidualDiagnostics.IsWarning(high, 1), Is.True);
        Assert.That(ResidualDiagnostics.IsWarning(low, 1), Is.False);
        Assert.That(ResidualDiagnostics.IsWarning(equal, 1), Is.False);
        Assert.That(ResidualDiagnostics.IsWarning(high with { UsedForAlignment = false }, 1), Is.False);
        Assert.That(ResidualDiagnostics.IsWarning(high with { Reference = null }, 1), Is.False);
        Assert.That(ResidualDiagnostics.IsWarning(high, null), Is.False);
    }
}
