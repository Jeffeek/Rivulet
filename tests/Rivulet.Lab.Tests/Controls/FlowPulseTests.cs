using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using SkiaSharp;

namespace Rivulet.Lab.Tests.Controls;

public sealed class FlowPulseTests
{
    [Fact]
    public Task Active_DrawsDotThatKeepsMoving() => Ui.Run(static () =>
    {
        var pulse = Pulse();

        return Host(pulse,
            static window =>
            {
                Snapshot(window).ShouldContain(static c => c.Red > 180 && c.Green < 80);
                return WaitForMovement(window);
            });
    });

    [Fact]
    public Task Active_WithoutStroke_DrawsCyan() => Ui.Run(static () =>
    {
        var pulse = Pulse();
        pulse.Stroke = null;

        return Host(pulse,
            static window =>
            {
                Snapshot(window).ShouldContain(static c => c.Red < 60 && c.Green > 180 && c.Blue > 180);
                return Task.CompletedTask;
            });
    });

    [
        Theory,
        InlineData(false, 100, 10, false, true),
        InlineData(true, 100, 10, true, true),
        InlineData(true, 100, 10, false, false),
        InlineData(true, 5, 10, false, true),
        InlineData(true, 100, 1, false, true)
    ]
    public Task Render_InactiveMotionOffOrTooSmall_LeavesFrameBlank(
        bool active,
        double width,
        double height,
        bool reduceMotion,
        bool extraMotions
    ) => Ui.Run(() =>
    {
        AppearanceService.Instance.Update(s =>
        {
            s.ReduceMotion = reduceMotion;
            s.ExtraMotions = extraMotions;
        });
        var pulse = Pulse();
        pulse.Active = active;
        pulse.Width = width;
        pulse.Height = height;

        return Host(pulse,
            static window =>
            {
                IsBlank(window).ShouldBeTrue();
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Active_Toggled_ClearsAndResumes() => Ui.Run(static () =>
    {
        var pulse = Pulse();

        return Host(pulse,
            window =>
            {
                pulse.Active = false;
                IsBlank(window).ShouldBeTrue();

                pulse.Active = true;
                IsBlank(window).ShouldBeFalse();
                return WaitForMovement(window);
            });
    });

    [Fact]
    public Task Motion_DisabledThenEnabled_StopsAndResumesPulse() => Ui.Run(static () =>
    {
        var pulse = Pulse();

        return Host(pulse,
            static window =>
            {
                Ui.DisableMotion();
                IsBlank(window).ShouldBeTrue();

                AppearanceService.Instance.Update(static s => s.ReduceMotion = false);
                IsBlank(window).ShouldBeFalse();
                return WaitForMovement(window);
            });
    });

    [Fact]
    public Task Motion_EnabledAfterAttachWithMotionOff_StartsPulsing() => Ui.Run(static () =>
    {
        Ui.DisableMotion();
        var pulse = Pulse();

        return Host(pulse,
            static window =>
            {
                AppearanceService.Instance.Update(static s => s.ReduceMotion = false);

                return WaitForMovement(window);
            });
    });

    [Fact]
    public Task Appearance_ChangedWhileActive_KeepsPulsing() => Ui.Run(static () =>
    {
        var pulse = Pulse();

        return Host(pulse,
            static window =>
            {
                AppearanceService.Instance.Update(static s => s.Accent = AccentChoice.Cyan);

                IsBlank(window).ShouldBeFalse();
                return WaitForMovement(window);
            });
    });

    [Fact]
    public Task Reattach_AfterDetach_AnimatesAgain() => Ui.Run(static () =>
    {
        var pulse = Pulse();
        var panel = new Panel { Children = { pulse } };

        return Host(panel,
            window =>
            {
                panel.Children.Remove(pulse);
                IsBlank(window).ShouldBeTrue();

                panel.Children.Add(pulse);
                Dispatcher.UIThread.RunJobs();
                IsBlank(window).ShouldBeFalse();
                return WaitForMovement(window);
            });
    });

    private static FlowPulse Pulse() => new()
    {
        Width = 100,
        Height = 10,
        Active = true,
        Speed = 80,
        Stroke = Brushes.Red,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top
    };

    private static Task Host(Control content, Func<Window, Task> body) => Ui.Host(content,
        window =>
        {
            window.Width = 100;
            window.Height = 20;
            window.Background = Brushes.Black;
            Dispatcher.UIThread.RunJobs();
            return body(window);
        });

    private static SKColor[] Snapshot(Window window)
    {
        using var frame = SparklineTests.Capture(window);
        return frame.Pixels;
    }

    private static bool IsBlank(Window window)
    {
        using var frame = SparklineTests.Capture(window);
        return SparklineTests.IsBlank(frame, SKColors.Black);
    }

    private static Task WaitForMovement(Window window)
    {
        var first = Snapshot(window);
        return Ui.WaitUntil(() => !Snapshot(window).SequenceEqual(first));
    }
}
