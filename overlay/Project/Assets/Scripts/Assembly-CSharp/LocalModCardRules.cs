internal static class LocalModCardRules
{
    internal static bool ExcludeCompetitive(int id) => LocalDataMods.HasFlag("Card", id, "ExcludeCompetitive");
    internal static bool HideRelations(int id) => LocalDataMods.HasFlag("Card", id, "HideRelations");
    internal static int PortraitVoice(int id) => LocalDataMods.PolicyFor("Card", id)?.VoiceCardId is int voice && voice > 0 ? voice : 0;
    internal static bool RefillSpiritOnRevive(int id) => LocalDataMods.HasFlag("Card", id, "RefillSpiritOnRevive");
    internal static bool DispelGuard(int id) => LocalDataMods.HasFlag("Effect", id, "DispelGuard");
    internal static bool OpeningImmunity(int id) => LocalDataMods.HasFlag("Effect", id, "OpeningImmunity");
    internal static bool IncludeChilledCaster(int id) => LocalDataMods.HasFlag("Skill", id, "IncludeChilledCaster");
    internal static bool NativeBeliefTooltip(int id) => LocalDataMods.HasFlag("Skill", id, "NativeBeliefTooltip");
    internal static string SkillBackground(int id) => LocalDataMods.PolicyFor("Skill", id)?.Background is string background && background.Length > 0 ? background : null;
}
