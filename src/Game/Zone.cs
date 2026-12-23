namespace RankSHelper;

public readonly record struct Zone(uint World, uint Territory, uint Instance)
{
    internal static string WithInstance(string label, uint instance, bool compact = false) =>
        instance == 0 ? label : $"{label} · {instance}{(compact ? "线" : " 线")}";
}
