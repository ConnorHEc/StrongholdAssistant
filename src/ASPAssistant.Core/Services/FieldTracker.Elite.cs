// 2026-11-30：新增手动标精锐与手动配装备（3 合 1 后的形态、没选中过的装备识别不到）；见 NOTICE。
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

    /// <summary>
    /// 手动指定这格的人带的装备（null = 不知道，空数组 = 确定没带）。和详情面板读到的装备是同一份：
    /// 之后选中这名干员读到装备时以读到的为准；装备跟着人拖动，换成别人才清掉。
    /// </summary>
    public bool SetEquipment(FieldCell cell, FieldEquipment[]? equipment, DateTimeOffset at)
    {
        if (!_units.TryGetValue(cell, out var unit) || unit.Operator is null)
            throw new ArgumentException("这格还没有识别到干员。");
        _units[cell] = unit with { Equipment = equipment };
        return Publish(State?.MapId, State?.Round, at);
    }
}
