using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace RankSHelper;

internal static unsafe class WorldTravelText
{
    private static uint? CurrentPosition()
    {
        var travel = AgentWorldTravel.Instance();
        if (travel == null || !travel->IsInQueue || CounterMonitor.Loading) return null;
        var position = travel->QueuePosition;
        return WorldTravelQueue.Waiting(Services.CurrentZone.World, travel->DestinationWorldId,
            travel->IsInQueue, travel->IsReady, position) ? position : null;
    }

    internal static void OnTrackerUpdate(AddonEvent type, AddonArgs args)
    {
        if (args.PreventOriginalRequested || CurrentPosition() is not { } position) return;
        var stage = AtkStage.Instance();
        if (stage == null) return;
        var entries = stage->GetStringArrayData(StringArrayType.ToDoList);
        const int end = WorldTravelQueue.MessageStart + WorldTravelQueue.MessageCount;
        if (entries == null || entries->StringArray == null || entries->Size < end) return;
        var messages = new string?[WorldTravelQueue.MessageCount];
        for (var i = 0; i < messages.Length; i++)
        {
            var item = entries->StringArray[WorldTravelQueue.MessageStart + i];
            if (item.Value != null) messages[i] = item.ToString();
        }
        if (WorldTravelQueue.TrackerEdit(messages, position) is not { } edit) return;
        entries->SetValue(WorldTravelQueue.MessageStart + edit.Index, edit.Text,
            readBeforeWrite: false, managed: true, suppressUpdates: true);
    }

    internal static void OnDraw(AddonEvent type, AddonArgs args)
    {
        if (args.PreventOriginalRequested) return;
        var addon = args.GetAddonPointer<AtkUnitBase>();
        if (addon == null || !addon->IsReady || !addon->IsVisible || CurrentPosition() is not { } position) return;
        var node = addon->GetTextNodeById(WorldTravelQueue.PositionNode);
        if (node != null && WorldTravelQueue.Replacement(node->NodeText.ToString(), position) is { } text)
            node->SetText(text);
    }
}
