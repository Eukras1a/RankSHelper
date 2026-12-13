using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace RankSHelper;

internal sealed class ExtraIpc : IDisposable
{
    private readonly ICallGateProvider<uint, uint, uint, (string, long, int, Dictionary<uint, long>)> killProgress;
    private readonly ICallGateProvider<string, bool, Task<(string, long)>> bearTimers;
    private readonly ICallGateProvider<string, string, uint, long, Task<(string, long)>> bearMap;

    internal ExtraIpc(IDalamudPluginInterface pi, BearData data, CounterSync sync)
    {
        bearTimers = pi.GetIpcProvider<string, bool, Task<(string, long)>>("RankSHelper.BearTimers.V1");
        bearMap = pi.GetIpcProvider<string, string, uint, long, Task<(string, long)>>("RankSHelper.BearMap.V1");
        bearTimers.RegisterFunc(data.Timers);
        bearMap.RegisterFunc(data.Map);
        killProgress = pi.GetIpcProvider<uint, uint, uint, (string, long, int, Dictionary<uint, long>)>("RankSHelper.GetKillProgress.V1");
        killProgress.RegisterFunc((world, territory, instance) => sync.KillProgress(new(world, territory, instance)));
    }

    public void Dispose()
    {
        bearTimers.UnregisterFunc();
        bearMap.UnregisterFunc();
        killProgress.UnregisterFunc();
    }
}
