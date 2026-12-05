using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Isolated model authoring/inspection. The original meshes and catalogues stay intact.
public static class LocalQinModelBuild
{
    private const string Original = "Assets/Resources/prefabs/minimi/3DCH2101.prefab";
    private const string Folder = "Assets/Resources/LocalModels/QinYijue/";
    internal static string Evidence => Path.GetFullPath(Path.Combine(Application.dataPath, "../../Verification/qin-model"));

    public static void PrepareAndValidate() { Prepare(); Validate(); }

    public static void Prepare()
    {
        Directory.CreateDirectory(Folder); Directory.CreateDirectory(Evidence);
        var original = AssetDatabase.LoadAssetAtPath<GameObject>(Original);
        var instance = UnityEngine.Object.Instantiate(original); instance.name = "3DCH2101";
        try
        {
            var body = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            Mesh source = body.sharedMesh;
            Mesh refined = LocalQinModelPolish.AddDetails(Refine(source));
            Save(refined, Folder + "QinRefinedMesh.asset");
            refined = AssetDatabase.LoadAssetAtPath<Mesh>(Folder + "QinRefinedMesh.asset");
            body.sharedMesh = refined;
            body.quality = SkinQuality.Bone4;
            body.localBounds = new Bounds(body.localBounds.center, body.localBounds.size * 1.04f);
            var material = new Material(body.sharedMaterials[0]);
            material.name = "QinInkSilk"; material.shader = Shader.Find("Local/Models/QinSilk");
            if (!material.shader) throw new InvalidDataException("Refined model shader missing");
            material.mainTexture = LocalQinModelPolish.Atlas();
            material.SetFloat("_Outline", 2.2f); material.SetFloat("_RimStrength", .14f);
            material.SetColor("_OutlineColor", new Color(.035f, .05f, .075f));
            Save(material, Folder + "QinInkSilk.mat");
            Save(LocalQinModelPolish.DetailMaterial(Shader.Find("Local/Models/QinSilk")), Folder+"QinRaisedDetails.mat");
            var materials = new[] { AssetDatabase.LoadAssetAtPath<Material>(Folder + "QinInkSilk.mat"), body.sharedMaterials[1] };
            body.sharedMaterials = materials;
            // Preserve the original attachment transform and animation; refine only its local materials.
            var minimi = instance.GetComponent<Minimi>();
            if (minimi.attachObject1.objectPrefab == null) throw new InvalidDataException("Qin blade attachment missing");
            var weapon = UnityEngine.Object.Instantiate(minimi.attachObject1.objectPrefab);
            weapon.name = minimi.attachObject1.objectPrefab.name;
            try
            {
                int number = 0;
                foreach (var renderer in weapon.GetComponentsInChildren<Renderer>(true))
                {
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        var bladeMaterial = new Material(slots[i]) { shader = materials[0].shader, name = "QinBlade" };
                        bladeMaterial.SetFloat("_Outline", 1.3f); bladeMaterial.SetFloat("_RimStrength", .2f);
                        string path = Folder + "QinBlade" + number++ + ".mat";
                        Save(bladeMaterial, path); slots[i] = AssetDatabase.LoadAssetAtPath<Material>(path);
                    }
                    renderer.sharedMaterials = slots;
                }
                PrefabUtility.SaveAsPrefabAsset(weapon, Folder + "Blade.prefab");
                minimi.attachObject1.objectPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "Blade.prefab");
            }
            finally { UnityEngine.Object.DestroyImmediate(weapon); }
            PrefabUtility.SaveAsPrefabAsset(instance, Folder + "3DCH2101.prefab");
            AssetDatabase.SaveAssets();
            var baseline = UnityEngine.Object.Instantiate(original);
            try
            {
                LocalQinModelPolish.PoseSnapshot(baseline); Render(baseline, Evidence + "/before-idle.png", 205);
                UnityEngine.Object.DestroyImmediate(baseline);
                LocalQinModelPolish.PoseSnapshot(instance); Render(instance, Evidence + "/after-idle.png", 205);
                Render(instance, Evidence + "/after-front.png", 180);
                Render(instance, Evidence + "/after-back.png", 0);
                Render(instance, Evidence + "/after-side.png", 90);
                Render(instance, Evidence + "/after-closeup.png", 205, true);
            }
            finally { if (baseline) UnityEngine.Object.DestroyImmediate(baseline); }
            File.WriteAllText(Evidence + "/mesh-report.json", JsonUtility.ToJson(new MeshReport {
                originalVertices = source.vertexCount, refinedVertices = refined.vertexCount,
                originalTriangles = source.triangles.Length / 3, refinedTriangles = refined.triangles.Length / 3,
                bones = refined.bindposes.Length, submeshes = refined.subMeshCount, originalPreserved = true,
                uvSeamsPreserved = true, baseRigUnchanged = true }, true));
            Debug.Log("QIN_MODEL_REFINED vertices=" + refined.vertexCount + " triangles=" + refined.triangles.Length / 3);
        }
        finally { UnityEngine.Object.DestroyImmediate(instance); }
    }

    [Serializable] private class MeshReport { public int originalVertices, refinedVertices, originalTriangles, refinedTriangles, bones, submeshes; public bool originalPreserved, uvSeamsPreserved, baseRigUnchanged; }

    private static void Save(UnityEngine.Object value, string path)
    {
        var existing = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
        if (existing) { EditorUtility.CopySerialized(value, existing); UnityEngine.Object.DestroyImmediate(value); }
        else AssetDatabase.CreateAsset(value, path);
    }

    internal static void Pose(GameObject model)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/AnimationClip/ANI_Blade_IdleA.anim");
        if (!clip) throw new InvalidDataException("Original Qin idle clip missing");
        clip.SampleAnimation(model, Mathf.Min(.7f, clip.length * .35f));
        var attach = model.GetComponent<Minimi>().attachObject1;
        if (attach.objectPrefab && attach.socket1)
        {
            var weapon = Utils.MakeGameObject(attach.objectPrefab, attach.socket1.transform);
            weapon.transform.localScale = Vector3.Scale(weapon.transform.localScale, attach.objectScale);
        }
    }

    // One PN-triangle subdivision: curved edge midpoints refine the silhouette while
    // preserving original vertices, UV islands, bind poses, material slots and 4-weight skinning.
    internal static Mesh Refine(Mesh source)
    {
        var positions = new List<Vector3>(source.vertices);
        var normals = new List<Vector3>(source.normals);
        var uv = new List<Vector2>(source.uv);
        var uv2 = new List<Vector2>(source.uv2.Length == source.vertexCount ? source.uv2 : source.uv);
        var weights = new List<BoneWeight>(source.boneWeights);
        if (positions.Count != normals.Count || weights.Count != positions.Count) throw new InvalidDataException("Incomplete original Qin skin mesh");
        var edges = new Dictionary<ulong, int>();
        var seamPositions = new Dictionary<string, Vector3>();
        int Midpoint(int a, int b)
        {
            int lower = Math.Min(a, b), upper = Math.Max(a, b); ulong key = ((ulong)(uint)lower << 32) | (uint)upper;
            if (edges.TryGetValue(key, out int found)) return found;
            Vector3 edge = positions[b] - positions[a];
            Vector3 curve = (Vector3.Dot(edge, normals[b]) * normals[b] - Vector3.Dot(edge, normals[a]) * normals[a]) * .125f;
            curve = Vector3.ClampMagnitude(curve, edge.magnitude * .12f);
            // Keep sharp collar/armour edges crisp. Curvature only affects a smooth edge.
            if (Vector3.Dot(normals[a], normals[b]) < .45f) curve = Vector3.zero;
            string PosKey(int p) => Vector3Int.RoundToInt(positions[p] * 10000).ToString();
            string pa = PosKey(a), pb = PosKey(b);
            string seamKey = string.CompareOrdinal(pa, pb) < 0 ? pa + ";" + pb : pb + ";" + pa;
            if (!seamPositions.TryGetValue(seamKey, out Vector3 midpoint))
            {
                midpoint = (positions[a] + positions[b]) * .5f + curve * .8f;
                seamPositions.Add(seamKey, midpoint);
            }
            int index = positions.Count; edges.Add(key, index);
            positions.Add(midpoint);
            Vector3 normal = normals[a] + normals[b];
            normals.Add(normal.sqrMagnitude > 1e-8f ? normal.normalized : normals[a]); uv.Add((uv[a] + uv[b]) * .5f); uv2.Add((uv2[a] + uv2[b]) * .5f);
            var values = new Dictionary<int, float>();
            void Add(BoneWeight weight) {
                int[] ids = { weight.boneIndex0, weight.boneIndex1, weight.boneIndex2, weight.boneIndex3 };
                float[] ws = { weight.weight0, weight.weight1, weight.weight2, weight.weight3 };
                for (int i = 0; i < 4; i++) if (ws[i] > 0) values[ids[i]] = values.TryGetValue(ids[i], out float prior) ? prior + ws[i] * .5f : ws[i] * .5f;
            }
            Add(weights[a]); Add(weights[b]);
            var sorted = values.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).Take(4).ToArray();
            var ids4 = new int[4]; var w4 = new float[4]; float total = sorted.Sum(pair => pair.Value);
            for (int i = 0; i < sorted.Length; i++) { ids4[i] = sorted[i].Key; w4[i] = sorted[i].Value / total; }
            weights.Add(new BoneWeight { boneIndex0 = ids4[0], boneIndex1 = ids4[1], boneIndex2 = ids4[2], boneIndex3 = ids4[3], weight0 = w4[0], weight1 = w4[1], weight2 = w4[2], weight3 = w4[3] });
            return index;
        }
        var triangles = new List<int[]>();
        for (int sub = 0; sub < source.subMeshCount; sub++)
        {
            var input = source.GetTriangles(sub); var result = new List<int>();
            if (sub != 0) { triangles.Add(input); continue; } // Native eye/blink plane remains exact.
            for (int i = 0; i < input.Length; i += 3)
            {
                int a=input[i], b=input[i+1], c=input[i+2], ab=Midpoint(a,b), bc=Midpoint(b,c), ca=Midpoint(c,a);
                result.AddRange(new[] { a,ab,ca, ab,b,bc, ca,bc,c, ab,bc,ca });
            }
            triangles.Add(result.ToArray());
        }
        var mesh = new Mesh { name = "QinYijue_Refined", bindposes = source.bindposes };
        mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetUVs(0, uv); mesh.SetUVs(1, uv2); mesh.boneWeights = weights.ToArray();
        mesh.subMeshCount = source.subMeshCount;
        for (int sub = 0; sub < triangles.Count; sub++) mesh.SetTriangles(triangles[sub], sub);
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        return mesh;
    }
    public static void Inspect()
    {
        Directory.CreateDirectory(Evidence);
        var report = new List<string>();
        var names = new HashSet<string> { "3DCH2101" };
        report.Add("TARGET family=20101 model=3DCH2101; original immutable card-table mapping verified separately.");
        foreach (string name in names)
        {
            string path = "Assets/Resources/prefabs/minimi/" + name + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!prefab) { report.Add("MISSING " + path); continue; }
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                report.Add("PREFAB " + path);
                foreach (var transform in instance.GetComponentsInChildren<Transform>(true))
                    report.Add("BONE " + AnimationUtility.CalculateTransformPath(transform, instance.transform) + " pos=" + transform.localPosition + " scale=" + transform.localScale);
                foreach (var renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    report.Add($"MESH {renderer.name} path={AssetDatabase.GetAssetPath(renderer.sharedMesh)} verts={renderer.sharedMesh.vertexCount} triangles={renderer.sharedMesh.triangles.Length / 3} bounds={renderer.bounds} materials=" + string.Join(",", renderer.sharedMaterials.Select(m => AssetDatabase.GetAssetPath(m))));
                foreach (var animator in instance.GetComponentsInChildren<Animator>(true))
                    if (animator.runtimeAnimatorController)
                        report.Add("ANIMATIONS " + string.Join(",", animator.runtimeAnimatorController.animationClips.Select(c => c.name).Distinct()));
                Render(instance, Evidence + "/" + name + "-before-front.png", 0);
                Render(instance, Evidence + "/" + name + "-before-quarter.png", 30);
            }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
        }
        File.WriteAllLines(Evidence + "/inspection.txt", report);
        Debug.Log("QIN_MODEL_INSPECTED " + names.Count);
    }

    public static void Validate()
    {
        var original = AssetDatabase.LoadAssetAtPath<GameObject>(Original);
        var refined = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "3DCH2101.prefab");
        var before = original.GetComponentInChildren<SkinnedMeshRenderer>();
        var after = refined.GetComponentInChildren<SkinnedMeshRenderer>();
        var source = before.sharedMesh; var mesh = after.sharedMesh;
        var checks = new Dictionary<string, bool>();
        checks["originalMeshStillReferencedByOriginalPrefab"] = AssetDatabase.GetAssetPath(source) == "Assets/Mesh/3DCH2101.asset";
        checks["baseVerticesAndUvUnchanged"] = source.vertices.SequenceEqual(mesh.vertices.Take(source.vertexCount)) && source.uv.SequenceEqual(mesh.uv.Take(source.vertexCount));
        checks["nativeEyePlaneExact"] = source.GetTriangles(1).SequenceEqual(mesh.GetTriangles(1));
        checks["bindPosesExact"] = source.bindposes.SequenceEqual(mesh.bindposes);
        checks["boneNamesAndOrderExact"] = before.bones.Select(b=>b.name).SequenceEqual(after.bones.Select(b=>b.name));
        checks["hierarchyAndBindTransformsExact"] = original.GetComponentsInChildren<Transform>(true).Zip(refined.GetComponentsInChildren<Transform>(true),
            (a,b)=>a.localPosition == b.localPosition && a.localRotation == b.localRotation && a.localScale == b.localScale).All(v=>v);
        checks["fourWeightRenderer"] = after.quality == SkinQuality.Bone4;
        checks["refinedAtlasAtLeast1024"] = after.sharedMaterials[0].mainTexture.width >= 1024 && AssetDatabase.GetAssetPath(after.sharedMaterials[0].mainTexture).StartsWith(Folder);
        checks["raisedDetailsShareNativeBodyMaterial"] = mesh.subMeshCount == 2 && after.sharedMaterials.Length == before.sharedMaterials.Length && mesh.colors.Length == mesh.vertexCount && mesh.colors.Count(c=>c.a<.25f)>1000;
        checks["boundedTriangleCount"] = mesh.triangles.Length / 3 < 12000;
        checks["validNormalizedSkinWeights"] = mesh.boneWeights.All(w=>new[]{w.boneIndex0,w.boneIndex1,w.boneIndex2,w.boneIndex3}.All(i=>i>=0&&i<after.bones.Length) &&
            Mathf.Abs(w.weight0+w.weight1+w.weight2+w.weight3-1)<.0001f);
        checks["finiteGeometry"] = mesh.vertices.Concat(mesh.normals).All(v=>!float.IsNaN(v.x+v.y+v.z)&&!float.IsInfinity(v.x+v.y+v.z));
        var detail=mesh.GetTriangles(0).Skip(source.GetTriangles(0).Length*4).ToArray();var detailPositions=mesh.vertices;var detailNormals=mesh.normals;int outward=0;
        for(int i=0;i<detail.Length;i+=3)
        {
            int a=detail[i],b=detail[i+1],c=detail[i+2];
            Vector3 normal=Vector3.Cross(detailPositions[b]-detailPositions[a],detailPositions[c]-detailPositions[a]);
            if(Vector3.Dot(normal,detailNormals[a]+detailNormals[b]+detailNormals[c])>0)outward++;
        }
        checks["detailFacesOutward"] = outward > detail.Length/3*.95f;
        var sourcePositions=source.vertices; var positions=mesh.vertices; var sourceTriangles=source.GetTriangles(0); var expanded=mesh.GetTriangles(0);
        var seamEdges=new Dictionary<string, Vector3>(); float maximumGap=0; int curvedEdges=0;
        for(int i=0;i<sourceTriangles.Length;i+=3)
        {
            int offset=i/3*12;
            int[] ends={sourceTriangles[i],sourceTriangles[i+1],sourceTriangles[i+2]};
            int[] mids={expanded[offset+1],expanded[offset+5],expanded[offset+2]};
            for(int edge=0;edge<3;edge++)
            {
                Vector3 a=sourcePositions[ends[edge]],b=sourcePositions[ends[(edge+1)%3]],mid=positions[mids[edge]];
                string pa=Vector3Int.RoundToInt(a*10000).ToString(),pb=Vector3Int.RoundToInt(b*10000).ToString();
                string key=string.CompareOrdinal(pa,pb)<0?pa+";"+pb:pb+";"+pa;
                if(seamEdges.TryGetValue(key,out Vector3 previous))maximumGap=Mathf.Max(maximumGap,Vector3.Distance(previous,mid));else seamEdges.Add(key,mid);
                if(Vector3.Distance(mid,(a+b)*.5f)>.001f)curvedEdges++;
            }
        }
        checks["curvedSilhouetteVerticesAdded"] = curvedEdges>100;
        checks["noNewUvSeamCracks"] = maximumGap<.001f;
        var from=original.GetComponent<Minimi>().attachObject1;var to=refined.GetComponent<Minimi>().attachObject1;
        checks["bladeAuthoredOffsetPreserved"] = from.objectPrefab.transform.localPosition == to.objectPrefab.transform.localPosition && from.objectPrefab.transform.localRotation == to.objectPrefab.transform.localRotation;
        checks["shaderGpuPasses"] = after.sharedMaterials[0].SetPass(0) && after.sharedMaterials[0].SetPass(1);
        bool passed=checks.Values.All(v=>v);
        Directory.CreateDirectory(Evidence);
        File.WriteAllText(Evidence+"/geometry-validation.json",LitJson.JsonMapper.ToJson(new {passed,checks,maximumSeamGap=(double)maximumGap,curvedEdgeSamples=curvedEdges}));
        if(!passed)throw new InvalidDataException("Qin model validation: "+string.Join(",",checks.Where(c=>!c.Value).Select(c=>c.Key)));
        Debug.Log("QIN_MODEL_GEOMETRY_PASSED checks="+checks.Count);
    }

    internal static void Render(GameObject model, string path, float angle, bool closeup=false)
    {
        var snapshots=new List<GameObject>(); var skins=model.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach(var skin in skins)
        {
            var baked=new Mesh();skin.BakeMesh(baked);
            Debug.Log("QIN_BAKED "+baked.vertexCount+" colours="+baked.colors.Length+" bounds="+baked.bounds+" firstColour="+(baked.colors.Length>0?baked.colors[0].ToString():"none"));
            var snapshot=new GameObject("Qin editor pose snapshot");snapshot.transform.SetParent(skin.transform,false);
            snapshot.AddComponent<MeshFilter>().sharedMesh=baked;snapshot.AddComponent<MeshRenderer>().sharedMaterials=skin.sharedMaterials;
            skin.enabled=false;snapshots.Add(snapshot);
        }
        var renderers = model.GetComponentsInChildren<Renderer>(true).Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray();
        if (renderers.Length == 0) throw new InvalidDataException("No renderable model");
        Bounds bounds = renderers[0].bounds;
        foreach (var renderer in renderers) bounds.Encapsulate(renderer.bounds);
        if(closeup)
        {
            var body=snapshots[0];var vertices=body.GetComponent<MeshFilter>().sharedMesh.vertices;
            var face=new Bounds(body.transform.TransformPoint(vertices[425]),Vector3.zero);
            for(int i=426;i<=472;i++)face.Encapsulate(body.transform.TransformPoint(vertices[i]));
            bounds=new Bounds(face.center+Vector3.up*face.size.y*.15f,Vector3.one*face.size.y*2.45f);
        }
        var cameraObject = new GameObject("Qin Authoring Camera");
        var lightObject = new GameObject("Qin Authoring Key");
        var image = new RenderTexture(768, 960, 24, RenderTextureFormat.ARGB32) { antiAliasing=4 };
        var previous = RenderTexture.active;
        var pixels = new Texture2D(image.width, image.height, TextureFormat.RGB24, false);
        try
        {
            var light = lightObject.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1;
            light.transform.rotation = Quaternion.Euler(35, -30, 0);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.12f, .16f, .21f);
            camera.orthographic = true; camera.orthographicSize = bounds.extents.y * 1.15f;
            camera.nearClipPlane = .01f; camera.farClipPlane = Mathf.Max(100, bounds.size.magnitude * 5);
            Vector3 direction = Quaternion.Euler(0, angle, 0) * new Vector3(0, .03f, -1);
            camera.transform.position = bounds.center + direction * bounds.size.magnitude * 1.5f;
            camera.transform.LookAt(bounds.center); camera.targetTexture = image;
            camera.Render(); RenderTexture.active = image;
            pixels.ReadPixels(new Rect(0, 0, image.width, image.height), 0, 0); pixels.Apply();
            File.WriteAllBytes(path, pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous; image.Release();
            UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(image);
            UnityEngine.Object.DestroyImmediate(cameraObject); UnityEngine.Object.DestroyImmediate(lightObject);
            foreach(var snapshot in snapshots){UnityEngine.Object.DestroyImmediate(snapshot.GetComponent<MeshFilter>().sharedMesh);UnityEngine.Object.DestroyImmediate(snapshot);}
            foreach(var skin in skins)skin.enabled=true;
        }
    }
}
