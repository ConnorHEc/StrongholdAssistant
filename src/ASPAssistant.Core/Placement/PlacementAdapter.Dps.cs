// 2026-11-30：新增场上干员理论 DPS（基础 + 盟约·光环 + 装备），复用站位推荐的单位构造；见 NOTICE。
using ASPAssistant.Core.Models;

namespace ASPAssistant.Core.Placement;

/// <summary>A reference enemy the DPS is measured against.</summary>
public sealed record DpsTarget(string Id, string Label, double Def, double Res);

/// <summary>
/// Single-target damage per second against one <see cref="DpsTarget"/>, split by where it comes from:
/// the operator alone (stats, potential, talents, the carried skill averaged over a fight), what the lineup adds
/// (active covenants and their layers, other operators' auras) and what the equipment adds.
/// </summary>
public sealed record DpsSplit(double Base, double Lineup, double Equipment)
{
    public double Total => Base + Lineup + Equipment;
}

/// <param name="Damage">物理 / 法术 / 真实 / 治疗.</param>
/// <param name="Reach">How the attack lands beyond one target ("同时 3 个", "溅射", …); null: single target.</param>
/// <param name="Vs">One entry per <see cref="DpsResult.Targets"/>, same order.</param>
public sealed record OperatorDps(string Operator, FieldCell Cell, bool Elite, string Damage, double BaseAtk, double Atk,
    double AttacksPerSecond, string? Reach, DpsSplit[] Vs)
{
    /// <summary>The summon's owner when this row is a summon.</summary>
    public string? Owner { get; init; }
}

public sealed record DpsResult(string BasedOn, string ComputedAt, DpsTarget[] Targets, OperatorDps[] Operators,
    string[] Assumptions);

public sealed partial class PlacementAdapter
{
    public static readonly DpsTarget[] DpsPresets =
    [
        new("dummy", "木桩（0 防 0 抗）", 0, 0),
        new("armored", "高防（1000 防）", 1000, 10),
        new("resistant", "高法抗（50 抗）", 200, 50),
    ];

    /// <summary>
    /// Theoretical DPS of every operator on the board, with the covenants, layers, equipment and strategy the
    /// placement planner would use. Cheap (no simulation): it only builds the fight units.
    /// </summary>
    public DpsResult? ComputeDps(PlacementInput input)
    {
        var field = input.Field;
        if (field.MapId is null || _board.Find(field.MapId) is not { } map) return null;
        var assumptions = new List<string>();
        var (pool, origins, potentials, _, _) = BuildPool(input, assumptions);
        var onBoard = pool.Where(c => origins[c.Key].Zone == "board").ToList();
        if (onBoard.Count == 0) return null;
        var strategy = ResolveStrategy(input, assumptions);
        var layers = ResolveLayers(input, assumptions);

        var targets = new List<DpsTarget>();
        if (input.Round is > 0 && RoundTarget(input) is { } roundTarget) targets.Add(roundTarget);
        targets.AddRange(DpsPresets);

        var placement = onBoard.ToDictionary(c => c.Key,
            c => (Cell: new BoardCell(origins[c.Key].Col, origins[c.Key].Row), Facing: Facing.Right));
        var options = new PlacementOptions
        {
            FieldCount = onBoard.Count, Round = input.Round, CovenantLayers = layers, Potentials = potentials,
            Potential = 0, Strategy = strategy,
        };
        var bare = pool.Select(c => c with { Equipment = [] }).ToList();
        var full = Units(map, pool, placement, options);
        var noEquipment = Units(map, bare, placement, options);
        var rows = new List<OperatorDps>();
        foreach (var candidate in onBoard)
        {
            var origin = origins[candidate.Key];
            var cell = new FieldCell("board", origin.Col, origin.Row);
            // 单独上场、不带装备：只剩自身面板、潜能、天赋和技能均摊（单人即可激活的盟约除外）。
            var solo = Units(map, bare, new Dictionary<string, (BoardCell, Facing)> { [candidate.Key] = placement[candidate.Key] },
                options with { FieldCount = 1, CovenantLayers = new Dictionary<string, int>() });
            foreach (var (key, unit) in full)
            {
                bool own = key == candidate.Key;
                bool summon = key.StartsWith(candidate.Key + "·", StringComparison.Ordinal);
                if (!own && !summon) continue;
                var lineup = noEquipment.GetValueOrDefault(key) ?? unit;
                var alone = solo.GetValueOrDefault(key) ?? lineup;
                var stats = candidate.Profile?.StatsFor(candidate.IsElite);
                double baseAtk = own && stats is not null ? stats.Atk : alone.Atk / Math.Max(1e-9, alone.SkillFactor);
                rows.Add(new OperatorDps(own ? candidate.Name : key[(candidate.Key.Length + 1)..], cell, candidate.IsElite,
                    DamageKind(unit), Math.Round(baseAtk), Math.Round(unit.Atk / Math.Max(1e-9, unit.SkillFactor)),
                    Math.Round(unit.Pattern.HitsPerAttack / Math.Max(0.05, unit.Interval), 2), Reach(unit),
                    targets.Select(t =>
                    {
                        double a = Dps(alone, t), b = Dps(lineup, t), c = Dps(unit, t);
                        return new DpsSplit(Math.Round(a), Math.Round(b - a), Math.Round(c - b));
                    }).ToArray())
                { Owner = summon ? candidate.Name : null });
            }
        }
        assumptions.Add("DPS 是对单个目标的理论值，技能按整场平均摊入，不算暴击以外的随机");
        assumptions.Add("战斗中才触发的效果没算进 DPS（叙拉古攻速窗口、伊比利亚持续伤害、击杀叠攻等）");
        return new(field.UpdatedAt, DateTimeOffset.UtcNow.ToString("O"), [.. targets],
            [.. rows.OrderByDescending(r => r.Vs[0].Total)], [.. assumptions.Distinct()]);
    }

