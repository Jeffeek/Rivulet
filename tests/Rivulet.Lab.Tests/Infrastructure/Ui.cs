using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Rivulet.Lab.Services;
using Xunit.Sdk;
using Xunit.v3;

// AppearanceService, MotionService and the Avalonia dispatcher are process-wide state.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace Rivulet.Lab.Tests.Infrastructure;

/// <summary>Runs test bodies on the headless Avalonia UI thread with the real <see cref="App" />.</summary>
internal static class Ui
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // One Application for the assembly: the Lab caches geometries and brushes in statics that belong to the UI thread.
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(static () =>
        HeadlessUnitTestSession.StartNew(typeof(Ui), AvaloniaTestIsolationLevel.PerAssembly));

    [ModuleInitializer]
    internal static void RedirectSettings()
    {
        var directory = Directory.CreateTempSubdirectory("RivuletLabTests-").FullName;
        AppearanceService.SettingsPath = Path.Combine(directory, "appearance.json");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Directory.Delete(directory, true);
    }

    // Found by name by HeadlessUnitTestSession.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Runs <paramref name="body" /> on the UI thread, starting and ending with default appearance settings.</summary>
    public static Task Run(Action body) => Run(() =>
    {
        body();
        return Task.CompletedTask;
    });

    /// <inheritdoc cref="Run(Action)" />
    public static Task Run(Func<Task> body) => Session.Value.Dispatch(async () =>
        {
            AppearanceService.Instance.ResetToDefaults();
            try
            {
                await body();
            }
            finally
            {
                AppearanceService.Instance.ResetToDefaults();
                Dispatcher.UIThread.RunJobs();
            }

            return true;
        },
        TestContext.Current.CancellationToken);

    /// <summary>Turns animations off, so visual state is deterministic.</summary>
    public static void DisableMotion() => AppearanceService.Instance.Update(static s => s.ReduceMotion = true);

    /// <summary>Lets timers and background work run until <paramref name="condition" /> holds; fails after 30 seconds.</summary>
    public static async Task WaitUntil(
        Func<bool> condition,
        [CallerArgumentExpression(nameof(condition))]
        string? description = null
    )
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"Condition not met within {Timeout}: {description}");

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Hosts <paramref name="content" /> in a shown window, runs layout, and closes the window afterward.</summary>
    public static async Task Host(Control content, Func<Window, Task> body)
    {
        var window = new Window { Width = 1280, Height = 800, Content = content };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            await body(window);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
