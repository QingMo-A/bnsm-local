using Mono.Cecil;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

if(args[0]=="--audit"){AttributeAudit.Run(args[1]);return;}
string root=Path.GetFullPath(args[0]);
string output=Path.Combine(root,"Research/AndroidInProcess/Compatibility/obj/Isolated");Directory.CreateDirectory(output);
var renames=new Dictionary<string,string>{{"Assembly-CSharp","Bnsm.ServerGameModel"},{"UnityEngine","Bnsm.ServerLegacyEngine"}};
var report=new List<object>();
foreach(var item in new[]{("ServerBuildSource/build/Assembly-CSharp.dll","Bnsm.ServerGameModel"),("ServerBuildSource/references/Managed/UnityEngine.dll","Bnsm.ServerLegacyEngine")})
{
    string input=Path.Combine(root,item.Item1);using var assembly=AssemblyDefinition.ReadAssembly(input);
    string original=assembly.Name.Name;assembly.Name.Name=item.Item2;assembly.MainModule.Name=item.Item2+".dll";
    foreach(var reference in assembly.MainModule.AssemblyReferences)if(renames.TryGetValue(reference.Name,out var replacement))reference.Name=replacement;
    string target=Path.Combine(output,item.Item2+".dll");assembly.Write(target);
    report.Add(new{source=item.Item1,sourceSha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(input))),original,isolated=item.Item2,references=assembly.MainModule.AssemblyReferences.Select(x=>x.Name).ToArray()});
}
File.WriteAllText(Path.Combine(output,"isolation.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
string corePath=Path.Combine(root,"Research/AndroidInProcess/Compatibility/bin/Release/netstandard2.1/Bnsm.ServerCore.UnityResearch.dll");
if(File.Exists(corePath)&&!args.Contains("--bootstrap"))
{
    var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(output);resolver.AddSearchDirectory(Path.Combine(root,"ServerBuildSource/references/Managed"));resolver.AddSearchDirectory(Path.Combine(root,"Project/Assets/Plugins"));
    using var model=AssemblyDefinition.ReadAssembly(Path.Combine(output,"Bnsm.ServerGameModel.dll"),new ReaderParameters{AssemblyResolver=resolver,InMemory=true});
    using var core=AssemblyDefinition.ReadAssembly(corePath);
    var trimmed=new ModelPruner(model.MainModule).Prune(core.MainModule);
    model.Write(Path.Combine(output,"Bnsm.ServerGameModel.dll"));
    File.WriteAllText(Path.Combine(output,"model-closure.json"),JsonSerializer.Serialize(trimmed));Console.WriteLine(JsonSerializer.Serialize(trimmed));
}
// Reflection needs data fields, accessors and constructors. Keep unrelated
// recovered client UI methods available for the linker to remove normally.
using(var model=AssemblyDefinition.ReadAssembly(Path.Combine(output,"Bnsm.ServerGameModel.dll")))
{
    var assembly=new XElement("assembly",new XAttribute("fullname","Bnsm.ServerGameModel"));
    foreach(var type in model.MainModule.Types.Where(t=>t.Namespace is "BscTable" or "USER_PACKET"))
    {
        var node=new XElement("type",new XAttribute("fullname",type.FullName),new XAttribute("preserve","fields"));
        foreach(var name in type.Methods.Where(m=>m.IsConstructor||m.IsGetter||m.IsSetter||m.CustomAttributes.Any(a=>a.AttributeType.Namespace=="ProtoBuf")).Select(m=>m.Name).Distinct())node.Add(new XElement("method",new XAttribute("name",name)));
        assembly.Add(node);
    }
    var link=new XElement("linker",assembly,
        new XElement("assembly",new XAttribute("fullname","Bnsm.ServerCore.UnityResearch"),new XAttribute("preserve","all")),
        new XElement("assembly",new XAttribute("fullname","protobuf-net"),new XAttribute("preserve","all")),
        new XElement("assembly",new XAttribute("fullname","System.Text.Json"),new XAttribute("preserve","all")),
        new XElement("assembly",new XAttribute("fullname","System.Text.Encodings.Web"),new XAttribute("preserve","all")));
    new XDocument(link).Save(Path.Combine(output,"link.xml"));
}
Console.WriteLine(JsonSerializer.Serialize(report));
