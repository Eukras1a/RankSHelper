using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;
using SearchCompany = FFXIVClientStructs.FFXIV.Client.UI.Agent.GrandCompany;

namespace RankSHelper;

internal sealed unsafe partial class MapPopulation
{
    private enum SearchState { Idle, Running, Complete, Partial, Failed }
    private readonly record struct Range(ushort Min, ushort Max, ulong Jobs, SearchCompany? Company = null, bool SeenInParent = false);
    private static byte CompanyBit(SearchCompany company) => (byte)(1 << (int)company);
    private static readonly TimeSpan SearchTimeout = TimeSpan.FromSeconds(15);
    private Hook<InfoProxySearch.Delegates.RequestData>? searchRequest;
    private Hook<InfoProxySearch.Delegates.EndRequest>? searchEnd;
    private readonly Queue<Range> remaining = [];
    private readonly HashSet<(string Name, ushort Home)> players = [];
    private readonly ushort levelCap;
    private readonly ulong jobs;
    private Zone searchZone;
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

    private void OnSearchZoneChanged(Zone zone, bool login)
    {
        if (!Running)
        {
            state = SearchState.Idle;
            status = "";
        }
        else if (zone != searchZone) Stop("地图已切换，查询已停止。");
        if (zone.World == 0) { outstandingSearches = 0; expiredRequest = null; }
        else if (login) ObserveSearch(InfoProxySearch.Instance());
    }

    private void UpdateSearch()
    {
        var now = DateTime.UtcNow;
        if (outstandingSearches > 0 && now >= responseDeadline)
        {
            expiredRequest = currentRequest;
            outstandingSearches = 0;
            if (waiting) Stop("游戏未返回完整结果，可重新查询。");
        }
        if (Running && !waiting && outstandingSearches == 0 && now >= next) SendNext();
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
}
