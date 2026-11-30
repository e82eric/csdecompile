using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CsDecompileLib.FindImplementations;
using CsDecompileLib.IlSpy;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using ISymbol = Microsoft.CodeAnalysis.ISymbol;

namespace CsDecompileLib;

public class EverywhereSymbolInfoFinder<TCommandResponseType>
    : INavigationCommandFactoryAsync<INavigationCommand<TCommandResponseType>, DecompiledLocationRequest>
    where TCommandResponseType :LocationsResponse, new()
{
    private readonly ICsDecompileWorkspace _workspace;
    private readonly SymbolMapper _symbolMapper;
    private readonly ICommandFactory<INavigationCommand<TCommandResponseType>> _commandFactory;

    public EverywhereSymbolInfoFinder(
        ICsDecompileWorkspace workspace,
        SymbolMapper symbolMapper,
        ICommandFactory<INavigationCommand<TCommandResponseType>> commandFactory)
    {
        _commandFactory = commandFactory;
        _workspace = workspace;
        _symbolMapper = symbolMapper;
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
        var memberNotFound = _commandFactory.GetForMemberNotFound(SymbolMapper.Describe(roslynSymbol));

        var entity = _symbolMapper.ToIlSpy(roslynSymbol, assemblyFilePath);
        if (entity == null)
        {
            return memberNotFound;
        }

        if (!_commandFactory.TryGetForSymbol(entity, projectOutputFilePath, out var ilSpyCommand))
        {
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
