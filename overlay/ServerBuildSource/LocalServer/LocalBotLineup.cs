extern alias game;
using Effect = game::BscTable.SEFFECT_TYPE;
using Trigger = game::BscTable.SEFFECT_EVENT_TYPE;
using Target = game::BscTable.TARGET_TYPE;
using Range = game::BscTable.TARGET_RANGE;

/// <summary>Drafts from the legal cards at the requested rank, using their unlocked native skills.</summary>
internal sealed class LocalBotLineup(GameCatalog catalog, string style)
{
    [Flags]
    private enum Control { None=0, Kneel=1, Stun=2, Down=4, Swoon=8, Air=16 }

    private sealed class Skills
    {
        internal Control Opens;
        internal Control Follows;
        internal bool Pressure;
        internal bool Dispel;
        internal bool Recovery;
        internal bool Guard;
        internal bool Counter;
    }

    private Control openers;
    private Control followUps;
    private int slot;
    private int supports;

    internal BscTable.CardData Pick(BscTable.CardData[] pool, Random random)
    {
        int maxHp=Math.Max(1,pool.Max(card=>card.StatHpDiff));
        var ranked=pool.Select(card=>{
            var skills=ReadSkills(card);
            return (Card:card, Skills:skills, Score:Score(skills)+(int)card.Talent*.45+
                (slot==0?1.5*card.StatHpDiff/maxHp:0));
        }).OrderByDescending(x=>x.Score).ThenBy(x=>x.Card.Id).ToArray();
        var finalists=ranked.Take(3).Where(x=>x.Score>=ranked[0].Score-.65).ToArray();
        var choice=finalists[random.Next(finalists.Length)];
        openers|=choice.Skills.Opens;
        followUps|=choice.Skills.Follows;
        if(choice.Skills.Recovery)supports++;
        slot++;
        return choice.Card;
    }

    private double Score(Skills s)
    {
        bool opens=(s.Opens&~openers)!=0;
        bool links=(s.Follows&openers)!=0||(s.Opens&followUps)!=0;
        double recovery=s.Recovery&&supports==0?1:0;
        double score=(opens?2:0)+(links?3:0)+(s.Pressure?2:0)+(s.Dispel?1.5:0)+recovery;
        if(slot==0)score+=(s.Guard?5:0)+(s.Counter?2:0);
        return score+(style switch {
            "control"=>(opens?2:0)+(links?4:0),
            "burst"=>(s.Pressure?2:0)+(s.Dispel?1.5:0),
            "sustain"=>recovery*5+(s.Guard?2:0),
            "counter"=>(s.Counter?4:0)+(s.Guard?2:0)+recovery*2,
            _=>2*recovery
        });
    }

    private Skills ReadSkills(BscTable.CardData card)
    {
        var result=new Skills();
        var limits=catalog.Numbers;
        for(int i=0;i<Math.Min(2,card.ActiveSkillId.Count);i++)
            if(card.Rank>=limits[LocalBotBuilder.SkillRanks[i]])
                ReadSkill(card.ActiveSkillId[i],result,i==0);
        for(int i=0;i<Math.Min(5,card.PassiveSkillId.Count);i++)
            if(card.Rank>=limits[LocalBotBuilder.SkillRanks[i+2]])ReadSkill(card.PassiveSkillId[i],result,false);
        return result;
    }

    private void ReadSkill(int skillId, Skills result, bool activeOpener)
    {
        if(!catalog.Skills.TryGetValue(skillId,out var skill))return;
        bool enemy=skill.TargetType==Target.TARGET_ENEMY;
        bool group=skill.TargetRange is Range.TARGET_ALL or Range.TARGET_ALL_EXCEPT_CASTER or Range.TARGET_2 or Range.TARGET_3 or Range.TARGET_4 or Range.TARGET_5;
        foreach(var id in skill.SkillEffectId)
        {
            if(!catalog.SkillEffects.TryGetValue(id,out var effect))continue;
            result.Follows|=effect.EventType switch {
                Trigger.SEFFECT_EVENT_ENEMY_KNEEL=>Control.Kneel, Trigger.SEFFECT_EVENT_ENEMY_STUN=>Control.Stun,
                Trigger.SEFFECT_EVENT_ENEMY_DOWN=>Control.Down, Trigger.SEFFECT_EVENT_ENEMY_SWOON=>Control.Swoon,
                Trigger.SEFFECT_EVENT_ENEMY_AIR=>Control.Air, Trigger.SEFFECT_EVENT_ENEMY_KNEEL_STUN=>Control.Kneel|Control.Stun,
                _=>Control.None
            };
            result.Counter|=effect.EventType is Trigger.SEFFECT_EVENT_AVOID or Trigger.SEFFECT_EVENT_PARRY or Trigger.SEFFECT_EVENT_IMMUNE;
            foreach(var type in effect.EffectType)
            {
                if(enemy&&activeOpener&&effect.EventType==Trigger.SEFFECT_EVENT_NONE)
                    result.Opens|=type switch {Effect.SEFFECT_KNEEL=>Control.Kneel,Effect.SEFFECT_STUN=>Control.Stun,
                        Effect.SEFFECT_DOWN=>Control.Down,Effect.SEFFECT_SWOON=>Control.Swoon,Effect.SEFFECT_AIR=>Control.Air,_=>Control.None};
                result.Pressure|=enemy&&group&&activeOpener&&type is Effect.SEFFECT_POWER_ATTACK or Effect.SEFFECT_PIERCE_ATTACK or Effect.SEFFECT_SP_ATTACK;
                result.Dispel|=enemy&&type==Effect.SEFFECT_DISPEL_BUFF;
                result.Recovery|=!enemy&&skill.TargetRange!=Range.TARGET_CASTER&&type is Effect.SEFFECT_HEAL or Effect.SEFFECT_DOT_HEAL or Effect.SEFFECT_SP_HEAL or Effect.SEFFECT_DISPEL_DEBUFF or Effect.SEFFECT_DISPEL_ABNORMAL;
                result.Guard|=!enemy&&Guard(type);
            }
        }
        foreach(var id in skill.CasterSkillEffectId)
            if(catalog.SkillEffects.TryGetValue(id,out var effect))result.Guard|=effect.EffectType.Any(Guard);
    }

    private static bool Guard(Effect effect)=>effect is Effect.SEFFECT_IMMUNE or Effect.SEFFECT_PHYSICAL_IMMUNE or Effect.SEFFECT_FORCE_IMMUNE or
        Effect.SEFFECT_ABILITY_SHIELD or Effect.SEFFECT_ABILITY_SHIELD_PHYSICAL or Effect.SEFFECT_ABILITY_SHIELD_FORCE or
        Effect.SEFFECT_ABILITY_REDUCE_DAMAGE or Effect.SEFFECT_ABILITY_AVOID or Effect.SEFFECT_ABILITY_PARRY;
}
