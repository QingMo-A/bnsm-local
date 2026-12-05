extern alias game;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using ProtoBuf;

// Capture the released v5 behaviour before replacing its implementation. The
// resulting declarative rows are compared with the new runtime in regression.
internal static class DataModFields
{
    internal static IEnumerable<object> Fields(object value, string prefix = "")
    {
        foreach (var member in value.GetType().GetMembers(BindingFlags.Public | BindingFlags.Instance)
            .Where(member => member.GetCustomAttribute<ProtoMemberAttribute>() != null).OrderBy(member => member.Name, StringComparer.Ordinal))
        {
            if (prefix == "" && member.Name is "Id" or "CardId" or "SkillEnchantGroupID") continue;
            object? field = member is FieldInfo f ? f.GetValue(value) : ((PropertyInfo)member).GetValue(value);
            string path = prefix + member.Name;
            string Scalar(object? item) => item is IFormattable number ? number.ToString(null, CultureInfo.InvariantCulture) : item?.ToString() ?? "";
            if (field is IList list)
            {
                Type element = member is FieldInfo fi ? fi.FieldType.GetGenericArguments()[0] : ((PropertyInfo)member).PropertyType.GetGenericArguments()[0];
                if (element == typeof(string) || element.IsPrimitive || element.IsEnum)
                    yield return new { Path = path, Values = list.Cast<object>().Select(Scalar).ToArray() };
                else for (int i = 0; i < list.Count; i++)
                    foreach (object child in Fields(list[i]!, path + "[" + i + "].")) yield return child;
            }
            else yield return new { Path = path, Value = Scalar(field) };
        }
    }
}
