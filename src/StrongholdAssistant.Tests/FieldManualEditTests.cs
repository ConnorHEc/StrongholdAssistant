// 2026-11-30：手动标精锐、配装备的测试；见 NOTICE。
using ASPAssistant.Core.Models;
using ASPAssistant.Core.Services;

namespace StrongholdAssistant.Tests;

public sealed class FieldManualEditTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static FieldObservation O(Dictionary<FieldCell, int> cells) => new(Now, true, "m01", 1, cells);

    [Fact]
    public void ManualEliteAndEquipmentFollowTheOperator()
    {
        var t = new FieldTracker(); var a = new FieldCell("board", 1, 1); var b = new FieldCell("board", 2, 1);
        t.Observe(O(new() { [a] = 1 })); t.SetOperator(a, "杰克", Now);
        FieldEquipment[] equipment = [new("维式重锤", true)];
        Assert.True(t.SetElite(a, true, Now));
        Assert.True(t.SetEquipment(a, equipment, Now));
        Assert.False(t.SetEquipment(a, equipment, Now));
        t.Observe(O(new() { [a] = 0, [b] = 1 })); t.Observe(O(new() { [a] = 0, [b] = 1 }));
        var unit = Assert.Single(t.State!.Units);
        Assert.Equal(b, unit.Cell);
        Assert.True(unit.Elite);
        Assert.Equal(equipment, unit.Equipment);
        // 详情面板读到的装备覆盖手动配的。
        t.Observe(O(new()) with { PanelOperator = "杰克", Equipment = [] });
        Assert.Empty(t.State!.Units.Single().Equipment!);
        // 清掉手动装备；场上状态把「没读到」和「没带」当成同一种（与上游一致）。
        Assert.True(t.SetEquipment(b, equipment, Now));
        Assert.True(t.SetEquipment(b, null, Now));
        Assert.Null(t.State!.Units.Single().Equipment);
    }

    [Fact]
    public void EmptyCellCannotBeEdited()
    {
        var t = new FieldTracker();
        Assert.Throws<ArgumentException>(() => t.SetElite(new("board", 0, 0), true, Now));
        Assert.Throws<ArgumentException>(() => t.SetEquipment(new("board", 0, 0), [], Now));
    }
}