    private Dictionary<string, SimUnit> Units(GarrisonMap map, IReadOnlyList<PlacementCandidate> pool,
        IReadOnlyDictionary<string, (BoardCell Cell, Facing Facing)> placement, PlacementOptions options)
        => _planner.BuildSimUnits(map, pool, placement, options)
            .Where(u => u.ReserveFor is null && u.FixedSummonName is null)
            .GroupBy(u => u.Key).ToDictionary(g => g.Key, g => g.First());

    /// <summary>The round's enemies on average (weighted by how likely each group is), when the round is known.</summary>
    private DpsTarget? RoundTarget(PlacementInput input)
    {
        var streams = RoundStreams(input.Round!.Value, input.Mode, input.Solo, input.EnemyTypes, input.BossId);
        if (input.RoundEnemyNames is { Length: > 0 } names)
        {
            var matching = streams.Where(s => names.All(n => s.Spawns.Any(e => e.Profile.Name == n))).ToArray();
            if (matching.Length > 0) streams = matching;
        }
        double weight = 0, def = 0, res = 0;
        foreach (var stream in streams)
            foreach (var spawn in stream.Spawns)
            {
                weight += stream.Weight;
                def += stream.Weight * spawn.Profile.Def;
                res += stream.Weight * spawn.Profile.Res;
            }
        if (weight <= 0) return null;
        def = Math.Round(def / weight);
        res = Math.Round(res / weight);
        return new("round", $"本回合敌人均值（{def:0} 防 {res:0} 抗）", def, res);
    }

    private static string DamageKind(SimUnit u) =>
        u.Healer || u.Pattern.HealAura > 0 ? "治疗" : u.Arts ? "法术" : "物理";

    private static string? Reach(SimUnit u) => u.Pattern switch
    {
        { SkillOnly: true } => "只靠技能",
        { Targets: >= 99 } => "范围内全部",
        { Targets: > 1 } p => $"同时 {p.Targets} 个",
        { HitsBlocked: true } => "阻挡的全部",
        { SplashRadius: > 0 } => "溅射",
        { ChainTargets: > 1 } p => $"弹射 {p.ChainTargets} 个",
        _ => null,
    };

    /// <summary>
    /// Expected damage per second on one enemy of <paramref name="t"/>: the same per-hit formula as
    /// <see cref="ClearSimulator"/> (defence / resistance with the 5 % floor, ignores, riders, damage scales).
    /// Healers report healing per second (attack ÷ interval).
    /// </summary>
    internal static double Dps(SimUnit u, DpsTarget t)
    {
        double rate = u.Pattern.HitsPerAttack / Math.Max(0.05, u.Interval);
        if (u.Healer || u.Pattern.HealAura > 0) return u.Atk * rate;
        double Arts(double amount) =>
            amount <= 0 ? 0 : Math.Max(amount * (1 - Math.Clamp(t.Res - u.ResIgnore, 0, 100) / 100), 0.05 * amount);
        double Physical(double amount) =>
            Math.Max(amount - Math.Max(0, t.Def * (1 - u.DefIgnoreRatio) - u.DefIgnore), 0.05 * amount);
        double atk = u.Atk, panel = u.Atk / Math.Max(1e-9, u.SkillFactor);
        double hit = u.Arts ? Arts(atk) : Physical(atk);
        if (u.Weakness) hit = Math.Max(Physical(atk), Arts(atk));
        hit += Arts(u.ExtraArts * atk) + Arts(u.EquipmentExtraArts * panel) + u.ExtraTrue * panel;
        hit *= u.OutputScale * u.DamageScale * (1 + u.Fragile);
        return hit * rate + Arts(u.DotDps);
    }
}
