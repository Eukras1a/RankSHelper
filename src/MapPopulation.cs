using Dalamud.Bindings.ImGui;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Hooking;
using Dalamud.Interface;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;
using RankSHelper.Ui;
using System.Numerics;
using SearchCompany = FFXIVClientStructs.FFXIV.Client.UI.Agent.GrandCompany;

namespace RankSHelper;

internal sealed unsafe class MapPopulation : IDisposable
{
    private enum SearchState { Idle, Running, Complete, Partial, Failed }
    private readonly record struct Range(ushort Min, ushort Max, ulong Jobs, SearchCompany? Company = null, bool SeenInParent = false);
    private sealed record InstanceSample(DateTime CapturedAt, uint[] Counts, string TooltipText);
    private static byte CompanyBit(SearchCompany company) => (byte)(1 << (int)company);
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(15);
    private readonly HuntCatalog catalog;
    private readonly IDtrBarEntry lineEntry;
    private readonly Hook<PublicInstance.Delegates.ShowInstanceSelection>? instances;
    private Hook<InfoProxySearch.Delegates.RequestData>? searchRequest;
    private Hook<InfoProxySearch.Delegates.EndRequest>? searchEnd;
    private readonly Queue<Range> remaining = [];
    private readonly HashSet<(string Name, ushort Home)> players = [];
    private readonly Dictionary<(uint World, uint Map), InstanceSample> samples = [];
    private readonly ushort levelCap;
    private readonly ulong jobs;
    private Zone here, searchZone;
    private ushort searchRegion;
    private Range range;
    private DateTime responseDeadline, next, started;
    private SearchState state;
    private bool Running => state == SearchState.Running;
    private bool waiting, incomplete, submitting;
    private int outstandingSearches;
    private byte currentRequest;
    private byte? expiredRequest;
    private string status = "";
    internal bool IsOpen { get; set; }
    internal event System.Action? OpenRequested;

    internal MapPopulation(HuntCatalog catalog)
    {
        this.catalog = catalog;
        lineEntry = Services.DtrBar.Get("S怪小助手 · 当前分线");
        lineEntry.Shown = false;
        lineEntry.OnClick = click => { if (click.ClickType == MouseClickType.Left) OpenRequested?.Invoke(); };
        // Playable levels form a contiguous range with HP scaling, including the cap.
        // ParamGrow also contains non-player rows after the unused levels.
        var growth = Services.Data.GetExcelSheet<ParamGrow>();
        levelCap = 1;
        while (growth.GetRowOrDefault((uint)levelCap + 1) is { HpModifier: > 0 }) levelCap++;
        // Native Player Search uses bit 0 for Gladiator (ClassJob 1) and bit 1 for Pugilist (ClassJob 2).
        foreach (var job in Services.Data.GetExcelSheet<ClassJob>())
            if (job.RowId is >= 1 and <= 64 && !job.Abbreviation.IsEmpty)
                jobs |= 1UL << ((int)job.RowId - 1);
        if (PublicInstance.Addresses.ShowInstanceSelection.Value != 0)
        {
            try
            {
                instances = Services.Interop.HookFromAddress<PublicInstance.Delegates.ShowInstanceSelection>(
                    PublicInstance.Addresses.ShowInstanceSelection.Value, OnInstances);
                instances.Enable();
            }
            catch (Exception ex) { instances?.Dispose(); instances = null; Services.Log.Warning(ex, "Instance population is unavailable"); }
        }
    }

    private void OnInstances(PublicInstance* self, uint territory, uint count, uint* counts, uint length)
    {
        if (counts != null && count is > 0 and <= 9 && length >= count)
        {
            var world = Services.CurrentZone.World;
            if (world != 0)
            {
                var capturedAt = DateTime.Now;
                var values = new uint[count];
                var lines = new string[count + 1];
                lines[0] = $"分线选择菜单人数 · {capturedAt:HH:mm:ss}";
                for (var i = 0; i < count; i++)
                {
                    values[i] = counts[i];
                    lines[i + 1] = $"{i + 1} 线  {(counts[i] <= 10000 ? $"{counts[i]} 人" : "未知")}";
                }
                samples[(world, territory)] = new(capturedAt, values, string.Join("\n", lines));
                if (here.World == world && here.Territory == territory) UpdateTooltip();
            }
        }
        instances!.Original(self, territory, count, counts, length);
    }

