// 2026-11-30：新增场上干员 DPS 推送（dps），场上、对局、我的干员变化时重算；见 NOTICE。
using ASPAssistant.Core.Placement;

namespace StrongholdAssistant.Host;

public sealed partial class HostApi
{
    private readonly object _dpsGate = new();
    private DpsResult? _dps;
    private int _dpsGeneration;
    public DpsResult? Dps { get { lock (_dpsGate) return _dps; } }

    // 启动时不主动算：此时界面的 WebView2 还没就绪，推送会空引用。场上、对局、我的干员的推送都在界面就绪后才出现。
    private void InitializeDps()
    {
        Changed += (kind, _) =>
        {
            if (kind is "field" or "match" or "roster") ScheduleDps();
        };
    }

    // 只构造战斗单位、不跑模拟，几毫秒；短暂合并连续推送，旧结果被新一轮覆盖。
    private void ScheduleDps()
    {
        int generation;
        lock (_dpsGate) generation = ++_dpsGeneration;
        _ = Task.Run(async () =>
        {
            await Task.Delay(150);
            lock (_dpsGate) if (generation != _dpsGeneration) return;
            DpsResult? result = null;
            try
            {
                if (Field is { MapId: not null } field && field.Units.Any(u => u.Zone == "board" && u.Operator is not null))
                    result = _placementAdapter.ComputeDps(BuildPlacementInput(field, Match.Economy?.Round ?? field.Round));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                Collect(DateTimeOffset.UtcNow, b => b.Log("dps", new { error = e.Message }));
            }
            PublishDps(result, generation);
        });
    }

    private void PublishDps(DpsResult? result, int generation)
    {
        // 与站位推荐相同：消息桥要切到窗口线程。
        if (DialogOwner?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
        {
            dispatcher.BeginInvoke(() => PublishDps(result, generation));
            return;
        }
        lock (_dpsGate)
        {
            if (generation != _dpsGeneration) return;
            // 一直没有结果时不重复推送空值。
            if (result is null && _dps is null) return;
            _dps = result;
        }
        // DPS 是附加面板：推送出错只记日志，不能拖垮助手。
        try { Changed?.Invoke("dps", result!); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Collect(DateTimeOffset.UtcNow, b => b.Log("dps", new { error = e.Message }));
        }
    }
}
