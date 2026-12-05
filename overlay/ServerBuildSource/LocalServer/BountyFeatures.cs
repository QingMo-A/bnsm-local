extern alias game;
using CARD_TALENT = game::BscTable.CARD_TALENT;
using CONTENT_OPEN_TYPE = game::BscTable.CONTENT_OPEN_TYPE;
using ITEM_TYPE = game::BscTable.ITEM_TYPE;
using MONEY_TYPE = game::BscTable.MONEY_TYPE;

internal sealed class LocalBountyState
{
    public HashSet<int> Clears { get; set; } = [];
    public int Family { get; set; }
    public bool ClaimedTwo { get; set; }
    public bool ClaimedFour { get; set; }
    public Dictionary<string, LocalMutationReceipt> Receipts { get; set; } = [];

    public void ResetWeek()
    {
        Clears.Clear();
        Family = 0;
        ClaimedTwo = ClaimedFour = false;
    }
}

internal sealed partial class ProtocolRouter
{
    private const string BountyStarterKey = "bounty/starter";
    private const int BountyLevel = 20;
    private const int BountyMaterialLimit = 24;

    private Dictionary<int, uint> BountyFamilies(LocalPlayer player)
    {
        var owned = player.CardIds.Select(id => catalog.FindCard(id)).Where(card => card != null &&
            card.Talent == CARD_TALENT.CARD_TALENT_SS).Select(card => card!.EvolveFirstAncestor).ToHashSet();
        return catalog.Pieces.Where(piece => owned.Contains(piece.NextId) && catalog.ItemsById.ContainsKey(piece.ItemId))
            .GroupBy(piece => piece.NextId).ToDictionary(rows => rows.Key, rows => (uint)rows.First().ItemId);
    }

    private List<LocalBountyMaterial> BountyMaterials(LocalPlayer player, int family)
    {
        var ownedEquipment = player.EquipmentItems.Select(item => (int)item.ItemId).Distinct().ToList();
        var options = new Dictionary<int, LocalBountyMaterial>();
        // A newly recruited hero may not own a weapon yet. Include the documented story blank
        // and the first native crafting step of a weapon dedicated to that same family.
        foreach (int id in ownedEquipment.Concat(catalog.StoryForgeSources.Where(row => row.Value.RequiredHero == family)
                     .Select(row => row.Key)).Concat(BountyBaseEquipment(family)).Distinct())
        {
            if (!catalog.ItemsById.TryGetValue(id, out var source)) continue;
            foreach (bool awake in new[] { false, true })
            {
                int targetId = awake ? source.AwakningNextId : source.Next1Id;
                if (!catalog.ItemsById.TryGetValue(targetId, out var target) || target.CardId <= 0 ||
                    catalog.FindCard(target.CardId)?.EvolveFirstAncestor != family && target.CardId != family) continue;
                var recipe = LocalEquipmentForge.Build(source, target, awake, item => catalog.ItemsById.GetValueOrDefault(item),
                    EquipmentForgeProcess);
                if (recipe == null) continue;
                for (int index = 0; index < recipe.MaterialIds.Count; index++)
                {
                    int item = recipe.MaterialIds[index];
                    if (catalog.ItemsById[item].ItemType != ITEM_TYPE.ITEM_TYPE_INGREDIENT) continue;
                    int owned = player.Inventory.GetValueOrDefault((uint)item);
                    int needed = recipe.Quantities[index];
                    var option = new LocalBountyMaterial { equipment = targetId, item = item, owned = owned, needed = needed };
                    if (!options.TryGetValue(item, out var existing) || existing.needed < needed)
                        options[item] = option;
                }
            }
        }
        return options.Values.OrderBy(row => row.owned >= row.needed).ThenBy(row => row.equipment)
            .ThenBy(row => row.item).Take(BountyMaterialLimit).ToList();
    }

    private IEnumerable<int> BountyBaseEquipment(int family)
    {
        var card = catalog.FindCard(family);
        if (card == null) yield break;
        foreach (int id in new[] { card.BaseEquipmentWId, card.BaseEquipmentNId, card.BaseEquipmentEId })
            if (id != 0) yield return id;
        // Some original families have their exclusive forge lines in the item catalog only.
        foreach (var equipment in catalog.Items.Where(item => item.CardId == family && item.Rank <= 1))
            yield return equipment.Id;
    }

