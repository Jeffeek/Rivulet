using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;
using Rivulet.Lab.Views;

namespace Rivulet.Lab.Tests.Views;

public sealed class PipelineViewTests
{
    [Fact]
    public Task SelectStage_Overflowing_ScrollsSelectedCardIntoCenter() => Ui.Run(static () => Host(static (view, vm, scroll) =>
        {
            var centered = 0;
            foreach (var stage in vm.Stages)
            {
                Select(vm, stage.Name);

                var (left, right) = CardEdges(view, scroll, stage.Name);
                left.ShouldBeGreaterThanOrEqualTo(-1);
                right.ShouldBeLessThanOrEqualTo(scroll.Viewport.Width + 1);

                var clamped = scroll.Offset.X <= 0 || scroll.Offset.X >= MaxOffset(scroll) - 1;
                if (clamped) continue;

                ((left + right) / 2).ShouldBe(scroll.Viewport.Width / 2, 2);
                centered++;
            }

            // Guards against a window so wide that every stage is pinned to an end.
            centered.ShouldBeGreaterThan(0);

            Select(vm, vm.Stages[0].Name);
            scroll.Offset.X.ShouldBe(0);
            Select(vm, vm.Stages[^1].Name);
            scroll.Offset.X.ShouldBe(MaxOffset(scroll), 1);
        },
        800));

    [Fact]
    public Task AddStage_ScrollsToTheNewStage() => Ui.Run(static () => Host(static (_, vm, scroll) =>
    {
        Select(vm, vm.Stages[0].Name);

        vm.AddStageCommand.Execute("SelectParallel");
        Dispatcher.UIThread.RunJobs();

        scroll.Offset.X.ShouldBeGreaterThan(0);
        scroll.Offset.X.ShouldBe(MaxOffset(scroll), 1);
    }));

    [Fact]
    public Task UnknownSelection_ScrollsToFirstStage() => Ui.Run(static () => Host(static (_, vm, scroll) =>
    {
        Select(vm, vm.Stages[^1].Name);

        Select(vm, "missing");

        scroll.Offset.X.ShouldBe(0);
    }));

    [Fact]
    public Task Stages_Cleared_KeepsViewUsable() => Ui.Run(static () => Host(static (_, vm, scroll) =>
    {
        vm.Stages.Clear();
        Dispatcher.UIThread.RunJobs();

        scroll.Offset.X.ShouldBe(0);
    }));

    [Fact]
    public Task SelectStage_EverythingFits_DoesNotScroll() => Ui.Run(static () => Host(
        static (_, vm, scroll) =>
        {
            Select(vm, vm.Stages[^1].Name);

            MaxOffset(scroll).ShouldBe(0);
            scroll.Offset.ShouldBe(new Vector(0, 0));
        },
        2000
    ));

    [Fact]
    public Task DataContext_Replaced_FollowsOnlyNewViewModel() => Ui.Run(static () => Host(static (view, previous, scroll) =>
    {
        var current = new PipelineViewModel();
        Select(current, current.Stages[^1].Name);

        view.DataContext = current;
        Dispatcher.UIThread.RunJobs();
        var end = scroll.Offset.X;
        end.ShouldBeGreaterThan(0);

        Select(previous, previous.Stages[0].Name);
        scroll.Offset.X.ShouldBe(end);

        Select(current, current.Stages[0].Name);
        scroll.Offset.X.ShouldBe(0);
    }));

    [Fact]
    public Task Detach_IgnoresSelectionUntilReattached() => Ui.Run(static () => Host(static (view, vm, scroll) =>
    {
        var panel = (Panel)view.Parent!;
        Select(vm, vm.Stages[0].Name);
        panel.Children.Remove(view);

        Select(vm, vm.Stages[^1].Name);
        scroll.Offset.X.ShouldBe(0);

        panel.Children.Add(view);
        Dispatcher.UIThread.RunJobs();
        scroll.Offset.X.ShouldBeGreaterThan(0);
    }));

    private static Task Host(Action<PipelineView, PipelineViewModel, ScrollViewer> body, double width = 1100)
    {
        Ui.DisableMotion();
        var vm = new PipelineViewModel();
        var view = new PipelineView { DataContext = vm };

        return Ui.Host(new Panel { Children = { view } },
            window =>
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                body(view, vm, view.FindControl<ScrollViewer>("StageFlowScroll").ShouldNotBeNull());
                return Task.CompletedTask;
            });
    }

    private static void Select(PipelineViewModel vm, string name)
    {
        vm.SelectedStageName = name;
        Dispatcher.UIThread.RunJobs();
    }

    private static double MaxOffset(IScrollable scroll) => Math.Max(0, scroll.Extent.Width - scroll.Viewport.Width);

    private static (double Left, double Right) CardEdges(Visual view, Visual scroll, string name)
    {
        var card = view.GetVisualDescendants()
            .OfType<Border>()
            .Single(b => b is { Width: 172, DataContext: StageItem stage } && stage.Name == name);
        var left = card.TranslatePoint(new Point(0, 0), scroll).ShouldNotBeNull().X;
        return (left, left + card.Bounds.Width);
    }
}
