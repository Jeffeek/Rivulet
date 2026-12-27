using Avalonia.Controls;
using Avalonia.LogicalTree;
using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.Views;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoLimitsTests
{
    [
        Theory,
        InlineData(int.MinValue, 1),
        InlineData(1, 1),
        InlineData(30, 30),
        InlineData(64, 64),
        InlineData(int.MaxValue, 64)
    ]
    public void Clamp_Int_StaysInsideBounds(int value, int expected) =>
        DemoLimits.Clamp(value, DemoLimits.MinConcurrency, DemoLimits.CoreMaxConcurrency).ShouldBe(expected);

    [
        Theory,
        InlineData(-0.5, 0),
        InlineData(12.25, 12.25),
        InlineData(100.5, 100)
    ]
    public void Clamp_Double_StaysInsideBoundsAndKeepsFraction(double value, double expected) =>
        DemoLimits.Clamp(value, DemoLimits.ErrorRateMinPercent, DemoLimits.ErrorRateMaxPercent).ShouldBe(expected);

    [Fact]
    public Task CoreEditors_UseTheSharedBounds() => Ui.Run(static () =>
    {
        var bounds = new CoreView().GetLogicalDescendants().OfType<NumericUpDown>().Select(static e => (e.Minimum, e.Maximum)).ToList();

        bounds.ShouldContain((DemoLimits.MinConcurrency, DemoLimits.CoreMaxConcurrency));
        bounds.ShouldContain((0m, DemoLimits.MaxRetries));
        bounds.ShouldContain((DemoLimits.BaseDelayMinMs, DemoLimits.BaseDelayMaxMs));
        bounds.ShouldContain((DemoLimits.ChannelCapacityMin, DemoLimits.ChannelCapacityMax));
        bounds.ShouldContain((DemoLimits.PerItemTimeoutMinMs, DemoLimits.PerItemTimeoutMaxMs));
    });
}
