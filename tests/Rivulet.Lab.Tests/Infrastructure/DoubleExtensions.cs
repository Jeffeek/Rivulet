namespace Rivulet.Lab.Tests.Infrastructure;

internal static class DoubleExtensions
{
    internal static bool IsCloseTo(this double value, double expected) =>
        Math.Abs(value - expected) < 0.001;
}
