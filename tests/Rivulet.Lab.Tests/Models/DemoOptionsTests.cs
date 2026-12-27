using Rivulet.Core;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoOptionsTests
{
    [Fact]
    public void CoreDefaults_AreWithinEditorLimits()
    {
        var o = CoreRunOptions.Default;

        InRange(o.MaxDegreeOfParallelism, DemoLimits.MinConcurrency, DemoLimits.CoreMaxConcurrency);
        InRange(o.MaxRetries, 0, DemoLimits.MaxRetries);
        InRange(o.BaseDelayMs, DemoLimits.BaseDelayMinMs, DemoLimits.BaseDelayMaxMs);
        InRange((decimal)o.TokensPerSecond, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax);
        InRange(o.BurstCapacity, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax);
        InRange(o.FailureThreshold, DemoLimits.CircuitFailureThresholdMin, DemoLimits.CircuitFailureThresholdMax);
        InRange(o.OpenTimeoutSeconds, DemoLimits.CircuitOpenTimeoutMinSeconds, DemoLimits.CircuitOpenTimeoutMaxSeconds);
        InRange(o.ChannelCapacity, DemoLimits.ChannelCapacityMin, DemoLimits.ChannelCapacityMax);
        InRange(o.PerItemTimeoutMs, DemoLimits.PerItemTimeoutMinMs, DemoLimits.PerItemTimeoutMaxMs);
    }

    [Fact]
    public void WorkbenchDefaults_AreWithinEditorLimits()
    {
        InRange(CsvRunOptions.Default.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax);
        InRange(CsvRunOptions.Default.Retries, 0, DemoLimits.MaxRetries);
        InRange(CsvRunOptions.Default.BufferSize, DemoLimits.CsvBufferMin, DemoLimits.CsvBufferMax);
        InRange(HttpRunOptions.Default.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax);
        InRange(HttpRunOptions.Default.RateLimit, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax);
        InRange(IoRunOptions.Default.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax);
        InRange(SqlRunOptions.Default.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax);
        InRange(SqlRunOptions.Default.CommandTimeout, DemoLimits.CommandTimeoutMinSeconds, DemoLimits.CommandTimeoutMaxSeconds);
        InRange(PollyRunOptions.Default.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax);
        InRange(PollyRunOptions.Default.RetryCount, 0, DemoLimits.PollyRetryCountMax);
        InRange(PollyRunOptions.Default.MaxAttempts, DemoLimits.PollyMaxAttemptsMin, DemoLimits.PollyMaxAttemptsMax);
        InRange(PollyRunOptions.Default.HedgingDelayMs, DemoLimits.PollyHedgingDelayMinMs, DemoLimits.PollyHedgingDelayMaxMs);
        InRange(PollyRunOptions.Default.TimeoutSeconds, DemoLimits.PollyTimeoutMinSeconds, DemoLimits.PollyTimeoutMaxSeconds);
        InRange(OpenTelemetryRunOptions.Default.Items, DemoLimits.OtelItemsMin, DemoLimits.OtelItemsMax);
        InRange(OpenTelemetryRunOptions.Default.Concurrency, DemoLimits.MinConcurrency, DemoLimits.OtelConcurrencyMax);
    }

    [Fact]
    public void DiagnosticsDefaults_AreWithinEditorLimits()
    {
        var o = DiagnosticsRunOptions.Default;

        InRange(o.Items, DemoLimits.DiagnosticsItemsMin, DemoLimits.DiagnosticsItemsMax);
        InRange(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.DiagnosticsConcurrencyMax);
        InRange((decimal)o.FailureRate, DemoLimits.ErrorRateMinPercent, DemoLimits.ErrorRateMaxPercent);
        InRange((decimal)o.MaxErrorRate, DemoLimits.ErrorRateMinPercent, DemoLimits.ErrorRateMaxPercent);
        InRange(o.MaxFailureCount, DemoLimits.FailureCountMin, DemoLimits.FailureCountMax);
        InRange(o.AggregationWindowSeconds, DemoLimits.DiagnosticsAggregationWindowMinSeconds, DemoLimits.DiagnosticsAggregationWindowMaxSeconds);
        InRange(o.PollIntervalMs, DemoLimits.PollIntervalMinMs, DemoLimits.PollIntervalMaxMs);
    }

    [Fact]
    public void PipelinePresets_HaveUniqueNamesAndValidStages()
    {
        PipelinePresets.All.Select(static p => p.Name).ShouldBeUnique();
        foreach (var preset in PipelinePresets.All)
        {
            preset.Stages.ShouldNotBeEmpty();
            preset.Stages.Select(static s => s.Name).ShouldBeUnique();
            preset.Stages.ShouldAllBe(static s => s.Concurrency >= 1 && s.Concurrency <= DemoLimits.CoreMaxConcurrency);
            InRange(preset.Retries, 0, DemoLimits.PipelineRetriesMax);
            InRange(preset.RateLimitPerSecond, DemoLimits.RateLimitMin, DemoLimits.PipelineRateLimitMax);
            InRange(preset.BufferCapacity, DemoLimits.ChannelCapacityMin, DemoLimits.ChannelCapacityMax);
        }

        PipelinePresets.Streaming.ExecutionMode.ShouldBe("ExecuteStreamAsync");
    }

    [Fact]
    public void PipelinePresetsFor_MatchesByExactNameElseResilient()
    {
        foreach (var preset in PipelinePresets.All)
            PipelinePresets.For(preset.Name).ShouldBeSameAs(preset);

        PipelinePresets.For(null).ShouldBeSameAs(PipelinePresets.Resilient);
        PipelinePresets.For("batchingest").ShouldBeSameAs(PipelinePresets.Resilient);
    }

    [Fact]
    public void TestingScenariosFor_MatchesByNameElseRetryScenario()
    {
        TestingScenarios.All.Select(static s => s.Scenario).ShouldBeUnique();
        foreach (var scenario in TestingScenarios.All)
            TestingScenarios.For(scenario.Scenario).ShouldBeSameAs(scenario);

        TestingScenarios.For(null).ShouldBeSameAs(TestingScenarios.RetryWithVirtualTime);
        TestingScenarios.For("unknown").ShouldBeSameAs(TestingScenarios.RetryWithVirtualTime);
    }

    [Fact]
    public void TestingScenarios_AreWithinEditorLimits()
    {
        foreach (var s in TestingScenarios.All)
        {
            InRange(s.Items, DemoLimits.TestingItemsMin, DemoLimits.TestingItemsMax);
            InRange(s.MaxConcurrency, DemoLimits.MinConcurrency, DemoLimits.TestingConcurrencyMax);
            s.FailureRate.ShouldBeInRange(0, 1);
            InRange(s.ArtificialDelayMs, DemoLimits.ArtificialDelayMinMs, DemoLimits.ArtificialDelayMaxMs);
            InRange(s.VirtualDelaySeconds, DemoLimits.VirtualDelayMinSeconds, DemoLimits.VirtualDelayMaxSeconds);
            InRange(s.FakeChannelCapacity, DemoLimits.FakeChannelCapacityMin, DemoLimits.FakeChannelCapacityMax);
            InRange(s.AsserterLimit, DemoLimits.AsserterLimitMin, DemoLimits.AsserterLimitMax);
        }
    }

    [Fact]
    public void TestingScenarioPreset_ToOptions_CopiesEveryField() =>
        new TestingScenarioPreset("s",
                1,
                2,
                0.5,
                4,
                5,
                6,
                7).ToOptions()
            .ShouldBe(new TestingRunOptions("s",
                1,
                2,
                0.5,
                4,
                5,
                6,
                7));

    [
        Theory,
        InlineData("LowLatency", "LowLatency"),
        InlineData("HighThroughput", "HighThroughput"),
        InlineData("lowlatency", "HighThroughput"),
        InlineData(null, "HighThroughput")
    ]
    public void HostingProfilesFor_ResolvesByExactName(string? name, string expected) =>
        HostingProfiles.For(name).Name.ShouldBe(expected);

    [Fact]
    public void HostingProfiles_TradeParallelismForFailFast()
    {
        var (high, low) = (HostingProfiles.HighThroughput, HostingProfiles.LowLatency);

        high.MaxDegreeOfParallelism.ShouldBeGreaterThan(low.MaxDegreeOfParallelism);
        high.TokensPerSecond.ShouldBeGreaterThan(low.TokensPerSecond);
        high.ErrorMode.ShouldBe("CollectAndContinue");
        low.ErrorMode.ShouldBe("FailFast");
        HostingRunOptions.Default.Profile.ShouldBe(high.Name);
    }

    [Fact]
    public void ProviderOptions_OptionalSettings_DefaultToSafeValues()
    {
        var o = new ProviderRunOptions(5000,
            4,
            ErrorMode.FailFast,
            "Csv",
            "File",
            "t",
            ",",
            "\"",
            true,
            "s",
            10);

        InRange(o.TimeoutSeconds, DemoLimits.CommandTimeoutMinSeconds, DemoLimits.CommandTimeoutMaxSeconds);
        o.KeepIdentity.ShouldBeFalse();
        o.CheckConstraints.ShouldBeFalse();
        o.LineTerminator.ShouldBe(@"\n");
    }

    private static void InRange(decimal value, decimal min, decimal max) => value.ShouldBeInRange(min, max);
}
