using Mono.Cecil;
using System.Text.Json;
internal static class AttributeAudit
{
    public static void Run(string directory)
    {
        var resolver=new DefaultAssemblyResolver();resolver.AddSearchDirectory(directory);var problems=new List<object>();
        void Check(ICustomAttributeProvider provider,string owner)
        {
            foreach(var a in provider.CustomAttributes)foreach(var named in a.Properties)
            {
                TypeDefinition? type=null;try{type=a.AttributeType.Resolve();}catch(Exception e){problems.Add(new{owner,attribute=a.AttributeType.FullName,property=named.Name,error=e.Message});continue;}
                bool found=false;while(type!=null){if(type.Properties.Any(p=>p.Name==named.Name)){found=true;break;}try{type=type.BaseType?.Resolve();}catch{break;}}
                if(!found)problems.Add(new{owner,attribute=a.AttributeType.FullName,property=named.Name,error="missing named property"});
            }
        }
        void Type(TypeDefinition t){Check(t,t.FullName);foreach(var f in t.Fields)Check(f,f.FullName);foreach(var p in t.Properties)Check(p,p.FullName);foreach(var m in t.Methods){Check(m,m.FullName);foreach(var p in m.Parameters)Check(p,m.FullName+"/"+p.Name);}foreach(var n in t.NestedTypes)Type(n);}
        foreach(var file in Directory.GetFiles(directory,"*.dll")){using var a=AssemblyDefinition.ReadAssembly(file,new ReaderParameters{AssemblyResolver=resolver});Check(a,a.Name.Name);Check(a.MainModule,a.Name.Name);foreach(var t in a.MainModule.Types)Type(t);}
        Console.WriteLine(JsonSerializer.Serialize(problems));
    }
}
