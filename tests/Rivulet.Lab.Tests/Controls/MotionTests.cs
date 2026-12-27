using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Controls;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Controls;

public sealed class MotionTests
{
    [Fact]
    public Task AttachedProperties_RoundTripThroughAccessors() => Ui.Run(static () =>
    {
        var control = new Border();

        Motion.SetEnter(control, true);
        Motion.SetEnterDelay(control, 25);
        Motion.SetGrowX(control, true);
        Motion.SetPulse(control, true);
        Motion.SetFlashOnChange(control, true);
        Motion.SetShakeOnTextChange(control, true);

        Motion.GetEnter(control).ShouldBeTrue();
        Motion.GetEnterDelay(control).ShouldBe(25);
        Motion.GetGrowX(control).ShouldBeTrue();
        Motion.GetPulse(control).ShouldBeTrue();
        Motion.GetFlashOnChange(control).ShouldBeTrue();
        Motion.GetShakeOnTextChange(control).ShouldBeTrue();
    });

    [Fact]
    public Task Enter_SetBeforeLoad_FadesAndSlidesInOnce() => Ui.Run(static () =>
    {
        var control = new Border();
        var panel = new Panel { Children = { control } };
        var faded = DippedAndRestored(control);
        Motion.SetEnterDelay(control, -5);
        Motion.SetEnter(control, true);
        control.RenderTransform.ShouldBeNull();

        return Ui.Host(panel,
            async _ =>
            {
                var translate = control.RenderTransform.ShouldBeOfType<TranslateTransform>();
                await Ui.WaitUntil(() => faded() && translate.Y == 0);

                control.RenderTransform = null;
                panel.Children.Remove(control);
                panel.Children.Add(control);
                Motion.SetEnter(control, false);
                Motion.SetEnter(control, true);
                Dispatcher.UIThread.RunJobs();

                control.RenderTransform.ShouldBeNull();
            });
    });

    [Fact]
    public Task GrowX_SetOnLoadedControl_CollapsesTowardsLeftEdge() => Ui.Run(static () =>
    {
        var control = new Border();

        return Ui.Host(control,
            _ =>
            {
                Motion.SetGrowX(control, true);

                var scale = control.RenderTransform.ShouldBeOfType<ScaleTransform>();
                scale.ScaleX.ShouldBe(0);
                control.RenderTransformOrigin.ShouldBe(new RelativePoint(0, 0.5, RelativeUnit.Relative));
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task Pulse_SetOnLoadedControl_DimsThenRestores() => Ui.Run(static () =>
    {
        var control = new Border();
        var pulsed = DippedAndRestored(control);

        return Ui.Host(control,
            _ =>
            {
                Motion.SetPulse(control, true);

                return Ui.WaitUntil(pulsed);
            });
    });

    [Fact]
    public Task EnterDelay_HoldsBackPulse() => Ui.Run(static () =>
    {
        var delayed = new Border();
        var immediate = new Border();
        var delayedPulsed = DippedAndRestored(delayed);
        var immediatePulsed = DippedAndRestored(immediate);
        Motion.SetEnterDelay(delayed, 600_000);

        return Ui.Host(new Panel { Children = { delayed, immediate } },
            async _ =>
            {
                Motion.SetPulse(delayed, true);
                Motion.SetPulse(immediate, true);

                // Once the undelayed pulse has played, an undelayed "delayed" one would have too.
                await Ui.WaitUntil(immediatePulsed);
                delayedPulsed().ShouldBeFalse();
                delayed.Opacity.ShouldBe(1);
            });
    });

    [Fact]
    public Task OneShot_ClearedBeforeLoad_DoesNotPlay() => Ui.Run(static () =>
    {
        var control = new Border();
        Motion.SetGrowX(control, true);
        Motion.SetGrowX(control, false);

        return Ui.Host(control,
            _ =>
            {
                control.RenderTransform.ShouldBeNull();
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task FlashOnChange_TextChanged_FlashesUntilSwitchedOff() => Ui.Run(static () =>
    {
        var text = new TextBlock { Text = "1" };
        Motion.SetFlashOnChange(text, true);
        var dims = 0;
        text.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.OpacityProperty && text.Opacity < 1) dims++;
        };

        return Ui.Host(text,
            async _ =>
            {
                text.FontSize = 20;
                Dispatcher.UIThread.RunJobs();
                dims.ShouldBe(0);

                text.Text = "2";
                await Ui.WaitUntil(() => dims > 0 && Math.Abs(text.Opacity - 1) < 0.001);
                text.RenderTransform.ShouldBeNull();

                Motion.SetFlashOnChange(text, false);
                Motion.SetShakeOnTextChange(text, true);
                dims = 0;
                text.Text = "3";

                // The shake is applied synchronously, so the text handler has run by now.
                text.RenderTransform.ShouldBeOfType<TranslateTransform>();
                dims.ShouldBe(0);
                text.Opacity.ShouldBe(1, 0.001);
            });
    });

    [Fact]
    public Task ShakeOnTextChange_SwitchedOff_LeavesTransformAlone() => Ui.Run(static () =>
    {
        var text = new TextBlock { Text = "1" };
        Motion.SetShakeOnTextChange(text, true);
        Motion.SetShakeOnTextChange(text, false);

        return Ui.Host(text,
            _ =>
            {
                text.Text = "2";
                Dispatcher.UIThread.RunJobs();

                text.RenderTransform.ShouldBeNull();
                return Task.CompletedTask;
            });
    });

    private static Func<bool> DippedAndRestored(Visual control)
    {
        var dipped = false;
        control.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.OpacityProperty && control.Opacity < 1) dipped = true;
        };
        return () => dipped && Math.Abs(control.Opacity - 1) < 0.001;
    }
}
