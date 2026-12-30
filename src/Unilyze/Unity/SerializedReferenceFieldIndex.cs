using Unilyze.Pipeline;
namespace Unilyze.Unity;

internal static class SerializedReferenceFieldIndex
{
    public static IReadOnlyDictionary<string, HashSet<string>> Build(IReadOnlyList<TypeNodeInfo> types)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var typesBySimpleName = types.ToLookup(TypeIdentity.GetSimpleName, StringComparer.Ordinal);
        foreach (var type in types)
        {
            var hierarchy = GetHierarchy(type, typesBySimpleName);
            if (!hierarchy.Any(IsUnityComponentType))
                continue;

            var typeId = TypeIdentity.GetTypeId(type);
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in hierarchy.SelectMany(t => t.Members))
            {
                if (!IsSerializedField(member) || IsSkippedFieldType(member.Type))
                    continue;
                fields.Add(member.Name);
            }

            if (fields.Count > 0)
                result[typeId] = fields;
        }

        return result;
    }

    // Unity serializes the fields of base classes too, private ones with [SerializeField] included.
    static List<TypeNodeInfo> GetHierarchy(TypeNodeInfo type, ILookup<string, TypeNodeInfo> typesBySimpleName)
    {
        var hierarchy = new List<TypeNodeInfo>();
        for (var current = type; current is not null && !hierarchy.Contains(current); current = FindBase(current, typesBySimpleName))
            hierarchy.Add(current);
        return hierarchy;
    }

    static TypeNodeInfo? FindBase(TypeNodeInfo type, ILookup<string, TypeNodeInfo> typesBySimpleName)
    {
        if (type.BaseType is null)
            return null;

        var arity = TypeNameFormat.CountGenericArity(type.BaseType);
        var baseName = TypeNameFormat.StripGenericArgs(type.BaseType);
        return typesBySimpleName[baseName.Split('.')[^1]]
            .Where(t => t.Kind != "interface" && TypeNameFormat.CountGenericArity(t.Name) == arity
                && $".{TypeIdentity.GetQualifiedName(t)}".EndsWith($".{baseName}", StringComparison.Ordinal))
            .OrderByDescending(t => SharedNamespaceLength(t.Namespace, type.Namespace))
            .ThenByDescending(t => t.Assembly == type.Assembly)
            .FirstOrDefault();
    }

    // A base name without a namespace refers to the nearest enclosing one that declares it.
    static int SharedNamespaceLength(string candidate, string from) =>
        candidate == from || from.StartsWith(candidate + ".", StringComparison.Ordinal) ? candidate.Length + 1 : 0;

    static bool IsUnityComponentType(TypeNodeInfo type)
    {
        var role = UnityContextClassifier.ClassifyRole(type, null, null);
        return role is TypeRole.MonoBehaviour or TypeRole.ScriptableObject;
    }

    static bool IsSerializedField(MemberInfo member)
    {
        if (member.MemberKind != "Field")
            return false;
        if (member.Modifiers.Contains("public"))
            return true;

        return member.Attributes.Any(attr =>
            attr.Name.EndsWith("SerializeField", StringComparison.Ordinal));
    }

    static bool IsSkippedFieldType(string fieldType)
    {
        var simpleName = fieldType.TrimEnd('?').Split('<')[0].Split('.')[^1];
        return simpleName is "GameObject" or "Transform" or "Component";
    }
}
