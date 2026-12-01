// 2026-11-30：新增手动标精锐（3 合 1 后的形态识别不到）；见 NOTICE。
using ASPAssistant.Core.Models;

namespace ASPAssistant.Core.Services;

public sealed partial class FieldTracker
{
    /// <summary>
    /// 手动标这格的人是不是精锐（null = 不知道）。标记跟着人走：拖动、同一个人被重新认出都保留，换成别人才清掉。
    /// </summary>
    public bool SetElite(FieldCell cell, bool? elite, DateTimeOffset at)
    {
        if (!_units.TryGetValue(cell, out var unit) || unit.Operator is null)
            throw new ArgumentException("这格还没有识别到干员。");
        _units[cell] = unit with { Elite = elite };
        return Publish(State?.MapId, State?.Round, at);
    }
}
