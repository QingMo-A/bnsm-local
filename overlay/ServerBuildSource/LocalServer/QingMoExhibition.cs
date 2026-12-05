internal sealed partial class ProtocolRouter
{
    private readonly Dictionary<int, PKCloneBattleEnemyInfo> exhibitionEnemies = [];

    private PKCloneBattleEnemyInfo QingMoExhibition(int stage)
    {
        if (exhibitionEnemies.TryGetValue(stage, out var cached)) return cached;
        var trial = LocalFivefoldTrials.Find(stage) ?? throw new InvalidDataException("Unknown exhibition stage");
        int rankLimit = Math.Min((int)catalog.Numbers[BscTable.NUMBER_TYPE.MAX_CARD_RANK],
            catalog.ContentValue(BscTable.CONTENT_OPEN_TYPE.CONTENTS_LIMITED_CARD_EVOLVE));
        bool final = stage == trial.HardStage;
        var families = final ? trial.FinalFamilies : Enumerable.Repeat(trial.Family, 5).ToArray();
        var cardsByFamily = catalog.UsableHeroes.Where(row => families.Contains(row.EvolveFirstAncestor) &&
                row.Rank <= rankLimit && row.Rank <= row.MaxRank)
            .GroupBy(row => row.EvolveFirstAncestor).ToDictionary(group => group.Key,
                group => group.OrderByDescending(row => row.Rank).First());
        var lineup = families.Select(family => cardsByFamily[family]).ToArray();
        var profile = new LocalBotBuilder(catalog).Build(LocalQingMoIdentity.Uid, LocalQingMoIdentity.Name,
            "legend", final ? trial.Style : "burst", final ? stage : trial.Family, 1, fixedLineup: lineup).Profile;
        profile.Account = LocalQingMoIdentity.Account;
        ApplyBotSkillEnchants(profile, int.MaxValue);
        ApplyCompetitiveGrowth(profile, new LocalCompetitiveOffer { LadderVersion = 1, GrowthStage = 5 }, maximum: true);
        return exhibitionEnemies[stage] = CompetitiveEnemy(profile);
    }
}
