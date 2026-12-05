internal static class DedicatedServerRegression
{
    internal static async Task Run(string root)
    {
        string work = Path.Combine(Path.GetTempPath(), "bnsm-dedicated-" + Guid.NewGuid().ToString("N"));
        var endpoints = new Bnsm.Server.ServerEndpointOptions { DirectoryPort = 0, LoginPort = 0, GamePort = 0, Dedicated = true };
        uint residentUid;
        await using (var runtime = new LocalRuntime(root, work, endpoints: endpoints))
        {
            Check(runtime.Router.Bots.All().Count == 0 && !runtime.Router.Bots.Settings.AutomaticPopulation,
                "A new host is empty and automatic replenishment is disabled");
            FactionRegression.Prepare(runtime);
            var player = runtime.Store.All().Single();
            using var peer = new Peer(root);
            await peer.Login(runtime, player.Account, handshake: true);
            var empty = await peer.Request<GsFetchPublicChatMessageOk>(GameServerCommand.GS_FETCH_PUBLIC_CHAT_MESSAGE_REQUEST,
                new GsFetchPublicChatMessageRequest());
            Check(empty.msgList.Count == 0, "World chat does not instantiate the scripted cast");
            GsSearchArenaBattleEnemyListRequest search = new();
            async Task<GsSearchArenaBattleEnemyListOk> Search() =>
                await peer.Request<GsSearchArenaBattleEnemyListOk>(GameServerCommand.GS_SEARCH_ARENA_BATTLE_ENEMY_LIST_REQUEST, search);
            Check((await Search()).enemyList.Count == 0, "A lone player has no arena opponents");
            runtime.Router.Bots.Add(1, "regular", runtime.Store.All());
            residentUid = runtime.Router.Bots.All().Single().Uid;
            Check((await Search()).enemyList.Count == 0, "A manually created resident does not become an arena opponent");
            player.Friends.Links[residentUid] = new() { Joined = ProtocolRouter.Now };
            await peer.Request<FailPacket>(GameServerCommand.GS_GET_ARENA_BATTLE_ENEMY_DECK_INFO_REQUEST,
                new GsGetArenaBattleEnemyDeckInfoRequest { friendlyBattle = true, targetUid = residentUid }, success: false);
            var startWithResident = new LocalRankCombatRequest { operation = 1, mode = 10, targetUid = residentUid };
            startWithResident.cards.AddRange(player.Deck);
            await peer.Request<FailPacket>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST, startWithResident, success: false);
            Check(player.ActiveStage == null && player.Competitive.Records[10].Used == 0,
                "Choosing a resident explicitly cannot start PvP or consume an entry");

            var other = runtime.Store.GetOrCreate("human-defender");
            other.Level = player.Level;
            other.Exp = player.Exp;
            other.CardIds = player.CardIds.ToList();
            other.CardStates = new(player.CardStates);
            other.Deck = player.Deck.Reverse<ulong>().ToList();
            other.Decks[8] = other.Deck.ToList();
            other.Decks[56] = [0, 1, 0, 2, 0, 0, 0, 3, 0, 0, 4, 0, 5, 0, 0];
            uint faction = ProtocolRouter.FactionDeckIndex(ProtocolRouter.Now);
            other.Decks[25 + faction] = player.Decks[25 + faction].ToList();
            runtime.Store.Save();
            using var second = new Peer(root);
            await second.Login(runtime, other.Account, handshake: true);
            Check((await Search()).enemyList.Single().enemyUid == other.Uid, "Arena lists the other real player only");
            var infinite = await peer.Request<GsSearchInfiniteArenaBattleEnemyListOk>(
                GameServerCommand.GS_SEARCH_INFINITE_ARENA_BATTLE_ENEMY_LIST_REQUEST, new GsSearchInfiniteArenaBattleEnemyListRequest());
            Check(infinite.enemyList.Single().enemyUid == other.Uid, "Infinite arena uses the human's three saved teams");
            var enemyDeck = await peer.Request<GsGetInfiniteArenaBattleEnemyDeckInfoOk>(GameServerCommand.GS_GET_INFINITE_ARENA_BATTLE_ENEMY_DECK_INFO_REQUEST,
                new GsGetInfiniteArenaBattleEnemyDeckInfoRequest { targetUid = other.Uid });
            Check(enemyDeck.battleCardInfoList.Select(card => card.slotIndex).SequenceEqual(new uint[] { 1,3,7,10,12 }),
                "Infinite arena retains empty positions and the original team slots");
            var rank = new LocalRankCombatRequest { operation = 1, mode = 10, manualControlVersion = 1 };
            rank.cards.AddRange(player.Deck);
            var started = await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST, rank);
            Check(started.enemy.enemyUid == other.Uid && started.enemyCards.Count == 5 &&
                started.enemyCards.Select(card => card.cardId).SequenceEqual(other.Deck.Select(seq => other.CardIds[(int)seq - 1])),
                "Ranked battle admits the real saved deck with zero injected reserves");
            await peer.Request<LocalRankCombatReply>(GameServerCommand.GS_GET_RANK_BATTLE_RECORD_REQUEST,
                new LocalRankCombatRequest { operation = 3, mode = 10, stamp = started.stamp });
            var factionBattle = await peer.Request<GsGetFactionArenaBattleEnemyInfoOk>(
                GameServerCommand.GS_GET_FACTION_ARENA_BATTLE_ENEMY_INFO_REQUEST,
                new GsGetFactionArenaBattleEnemyInfoRequest { deckIndex = faction });
            Check(factionBattle.enemyInfo.rankInfo.userInfo.uid == other.Uid &&
                factionBattle.enemyInfo.cardInfoList.All(card => other.CardIds.Contains(card.cardId)),
                "Faction PvP admits only an eligible human defense");
        }

        await using var restarted = new LocalRuntime(root, work, endpoints: endpoints);
        Check(restarted.Router.Bots.All().Single().Uid == residentUid &&
            !restarted.Router.Bots.Settings.AutomaticPopulation,
            "A restart preserves exactly the one resident the administrator added");
        Console.WriteLine("DEDICATED_SERVER_TEST_PASSED");
    }

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidDataException(label);
        Console.WriteLine("PASS " + label);
    }
}
