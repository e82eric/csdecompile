using System;
using CsDecompileLib.IlSpy;
using CsDecompileLib.Roslyn;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using ISymbol = Microsoft.CodeAnalysis.ISymbol;
using SymbolKind = Microsoft.CodeAnalysis.SymbolKind;

namespace CsDecompileLib;

// A symbol of a compiled assembly is known twice: to Roslyn, through the references of the source
// projects, and to ILSpy, which decompiles the assembly. This is the one place that knows how the
// two correspond.
public class SymbolMapper
{
    private readonly IlSpySymbolFinder _ilSpySymbolFinder;
    private readonly IDecompileWorkspace _decompileWorkspace;

    public SymbolMapper(IlSpySymbolFinder ilSpySymbolFinder, IDecompileWorkspace decompileWorkspace)
    {
        _ilSpySymbolFinder = ilSpySymbolFinder;
        _decompileWorkspace = decompileWorkspace;
    }

    // What ILSpy has for a symbol Roslyn knows from the references of the project that is built
    // to projectAssemblyFilePath. Null when it can't be found or is of a kind that isn't handled.
    public IEntity ToIlSpy(ISymbol roslynSymbol, string projectAssemblyFilePath)
    {
        // A member of an extension block is not found by the name of its type, which is generated
        if (roslynSymbol.ContainingType is { IsExtension: true })
        {
            var extensionMember = _ilSpySymbolFinder.FindExtensionMember(projectAssemblyFilePath, roslynSymbol);
            return extensionMember is IProperty or IMethod ? extensionMember : null;
        }

        switch (roslynSymbol.Kind)
        {
            case SymbolKind.NamedType:
                return _ilSpySymbolFinder.FindTypeDefinition(projectAssemblyFilePath, roslynSymbol.GetSymbolName());
            case SymbolKind.Property:
                return _ilSpySymbolFinder.FindProperty(projectAssemblyFilePath, (IPropertySymbol)roslynSymbol);
            case SymbolKind.Event:
                return _ilSpySymbolFinder.FindEvent(projectAssemblyFilePath, (IEventSymbol)roslynSymbol);
            case SymbolKind.Method:
                return _ilSpySymbolFinder.FindMethod(projectAssemblyFilePath, (IMethodSymbol)roslynSymbol);
            case SymbolKind.Field:
                return _ilSpySymbolFinder.FindField(projectAssemblyFilePath, (IFieldSymbol)roslynSymbol);
            default:
                return null;
        }
    }

    // What Roslyn has for a symbol of a compiled assembly, in the first compilation of a source
    // project that knows it. Null when none does.
    // For a member of an extension block, or one of the static methods it is compiled to, that is
    // the member in the block: the Roslyn symbol with the same name is the static method, source
    // code normally uses the member in the block instead.
    public ISymbol ToRoslyn(IEntity ilSpyEntity)
    {
        switch (ilSpyEntity)
        {
            case ITypeDefinition type:
                return GetTypeSymbol(type.ReflectionName);
            case IMethod method:
                var methodImplementations = ExtensionBlockMembers.GetImplementations(method);
                if (methodImplementations.Count > 0)
                {
                    return GetRoslynExtensionBlockMember(methodImplementations[0]);
                }

                return GetRoslynMemberSymbol<IMethodSymbol>(
                    method,
                    methodSymbol => RoslynToIlSpyEqualityExtensions.AreSameMethod(methodSymbol, method));
            case IProperty property:
                var propertyImplementations = ExtensionBlockMembers.GetImplementations(property);
                if (propertyImplementations.Count > 0)
                {
                    return GetRoslynExtensionBlockMember(propertyImplementations[0]);
                }

                return GetRoslynMemberSymbol<IPropertySymbol>(property);
            case IEvent @event:
                return GetRoslynMemberSymbol<IEventSymbol>(@event);
            case IField field:
                return GetRoslynMemberSymbol<IFieldSymbol>(field);
            default:
                return null;
        }
    }

    // Namespace.Outer+Inner.Member, the same form ILSpy uses for the type. It is what a symbol is
    // called when it is reported as not found.
    public static string Describe(ISymbol roslynSymbol)
    {
        if (roslynSymbol is INamedTypeSymbol)
        {
            return roslynSymbol.GetSymbolName();
        }

        return roslynSymbol.ContainingType == null
            ? roslynSymbol.ToDisplayString()
            : $"{roslynSymbol.GetSymbolName()}.{roslynSymbol.MetadataName}";
    }

    private ISymbol GetRoslynExtensionBlockMember(IMethod implementation)
    {
        var roslynImplementation = GetRoslynMemberSymbol<IMethodSymbol>(
            implementation,
            methodSymbol => RoslynToIlSpyEqualityExtensions.AreSameMethod(methodSymbol, implementation));
        if (roslynImplementation == null)
        {
            return null;
        }

        foreach (var block in roslynImplementation.ContainingType.GetTypeMembers())
        {
            if (!block.IsExtension)
            {
                continue;
            }

            foreach (var blockMember in block.GetMembers())
            {
                // In a generic block (extension<T>(List<T> list)) the implementation is given
                // constructed with the type parameters of the block
                if (blockMember is IMethodSymbol blockMethod &&
                    SymbolEqualityComparer.Default.Equals(
                        blockMethod.AssociatedExtensionImplementation?.OriginalDefinition,
                        roslynImplementation.OriginalDefinition))
                {
                    return blockMethod.AssociatedSymbol ?? blockMethod;
                }
            }
        }

        return null;
    }

    private TRoslyn GetRoslynMemberSymbol<TRoslyn>(IMember ilSpySymbol) where TRoslyn : ISymbol
    {
        var result = GetRoslynMemberSymbol<TRoslyn>(ilSpySymbol, roslyn =>
        {
            var sameField = RoslynToIlSpyEqualityExtensions.AreMemberSymbol(roslyn, ilSpySymbol);
            return sameField;
        });
        return result;
    }
    
    private TRoslyn GetRoslynMemberSymbol<TRoslyn>(IMember ilSpySymbol, Predicate<TRoslyn> areSame)
    {
        //The reflection name of the definition carries the arity and the nesting (Outer`1+Inner),
        //which is what Roslyn looks a type up by
        var declaringTypeFullName = ilSpySymbol?.DeclaringTypeDefinition?.ReflectionName;
        if (declaringTypeFullName == null)
        {
            return default;
        }
        var roslynTypeSymbol = GetTypeSymbol(declaringTypeFullName);
        if (roslynTypeSymbol == null)
        {
            return default;
        }
        var typePublicMembers = roslynTypeSymbol.GetMembers();
        foreach (var publicMember in typePublicMembers)
        {
            if (publicMember is TRoslyn roslynMember)
            {
                var sameField = areSame(roslynMember);
                if (sameField)
                {
                    return roslynMember;
                }
            }
        }

        return default;
    }

    private INamedTypeSymbol GetTypeSymbol(string metadataName)
    {
        var compilations = _decompileWorkspace.GetProjectCompilations();
        INamedTypeSymbol symbol = null;
        foreach (var compilation in compilations)
        {
            symbol = compilation.GetTypeByMetadataName(metadataName);
            if (symbol != null)
            {
                break;
            }
        }

        return symbol;
    }
}
