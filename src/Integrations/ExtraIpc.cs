using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace RankSHelper;

internal sealed class ExtraIpc : IDisposable
{
    private readonly IDalamudPluginInterface plugin;
    private readonly CounterSync counters;
    private readonly ICallGateSubscriber<bool> extraBusy;
    private readonly ICallGateProvider<bool> automationPending;
    private volatile bool pluginsChanged = true;
    private bool extraLoaded, warned;
    private readonly ICallGateProvider<uint, uint, uint, (string, long, int, Dictionary<uint, long>)> killProgress;
    private readonly ICallGateProvider<string, bool, Task<(string, long)>> bearTimers;
    private readonly ICallGateProvider<string, string, uint, long, Task<(string, long)>> bearMap;

    internal ExtraIpc(IDalamudPluginInterface pi, BearData data, CounterSync sync)
    {
        plugin = pi;
        counters = sync;
        extraBusy = pi.GetIpcSubscriber<bool>("RankSHelperExtra.AutomationBusy.V1");
        automationPending = pi.GetIpcProvider<bool>("RankSHelper.AutomationPending.V1");
        bearTimers = pi.GetIpcProvider<string, bool, Task<(string, long)>>("RankSHelper.BearTimers.V1");
        bearMap = pi.GetIpcProvider<string, string, uint, long, Task<(string, long)>>("RankSHelper.BearMap.V1");
        bearTimers.RegisterFunc(data.Timers);
        bearMap.RegisterFunc(data.Map);
        killProgress = pi.GetIpcProvider<uint, uint, uint, (string, long, int, Dictionary<uint, long>)>("RankSHelper.GetKillProgress.V1");
        killProgress.RegisterFunc((world, territory, instance) => sync.KillProgress(new(world, territory, instance)));
        pi.ActivePluginsChanged += PluginsChanged;
    }

    private void PluginsChanged(IActivePluginsChangedEventArgs _) => pluginsChanged = true;

    // 只报告已提交的请求，不能用本体的待执行计划阻止 Extra 接管。
    internal void RegisterAutomation(DiscardMenu discard, PetSwitcher pets) =>
        automationPending.RegisterFunc(() => discard.HasSubmitted || pets.Busy || counters.AutoFailurePending);

    internal bool IsExtraBusy()
    {
        try
        {
            // 操作前实时读取。没有接口时区分单独使用本体与旧版 Extra。
            if (extraBusy.HasFunction)
            {
                var busy = extraBusy.InvokeFunc();
                warned = false;
                return busy;
            }
            if (pluginsChanged)
            {
                pluginsChanged = false;
                extraLoaded = plugin.InstalledPlugins.Any(p => p.InternalName == "RankSHelperExtra" && p.IsLoaded);
                if (extraLoaded) Services.Log.Warning("无法确认 Extra 任务状态，暂停本体的自动舍弃、换宠和点寄，请更新 Extra。");
            }
            return extraLoaded;
        }
        catch (Exception ex)
        {
            pluginsChanged = true;
            if (!warned) Services.Log.Warning(ex, "读取 Extra 任务状态失败，暂停本体的自动舍弃、换宠和点寄。");
            warned = true;
            return true;
        }
    }

    public void Dispose()
    {
        plugin.ActivePluginsChanged -= PluginsChanged;
        automationPending.UnregisterFunc();
        bearTimers.UnregisterFunc();
        bearMap.UnregisterFunc();
        killProgress.UnregisterFunc();
    }
}
