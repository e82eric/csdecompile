using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CsDecompileLib.FindImplementations;
using CsDecompileLib.IlSpy;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using CsDecompileLib.Roslyn;
using TypeKind = ICSharpCode.Decompiler.TypeSystem.TypeKind;

namespace CsDecompileLib;

public class EverywhereSymbolInfoFinder<TCommandResponseType>
    : INavigationCommandFactoryAsync<INavigationCommand<TCommandResponseType>, DecompiledLocationRequest>
    where TCommandResponseType :LocationsResponse, new()
{
    private readonly ICsDecompileWorkspace _workspace;
    private readonly IlSpySymbolFinder _ilSpySymbolFinder;
    private readonly ICommandFactory<INavigationCommand<TCommandResponseType>> _commandFactory;

    public EverywhereSymbolInfoFinder(
        ICsDecompileWorkspace workspace,
        IlSpySymbolFinder ilSpySymbolFinder,
        ICommandFactory<INavigationCommand<TCommandResponseType>> commandFactory)
    {
        _commandFactory = commandFactory;
        _workspace = workspace;
        _ilSpySymbolFinder = ilSpySymbolFinder;
    }
        
    public async Task<INavigationCommand<TCommandResponseType>> Get(DecompiledLocationRequest request)
    {
        var document = _workspace.GetDocument(request.FileName);
        if (document == null)
        {
            var fileNotFoundCommand = _commandFactory.GetForFileNotFound(request.FileName);
            return fileNotFoundCommand;
        }
        var projectOutputFilePath = document.Project.OutputFilePath;
        var assemblyFilePath = projectOutputFilePath;
        var roslynSymbol = await GetDefinitionSymbol(document, request.Line, request.Column);
            
        if (roslynSymbol == null)
        {
            var symbolNotFoundAtLocationCommand = _commandFactory.SymbolNotFoundAtLocation(
                request.FileName,
                request.Line,
                request.Column);
            return symbolNotFoundAtLocationCommand;
        }
        
        var roslynCommand = _commandFactory.GetForInSource(roslynSymbol);
            
        // A built-in operator (int + int) is declared nowhere, so it has no locations at all
        if (roslynSymbol.Locations.Any(location => location.IsInSource))
        {
            return roslynCommand;
        }
            
        // Roslyn knows the symbol. If it can't be matched in the decompiled assembly that is
        // reported by name instead of failing later on a missing symbol.
        var memberNotFound = _commandFactory.GetForMemberNotFound(
            roslynSymbol is INamedTypeSymbol || roslynSymbol.ContainingType == null
                ? (roslynSymbol is INamedTypeSymbol ? roslynSymbol.GetSymbolName() : roslynSymbol.ToDisplayString())
                : $"{roslynSymbol.GetSymbolName()}.{roslynSymbol.MetadataName}");

        // A member of an extension block is not found by the name of its type, which is generated
        if (roslynSymbol.ContainingType is { IsExtension: true })
        {
            var extensionMember = _ilSpySymbolFinder.FindExtensionMember(assemblyFilePath, roslynSymbol);
            var extensionCommand = extensionMember switch
            {
                ICSharpCode.Decompiler.TypeSystem.IProperty extensionProperty =>
                    _commandFactory.GetForProperty(extensionProperty, projectOutputFilePath),
                ICSharpCode.Decompiler.TypeSystem.IMethod extensionMethod =>
                    _commandFactory.GetForMethod(extensionMethod, projectOutputFilePath),
                _ => null
            };

            return extensionCommand == null
                ? memberNotFound
                : new EverywhereImplementationsCommand<TCommandResponseType>(roslynCommand, extensionCommand);
        }

        INavigationCommand<TCommandResponseType> ilSpyCommand = default;
        switch (roslynSymbol.Kind)
        {
            case SymbolKind.NamedType:
                var ilSpyTypeDefinition = _ilSpySymbolFinder.FindTypeDefinition(
                    assemblyFilePath,
                    roslynSymbol.GetSymbolName());
                if (ilSpyTypeDefinition == null)
                {
                    return memberNotFound;
                }

                ilSpyCommand = _commandFactory.GetForType(ilSpyTypeDefinition, projectOutputFilePath);
                break;
            case SymbolKind.Property:
                var property = (IPropertySymbol)roslynSymbol;
                var ilspyProperty = _ilSpySymbolFinder.FindProperty(
                        assemblyFilePath,
                        property);
                if (ilspyProperty == null)
                {
                    return memberNotFound;
                }

                ilSpyCommand = _commandFactory.GetForProperty(ilspyProperty, projectOutputFilePath);
                break;
            case SymbolKind.Event:
                var @event = (IEventSymbol)roslynSymbol;
                var ilspyEvent = _ilSpySymbolFinder.FindEvent(
                        assemblyFilePath,
                        @event);
                if (ilspyEvent == null)
                {
                    return memberNotFound;
                }

                ilSpyCommand = _commandFactory.GetForEvent(ilspyEvent, projectOutputFilePath);
                break;
            case SymbolKind.Field:
                var fieldSymbol = (IFieldSymbol)roslynSymbol;
                var ilspyField = _ilSpySymbolFinder.FindField(
                    assemblyFilePath,
                    fieldSymbol);
                if (ilspyField == null)
                {
                    return memberNotFound;
                }

                if (ilspyField.DeclaringType.Kind == TypeKind.Enum)
                {
                    ilSpyCommand = _commandFactory.GetForEnumField(ilspyField, projectOutputFilePath);
                }
                else
                {
                    ilSpyCommand = _commandFactory.GetForField(ilspyField, projectOutputFilePath);
                }
                break;
            case SymbolKind.Method:
                var method = (IMethodSymbol)roslynSymbol;
                var ilSpyMethod = _ilSpySymbolFinder.FindMethod(
                    assemblyFilePath,
                    method);
                if (ilSpyMethod == null)
                {
                    return memberNotFound;
                }

                ilSpyCommand = _commandFactory.GetForMethod(ilSpyMethod, projectOutputFilePath);
                break;
            default:
                return memberNotFound;
        }

        var result = new EverywhereImplementationsCommand<TCommandResponseType>(roslynCommand, ilSpyCommand);
        return result;
    }
        
    internal async Task<ISymbol> GetDefinitionSymbol(Document document, int line, int column)
    {
        var sourceText = await document.GetTextAsync(CancellationToken.None);
        var position = GetPositionFromLineAndOffset(sourceText, line -1, column);
        var symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, CancellationToken.None);

        return symbol switch
        {
            INamespaceSymbol => null,
            // Always prefer the partial implementation over the definition
            IMethodSymbol { IsPartialDefinition: true, PartialImplementationPart: var impl } => impl,
            // Don't return property getters/settings/initers
            IMethodSymbol { AssociatedSymbol: IPropertySymbol } => null,
            _ => symbol
        };
    }

    public static int GetPositionFromLineAndOffset(SourceText text, int lineNumber, int offset)
        => text.Lines[lineNumber].Start + offset;
}
