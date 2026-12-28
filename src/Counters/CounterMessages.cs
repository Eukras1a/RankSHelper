namespace RankSHelper;

internal sealed class CounterMessages(HuntCatalog catalog, Configuration config, Action<string> copy)
{
    private readonly CounterClipboard clipboard = new();

    internal void MinionCall(MinionCallNotice call)
    {
        if ((config.BriefFilter & BriefKind.MinionCall) == 0) return;
        Services.PrintNotice(config, call.Format(catalog.WorldName(call.Zone.World), catalog.ZoneName(call.Zone.Territory)));
    }

    internal void Brief(CounterNotice notice)
    {
        if ((config.BriefFilter & notice.Kind) == 0) return;
        var zone = notice.Zone;
        var color = notice.Outcome switch
        {
            "spawned" => config.SpawnedBriefColor,
            "failed" => config.FailedBriefColor,
            _ => (ushort)17, // 提前操作提醒保留原色。
        };
        Services.PrintOutcome(config, CounterDetail.Brief(notice, catalog.WorldName(zone.World),
            catalog.ZoneName(zone.Territory), catalog.ForTerritory(zone.Territory)?.Name), color);
    }

    internal void Detail(CounterRound row, string character, KeyValuePair<uint, long>[] localDiscards)
    {
        if (row.Ended == null || row.Outcome is not ("spawned" or "failed")) return;
        var territory = row.Zone.Territory;
        var detail = CounterDetail.Format(row, catalog.WorldName(row.Zone.World), catalog.ZoneName(territory),
            catalog.ForTerritory(territory)?.Name, HuntRules.IsKillTerritory(territory) ? catalog.NpcName : catalog.ItemName,
            character, localDiscards);
        var bodyColor = row.Outcome == "failed" ? config.FailedMessageColor : config.SpawnedMessageColor;
        var message = Services.ChatPrefix();
        foreach (var (tone, text) in detail.Parts)
        {
            var color = tone switch
            {
                CounterDetail.Tone.Body => bodyColor,
                CounterDetail.Tone.Highlight => config.HighlightColor,
                _ => config.DetailTextColor,
            };
            if (color == 0) message.AddText(text);
            else message.AddUiForeground(text, color);
        }

        if (config.AutoCopyDetails)
        {
            try
            {
                if (clipboard.TryCopy(row, character, () => detail.Text, copy))
                    message.AddText("\n" + CounterDetail.Copied);
            }
            catch (Exception ex)
            {
                Services.Log.Warning(ex, "自动复制结算详情失败");
                message.AddText("\n" + CounterDetail.CopyFailed);
            }
        }
        Services.PrintNotice(config, message.Build());
    }
}
