using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class MotionServiceTests
{
    // Long enough that an animation is still pending while the test interrupts it.
    private const int Pending = 600_000;

    [
        Theory,
        InlineData(true, true),
        InlineData(false, false)
    ]
    public Task Animations_MotionOff_LeaveControlUntouched(bool reduceMotion, bool extraMotions) => Ui.Run(() =>
    {
        AppearanceService.Instance.Update(s =>
        {
            s.ReduceMotion = reduceMotion;
            s.ExtraMotions = extraMotions;
        });
        var control = new Border { Opacity = 0.5 };

        MotionService.PlayEnter(control);
        MotionService.Flash(control);
        MotionService.ShakeX(control);
        MotionService.GrowX(control);
        MotionService.PulseOnce(control);

        control.Opacity.ShouldBe(0.5);
        control.RenderTransform.ShouldBeNull();
    });

    [Fact]
    public Task Animations_NullControl_AreIgnored() => Ui.Run(static () => Should.NotThrow(static () =>
    {
        MotionService.PlayEnter(null);
        MotionService.Flash(null);
        MotionService.ShakeX(null);
        MotionService.GrowX(null);
        MotionService.PulseOnce(null);
    }));

    [
        Theory,
        InlineData("enter"),
        InlineData("flash"),
        InlineData("pulse")
    ]
    public Task OpacityAnimation_Finished_RestoresFullOpacity(string kind) => Ui.Run(() =>
    {
        var control = new Border { Opacity = 0.3 };

        return Ui.Host(control,
            async _ =>
            {
                switch (kind)
                {
                    case "enter":
                        MotionService.PlayEnter(control, 0);
                    break;
                    case "flash":
                        MotionService.Flash(control);
                    break;
                    default:
                        MotionService.PulseOnce(control);
                    break;
                }

                await Ui.WaitUntil(() => Math.Abs(control.Opacity - 1) < 0.001);
                control.RenderTransform.ShouldBeNull();
            });
    });

    [Fact]
    public Task PlayEnter_WithOffset_SettlesAtRest() => Ui.Run(static () =>
    {
        var control = new Border { Opacity = 0.3 };

        return Ui.Host(control,
            _ =>
            {
                MotionService.PlayEnter(control, 20);
                var translate = control.RenderTransform.ShouldBeOfType<TranslateTransform>();

                return Ui.WaitUntil(() => Math.Abs(control.Opacity - 1) < 0.001 && translate.Y == 0);
            });
    });

    [Fact]
    public Task ShakeX_Repeated_ReusesOneTransform() => Ui.Run(static () =>
    {
        var control = new Border();

        MotionService.ShakeX(control);
        var translate = control.RenderTransform.ShouldBeOfType<TranslateTransform>();
        MotionService.ShakeX(control);

        control.RenderTransform.ShouldBeSameAs(translate);
    });

    [
        Theory,
        InlineData("rotate"),
        InlineData("operations"),
        InlineData("group")
    ]
    public Task Transforms_ExistingRenderTransform_IsKeptAndExtended(string kind) => Ui.Run(() =>
    {
        ITransform existing = kind switch
        {
            "rotate" => new RotateTransform(10),
            "operations" => TransformOperations.Parse("rotate(10deg)"),
            _ => new TransformGroup { Children = { new RotateTransform(10) } }
        };
        var original = existing.Value;
        var control = new Border { RenderTransform = existing };

        MotionService.ShakeX(control, durationMs: Pending);
        MotionService.GrowX(control, delayMs: Pending);
        MotionService.ShakeX(control);
        MotionService.GrowX(control);

        var children = control.RenderTransform.ShouldBeOfType<TransformGroup>().Children;
        children.Count.ShouldBe(3);
        children[0].Value.ShouldBe(original);
        children[1].ShouldBeOfType<TranslateTransform>();
        children[2].ShouldBeOfType<ScaleTransform>();
    });

    [Fact]
    public Task GrowX_OnExistingTransform_AddsScaleToGroup() => Ui.Run(static () =>
    {
        var rotate = new RotateTransform(10);
        var control = new Border { RenderTransform = rotate };

        MotionService.GrowX(control, delayMs: Pending);

        var children = control.RenderTransform.ShouldBeOfType<TransformGroup>().Children;
        children.Count.ShouldBe(2);
        children[0].ShouldBeSameAs(rotate);
        children[1].ShouldBeOfType<ScaleTransform>().ScaleX.ShouldBe(0);
    });

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public Task Transforms_ReplacedByCaller_AreRecreated(bool startWithGroup) => Ui.Run(() =>
    {
        var control = new Border { RenderTransform = startWithGroup ? new RotateTransform(10) : null };
        MotionService.ShakeX(control, durationMs: Pending);
        var first = control.RenderTransform;

        var replacement = new RotateTransform(45);
        control.RenderTransform = replacement;
        MotionService.ShakeX(control, durationMs: Pending);

        var group = control.RenderTransform.ShouldBeOfType<TransformGroup>();
        group.ShouldNotBeSameAs(first);
        group.Children.Count.ShouldBe(2);
        group.Children[0].ShouldBeSameAs(replacement);
        group.Children[1].ShouldBeOfType<TranslateTransform>().ShouldNotBeSameAs(first);
    });

    [Fact]
    public Task GrowX_AfterTransformRemoved_CreatesNewScale() => Ui.Run(static () =>
    {
        var control = new Border();
        MotionService.GrowX(control, delayMs: Pending);
        var first = control.RenderTransform;

        control.RenderTransform = null;
        MotionService.GrowX(control, delayMs: Pending);

        control.RenderTransform.ShouldBeOfType<ScaleTransform>().ShouldNotBeSameAs(first);
    });

    [Fact]
    public Task Reset_AfterAnimations_RestoresRestingState() => Ui.Run(static () =>
    {
        var control = new Border();
        MotionService.ShakeX(control, durationMs: Pending);
        MotionService.GrowX(control, delayMs: Pending);
        var children = control.RenderTransform.ShouldBeOfType<TransformGroup>().Children;
        var translate = children[0].ShouldBeOfType<TranslateTransform>();
        var scale = children[1].ShouldBeOfType<ScaleTransform>();
        translate.X = 3;
        translate.Y = 4;
        scale.ScaleY = 0.5;
        control.Opacity = 0.2;

        MotionService.Reset(control);

        control.Opacity.ShouldBe(1);
        (translate.X, translate.Y).ShouldBe((0, 0));
        (scale.ScaleX, scale.ScaleY).ShouldBe((1, 1));
    });

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public Task Reset_WithoutScale_RestoresOpacityAndOffset(bool shaken) => Ui.Run(() =>
    {
        var control = new Border { Opacity = 0.2 };
        if (shaken) MotionService.ShakeX(control, durationMs: Pending);

        MotionService.Reset(control);

        control.Opacity.ShouldBe(1);
        (control.RenderTransform?.Value ?? Matrix.Identity).ShouldBe(Matrix.Identity);
    });

    [Fact]
    public Task DisableMotion_MidFlight_RestoresFullOpacityAndFreesSlot() => Ui.Run(static () =>
    {
        var control = new Border();

        return Ui.Host(control,
            async _ =>
            {
                MotionService.PlayEnter(control, 0, delayMs: Pending);
                control.Opacity = 0.2;

                Ui.DisableMotion();
                await Ui.WaitUntil(() => Math.Abs(control.Opacity - 1) < 0.001);

                AppearanceService.Instance.Update(static s => s.ReduceMotion = false);
                control.Opacity = 0.3;
                MotionService.PulseOnce(control);
                await Ui.WaitUntil(() => Math.Abs(control.Opacity - 1) < 0.001);
            });
    });

    [Fact]
    public Task Detach_MidFlight_CancelsSoAnimationCanRunAgain() => Ui.Run(static () =>
    {
        var control = new Border();
        var panel = new Panel { Children = { control } };

        return Ui.Host(panel,
            _ =>
            {
                MotionService.PulseOnce(control, Pending);

                panel.Children.Remove(control);
                panel.Children.Add(control);

                // Would be skipped as overlapping if the pending run were still registered.
                control.Opacity = 0.3;
                MotionService.PulseOnce(control);
                return Ui.WaitUntil(() => Math.Abs(control.Opacity - 1) < 0.001);
            });
    });

    [Fact]
    public Task PlayEnter_WithOffset_SlidesFromTheOffset() => Ui.Run(static () =>
    {
        var control = new Border();

        return Ui.Host(control,
            async _ =>
            {
                MotionService.PlayEnter(control, 20, 300);
                var translate = control.RenderTransform.ShouldBeOfType<TranslateTransform>();

                await Ui.WaitUntil(() => translate.Y > 0);
                await Ui.WaitUntil(() => translate.Y == 0);
            });
    });

    [Fact]
    public Task ShakeX_MovesAndReturns() => Ui.Run(static () =>
    {
        var control = new Border();

        return Ui.Host(control,
            async _ =>
            {
                MotionService.ShakeX(control, 8, 300);
                var translate = control.RenderTransform.ShouldBeOfType<TranslateTransform>();

                await Ui.WaitUntil(() => translate.X != 0);
                await Ui.WaitUntil(() => translate.X == 0);
            });
    });

    [Fact]
    public Task GrowX_Finished_ShowsFullWidth() => Ui.Run(static () =>
    {
        var control = new Border();

        return Ui.Host(control,
            _ =>
            {
                MotionService.GrowX(control);
                var scale = control.RenderTransform.ShouldBeOfType<ScaleTransform>();
                scale.ScaleX.ShouldBe(0);

                return Ui.WaitUntil(() => Math.Abs(scale.ScaleX - 1) < 0.001);
            });
    });

    [Fact]
    public Task GrowX_DetachedBeforeItStarts_IsNotLeftCollapsed() => Ui.Run(static () =>
    {
        var control = new Border();
        var panel = new Panel { Children = { control } };

        return Ui.Host(panel,
            _ =>
            {
                MotionService.GrowX(control, delayMs: Pending);

                panel.Children.Remove(control);

                control.RenderTransform.ShouldBeOfType<ScaleTransform>().ScaleX.ShouldBe(1);
                return Task.CompletedTask;
            });
    });
}
