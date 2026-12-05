internal sealed class LocalFivefoldState
{
    public ulong Week { get; set; }
    public HashSet<int> Wins { get; set; } = [];
    public bool CompletionClaimed { get; set; }
}

internal sealed partial class ProtocolRouter
{
    private static LocalFivefoldInfo FivefoldInfo(LocalPlayer player)
    {
        var state = player.Activities.Fivefold;
        return new LocalFivefoldInfo {
            resetsAt = ((state.Week + 1) * 7 - 3) * 86400 - 8 * 3600,
            firstClaimed = LocalFivefoldTrials.All.Where(trial => player.Activities.PermanentClaims.Contains(
                LocalFivefoldTrials.FirstClaim(trial.Stage))).Select(trial => trial.Stage).ToList(),
            weeklyCleared = LocalFivefoldTrials.All.Where(trial => state.Wins.Contains(trial.Stage)).Select(trial => trial.Stage).ToList(),
            completionClaimed = state.CompletionClaimed, tokens = player.Activities.Festival.Tokens
        };
    }

    private static uint FivefoldTokenReward(LocalPlayer player, int stage)
    {
        stage = LocalFivefoldTrials.RewardStage(stage);
        var state = player.Activities.Fivefold;
        if (state.Wins.Contains(stage)) return 0;
        bool complete = !state.CompletionClaimed && LocalFivefoldTrials.All.All(trial =>
            trial.Stage == stage || state.Wins.Contains(trial.Stage));
        return (uint)(LocalFivefoldTrials.WeeklyTokens + (complete ? LocalFivefoldTrials.CompletionTokens : 0));
    }

    // Planning is read-only: capacity rejection must not consume a reward receipt.
    private bool PlanFivefoldReward(LocalPlayer player, int stage, ShopGrant grant)
    {
        if (!player.Activities.PermanentClaims.Contains(LocalFivefoldTrials.FirstClaim(stage)))
        {
            if (!catalog.ItemsById.ContainsKey(LocalFivefoldTrials.FirstItem)) return false;
            grant.Gold += LocalFivefoldTrials.FirstGold;
            grant.Items[(uint)LocalFivefoldTrials.FirstItem] = grant.Items.GetValueOrDefault((uint)LocalFivefoldTrials.FirstItem)
                + LocalFivefoldTrials.FirstItemCount;
        }
        uint tokens = FivefoldTokenReward(player, stage);
        return (ulong)player.Activities.Festival.Tokens + tokens <= uint.MaxValue &&
            (tokens == 0 || player.Activities.Festival.Revision < ulong.MaxValue);
    }

    private static void CommitFivefoldReward(LocalPlayer player, int stage)
    {
        uint tokens = FivefoldTokenReward(player, stage);
        player.Activities.PermanentClaims.Add(LocalFivefoldTrials.FirstClaim(stage));
        var state = player.Activities.Fivefold;
        state.Wins.Add(LocalFivefoldTrials.RewardStage(stage));
        if (LocalFivefoldTrials.All.All(trial => state.Wins.Contains(trial.Stage))) state.CompletionClaimed = true;
        if (tokens > 0)
        {
            player.Activities.Festival.Tokens += tokens;
            player.Activities.Festival.Revision++;
        }
    }
}
