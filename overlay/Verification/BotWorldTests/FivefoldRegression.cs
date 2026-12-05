using System.Text.Json;
using System.Security.Cryptography;

internal static class FivefoldRegression
{
    internal static async Task Fixture(string root, string folder, bool preview = false)
    {
        folder = Path.GetFullPath(folder);
        if (!folder.StartsWith("I:\\BnsmModernWork\\Verification\\", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Isolated fixture required");
        Directory.CreateDirectory(folder);
        await using var runtime = new LocalRuntime(root, Path.Combine(folder, "saves"), 0, 0, 0, false);
        if (runtime.Store.All().Count == 0) { CompetitiveRegression.Prepare(runtime); runtime.Store.Save(); }
        File.WriteAllText(Path.Combine(folder, "endpoints.json"), JsonSerializer.Serialize(new { directoryPort = runtime.DirectoryPort }));
        await Task.Delay(preview ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(30));
    }

    internal static async Task Run(string root)
    {
        string folder = Path.Combine("I:/BnsmModernWork/Verification", "fivefold-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        int checks = 0;
        void Check(bool condition, string detail)
        { if (!condition) throw new InvalidDataException(detail); checks++; Console.WriteLine("PASS " + detail); }
        string account;
        await using (var server = new LocalRuntime(root, Path.Combine(folder, "saves"), 0, 0, 0, false))
        {
            CompetitiveRegression.Prepare(server);
            var player = server.Store.All().Single(); account = player.Account;
            using var peer = new Peer(root); await peer.Login(server, account);
            var defs = await peer.Request<GsGetDebugPromotionInfoOk>(GameServerCommand.GS_GET_DEBUG_PROMOTION_DATA_REQUEST, new GsGetDebugPromotionInfoRequest());
            Check(defs.promotionDataList.Any(e => e.Id == LocalFivefoldTrials.EventId) && defs.promotionDataList.Any(e => e.Id == LocalFestivalInfo.EventId), "Trials and festival have independent native activity entries");
            Check(LocalRuntime.SerializeReplyParts(defs).All(bytes => bytes.Length + WireCodec.HeaderSize <= WireCodec.MaxPacketSize), "Activity definitions respect native frame size");
            var trial = LocalFivefoldTrials.All[0];
            player.StoryClears.Add((uint)trial.Stage); player.StoryStars[(uint)trial.Stage] = 3;
            ProgressionRules.SetPlayerLevel(server.Catalog, player, 19);
            var locked = await peer.Request<FailPacket>(GameServerCommand.GS_NORMAL_BATTLE_START_REQUEST, new GsNormalBattleStartRequest { stageid = (uint)trial.Stage, deckid = 1 }, success: false);
            Check(locked.errorCode == (uint)ServerErrorCode.ERROR_INVALID_USER_LEVEL && player.ActiveBattleStamp == 0, "Level gate rejects admission without state changes");
            ProgressionRules.SetPlayerLevel(server.Catalog, player, 99);
            uint stamina = player.Stamina, clearStage = player.ClearStage;
            var daily = JsonSerializer.Serialize(player.Activities.Daily);
            int initialItem = player.Inventory.GetValueOrDefault((uint)LocalFivefoldTrials.FirstItem);
            uint initialGold = player.Gold, initialTokens = player.Activities.Festival.Tokens;
            const GameServerCommand Start = GameServerCommand.GS_NORMAL_BATTLE_START_REQUEST, End = GameServerCommand.GS_NORMAL_BATTLE_END_CONFIRM_REQUEST;
            async Task<LocalStoryBattleStartOk> Enter(int stage) => await peer.Request<LocalStoryBattleStartOk>(Start, new GsNormalBattleStartRequest { stageid = (uint)stage, deckid = 1 });
            GsNormalBattleEndConfirmRequest Result(int stage, ulong stamp, bool won) => new() {
                stageId = (uint)stage, timeStamp = stamp, startCardCount = 5, enemyAliveCount = (uint)(stamp % 1000) * (uint)stage,
                endType = won ? NormalBattleEndType.NORMAL_BATTLE_SUCCESS : NormalBattleEndType.NORMAL_BATTLE_FAIL,
                battleHistory = new() { gameMode = BscTable.GAME_MODE.MODE_NORMAL }, battleEndSyncData = new() { clearTime = 20 }
            };
            foreach (var entry in LocalFivefoldTrials.All)
            {
                var started = await Enter(entry.Stage);
                var cards = started.exhibitionEnemy.cardInfoList;
                Check(started.waveProbIdList.Count == 1 && started.exhibitionFinalEnemy == null && cards.Count == 5 &&
                    cards.All(card => server.Catalog.RequireCard(card.cardId).EvolveFirstAncestor == entry.Family &&
                    card.cardLevel == 99 && card.cardEnchant > 0 && card.cardEquipInfo.Count == 6 && card.cardSkillEnchant.Any(rank => rank > 0)), "Five fixed max-grown fighters for stage " + entry.Stage);
                Check(started.stamina == stamina && player.Competitive.ActiveMode == 0, "Admission is free and does not enter PvP for stage " + entry.Stage);
                var wrong = await peer.Request<FailPacket>(End, Result(entry.Stage == trial.Stage ? 8701 : trial.Stage, started.timeStamp, true), success: false);
                Check(wrong.errorCode != 0 && player.ActiveBattleStamp == started.timeStamp, "Another arena cannot settle the active trial");
                await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST,
                    new LocalRankCombatRequest { operation = LocalStoryChapter.RetreatOperation, storyBattleStage = (uint)entry.Stage, stamp = started.timeStamp });
                Check(!player.Activities.Fivefold.Wins.Contains(entry.Stage) && !player.Activities.PermanentClaims.Contains(LocalFivefoldTrials.FirstClaim(entry.Stage)), "Retreat grants no reward or progress");
                var hard = await Enter(entry.HardStage);
                var nativeFinal = hard.exhibitionFinalEnemy.cardInfoList;
                Check(hard.waveProbIdList.Count == 2 && LocalRuntime.SerializeReplyParts(hard).Single().Length + WireCodec.HeaderSize <= WireCodec.MaxPacketSize &&
                    hard.exhibitionEnemy.cardInfoList.Select(card => card.cardId).SequenceEqual(cards.Select(card => card.cardId)) &&
                    nativeFinal.Select(card => server.Catalog.RequireCard(card.cardId).EvolveFirstAncestor).SequenceEqual(entry.FinalFamilies) &&
                    nativeFinal.All(card => card.cardLevel == 99 && card.cardEquipInfo.Count == 6), "Hard mode carries two legal ordered native lineups within one frame");
                await peer.Request<GsNormalBattleEndConfirmOk>(End, Result(entry.HardStage, hard.timeStamp, false));
                Check(!player.Activities.Fivefold.Wins.Contains(entry.Stage) && !player.StoryStars.ContainsKey((uint)entry.HardStage),
                    "Losing hard mode does not consume the shared rewards or record a victory");
                int firstWinStage = entry == trial ? entry.HardStage : entry.Stage;
                started = await Enter(firstWinStage);
                if (entry == trial)
                {
                    uint gold = player.Gold; player.Gold = uint.MaxValue;
                    var full = await peer.Request<FailPacket>(End, Result(firstWinStage, started.timeStamp, true), success: false);
                    Check(full.errorCode == (uint)ServerErrorCode.ERROR_OVER_MAX_COUNT && player.ActiveBattleStamp == started.timeStamp && !player.Activities.Fivefold.Wins.Contains(entry.Stage), "Full inventory preserves the attempt and all reward receipts");
                    player.Gold = gold;
                }
                var result = Result(firstWinStage, started.timeStamp, true);
                var won = await peer.Request<GsNormalBattleEndConfirmOk>(End, result);
                Check(won.earnedCoinInfo.gold == LocalFivefoldTrials.FirstGold && won.earnedItemList.Single().itemID == LocalFivefoldTrials.FirstItem &&
                    player.Activities.Fivefold.Wins.Contains(entry.Stage), "First victory grants visible reward and weekly progress");
                uint goldAfter = player.Gold, tokensAfter = player.Activities.Festival.Tokens;
                await peer.Request<GsNormalBattleEndConfirmOk>(End, result, retry: true);
                Check(player.Gold == goldAfter && player.Activities.Festival.Tokens == tokensAfter, "Settlement retries cannot duplicate trial rewards");
                int otherMode = firstWinStage == entry.Stage ? entry.HardStage : entry.Stage;
                started = await Enter(otherMode);
                var repeat = await peer.Request<GsNormalBattleEndConfirmOk>(End, Result(otherMode, started.timeStamp, true));
                Check(repeat.earnedCoinInfo.gold == 0 && repeat.earnedItemList.Count == 0 && player.Activities.Festival.Tokens == tokensAfter &&
                    player.StoryStars.GetValueOrDefault((uint)entry.HardStage) == 3, "Normal and hard share rewards but retain independent clear records");
            }
            Check(player.Activities.Festival.Tokens == initialTokens + 60 && player.Activities.Fivefold.CompletionClaimed, "Four weekly wins grant 40 tokens plus the 20-token completion bonus once");
            Check(player.Gold == initialGold + 4 * LocalFivefoldTrials.FirstGold && player.Inventory.GetValueOrDefault((uint)LocalFivefoldTrials.FirstItem) == initialItem + 12, "Four first victories deliver the exact item and gold totals");
            Check(player.Stamina == stamina && player.ClearStage == clearStage && JsonSerializer.Serialize(player.Activities.Daily) == daily, "Trials preserve stamina, main progression and ordinary adventure tasks");
            Check(server.Router.Bots.All().All(bot => bot.Uid != LocalQingMoIdentity.Uid), "Exhibition rosters never become competitive residents");
            var state = player.Activities.Fivefold;
            ulong week = state.Week;
            ProtocolRouter.RefreshActivityDay(player.Activities, ProtocolRouter.Now - 7 * 86400);
            Check(state.Week == week && state.Wins.Count == 4 && state.CompletionClaimed, "Clock rollback cannot reset trial rewards");
            ProtocolRouter.RefreshActivityDay(player.Activities, ProtocolRouter.Now + 7 * 86400);
            Check(state.Week > week && state.Wins.Count == 0 && !state.CompletionClaimed && player.Activities.PermanentClaims.Contains(LocalFivefoldTrials.FirstClaim(trial.Stage)), "Weekly rollover preserves permanent first-clear receipts");
            var startedNext = await Enter(trial.Stage);
            var nextReward = await peer.Request<GsNormalBattleEndConfirmOk>(End, Result(trial.Stage, startedNext.timeStamp, true));
            Check(nextReward.earnedCoinInfo.gold == 0 && nextReward.earnedItemList.Count == 0 && player.Activities.Festival.Tokens == initialTokens + 70, "New week grants only the renewable weekly reward");
            server.Store.Save();
        }
        await using (var server = new LocalRuntime(root, Path.Combine(folder, "saves"), 0, 0, 0, false))
        {
            using var peer = new Peer(root); await peer.Login(server, account);
            var info = await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST, new LocalRankCombatRequest { operation = LocalStoryChapter.ProgressOperation });
            Check(info.fivefold.firstClaimed.Count == 4 && info.fivefold.weeklyCleared.SequenceEqual(new[] { LocalStoryChapter.QingMoChallenge }) && info.storyStages.Single(row => row.stage == LocalStoryChapter.QingMoChallenge).stars == 3, "Restart retains rewards, the old five-thieves stage and current progress");
        }
        using var binary = File.OpenRead(typeof(LocalRuntime).Assembly.Location);
        string proof = typeof(LocalRuntime).Assembly.GetName().Name == "Bnsm.EmbeddedServer" ? "fivefold-embedded-latest.json" : "fivefold-protocol-latest.json";
        File.WriteAllText("I:/BnsmModernWork/Verification/" + proof, JsonSerializer.Serialize(new { passed = true, checks, folder, productionSaveUsed = false,
            serverCoreSha256 = Convert.ToHexString(SHA256.HashData(binary)).ToLowerInvariant() }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("FIVEFOLD_REGRESSION_PASSED " + checks);
    }
}
