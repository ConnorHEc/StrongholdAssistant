// 2026-11-30：新增手动标精锐（setFieldElite）；见 NOTICE。
using ASPAssistant.Core.Models;

namespace StrongholdAssistant.Host;

public sealed partial class HostApi
{
    /// <summary>标场上某格的人是不是精锐；推送 field，并重算站位推荐与 DPS。</summary>
    public FieldState SetFieldElite(FieldCell cell, bool? elite)
    {
        FieldState state; bool changed;
        lock (_fieldGate)
        {
            changed = _fieldTracker.SetElite(cell, elite, DateTimeOffset.UtcNow);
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
