using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bsc;
using BscBattle;
using BscTable;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckMaknaeAct(bool hong = false)
    {
        string previewName = hong ? "hong" : "maknae-act";
        string outputOption = "-bnsm-" + previewName + "-output=";
        string option = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith(outputOption, StringComparison.Ordinal));
        if (option != null) folder = Path.GetFullPath(option.Substring(outputOption.Length));
        Directory.CreateDirectory(folder);
        var checks = new Dictionary<string, bool>();
        var battleScenes = new HashSet<string>();
        var battles = new List<object>();
        yield return WaitForNativePreview(() => MainController.GetGameSceneController()?.gameSceneType == GAME_SCENE_TYPE.GAME_SCENE_TOWN, 75);
        yield return DismissStagePreviewNotices();
        foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
        Dialog.CloseAllSpace();
        yield return new WaitForSecondsRealtime(.6f);

        var start = GameObject.Find("LocalStory");
        checks["townEntry"] = start != null;
        var icon = start?.GetComponentsInChildren<UITexture>().SingleOrDefault(widget => widget.name == "StoryTownIcon");
        GameObject iconHit = null;
        yield return WaitForNativePreview(() =>
        {
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.On1();
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
            LocalGamePanel.Instance?.CloseNotice();
            if (icon == null || !icon.isVisible) return false;
            Physics.SyncTransforms();
            var camera = NGUITools.FindCameraForLayer(icon.gameObject.layer);
            var hit = new RaycastHit();
            if (camera == null || !UICamera.Raycast(camera.WorldToScreenPoint(icon.transform.position), ref hit) ||
                !hit.collider.transform.IsChildOf(start.transform)) return false;
            iconHit = hit.collider.gameObject;
            return true;
        }, 8);
        checks["townStoryIconVisible"] = icon != null && icon.isVisible && icon.mainTexture?.name == "StoryTownIcon";
        checks["townStoryIconKeepsNativeHitTarget"] = iconHit != null;
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "story-town-icon.png"));
        yield return null;
        (iconHit != null ? iconHit : start)?.SendMessage("OnClick", SendMessageOptions.RequireReceiver);
        yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<LocalStoryMap>() != null, 10);
        int first = hong ? LocalStoryChapter.HongFirstStage : LocalStoryChapter.MaknaeActOneFirstStage;
        int recruitAt = hong ? 8648 : LocalStoryChapter.MaknaeFinalStage;
        int hero = hong ? LocalHongCard.FirstCardId : LocalStoryChapter.MaknaeCardId;
        var route = LocalStoryChapter.All.Where(stage => hong ? stage.StoryId == "hong" || stage.StoryId == "hong-forge" :
            stage.StoryId == "maknae").OrderBy(stage => stage.Id).ToArray();
        var map = UnityEngine.Object.FindObjectOfType<LocalStoryMap>();
        var player = MonoSingleton<MainClient>.Instance.Player;
        int originalProgress = player.GetClearStageID(GAME_DIFFICULTY.DIFFICULTY_NORMAL);
        bool publicEntry = !hong && Environment.GetEnvironmentVariable("BNSM_STORY_PREVIEW_FOCUS") == null;
        if (publicEntry && map != null)
        {
            checks["publicTownShowsHongFirst"] = map.FirstStage == LocalStoryChapter.HongFirstStage;
            yield return DismissStagePreviewNotices();
            bool clickedDrawer = false;
            yield return WaitForNativePreview(() =>
            {
                foreach (var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.On1();
                foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
                LocalGamePanel.Instance?.CloseNotice();
                Physics.SyncTransforms();
                clickedDrawer |= ClickStoryMap(map, "ChapterToggle/Hit");
                return clickedDrawer;
            }, 14);
            checks["publicChapterDrawerOpens"] = clickedDrawer;
            string chapterHit = "StoryChapter" + first + "/Hit";
            yield return WaitForNativePreview(() =>
            {
                Physics.SyncTransforms();
                return StoryMapReceivesInput(StoryMapTarget(map, chapterHit));
            }, 4);
            checks["publicMaknaeChapterOpens"] = ClickStoryMap(map, chapterHit);
            yield return WaitForNativePreview(() => map.FirstStage == first, 4);
        }
        checks["firstActOpens"] = map != null && map.FirstStage == first && LocalStoryMenu.Progress(first)?.unlocked == true;
        checks["bossesLockedAtStart"] = route.Where(stage => stage.Boss).All(stage =>
            LocalStoryMenu.Progress(stage.Id)?.unlocked == false && LocalStoryMenu.Progress(stage.Id)?.canSweep == false);
        if (hong)
        {
            checks["forgeLockedAtStart"] = LocalStoryMenu.Progress(8661)?.unlocked == false;
            checks["otherStoriesRemainInPreview"] = LocalStoryMenu.IsBlockedStage(8602) &&
                LocalStoryMenu.IsBlockedStage(8603) && LocalStoryMenu.IsBlockedStage(8611);
            const string damageOption = "-bnsm-expect-hong-damage=";
            string expected = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith(damageOption, StringComparison.Ordinal));
            int coefficient = expected == null ? 190 : int.Parse(expected.Substring(damageOption.Length));
            var effect = Singleton<DataTable>.Instance.GetSkillEffectData(LocalHongCard.FirstEffectId, false);
            checks["packSkillDamage"] = effect?.EffectValue[1] == coefficient && effect.EffectValue[2] == 266;
        }
        for (int step = 0; step < 10 && UnityEngine.Object.FindObjectOfType<BscChatNoticeDialog>() != null; step++)
        {
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
            yield return new WaitForSecondsRealtime(.35f);
        }

        bool mobileMap = Environment.GetCommandLineArgs().Contains("-bnsm-story-mobile-layout");
        if (publicEntry && map != null)
            yield return CheckStoryMapLayout(map, first, mobileMap, checks);

        if (mobileMap)
        {
            foreach (var resolution in new[] { new Vector2Int(1024, 768), new Vector2Int(1280, 720), new Vector2Int(1480, 666) })
            {
                Screen.SetResolution(resolution.x, resolution.y, false);
                yield return WaitForNativePreview(() => Screen.width == resolution.x && Screen.height == resolution.y, 5);
                yield return new WaitForSecondsRealtime(.45f);
                Physics.SyncTransforms();
                var back = StoryMapTarget(map, "CloseMap/Hit");
                var drawer = StoryMapTarget(map, "ChapterToggle/Hit");
                var backIcon = back?.parent.Find("UI_Btn_Back")?.GetComponent<UISprite>();
                checks["mobileChrome" + resolution.x] = Screen.width == resolution.x && Screen.height == resolution.y &&
                    backIcon != null && backIcon.isVisible && StoryMapReceivesInput(back) && ChapterButtonIsTopRight(drawer);
                checks["mobileDrawer" + resolution.x] = ClickStoryMap(map, "ChapterToggle/Hit");
                yield return new WaitForSecondsRealtime(.4f);
                Physics.SyncTransforms();
                checks["mobileDrawerEntry" + resolution.x] = StoryMapReceivesInput(StoryMapTarget(map, "StoryChapter" + first + "/Hit"));
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "chapter-drawer-" + resolution.x + ".png"));
                yield return new WaitForEndOfFrame();
                if (resolution.x == 1024)
                {
                    ClickStoryMap(map, "ChapterToggle/Hit");
                    Physics.SyncTransforms();
                    checks["horizontalDragDoesNotOpenStage"] = QuickStoryDrag(map, first);
                }
                checks["mobileBack" + resolution.x] = ClickStoryMap(map, "CloseMap/Hit");
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<LocalStoryMap>() == null, 5);
                checks["mobileReturnsToTown" + resolution.x] = UnityEngine.Object.FindObjectOfType<LocalStoryMap>() == null;
                start?.SendMessage("OnClick", SendMessageOptions.RequireReceiver);
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<LocalStoryMap>() != null, 10);
                map = UnityEngine.Object.FindObjectOfType<LocalStoryMap>();
                if (publicEntry && map != null && map.FirstStage != first)
                {
                    yield return new WaitForSecondsRealtime(.6f);
                    Physics.SyncTransforms();
                    checks["mobilePublicDrawerReopen" + resolution.x] = ClickStoryMap(map, "ChapterToggle/Hit");
                    yield return new WaitForSecondsRealtime(.45f);
                    Physics.SyncTransforms();
                    checks["mobilePublicMaknaeReopen" + resolution.x] = ClickStoryMap(map, "StoryChapter" + first + "/Hit");
                    yield return WaitForNativePreview(() => map.FirstStage == first, 4);
                }
            }
        }

        foreach (var chapter in route)
        {
            if (map == null) break;
            int id = chapter.Id;
            if (!string.IsNullOrEmpty(chapter.MapArt))
            {
                if (hong && map.FirstStage != id) LocalStoryMap.Open(chapter.Line, chapter);
                if (map.FirstStage != id)
                {
                    foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
                    yield return new WaitForSecondsRealtime(.7f);
                    Physics.SyncTransforms();
                    bool drawer = ClickStoryMap(map, "ChapterToggle/Hit");
                    checks["openChapterDrawer" + chapter.Act] = drawer;
                    yield return new WaitForSecondsRealtime(.45f);
                    Physics.SyncTransforms();
                    if (drawer) ScreenCapture.CaptureScreenshot(Path.Combine(folder, "maknae-drawer-" + chapter.Act + ".png"));
                    checks["selectAct" + chapter.Act] = drawer && ClickStoryMap(map, "StoryChapter" + id + "/Hit") && map.FirstStage == id;
                    yield return new WaitForSecondsRealtime(.35f);
                }
                checks["originalArtwork" + id] = map.GetComponentsInChildren<UITexture>().Any(widget =>
                    widget.mainTexture?.name == chapter.MapArt && widget.isVisible);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "story-map-" + id + ".png"));
                yield return null;
            }
            var hit = map.GetComponentsInChildren<UIEventListener>().FirstOrDefault(row => row.name == "StageHit" && row.transform.parent.name == "StoryStage" + id);
            if (hit == null) break;
            hit.SendMessage("OnClick", SendMessageOptions.RequireReceiver);
            yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<EpisodePlayer>() != null ||
                UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>() != null, 12);
            var opening = UnityEngine.Object.FindObjectOfType<EpisodePlayer>();
            checks["storyOrCombat" + id] = (opening == null) == chapter.BattleOnly;
            if (opening != null)
            {
                yield return WaitForNativePreview(() => opening.dialogContentRoot.activeInHierarchy, id == first ? 30 : 10);
                checks["dialogueActuallyShown" + id] = opening.dialogContentRoot.activeInHierarchy;
                if (id == first)
                {
                    var scene = opening.GetComponentInChildren<EpisodePlayerChapter>();
                    bool ModelsReady() => scene != null && scene.GetComponentsInChildren<EpisodeCharacter>().Count(actor =>
                        actor.GetComponentInChildren<SkinnedMeshRenderer>() != null) >= 2;
                    yield return WaitForNativePreview(ModelsReady, 10);
                    checks["nativeModels"] = ModelsReady();
                    checks["nativeSound"] = scene?.GetComponent<EpisodePlayerDataSound>()?.sfxCue != null;
                    yield return new WaitForSecondsRealtime(1.5f);
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder, previewName + "-dialogue.png"));
                    yield return null;
                    int lines = scene?.GetComponents<EpisodePlayerDataDialog>().Length ?? 0;
                    float dialogueDeadline = Time.realtimeSinceStartup + 18;
                    int clicks = 0;
                    while (opening != null && opening.isActiveAndEnabled && Time.realtimeSinceStartup < dialogueDeadline)
                    {
                        if (opening.dialogContentRoot.activeInHierarchy)
                        {
                            opening.SendMessage("OnDialogClicked", opening.dialogNextBtnUi, SendMessageOptions.RequireReceiver);
                            clicks++;
                        }
                        yield return new WaitForSecondsRealtime(.16f);
                    }
                    checks["dialogueCompletesWithNext"] = clicks >= lines && (opening == null || !opening.isActiveAndEnabled);
                    if (opening != null && opening.isActiveAndEnabled) opening.StopEpisode();
                }
                else opening.StopEpisode();
            }
            yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>() != null, 12);
            var preview = UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>();
            checks["correctBattlePreview" + id] = preview?.coEnterStageNormal?.coLabelTitle.text == chapter.Title;
            if (preview == null) break;
            if (id == first)
            {
                preview.SendMessage("OnClose", SendMessageOptions.RequireReceiver);
                string reopen = "StoryStage" + id + "/StageHit";
                yield return WaitForNativePreview(() =>
                {
                    map = UnityEngine.Object.FindObjectOfType<LocalStoryMap>();
                    Physics.SyncTransforms();
                    return StoryMapReceivesInput(StoryMapTarget(map, reopen));
                }, 12);
                checks["introSavedBeforeFirstBattle"] = LocalStoryMenu.Progress(id)?.introSeen == true &&
                    LocalStoryMenu.Progress(id)?.stars == 0;
                checks["reenterWatchedStage"] = ClickStoryMap(map, reopen);
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>() != null, 10);
                preview = UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>();
                checks["reenterSkipsIntro"] = preview != null && UnityEngine.Object.FindObjectOfType<EpisodePlayer>() == null;
                if (preview == null) break;
            }
            var cards = player.GetSelectedDeck().cardSeqList.Where(seq => seq != 0).Select(player.GetCard).ToArray();
            BattleStage battle = null;
            int runs = !hong && id == first ? 3 : 1;
            for (int run = 0; run < runs; run++)
            {
                if (preview == null) break;
                preview.coEnterStageNormal.SendMessage("OnEnterDeck", SendMessageOptions.RequireReceiver);
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BscDeckDialog>() != null, 10);
                var deck = UnityEngine.Object.FindObjectOfType<BscDeckDialog>();
                if (deck == null) break;
                cards = player.GetSelectedDeck().cardSeqList.Where(seq => seq != 0).Select(player.GetCard).ToArray();
                deck.OnNext();
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BattleStage>()?.UiManager?.IsLoaded == true, 25);
                battle = UnityEngine.Object.FindObjectOfType<BattleStage>();
                if (battle == null || battle.CurrentStage != id || run == runs - 1) break;
                if (run == 0) battle.OnPauseMenuExit();
                else battle.ExitStage(); // Simulate a native scene exit without sending a settlement.
                battle = null;
                string stageHit = "StoryStage" + id + "/StageHit";
                yield return WaitForNativePreview(() =>
                {
                    map = UnityEngine.Object.FindObjectOfType<LocalStoryMap>();
                    Physics.SyncTransforms();
                    return map?.FocusStage == id && StoryMapReceivesInput(StoryMapTarget(map, stageHit));
                }, 16);
                checks[run == 0 ? "storyPauseReturnsWithoutClear" : "orphanRecoveryReturnsWithoutClear"] =
                    map?.FocusStage == id && LocalStoryMenu.Progress(id)?.stars == 0 && ClickStoryMap(map, stageHit);
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>() != null, 10);
                preview = UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>();
            }
            if (!hong) checks["sOrLowerDeck" + id] = cards.Length == 5 && cards.All(card => card != null &&
                card.cardData.Talent <= CARD_TALENT.CARD_TALENT_S);
            if (battle == null || battle.CurrentStage != id) break;
            var expectedArt = Resources.Load<Texture2D>("LocalStoryArt/" + chapter.BattleArt);
            var properties = new MaterialPropertyBlock();
            bool CorrectBackdrop()
            {
                var backdrop = battle.UiManager?.Scene?.GetComponentInChildren<LocalBirchBattleBackdrop>();
                var surface = backdrop?.transform.Find("BattleMap/BirchBattleClearing")?.GetComponent<Renderer>();
                if (expectedArt == null || surface == null || !surface.isVisible) return false;
                surface.GetPropertyBlock(properties);
                return properties.GetTexture("_MainTex") == expectedArt;
            }
            yield return WaitForNativePreview(CorrectBackdrop, 12);
            checks["chapterBattleArt" + id] = CorrectBackdrop();
            if (battleScenes.Add(chapter.BattleArt))
            {
                yield return WaitForNativePreview(() => battle.BattleWaveTime > .85f, 16);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, chapter.BattleArt + ".png"));
                yield return null;
            }
            battle.IsAuto = true;
            TimeManager.SetBattleScale(5);
            yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<UiBattleResultWin>() != null ||
                UnityEngine.Object.FindObjectOfType<UiBattleResultLose>() != null, 50);
            TimeManager.SetBattleScale(1);
            var win = UnityEngine.Object.FindObjectOfType<UiBattleResultWin>();
            battles.Add(new { stage = id, level = cards.Max(card => (uint)card.cardLevel), won = win != null,
                wave = battle.CurrentWave, losses = battle.GetDeadCardCount(), seconds = (int)battle.CurrentTotalWaveTime });
            checks["wonNativeBattle" + id] = win != null;
            if (win == null) break;
            win.SendMessage("OnExitBtn", SendMessageOptions.RequireReceiver);
            if (LocalStoryDialogue.HasScene(id, Episode.FileType.End))
            {
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<EpisodePlayer>()?.dialogContentRoot.activeInHierarchy == true, 12);
                var ending = UnityEngine.Object.FindObjectOfType<EpisodePlayer>();
                checks["endingDialogue" + id] = ending?.dialogContentRoot.activeInHierarchy == true;
                ending?.StopEpisode();
            }
            yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<LocalStoryMap>()?.FocusStage == id, 12);
            map = UnityEngine.Object.FindObjectOfType<LocalStoryMap>();
            checks["returnedToStage" + id] = map != null && map.FocusStage == id;
            if (chapter.Boss)
                checks["recruitmentMatchesStory" + id] = player.cards.Any(card =>
                    card?.cardData?.EvolveFirstAncestor == hero) == (id >= recruitAt);
            if (hong && id == recruitAt) checks["forgeOpensAfterRecruitment"] = LocalStoryMenu.Progress(8661)?.unlocked == true;
            if (map != null) yield return new WaitForSecondsRealtime(.6f);
        }

        foreach (var chapter in route.Where(stage => stage.Boss))
        {
            int boss = chapter.Id;
            checks["bossSweepUnlockedAfterWin" + boss] = LocalStoryMenu.Progress(boss)?.canSweep == true;
            if (!checks["bossSweepUnlockedAfterWin" + boss]) continue;
            var reward = chapter.ReplayReward.Items.ToDictionary(item => item.Id, item => player.GetItemCount((uint)item.Id));
            LocalStoryMap.Open(chapter.Line, chapter);
            string bossNode = "StoryStage" + boss + "/StageHit";
            yield return WaitForNativePreview(() =>
            {
                map = UnityEngine.Object.FindObjectOfType<LocalStoryMap>();
                Physics.SyncTransforms();
                return StoryMapReceivesInput(StoryMapTarget(map, bossNode));
            }, 8);
            checks["bossReopensFromMap" + boss] = ClickStoryMap(map, bossNode);
            yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>() != null, 8);
            checks["bossRematchSkipsIntro" + boss] = UnityEngine.Object.FindObjectOfType<EpisodePlayer>() == null;
            var sweep = UnityEngine.Object.FindObjectOfType<BscEnterStageDialog>()?.coEnterStageNormal;
            checks["sweepButton" + boss] = sweep != null && sweep.goSkipButton1.activeInHierarchy;
            if (checks["sweepButton" + boss])
            {
                yield return null;
                var quota = sweep.coLabelStamina;
                checks["sweepQuotaSeparateFromButtons" + boss] = quota != null && quota.isVisible &&
                    quota.text.Contains(chapter.ShareRepeatRewardLimit ? "今日碎片次数" : "今日扫荡") && !sweep.goSkipTip.activeInHierarchy &&
                    NGUIMath.CalculateRelativeWidgetBounds(sweep.transform, quota.transform, true).min.y >
                    Mathf.Max(NGUIMath.CalculateRelativeWidgetBounds(sweep.transform, sweep.goSkipButton1.transform, false).max.y,
                        NGUIMath.CalculateRelativeWidgetBounds(sweep.transform, sweep.goSkipButton2.transform, false).max.y);
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "story-sweep-" + boss + ".png"));
                yield return new WaitForEndOfFrame();
                sweep.SendMessage("OnSkipBattle", 0, SendMessageOptions.RequireReceiver);
                yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<UiBattleResultSkip>() != null, 8);
                checks["sweepGrantsRewards" + boss] = chapter.ReplayReward.Items.All(item =>
                    player.GetItemCount((uint)item.Id) == reward[item.Id] + item.Count) &&
                    UnityEngine.Object.FindObjectOfType<UiBattleResultSkip>() != null && LocalStoryMenu.Progress(boss).sweepsLeft == 2;
            }
            Dialog.CloseAllSpace();
            yield return new WaitForSecondsRealtime(.7f);
        }
        checks["mainAdventureProgressPreserved"] = originalProgress == player.GetClearStageID(GAME_DIFFICULTY.DIFFICULTY_NORMAL);
        checks["completedAllBattles"] = battles.Count == route.Length;
        bool passed = errors == 0 && checks.Values.All(value => value);
        File.WriteAllText(Path.Combine(folder, previewName + ".json"), LitJson.JsonMapper.ToJson(new { passed, errors, checks, battles }));
        Application.Quit(passed ? 0 : 4);
    }

    private IEnumerator CheckStoryMapLayout(LocalStoryMap map, int firstStage, bool mobile, Dictionary<string, bool> checks)
    {
        var toggle = StoryMapTarget(map, "ChapterToggle/Hit");
        var camera = NGUITools.FindCameraForLayer(map.gameObject.layer);
        Physics.SyncTransforms();
        checks["chapterButtonTopRight"] = ChapterButtonIsTopRight(toggle);
        var pin = StoryMapTarget(map, "StoryStage" + firstStage + "/StageHit")?.parent.Find("StagePin");
        var actor = pin?.Find("ActiveStageActor");
        var number = pin?.Find("Field_indicator_01");
        checks["activeNumberCenteredBelowActor"] = number != null && number.localPosition.x == 0 &&
            number.localPosition.y > 0 && actor != null && actor.localPosition.y > number.localPosition.y;
        checks["mapActorFacesCameraWithoutRootMotion"] = actor != null && actor.childCount > 0 &&
            Quaternion.Angle(actor.GetChild(0).localRotation, Quaternion.Euler(0, 176, 0)) < .1f &&
            actor.GetComponentsInChildren<Animator>().All(animator => !animator.applyRootMotion);
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "chapter-layout-map.png"));
        yield return new WaitForEndOfFrame();
        checks["chapterPagerOpens"] = ClickStoryMap(map, "ChapterToggle/Hit");
        yield return new WaitForSecondsRealtime(.25f);
        Physics.SyncTransforms();
        var next = StoryMapTarget(map, "NextChapters/Hit");
        var sidebar = map.transform.Find("StoryLayout/ChapterDrawer/ChapterList");
        checks["chapterDrawerUnderToggle"] = sidebar != null && toggle != null &&
            camera.WorldToViewportPoint(sidebar.position).y < camera.WorldToViewportPoint(toggle.position).y &&
            camera.WorldToViewportPoint(sidebar.position).x > .6f;
        checks["chapterNextArrowCentered"] = ChapterPageArrowIsCentered(next);
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, "chapter-layout-drawer.png"));
        yield return new WaitForEndOfFrame();
        checks["chapterNextPage"] = ClickStoryMap(map, "NextChapters/Hit");
        yield return new WaitForSecondsRealtime(.25f);
        Physics.SyncTransforms();
        checks["chapterPreviousArrowCentered"] = ChapterPageArrowIsCentered(StoryMapTarget(map, "PreviousChapters/Hit"));
        checks["chapterPreviousPage"] = ClickStoryMap(map, "PreviousChapters/Hit");
        yield return new WaitForSecondsRealtime(.25f);
        Physics.SyncTransforms();
        checks["chapterToggleClosesDrawer"] = ClickStoryMap(map, "ChapterToggle/Hit");
        yield return null;
        if (mobile || !LocalUiScale.Scales(NGUITools.FindInParents<UIRoot>(map.gameObject))) yield break;

        float fullSize = ChapterButtonScreenWidth(toggle, camera);
        foreach (int percent in new[] { 85, 70 })
        {
            LocalUiScale.Instance.Select(percent);
            yield return new WaitForSecondsRealtime(.25f);
            Physics.SyncTransforms();
            float ratio = ChapterButtonScreenWidth(toggle, camera) / fullSize;
            checks["chapterHonorsDensity" + percent] = Mathf.Abs(ratio - percent * .01f) < .014f &&
                ChapterButtonIsTopRight(toggle) && StoryPageFillsViewport(map);
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "chapter-layout-density-" + percent + ".png"));
            yield return new WaitForEndOfFrame();
        }
        LocalUiScale.Instance.Select(100);
        yield return new WaitForSecondsRealtime(.25f);
    }

    private static bool ChapterButtonIsTopRight(Transform hit)
    {
        if (!StoryMapReceivesInput(hit)) return false;
        var camera = NGUITools.FindCameraForLayer(hit.gameObject.layer);
        Vector3 point = camera.WorldToViewportPoint(hit.position);
        var collider = hit.GetComponent<BoxCollider>();
        float top = camera.WorldToScreenPoint(hit.TransformPoint(Vector3.up * collider.size.y * .5f)).y;
        return point.x > .78f && point.y > .8f && Screen.height - top >= 28;
    }

    private static float ChapterButtonScreenWidth(Transform hit, Camera camera)
    {
        if (hit == null) return 0;
        float width = hit.GetComponent<BoxCollider>().size.x;
        return camera.WorldToScreenPoint(hit.TransformPoint(Vector3.right * width)).x -
            camera.WorldToScreenPoint(hit.position).x;
    }

    private static bool ChapterPageArrowIsCentered(Transform hit)
    {
        var arrow = hit?.parent.Find("UI_Btn_Arrow_White");
        return arrow != null && (Vector2)arrow.localPosition == Vector2.zero && (Vector2)hit.localPosition == Vector2.zero &&
            StoryMapReceivesInput(hit);
    }

    private static bool QuickStoryDrag(LocalStoryMap map, int firstStage)
    {
        var start = StoryMapTarget(map, $"StoryStage{firstStage}/StageHit");
        var surface = StoryMapTarget(map, "MapWindow/PanSurface");
        var route = map?.transform.Find("StoryLayout/MapWindow/Route");
        if (start == null || surface == null || route == null || !StoryMapReceivesInput(start)) return false;
        var camera = UICamera.FindCameraForLayer(start.gameObject.layer);
        var previousTouch = UICamera.currentTouch;
        var previousCamera = UICamera.currentCamera;
        var touch = new UICamera.MouseOrTouch { current = start.gameObject, pos = camera.cachedCamera.WorldToScreenPoint(start.position) };
        float initialX = route.localPosition.x;
        try
        {
            UICamera.currentTouch = touch;
            UICamera.currentCamera = camera.cachedCamera;
            camera.ProcessTouch(true, false);
            touch.current = surface.gameObject;
            touch.pos += new Vector2(-280, 0);
            camera.ProcessTouch(false, true);
            return route.localPosition.x < initialX - 1 && !map.GonnaHide &&
                UnityEngine.Object.FindObjectOfType<EpisodePlayer>() == null;
        }
        finally
        {
            UICamera.currentTouch = previousTouch;
            UICamera.currentCamera = previousCamera;
        }
    }
}
