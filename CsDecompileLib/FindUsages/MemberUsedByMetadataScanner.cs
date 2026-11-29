using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using CsDecompileLib.IlSpy;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using GenericContext = ICSharpCode.Decompiler.TypeSystem.GenericContext;

namespace CsDecompileLib.FindUsages;

public class MemberUsedByMetadataScanner : IMetadataUsagesScanner<IMember>
{
    private readonly AnalyzerScope _analyzerScope;
    const GetMemberOptions Options = GetMemberOptions.IgnoreInheritedMembers | GetMemberOptions.ReturnMemberDefinitions;

    public MemberUsedByMetadataScanner(AnalyzerScope analyzerScope)
    {
        _analyzerScope = analyzerScope;
    }

    public IEnumerable<ITypeDefinition> GetRootTypesThatUseSymbol(IMember analyzedSymbol)
    {
        var result = new List<ITypeDefinition>();
        var parentTypesAlreadyAdded = new HashSet<string>();
        var isAttributeMember = IsMemberOfAttributeType(analyzedSymbol);
        var typesInScope = _analyzerScope.GetTypesInScope(
            analyzedSymbol,
            isAttributeMember ? GetNamedArgumentName(analyzedSymbol) : null);
        foreach (var type in typesInScope)
        {
            var parentType = SymbolHelper.FindContainingType(type);
            if (!parentTypesAlreadyAdded.Contains(parentType.FullName))
            {
                var typeUsesMethod = TypeUsesMethod(analyzedSymbol, type, isAttributeMember);
                if (typeUsesMethod)
                {
                    result.Add(parentType);
                    parentTypesAlreadyAdded.Add(parentType.FullName);
                }
            }
        }

        return result;
    }

    private bool TypeUsesMethod(IMember analyzedSymbol, ITypeDefinition type, bool isAttributeMember)
    {
        if (isAttributeMember && IsUsedInAttributes(analyzedSymbol, type))
        {
            return true;
        }

        var isUsedInMethods = IsUsedInMethods(analyzedSymbol, type);
        if (isUsedInMethods)
        {
            return true;
        }

        var isUsedInProperties = IsUsedInProperties(analyzedSymbol, type);
        if (isUsedInProperties)
        {
            return true;
        }

        var isUsedInEvents = IsUsedInEvents(analyzedSymbol, type);
        if (isUsedInEvents)
        {
            return true;
        }

        return false;
    }

