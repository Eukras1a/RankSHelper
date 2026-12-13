namespace RankSHelper;

public readonly record struct Zone(uint World, uint Territory, uint Instance)
{
    internal static string WithInstance(string label, uint instance) => instance == 0 ? label : $"{label} · {instance} 线";
}
