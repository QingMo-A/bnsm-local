extern alias game;
using Difficulty = game::BscTable.GAME_DIFFICULTY;

// The original save fields and wire stamps carry the persisted battle identity.
internal static class LocalBattleAttempts
{
    internal static void Bind(LocalPlayer player, uint stage, ulong stamp,
        Difficulty difficulty = Difficulty.DIFFICULTY_NORMAL, bool dungeon = false)
    {
        player.ActiveStage = stage;
        player.ActiveBattleStamp = stamp;
        player.ActiveDifficulty = difficulty;
        player.ActiveDungeon = dungeon;
    }

    internal static bool Matches(LocalPlayer player, uint stage, ulong stamp) =>
        stamp != 0 && player.ActiveStage == stage && player.ActiveBattleStamp == stamp;

    // A socket retry can have another sequence and random session padding,
    // while its battle identity and settlement inputs remain the same.
    internal static string SettlementFingerprint(object request, SessionKeyInfo session)
    {
        uint sequence = session.sequenceNo;
        string key = session.loginSessionKey;
        var padding = session.encryptDataList.ToArray();
        session.sequenceNo = 0;
        session.loginSessionKey = "";
        session.encryptDataList.Clear();
        try
        {
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(WireCodec.Serialize(request)));
        }
        finally
        {
            session.sequenceNo = sequence;
            session.loginSessionKey = key;
            session.encryptDataList.AddRange(padding);
        }
    }

    internal static void ClearMatching(LocalPlayer player, uint stage, ulong stamp)
    {
        if (Matches(player, stage, stamp)) Clear(player);
    }

    internal static void Clear(LocalPlayer player)
    {
        player.ActiveStage = null;
        player.ActiveBattleStamp = 0;
        player.ActiveDungeon = false;
        player.ActiveDifficulty = Difficulty.DIFFICULTY_NORMAL;
    }
}
