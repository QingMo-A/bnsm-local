using System.IO.Compression;
using System.Text.Json;

internal static class FactionRegression
{
    internal static void Prepare(LocalRuntime runtime)
    {
        var p=runtime.Store.GetOrCreate("local-player");var c=runtime.Catalog;p.Level=99;p.Exp=ProgressionRules.PlayerFloor(c,99);p.Gold=1000000;p.CashPoint=1000000;
        p.ClearStage=0;p.ClearHardStage=0;
        p.CardIds=c.UsableHeroes.Where(x=>x.Rank==6&&!LocalHongCard.IsCard(x.Id)).GroupBy(x=>x.EvolveFirstAncestor).Select(x=>(uint)x.First().Id).ToList();p.CardStates.Clear();
        for(ulong sequence=1;sequence<=(ulong)p.CardIds.Count;sequence++)p.CardStates[sequence]=new(){Level=99,Exp=ProgressionRules.CardFloor(c,99),Enchant=5,ActiveSkills=[30,30],PassiveSkills=[30,30,30,30,30]};
        p.Deck=[1,2,3,4,5];
        for(uint index=1;index<=6;index++)p.Decks[25+index]=p.CardIds.Select((id,i)=>(id,seq:(ulong)i+1)).Where(x=>ProtocolRouter.FactionCardAllowed(c.Cards.Single(row=>row.Id==x.id),index)).Take(5).Select(x=>x.seq).ToList();
        p.Faction.Day=(ProtocolRouter.Now+8*3600)/86400;
        runtime.Store.Save();
    }
    internal static async Task Fixture(string root,string folder,bool desktopPages=false,bool stagePreview=false)
    {
        folder=Path.GetFullPath(folder);if(!folder.StartsWith("I:\\BnsmModernWork\\Verification\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Isolated fixture required");
        Directory.CreateDirectory(folder);await using var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false);Prepare(runtime);
        foreach(var bot in runtime.Router.Bots.All())runtime.Router.Bots.Configure(bot.Uid,"casual",bot.Style);
        if(desktopPages) {
            var p=runtime.Store.All().Single();p.AttendanceDays=1;p.AttendanceLastDay=(ProtocolRouter.Now+8*3600)/86400;p.AttendanceLastTime=ProtocolRouter.Now;
            p.ShortTermDays=1;p.ShortTermLastDay=p.AttendanceLastDay;p.AttendanceVipClaimedDay=p.AttendanceLastDay;
            var gear=new LocalBotBuilder(runtime.Catalog).Build(999002,"UI fixture","legend","balanced",42,ProtocolRouter.Now).Profile;
            p.EquipmentItems.AddRange(gear.EquipmentItems);p.NextEquipmentSequence=gear.NextEquipmentSequence;
            p.Inventory[120101003]=9;p.Inventory[120101004]=12;p.Inventory[260000001]=100;
            p.ClearStage=runtime.Catalog.Stages.Keys.Max();p.Decks[8]=p.Deck.ToList();p.Decks[50]=p.Deck.ToList();
            foreach(var bot in runtime.Router.Bots.All().Take(3))p.Friends.Links[bot.Uid]=new(){Joined=ProtocolRouter.Now};
            runtime.Store.Save();
        }
        if(stagePreview) {
            // This isolated fixture exercises every resource faction regardless
            // of today's weekday. Production retains ordinary weekly opening.
            var rules=(AttendanceRules)typeof(ProtocolRouter).GetProperty("Attendance",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(runtime.Router)!;
            var allOpen=rules.Operations.First(x=>x.Type=="RESOURCE_STAGE_ALL_OPEN");
            allOpen.Start=DateTimeOffset.FromUnixTimeSeconds((long)ProtocolRouter.Now).UtcDateTime.AddHours(8).AddDays(-1).ToString("yyyy-MM-dd HH:mm:ss");allOpen.End=DateTimeOffset.FromUnixTimeSeconds((long)ProtocolRouter.Now).UtcDateTime.AddHours(8).AddDays(1).ToString("yyyy-MM-dd HH:mm:ss");
            var p=runtime.Store.All().Single();p.Stamina=1000;p.StaminaStamp=ProtocolRouter.Now;p.ExchangeDay=(ProtocolRouter.Now+8*3600)/86400;
            p.StageRecords[48]=new(){Stars=3};p.StageRecords[49]=new(){Stars=3};p.StageRecords[13]=new(){Stars=3};
            p.ClearHardStage=runtime.Catalog.HardStages.Keys.Max();p.HardStageRecords[13]=new(){Stars=3};
            p.HardBattleCounts[13]=3;runtime.Store.Save();
            p.Decks[21]=p.CardIds.Select((id,i)=>(id,seq:(ulong)i+1)).GroupBy(x=>runtime.Catalog.Cards.Single(c=>c.Id==x.id).Faction).Select(x=>x.First().seq).Concat(p.Deck).Distinct().Take(5).ToList();
            // Real, legal mixed-role legend builds keep a native victory smoke
            // independent of the arbitrary ordering of all six-star heroes.
            foreach(var row in new BoardResourceCatalog(root).Resources) {
                uint faction=row.EnterType==BscTable.CARD_FACTION.FACTION_ALL?0u:(uint)row.EnterType;
                uint index=faction==1?1u:faction==2?3u:5u;
                var bot=new LocalBotBuilder(runtime.Catalog).Build(999010+(uint)row.Id,"Resource fixture","legend","burst",42,ProtocolRouter.Now,factionDeck:index).Profile;
                var equipment=new Dictionary<ulong,ulong>();
                foreach(var item in bot.EquipmentItems) {
                    ulong old=item.Sequence;item.Sequence=p.NextEquipmentSequence++;equipment[old]=item.Sequence;p.EquipmentItems.Add(item);
                }
                var deck=new List<ulong>();
                foreach(ulong old in bot.Deck) {
                    p.CardIds.Add(bot.CardIds[(int)old-1]);ulong sequence=(ulong)p.CardIds.Count;var state=bot.CardStates[old];
                    if(state.WeaponSequence!=0)state.WeaponSequence=equipment[state.WeaponSequence];
                    state.AccessorySequences=state.AccessorySequences.Select(x=>x==0?0:equipment[x]).ToList();
                    p.CardStates[sequence]=state;deck.Add(sequence);
                }
                foreach(var item in bot.Inventory)p.Inventory[item.Key]=p.Inventory.GetValueOrDefault(item.Key)+item.Value;
                p.Decks[(uint)row.UseDeck]=deck;
            }
            runtime.Store.Save();
        }
        await using var app=await DebugToolsTest.Host(runtime);
        File.WriteAllText(Path.Combine(folder,"endpoints.json"),JsonSerializer.Serialize(new{directoryPort=runtime.DirectoryPort,gamePort=runtime.GamePort,saveDirectory=Path.Combine(folder,"saves")}));
        await Task.Delay(TimeSpan.FromMinutes(20));
    }
    internal static async Task Run(string root)
    {
        string folder=Path.Combine("I:/BnsmModernWork/Verification","faction-protocol-"+Guid.NewGuid().ToString("N"));var checks=new List<string>();
        void Check(bool condition,string text){if(!condition)throw new InvalidDataException(text);checks.Add(text);}
        uint expected=0, expectedStreak=0, expectedMaxStreak=0;
        await using(var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false)) {
            Prepare(runtime);var p=runtime.Store.All().Single();var builder=new LocalBotBuilder(runtime.Catalog);
            foreach(uint index in Enumerable.Range(1,6).Select(x=>(uint)x))foreach(string strength in LocalBotWorld.Strengths) {
                var bot=builder.Build(999001,"人机验证",strength,"balanced",42,ProtocolRouter.Now,factionDeck:index);builder.Validate(bot);
                Check(bot.Profile.CardIds.Count==5&&bot.Profile.CardIds.All(id=>ProtocolRouter.FactionCardAllowed(runtime.Catalog.Cards.Single(x=>x.Id==id),index)),"Five legal faction cards and equipment for deck "+index+" / "+strength);
            }
            using var peer=new Peer(root);await peer.Login(runtime,p.Account);
            var entrance=await peer.Request<GsGetPvpBattleEntranceInfoOk>(GameServerCommand.GS_GET_PVP_ENTRANCE_INFO_REQUEST,new GsGetPvpBattleEntranceInfoRequest());
            Check(entrance.factionArenaBattleDeckIndex is >=1 and <=6&&entrance.factionArenaBattleBuyBonusCountInfo!=null,"Native entrance info supplies a valid faction deck and ticket object");
            var lobby=await peer.Request<GsEnterFactionArenaBattleOk>(GameServerCommand.GS_ENTER_FACTION_ARENA_BATTLE_REQUEST,new GsEnterFactionArenaBattleRequest());
            Check(lobby.playInfo.battleCount==0&&p.ClearStage==0&&p.ClearHardStage==0,"Faction lobby opens without main-story progress");
            var ranks=await peer.Request<GsGetFactionArenaBattleRankInfoOk>(GameServerCommand.GS_GET_FACTION_ARENA_BATTLE_RANK_INFO_REQUEST,new GsGetFactionArenaBattleRankInfoRequest{requestCount=10});
            Check(ranks.rankInfoList.Count==0,"Fresh local ranking does not fabricate wins for bot residents");
            uint deckId=25+entrance.factionArenaBattleDeckIndex;var legal=p.Decks[deckId].ToList();
            p.Decks[deckId]=[];runtime.Store.Save();
            var match=await peer.Request<GsGetFactionArenaBattleEnemyInfoOk>(GameServerCommand.GS_GET_FACTION_ARENA_BATTLE_ENEMY_INFO_REQUEST,new GsGetFactionArenaBattleEnemyInfoRequest{deckIndex=entrance.factionArenaBattleDeckIndex});var enemy=match.enemyInfo;
            Check(p.Decks[deckId].Count==0&&p.Faction.Cards.Count==0&&p.Faction.Used==0,"First search succeeds before the native deck editor without inventing cards or charging admission");
            p.Decks[deckId]=legal;runtime.Store.Save();
            Check(enemy.cardInfoList.Count==5&&enemy.cardInfoList.All(x=>x.cardEquipInfo.Count==6&&x.skillLevel.Count==7),"Real configured bot opponent carries all equipment, gems and seven skill levels");
            Check(runtime.Router.Bots.Find(enemy.rankInfo.userInfo.uid)!=null&&enemy.rankInfo.userInfo.commonInfo.nick.Contains("人机"),"Match identifies a persistent bot instead of a hardcoded local-player identity");
            Check(p.Faction.Used==0,"Opening an opponent preview alone does not consume an entry");
            var end=new GsUpdateFactionArenaBattleResultRequest{targetUid=enemy.rankInfo.userInfo.uid,battleResult=0,battleEndSyncData=new(),battleHistory=new()};end.useCardSeq.AddRange(legal);
            await peer.Request<FailPacket>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,end,success:false);
            Check(p.Faction.Battles==0&&p.Faction.Points==0,"A claimed win without a matching replay is rejected atomically");
            async Task UploadReplay(PKFactionArenaBattleEnemyInfo opponent,uint winner,bool retryChunk=false)
            {
                uint opponentUid=opponent.rankInfo.userInfo.uid;
                var replay=new PKBattleReplayData{gameMode=BscTable.GAME_MODE.MODE_FACTION_PVP,winTeamIndex=winner};
                replay.thumbNailInfo.Add(new(){uid=p.Uid});
                replay.thumbNailInfo.Add(new(){uid=opponentUid});
                uint slot=0;
                foreach(ulong sequence in legal)
                    replay.battleCardInfo.Add(new(){teamIndex=0,uid=p.Uid,cardId=p.CardIds[(int)sequence-1],cardSlotIndex=slot++});
                slot=0;
                foreach(var card in opponent.cardInfoList)
                    replay.battleCardInfo.Add(new(){teamIndex=1,uid=opponentUid,cardId=card.cardId,cardSlotIndex=slot++});
                replay.battleProcessInfo.Add(new());
                byte[] compressed;
                using(var output=new MemoryStream()){
                    using(var zip=new ZLibStream(output,CompressionLevel.Fastest,true))zip.Write(WireCodec.Serialize(replay));
                    compressed=output.ToArray();
                }
                int half=compressed.Length/2;
                var chunk=new GsUploadReplayDataRequest{gameMode=replay.gameMode,totalReplayDataSize=(uint)compressed.Length,currentReplayDataSize=(uint)half,replayData=compressed[..half],firstSendDataFlag=true};
                await peer.Request<GsUploadReplayDataOk>(GameServerCommand.GS_UPLOAD_REPLAY_DATA_REQUEST,chunk);
                if(retryChunk)await peer.Request<GsUploadReplayDataOk>(GameServerCommand.GS_UPLOAD_REPLAY_DATA_REQUEST,chunk,retry:true);
                chunk.firstSendDataFlag=false;
                chunk.replayData=compressed[half..];
                chunk.currentReplayDataSize=(uint)chunk.replayData.Length;
                await peer.Request<GsUploadReplayDataOk>(GameServerCommand.GS_UPLOAD_REPLAY_DATA_REQUEST,chunk);
            }
            await UploadReplay(enemy,0,retryChunk:true);
            Check(p.Faction.ReplayWinner==0,"Chunked native compressed replay uploads once despite a retried chunk");
            end.targetUid++;await peer.Request<FailPacket>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,end,success:false);end.targetUid--;
            Check(p.Faction.Battles==0&&p.Faction.Opponent==end.targetUid,"Wrong target cannot claim a pending opponent's result");
            end.battleResult=1;await peer.Request<FailPacket>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,end,success:false);end.battleResult=0;
            end.useCardSeq.AddRange(Enumerable.Repeat(0ul,15-end.useCardSeq.Count));end.battleHistory=null;end.battleEndSyncData=null;
            var won=await peer.Request<GsUpdateFactionArenaBattleResultOk>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,end);
            Check(won.playInfo.winCount==1&&won.playInfo.battleCount==1&&p.Faction.Used==1&&
                won.playInfo.currentWinStreak==1&&won.deltaPoint==5&&p.Faction.Points==5,"The first validated win gives the original five base points");
            string settled=JsonSerializer.Serialize(p.Faction);await peer.Request<GsUpdateFactionArenaBattleResultOk>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,end,retry:true);
            Check(JsonSerializer.Serialize(p.Faction)==settled,"Result retry cannot duplicate points, tickets or grade rewards");
            await peer.Request<FailPacket>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,end,success:false);
            Check(p.Faction.Battles==1,"Fresh request sequence cannot settle the same battle twice");
            Check(p.Missions.Counters.GetValueOrDefault(BscTable.CHECK_TYPE.MCT_ENTER_FACTION_PVP)==1&&p.Missions.Counters.GetValueOrDefault(BscTable.CHECK_TYPE.MCT_WIN_FACTION_PVP)==1,"Actual faction participation and win count once toward missions and activities");
            // Give this disposable fixture enough daily tickets to reach the bonus cap.
            p.Faction.PaidLeft=13;
            int freeLimit=runtime.Catalog.VipFor(p.VipExp).FactionPvpEnterCount;
            Task<GsGetPvpBattleEntranceInfoOk> RefreshTickets()=>peer.Request<GsGetPvpBattleEntranceInfoOk>(
                GameServerCommand.GS_GET_PVP_ENTRANCE_INFO_REQUEST,new GsGetPvpBattleEntranceInfoRequest());
            int DisplayedTickets(GsGetPvpBattleEntranceInfoOk info)=>freeLimit
                -(int)info.factionArenaBattleEntranceCount+(int)info.factionArenaBattleBuyBonusCountInfo.remainPaidCount;
            async Task<GsUpdateFactionArenaBattleResultOk> PlayMatch(uint winner,bool retryResult=false)
            {
                var before=await RefreshTickets();
                uint previousPaid=before.factionArenaBattleBuyBonusCountInfo.remainPaidCount;
                bool usesPaid=before.factionArenaBattleEntranceCount>=(uint)freeLimit;
                uint previousUsed=p.Faction.Used;
                var next=await peer.Request<GsGetFactionArenaBattleEnemyInfoOk>(GameServerCommand.GS_GET_FACTION_ARENA_BATTLE_ENEMY_INFO_REQUEST,new GsGetFactionArenaBattleEnemyInfoRequest{deckIndex=entrance.factionArenaBattleDeckIndex});
                await UploadReplay(next.enemyInfo,winner);
                var result=new GsUpdateFactionArenaBattleResultRequest{targetUid=next.enemyInfo.rankInfo.userInfo.uid,battleResult=winner};
                result.useCardSeq.AddRange(legal);
                var reply=await peer.Request<GsUpdateFactionArenaBattleResultOk>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,result);
                if(retryResult) {
                    var snapshot=JsonSerializer.Serialize(p.Faction);
                    var retry=await peer.Request<GsUpdateFactionArenaBattleResultOk>(GameServerCommand.GS_UPDATE_FACTION_ARENA_BATTLE_RESULT_REQUEST,result,retry:true);
                    Check(JsonSerializer.Serialize(p.Faction)==snapshot&&WireCodec.Serialize(retry).SequenceEqual(WireCodec.Serialize(reply)),
                        "Retry of a streak win returns the same bonus and does not add points again");
                }
                var after=await RefreshTickets();
                Check(p.Faction.Used==previousUsed+1&&DisplayedTickets(after)==DisplayedTickets(before)-1&&
                    after.factionArenaBattleEntranceCount==before.factionArenaBattleEntranceCount+(usesPaid?0u:1u)&&
                    after.factionArenaBattleBuyBonusCountInfo.remainPaidCount==previousPaid-(usesPaid?1u:0u),
                    usesPaid?"A paid faction fight removes one displayed attempt and leaves free usage unchanged":
                        "A free faction fight removes one displayed attempt and leaves the paid balance unchanged");
                return reply;
            }
            uint[] winDeltas=[6,7,8,9,10,11,12,13,14,15,15];
            uint total=5;
            for(int index=0;index<winDeltas.Length;index++){
                var reply=await PlayMatch(0,retryResult:index==0);
                uint streak=(uint)index+2;
                total+=winDeltas[index];
                Check(reply.deltaPoint==winDeltas[index]&&reply.playInfo.arenaPoint==total&&p.Faction.Points==total&&
                    reply.playInfo.currentWinStreak==streak&&reply.playInfo.maxWinStreak==streak,$"Win #{streak} gives {winDeltas[index]} points including the original capped streak bonus");
            }
            var lost=await PlayMatch(1);
            Check(lost.deltaPoint==2&&lost.playInfo.arenaPoint==total-2&&lost.playInfo.currentWinStreak==0&&lost.playInfo.maxWinStreak==12,
                "Defeat deducts two points and clears the current streak while keeping the record");
            var nextWin=await PlayMatch(0);
            Check(nextWin.deltaPoint==5&&nextWin.playInfo.arenaPoint==total+3&&nextWin.playInfo.currentWinStreak==1&&nextWin.playInfo.maxWinStreak==12,
                "The first victory after a defeat restarts at five points");
            ranks=await peer.Request<GsGetFactionArenaBattleRankInfoOk>(GameServerCommand.GS_GET_FACTION_ARENA_BATTLE_RANK_INFO_REQUEST,new GsGetFactionArenaBattleRankInfoRequest{requestCount=10});
            Check(ranks.rankInfoList.Single().arenaPoint==total+3,"Ranking agrees with the saved total including streak bonuses");

            var state=p.Faction;
            Check(state.Used>(uint)freeLimit,"The fixture has consumed both free and paid tickets");
            uint paidLeft=state.PaidLeft;
            state.FreeUsed=null;
            var migrated=await RefreshTickets();
            Check(state.FreeUsed==(uint)freeLimit&&DisplayedTickets(migrated)==(int)paidLeft,
                "An existing save with paid fights no longer subtracts those fights from the displayed free quota");
            state.PaidLeft=0;
            await peer.Request<FailPacket>(GameServerCommand.GS_GET_FACTION_ARENA_BATTLE_ENEMY_INFO_REQUEST,
                new GsGetFactionArenaBattleEnemyInfoRequest{deckIndex=entrance.factionArenaBattleDeckIndex},success:false);
            Check(DisplayedTickets(await RefreshTickets())==0&&state.Opponent==0,
                "Exhausted tickets block a new preview without changing the balance");
            state.PaidLeft=paidLeft;
            state.Day--;
            var newDay=await RefreshTickets();
            Check(state.FreeUsed==0&&state.Used==0&&newDay.factionArenaBattleBuyBonusCountInfo.remainPaidCount==paidLeft&&
                DisplayedTickets(newDay)==freeLimit+(int)paidLeft,"A new day restores free tickets and preserves the paid balance");
            expected=p.Faction.Points;expectedStreak=p.Faction.Streak;expectedMaxStreak=p.Faction.MaxStreak;runtime.Store.Save();
        }
        await using(var restarted=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false)){
            var saved=restarted.Store.All().Single().Faction;
            Check(saved.Points==expected&&saved.Streak==expectedStreak&&saved.MaxStreak==expectedMaxStreak,"Faction points and streak statistics survive a fresh server instance");
            Check(saved.FreeUsed==0&&saved.Used==0,"The reset free-ticket counter survives a fresh server instance");
        }
        File.WriteAllText("I:/BnsmModernWork/Verification/faction-protocol-test.json",JsonSerializer.Serialize(new{passed=true,checks,fixture=folder,realSaveChanged=false},new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine("FACTION_PROTOCOL_PASSED "+checks.Count);
    }
}
