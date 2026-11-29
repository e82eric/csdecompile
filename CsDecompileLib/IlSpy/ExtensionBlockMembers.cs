using System.Collections.Generic;
using ICSharpCode.Decompiler.TypeSystem;

namespace CsDecompileLib.IlSpy;

// A member declared in a C# 14 extension block is compiled to a static implementation method on the
// enclosing class, and that method is what every caller references. The member as written in the
// block only exists as a declaration, so usages have to be looked up through the implementation.
public static class ExtensionBlockMembers
{
    // The implementation methods behind an extension block member: one for a method, one per accessor
    // for a property. The member can be given as it is declared in the block or as one of its
    // implementation methods. Empty for any other member.
    public static IReadOnlyList<IMethod> GetImplementations(IMember member)
    {
        switch (member)
        {
            case IProperty property:
                return GetAccessorImplementations(property);
            case IMethod method:
                var info = FindInfo(method);
                if (info == null)
                {
                    return new List<IMethod>();
                }

                if (info.Value.ExtensionMember.AccessorOwner is IProperty owner)
                {
                    return GetAccessorImplementations(owner);
                }

                return new List<IMethod> { info.Value.ImplementationMethod };
            default:
                return new List<IMethod>();
        }
    }

    // The member as it is declared in the block (a method, or the property an accessor belongs to),
    // given that member or its implementation method. Any other method is returned unchanged.
    public static IMember GetDeclaredMember(IMethod method)
    {
        var info = FindInfo(method);
        if (info == null)
        {
            return method;
        }

        var extensionMember = info.Value.ExtensionMember;
        return extensionMember.AccessorOwner ?? extensionMember;
    }

    private static IReadOnlyList<IMethod> GetAccessorImplementations(IProperty property)
    {
        var result = new List<IMethod>();
        foreach (var accessor in new[] { property.Getter, property.Setter })
        {
            var implementation = FindInfo(accessor)?.ImplementationMethod;
            if (implementation != null)
            {
                result.Add(implementation);
            }
        }

        return result;
    }

    private static ExtensionMemberInfo? FindInfo(IMethod method)
    {
        if (method?.MemberDefinition is not IMethod definition)
        {
            return null;
        }

        // The implementation is declared in the class itself, the member in a type nested in it
        for (var type = definition.DeclaringTypeDefinition; type != null; type = type.DeclaringTypeDefinition)
        {
            var extensionInfo = type.ExtensionInfo;
            if (extensionInfo == null)
            {
                continue;
            }

            var info = extensionInfo.InfoOfExtensionMember(definition) ??
                       extensionInfo.InfoOfImplementationMember(definition);
            if (info != null)
            {
                return info;
            }
        }

        return null;
    }
}
