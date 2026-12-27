using System.Globalization;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class TimeFormatsTests
{
    [
        Theory,
        InlineData(TimeFormats.Clock, "04:05:06.007"),
        InlineData(TimeFormats.ClockHms, "04:05:06"),
        InlineData(TimeFormats.UtcIso, "2026-02-03T04:05:06.007Z"),
        InlineData(TimeFormats.LocalLog, "2026-02-03 04:05:06")
    ]
    public void DateFormats_ProduceExpectedText(string format, string expected) =>
        new DateTime(2026,
            2,
            3,
            4,
            5,
            6,
            7).ToString(format, CultureInfo.InvariantCulture).ShouldBe(expected);

    [
        Theory,
        InlineData(TimeFormats.Elapsed, "02:03.4"),
        InlineData(TimeFormats.DurationHms, "01:02:03"),
        InlineData(TimeFormats.VirtualClock, "01:02:03.456"),
        InlineData(TimeFormats.MinutesSeconds, "02:03")
    ]
    public void DurationFormats_ProduceExpectedText(string format, string expected) =>
        new TimeSpan(0, 1, 2, 3, 456).ToString(format, CultureInfo.InvariantCulture).ShouldBe(expected);
}
