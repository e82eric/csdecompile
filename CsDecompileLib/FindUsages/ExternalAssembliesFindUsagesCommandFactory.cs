using CsDecompileLib.FindImplementations;
using CsDecompileLib.IlSpy;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using ICSharpCode.Decompiler.IL;

namespace CsDecompileLib.FindUsages;

public class ExternalAssembliesFindUsagesCommandFactory : IDecompilerCommandFactory<INavigationCommand<LocationsResponse>>
{
    private readonly IlSpyUsagesFinderBase<ITypeDefinition> _usagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _methodUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _propertyUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _fieldUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _eventUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _enumFieldUsagesFinder;
    private readonly IlSpyVariableUsagesFinder _variableUsagesFinder;

    public ExternalAssembliesFindUsagesCommandFactory(
        IlSpyUsagesFinderBase<ITypeDefinition> usagesFinder,
        IlSpyUsagesFinderBase<IMember> methodUsagesFinder,
        IlSpyUsagesFinderBase<IMember> propertyUsagesFinder,
        IlSpyUsagesFinderBase<IMember> fieldUsagesFinder,
        IlSpyUsagesFinderBase<IMember> enumFieldUsagesFinder,
        IlSpyUsagesFinderBase<IMember> eventUsagesFinder,
        IlSpyVariableUsagesFinder variableUsagesFinder)
    {
        _enumFieldUsagesFinder = enumFieldUsagesFinder;
        _usagesFinder = usagesFinder;
        _methodUsagesFinder = methodUsagesFinder;
        _propertyUsagesFinder = propertyUsagesFinder;
        _fieldUsagesFinder = fieldUsagesFinder;
        _eventUsagesFinder = eventUsagesFinder;
        _variableUsagesFinder = variableUsagesFinder;
    }

    public INavigationCommand<LocationsResponse> GetForType(ITypeDefinition typeDefinition, string projectAssemblyFilePath)
    {
        var result = new IlSpyUsagesCommand<ITypeDefinition, LocationsResponse>(
            typeDefinition,
            _usagesFinder);
        return result;
    }

    public INavigationCommand<LocationsResponse> GetForMethod(IMethod method, string projectAssemblyFilePath)
    {
        var extensionBlockCommand = GetForExtensionBlockMember(method);
        if (extensionBlockCommand != null)
        {
            return extensionBlockCommand;
        }

        var result = new IlSpyUsagesCommand<IMember, LocationsResponse>(
            method,
            _methodUsagesFinder);
        return result;
    }

    public INavigationCommand<LocationsResponse> GetForProperty(IProperty property, string projectAssemblyFilePath)
    {
        var extensionBlockCommand = GetForExtensionBlockMember(property);
        if (extensionBlockCommand != null)
        {
            return extensionBlockCommand;
        }

        var result = new IlSpyUsagesCommand<IMember, LocationsResponse>(
            property,
            _propertyUsagesFinder);
        return result;
    }

    // Compiled code never references a member of an extension block, only the static methods the
    // member is compiled to: one for a method, one per accessor for a property. Those are searched
    // for in place of the member, whether the member or one of its static methods was asked for.
    private INavigationCommand<LocationsResponse> GetForExtensionBlockMember(IMember member)
    {
        INavigationCommand<LocationsResponse> result = null;
        foreach (var implementation in ExtensionBlockMembers.GetImplementations(member))
        {
            var command = new IlSpyUsagesCommand<IMember, LocationsResponse>(implementation, _methodUsagesFinder);
            result = result == null
                ? command
                : new EverywhereImplementationsCommand<LocationsResponse>(result, command);
        }

        return result;
    }
    
    // An enum member is a constant: compiled code that uses it holds its value and no reference to
    // the field, so its usages are searched for in the types that use the enum.
    public INavigationCommand<LocationsResponse> GetForField(IField field, string projectAssemblyFilePath)
    {
        var usagesFinder = field.DeclaringType.Kind == TypeKind.Enum
            ? _enumFieldUsagesFinder
            : _fieldUsagesFinder;
        var result = new IlSpyUsagesCommand<IMember, LocationsResponse>(
            field,
            usagesFinder);
        return result;
    }

    public INavigationCommand<LocationsResponse> GetForEvent(IEvent eventSymbol, string projectAssemblyFilePath)
    {
        var result = new IlSpyUsagesCommand<IMember, LocationsResponse>(
            eventSymbol,
            _eventUsagesFinder);
        return result;
    }
    
    public INavigationCommand<LocationsResponse> GetForVariable(ILVariable variable, ITypeDefinition typeDefinition, AstNode methodNode,
        string sourceText, string assemblyFilePath)
    {
        var result = new FindVariableUsagesCommand(
            typeDefinition,
            methodNode,
            variable,
            _variableUsagesFinder,
            sourceText);
        return result;
    }
}