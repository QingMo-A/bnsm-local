internal static class BountyRegression
{
    internal static async Task Run(string root)
    {
        string saves = Path.Combine(Path.GetTempPath(), "bnsm-bounty-" + Guid.NewGuid().ToString("N"));
        await using var runtime = new LocalRuntime(root, saves, 0, 0, 0, false);
        var player = runtime.Store.GetOrCreate("bounty-fixture");
        player.Level = 99;
        player.Exp = ProgressionRules.PlayerFloor(runtime.Catalog, 99);
        player.Stamina = 9999;
        player.StaminaStamp = ProtocolRouter.Now;
        player.Gold = 10_000_000;
        player.CardIds.Add(LocalStoryChapter.MaknaeCardId);
        using var peer = new Peer(root);
        await peer.Login(runtime, player.Account);

        int checks = 0;
        void Check(bool pass, string message)
        {
            if (!pass) throw new InvalidDataException(message);
            Console.WriteLine("PASS " + message);
            checks++;
        }

        const GameServerCommand Start = GameServerCommand.GS_NORMAL_BATTLE_START_REQUEST;
        const GameServerCommand End = GameServerCommand.GS_NORMAL_BATTLE_END_CONFIRM_REQUEST;
        const GameServerCommand Board = GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST;
        uint hero = LocalStoryChapter.WeaponOwnerId, fragment = LocalStoryChapter.ExtremeFragmentId;
        LocalRankCombatRequest Bounty(uint action = 0, uint family = 0, uint material = 0) => new()
        {
            operation = LocalStoryChapter.BountyOperation, bountyAction = action,
            bountyFamily = family, bountyMaterial = material, stamp = player.Activities.Week
        };
        GsNormalBattleStartRequest Admission(int id, bool borrow = false) => new()
        {
            stageid = (uint)id, deckid = borrow ? LocalStoryChapter.LoanDeck : 1
        };
        GsNormalBattleEndConfirmRequest Result(int id, ulong stamp, bool won) => new()
        {
            stageId = (uint)id, timeStamp = stamp,
            endType = won ? NormalBattleEndType.NORMAL_BATTLE_SUCCESS : NormalBattleEndType.NORMAL_BATTLE_FAIL,
            enemyAliveCount = (uint)(stamp % 1000) * (uint)id, startCardCount = 5,
            battleHistory = new() { gameMode = BscTable.GAME_MODE.MODE_NORMAL },
            battleEndSyncData = new() { clearTime = 20 }
        };
        async Task<GsNormalBattleEndConfirmOk> Win(int id, bool borrow = false)
        {
            var battle = await peer.Request<LocalStoryBattleStartOk>(Start, Admission(id, borrow));
            var stage = LocalStoryChapter.Find(id);
            if (borrow)
                Check(battle.storyLoanCards.SequenceEqual(stage.TrialLoanCards.Select(card => (uint)card)) &&
                    battle.storyEnemyLevelDelta == 0, "Loan roster is resolved by the stage and server");
            if (stage.Encounters.Length != battle.waveProbIdList.Count)
                throw new InvalidDataException("Missing authored waves in " + id);
            return await peer.Request<GsNormalBattleEndConfirmOk>(End, Result(id, battle.timeStamp, true));
        }

        var initial = (await peer.Request<LocalRankCombatReply>(Board, Bounty())).bounty;
        Check(initial.families.Contains(LocalStoryChapter.MaknaeCardId) && !initial.families.Contains((int)hero),
            "Only already owned SS families are offered");
        await peer.Request<FailPacket>(Board, Bounty(1, hero), success: false);
        await peer.Request<FailPacket>(Start, Admission(8682), success: false);
        await peer.Request<FailPacket>(Start, Admission(8684), success: false);
        await peer.Request<FailPacket>(Start, Admission(8671, true), success: false);
        for (int id = 8671; id <= 8682; id++)
        {
            var result = await Win(id);
            Check(result.earnedCardList.Any(card => card.cardID == hero) == (id == 8682), "Extreme recruitment checkpoint " + id);
            if (id == 8674)
            {
                var combine = new GsCombinePieceRequest();
                combine.itemIdList.Add(fragment);
                await peer.Request<FailPacket>(GameServerCommand.GS_COMBINE_PIECE_REQUEST, combine, success: false);
                var sweep = await peer.Request<GsNormalBattleSkipOk>(GameServerCommand.GS_NORMAL_BATTLE_SKIP_REQUEST,
                    new GsNormalBattleSkipRequest { stageId = (uint)id, skipCount = 1 });
                Check(player.Inventory[fragment] == 7, "First manually cleared boss can immediately sweep for its own shard");
            }
        }
        Check(player.CardIds.Count(id => id == hero) == 1, "Exactly one Extreme hero was recruited");
        await Win(8684);
        var blank = (await Win(8683)).earnedItemList.Single(item => item.itemID == LocalStoryChapter.WeaponBlankId);
        Check((await Win(8602)).earnedItemList.All(item => item.itemID != LocalStoryChapter.WeaponBlankId),
            "Both forge paths share one blank and its materials");
        var equipment = await peer.Request<GsEquipmentCraftOk>(GameServerCommand.GS_EQUIPMENT_CRAFT_REQUEST,
            new GsEquipmentCraftRequest { baseEquipmentSeq = blank.itemSeq, targetEquipmentId = LocalStoryChapter.WeaponId });
        Check(equipment.result == CraftResult.CRAFT_RESULT_SUCCESS &&
              player.EquipmentItems.Any(item => item.ItemId == LocalStoryChapter.WeaponId),
            "The alternative forge path produces the native ultimate gauntlet from its granted recipe");
        player.Activities.PermanentClaims.Remove("bounty/extremeForge");
        player.StoryClears.Remove(8683);
        player.StoryStars.Remove(8683);
        Check((await Win(8683)).earnedItemList.All(item => item.itemID != LocalStoryChapter.WeaponBlankId),
            "The legacy forge stage counts as a prior claim even without a new ledger key");

        uint stamina = player.Stamina;
        int stock = player.Inventory[fragment];
        var deck = player.Deck.ToArray();
        var roster = player.CardIds.ToArray();
        var initialLoss = await peer.Request<LocalStoryBattleStartOk>(Start, Admission(8691, true));
        await peer.Request<GsNormalBattleEndConfirmOk>(End, Result(8691, initialLoss.timeStamp, false));
        Check((await peer.Request<LocalRankCombatReply>(Board, Bounty())).bounty.clearedTrials.Count == 0,
            "A loss cannot earn weekly trial credit");
        await Win(8691, true);
        await Win(8691, true);
        await peer.Request<FailPacket>(Board, Bounty(1, hero), success: false);
        await Win(8692);
        var claim = Bounty(1, hero);
        await peer.Request<LocalRankCombatReply>(Board, claim);
        await peer.Request<LocalRankCombatReply>(Board, claim, retry: true);
        await peer.Request<FailPacket>(Board, claim, success: false);
        Check(player.Inventory[fragment] == stock + 20, "Two distinct wins grant exactly 20 shards across retries");
        await Win(8693, true);
        await Win(8694);
        var opened = (await peer.Request<LocalRankCombatReply>(Board, Bounty(0, hero))).bounty;
        Check(opened.clearedTrials.Count == 4 && opened.boundFamily == hero &&
            opened.breakthroughCost == 100 && opened.materials.Count > 0, "Four trials show the locked family and real material choices");
        uint material = (uint)opened.materials[0].item;
        int materialStock = player.Inventory.GetValueOrDefault(material);
        await peer.Request<FailPacket>(Board, Bounty(2, LocalStoryChapter.MaknaeCardId, material), success: false);
        await peer.Request<FailPacket>(Board, Bounty(2, hero, uint.MaxValue), success: false);
        await peer.Request<LocalRankCombatReply>(Board, Bounty(2, hero, material));
        await peer.Request<LocalRankCombatReply>(Board, Bounty(3, hero));
        Check(player.Inventory[fragment] == stock + 100 && player.Inventory[material] == materialStock + 1 &&
            player.Stamina == stamina && player.Deck.SequenceEqual(deck) && player.CardIds.SequenceEqual(roster),
            "Both weekly tiers and the one-time grant deliver 100 shards and one ingredient without affecting borrowed decks or stamina");

        var reloaded = new PlayerStore(saves, runtime.Catalog).Find(player.Uid)!;
        Check(reloaded.Activities.Bounty.Clears.Count == 4 && reloaded.Activities.Bounty.ClaimedFour &&
            reloaded.Inventory[fragment] == stock + 100 && reloaded.ActiveBattleStamp == 0,
            "Claim and battle state survive reload");
        var expired = Bounty(1, hero);
        expired.stamp--;
        player.Activities.Week--;
        await peer.Request<FailPacket>(Board, expired, success: false);
        var fresh = (await peer.Request<LocalRankCombatReply>(Board, Bounty())).bounty;
        Check(fresh.clearedTrials.Count == 0 && fresh.boundFamily == 0 && !fresh.claimedFour && !fresh.canClaimStarter && fresh.starterClaimed,
            "Monday rollover clears weekly progress and retains the starter claim");
        Console.WriteLine("BOUNTY_REGRESSION_PASSED " + checks);
    }
}
