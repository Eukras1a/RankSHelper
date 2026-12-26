namespace RankSHelper;

internal sealed class CounterMessages(HuntCatalog catalog, Configuration config, Action<string> copy)
{
    private readonly CounterClipboard clipboard = new();

    internal void Brief(CounterNotice notice)
    {
        var zone = notice.Zone;
        Services.PrintOutcome(CounterDetail.Brief(notice, catalog.WorldName(zone.World),
            catalog.ZoneName(zone.Territory), catalog.ForTerritory(zone.Territory)?.Name), notice.Outcome == "spawned");
    }

    internal void Detail(CounterRound row, string character)
    {
        if (row.Ended == null || row.Outcome is not ("spawned" or "failed")) return;
        var territory = row.Zone.Territory;
        var detail = CounterDetail.Format(row, catalog.WorldName(row.Zone.World), catalog.ZoneName(territory),
            catalog.ForTerritory(territory)?.Name, HuntRules.IsKillTerritory(territory) ? catalog.NpcName : catalog.ItemName);
        var bodyColor = row.Outcome == "failed" ? config.FailedMessageColor : config.SpawnedMessageColor;
        var message = Services.ChatPrefix();
        foreach (var (tone, text) in detail.Parts)
        {
            if (tone == CounterDetail.Tone.Normal) message.AddText(text);
            else message.AddUiForeground(text, tone == CounterDetail.Tone.Body ? bodyColor : config.HighlightColor);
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
        Services.Chat.Print(message.Build());
    }
}
