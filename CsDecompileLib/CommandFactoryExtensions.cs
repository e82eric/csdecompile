using ICSharpCode.Decompiler.TypeSystem;

namespace CsDecompileLib;

public static class CommandFactoryExtensions
{
    // The command the factory has for a symbol of a compiled assembly, whatever kind it is of.
    // False when it is of a kind there are no commands for, like a parameter or a namespace.
    public static bool TryGetForSymbol<T>(
        this ICommandFactory<T> factory,
        ISymbol symbol,
        string projectAssemblyFilePath,
        out T command)
    {
        switch (symbol)
        {
            case ITypeDefinition typeDefinition:
                command = factory.GetForType(typeDefinition, projectAssemblyFilePath);
                return true;
            case IProperty property:
                command = factory.GetForProperty(property, projectAssemblyFilePath);
                return true;
            case IEvent eventSymbol:
                command = factory.GetForEvent(eventSymbol, projectAssemblyFilePath);
                return true;
            case IMethod method:
                command = factory.GetForMethod(method, projectAssemblyFilePath);
                return true;
            case IField field:
                command = factory.GetForField(field, projectAssemblyFilePath);
                return true;
            default:
                command = default;
                return false;
        }
    }
}
