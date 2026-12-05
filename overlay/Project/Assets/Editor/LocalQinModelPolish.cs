using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Authored bind-space details, skinned to the existing bones. No new animation rig.
internal static class LocalQinModelPolish
{
    private const string Folder = "Assets/Resources/LocalModels/QinYijue/";
    internal static Mesh AddDetails(Mesh mesh)
    {
        var p=mesh.vertices.ToList(); var n=mesh.normals.ToList(); var uv=mesh.uv.ToList();
        var weights=mesh.boneWeights.ToList(); var colours=Enumerable.Repeat(Color.white,p.Count).ToList();
        var tris=new List<int>();
        var sourcePositions=mesh.vertices; var sourceWeights=mesh.boneWeights;
        BoneWeight Weight(Vector3 position)
        {
            // Nearest authored skin vertex supplies the local bone blend, including hair/cloth bones.
            int best=0; float distance=float.MaxValue;
            var source=sourcePositions;
            for(int i=0;i<source.Length;i++) {float d=(source[i]-position).sqrMagnitude; if(d<distance){distance=d;best=i;}}
            return sourceWeights[best];
        }
        void Tube(Vector3[] controls,float width,float depth,Color colour,int steps=18,int sides=6,bool taper=true)
        {
            int start=p.Count;
            for(int s=0;s<=steps;s++)
            {
                float t=(float)s/steps, x=t*(controls.Length-1); int k=Math.Min((int)x,controls.Length-2); float f=x-k;
                Vector3 a=controls[Math.Max(0,k-1)],b=controls[k],c=controls[k+1],d=controls[Math.Min(controls.Length-1,k+2)];
                Vector3 At(float z)=>.5f*((2*b)+(-a+c)*z+(2*a-5*b+4*c-d)*z*z+(-a+3*b-3*c+d)*z*z*z);
                Vector3 center=At(f); Vector3 tangent=(At(Mathf.Min(1,f+.01f))-At(Mathf.Max(0,f-.01f))).normalized;
                Vector3 axis=Vector3.Cross(tangent,Vector3.up).normalized;
                if(axis.sqrMagnitude<.1f)axis=Vector3.right;
                Vector3 up=Vector3.Cross(tangent,axis).normalized;
                float profile=taper ? Mathf.Max(.035f,Mathf.Pow(Mathf.Max(0,Mathf.Sin(Mathf.PI*t)),.65f)) : 1;
                BoneWeight w=Weight(center);
                for(int j=0;j<sides;j++)
                {
                    float angle=j*Mathf.PI*2/sides; Vector3 normal=(axis*Mathf.Cos(angle)+up*Mathf.Sin(angle)).normalized;
                    p.Add(center+profile*(axis*(Mathf.Cos(angle)*width)+up*(Mathf.Sin(angle)*depth)));
                    n.Add(normal);uv.Add(new Vector2(t,(float)j/sides));weights.Add(w);
                    Color tint=colour*new Color(.78f+.22f*Mathf.Sin(angle)*Mathf.Sin(angle),.78f+.22f*Mathf.Sin(angle)*Mathf.Sin(angle),.78f+.22f*Mathf.Sin(angle)*Mathf.Sin(angle),1);
                    tint.a=0;colours.Add(tint); // Detail marker, not transparency. All body effects still use material slot zero.
                }
            }
            for(int s=0;s<steps;s++)for(int j=0;j<sides;j++)
            {
                int a=start+s*sides+j,b=start+s*sides+(j+1)%sides,c=a+sides,d=b+sides;
                tris.AddRange(new[]{a,b,c,b,d,c});
            }
            for(int j=1;j<sides-1;j++)
            {tris.AddRange(new[]{start,start+j+1,start+j});int end=start+steps*sides;tris.AddRange(new[]{end,end+j,end+j+1});}
        }
        Vector3 V(float x,float y,float z)=>new Vector3(x,y,z);
        // Curved locks follow the ponytail. Keep the fringe clear of narrow parallel geometry at small game scale.
        for(int i=0;i<2;i++)
        {
            float delta=(i-.5f)*2.4f;
            Tube(new[]{V(delta,19,158),V(delta*1.7f,23.7f,145),V(delta*1.8f,25.6f,130),V(delta*1.3f,23.8f,115)},
                1.2f,.7f,new Color(.10f,.12f,.18f),22,8);
        }
        // Layered raven plumes: curved, closed elliptical cross-sections with a raised quill.
        for(int side=-1;side<=1;side+=2)
        {
            Vector3[][] feathers={
                new[]{V(side*14,7,144),V(side*26,9,146),V(side*39,13,150)},
                new[]{V(side*12,14,149),V(side*27,21,158),V(side*39,28,164)},
                new[]{V(side*9,20,153),V(side*22,31,167),V(side*29,42,175)},
                new[]{V(side*6,23,156),V(side*11,36,174),V(side*8,48,180)}
            };
            for(int i=0;i<feathers.Length;i++)
            {
                Tube(feathers[i],3.5f+i*.25f,1.05f,new Color(.075f,.09f,.145f),14,8);
                var quill=feathers[i].Select(v=>v+V(0,-1.15f,.4f)).ToArray();
                Tube(quill,.19f,.18f,new Color(.11f,.16f,.235f),14,5);
            }
        }
        Color gold=new Color(.76f,.53f,.24f);
        // Bevelled piping sits on the existing shoulder plate and collar.
        Tube(new[]{V(11,-4.6f,141.9f),V(19,-4,142.2f),V(30,-.5f,141.8f),V(38.8f,1.5f,140.9f)},.32f,.32f,gold,18,6,false);
        Tube(new[]{V(11,7.9f,142.3f),V(19,7.2f,142.3f),V(30,4.2f,141.6f),V(38.8f,1.5f,140.9f)},.30f,.30f,gold,18,6,false);
        Tube(new[]{V(-8,-3.7f,140),V(0,-4.6f,142.2f),V(8,-3.7f,140)},.28f,.28f,gold,16,6,false);
        // Narrow relief on the centre of the feather collar; its low profile preserves the silhouette.
        Tube(new[]{V(-3.8f,-4.5f,140),V(0,-5.7f,137.7f),V(3.8f,-4.5f,140)},.30f,.30f,gold,14,6,false);
        mesh.SetVertices(p);mesh.SetNormals(n);mesh.SetUVs(0,uv);mesh.SetUVs(1,uv);mesh.SetColors(colours);mesh.boneWeights=weights.ToArray();
        mesh.SetTriangles(mesh.GetTriangles(0).Concat(tris).ToArray(),0);mesh.RecalculateBounds();mesh.RecalculateTangents();
        Debug.Log("QIN_POLISH volume detail triangles="+tris.Count/3);
        return mesh;
    }

