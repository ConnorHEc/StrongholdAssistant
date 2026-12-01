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

/// <summary>
/// A covenant on the board whose layers change the numbers: the layers used, where they came from
/// (read = 游戏顶栏读到, manual = 玩家手动填, none = 没有，按 0 算) and how many operators count towards it.
/// </summary>
public sealed record DpsLayer(string Id, string Name, int Layers, string Source, int Count, int? ActivateAt)
{
    public bool Active => ActivateAt is int need && Count >= need;
}

public sealed record DpsResult(string BasedOn, string ComputedAt, DpsTarget[] Targets, OperatorDps[] Operators,
    string[] Assumptions)
{
    public DpsLayer[] Layers { get; init; } = [];
}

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
        var assumptions = new List<string>();
        // 地图只影响阻挡格与射程覆盖，不影响伤害数值：认不出地图时按第一张地图算，照常出 DPS。
        var map = field.MapId is { } mapId ? _board.Find(mapId) : null;
        if (map is null)
        {
            if (_board.Maps.Count == 0) return null;
            map = _board.Maps[0];
            assumptions.Add("地图没认出来，按默认地图算（只影响阻挡判定，不影响伤害数值）");
        }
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
        assumptions.Add("DPS 是对单个目标的预估：普攻和技能期间分开算（技能倍率、攻速、伤害类型、减防），按 45 秒里开技能的时间加权；不算暴击以外的随机");
        assumptions.Add("斩击、领域、弹药等机制特殊的技能按整场平均攻击力估算");
        assumptions.Add("战斗中才触发的效果没算进 DPS（叙拉古攻速窗口、伊比利亚持续伤害、击杀叠攻等）");
        return new(field.UpdatedAt, DateTimeOffset.UtcNow.ToString("O"), [.. targets],
            [.. rows.OrderByDescending(r => r.Vs[0].Total)], [.. assumptions.Distinct()])
        { Layers = LayerReport(input, onBoard, layers) };
    }

    /// <summary>The board's covenants that have a per-layer effect, with the layers the numbers used.</summary>
    private DpsLayer[] LayerReport(PlacementInput input, IReadOnlyList<PlacementCandidate> onBoard, IReadOnlyDictionary<string, int> layers)
    {
        // 同盟约的人数按不同干员算（同名副本只算一次），转职给的盟约也算。
        var members = new Dictionary<string, HashSet<string>>();
        foreach (var c in onBoard)
        {
            var op = _operators[c.Name];
            foreach (var name in op.CoreCovenants.Concat(op.AdditionalCovenants).Concat(c.Transforms))
                (members.TryGetValue(name, out var set) ? set : members[name] = []).Add(c.Name);
        }
        var read = (input.CovenantBar ?? []).Where(b => b.Layers is not null).Select(b => b.Id).ToHashSet();
        return [.. members.Where(m => PlacementPlanner.PerLayer(m.Key) > 0 && _ids.ContainsKey(m.Key))
            .Select(m =>
            {
                string id = _ids[m.Key];
                string source = read.Contains(id) ? "read" : input.ManualLayers.ContainsKey(id) ? "manual" : "none";
                return new DpsLayer(id, m.Key, layers.GetValueOrDefault(m.Key), source, m.Value.Count, _activation.GetValueOrDefault(m.Key));
            })
            .OrderByDescending(l => l.Active).ThenByDescending(l => l.Layers).ThenByDescending(l => l.Count)];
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

    private static string? Reach(SimUnit u)
    {
        string? normal = u.Pattern switch
        {
            { SkillOnly: true } => "只靠技能",
            { Targets: >= 99 } => "范围内全部",
            { Targets: > 1 } p => $"同时 {p.Targets} 个",
            { HitsBlocked: true } => "阻挡的全部",
            { SplashRadius: > 0 } => "溅射",
            { ChainTargets: > 1 } p => $"弹射 {p.ChainTargets} 个",
            _ => null,
        };
        string? skill = u.Skill switch
        {
            { Targets: >= 99 } => "技能时范围内全部",
            { Targets: > 1 } s => $"技能时同时 {s.Targets} 个",
            { HitsBlocked: true } => "技能时阻挡的全部",
            _ => null,
        };
        return normal is null ? skill : skill is null ? normal : $"{normal}，{skill}";
    }

    /// <summary>Same fight length the skill cycle and build_operator_profiles.py average over.</summary>
    private const double SkillWindowSeconds = 45;

    /// <summary>
    /// Skills whose damage comes from a mechanism of their own in the simulator (slash series, ground fields, ammo,
    /// ramping, stances …): their effect is only known as the average gain already in <see cref="SimUnit.Atk"/>.
    /// </summary>
    private static bool AveragedOnly(SimSkill s) =>
        s.Slashes is not null || s.GroundField is not null || s.AreaBurst > 0 || s.Liberator || s.Ammo > 0
        || s.FireWave > 0 || s.RemnantDamage > 0 || s.StopsAttack || s.BardZone > 0 || s.MeleeDuringSkill
        || s.FrozenGain > 0 || s.CastOnDamage || s.StanceAspd > 0 || s.DecayingAspd > 0 || s.AtkPerHit > 0
        || s.MarkDamage > 0 || s.Charges > 1;

    /// <summary>
    /// Seconds the skill runs within <see cref="SkillWindowSeconds"/>, on the simulator's SP rules: auto-charged 1 SP
    /// per second (+ talent SP), attack-charged 1 SP per normal attack, hit-charged about 1 SP per 2 s.
    /// A skill without a duration is one empowered attack per cast.
    /// </summary>
    internal static double SkillUptime(SimUnit u, SimSkill s, double skillInterval)
    {
        double perSp = s.Charge switch
        {
            SkillCharge.Attack => Math.Max(0.05, u.Interval),
            SkillCharge.Hit => 2.0,
            _ => 1 / (1 + Math.Max(0, u.SpPerSecond)),
        };
        double active = s.Duration > 0 ? s.Duration : skillInterval;
        double t = Math.Max(0, (s.Cost - s.Init) * perSp), on = 0;
        while (t < SkillWindowSeconds)
        {
            on += Math.Min(active, SkillWindowSeconds - t);
            t += active + s.Cost * perSp;
        }
        return on;
    }

    /// <summary>
    /// Expected damage per second on one enemy of <paramref name="t"/>, with the same per-hit formula as
    /// <see cref="ClearSimulator"/> (defence / resistance with the 5 % floor, ignores, riders, damage scales).
    /// With a modelled skill, normal attacks and the skill's window are counted apart (the skill's multiplier,
    /// attack speed, hits, damage type and defence / resistance debuffs) and weighted by how long each lasts;
    /// otherwise the fight-average attack is used. Healers report healing per second (attack ÷ interval).
    /// </summary>
    internal static double Dps(SimUnit u, DpsTarget t)
    {
        double rate = u.Pattern.HitsPerAttack / Math.Max(0.05, u.Interval);
        if (u.Healer || u.Pattern.HealAura > 0) return u.Atk * rate;
        double panel = u.Atk / Math.Max(1e-9, u.SkillFactor);
        double dot = ArtsOn(u.DotDps, t.Res - u.ResIgnore);
        if (u.Skill is not { } s || AveragedOnly(s))
            return Phase(u, t, u.Atk, panel, u.Interval, null) + dot;
        double baseInterval = Math.Max(0.05, u.BaseAttackInterval);
        double skillInterval = baseInterval / Math.Max(0.1, baseInterval / Math.Max(0.05, u.Interval) + s.SkillAspd / 100);
        if (s.SkillIntervalDelta != 0) skillInterval *= Math.Max(0.1, (baseInterval + s.SkillIntervalDelta) / baseInterval);
        double on = Math.Clamp(SkillUptime(u, s, skillInterval), 0, SkillWindowSeconds);
        double normal = u.Pattern.SkillOnly || s.OnlySkillAttacks ? 0 : Phase(u, t, panel, panel, u.Interval, null);
        double skill = Phase(u, t, panel * s.Gain, panel, skillInterval, s);
        return (normal * (SkillWindowSeconds - on) + skill * on) / SkillWindowSeconds + dot;
    }

    private static double ArtsOn(double amount, double res) =>
        amount <= 0 ? 0 : Math.Max(amount * (1 - Math.Clamp(res, 0, 100) / 100), 0.05 * amount);

    /// <summary>Damage per second while attacking at <paramref name="atk"/> every <paramref name="interval"/> s.</summary>
    private static double Phase(SimUnit u, DpsTarget t, double atk, double panel, double interval, SimSkill? s)
    {
        double res = t.Res + (s?.EnemyResAdd ?? 0) - (s?.ResIgnore ?? 0) - u.ResIgnore;
        double def = Math.Max(0, t.Def * (s?.EnemyDefScale ?? 1) * (1 - u.DefIgnoreRatio) - u.DefIgnore);
        double physical = Math.Max(atk - def, 0.05 * atk), arts = ArtsOn(atk, res);
        var kind = s is { Damage: not SkillDamage.Same } ? s.Damage : u.Arts ? SkillDamage.Arts : SkillDamage.Same;
        double hit = kind switch { SkillDamage.True => atk, SkillDamage.Arts => arts, _ => physical };
        if (u.Weakness && kind != SkillDamage.True) hit = Math.Max(physical, arts);
        hit += ArtsOn(u.ExtraArts * atk, t.Res - u.ResIgnore) + ArtsOn(u.EquipmentExtraArts * panel, t.Res - u.ResIgnore)
            + u.ExtraTrue * panel;
        hit *= u.OutputScale * u.DamageScale * (1 + u.Fragile);
        return hit * u.Pattern.HitsPerAttack * Math.Max(1, s?.Hits ?? 1) / Math.Max(0.05, interval);
    }
}