    // [Some(1, Name = "x")] uses the constructor of SomeAttribute and its Name property. Neither
    // shows up in a method body: attributes live in metadata, on the type and on everything in it.
    private static bool IsUsedInAttributes(IMember analyzedSymbol, ITypeDefinition type)
    {
        foreach (var attribute in GetAttributesIn(type))
        {
            if (AttributeUsesMember(attribute, analyzedSymbol))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMemberOfAttributeType(IMember member)
    {
        var declaringType = member.DeclaringTypeDefinition;
        if (declaringType == null)
        {
            return false;
        }

        if (member is not (IField or IProperty or IMethod { IsConstructor: true }))
        {
            return false;
        }

        return declaringType.IsDerivedFrom(KnownTypeCode.Attribute);
    }

    private static bool AttributeUsesMember(IAttribute attribute, IMember member)
    {
        if (member is IMethod)
        {
            return attribute.Constructor?.MemberDefinition.AreSameUsingToken(member) == true;
        }

        var attributeType = attribute.AttributeType?.GetDefinition();
        if (attributeType == null)
        {
            return false;
        }

        // The named member can be declared by a base class of the attribute. That only works when
        // the base class can be resolved from the module using the attribute, which has a reference
        // to the assembly of the attribute and not to those of its base classes. A member used
        // through an attribute deriving from its type in another assembly is not found.
        if (!attributeType.GetAllBaseTypeDefinitions().Any(t => t.AreSameUsingToken(member.DeclaringTypeDefinition)))
        {
            return false;
        }

        return attribute.NamedArguments.Any(namedArgument => namedArgument.Name == member.Name);
    }

    // A field or property of an attribute type can be set through an attribute deriving from that
    // type. The module doing that doesn't reference the type, only the name of the member.
    private static string? GetNamedArgumentName(IMember attributeMember)
    {
        if (attributeMember is IMethod || attributeMember.DeclaringTypeDefinition.IsSealed)
        {
            return null;
        }

        return attributeMember.Name;
    }

    // Attributes on the assembly and the module ([assembly: Some]) belong to no type and are not found
    private static IEnumerable<IAttribute> GetAttributesIn(ITypeDefinition type)
    {
        foreach (var attribute in type.GetAttributes())
        {
            yield return attribute;
        }

        foreach (var typeParameter in type.TypeParameters)
        {
            foreach (var attribute in typeParameter.GetAttributes())
            {
                yield return attribute;
            }
        }

        foreach (var member in type.Members)
        {
            foreach (var attribute in member.GetAttributes())
            {
                yield return attribute;
            }

            var methods = member switch
            {
                IMethod method => new[] { method },
                IProperty property => new[] { property.Getter, property.Setter },
                IEvent @event => new[] { @event.AddAccessor, @event.RemoveAccessor, @event.InvokeAccessor },
                _ => Array.Empty<IMethod>()
            };

            foreach (var method in methods)
            {
                if (method == null)
                {
                    continue;
                }

                // An accessor's own attributes; those of a method were returned above
                var methodAttributes = method == member
                    ? Enumerable.Empty<IAttribute>()
                    : method.GetAttributes();
                foreach (var attribute in methodAttributes
                             .Concat(method.GetReturnTypeAttributes())
                             .Concat(method.Parameters.SelectMany(p => p.GetAttributes()))
                             .Concat(method.TypeParameters.SelectMany(p => p.GetAttributes())))
                {
                    yield return attribute;
                }
            }
        }
    }

    private bool IsUsedInEvents(IMember analyzedSymbol, ITypeDefinition type)
    {
        foreach (var @event in type.Events)
        {
            if (@event.CanAdd)
            {
                var isUsedInMethod = IsUsedInMethod(analyzedSymbol, @event.AddAccessor);
                if (isUsedInMethod)
                {
                    return true;
                }
            }

            if (@event.CanRemove)
            {
                var usedInMethod = IsUsedInMethod(analyzedSymbol, @event.RemoveAccessor);
                if (usedInMethod)
                {
                    return true;
                }
            }

            if (@event.CanInvoke)
            {
                var inMethod = IsUsedInMethod(analyzedSymbol, @event.InvokeAccessor);
                if (inMethod)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsUsedInProperties(IMember analyzedSymbol, ITypeDefinition type)
    {
        foreach (var property in type.Properties)
        {
            if (property.CanGet)
            {
                var isUsedInMethod = IsUsedInMethod(analyzedSymbol, property.Getter);
                if (isUsedInMethod)
                {
                    return true;
                }
            }

            if (property.CanSet)
            {
                var setterUsedInMethod = IsUsedInMethod(analyzedSymbol, property.Setter);
                if (setterUsedInMethod)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private bool IsUsedInMethods(IMember analyzedSymbol, ITypeDefinition type)
    {
        var methods = type.GetMembers(m => m is IMethod, Options).OfType<IMethod>();
        foreach (var method in methods)
        {
            var isUsedInMethod = IsUsedInMethod(analyzedSymbol, method);
            if (isUsedInMethod)
            {
                return true;
            }
        }

        return false;
    }

    bool IsUsedInMethod(IMember analyzedEntity, IMethod method)
    {
        var result = ScanMethodBody(analyzedEntity, method, method.GetMethodBody());
        return result;
    }

    private bool ScanMethodBody(IMember analyzedMethod, IMethod method, MethodBodyBlock methodBody)
    {
        if (methodBody == null)
            return false;

        var mainModule = (MetadataModule)method.ParentModule;
        var blob = methodBody.GetILReader();

        var baseMethod = InheritanceHelper.GetBaseMember(analyzedMethod);
        var genericContext =
            new ICSharpCode.Decompiler.TypeSystem.GenericContext(); // type parameters don't matter for this analyzer

        while (blob.RemainingBytes > 0)
        {
            ILOpCode opCode;
            try
            {
                opCode = blob.DecodeOpCode();
                if (!IsSupportedOpCode(opCode))
                {
                    ILParser.SkipOperand(ref blob, opCode);
                    continue;
                }
            }
            catch (BadImageFormatException)
            {
                return false; // unexpected end of blob
            }

            var metadataToken = blob.ReadInt32();
            var member = MetadataTokenHelpers.EntityHandleOrNil(metadataToken);
            if (member.IsNil || !member.Kind.IsMemberKind())
                continue;

            IMember m;
            try
            {
                // m = (mainModule.ResolveEntity(member, genericContext) as IMember)?.MemberDefinition;
                m = GetMember(mainModule, member, genericContext);
            }
            catch (BadImageFormatException)
            {
                continue;
            }

            if (m == null)
            {
                continue;
            }

            if (analyzedMethod.IsOverridable)
            {
                var mBaseMembers = InheritanceHelper.GetBaseMembers(m, true);
                foreach (var mbaseMember in mBaseMembers)
                {
                    if (opCode == ILOpCode.Callvirt && baseMethod != null)
                    {
                        if (IsSameMember(baseMethod, mbaseMember))
                        {
                            return true;
                        }
                    }
                    else
                    {
                        if (IsSameMember(analyzedMethod, mbaseMember))
                        {
                            return true;
                        }
                    }
                }
            }
            
            if (opCode == ILOpCode.Callvirt && baseMethod != null)
            {
                if (IsSameMember(baseMethod, m))
                {
                    return true;
                }
            }
            else
            {
                if (IsSameMember(analyzedMethod, m))
                {
                    return true;
                }
            }
        }

        return false;
    }

    protected virtual IMember GetMember(MetadataModule mainModule, EntityHandle member, GenericContext genericContext)
    {
        var result = mainModule.ResolveEntity(member, genericContext) as IMember;
        return result;
    }

    protected virtual bool IsSupportedOpCode(ILOpCode opCode)
    {
        switch (opCode)
        {
            case ILOpCode.Call:
            case ILOpCode.Callvirt:
            case ILOpCode.Ldtoken:
            case ILOpCode.Ldftn:
            case ILOpCode.Ldvirtftn:
            case ILOpCode.Newobj:
                return true;
            default:
                return false;
        }
    }
    
    protected virtual bool IsSameMember(IMember analyzedMethod, IMember m)
    {
        var isSameMember = m.AreSameUsingToken(analyzedMethod);

        if (isSameMember)
        {
            return true;
        }

        return false;
    }
}