    internal void Update(Zone zone)
    {
        if (here != zone)
        {
            var login = here.World == 0 && zone.World != 0;
            here = zone;
            if (zone.Instance != 0) lineEntry.Text = $"{zone.Instance} 线";
            lineEntry.Shown = zone.Instance != 0;
            UpdateTooltip();
            if (!Running)
            {
                state = SearchState.Idle;
                status = "";
            }
            else if (zone != searchZone) Stop("地图已切换，查询已停止。");
            if (zone.World == 0) { outstandingSearches = 0; expiredRequest = null; }
            else if (login) ObserveSearch(InfoProxySearch.Instance());
        }
        var now = DateTime.UtcNow;
        if (outstandingSearches > 0 && now >= responseDeadline)
        {
            expiredRequest = currentRequest;
            outstandingSearches = 0;
            if (waiting) Stop("游戏未返回完整结果，可重新查询。");
        }
        if (Running && !waiting && outstandingSearches == 0 && now >= next) SendNext();
    }

    private void UpdateTooltip()
    {
        var sample = samples.GetValueOrDefault((here.World, here.Territory))?.TooltipText ?? "在大水晶打开分线选择可读取各线人数。";
        lineEntry.Tooltip = $"{sample}\n点击打开地图人数。";
    }

    internal void Draw()
    {
        UiWidgets.SectionHeader("地图人数探测", "查看各分线实时人数或通过玩家搜索统计全图角色数", FontAwesomeIcon.Users);

        var zone = Services.CurrentZone;
        if (zone.World == 0)
        {
            UiWidgets.BeginCard("pop_offline", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, "登录后可查询当前所在地图的人数分布。");
            UiWidgets.EndCard();
            return;
        }

        var location = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}", zone.Instance);
        UiWidgets.BeginCard("pop_location", accentLeft: UiTheme.Gold);
        ImGui.TextColored(UiTheme.TextMuted, "当前所在区域");
        ImGui.TextColored(UiTheme.TextPrimary, location);
        UiWidgets.EndCard();
        ImGui.Spacing();

        if (zone.Instance != 0)
        {
            UiWidgets.BeginCard("pop_instances", accentLeft: UiTheme.Aether);
            if (samples.TryGetValue((zone.World, zone.Territory), out var sample))
            {
                ImGui.TextColored(UiTheme.TextPrimary, "大水晶分线人数采样");
                ImGui.SameLine();
                UiWidgets.Badge($"采样于 {sample.CapturedAt:HH:mm:ss}", UiTheme.Aether, UiTheme.AetherSoft, FontAwesomeIcon.Clock);
                ImGui.Spacing();

                uint maxCount = 1;
                foreach (var c in sample.Counts)
                    if (c <= 10000 && c > maxCount) maxCount = c;

                var availW = UiWidgets.AvailWidth;
                for (var i = 0; i < sample.Counts.Length; i++)
                {
                    var lineNum = (uint)(i + 1);
                    var isHere = lineNum == zone.Instance;
                    var val = sample.Counts[i];
                    var known = val <= 10000;

                    var rowPos = ImGui.GetCursorScreenPos();
                    var draw = ImGui.GetWindowDrawList();
                    var lineLabel = isHere ? $"{lineNum} 线（当前）" : $"{lineNum} 线";
                    var valLabel = known ? $"{val} 人" : "未知";
                    var valSize = ImGui.CalcTextSize(valLabel);

                    draw.AddText(rowPos, UiTheme.U32(isHere ? UiTheme.GoldBright : UiTheme.TextSecondary), lineLabel);
                    draw.AddText(new Vector2(rowPos.X + availW - valSize.X, rowPos.Y), UiTheme.U32(known ? UiTheme.TextPrimary : UiTheme.TextMuted), valLabel);
                    ImGui.SetCursorScreenPos(new Vector2(rowPos.X, rowPos.Y + ImGui.GetFontSize() + UiTheme.Px(4f)));
                    ImGui.Dummy(Vector2.Zero);

                    var frac = known ? Math.Clamp((float)val / maxCount, 0.02f, 1f) : 0f;
                    var startCol = isHere ? UiTheme.Gold : UiTheme.Aether;
                    var endCol = isHere ? UiTheme.GoldBright : UiTheme.AetherBright;
                    UiWidgets.ProgressBar(frac, availW, UiTheme.Px(6f), startCol, endCol);

                    if (i < sample.Counts.Length - 1) ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
                }
            }
            else
            {
                ImGui.TextColored(UiTheme.TextPrimary, "分线人数尚未采样");
                ImGui.TextColored(UiTheme.TextMuted, "在以太之光打开「移动至其他副本」菜单即可自动记录各分线人数。");
            }
            UiWidgets.EndCard();
            ImGui.Spacing();
        }

        UiWidgets.BeginCard("pop_scanner", accentLeft: Running ? UiTheme.Aether : UiTheme.BorderSubtle);
        ImGui.TextColored(UiTheme.TextPrimary, "全图玩家搜索统计");
        ImGui.TextColored(UiTheme.TextMuted, "自动按等级、职业与大国防联军分批检索并去重统计当前地图人数");
        ImGui.Spacing();

