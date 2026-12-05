internal sealed partial class ProtocolRouter
{
    internal static ulong GuildBattleWeek(ulong now)=>(TowerDay(now)+3)/7;
    internal static ulong GuildBattleWeekStart(ulong week)=>(week*7-3)*86400-4*3600;
    private BscTable.PvpRewardData? GuildRankReward(BscTable.BATTLE_RESULT_TYPE type,uint rank)=>
        Competitive.Rewards.Where(r=>r.PvpBattleType==BscTable.PVP_BATTLE_TYPE.PVP_BATTLE_GUILDARENA&&r.BattleResultType==type&&r.Ranking_Min<=rank&&(r.Ranking_Max==0||rank<=r.Ranking_Max)).OrderByDescending(r=>r.Ranking_Min).FirstOrDefault();
    private bool SettleGuildBattleRewards(ulong now)
    {
        ulong current=GuildBattleWeek(now);bool changed=false;
        var guilds=AllGuilds.ToArray();
        // Old saves without a period cannot prove a historical weekly entitlement.
        foreach(var guild in guilds.Where(g=>g.Battle.Week==0&&g.Battle.Battles>0)){guild.Battle.Week=current;changed=true;}
        // Freeze every closing week's board BEFORE any guild score is reset.
        foreach(var cohort in guilds.Where(g=>!g.Disbanded&&g.Battle.Battles>0&&g.Battle.Week<current).GroupBy(g=>g.Battle.Week))
        {
            uint rank=0;ulong cutoff=GuildBattleWeekStart(cohort.Key+1);
            foreach(var guild in cohort.OrderByDescending(g=>g.Battle.Points).ThenBy(g=>g.Id))
            {
                rank++;var battle=guild.Battle;
                if(battle.RewardedWeek.HasValue&&battle.RewardedWeek.Value>=cohort.Key)continue;
                var reward=GuildRankReward(BscTable.BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING,rank);
                if(reward==null)continue;
                ulong points=0;
                for(int i=0;i<reward.ItemQuantity.Count;i++)
                {
                    if(reward.RewardValueIdType[i]!=BscTable.REWARD_TYPE.REWARD_TYPE_GUILD_POINT||reward.ItemQuantity[i]<0)throw new InvalidDataException("Invalid original guild rank reward");
                    points+=(uint)reward.ItemQuantity[i];
                }
                if(points>uint.MaxValue)continue;
                var snapshot=new LocalGuildRankSettlement{Week=cohort.Key,Cutoff=cutoff,Rank=rank,GuildPoints=(uint)points};
                bool valid=true;
                foreach(var member in guild.Members.Where(m=>m.Value.Joined<=cutoff&&store.Find(m.Key)!=null))
                {
                    var type=member.Value.Grade==GuildUserGrade.GUILD_USER_GRADE_MASTER?BscTable.BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING_GUILDMASTER:
                        member.Value.Grade==GuildUserGrade.GUILD_USER_GRADE_SUB_MASTER?BscTable.BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING_GUILDCOMMANDER:BscTable.BATTLE_RESULT_TYPE.BATTLE_RESULT_RANKING_GUILDNORMAL;
                    var personal=GuildRankReward(type,rank);if(personal==null){valid=false;break;}
                    snapshot.Recipients.Add(new(){Uid=member.Key,RewardRow=personal.Id});
                }
                if(!valid)continue;
                battle.RankingRewards.Add(snapshot);battle.RewardedWeek=cohort.Key;changed=true;
            }
        }
        foreach(var guild in guilds)foreach(var snapshot in guild.Battle.RankingRewards.ToArray())
        {
            if(!snapshot.GuildCredited)
            {
                if(!guild.Disbanded&&(ulong)guild.Points+snapshot.GuildPoints>uint.MaxValue)continue;
                if(!guild.Disbanded)guild.Points+=snapshot.GuildPoints;
                snapshot.GuildCredited=true;changed=true;
            }
            foreach(var recipient in snapshot.Recipients.ToArray())
            {
                var player=store.Find(recipient.Uid);
                if(player==null||player.Mailbox.Pending.Count>=500||player.Mailbox.NextSequence==ulong.MaxValue)continue;
                var row=Competitive.Rewards.FirstOrDefault(r=>r.Id==recipient.RewardRow);if(row==null)continue;
                var mail=new LocalMail{Sequence=player.Mailbox.NextSequence++,Time=snapshot.Cutoff,Kind=(uint)RewardGiveType.REWARD_GIVE_TYPE_GUILD_ARENA_BATTLE_RANK,Rank=snapshot.Rank,
                    Message=$"门派大战每周排名结算：第{snapshot.Rank}名。门派贡献+{snapshot.GuildPoints}，个人奖励按结算时职务发放。"};
                for(int i=0;i<row.ItemQuantity.Count;i++)if(row.ItemQuantity[i]>0)mail.Rewards.Add(new(){Type=(uint)row.RewardValueIdType[i],Id=row.RewardValueId[i],Count=row.ItemQuantity[i]});
                player.Mailbox.Pending.Add(mail);snapshot.Recipients.Remove(recipient);changed=true;
            }
            if(snapshot.GuildCredited&&snapshot.Recipients.Count==0){guild.Battle.RankingRewards.Remove(snapshot);changed=true;}
        }
        return changed;
    }
}
