using System;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.TypeSystem;
using ISymbol = Microsoft.CodeAnalysis.ISymbol;

namespace CsDecompileLib.FindImplementations;

public class EveryWhereFindImplementationsCommandFactory<TResponseType>
    : ICommandFactory<INavigationCommand<TResponseType>> where TResponseType : LocationsResponse, new()
{
    private readonly ICommandFactory<INavigationCommand<TResponseType>> _commandCommandFactory;
    private readonly SymbolMapper _symbolMapper;

    public EveryWhereFindImplementationsCommandFactory(
        ICommandFactory<INavigationCommand<TResponseType>> commandCommandFactory,
        SymbolMapper symbolMapper)
    {
        _commandCommandFactory = commandCommandFactory;
        _symbolMapper = symbolMapper;
    }

    public INavigationCommand<TResponseType> GetForType(ITypeDefinition type, string projectAssemblyFilePath)
    {
        return WithSource(type, _commandCommandFactory.GetForType(type, projectAssemblyFilePath));
    }

    public INavigationCommand<TResponseType> GetForMethod(IMethod method, string projectAssemblyFilePath)
    {
        return WithSource(method, _commandCommandFactory.GetForMethod(method, projectAssemblyFilePath));
    }

    public INavigationCommand<TResponseType> GetForProperty(IProperty property, string projectAssemblyFilePath)
    {
        return WithSource(property, _commandCommandFactory.GetForProperty(property, projectAssemblyFilePath));
    }

    public INavigationCommand<TResponseType> GetForEvent(IEvent eventSymbol, string projectAssemblyFilePath)
    {
        return WithSource(eventSymbol, _commandCommandFactory.GetForEvent(eventSymbol, projectAssemblyFilePath));
    }

    public INavigationCommand<TResponseType> GetForField(IField field, string projectAssemblyFilePath)
    {
        return WithSource(field, _commandCommandFactory.GetForField(field, projectAssemblyFilePath));
    }

    public INavigationCommand<TResponseType> GetForNamespace(string namespaceString)
    {
        return new NamespaceNotSupportedCommand<TResponseType>(namespaceString);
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

    // The command for the compiled assemblies, joined by the one for the source projects when
    // they know the symbol too
    private INavigationCommand<TResponseType> WithSource(IEntity entity, INavigationCommand<TResponseType> ilSpyCommand)
    {
        var roslynSymbol = _symbolMapper.ToRoslyn(entity);
        if (roslynSymbol == null)
        {
            return ilSpyCommand;
        }

        var roslynCommand = _commandCommandFactory.GetForInSource(roslynSymbol);
        return new EverywhereImplementationsCommand<TResponseType>(roslynCommand, ilSpyCommand);
    }
}
