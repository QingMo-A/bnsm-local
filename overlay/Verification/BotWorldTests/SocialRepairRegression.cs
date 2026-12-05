extern alias game;
using System.Text.Json;
using game::BscTable;

internal static class SocialRepairRegression
{
    private const string Root="I:/BnsmModernWork/WindowsPreview";
    internal static async Task Fixture(string folder,bool capped)
    {
        folder=Path.GetFullPath(folder);if(!folder.StartsWith("I:\\BnsmModernWork\\Verification\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Isolated fixture required");Directory.CreateDirectory(folder);
        await using var runtime=new LocalRuntime(Root,Path.Combine(folder,"saves"),0,0,0,false);FactionRegression.Prepare(runtime);
        var p=runtime.Store.All().Single();ulong now=ProtocolRouter.Now,day=(now+8*3600)/86400;
        foreach(uint deck in Enumerable.Range(26,6).Select(x=>(uint)x))p.Decks[deck]=[];
        foreach(var bot in runtime.Router.Bots.All())runtime.Router.Bots.Configure(bot.Uid,"casual",bot.Style);
        var contacts=runtime.Router.Bots.All().Take(4).ToArray();foreach(var bot in contacts)p.Friends.Links[bot.Uid]=new(){Joined=now};
        var human=runtime.Store.GetOrCreate("bulk-human");human.Level=99;human.Friends.Links[p.Uid]=new(){Joined=now};
        p.Friends.Links[human.Uid]=new(){Joined=now,GiftDay=day,ReceivedAt=now};
        p.Friends.Day=day;p.Friends.SentToday.Add(contacts[0].Uid);p.Friends.ReceivedToday.Add(contacts[0].Uid);p.Friends.RefundCount=2;
        p.Stamina=capped?999u:300u;p.StaminaStamp=now;
        p.AttendanceDays=1;p.AttendanceLastDay=day;p.AttendanceLastTime=now;p.ShortTermDays=1;p.ShortTermLastDay=day;p.AttendanceVipClaimedDay=day;
        using(var peer=new Peer(Root))
        {
            await peer.Login(runtime,p.Account);await peer.Request<GsCreateGuildOk>(GameServerCommand.GS_CREATE_GUILD_REQUEST,new GsCreateGuildRequest{guildName="结算试验",joinType=GuildJoinType.GUILD_JOIN_TYPE_OPEN,joinMinLevel=17});
        }
        var guild=p.FoundedGuilds.Single();guild.Battle.Week=ProtocolRouter.GuildBattleWeek(now)-1;guild.Battle.Battles=1;guild.Battle.Points=100;
        guild.Members[p.Uid].Joined=ProtocolRouter.GuildBattleWeekStart(guild.Battle.Week+1)-3600;
        runtime.Router.SettlementTick(now);runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder,"endpoints.json"),JsonSerializer.Serialize(new{directoryPort=runtime.DirectoryPort,uid=p.Uid,capped,contacts=5,sendable=4,receivable=capped?0:4,productionSaveUsed=false}));
        await Task.Delay(TimeSpan.FromMinutes(20));
    }
    internal static void Audit()
    {
        var guilds=new GuildCatalog(Root);var catalog=new GameCatalog(Root);
        var report=new {
            contributions=guilds.Contributions.SelectMany(t=>t.ContributionSlotInfoList.Select(s=>new {table=t.Id,t.Prob,s.SlotId,s.SlotProb,s.PcLvMin,s.PcLvMax,s.RewardGuildPoint})),
            numbers=catalog.Numbers.Where(x=>x.Key.ToString().Contains("GUILD")).ToDictionary(x=>x.Key.ToString(),x=>x.Value),
            mode=new CompetitiveCatalog(Root).Modes.Where(x=>x.PvpBattleType==PVP_BATTLE_TYPE.PVP_BATTLE_GUILDARENA)
        };
        Directory.CreateDirectory("I:/BnsmModernWork/Verification/social-repair");
        File.WriteAllText("I:/BnsmModernWork/Verification/social-repair/catalog.json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true,IncludeFields=true}));
    }
    internal static async Task Run()
    {
        string folder="I:/BnsmModernWork/Verification/social-repair/protocol-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(folder);
        var checks=new List<string>();void Check(bool value,string text){if(!value)throw new InvalidDataException(text);checks.Add(text);Console.WriteLine("PASS "+text);}
        uint guildId=0,ownerId=0,normalId=0;ulong cutoff=0;uint expectedPoints=0;
        await using(var runtime=new LocalRuntime(Root,Path.Combine(folder,"saves"),0,0,0,false))
        {
            CompetitiveRegression.Prepare(runtime);var owner=runtime.Store.All().Single();ownerId=owner.Uid;
            var deputy=runtime.Store.GetOrCreate("rank-deputy");deputy.Level=99;
            var normal=runtime.Store.GetOrCreate("rank-member");normal.Level=99;normalId=normal.Uid;
            var rival=runtime.Store.GetOrCreate("rank-rival");rival.Level=99;rival.CashPoint=1000000;
            using var a=new Peer(Root);using var b=new Peer(Root);using var c=new Peer(Root);using var d=new Peer(Root);
            await a.Login(runtime,owner.Account);await b.Login(runtime,deputy.Account);await c.Login(runtime,normal.Account);await d.Login(runtime,rival.Account);
            GsCreateGuildRequest NewGuild(string name)=>new(){guildName=name,joinType=GuildJoinType.GUILD_JOIN_TYPE_OPEN,joinMinLevel=17};
            var made=await a.Request<GsCreateGuildOk>(GameServerCommand.GS_CREATE_GUILD_REQUEST,NewGuild("排名结算"));guildId=made.guildInfo.guildID;
            await d.Request<GsCreateGuildOk>(GameServerCommand.GS_CREATE_GUILD_REQUEST,NewGuild("另一门派"));
            await b.Request<GsJoinGuildOk>(GameServerCommand.GS_JOIN_GUILD_REQUEST,new GsJoinGuildRequest{guildID=guildId});
            await c.Request<GsJoinGuildOk>(GameServerCommand.GS_JOIN_GUILD_REQUEST,new GsJoinGuildRequest{guildID=guildId});
            var guild=owner.FoundedGuilds.Single();var other=rival.FoundedGuilds.Single();guild.Members[deputy.Uid].Grade=GuildUserGrade.GUILD_USER_GRADE_SUB_MASTER;
            ulong week=ProtocolRouter.GuildBattleWeek(ProtocolRouter.Now);cutoff=ProtocolRouter.GuildBattleWeekStart(week+1);
            guild.Battle.Week=other.Battle.Week=week;guild.Battle.Battles=4;guild.Battle.Points=1000;other.Battle.Battles=2;other.Battle.Points=500;
            var board=await a.Request<GsGetGuildBattleRecordOk>(GameServerCommand.GS_GET_GUILD_BATTLE_RECORD_REQUEST,new GsGetGuildBattleRecordRequest());
            Check(board.guildBattleRecord.rank==1,"Live guild board uses the same active-week ordering as settlement");
            guild.Battle.Points=0;other.Battle.Battles=0;other.Battle.Points=0;
            board=await a.Request<GsGetGuildBattleRecordOk>(GameServerCommand.GS_GET_GUILD_BATTLE_RECORD_REQUEST,new GsGetGuildBattleRecordRequest());
            Check(board.guildBattleRecord.rank==1,"Unplayed guilds cannot displace a participating zero-score guild");
            var unplayed=await d.Request<GsGetGuildBattleRecordOk>(GameServerCommand.GS_GET_GUILD_BATTLE_RECORD_REQUEST,new GsGetGuildBattleRecordRequest());
            Check(unplayed.guildBattleRecord.rank==0,"An unplayed guild is unranked and earns no weekly prize");
            guild.Battle.Points=1000;other.Battle.Battles=2;other.Battle.Points=500;
            guild.Points=100;other.Points=uint.MaxValue;
            // The third member's mailbox is full at the cutoff; entitlement must survive.
            for(int i=0;i<500;i++)normal.Mailbox.Pending.Add(new(){Sequence=normal.Mailbox.NextSequence++,Kind=1,Rewards=[new(){Type=1,Count=1}]});
            runtime.Store.Save();runtime.Router.SettlementTick(cutoff-1);
            Check(owner.Mailbox.Pending.All(m=>m.Kind!=25)&&guild.Points==100,"Guild rank rewards wait for the existing weekly cutoff");
            runtime.Router.SettlementTick(cutoff);
            var rewards=new CompetitiveCatalog(Root).Rewards;
            var baseRow=rewards.Single(r=>r.PvpBattleType==PVP_BATTLE_TYPE.PVP_BATTLE_GUILDARENA&&r.BattleResultType==BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING&&r.Ranking_Min==1);
            expectedPoints=100+(uint)baseRow.ItemQuantity.Single();
            Check(guild.Points==expectedPoints&&guild.Battle.RewardedWeek==week,"Closing board grants original guild points once before clearing scores");
            foreach(var pair in new[]{(owner,BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING_GUILDMASTER),(deputy,BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING_GUILDCOMMANDER)})
            {
                var row=rewards.Single(r=>r.PvpBattleType==PVP_BATTLE_TYPE.PVP_BATTLE_GUILDARENA&&r.BattleResultType==pair.Item2&&r.Ranking_Min==1);
                var mail=pair.Item1.Mailbox.Pending.Single(m=>m.Kind==25);
                Check(mail.Rank==1&&mail.Rewards.Single().Count==row.ItemQuantity.Single(),"Native rank mail uses the original "+pair.Item2+" reward");
            }
            Check(guild.Battle.RankingRewards.Single().Recipients.Single().Uid==normal.Uid,"A full mailbox retains the exact unpaid member entitlement");
            Check(other.Battle.RankingRewards.Single().Rank==2&&!other.Battle.RankingRewards.Single().GuildCredited&&rival.Mailbox.Pending.All(m=>m.Kind!=25),"Guild-point overflow preserves the closing rank and all unpaid rewards");
            normal.Mailbox.Pending.RemoveAt(0);guild.Members.Remove(normal.Uid);normal.Guild.GuildId=0;
            other.Points=0;runtime.Router.GuildBotTick(cutoff+2);
            var memberMail=normal.Mailbox.Pending.Single(m=>m.Kind==25);
            Check(memberMail.Rewards.Single().Count==120,"Delayed delivery keeps cutoff membership and ordinary-member bonus even after leaving");
            Check(guild.Battle.Week==week+1&&guild.Battle.Points==0&&guild.Battle.Battles==0,"Weekly reset occurs only after the earned ranking snapshot is durable");
            Check(other.Points==2470&&rival.Mailbox.Pending.Single(m=>m.Kind==25).Rank==2,"Overflow recovery pays the original second-place reward, not the reset board");
            string settled=JsonSerializer.Serialize(runtime.Store.All());runtime.Router.SettlementTick(cutoff+3);runtime.Router.SettlementTick(cutoff-1);
            Check(JsonSerializer.Serialize(runtime.Store.All())==settled,"Repeated ticks and clock rollback cannot duplicate weekly points or mail");
            uint cash=owner.CashPoint;ulong sequence=owner.Mailbox.Pending.Single(m=>m.Kind==25).Sequence;
            var request=new GsReceiveRewardItemDataRequest{rewardSeq=sequence};
            await a.Request<GsReceiveRewardItemDataOk>(GameServerCommand.GS_RECEIVE_REWARD_REQUEST,request);
            uint credited=owner.CashPoint;await a.Request<GsReceiveRewardItemDataOk>(GameServerCommand.GS_RECEIVE_REWARD_REQUEST,request,retry:true);
            Check(credited==cash+156&&owner.CashPoint==credited,"Claiming the native guild-rank mail and retrying credits diamonds once");
            runtime.Store.Save();
        }
        await using(var restarted=new LocalRuntime(Root,Path.Combine(folder,"saves"),0,0,0,false))
        {
            restarted.Router.SettlementTick(cutoff+5);var owner=restarted.Store.Find(ownerId)!;var guild=owner.FoundedGuilds.Single(g=>g.Id==guildId);
            Check(guild.Points==expectedPoints&&owner.Mailbox.Pending.All(m=>m.Kind!=25)&&restarted.Store.Find(normalId)!.Mailbox.Pending.Count(m=>m.Kind==25)==1,"Restart retains guild payment, claimed mail and one deferred member delivery");
        }
        File.WriteAllText("I:/BnsmModernWork/Verification/social-repair/guild-ranks.json",JsonSerializer.Serialize(new{passed=true,checks,folder,productionSaveUsed=false},new JsonSerializerOptions{WriteIndented=true}));
    }
}
