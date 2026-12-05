using System.Text.Json;
using F = LocalFestivalInfo;

internal static class FestivalRegression
{
    internal static async Task Run(string root)
    {
        string saves = Path.Combine(root, "verification", "festival", Guid.NewGuid().ToString("N"));
        const string account = "festival-proof";
        string sealedRound = "";
        int recruited = 0;
        void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidDataException(detail);
            Console.WriteLine("PASS " + detail);
        }
        await using (var server = new LocalRuntime(root, saves, 0, 0, 0, false))
        {
            using var peer = new Peer(root);
            await peer.Login(server, account, device: DeviceOSType.DEVICE_IOS);
            var player = server.Store.All().Single();
            ProgressionRules.SetPlayerLevel(server.Catalog, player, 21);
            var summon = new GsCombinePieceRequest();
            summon.itemIdList.Add(LocalStoryChapter.ExtremeFragmentId);
            player.Inventory[LocalStoryChapter.ExtremeFragmentId] = 2;
            var locked = await peer.Request<FailPacket>(GameServerCommand.GS_COMBINE_PIECE_REQUEST, summon, success: false);
            Check(locked.errorCode == (uint)ServerErrorCode.ERROR_NOT_CLEARED_REQUIRE_STAGE &&
                locked.message == "BNSM/1\n" + LocalStoryChapter.ExtremeRecruitNotice &&
                player.Inventory[LocalStoryChapter.ExtremeFragmentId] == 2 && !player.CardIds.Contains((uint)LocalStoryChapter.WeaponOwnerId),
                "Extreme is story-locked and returns a plain recruitment notice without consuming fragments");
            player.StoryClears.Add(LocalStoryChapter.ExtremeFinalStage);
            player.Inventory[LocalStoryChapter.ExtremeFragmentId] = 1;
            var shortfall = await peer.Request<FailPacket>(GameServerCommand.GS_COMBINE_PIECE_REQUEST, summon, success: false);
            Check(shortfall.errorCode == (uint)ServerErrorCode.ERROR_NOT_ENOUGH_ITEM_COUNT &&
                player.Inventory[LocalStoryChapter.ExtremeFragmentId] == 1, "Extreme still requires both fragments");
            player.Inventory[LocalStoryChapter.ExtremeFragmentId] = 2;
            var combined = await peer.Request<GsCombinePieceOk>(GameServerCommand.GS_COMBINE_PIECE_REQUEST, summon);
            Check(combined.cardInfoList.Single().cardID == LocalStoryChapter.WeaponOwnerId &&
                combined.cardInfoList.Single().cardLevel == 1 && combined.itemInfoList.Single().itemCount == -2 &&
                !player.Inventory.ContainsKey(LocalStoryChapter.ExtremeFragmentId),
                "An already cleared story unlocks recruitment through fragments if Extreme is missing");
            var summonReceipt = peer.LastPayload;
            await peer.Request<GsCombinePieceOk>(GameServerCommand.GS_COMBINE_PIECE_REQUEST, summon, retry: true);
            Check(peer.LastPayload.SequenceEqual(summonReceipt) && player.CardIds.Count(id => id == LocalStoryChapter.WeaponOwnerId) == 1,
                "Summon retries preserve one Extreme");
            player.Inventory[LocalStoryChapter.ExtremeFragmentId] = 2;
            var duplicate = await peer.Request<FailPacket>(GameServerCommand.GS_COMBINE_PIECE_REQUEST, summon, success: false);
            Check(duplicate.errorCode == (uint)ServerErrorCode.ERROR_ALREADY_EXIST &&
                player.Inventory[LocalStoryChapter.ExtremeFragmentId] == 2, "Owned Extreme keeps later fragments");
            ProgressionRules.SetPlayerLevel(server.Catalog, player, 99);
            player.CashPoint = 3000;
            ProtocolRouter.RefreshActivityDay(player.Activities, ProtocolRouter.Now);
            player.Activities.Daily["MCT_CLEAR_PVE"] = 2;
            player.Activities.Weekly["MCT_CLEAR_RESOURCE_DUNGEON"] = 3;
            player.Activities.Festival.SinceRareRound = 7;
            var request = new LocalRankCombatRequest { operation = F.Operation };
            var info = (await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST, request)).festival;
            async Task<LocalRankCombatReply> Act(uint action, int choice = 0)
            {
                request = new LocalRankCombatRequest { operation = F.Operation, festivalAction = action, festivalChoice = choice,
                    festivalRevision = info.revision, stamp = info.rotatesAt };
                var response = await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST, request);
                info = response.festival;
                return response;
            }
            Check((await peer.Request<GsGetDebugPromotionInfoOk>(GameServerCommand.GS_GET_DEBUG_PROMOTION_DATA_REQUEST,
                new GsGetDebugPromotionInfoRequest())).promotionDataList.Any(row => row.Id == F.EventId), "Activity catalog includes the festival");
            Check(info.recruitCards.Count == 3 && info.recruitCards.All(id => id != LocalStoryChapter.MaknaeCardId &&
                id != LocalHongCard.FirstCardId && id != LocalStoryChapter.WeaponOwnerId &&
                server.Catalog.InitialHeroes.Any(card => card.Id == id &&
                    card.Talent == BscTable.CARD_TALENT.CARD_TALENT_SS)), "Three collectible SS rotate while story-only cards stay out");
            Check(info.prizeList.Count == 7 && info.prizeList.Select(prize => prize.itemId).Distinct().Count() == 7 &&
                info.prizeList.Where(prize => prize.rare).All(prize => prize.amount == 2) &&
                info.prizeList.Any(prize => !prize.rare && prize.itemId == 220001002) &&
                info.prizeList.Any(prize => !prize.rare && server.Catalog.ItemsById.GetValueOrDefault(prize.itemId)?.ItemType ==
                    BscTable.ITEM_TYPE.ITEM_TYPE_INGREDIENT), "Published pool includes sweep tickets, forge materials and double SS fragments");
            await Act(2); await Act(3);
            Check(info.tokens == 45 && info.dailyClaimed && info.weeklyClaimed, "Daily play and weekly resources grant 15 and 30 tokens");
            await Act(1, 15);
            Check(info.tokens == 120 && info.boughtThisWeek == 15 && player.CashPoint == 2250 &&
                player.Activities.Weekly["FESTIVAL_DIAMONDS_SPENT"] == 750, "Diamond conversion grants 75 tokens at the same price and records exact spend");
            var spend = await peer.Request<GsGetPromotionUserInfoOk>(GameServerCommand.GS_GET_PROMOTION_USER_INFO_REQUEST,
                new GsGetPromotionUserInfoRequest());
            Check(spend.promotionRewardInfo.Count(goal => goal.eventId == 900014 && goal.status == 0) == 2,
                "Confirmed redemption activates exactly the earned weekly spend milestones");
            await Act(4);
            Check(info.tokens == 117 && info.rarePresent && info.chestContents.Count == 0,
                "Paid start creates a guaranteed rare round without exposing any hidden slots");
            await Act(5, 0);
            Check(info.tokens == 117 && info.chestContents.Count == 1 && info.recruitProgress == 1,
                "The first chest is included in admission and increments guaranteed recruitment");
            var repeat = await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST, request, retry: true);
            Check(repeat.festival.revision == info.revision && player.Activities.Festival.Revision == info.revision &&
                player.Activities.Festival.Round!.OpenedMask == 1, "Retry returns the same result without opening another chest");
            await Act(5, 2);
            Check(info.tokens == 112 && info.recruitProgress == 1, "Second chest costs five extra tokens");
            await Act(5, 1);
            Check(info.tokens == 104 && info.chestContents.Count == 3 && info.chestContents.Count(x => x.rare) == 1 &&
                info.recruitProgress == 1 && info.chestContents.Select(prize => prize.itemId).Distinct().Count() == 3,
                "Third chest costs eight extra tokens and the round reveals three distinct prizes with exactly one rare prize");
            await Act(8);
            Check(info.tokens == 101 && info.roundActive && info.chestContents.Count == 0, "Next round closes the previous one and charges the same admission");
            await Act(5, 2);
            sealedRound = JsonSerializer.Serialize(player.Activities.Festival.Round);

            player.Activities.Festival.RecruitProgress = F.RecruitRounds;
            recruited = info.recruitCards[0];
            var exchange = await Act(7, recruited);
            Check(exchange.festivalCards.Single().cardID == recruited && exchange.festivalCards.Single().cardLevel == 1 &&
                info.recruitedThisPeriod && info.recruitProgress == 0, "Recruitment grants the chosen initial card once");

            var battle = await peer.Request<LocalStoryBattleStartOk>(GameServerCommand.GS_NORMAL_BATTLE_START_REQUEST,
                new GsNormalBattleStartRequest { stageid = LocalStoryChapter.QingMoChallenge, deckid = 1 });
            var enemy = battle.exhibitionEnemy;
            Check(enemy.uid == LocalQingMoIdentity.Uid && enemy.cardInfoList.Count == 5 && enemy.cardInfoList.All(card =>
                server.Catalog.RequireCard(card.cardId).EvolveFirstAncestor == LocalStoryChapter.QingMoCardFamily &&
                card.cardLevel == 99 && card.cardEnchant > 0 && card.effectDataInfoList.Count > 0 &&
                card.cardEquipInfo.Count == 6 && card.cardSkillEnchant.Any(rank => rank > 0)), "QingMo introduces five max-grown fighters by the normal PvE protocol");
            Check(player.Competitive.ActiveMode == 0 && battle.stamina == player.Stamina &&
                server.Router.Bots.All().All(bot => bot.Uid != LocalQingMoIdentity.Uid), "Exhibition never creates a PvP opponent or a ranked match");
            await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST,
                new LocalRankCombatRequest { operation = LocalStoryChapter.RetreatOperation, stamp = battle.timeStamp,
                    storyBattleStage = LocalStoryChapter.QingMoChallenge });
            Check(player.ActiveBattleStamp == 0, "Exhibition retreat clears its matched battle");
        }
        await using (var server = new LocalRuntime(root, saves, 0, 0, 0, false))
        {
            using var peer = new Peer(root);
            await peer.Login(server, account);
            var saved = server.Store.All().Single();
            var response = await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST,
                new LocalRankCombatRequest { operation = F.Operation });
            Check(JsonSerializer.Serialize(saved.Activities.Festival.Round) == sealedRound &&
                response.festival.chestContents.Single().slot == 2 && saved.CardIds.Contains((uint)recruited),
                "Restart preserves hidden prizes, opened slots, and the recruited card");
        }
        Console.WriteLine("FESTIVAL_REGRESSION_PASSED");
    }
}
