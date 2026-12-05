using Mono.Cecil;
using Mono.Cecil.Cil;

// Research data-model closure: preserve original serialized fields/accessors and
// actual server call targets, not the unrelated recovered game's UI/updater.
internal sealed class ModelPruner
{
    private readonly ModuleDefinition model;
    private readonly Dictionary<string,TypeDefinition> all;
    private readonly HashSet<TypeDefinition> types=new();
    private readonly HashSet<MethodDefinition> methods=new();
    private readonly HashSet<FieldDefinition> fields=new();
    private readonly Queue<MethodDefinition> pending=new();
    private readonly HashSet<TypeDefinition> roots=new();
    public ModelPruner(ModuleDefinition model){this.model=model;all=Flatten(model.Types).ToDictionary(x=>x.FullName);}
    private static IEnumerable<TypeDefinition> Flatten(IEnumerable<TypeDefinition> source){foreach(var t in source){yield return t;foreach(var n in Flatten(t.NestedTypes))yield return n;}}
    private TypeDefinition? Local(TypeReference? reference)
    {
        if(reference==null||reference is GenericParameter)return null;
        reference=reference.GetElementType();
        string? assembly=reference.Scope is AssemblyNameReference a?a.Name:reference.Scope is ModuleDefinition m?m.Assembly.Name.Name:null;
        return assembly==model.Assembly.Name.Name&&all.TryGetValue(reference.FullName,out var found)?found:null;
    }
    private void Type(TypeReference? reference)
    {
        if(reference==null)return;
        if(reference is GenericInstanceType generic)foreach(var arg in generic.GenericArguments)Type(arg);
        if(reference is TypeSpecification spec)Type(spec.ElementType);
        var t=Local(reference);if(t==null||!types.Add(t))return;
        if(t.DeclaringType!=null)Type(t.DeclaringType);Type(t.BaseType);Attrs(t);
        foreach(var i in t.Interfaces)Type(i.InterfaceType);
        foreach(var p in t.GenericParameters)foreach(var c in p.Constraints)Type(c.ConstraintType);
        if(t.IsValueType||t.IsEnum||roots.Contains(t))foreach(var f in t.Fields)Field(f);
        // A retained type may be supplied to a generic new() constraint even
        // when the constructor is not a direct IL call target.
        foreach(var ctor in t.Methods.Where(m=>m.IsConstructor&&m.Parameters.Count==0))Method(ctor);
        if(t.HasInterfaces)foreach(var m in t.Methods.Where(m=>m.IsVirtual))Method(m);
    }
    private void Arg(CustomAttributeArgument arg){Type(arg.Type);if(arg.Value is TypeReference t)Type(t);else if(arg.Value is CustomAttributeArgument[] list)foreach(var a in list)Arg(a);}
    private void Attrs(ICustomAttributeProvider value)
    {
        if(!value.HasCustomAttributes)return;
        foreach(var a in value.CustomAttributes){Method(a.Constructor);foreach(var x in a.ConstructorArguments)Arg(x);foreach(var x in a.Fields)Arg(x.Argument);foreach(var x in a.Properties)Arg(x.Argument);
            var owner=Local(a.AttributeType);if(owner!=null){foreach(var x in a.Fields){var f=owner.Fields.FirstOrDefault(f=>f.Name==x.Name);if(f!=null)Field(f);}foreach(var x in a.Properties){var p=owner.Properties.FirstOrDefault(p=>p.Name==x.Name);if(p?.GetMethod!=null)Method(p.GetMethod);if(p?.SetMethod!=null)Method(p.SetMethod);}}
        }
    }
    private void Field(FieldReference reference)
    {
        Type(reference.DeclaringType);Type(reference.FieldType);
        var type=Local(reference.DeclaringType);if(type==null)return;
        var field=type.Fields.FirstOrDefault(x=>x.Name==reference.Name);if(field==null||!fields.Add(field))return;Attrs(field);
    }
    private bool Derives(TypeDefinition child,TypeDefinition parent)
    {
        for(var next=Local(child.BaseType);next!=null;next=Local(next.BaseType))if(next==parent)return true;return false;
    }
    private void Method(MethodReference reference)
    {
        if(reference is GenericInstanceMethod generic){foreach(var arg in generic.GenericArguments)Type(arg);reference=generic.ElementMethod;}
        Type(reference.DeclaringType);Type(reference.ReturnType);foreach(var p in reference.Parameters)Type(p.ParameterType);
        var type=Local(reference.DeclaringType);if(type==null)return;
        MethodDefinition? method=reference as MethodDefinition;
        if(method==null){try{var resolved=reference.Resolve();if(resolved!=null&&all.TryGetValue(resolved.DeclaringType.FullName,out var owner))method=owner.Methods.FirstOrDefault(x=>x.MetadataToken==resolved.MetadataToken);}catch(AssemblyResolutionException){}}
        method??=type.Methods.FirstOrDefault(x=>x.Name==reference.Name&&x.Parameters.Count==reference.Parameters.Count&&x.GenericParameters.Count==reference.GenericParameters.Count);
        if(method==null||!methods.Add(method))return;pending.Enqueue(method);
        if(method.IsVirtual)foreach(var child in all.Values.Where(x=>Derives(x,type)))foreach(var m in child.Methods.Where(m=>m.IsVirtual&&m.Name==method.Name&&m.Parameters.Count==method.Parameters.Count))Method(m);
    }
    public object Prune(ModuleDefinition core)
    {
        foreach(var t in all.Values.Where(t=>t.Namespace is "BscTable" or "USER_PACKET"))roots.Add(t);
        foreach(var t in roots)
        {
            Type(t);foreach(var m in t.Methods.Where(m=>m.IsConstructor||m.CustomAttributes.Any(a=>a.AttributeType.Namespace=="ProtoBuf")))Method(m);
            foreach(var p in t.Properties.Where(p=>p.CustomAttributes.Any(a=>a.AttributeType.FullName=="ProtoBuf.ProtoMemberAttribute"))){if(p.GetMethod!=null)Method(p.GetMethod);if(p.SetMethod!=null)Method(p.SetMethod);}
        }
        foreach(var t in core.GetTypeReferences())Type(t);
        foreach(var member in core.GetMemberReferences()){if(member is MethodReference m)Method(m);else if(member is FieldReference f)Field(f);}
        while(pending.Count>0)
        {
            var m=pending.Dequeue();Attrs(m);foreach(var p in m.Parameters)Attrs(p);foreach(var o in m.Overrides)Method(o);
            if(!m.HasBody)continue;foreach(var v in m.Body.Variables)Type(v.VariableType);foreach(var e in m.Body.ExceptionHandlers)Type(e.CatchType);
            foreach(var i in m.Body.Instructions){if(i.Operand is MethodReference call)Method(call);else if(i.Operand is FieldReference field)Field(field);else if(i.Operand is TypeReference t)Type(t);}
        }
        int before=all.Count;
        void Trim(Mono.Collections.Generic.Collection<TypeDefinition> list)
        {
            for(int i=list.Count-1;i>=0;i--){var t=list[i];if(t.Name=="<Module>")continue;if(!types.Contains(t)){list.RemoveAt(i);continue;}
                for(int j=t.Methods.Count-1;j>=0;j--)if(!methods.Contains(t.Methods[j]))t.Methods.RemoveAt(j);
                for(int j=t.Fields.Count-1;j>=0;j--)if(!fields.Contains(t.Fields[j]))t.Fields.RemoveAt(j);
                for(int j=t.Properties.Count-1;j>=0;j--){var p=t.Properties[j];if(p.GetMethod!=null&&!methods.Contains(p.GetMethod))p.GetMethod=null;if(p.SetMethod!=null&&!methods.Contains(p.SetMethod))p.SetMethod=null;if(p.GetMethod==null&&p.SetMethod==null)t.Properties.RemoveAt(j);}
                t.Events.Clear();Trim(t.NestedTypes);
            }
        }
        Trim(model.Types);
        var references=new HashSet<string>();
        void Reference(TypeReference? t){if(t==null||t is GenericParameter)return;if(t.Scope is AssemblyNameReference a)references.Add(a.Name);if(t is GenericInstanceType g)foreach(var x in g.GenericArguments)Reference(x);if(t is TypeSpecification s)Reference(s.ElementType);}
        void RefMethod(MethodReference m){Reference(m.DeclaringType);Reference(m.ReturnType);foreach(var p in m.Parameters)Reference(p.ParameterType);if(m is GenericInstanceMethod g)foreach(var x in g.GenericArguments)Reference(x);}
        void RefAttrs(ICustomAttributeProvider p){foreach(var a in p.CustomAttributes){RefMethod(a.Constructor);}}
        RefAttrs(model.Assembly);RefAttrs(model);
        foreach(var t in Flatten(model.Types))
        {
            Reference(t.BaseType);RefAttrs(t);foreach(var i in t.Interfaces)Reference(i.InterfaceType);
            foreach(var f in t.Fields){Reference(f.FieldType);RefAttrs(f);}
            foreach(var p in t.Properties){Reference(p.PropertyType);RefAttrs(p);}
            foreach(var m in t.Methods){RefMethod(m);RefAttrs(m);foreach(var o in m.Overrides)RefMethod(o);foreach(var p in m.Parameters)RefAttrs(p);
                if(!m.HasBody)continue;foreach(var v in m.Body.Variables)Reference(v.VariableType);foreach(var e in m.Body.ExceptionHandlers)Reference(e.CatchType);
                foreach(var i in m.Body.Instructions){if(i.Operand is MethodReference call)RefMethod(call);else if(i.Operand is FieldReference f){Reference(f.DeclaringType);Reference(f.FieldType);}else if(i.Operand is TypeReference r)Reference(r);}
            }
        }
        for(int i=model.AssemblyReferences.Count-1;i>=0;i--)if(!references.Contains(model.AssemblyReferences[i].Name))model.AssemblyReferences.RemoveAt(i);
        return new{originalTypes=before,retainedTypes=types.Count,retainedMethods=methods.Count,retainedFields=fields.Count,references=model.AssemblyReferences.Select(x=>x.Name).ToArray()};
    }
}
