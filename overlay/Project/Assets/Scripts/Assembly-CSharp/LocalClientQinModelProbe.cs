using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTO;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckQinModel()
    {
        foreach (string argument in Environment.GetCommandLineArgs())
            if (argument.StartsWith("-bnsm-qin-output=", StringComparison.Ordinal)) folder = Path.GetFullPath(argument.Substring("-bnsm-qin-output=".Length));
        Directory.CreateDirectory(folder);
        yield return WaitForNativePreview(() => MainController.GetGameSceneController()?.gameSceneType == GAME_SCENE_TYPE.GAME_SCENE_TOWN, 70);
        var checks = new Dictionary<string, bool> { ["enteredGame"] = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Game" };
        if (!checks["enteredGame"]) yield break;
        for (int i = 0; i < 12; i++)
        {
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<NoticeDialog>()) notice.On1();
            foreach (var notice in UnityEngine.Object.FindObjectsOfType<BscChatNoticeDialog>()) notice.DoHide();
            LocalGamePanel.Instance?.CloseNotice(); yield return new WaitForSecondsRealtime(.15f);
        }
        Dialog.CloseAllSpace();
        var player = MonoSingleton<MainClient>.Instance.Player;
        ulong sequence = player.cards.First(card => card.cardData.EvolveFirstAncestor == 20101).cardSeq;
        var prefab = LocalAssetCatalog.Load<GameObject>("Prefabs/Minimi/3DCH2101");
        checks["originalAddressLoadsRefinedModel"] = prefab && prefab.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.name == "QinYijue_Refined";
        var other = LocalAssetCatalog.Load<GameObject>("Prefabs/Minimi/3DCH2163");
        checks["otherQinVersionUnchanged"] = other && other.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.name != "QinYijue_Refined";
        foreach (var sample in new[] { new Vector3(1280,720,100), new Vector3(2340,1080,85) })
        {
            Screen.SetResolution((int)sample.x, (int)sample.y, false); LocalUiScale.Instance?.Select((int)sample.z);
            yield return new WaitForSecondsRealtime(.6f);
            BscCardInfoDialog.DoModal(BscCardInfoDialog.Style.Equip, sequence, new List<ulong> { sequence }, null, null, false, false, true, true);
            yield return WaitForNativePreview(() => UnityEngine.Object.FindObjectOfType<BscCardInfoDialog>()?.coMinimiActor?.GetMinimi() != null, 12);
            yield return WaitForNativePreview(() => {
                var current = UnityEngine.Object.FindObjectOfType<BscCardInfoDialog>()?.coMinimiActor?.GetMinimi();
                var animation = current?.GetComponent<Animator>();
                return animation && animation.GetCurrentAnimatorStateInfo(0).IsName("Start") && !animation.IsInTransition(0);
            }, 12);
            yield return new WaitForSecondsRealtime(.25f);
            var detail = UnityEngine.Object.FindObjectOfType<BscCardInfoDialog>();
            var actor = detail?.coMinimiActor;
            var minimi = actor?.GetMinimi();
            string key = ((int)sample.x).ToString();
            checks["nativePreviewSpawn" + key] = minimi != null;
            if (minimi == null) continue;
            var mesh = minimi.GetComponentInChildren<SkinnedMeshRenderer>();
            checks["nativeRefinedMesh" + key] = mesh.sharedMesh.subMeshCount == 2 && mesh.sharedMesh.triangles.Length / 3 > 6500 && mesh.sharedMesh.triangles.Length / 3 < 12000;
            checks["highResolutionAtlas" + key] = mesh.sharedMaterials[0].mainTexture.width >= 1024;
            checks["skinnedVolumeDetails" + key] = mesh.sharedMaterials.Length == 2 && mesh.sharedMesh.colors.Count(c=>c.a<.25f)>1000;
            checks["original38BonesBound" + key] = mesh.bones.Length == 38 && mesh.bones.All(b => b != null);
            checks["nativeSilkShaderSupported" + key] = mesh.sharedMaterials[0].shader.name == "Local/Models/QinSilk" && mesh.sharedMaterials[0].shader.isSupported;
            checks["fourBoneSkinning" + key] = mesh.quality == SkinQuality.Bone4;
            checks["nativeHitAndVisibilityProperties" + key] = new[] { "_Intensity", "_Color", "_LerpTargetColor", "_LerpValue" }.All(p => mesh.sharedMaterials[0].HasProperty(p));
            var weapon = minimi.attachObject1;
            checks["bladeUsesOriginalSocket" + key] = weapon.goObject && weapon.goObject.transform.parent == weapon.socket1.transform;
            checks["bladeRetainsAuthoredOffset" + key] = weapon.goObject && Vector3.Distance(weapon.goObject.transform.localPosition, weapon.objectPrefab.transform.localPosition) < .001f;
            var animator = minimi.GetComponent<Animator>();
            checks["nativeAnimatorRunning" + key] = animator && animator.runtimeAnimatorController != null && animator.GetCurrentAnimatorClipInfo(0).Length > 0;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "qin-native-" + key + ".png")); yield return new WaitForEndOfFrame();
            if (sample.x == 1280)
            {
                ExportQinGeometry(minimi.gameObject);
                CaptureQinPose(minimi.gameObject, "qin-refined-model.png");
                CaptureQinPose(minimi.gameObject, "qin-refined-closeup.png", true);
            }
            detail.SendMessage("OnMinimiClick", SendMessageOptions.RequireReceiver);
            yield return new WaitForSecondsRealtime(1.1f);
            checks["nativeGestureKeepsMesh" + key] = actor.GetMinimi() == minimi && mesh.sharedMesh.name == "QinYijue_Refined";
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, "qin-gesture-" + key + ".png")); yield return new WaitForEndOfFrame();
            if (sample.x == 1280)
            {
                var original = Resources.Load<GameObject>(LocalQinModelAssets.OriginalPath);
                actor.Dispawn(true); actor.minimiPrefab.Asset = original; actor.Spawn();
                yield return new WaitForSecondsRealtime(1.5f);
                checks["comparisonUsesActualOriginal"] = actor.GetMinimi().GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.vertexCount == 923;
                CaptureQinPose(actor.GetMinimi().gameObject, "qin-original-model.png");
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "qin-original-1280.png")); yield return new WaitForEndOfFrame();
                actor.Dispawn(true); actor.ResetMinimiPrefab(); actor.minimiPrefab.notInResources = false;
                actor.SetMinimiPrefab(LocalQinModelAssets.OriginalPath); actor.Spawn();
                yield return new WaitForSecondsRealtime(1.5f);
                checks["refinementRestoredAfterPoolReuse"] = actor.GetMinimi().GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh.name == "QinYijue_Refined";
            }
            detail.DoHide(); yield return new WaitForSecondsRealtime(.5f);
        }
        File.WriteAllText(Path.Combine(folder, "qin-model-native.json"), LitJson.JsonMapper.ToJson(new { passed = errors == 0 && checks.Values.All(value => value), checks, errors, productionSaveUsed = false, mobileDeviceVerified = false }));
        Application.Quit();
    }

    private void ExportQinGeometry(GameObject root)
    {
        var transforms = root.GetComponentsInChildren<Transform>(true);
        var indices = transforms.Select((t,i) => new {t,i}).ToDictionary(v => v.t, v => v.i);
        double[] V(Vector3 v) => new double[] {v.x,v.y,v.z};
        var nodes = transforms.Select(t => new {name=t.name, parent=t.parent && indices.ContainsKey(t.parent) ? indices[t.parent] : -1,
            position=V(t.localPosition), rotation=new double[] {t.localRotation.x,t.localRotation.y,t.localRotation.z,t.localRotation.w}, scale=V(t.localScale)}).ToArray();
        var meshes = new List<object>();
        var body = root.GetComponentInChildren<SkinnedMeshRenderer>();
        var blade = root.GetComponent<Minimi>().attachObject1.goObject?.transform;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer != body && (blade == null || !renderer.transform.IsChildOf(blade))) continue;
            var skin = renderer as SkinnedMeshRenderer;
            var mesh = skin ? skin.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
            if (!mesh || renderer is ParticleSystemRenderer) continue;
            var parts = new List<object>();
            var colours=mesh.colors;
            for (int sub=0; sub<mesh.subMeshCount; sub++)
            {
                var material = renderer.sharedMaterials[sub];
                int[] indicesForPart=mesh.GetTriangles(sub);
                if(sub==0 && colours.Length==mesh.vertexCount && colours.Any(c=>c.a<.25f))
                {
                    var painted=new List<int>();var raised=new List<int>();
                    for(int t=0;t<indicesForPart.Length;t+=3)
                    {var target=colours[indicesForPart[t]].a<.25f?raised:painted;target.AddRange(indicesForPart.Skip(t).Take(3));}
                    parts.Add(new {name=material.name,texture=material.mainTexture.name,triangles=painted.ToArray(),transparent=false});
                    parts.Add(new {name="QinRaisedDetails",texture="QinDetailWhite",triangles=raised.ToArray(),transparent=false});
                }
                else parts.Add(new {name=material.name, texture=material.mainTexture.name, triangles=indicesForPart, transparent=sub==1});
            }
            meshes.Add(new {name=mesh.name, node=indices[renderer.transform],
                vertices=mesh.vertices.SelectMany(V).ToArray(), normals=mesh.normals.SelectMany(V).ToArray(), uv=mesh.uv.SelectMany(v=>new double[] {v.x,v.y}).ToArray(),
                colors=mesh.colors.SelectMany(v=>new double[] {v.r,v.g,v.b,1}).ToArray(),
                bones=skin ? skin.bones.Select(b=>indices[b]).ToArray() : new int[0],
                joints=skin ? mesh.boneWeights.SelectMany(w=>new[] {w.boneIndex0,w.boneIndex1,w.boneIndex2,w.boneIndex3}).ToArray() : new int[0],
                weights=skin ? mesh.boneWeights.SelectMany(w=>new double[] {w.weight0,w.weight1,w.weight2,w.weight3}).ToArray() : new double[0],
                bindposes=skin ? mesh.bindposes.SelectMany(m=>Enumerable.Range(0,16).Select(i=>(double)m[i])).ToArray() : new double[0], parts});
        }
        File.WriteAllText(Path.Combine(folder,"geometry.json"),LitJson.JsonMapper.ToJson(new {nodes,meshes}));
    }

    private void CaptureQinPose(GameObject root, string filename, bool closeup=false)
    {
        var transforms = root.GetComponentsInChildren<Transform>(true);
        var layers = transforms.Select(t=>t.gameObject.layer).ToArray();
        var renderers = root.GetComponentsInChildren<Renderer>(true).Where(r=>r.enabled && !(r is ParticleSystemRenderer)).ToArray();
        Bounds bounds = renderers[0].bounds;
        foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
        var source = Camera.allCameras.Where(c=>c.enabled && (c.cullingMask & (1<<root.layer)) != 0)
            .OrderBy(c=>Vector3.Distance(c.transform.position,bounds.center)).First();
        Vector3 direction = (source.transform.position-bounds.center).normalized;
        if(closeup)
        {
            var skin=root.GetComponentInChildren<SkinnedMeshRenderer>();
            float height=skin.bounds.size.y;
            bounds=new Bounds(skin.bones[11].position+Vector3.up*height*.075f,Vector3.one*height*.46f);
        }
        var owner = new GameObject("Qin verification portrait camera");
        var texture = new RenderTexture(900,1100,24,RenderTextureFormat.ARGB32) {antiAliasing=4};
        var pixels = new Texture2D(900,1100,TextureFormat.RGB24,false);
        var prior = RenderTexture.active;
        try
        {
            foreach (var t in transforms) t.gameObject.layer=31;
            var camera = owner.AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.11f,.14f,.19f);
            camera.cullingMask=1<<31; camera.orthographic=true; camera.orthographicSize=bounds.extents.y*1.12f;
            camera.nearClipPlane=.001f; camera.farClipPlane=Mathf.Max(100,bounds.size.magnitude*4);
            camera.transform.position=bounds.center+direction*bounds.size.magnitude*1.5f;
            camera.transform.LookAt(bounds.center); camera.targetTexture=texture; camera.Render();
            RenderTexture.active=texture;
            pixels.ReadPixels(new Rect(0,0,900,1100),0,0); pixels.Apply();
            if(pixels.GetPixels32().Where((p,i)=>i%211==0).Select(p=>p.GetHashCode()).Distinct().Take(50).Count()<50)
                throw new InvalidDataException("Qin verification camera captured an empty image: "+filename);
            File.WriteAllBytes(Path.Combine(folder,filename),pixels.EncodeToPNG());
        }
        finally
        {
            for(int i=0;i<transforms.Length;i++)transforms[i].gameObject.layer=layers[i];
            RenderTexture.active=prior; texture.Release();
            UnityEngine.Object.DestroyImmediate(owner); UnityEngine.Object.DestroyImmediate(texture); UnityEngine.Object.DestroyImmediate(pixels);
        }
    }
}