    internal static Texture2D Atlas()
    {
        string path=Folder+"QinAtlas-Polished.png";
        var importer=(TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType=TextureImporterType.Default;importer.maxTextureSize=1024;importer.npotScale=TextureImporterNPOTScale.None;
        importer.mipmapEnabled=true;importer.filterMode=FilterMode.Trilinear;importer.anisoLevel=4;
        importer.textureCompression=TextureImporterCompression.CompressedHQ;importer.wrapMode=TextureWrapMode.Clamp;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    internal static Material DetailMaterial(Shader shader)
    {
        string path=Folder+"QinDetailWhite.png";
        if(!File.Exists(path))
        {
            var white=new Texture2D(4,4,TextureFormat.RGBA32,false);white.SetPixels(Enumerable.Repeat(Color.white,16).ToArray());white.Apply();
            File.WriteAllBytes(path,white.EncodeToPNG());UnityEngine.Object.DestroyImmediate(white);AssetDatabase.ImportAsset(path);
        }
        var material=new Material(shader){name="QinRaisedDetails",mainTexture=AssetDatabase.LoadAssetAtPath<Texture2D>(path)};
        material.SetFloat("_Outline",.18f); material.SetFloat("_RimStrength",.10f);
        material.SetShaderPassEnabled("MOUTLINE",false);
        return material;
    }

    internal static void PoseSnapshot(GameObject model)
    {
        // A captured native idle pose avoids resampling a clip with an unrelated preview root rotation.
        var attach=model.GetComponent<Minimi>().attachObject1;
        if(attach.objectPrefab && attach.socket1)
        {var weapon=Utils.MakeGameObject(attach.objectPrefab,attach.socket1.transform);weapon.transform.localScale=Vector3.Scale(weapon.transform.localScale,attach.objectScale);}
        var data=LitJson.JsonMapper.ToObject(File.ReadAllText(Path.GetFullPath(Path.Combine(Application.dataPath,"../../SourceArt/ModelRefinements/QinYijue/idle-pose.json"))));
        var mapped=new Dictionary<int,Transform>{{0,model.transform}};
        var nodes=data["nodes"];
        for(int i=1;i<nodes.Count;i++)
        {
            var node=nodes[i];int parent=(int)node["parent"];
            if(!mapped.TryGetValue(parent,out Transform owner))continue;
            string name=(string)node["name"];
            Transform child=owner.Cast<Transform>().FirstOrDefault(t=>t.name==name);
            if(!child)continue;mapped.Add(i,child);
            float F(string key,int index)=>float.Parse(node[key][index].ToString(),System.Globalization.CultureInfo.InvariantCulture);
            child.localPosition=new Vector3(F("position",0),F("position",1),F("position",2));
            child.localRotation=new Quaternion(F("rotation",0),F("rotation",1),F("rotation",2),F("rotation",3));
            child.localScale=new Vector3(F("scale",0),F("scale",1),F("scale",2));
        }
        foreach(var animator in model.GetComponentsInChildren<Animator>())animator.enabled=false;
    }
}
