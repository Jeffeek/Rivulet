using System.Text.Json;
using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class HostingViewModelTests
{
    [Fact]
    public Task Constructor_ShowsStoppedHost() => Ui.Run(static () =>
    {
        var vm = new HostingViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.IsHostStopped.ShouldBeTrue();
        vm.HostStateText.ShouldBe("Stopped");
        vm.HostButtonText.ShouldBe("Host stopped");
        vm.DrainText.ShouldBe("Host stopped");
        vm.UptimeText.ShouldBe("00:00:00");
        vm.LastProbeText.ShouldBe("Last probe —");
        vm.ConsecutiveFailuresText.ShouldBe("ConsecutiveFailures 0 · TimeSinceLastSuccess 00:00:00");
        vm.HealthText.ShouldBe("Healthy");
        vm.HeaderLifecycleCaption.ShouldBe("IHostApplicationLifetime · GracefulShutdownTimeout 30 s");
        vm.ShutdownTimeoutText.ShouldBe("GracefulShutdownTimeout 30 s");
        vm.HostLog.ShouldBeEmpty();
    });

    [Theory, InlineData("HighThroughput", 50, "500/s · burst 1000", "CollectAndContinue"),
     InlineData("LowLatency", 12, "100/s · burst 100", "FailFast")]
    public Task SetProfile_WhileStopped_AppliesProfile(
        string profile,
        int dop,
        string rate,
        string errorMode
    ) => Ui.Run(() =>
    {
        var vm = new HostingViewModel();

        vm.SetProfileCommand.Execute(profile);

        vm.ProfileChip.ShouldBe(profile);
        vm.IsHighThroughput.ShouldBe(profile == "HighThroughput");
        vm.IsLowLatency.ShouldBe(profile == "LowLatency");
        vm.MaxDop.ShouldBe(dop);
        vm.MaxDopText.ShouldBe($"{dop}");
        vm.MaxDopOptionText.ShouldBe($"{dop}");
        vm.ActiveWorkersText.ShouldBe($"0 / {dop}");
        vm.RateLimitText.ShouldBe(rate);
        vm.ErrorModeText.ShouldBe(errorMode);
        vm.AddRivuletLine.ShouldBe($"AddRivulet(\"{profile}\", configuration)");
        vm.ConfigurationJson.ShouldContain($"\"{profile}\": {{ \"MaxDegreeOfParallelism\": {dop},");
        vm.CodeSnippet.ShouldContain($"AddRivulet(\"{profile}\", builder.Configuration);");
    });

    [Fact]
    public Task Configuration_IsReflectedInJsonAndSnippet() => Ui.Run(static () =>
    {
        var vm = new HostingViewModel();
        JsonDocument.Parse(vm.ConfigurationJson).Dispose();
        vm.CodeSnippet.ShouldContain(": ParallelWorkerService<DataItem, ProcessedItem>(logger,");

        vm.ConfigurationSource = "environment variables";
        vm.ReloadOnChange = false;
        vm.WorkerService = vm.WorkerServices[1];

        vm.ConfigurationJson.Split('\n').ShouldBe(
        [
            "Rivulet__HighThroughput__MaxDegreeOfParallelism=50",
            "Rivulet__HighThroughput__ErrorMode=CollectAndContinue",
            "Rivulet__HighThroughput__RateLimit__TokensPerSecond=500",
            "Rivulet__HighThroughput__RateLimit__BurstCapacity=1000",
            "Rivulet__ReloadOnChange=false"
        ]);
        vm.ConfigBindingCaption.ShouldBe("environment variables → ParallelOptionsRivulet · ReloadOnChange=off");
        vm.HostedServiceLine.ShouldBe("AddHostedService · ParallelBackgroundService<DataItem>");
        vm.CodeSnippet.ShouldContain(": ParallelBackgroundService<DataItem>(logger,");
        vm.CodeSnippet.ShouldContain("// ReloadOnChange = false");
        vm.HostLog.ShouldBeEmpty();
    });

    [Theory, InlineData(100, 9, "Healthy", "9.0% below"), InlineData(100, 10, "Unhealthy", "10.0% above"),
     InlineData(20, 2, "Degraded", "10.0% above"), InlineData(0, 0, "Healthy", "0.0% below")]
    public Task Health_WithoutHostProbe_FollowsThresholds(
        int processed,
        int errors,
        string health,
        string detail
    ) => Ui.Run(() =>
    {
        var vm = new HostingViewModel { Processed = processed, Errors = errors };

        vm.HealthText.ShouldBe(health);
        vm.IsHealthy.ShouldBe(health == "Healthy");
        vm.IsDegraded.ShouldBe(health == "Degraded");
        vm.IsUnhealthy.ShouldBe(health == "Unhealthy");
        vm.HealthDetailText.ShouldBe($"Error rate {detail} threshold 10% · consecutive failures {errors} / 10");
        vm.HealthThresholdText.ShouldBe($"RivuletHealthCheck · status {health} · thresholds: error rate 10% · failures 10");
        vm.HealthErrorRateText.ShouldBe($"{vm.HealthErrorRateValue} error rate");
    });

    [Fact]
    public Task Counters_AreFormatted() => Ui.Run(static () =>
    {
        var vm = new HostingViewModel { Processed = 1234, ActiveWorkers = 4, QueueDepth = 6 };

        vm.ProcessedText.ShouldBe("1,234");
        vm.ActiveWorkersText.ShouldBe("4 / 50");
        vm.QueueText.ShouldBe("Queue 6");
    });

    [Fact]
    public Task Run_ProbesHostAndStopsGracefully() => Ui.Run(static async () =>
    {
        var vm = new HostingViewModel();

        vm.PrimaryActionCommand.Execute(null);

        vm.IsHostRunning.ShouldBeTrue();
        vm.HostButtonText.ShouldBe("Stop host");
        vm.DrainText.ShouldBe("Draining on stop enabled");
        vm.HostLog.ShouldHaveSingleItem().ShouldContain("ParallelWorkerService<DataItem, ProcessedItem> started with profile \"HighThroughput\"");
        vm.SetProfileCommand.Execute("LowLatency");
        vm.NamedProfile.ShouldBe("HighThroughput");

        await Ui.WaitUntil(() => vm is { Processed: > 0, QueueDepth: > 0 } && vm.HostLog.Any(static l => l.Contains("RivuletHealthCheck: status")));

        // The status itself depends on process-wide metric counters, so only the propagation is checked.
        vm.HostLog.ShouldContain(l => l.Contains($"RivuletHealthCheck: status {vm.HealthText} · rivulet:"));
        vm.HealthDetailText.ShouldContain(" · rivulet:");
        vm.LastProbeText.ShouldMatch(@"^Last probe \d+\.\d s ago$");

        vm.ReloadOnChange = false;
        vm.HostLog[0].ShouldEndWith("Config reloaded · appsettings.json · ReloadOnChange=off");

        vm.StopHostCommand.Execute(null);

        vm.IsRunning.ShouldBeFalse();
        vm.IsHostRunning.ShouldBeFalse();
        vm.ActiveWorkers.ShouldBe(0);
        vm.HostLog[0].ShouldEndWith("Graceful shutdown requested · draining inbound channel (timeout 30 s)");

        var logCount = vm.HostLog.Count;
        vm.StopHostCommand.Execute(null);
        vm.HostLog.Count.ShouldBe(logCount);

        vm.ResetCommand.Execute(null);

        vm.HostLog.ShouldBeEmpty();
        vm.Processed.ShouldBe(0);
        vm.LastProbeText.ShouldBe("Last probe —");
        vm.HealthDetailText.ShouldNotContain("rivulet:");
    });

    [Fact]
    public Task HostLog_IsCappedAtFortyEntries() => Ui.Run(static () =>
    {
        var vm = new HostingViewModel();
        vm.PrimaryActionCommand.Execute(null);

        for (var i = 0; i < 50; i++)
            vm.ReloadOnChange = !vm.ReloadOnChange;

        vm.HostLog.Count.ShouldBe(40);
        vm.HostLog.ShouldAllBe(static l => l.Contains("Config reloaded"));
        vm.StopHostCommand.Execute(null);
    });

    [Theory, InlineData("appsettings.json", "builder.Configuration.AddJsonFile(\"appsettings.json\""),
     InlineData("environment variables", "builder.Configuration.AddEnvironmentVariables();")]
    public Task CodeSnippet_RegistersTheConfigurationSource(string source, string expected) => Ui.Run(() =>
        new HostingViewModel { ConfigurationSource = source }.CodeSnippet.ShouldStartWith(expected));
}
