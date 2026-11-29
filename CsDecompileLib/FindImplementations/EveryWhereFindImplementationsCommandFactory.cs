using System;
using CsDecompileLib.IlSpy;
using CsDecompileLib.Roslyn;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using ISymbol = Microsoft.CodeAnalysis.ISymbol;
using TypeKind = ICSharpCode.Decompiler.TypeSystem.TypeKind;

namespace CsDecompileLib.FindImplementations;

public class EveryWhereFindImplementationsCommandFactory<TResponseType>
    : ICommandFactory<INavigationCommand<TResponseType>> where TResponseType : LocationsResponse, new()
{
    private readonly ICommandFactory<INavigationCommand<TResponseType>> _commandCommandFactory;
    private readonly IDecompileWorkspace _decompileWorkspace;

    public EveryWhereFindImplementationsCommandFactory(
        ICommandFactory<INavigationCommand<TResponseType>> commandCommandFactory,
        IDecompileWorkspace decompileWorkspace)
    {
        _commandCommandFactory = commandCommandFactory;
        _decompileWorkspace = decompileWorkspace;
    }
    
    public INavigationCommand<TResponseType> GetForType(ITypeDefinition type, string projectAssemblyFilePath)
    {
        var ilSpyCommand = _commandCommandFactory.GetForType(
            type,
            projectAssemblyFilePath);
        
        var symbol = GetTypeSymbol(type.ReflectionName);
        if (symbol != null)
        {
            var roslynCommand = _commandCommandFactory.GetForInSource(symbol);
            var result = new EverywhereImplementationsCommand<TResponseType>(roslynCommand, ilSpyCommand);

            return result;
        }

        return ilSpyCommand;
    }

    public INavigationCommand<TResponseType> GetForMethod(IMethod method, string projectAssemblyFilePath)
    {
        var extensionBlockCommand = GetForExtensionBlockMember(method, projectAssemblyFilePath);
        if (extensionBlockCommand != null)
        {
            return extensionBlockCommand;
        }

        var ilSpyCommand = _commandCommandFactory.GetForMethod(method, projectAssemblyFilePath);
        var symbol = GetRoslynMemberSymbol<IMethodSymbol>(method, methodSymbol =>
        {
            var areSame = RoslynToIlSpyEqualityExtensions.AreSameMethod(methodSymbol, method);
            return areSame;
        });

        if (symbol != null)
        {
            var roslynCommand = _commandCommandFactory.GetForInSource(symbol);

            var result = new EverywhereImplementationsCommand<TResponseType>(roslynCommand, ilSpyCommand);
            return result;
        }

        return ilSpyCommand;
    }

    public INavigationCommand<TResponseType> GetForProperty(IProperty property, string projectAssemblyFilePath)
    {
        var extensionBlockCommand = GetForExtensionBlockMember(property, projectAssemblyFilePath);
        if (extensionBlockCommand != null)
        {
            return extensionBlockCommand;
        }

        var ilSpyCommand = _commandCommandFactory.GetForProperty(property, projectAssemblyFilePath);
        var propertySymbol = GetRoslynMemberSymbol<IPropertySymbol>(property);
        if (propertySymbol != null)
        {
            var roslynCommand = _commandCommandFactory.GetForInSource(propertySymbol);
            var result = new EverywhereImplementationsCommand<TResponseType>(roslynCommand, ilSpyCommand);
            
            return result;
        }

        return ilSpyCommand;
    }

    public INavigationCommand<TResponseType> GetForEvent(IEvent eventSymbol, string projectAssemblyFilePath)
    {
        var ilSpyCommand = _commandCommandFactory.GetForEvent(eventSymbol, projectAssemblyFilePath);
        var roslynEvent = GetRoslynMemberSymbol<IEventSymbol>(eventSymbol);
        if (roslynEvent != null)
        {
            var roslynCommand = _commandCommandFactory.GetForInSource(roslynEvent);

            var result = new EverywhereImplementationsCommand<TResponseType>(roslynCommand, ilSpyCommand);
            return result;
        }

        return ilSpyCommand;
    }

    public INavigationCommand<TResponseType> GetForNamespace(string namespaceString)
    {
        return new NamespaceNotSupportedCommand<TResponseType>(namespaceString);
    }

    public INavigationCommand<TResponseType> GetForEnumField(IField field, string projectAssemblyFilePath)
    {
        throw new NotImplementedException();
    }

    public INavigationCommand<TResponseType> GetForField(IField field, string projectAssemblyFilePath)
    {
        INavigationCommand<TResponseType> ilSpyCommand;
        if (field.DeclaringType.Kind == TypeKind.Enum)
        {
            ilSpyCommand = _commandCommandFactory.GetForEnumField(field, projectAssemblyFilePath);
        }
        else
        {
            ilSpyCommand = _commandCommandFactory.GetForField(field, projectAssemblyFilePath);
        }

        var roslynField = GetRoslynMemberSymbol<IFieldSymbol>(field);
        if (roslynField != null)
        {
            var roslynCommand = _commandCommandFactory.GetForInSource(roslynField);

            var result = new EverywhereImplementationsCommand<TResponseType>(roslynCommand, ilSpyCommand);
            return result;
        }
        return ilSpyCommand;
    }

    public INavigationCommand<TResponseType> GetForInSource(ISymbol roslynSymbol)
    {
        throw new NotImplementedException();
    }

    public INavigationCommand<TResponseType> GetForFileNotFound(string filePath)
    {
        throw new NotImplementedException();
    }

    public INavigationCommand<TResponseType> GetForMemberNotFound(string memberName)
    {
        return new MemberNotFoundCommand<TResponseType>(memberName);
    }

    public INavigationCommand<TResponseType> SymbolNotFoundAtLocation(string filePath, int line, int column)
    {
        return new SymbolNotFoundAtLocationCommand<TResponseType>(filePath, line, column);
    }

    public INavigationCommand<TResponseType> GetForVariable(ILVariable variable, ITypeDefinition typeDefinition, AstNode methodNode,
        string sourceText, string assemblyFilePath)
    {
        var result = _commandCommandFactory.GetForVariable(
            variable,
            typeDefinition,
            methodNode,
            sourceText,
            assemblyFilePath);
        return result;
    }
    
    // A member of an extension block, or one of the static methods it is compiled to. The Roslyn
    // symbol with the same name is that static method, source code normally uses the member in
    // the block instead.
    private INavigationCommand<TResponseType> GetForExtensionBlockMember(IMember member, string projectAssemblyFilePath)
    {
        var implementations = ExtensionBlockMembers.GetImplementations(member);
        if (implementations.Count == 0)
        {
            return null;
        }

        var result = member is IProperty property
            ? _commandCommandFactory.GetForProperty(property, projectAssemblyFilePath)
            : _commandCommandFactory.GetForMethod((IMethod)member, projectAssemblyFilePath);

        var roslynMember = GetRoslynExtensionBlockMember(implementations[0]);
        if (roslynMember != null)
        {
            var roslynCommand = _commandCommandFactory.GetForInSource(roslynMember);
            result = new EverywhereImplementationsCommand<TResponseType>(roslynCommand, result);
        }

        return result;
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