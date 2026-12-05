using System;
using BscBattle;
using UnityEngine;

// Information popups live under PageRoot, separately from the battle UI they pause.
internal sealed class LocalEvilWarPopupLifetime
{
    private Action onClose;
    private UiBattleMenu_EvilWar owner;
    private BattleStage stage;
    private bool hasOwner;

    internal UiBattleMenu_EvilWar Owner { get { return owner; } }
    internal bool IsLive { get { return !hasOwner || (owner && owner.CanReturnFromInformation(stage)); } }

    internal void Bind(Action callback, UiBattleMenu_EvilWar source = null)
    {
        onClose = callback;
        owner = source ?? (callback == null ? null : callback.Target as UiBattleMenu_EvilWar);
        hasOwner = !ReferenceEquals(owner, null);
        stage = owner ? owner.InformationBattleStage : null;
    }

    internal bool IsOwnedBy(UiBattleMenu_EvilWar source) { return hasOwner && ReferenceEquals(owner, source); }

    internal Action TakeCallback(bool notify)
    {
        Action callback = notify && IsLive ? onClose : null;
        Clear();
        return callback;
    }

    internal void Clear() { onClose = null; owner = null; stage = null; hasOwner = false; }

    internal static bool HasOwnedBy(UiBattleMenu_EvilWar source)
    {
        foreach (var popup in UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarRuleDialog>())
            if (!popup.GonnaHide && popup.IsOwnedBy(source)) return true;
        foreach (var popup in UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarGuideDialog>())
            if (!popup.GonnaHide && popup.IsOwnedBy(source)) return true;
        return false;
    }

    internal static void CloseOwnedBy(UiBattleMenu_EvilWar source)
    {
        foreach (var popup in UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarRuleDialog>())
            if (popup.IsOwnedBy(source)) popup.CloseForBattleExit();
        foreach (var popup in UnityEngine.Object.FindObjectsOfType<UiBattleEvilWarGuideDialog>())
            if (popup.IsOwnedBy(source)) popup.CloseForBattleExit();
    }
}
