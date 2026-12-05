internal sealed partial class ProtocolRouter
{
    private LocalPlayer? HumanBattleProfile(LocalPlayer player, uint mode, uint factionDeck = 0)
    {
        if (!FeatureOpen(player, BscTable.CONTENT_OPEN_TYPE.CONTENTS_OPEN_ENTRANCE_PVP)) return null;
        uint deckId = mode switch { 10 or 42 => 52, 12 => 8, 31 => 56, 43 => 25 + factionDeck, _ => 0 };
        if (deckId == 0) return null;
        int limit = mode == 31 ? 15 : 5;
        var slots = mode is 31 or 43 ? player.Decks.GetValueOrDefault(deckId) : DeckSlots(player, deckId);
        if (slots == null || slots.Count > limit || !CompetitiveRoster(player, slots, limit, out var cards)) return null;
        if (mode is 10 or 42 && cards.Count != 5) return null;
        if (mode == 42 && cards.Any(seq => FindBalanceRow(player.CardIds[(int)seq - 1]) == null)) return null;
        if (mode == 43 && cards.Any(seq => !FactionCardAllowed(catalog.RequireCard(player.CardIds[(int)seq - 1]), factionDeck)))
            return null;
        if (mode == 31)
        {
            if (slots.Count != limit || Enumerable.Range(0, 3).Any(team => slots.Skip(team * 5).Take(5).All(seq => seq == 0)))
                return null;
            return player.WithBattleDeck(slots.ToList());
        }
        return player.WithBattleDeck(cards);
    }

    private List<LocalCompetitiveOffer> HumanCompetitiveOffers(LocalPlayer viewer, uint mode)
    {
        if (mode is not (10 or 12 or 31 or 42)) return [];
        return store.All().Where(player => player.Uid != viewer.Uid && HumanBattleProfile(player, mode) != null)
            .Select(player => new LocalCompetitiveOffer
            {
                Uid = player.Uid, Name = player.Nickname, Level = player.Level, HumanMode = mode,
                Rank = player.Competitive.Records.GetValueOrDefault(mode)?.Rank ?? 10000, Badge = 1
            })
            .OrderBy(offer => Math.Abs((long)offer.Level - viewer.Level)).ThenBy(offer => offer.Uid).Take(20).ToList();
    }

    private LocalPlayer? HumanFactionOpponent(LocalPlayer viewer, uint deck, uint completed)
    {
        var players = store.All().Where(player => player.Uid != viewer.Uid)
            .OrderBy(player => Math.Abs((long)player.Level - viewer.Level)).ThenBy(player => player.Uid)
            .Select(player => HumanBattleProfile(player, 43, deck)).OfType<LocalPlayer>().Take(20).ToArray();
        return players.Length == 0 ? null : players[completed % (uint)players.Length];
    }
}
