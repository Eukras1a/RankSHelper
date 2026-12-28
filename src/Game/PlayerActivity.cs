using Dalamud.Game.ClientState.Conditions;

namespace RankSHelper;

internal static class PlayerActivity
{
    internal static bool Loading => Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51];

    internal static bool CanAct => Services.Objects.LocalPlayer is { IsTargetable: true } && !Loading &&
        !Services.Condition[ConditionFlag.TradeOpen] && !Services.Condition[ConditionFlag.LoggingOut] &&
        !Services.Condition[ConditionFlag.Casting] && !Services.Condition[ConditionFlag.InCombat] &&
        !Services.Condition[ConditionFlag.Unconscious] && !Services.Condition[ConditionFlag.OccupiedInQuestEvent] &&
        !Services.Condition[ConditionFlag.OccupiedInCutSceneEvent];
}
