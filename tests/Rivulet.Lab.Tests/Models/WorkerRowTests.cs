using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class WorkerRowTests
{
    [Fact]
    public void FileStateRow_StartsQueued()
    {
        var row = new FileRow("orders.csv");

        row.Name.ShouldBe("orders.csv");
        row.StateText.ShouldBe("Queued");
        row.IsQueued.ShouldBeTrue();
        row.IsActive.ShouldBeFalse();
        row.IsDone.ShouldBeFalse();
    }

    [Fact]
    public void WorkerLaneRow_LabelAndProgressFollowChanges()
    {
        var lane = new LaneRow("W1");
        lane.Label.ShouldBe("W1 · —");
        lane.StateText.ShouldBe("Idle");
        var changed = new List<string?>();
        lane.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        lane.StateText = "Waiting";
        changed.ShouldContain(nameof(WorkerLaneRow.StateText));

        lane.File = "a.json";
        lane.Progress = 41.6;

        lane.Label.ShouldBe("W1 · a.json");
        lane.ProgressText.ShouldBe("42%");
        changed.ShouldContain(nameof(WorkerLaneRow.Label));
        changed.ShouldContain(nameof(WorkerLaneRow.ProgressText));
    }

    private sealed class FileRow(string name) : FileStateRow(name);

    private sealed class LaneRow(string name) : WorkerLaneRow(name);
}
