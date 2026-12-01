// 2026-11-30：场上干员 DPS 面板的测试；见 NOTICE。
using System.Text.Json;
using System.Text.Json.Nodes;
using ASPAssistant.Core.Models;
using ASPAssistant.Core.Placement;
using StrongholdAssistant.Host;
using Xunit.Abstractions;
using BoardCell = ASPAssistant.Core.Placement.BoardCell;

namespace StrongholdAssistant.Tests;

public class DpsTests(ITestOutputHelper output)
{
    private static readonly string Data = Path.Combine(AppContext.BaseDirectory, "data");

    private static SimUnit Unit(double atk, double interval = 1, bool arts = false) =>
        new("x", new BoardCell(0, 0), [], false, 0, false, atk, interval, arts, 1000, 0, false);

    [Fact]
    public void FormulaMatchesSimulatorMitigation()
    {
        var unit = Unit(1000);
        Assert.Equal(1000, PlacementAdapter.Dps(unit, new("t", "", 0, 0)), 6);
        Assert.Equal(500, PlacementAdapter.Dps(unit, new("t", "", 500, 0)), 6);
        // 物理伤害最低保留攻击力的 5 %。
        Assert.Equal(50, PlacementAdapter.Dps(unit, new("t", "", 2000, 0)), 6);
        var caster = Unit(1000, interval: 2, arts: true);
        Assert.Equal(250, PlacementAdapter.Dps(caster, new("t", "", 2000, 50)), 6);
        Assert.Equal(25, PlacementAdapter.Dps(caster, new("t", "", 0, 100)), 6);
        // 无视防御：先按比例，再减固定值。
        var piercer = unit with { DefIgnoreRatio = .5, DefIgnore = 100 };
        Assert.Equal(1000 - (1000 * .5 - 100), PlacementAdapter.Dps(piercer, new("t", "", 1000, 0)), 6);
    }

    [Fact]
    public void SkillWindowIsCountedApartFromNormalAttacks()
    {
        // 面板 1000、间隔 1 秒；技能 20 SP 自动回复、持续 10 秒、攻击 ×3：45 秒里第 20～30 秒开着。
        var skill = new SimSkill(3, 20, 0, 10, SkillCharge.Auto);
        double factor = 1 + 2 * 10 / 45.0;
        var unit = Unit(1000 * factor) with { SkillFactor = factor, Skill = skill, BaseAttackInterval = 1 };
        Assert.Equal(10, PlacementAdapter.SkillUptime(unit, skill, 1), 6);
        // 木桩上与整场平均一致。
        Assert.Equal(1000 * factor, PlacementAdapter.Dps(unit, new("t", "", 0, 0)), 6);
        // 高防：普攻只剩 5 %（50），技能期间 3000 − 1000 = 2000；比先平均攻击再减防（≈444）高。
        Assert.Equal((50 * 35 + 2000 * 10) / 45.0, PlacementAdapter.Dps(unit, new("t", "", 1000, 0)), 6);
        // 技能改打法术并减防的情况按技能期间各自结算。
        var arts = unit with { Skill = skill with { Damage = SkillDamage.Arts } };
        Assert.Equal((50 * 35 + 3000 * .8 * 10) / 45.0, PlacementAdapter.Dps(arts, new("t", "", 1000, 20)), 6);
        var shred = unit with { Skill = skill with { EnemyDefScale = .5 } };
        Assert.Equal((50 * 35 + 2500 * 10) / 45.0, PlacementAdapter.Dps(shred, new("t", "", 1000, 0)), 6);
    }

    private static PlacementInput Input(GarrisonMap map, PlacementPlanner planner, string?[] board,
        Func<int, FieldEquipment[]?>? equipment = null, PlacementLayers[]? bar = null, Func<int, bool?>? elite = null)
    {
        var occupied = new HashSet<BoardCell>();
        var units = board.Select((n, i) =>
        {
            var cell = map.AllCells().First(c => c.Cell.Col is >= 0 and <= 6 && !occupied.Contains(c.Cell)
                && GarrisonMap.CanDeploy(c.Type, n is null || planner.IsMelee(n))).Cell;
            occupied.Add(cell);
            return new FieldUnit("board", cell.Col, cell.Row, 3, n, "manual");
        }).ToArray();
        var json = JsonSerializer.SerializeToNode(new FieldState("m10", 5, "2026-11-30T00:00:00Z", units, []), HostApi.JsonOptions)!;
        for (int i = 0; i < units.Length; i++)
        {
            json["units"]![i]!["status"] = "sure";
            if (equipment?.Invoke(i) is { } items)
                json["units"]![i]!["equipment"] = JsonSerializer.SerializeToNode(items, HostApi.JsonOptions);
            if (elite?.Invoke(i) is { } e) json["units"]![i]!["elite"] = e;
        }
        return new(json.Deserialize<PlacementField>(HostApi.JsonOptions)!, 5, "mode_multi_normal", false, null,
            ["SPECIAL", "ELEMENT", "DOT"], null, bar, null, null, new Dictionary<string, string?>(), "balanced");
    }

