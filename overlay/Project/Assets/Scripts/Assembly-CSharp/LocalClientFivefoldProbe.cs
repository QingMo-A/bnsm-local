using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BscTable;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckFivefold()
    {
        foreach (string arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("-bnsm-fivefold-output=", StringComparison.Ordinal))
                folder = Path.GetFullPath(arg.Substring("-bnsm-fivefold-output=".Length));
        Directory.CreateDirectory(folder);
        var checks = new Dictionary<string, object>();
        float deadline = Time.realtimeSinceStartup + 90;
        while (MainController.GetGameSceneController()?.gameSceneType != GAME_SCENE_TYPE.GAME_SCENE_TOWN && Time.realtimeSinceStartup < deadline)
            yield return new WaitForSecondsRealtime(.2f);
        checks["town"] = MainController.GetGameSceneController()?.gameSceneType == GAME_SCENE_TYPE.GAME_SCENE_TOWN;
        yield return new WaitForSecondsRealtime(2);
        var sizes = new[] { new Vector2Int(1920,1080), new Vector2Int(1280,720), new Vector2Int(2340,1080), new Vector2Int(1024,768) };
        foreach (var size in sizes)
        {
            Dialog.CloseAllSpace(); Screen.SetResolution(size.x, size.y, false);
            yield return new WaitForSecondsRealtime(.7f);
            BscEventMissionPopup.DoModal(); yield return new WaitForSecondsRealtime(1.8f);
            var events = UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
            checks["activity" + size.x] = events != null && MonoSingleton<MainClient>.Instance.Player.mDebugPromotionInfo.promotionDataList.Any(row => row.Id == LocalFivefoldTrials.EventId);
            if (events == null) continue;
            events.SendMessage("OnClickedMenu", LocalFivefoldTrials.EventId, SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.8f);
            var panel = events.GetComponentInChildren<LocalFivefoldPanel>();
            checks["nativeActivityBody" + size.x] = panel != null && events.coListViewMenu.gameObject.activeInHierarchy && events.coLableTitle.text == "五绝试炼";
            if (panel == null) continue;
            foreach (var entry in LocalFivefoldTrials.All)
            {
                var button = panel.GetComponentsInChildren<UIEventListener>().FirstOrDefault(control => control.name == "Trial_" + entry.Stage);
                checks["tabHit" + size.x + "_" + entry.Stage] = button != null && SkinClick(button.transform);
                yield return new WaitForSecondsRealtime(.15f);
                checks["fivePortraits" + size.x + "_" + entry.Stage] = panel.GetComponentsInChildren<BscCommonThumbnail>().Length == 5;
            }
            var enter = panel.GetComponentsInChildren<UIEventListener>().FirstOrDefault(control => control.name == "EnterTrial");
            checks["enterHit" + size.x] = enter != null && StoryMapReceivesInput(enter.transform);
            var hardTab = panel.GetComponentsInChildren<UIEventListener>().FirstOrDefault(control => control.name == "TrialHard");
            checks["hardTabHit" + size.x] = hardTab != null && SkinClick(hardTab.transform);
            yield return new WaitForSecondsRealtime(.25f);
            checks["hardLineupVisible" + size.x] = panel.GetComponentsInChildren<BscCommonThumbnail>().Length == 5 &&
                panel.GetComponentsInChildren<UILabel>().Any(label => label.text.Contains("第二波终阵"));
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "activity-" + size.x + ".png"));
            yield return new WaitForSecondsRealtime(.3f);
            events.SendMessage("OnClickedMenu", LocalFestivalInfo.EventId, SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.5f);
            checks["festivalSeparate" + size.x] = !panel.gameObject.activeInHierarchy && events.GetComponentInChildren<LocalFestivalPanel>() != null &&
                !events.GetComponentsInChildren<UILabel>().Any(label => label.text == "QingMo 擂台");
        }
        Screen.SetResolution(1280,720,false); yield return new WaitForSecondsRealtime(.6f);
        foreach (bool hard in new[] { false, true })
        foreach (var trial in LocalFivefoldTrials.All)
        {
            int stage = trial.Id(hard);
            Dialog.CloseAllSpace();
            BscEventMissionPopup.ReopenFivefoldChallenge(stage); yield return new WaitForSecondsRealtime(1.8f);
            var events = UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
            var panel = events == null ? null : events.GetComponentInChildren<LocalFivefoldPanel>();
            var enter = panel == null ? null : panel.GetComponentsInChildren<UIEventListener>().FirstOrDefault(control => control.name == "EnterTrial");
            checks["openPreview" + stage] = enter != null && SkinClick(enter.transform);
            yield return new WaitForSecondsRealtime(1);
            var preview = UnityEngine.Object.FindObjectOfType<BscEnterStageNormal>();
            var enemies = preview == null ? null : typeof(BscEnterStageNormal).GetField("mListEnemy", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(preview) as IList;
            var leader = preview == null ? null : typeof(BscEnterStageNormal).GetField("mMainMobInfo", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(preview);
            checks["previewEnemies" + stage] = enemies != null && enemies.Count == (hard ? 9 : 4) && leader != null;
            if (preview == null) continue;
            preview.SendMessage("OnEnterDeck", SendMessageOptions.RequireReceiver); yield return new WaitForSecondsRealtime(.9f);
            var deck = UnityEngine.Object.FindObjectOfType<BscDeckDialog>();
            if (deck != null) deck.OnNext();
            yield return ExitProbeWaitBattle(checks, "trial" + stage, GAME_MODE.MODE_NORMAL);
            if (exitProbeBattle == null) continue;
            var waves = exitProbeBattle.WaveList;
            int Family(BscBattle.BattleCard card) =>
                Singleton<DataTable>.Instance.GetCardData((int)card.BattleCardId, false).EvolveFirstAncestor;
            checks["actualFiveFighters" + stage] = waves.Count == (hard ? 2 : 1) &&
                waves[0].EnemyCardArray.Where(card => card != null).Select(Family).SequenceEqual(Enumerable.Repeat(trial.Family, 5));
            if (hard)
                checks["orderedFinalLineup" + stage] = waves.Count == 2 &&
                    waves[1].EnemyCardArray.Where(card => card != null).OrderBy(card => card.StartDeckSlot)
                        .Select(Family).SequenceEqual(trial.FinalFamilies);
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "combat-" + stage + ".png"));
            yield return new WaitForSecondsRealtime(.4f);
            yield return ExitProbeReturn(checks, "trial" + stage);
            var returned = UnityEngine.Object.FindObjectOfType<LocalFivefoldPanel>();
            checks["returnToOwnActivity" + stage] = returned != null && (!hard ||
                returned.GetComponentsInChildren<UILabel>().Any(label => label.text == trial.Title + " · 第二波终阵"));
        }
        bool passed = errors == 0 && checks.Values.All(value => value is bool && (bool)value);
        File.WriteAllText(Path.Combine(folder, "fivefold-native.json"), LitJson.JsonMapper.ToJson(new { passed, checks, errors, productionSaveUsed = false }));
        Application.Quit();
    }
}
