using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BscTable;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckCosmeticSkin()
    {
        string output = Environment.GetCommandLineArgs().First(a => a.StartsWith("-bnsm-cosmetic-output="));
        Directory.CreateDirectory(folder = Path.GetFullPath(output.Substring("-bnsm-cosmetic-output=".Length)));
        yield return WaitForNativePreview(() => MainController.GetGameSceneController()?.gameSceneType == GAME_SCENE_TYPE.GAME_SCENE_TOWN, 60);
        for (int i = 0; i < 12; i++)
        {
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.On1();
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
            LocalGamePanel.Instance?.CloseNotice();yield return new WaitForSecondsRealtime(.15f);
        }
        Dialog.CloseAllSpace();
        var checks = new Dictionary<string, bool>();
        string skinOption = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-bnsm-cosmetic-skin-id="));
        int skinId = skinOption == null ? 1900060002 : int.Parse(skinOption.Substring("-bnsm-cosmetic-skin-id=".Length));
        var definition = LocalCosmeticSkins.Entries.Single(d => d.Id == skinId);
        string shot = definition.Asset;
        var player = MonoSingleton<MainClient>.Instance.Player;
        var card = player.cards.Where(c => c.cardData.EvolveFirstAncestor == definition.AncestorId).OrderByDescending(c => c.cardData.Rank).First();
        ulong sequence = card.cardSeq; int points = card.GetBattlePoint(false);
        uint cash = player.gameInfo.coinInfo.cashPoint;
        string originalArt = definition.AncestorId switch {
            50301 => "CardSm_DBS_0058_", 30161 => "CardSm_NEW_0047_", 20201 => "CardSm_NEW_0058_",
            _ => throw new InvalidOperationException("Unknown cosmetic test family: " + definition.AncestorId)
        };
        checks["originalCharacterUnchanged"] = card.cardSkinId == 0 && card.cardData.CardSmall.StartsWith(originalArt, StringComparison.Ordinal);
        checks["noGlobalPortraitReplacement"] = LocalDataMods.PortraitFor(card.cardData.Id) == null && LocalRegisteredCards.CardFacePath(card.cardData, 0) == null;
        foreach (var sample in new[] { new Vector3(1280, 720, 100), new Vector3(1024, 768, 85), new Vector3(2340, 1080, 85) })
        {
            Screen.SetResolution((int)sample.x, (int)sample.y, false); LocalUiScale.Instance?.Select((int)sample.z);
            yield return new WaitForSecondsRealtime(.6f);
            BscCardSkinShopDialog.DoModal();yield return new WaitForSecondsRealtime(.7f);
            var shop = UnityEngine.Object.FindObjectOfType<BscCardSkinShopDialog>();
            var offer = shop?.cardSkinShopitemDataList.Find(item => item.cardSkinId == definition.Id);
            string key = ((int)sample.x).ToString();
            checks["nativeShopOffer" + key] = offer != null;
            if (offer == null) continue;
            shop.OnItemSelect(offer);shop.SendMessage("OnIllustBtnClick", SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.6f);
            checks["shopCorrectSkinArt" + key] = shop.illustTexture.mainTexture?.name == definition.Asset && shop.illustTexture.uvRect == definition.Shop;
            checks["ownFamilyPrice" + key] = Singleton<DataTable>.Instance.GetCardSkinData(definition.Id).SellPrice == definition.Price;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, shot + "-shop-" + key + ".png")); yield return new WaitForEndOfFrame();
            if (sample.x == 1280)
            {
                checks["purchaseNativeHit"] = SkinClick(shop.buyEnableGo.transform);
                float until = Time.realtimeSinceStartup + 15;
                while (!player.HaveCardSkinItemInInventory(definition.Id) && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.1f);
                checks["purchaseExactCostAndOwnership"] = player.HaveCardSkinItemInInventory(definition.Id) && player.gameInfo.coinInfo.cashPoint == cash - definition.Price;
                checks["purchaseDoesNotAutoWear"] = player.GetCard(sequence).cardSkinId == 0;
                foreach (var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.DoHide();
            }
            shop.DoHide();yield return new WaitForSecondsRealtime(.5f);
            BscCardInfoDialog.DoModal(BscCardInfoDialog.Style.Equip, sequence, new List<ulong> { sequence }, null, null, false, false, true, true);
            yield return new WaitForSecondsRealtime(.7f);
            var detail = UnityEngine.Object.FindObjectOfType<BscCardInfoDialog>();
            detail?.SendMessage("OnCardSkinTabClick", SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(.6f);
            var panel = detail?.coCardSkin;
            checks["originalAndOwnedBothSelectable" + key] = panel != null && panel.cardSkinDataList.Any(x => x.cardSkinId == 0) && panel.cardSkinDataList.Any(x => x.cardSkinId == definition.Id);
            if (panel == null) continue;
            var unownedAlternates = LocalCosmeticSkins.Entries.Where(entry => entry.AncestorId == definition.AncestorId && !player.HaveCardSkinItemInInventory(entry.Id));
            checks["unownedSameCardSkinsHidden" + key] = unownedAlternates.All(entry => panel.cardSkinDataList.All(item => item.cardSkinId != entry.Id));
            panel.OnCardSkinItemSelect(panel.cardSkinDataList.First(x => x.cardSkinId == definition.Id));yield return new WaitForSecondsRealtime(.4f);
            if (player.GetCard(sequence).cardSkinId == 0)
            {
                checks["wearNativeHit" + key] = SkinClick(panel.changeSkinBtn.transform);
                float until = Time.realtimeSinceStartup + 12;
                while (player.GetCard(sequence).cardSkinId != definition.Id && Time.realtimeSinceStartup < until) yield return new WaitForSecondsRealtime(.1f);
                yield return new WaitForSecondsRealtime(.6f);
            }
            checks["wornSkinAndAttributes" + key] = player.GetCard(sequence).cardSkinId == definition.Id && player.GetCard(sequence).GetBattlePoint(false) == points;
            checks["halfPortrait" + key] = detail.coTextureMain.mainTexture?.name == definition.Asset;
            var thumb = panel.cardSkinOC.GetCom<BscCommonThumbnail>()?.coCardThumb.GetCom<CardFrame>()?.coSpriteIllust;
            checks["faceAvatar" + key] = thumb?.atlas?.GetSprite(definition.Asset)?.outer == definition.Avatar;
            checks["faceNotCoveredByLegacyGlow" + key] = panel.cardSkinOC.transform.parent.Find("FX/FX_Card")?.gameObject.activeSelf == false;
            checks["faceNotCoveredBySelectionFlash" + key] = panel.cardSkinOC.transform.parent.Find("FX/Selected/Fx_2")?.gameObject.activeSelf == false;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, shot + "-worn-" + key + ".png")); yield return new WaitForEndOfFrame();
            detail.SendMessage("OnFullCard", SendMessageOptions.RequireReceiver);yield return new WaitForSecondsRealtime(.6f);
            var full = UnityEngine.Object.FindObjectOfType<BscFullCard>();
            checks["fullArtAndCredit" + key] = full?.coTexture.mainTexture?.name == definition.Asset && full.coTexture.shader.name == "Unlit/Transparent Colored" && full.coLabelIllustrator.text.Contains("QingMo");
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, shot + "-viewer-" + key + ".png")); yield return new WaitForEndOfFrame();
            full?.DoHide();yield return new WaitForSecondsRealtime(.4f);
            if (sample.x == 1280)
            {
                detail.DoHide();yield return new WaitForSecondsRealtime(.5f);
                BscEventMissionPopup.ReopenFivefoldChallenge(8699);yield return new WaitForSecondsRealtime(1.8f);
                var events = UnityEngine.Object.FindObjectOfType<BscEventMissionPopup>();
                var trial = events?.GetComponentInChildren<LocalFivefoldPanel>();
                var enter = trial?.GetComponentsInChildren<UIEventListener>().FirstOrDefault(c => c.name == "EnterTrial");
                checks["nativeTrialEntry"] = enter != null && SkinClick(enter.transform);
                yield return new WaitForSecondsRealtime(1);
                var preview = UnityEngine.Object.FindObjectOfType<BscEnterStageNormal>();
                if (preview != null) preview.SendMessage("OnEnterDeck", SendMessageOptions.RequireReceiver);
                yield return new WaitForSecondsRealtime(.9f);
                var deck = UnityEngine.Object.FindObjectOfType<BscDeckDialog>();
                checks["nativeDeckOpened"] = deck != null;
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, shot + "-deck.png"));yield return new WaitForEndOfFrame();
                if (deck != null) deck.OnNext();
                var combat = new Dictionary<string, object>();
                yield return ExitProbeWaitBattle(combat, "skin", GAME_MODE.MODE_NORMAL);
                if (exitProbeBattle != null)
                {
                    yield return new WaitForSecondsRealtime(2);
                    var art = UnityEngine.Object.FindObjectsOfType<UiActCard>().FirstOrDefault(c => c.cardImage?.mainTexture?.name == definition.Asset);
                    checks["actualCombatUsesWornPortrait"] = art != null && art.cardImageFull.mainTexture?.name == definition.Asset;
                    checks["combatRgbaShader"] = art != null && !art.cardImage.shader.name.StartsWith("DTO-Raw/");
                    if (art != null)
                    {
                        art.SendMessage("ImageDeath", true, SendMessageOptions.RequireReceiver);
                        checks["combatDeathUsesRgbaGray"] = art.cardImage.shader.name == "DTO-DISCOLOR/Grayscale" && art.cardImageFull.shader.name == "DTO-DISCOLOR/Grayscale";
                        art.SendMessage("ImageDeath", false, SendMessageOptions.RequireReceiver);
                        checks["combatAliveRestoresRgba"] = art.cardImage.shader.name == "Unlit/Transparent Colored" && art.cardImageFull.shader.name == "Unlit/Transparent Colored";
                    }
                    ScreenCapture.CaptureScreenshot(Path.Combine(folder, shot + "-combat.png"));yield return new WaitForSecondsRealtime(.3f);
                    yield return ExitProbeReturn(combat, "skin");
                }
                foreach (var check in combat) checks[check.Key] = check.Value is bool && (bool)check.Value;
                Dialog.CloseAllSpace();
                BscCardInfoDialog.DoModal(BscCardInfoDialog.Style.Equip, sequence, new List<ulong> { sequence }, null, null, false, false, true, true);
                yield return new WaitForSecondsRealtime(.7f);
                detail = UnityEngine.Object.FindObjectOfType<BscCardInfoDialog>();
                detail.SendMessage("OnCardSkinTabClick", SendMessageOptions.RequireReceiver);yield return new WaitForSecondsRealtime(.6f);
                panel = detail.coCardSkin;
                checks["combatReturnKeepsOwnedSkin"] = player.GetCard(sequence).cardSkinId == definition.Id;
            }
            panel.OnCardSkinItemSelect(panel.cardSkinDataList.First(x => x.cardSkinId == 0));yield return new WaitForSecondsRealtime(.3f);
            checks["originalPreview" + key] = detail.coTextureMain.mainTexture?.name != definition.Asset;
            checks["restoreNativeHit" + key] = SkinClick(panel.changeSkinBtn.transform);
            float restoreUntil = Time.realtimeSinceStartup + 12;
            while (player.GetCard(sequence).cardSkinId != 0 && Time.realtimeSinceStartup < restoreUntil) yield return new WaitForSecondsRealtime(.1f);
            yield return new WaitForSecondsRealtime(.5f);
            checks["restoredWithoutLosingPurchase" + key] = player.GetCard(sequence).cardSkinId == 0 && player.HaveCardSkinItemInInventory(definition.Id) && player.GetCard(sequence).GetBattlePoint(false) == points;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, shot + "-original-" + key + ".png")); yield return new WaitForEndOfFrame();
            detail.DoHide();yield return new WaitForSecondsRealtime(.5f);
        }
        checks["onlyChargedOnce"] = player.gameInfo.coinInfo.cashPoint == cash - definition.Price;
        checks["finalOriginalAppearance"] = player.GetCard(sequence).cardSkinId == 0;
        File.WriteAllText(Path.Combine(folder, "cosmetic-skin-native.json"), LitJson.JsonMapper.ToJson(new { passed = errors == 0 && checks.Values.All(v => v), errors = errors, checks = checks, cardSequence = sequence, skinId = definition.Id }));
        Application.Quit();
    }
}