    private LocalBountyInfo BountyInfo(LocalPlayer player, int focus)
    {
        var state = player.Activities.Bounty;
        var families = BountyFamilies(player);
        if (state.Family != 0) focus = state.Family;
        bool hasFocus = families.TryGetValue(focus, out uint fragment);
        if (!hasFocus) focus = 0;
        int cost = hasFocus ? catalog.Transcendence.Where(rule => rule.GrowthItemId == fragment)
            .SelectMany(rule => rule.EffectDataList).SelectMany(effect => effect.EffectGradeDataList)
            .Where(grade => grade.GradeItemId == fragment && grade.GradeValue > 0)
            .Select(grade => grade.GradeValue).DefaultIfEmpty(0).Min() : 0;
        ulong nextDay = (player.Activities.Week + 1) * 7 - 3;
        bool starterClaimed = player.Activities.PermanentClaims.Contains(BountyStarterKey);
        return new LocalBountyInfo
        {
            week = player.Activities.Week,
            resetsAt = nextDay * 86400 - 8 * 3600,
            clearedTrials = state.Clears.Order().ToList(),
            families = families.Keys.Order().ToList(),
            focusFamily = focus,
            boundFamily = state.Family,
            fragmentItem = (int)fragment,
            fragmentStock = player.Inventory.GetValueOrDefault(fragment),
            breakthroughCost = cost,
            claimedTwo = state.ClaimedTwo,
            claimedFour = state.ClaimedFour,
            starterClaimed = starterClaimed,
            canClaimStarter = !starterClaimed && LocalStoryChapter.All.Any(stage => stage.Trial && StoryCleared(player, stage.Id)) &&
                FeatureOpen(player, CONTENT_OPEN_TYPE.CONTENTS_OPEN_TRANSCENDENCE),
            materials = hasFocus ? BountyMaterials(player, focus) : []
        };
    }

    private Reply HandleBounty(LocalPlayer player, LocalRankCombatRequest request, SessionKeyInfo key, byte[] payload,
        Func<object?, Reply> ok, Func<string, ServerErrorCode, Reply> fail)
    {
        if (LocalStoryChapter.Find(LocalStoryChapter.ExtremeFirstStage) == null)
            return fail("此版本暂未开放江湖悬赏簿", ServerErrorCode.ERROR_NOT_OPEN_CONTENTS);
        if (player.Level < BountyLevel)
            return fail("达到20级后开放江湖悬赏簿", ServerErrorCode.ERROR_INVALID_USER_LEVEL);
        if (request.bountyFamily > int.MaxValue || request.bountyMaterial > int.MaxValue || request.bountyAction > 3)
            return fail("无效的悬赏参数", ServerErrorCode.ERROR_INVALID_ID);
        int family = (int)request.bountyFamily;
        if (request.bountyAction == 0)
            return ok(new LocalRankCombatReply { operation = LocalStoryChapter.BountyOperation, bounty = BountyInfo(player, family) });
        if (request.stamp != player.Activities.Week)
            return fail("悬赏周期已更新，请重新打开悬赏簿", ServerErrorCode.ERROR_INVALID_ID);
        var state = player.Activities.Bounty;
        return FeatureReceipt(player, state.Receipts, "GS_GET_RANK_BATTLE_RECORD_REQUEST", key, payload, () =>
        {
            if (player.ActiveStage != null || player.ActiveBattleStamp != 0)
                return fail("请先结束当前战斗", ServerErrorCode.ERROR_INVALID_USER_BATTLE_STATUS);
            var info = BountyInfo(player, family);
            if (family == 0 || info.focusFamily != family || !info.families.Contains(family))
                return fail("本周只能领取一名已拥有的SS角色的碎片", ServerErrorCode.ERROR_INVALID_CARD);
            int amount = request.bountyAction switch
            {
                1 when !info.claimedTwo && info.clearedTrials.Count >= 2 => 20,
                2 when !info.claimedFour && info.clearedTrials.Count >= 4 => 30,
                3 when info.canClaimStarter && info.breakthroughCost > 0 => 50,
                _ => 0
            };
            if (amount == 0)
                return fail("悬赏条件尚未完成或奖励已经领取", ServerErrorCode.ERROR_OVER_MAX_COUNT);
            int item = (int)request.bountyMaterial;
            if (request.bountyAction == 2 && info.materials.Count > 0
                ? !info.materials.Any(row => row.item == item) : item != 0)
                return fail("请选择当前专武配方中的一种锻材", ServerErrorCode.ERROR_INVALID_ID);
            var grant = new ShopGrant();
            grant.Items.Add((uint)info.fragmentItem, amount);
            if (item != 0) grant.Items[(uint)item] = grant.Items.GetValueOrDefault((uint)item) + 1;
            if (!CanPayAndGrant(player, grant, MONEY_TYPE.MONEY_TYPE_GOLD, 0))
                return fail("仓库已满，无法领取", ServerErrorCode.ERROR_OVER_MAX_COUNT);
            var reply = new LocalRankCombatReply { operation = LocalStoryChapter.BountyOperation };
            ApplyShopGrant(player, grant, MONEY_TYPE.MONEY_TYPE_GOLD, 0, reply.bountyEarned, new List<PKUserCardInfo>());
            state.Family = family;
            if (request.bountyAction == 1) state.ClaimedTwo = true;
            if (request.bountyAction == 2) state.ClaimedFour = true;
            if (request.bountyAction == 3) player.Activities.PermanentClaims.Add(BountyStarterKey);
            reply.bounty = BountyInfo(player, family);
            return ok(reply);
        }, fail);
    }
}
