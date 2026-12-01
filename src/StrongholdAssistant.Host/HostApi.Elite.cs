// 2026-11-30：新增手动标精锐（setFieldElite）、手动配装备（setFieldEquipment）与手动填盟约层数（setCovenantLayers）；见 NOTICE。
using ASPAssistant.Core.Models;

namespace StrongholdAssistant.Host;

public sealed partial class HostApi
{
    /// <summary>标场上某格的人是不是精锐；推送 field，并重算站位推荐与 DPS。</summary>
    public FieldState SetFieldElite(FieldCell cell, bool? elite) =>
        UpdateFieldManually(() => _fieldTracker.SetElite(cell, elite, DateTimeOffset.UtcNow));

    /// <summary>手动指定场上某格的人带的装备（null = 不知道）；推送 field，并重算站位推荐与 DPS。</summary>
    public FieldState SetFieldEquipment(FieldCell cell, FieldEquipment[]? equipment)
    {
        if (equipment is not null)
        {
            var known = Catalog.GetProperty("equipment").EnumerateArray()
                .Select(e => e.GetProperty("name").GetString()).ToHashSet();
            if (equipment.Any(e => !known.Contains(e.Name))) throw new ArgumentException("装备名无效。");
            if (equipment.Length > 6) throw new ArgumentException("装备太多。");
        }
        return UpdateFieldManually(() => _fieldTracker.SetEquipment(cell, equipment, DateTimeOffset.UtcNow));
    }

    // 手动填的盟约层数，只对填的那一局有效；读到层数的盟约以读到的为准（PlacementAdapter.ResolveLayers）。
    private readonly object _manualLayersGate = new();
    private string? _manualLayersRecord;
    private Dictionary<string, int> _manualLayers = [];

    private IReadOnlyDictionary<string, int> ManualLayers()
    {
        lock (_manualLayersGate)
            return _manualLayersRecord == _activeRecord ? new Dictionary<string, int>(_manualLayers) : new Dictionary<string, int>();
    }

    /// <summary>手动填某个盟约的层数（null = 清掉）；重算 DPS 与站位推荐。</summary>
    public void SetCovenantLayers(string id, int? layers)
    {
        if (!Catalog.GetProperty("covenants").EnumerateArray().Any(c => c.GetProperty("id").GetString() == id))
            throw new ArgumentException("盟约无效。");
        if (layers is < 0 or > 9999) throw new ArgumentException("层数要在 0～9999 之间。");
        lock (_manualLayersGate)
        {
            if (_manualLayersRecord != _activeRecord) { _manualLayers = []; _manualLayersRecord = _activeRecord; }
            if (layers is int value) _manualLayers[id] = value; else _manualLayers.Remove(id);
        }
        ScheduleDps();
        SchedulePlacement();
    }

    private FieldState UpdateFieldManually(Func<bool> update)
    {
        FieldState state; bool changed;
        lock (_fieldGate)
        {
            changed = update();
            state = _fieldTracker.State!;
        }
        if (changed)
        {
            FieldOverlayChanged?.Invoke(state, _fieldOverlayGeometry);
            _publishingManualField = true;
            try { Changed?.Invoke("field", state); }
            finally { _publishingManualField = false; }
            SchedulePlacementCore(force: true);
        }
        return state;
    }
}
