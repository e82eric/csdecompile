using System;
using System.Threading.Tasks;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.TypeSystem;

namespace CsDecompileLib.CallHierarchy;

// The commands of one call hierarchy operation, for whatever is at the place that is asked about.
// Only a member has a call hierarchy: for a type, a namespace or a variable the answer is empty.
public class CallHierarchyCommandFactory : ICommandFactory<INavigationCommand<CallHierarchyResponse>>
{
    private readonly CallHierarchyFinder _finder;
    private readonly CallHierarchyOperation _operation;

    public CallHierarchyCommandFactory(CallHierarchyFinder finder, CallHierarchyOperation operation)
    {
        _finder = finder;
        _operation = operation;
    }

    public INavigationCommand<CallHierarchyResponse> GetForMethod(IMethod method, string projectAssemblyFilePath)
    {
        return GetForMember(method);
    }

    public INavigationCommand<CallHierarchyResponse> GetForProperty(IProperty property, string projectAssemblyFilePath)
    {
        return GetForMember(property);
    }

    public INavigationCommand<CallHierarchyResponse> GetForEvent(IEvent eventSymbol, string projectAssemblyFilePath)
    {
        return GetForMember(eventSymbol);
    }

    public INavigationCommand<CallHierarchyResponse> GetForField(IField field, string projectAssemblyFilePath)
    {
        return GetForMember(field);
    }

    public INavigationCommand<CallHierarchyResponse> GetForInSource(Microsoft.CodeAnalysis.ISymbol roslynSymbol)
    {
        return new Command(() => _finder.Run(_operation, roslynSymbol));
    }

    public INavigationCommand<CallHierarchyResponse> GetForType(ITypeDefinition type, string projectAssemblyFilePath)
    {
        return Nothing();
    }

    public INavigationCommand<CallHierarchyResponse> GetForNamespace(string namespaceString)
    {
        return Nothing();
    }

    public INavigationCommand<CallHierarchyResponse> GetForVariable(
        ILVariable variable,
        ITypeDefinition typeDefinition,
        AstNode methodNode,
        string sourceText,
        string assemblyFilePath)
    {
        return Nothing();
    }

    public INavigationCommand<CallHierarchyResponse> GetForFileNotFound(string filePath)
    {
        return new FileNotFoundCommand<CallHierarchyResponse>(filePath);
    }

    public INavigationCommand<CallHierarchyResponse> SymbolNotFoundAtLocation(string filePath, int line, int column)
    {
        return new SymbolNotFoundAtLocationCommand<CallHierarchyResponse>(filePath, line, column);
    }

    public INavigationCommand<CallHierarchyResponse> GetForMemberNotFound(string memberName)
    {
        return new MemberNotFoundCommand<CallHierarchyResponse>(memberName);
    }

    private INavigationCommand<CallHierarchyResponse> GetForMember(IMember member)
    {
        return new Command(() => _finder.Run(_operation, member));
    }

    private static INavigationCommand<CallHierarchyResponse> Nothing()
    {
        return new Command(() => Task.FromResult(new CallHierarchyResponse()));
    }

    private class Command : INavigationCommand<CallHierarchyResponse>
    {
        private readonly Func<Task<CallHierarchyResponse>> _run;

        public Command(Func<Task<CallHierarchyResponse>> run)
        {
            _run = run;
        }

        public async Task<ResponsePacket<CallHierarchyResponse>> Execute()
        {
            var body = await _run();
            return ResponsePacket.Ok(body);
        }
    }
}