        var (fg, bg) = state switch
        {
            SearchState.Running => (UiTheme.Aether, UiTheme.AetherSoft),
            SearchState.Complete => (UiTheme.Success, UiTheme.SuccessSoft),
            SearchState.Partial => (UiTheme.Warning, UiTheme.WarningSoft),
            SearchState.Failed => (UiTheme.Danger, UiTheme.DangerSoft),
            _ => (UiTheme.TextSecondary, UiTheme.BgInput),
        };
        if (state != SearchState.Idle && searchZone == zone && players.Count > 0)
        {
            var lowerBound = incomplete || state is SearchState.Partial or SearchState.Failed;
            var foundLabel = lowerBound ? $"至少 {players.Count} 人" : $"{players.Count} 人";
            UiWidgets.Badge($"已检索：{foundLabel}", fg, bg, FontAwesomeIcon.UserCheck);
            if (Running)
            {
                ImGui.SameLine();
                UiWidgets.Badge($"剩余队列 {remaining.Count} 组", UiTheme.GoldBright, UiTheme.GoldSoft, FontAwesomeIcon.Sync);
            }
            ImGui.Spacing();
        }

        if (status.Length > 0)
        {
            ImGui.TextColored(fg, status);
            ImGui.Spacing();
        }

        if (UiWidgets.ActionButton(
                "##pop_start",
                Running ? "查询进行中…" : "查询地图人数",
                FontAwesomeIcon.Search,
                ButtonVariant.Primary,
                disabled: Running))
        {
            Start();
        }
        if (Running)
        {
            ImGui.SameLine();
            if (UiWidgets.ActionButton("##pop_stop", "停止查询", FontAwesomeIcon.Stop, ButtonVariant.Danger))
                Stop("查询已停止。");
        }
        UiWidgets.EndCard();
    }

    internal void Start()
    {
        if (Running) return;
        searchZone = Services.CurrentZone;
        if (searchZone.World == 0) return;
        players.Clear();
        incomplete = false;
        var territory = Services.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(searchZone.Territory);
        // The query accepts a PlayerSearchSubLocation.PlaceName, while each result carries a TerritoryType ID.
        searchRegion = (ushort)(territory?.PlaceNameZone.RowId ?? 0);
        var proxy = InfoProxySearch.Instance();
        if (territory?.PCSearch != true || searchRegion == 0 || proxy == null || proxy->VirtualTable == null) { Stop("当前地图无法使用玩家搜索。", SearchState.Failed); return; }
        if (!ObserveSearch(proxy)) { Stop("当前版本无法读取玩家搜索结果。", SearchState.Failed); return; }
        remaining.Clear();
        players.Add((Services.Player.CharacterName, (ushort)Services.Player.HomeWorld.RowId));
        remaining.Enqueue(new(1, levelCap, jobs));
        waiting = false;
        state = SearchState.Running;
        started = next = DateTime.UtcNow;
        status = outstandingSearches == 0 ? "正在查询地图人数…" : "正在等待上一项玩家搜索结束…";
    }

    private bool ObserveSearch(InfoProxySearch* proxy)
    {
        if (searchRequest != null) return true;
        if (proxy == null || proxy->VirtualTable == null) return false;
        try
        {
            searchRequest = Services.Interop.HookFromAddress<InfoProxySearch.Delegates.RequestData>((nint)proxy->VirtualTable->RequestData, OnSearchRequest);
            searchEnd = Services.Interop.HookFromAddress<InfoProxySearch.Delegates.EndRequest>((nint)proxy->VirtualTable->EndRequest, OnSearchEnd);
            searchEnd.Enable();
            searchRequest.Enable();
            return true;
        }
        catch (Exception ex)
        {
            searchRequest?.Dispose(); searchRequest = null;
            searchEnd?.Dispose(); searchEnd = null;
            Services.Log.Warning(ex, "Player search callbacks unavailable");
            return false;
        }
    }

    private bool OnSearchRequest(InfoProxySearch* p)
    {
        if (p != InfoProxySearch.Instance()) return searchRequest!.Original(p);
        var ours = submitting;
        submitting = false;
        // RequestData starts a search. Native pagination sends its follow-up requests separately.
        outstandingSearches++;
        bool accepted = false;
        try
        {
            accepted = searchRequest!.Original(p);
            if (accepted)
            {
                currentRequest = p->CurrentRequestId;
                if (expiredRequest == currentRequest) expiredRequest = null;
                responseDeadline = DateTime.UtcNow + SearchTimeout;
                if (!ours && Running) Stop("游戏中发起了另一项玩家搜索，本次人数查询已停止。");
            }
            return accepted;
        }
        finally
        {
            if (!accepted) outstandingSearches--;
        }
    }

    private void SendNext()
    {
        if (!remaining.TryDequeue(out range))
        {
            var label = incomplete ? "至少 " : "";
            Stop($"{catalog.ZoneName(searchZone.Territory)} · 搜索到 {label}{players.Count} 人（{started.ToLocalTime():HH:mm:ss} 至 {DateTime.Now:HH:mm:ss}）{(incomplete ? "，部分分组的结果可能不完整。" : "。")}",
                incomplete ? SearchState.Partial : SearchState.Complete);
            Services.Print(status);
            return;
        }
        var p = InfoProxySearch.Instance();
        if (p == null) { Stop("玩家搜索暂不可用。", SearchState.Failed); return; }
        // Only the outgoing native search needs these filters. Restore the player's own search settings immediately.
        var locations = p->LocationIDs.ToArray();
        var original = (p->LocationCount, p->JobMask, p->LevelMin, p->LevelMax,
            p->GrandCompanyMask, p->LanguageMask, p->OnlineStatusMask, p->NameString);
        try
        {
            p->LocationIDs.Clear();
            p->LocationCount = 1; p->LocationIDs[0] = searchRegion; p->JobMask = range.Jobs;
            p->LevelMin = range.Min; p->LevelMax = range.Max;
            // The native mask uses one bit per company ID, including bit zero for unaffiliated characters.
            p->GrandCompanyMask = range.Company is { } company ? CompanyBit(company) : byte.MaxValue;
            p->LanguageMask = byte.MaxValue; p->OnlineStatusMask = 0; p->NameString = "";
            submitting = waiting = true;
            if (!p->RequestData())
            {
                if (range.Company.HasValue) { incomplete = true; ScheduleNext(); }
                else Stop("游戏暂未接受查询，请稍后重试。", SearchState.Failed);
            }
        }
        finally
        {
            submitting = false;
            locations.AsSpan().CopyTo(p->LocationIDs);
            (p->LocationCount, p->JobMask, p->LevelMin, p->LevelMax,
                p->GrandCompanyMask, p->LanguageMask, p->OnlineStatusMask, p->NameString) = original;
        }
    }

    private void OnSearchEnd(InfoProxySearch* p)
    {
        try
        {
            if (p != InfoProxySearch.Instance() || outstandingSearches == 0) return;
            if (expiredRequest == p->CurrentRequestId) { expiredRequest = null; return; }
            outstandingSearches--;
            if (outstandingSearches == 0 && Running && waiting && Services.CurrentZone == searchZone) ReadSearchResults(p);
        }
        finally { searchEnd!.Original(p); }
    }

    private void ReadSearchResults(InfoProxySearch* p)
    {
        var n = Math.Min(p->GetEntryCount(), 200u);
        byte observedCompanies = 0;
        for (uint i = 0; i < n; i++)
        {
            var entry = p->GetEntry(i);
            if (entry == null || entry->Location != searchZone.Territory || entry->NameString.Length == 0 ||
                (entry->CurrentWorld != 0 && entry->CurrentWorld != searchZone.World)) continue;
            if (range.Company is { } company && entry->GrandCompany != company) incomplete = true;
            observedCompanies |= CompanyBit(entry->GrandCompany);
            players.Add((entry->NameString, entry->HomeWorld));
        }
        if (range.SeenInParent && observedCompanies == 0) incomplete = true;
        if (n == 200)
        {
            if (range.Min < range.Max)
            {
                var mid = range.Max == levelCap ? (ushort)(levelCap - 1) : (ushort)((range.Min + range.Max) / 2);
                remaining.Enqueue(range with { Max = mid });
                remaining.Enqueue(range with { Min = (ushort)(mid + 1) });
            }
            else if (BitOperations.PopCount(range.Jobs) > 1)
            {
                var half = range.Jobs;
                for (var i = BitOperations.PopCount(half) / 2; i > 0; i--) half &= half - 1;
                remaining.Enqueue(range with { Jobs = half });
                remaining.Enqueue(range with { Jobs = range.Jobs ^ half });
            }
            else if (range.Company == null)
            {
                foreach (var company in Enum.GetValues<SearchCompany>())
                    remaining.Enqueue(range with { Company = company, SeenInParent = (observedCompanies & CompanyBit(company)) != 0 });
            }
            else incomplete = true;
        }
        ScheduleNext();
    }

    private void ScheduleNext()
    {
        waiting = false;
        next = remaining.Count == 0 ? DateTime.UtcNow : DateTime.UtcNow.AddSeconds(2);
        status = $"正在查询，已找到 {players.Count} 人，剩余 {remaining.Count} 组。";
    }

    private void Stop(string text, SearchState result = SearchState.Partial)
    {
        state = result;
        waiting = false;
        remaining.Clear();
        status = text;
    }

    public void Dispose()
    {
        state = SearchState.Idle;
        waiting = false;
        searchRequest?.Dispose();
        searchEnd?.Dispose();
        instances?.Dispose();
        lineEntry.Remove();
    }
}