    private static async Task<(GarrisonMap Map, PlacementPlanner Planner, PlacementAdapter Adapter)> Load()
    {
        var store = new ASPAssistant.Core.Placement.JsonDataStore(Data);
        var ops = (await store.LoadOperatorsAsync()).ToDictionary(o => o.Name);
        var (covenants, _) = await store.LoadCovenantsAsync();
        var map = (await GarrisonBoardStore.LoadAsync(Data))!.Find("m10")!;
        return (map, new PlacementPlanner(ops, covenants), await PlacementAdapter.LoadAsync(Data));
    }

    private void Print(DpsResult result)
    {
        foreach (var r in result.Operators)
            output.WriteLine($"{r.Operator,-8} {r.Damage} 攻 {r.BaseAtk}→{r.Atk} {r.AttacksPerSecond}/s {r.Reach} | " +
                string.Join(" | ", r.Vs.Select((v, i) => $"{result.Targets[i].Id}: {v.Base}+{v.Lineup}+{v.Equipment}={v.Total}")));
        foreach (var a in result.Assumptions) output.WriteLine("· " + a);
    }

    [Fact]
    public async Task BoardOperatorsGetDpsAgainstEveryTarget()
    {
        var (map, planner, adapter) = await Load();
        var result = adapter.ComputeDps(Input(map, planner, ["塔露拉", "Mon3tr", "机械师", "乌啾", "维伊", "冻河"]));
        Assert.NotNull(result);
        Print(result);
        Assert.Equal("round", result.Targets[0].Id);
        Assert.Equal(["dummy", "armored", "resistant"], result.Targets.Skip(1).Select(t => t.Id));
        foreach (var name in new[] { "塔露拉", "Mon3tr", "机械师", "乌啾", "维伊", "冻河" })
            Assert.Contains(result.Operators, r => r.Operator == name && r.Owner is null);
        Assert.All(result.Operators, r =>
        {
            Assert.Equal(result.Targets.Length, r.Vs.Length);
            Assert.True(r.Vs[1].Total > 0, r.Operator);
            Assert.True(r.Vs[1].Base > 0, r.Operator);
            Assert.True(r.AttacksPerSecond > 0, r.Operator);
        });
        // 高防只会降低物理输出。
        Assert.All(result.Operators.Where(r => r.Damage == "物理"), r => Assert.True(r.Vs[2].Total <= r.Vs[1].Total, r.Operator));
        // 列表按第一个目标的总 DPS 从高到低。
        Assert.Equal(result.Operators.Select(r => r.Vs[0].Total).OrderByDescending(v => v), result.Operators.Select(r => r.Vs[0].Total));
    }

    [Fact]
    public async Task EquipmentShowsInItsOwnShare()
    {
        var (map, planner, adapter) = await Load();
        var effects = await CombatEffectStore.LoadAsync(Data);
        var item = effects.Equipment.First(p => p.Value.Normal is { Status: "simulated", Atk: > 0.05, Aspd: >= 0, LossRatio: 0, LossFlat: 0 }).Key;
        string?[] board = ["塔露拉", "Mon3tr", "机械师"];
        var bare = adapter.ComputeDps(Input(map, planner, board))!;
        var armed = adapter.ComputeDps(Input(map, planner, board, i => i == 0 ? [new FieldEquipment(item, false)] : []))!;
        Print(armed);
        var before = bare.Operators.Single(r => r.Operator == "塔露拉").Vs[1];
        var after = armed.Operators.Single(r => r.Operator == "塔露拉").Vs[1];
        output.WriteLine($"{item}: {before.Total} → {after.Total}");
        Assert.Equal(0, before.Equipment);
        Assert.True(after.Equipment > 0);
        Assert.Equal(before.Base, after.Base);
        Assert.DoesNotContain(armed.Operators.Where(r => r.Operator != "塔露拉"), r => r.Vs[1].Equipment != 0);
    }

