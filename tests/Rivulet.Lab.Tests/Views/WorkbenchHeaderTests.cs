using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;
using Rivulet.Lab.Views.Controls;

namespace Rivulet.Lab.Tests.Views;

public sealed class WorkbenchHeaderTests
{
    [Fact]
    public Task Run_PulsesPrimaryButtonAndSlidesInStatePill() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();
        var header = new WorkbenchHeader { DataContext = vm };

        return Ui.Host(header,
            async _ =>
            {
                var pill = header.FindControl<Border>("StatePill").ShouldNotBeNull();
                var primary = header.FindControl<Button>("PrimaryButton").ShouldNotBeNull();
                var dims = CountDims(primary);
                pill.IsVisible.ShouldBeFalse();

                primary.Command.ShouldNotBeNull().Execute(null);
                vm.IsRunning.ShouldBeTrue();

                await Ui.WaitUntil(() => dims() > 0 && pill.RenderTransform is TranslateTransform);
                pill.IsVisible.ShouldBeTrue();
                vm.ResetCommand.Execute(null);
            });
    });

    [Fact]
    public Task Pause_PulsesPauseButton() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();
        var header = new WorkbenchHeader { DataContext = vm };

        return Ui.Host(
            header,
            async _ =>
            {
                var pause = header.FindControl<Button>("PauseButton").ShouldNotBeNull();
                var dims = CountDims(pause);
                vm.PrimaryActionCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                pause.Command.ShouldNotBeNull().Execute(null);
                vm.IsPaused.ShouldBeTrue();

                await Ui.WaitUntil(() => dims() > 0 && Math.Abs(pause.Opacity - 1) < 0.001);
                vm.ResetCommand.Execute(null);
            });
    });

    [Fact]
    public Task Run_MotionOff_DoesNotAnimate() => Ui.Run(static () =>
    {
        Ui.DisableMotion();
        var vm = new CoreViewModel();
        var header = new WorkbenchHeader { DataContext = vm };

        return Ui.Host(
            header,
            _ =>
            {
                vm.PrimaryActionCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                header.FindControl<Border>("StatePill").ShouldNotBeNull().RenderTransform.ShouldBeNull();
                vm.ResetCommand.Execute(null);
                return Task.CompletedTask;
            });
    });

    [Fact]
    public Task DataContext_Replaced_FollowsOnlyNewViewModel() => Ui.Run(static () =>
    {
        var previous = new CoreViewModel();
        var current = new CoreViewModel();
        var header = new WorkbenchHeader { DataContext = previous };

        return Ui.Host(
            header,
            async _ =>
            {
                var pill = header.FindControl<Border>("StatePill").ShouldNotBeNull();
                header.DataContext = current;

                previous.PrimaryActionCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                pill.RenderTransform.ShouldBeNull();

                current.PrimaryActionCommand.Execute(null);
                await Ui.WaitUntil(() => pill.RenderTransform is TranslateTransform);

                previous.ResetCommand.Execute(null);
                current.ResetCommand.Execute(null);
            });
    });

    [Fact]
    public Task Detach_StopsFollowingViewModelUntilReattached() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();
        var header = new WorkbenchHeader { DataContext = vm };
        var panel = new Panel { Children = { header } };

        return Ui.Host(
            panel,
            async _ =>
            {
                var pill = header.FindControl<Border>("StatePill").ShouldNotBeNull();
                panel.Children.Remove(header);

                vm.PrimaryActionCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                pill.RenderTransform.ShouldBeNull();
                vm.ResetCommand.Execute(null);

                panel.Children.Add(header);
                Dispatcher.UIThread.RunJobs();
                vm.PrimaryActionCommand.Execute(null);

                await Ui.WaitUntil(() => pill.RenderTransform is TranslateTransform);
                vm.ResetCommand.Execute(null);
            });
    });

    [Fact]
    public Task Run_StoppedBeforePillShows_SkipsPillAnimation() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();
        var header = new WorkbenchHeader { DataContext = vm };

        return Ui.Host(
            header,
            _ =>
            {
                AppearanceService.Instance.AnimationsEnabled.ShouldBeTrue();

                vm.PrimaryActionCommand.Execute(null);
                vm.ResetCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                header.FindControl<Border>("StatePill").ShouldNotBeNull().RenderTransform.ShouldBeNull();
                return Task.CompletedTask;
            });
    });

    private static Func<int> CountDims(Visual control)
    {
        var dims = 0;
        control.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.OpacityProperty && control.Opacity < 1)
                dims++;
        };
        return () => dims;
    }
}
