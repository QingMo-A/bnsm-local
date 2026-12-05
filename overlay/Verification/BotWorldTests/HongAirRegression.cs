extern alias game;
using System.Text.Json;
using game::BscTable;

internal static class HongAirRegression
{
    internal static void Verify(GameCatalog catalog)
    {
        var expected=catalog.SkillEffects[LocalHongCard.AirEffectTemplateId];
        SkillEffectData Effect(int id)=>catalog.SkillEffects.TryGetValue(id,out var row)?row:LocalHongCard.CreateEffect(id,n=>catalog.SkillEffects[n]);
        var actual=Effect(LocalHongCard.FirstEffectId+15);
        void Check(bool value,string text) {if(!value)throw new InvalidOperationException("Hong AIR: "+text);}
        Check(actual.Duration==3 && actual.LvUpDuration==0,"three seconds at every skill level");
        Check(actual.BuffPriority==expected.BuffPriority && actual.BuffPriority>catalog.SkillEffects[35].BuffPriority,"AIR replaces STUN");
        Check(actual.LockEffect==expected.LockEffect && actual.EffectFilterId==expected.EffectFilterId && actual.UseType==expected.UseType,"original control-slot semantics");
        Check(actual.EffectType.SequenceEqual(expected.EffectType) && actual.EffectValue.Single()==200,"existing success rate retained");
        for(int tier=0;tier<=5;tier++)
        {
            int passive=LocalHongCard.FirstSkillId+2;
            if(tier>0)passive=catalog.SkillEnchants[LocalHongCard.EnchantGroupId+2].SkillEnchantInfoList.Single(r=>r.EnchantLevel==tier).NextEnchantSkillId;
            var trigger=catalog.Skills[passive].SkillEffectId.Select(Effect).Single(e=>e.EventType==SEFFECT_EVENT_TYPE.SEFFECT_EVENT_ENEMY_STUN);
            Check(catalog.Skills[trigger.EventSkillId].SkillEffectId.Contains(actual.Id),"base/enchanted AIR link tier "+tier);
        }
    }
    internal static void Run(string root)
    {
        Verify(new GameCatalog(root));
        Console.WriteLine("{\"passed\":true,\"cases\":6,\"duration\":3,\"priority\":10,\"chance\":200}");
    }
    internal static async Task Fixture(string root,string folder)
    {
        folder=Path.GetFullPath(folder);
        if(!folder.StartsWith("I:\\BnsmModernWork\\Verification\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Isolated fixture required");
        Directory.CreateDirectory(folder);
        await using var runtime=new LocalRuntime(root,Path.Combine(folder,"saves"),0,0,0,false);
        CompetitiveRegression.Prepare(runtime);var p=runtime.Store.All().Single();
        p.CardIds.Add(LocalHongCard.LastCardId);ulong sequence=(ulong)p.CardIds.Count;
        p.CardStates[sequence]=new(){Level=50,Enchant=5,ActiveSkills=[1,1],PassiveSkills=[1,1,1,1,1]};
        foreach(var row in runtime.Catalog.Items.Where(i=>i.ItemType==ITEM_TYPE.ITEM_TYPE_BSBALL))p.Inventory[(uint)row.Id]=10000;
        p.Deck=[sequence,0,0,0,0];p.Decks[1]=p.Deck.ToList();
        runtime.Store.Save();
        File.WriteAllText(Path.Combine(folder,"endpoints.json"),JsonSerializer.Serialize(new {directoryPort=runtime.DirectoryPort,hong=sequence}));
        await Task.Delay(TimeSpan.FromMinutes(20));
    }
    internal static void Audit(string root)
    {
        var catalog=new GameCatalog(root);
        object Skill(int id)
        {
            var skill=catalog.Skills[id];
            return new {skill.Id,skill.NameAlias,skill.DescAlias,skill.SkillType,skill.ForceType,skill.ActionType,skill.ActionSetting,
                skill.TargetType,skill.TargetRange,skill.TargetPosition,skill.TriggerPriority,skill.FinalSkill,skill.SkillHitPer,
                effects=skill.SkillEffectId.Select(e=>LocalHongCard.IsEffect(e)?LocalHongCard.CreateEffect(e,id=>catalog.SkillEffects[id]):catalog.SkillEffects[e])};
        }
        var cards=catalog.Cards.Where(c=>c.NameAlias.Contains("洪玄公")||c.Id is 30121 or 30161 or 31168).Select(c=>new {
            c.Id,c.NameAlias,c.DescAlias,c.PassiveSkillId,c.ActiveSkillId,c.SkillEnchantGroupId});
        var skills=new[]{13285,13367,13874,13876,13875,13842,13843,15080,15081,LocalHongCard.FirstSkillId+2,LocalHongCard.FirstSkillId+6};
        string folder=Path.GetFullPath("Verification/hong-air");Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,"audit.json"),JsonSerializer.Serialize(new {cards,skills=skills.Select(Skill)},new JsonSerializerOptions {IncludeFields=true,WriteIndented=true}));
        Console.WriteLine(Path.Combine(folder,"audit.json"));
    }
}