    [Fact]
    public async Task MarkedEliteUsesEliteStats()
    {
        var (map, planner, adapter) = await Load();
        string?[] board = ["塔露拉", "Mon3tr", "机械师"];
        var normal = adapter.ComputeDps(Input(map, planner, board))!;
        var elite = adapter.ComputeDps(Input(map, planner, board, elite: i => i == 0 ? true : null))!;
        Print(elite);
        var before = normal.Operators.Single(r => r.Operator == "塔露拉");
        var after = elite.Operators.Single(r => r.Operator == "塔露拉");
        output.WriteLine($"塔露拉 普通 {before.BaseAtk} 攻 / {before.Vs[1].Total} DPS → 精锐 {after.BaseAtk} 攻 / {after.Vs[1].Total} DPS");
        Assert.False(before.Elite);
        Assert.True(after.Elite);
        Assert.True(after.BaseAtk > before.BaseAtk);
        Assert.True(after.Vs[1].Total > before.Vs[1].Total);
        Assert.Contains("精锐按没有算", normal.Assumptions);
    }

    [Fact]
    public async Task CovenantLayersRaiseDpsAndAreReported()
    {
        var (map, planner, adapter) = await Load();
        string?[] board = ["塔露拉", "Mon3tr", "机械师", "乌啾", "维伊", "冻河"];
        var plain = adapter.ComputeDps(Input(map, planner, board))!;
        foreach (var l in plain.Layers) output.WriteLine($"{l.Name}({l.Id}) {l.Count}/{l.ActivateAt} 激活={l.Active} 层={l.Layers} 来源={l.Source}");
        Assert.NotEmpty(plain.Layers);
        Assert.All(plain.Layers, l => Assert.Equal("none", l.Source));
        var active = plain.Layers.Where(l => l.Active).ToArray();
        Assert.NotEmpty(active);
        var manual = active.ToDictionary(l => l.Id, _ => 300);
        var boosted = adapter.ComputeDps(Input(map, planner, board) with { ManualLayers = manual })!;
        Assert.All(boosted.Layers.Where(l => manual.ContainsKey(l.Id)), l => { Assert.Equal("manual", l.Source); Assert.Equal(300, l.Layers); });
        double before = plain.Operators.Sum(o => o.Vs[1].Total), after = boosted.Operators.Sum(o => o.Vs[1].Total);
        output.WriteLine($"木桩总 DPS：0 层 {before} → 300 层 {after}");
        Assert.True(after > before * 1.3);
        Assert.Contains(boosted.Assumptions, a => a.Contains("手动填"));
        // 读到的层数优先于手动填的。
        var read = adapter.ComputeDps(Input(map, planner, board, bar: [new PlacementLayers(active[0].Id, 10)]) with { ManualLayers = manual })!;
        var first = read.Layers.Single(l => l.Id == active[0].Id);
        Assert.Equal("read", first.Source);
        Assert.Equal(10, first.Layers);
    }

    [Fact]
    public async Task ResultSerializesForTheBridge()
    {
        var (map, planner, adapter) = await Load();
        var result = adapter.ComputeDps(Input(map, planner, ["塔露拉", "Mon3tr", "机械师", "乌啾", "维伊", "冻河"],
            equipment: i => i == 0 ? [new FieldEquipment("维式重锤", true)] : null) with { ManualLayers = new Dictionary<string, int> { ["arcane"] = 271 } })!;
        var json = JsonSerializer.Serialize(result, HostApi.JsonOptions);
        output.WriteLine(json[..Math.Min(600, json.Length)]);
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("operators").GetArrayLength() > 0);
        Assert.Equal("manual", doc.RootElement.GetProperty("layers").EnumerateArray().Single(l => l.GetProperty("id").GetString() == "arcane").GetProperty("source").GetString());
        Assert.True(doc.RootElement.GetProperty("operators")[0].GetProperty("vs")[0].TryGetProperty("total", out _));
    }

    [Fact]
    public async Task UnknownMapStillGivesDps()
    {
        var (map, planner, adapter) = await Load();
        var input = Input(map, planner, ["塔露拉", "Mon3tr", "机械师"]);
        var known = adapter.ComputeDps(input)!;
        var unknown = adapter.ComputeDps(input with { Field = input.Field with { MapId = null } });
        Assert.NotNull(unknown);
        Assert.Contains(unknown.Assumptions, a => a.StartsWith("地图没认出来"));
        Assert.Equal(known.Operators.Length, unknown.Operators.Length);
        // 伤害数值和地图无关。
        Assert.Equal(known.Operators.Single(o => o.Operator == "塔露拉").Vs[1].Total, unknown.Operators.Single(o => o.Operator == "塔露拉").Vs[1].Total);
    }

    [Fact]
    public async Task EmptyBoardHasNoResult()
    {
        var (map, planner, adapter) = await Load();
        Assert.Null(adapter.ComputeDps(Input(map, planner, [null, null])));
    }
}
