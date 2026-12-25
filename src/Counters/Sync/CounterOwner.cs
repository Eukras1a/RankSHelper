namespace RankSHelper;

// 卫月断线时也会记录并补发。标记随该游戏进程里的本体插件一起加载和释放。
internal static class CounterOwner
{
    private static string Name(int pid) => $@"Local\RankSHelper.Counter.Dalamud.{pid}";

    internal static EventWaitHandle? Register()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return new EventWaitHandle(true, EventResetMode.ManualReset, Name(Environment.ProcessId)); }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // 标记不可用时卫月仍正常工作，ACT 端会在无法确认独占时停止写入。
            return null;
        }
    }

    internal static bool IsPresent(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0) return true;
        try
        {
            if (!EventWaitHandle.TryOpenExisting(Name(pid), out var handle)) return false;
            handle.Dispose();
            return true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return true;
        }
    }
}
