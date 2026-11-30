using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CsDecompileLib.IlSpy;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Microsoft.CodeAnalysis.Text;
using ISymbol = Microsoft.CodeAnalysis.ISymbol;
using SymbolKind = Microsoft.CodeAnalysis.SymbolKind;

namespace CsDecompileLib.Roslyn
{
    public class RoslynLocationCommandFactory<TCommandType>
        : INavigationCommandFactoryAsync<TCommandType, DecompiledLocationRequest>
    {
        private readonly ICsDecompileWorkspace _workspace;
        private readonly SymbolMapper _symbolMapper;
        private readonly ICommandFactory<TCommandType> _gotoDefinitionCommandFactory;

        public RoslynLocationCommandFactory(
            ICsDecompileWorkspace workspace,
            SymbolMapper symbolMapper,
            ICommandFactory<TCommandType> gotoDefinitionCommandFactory)
        {
            _gotoDefinitionCommandFactory = gotoDefinitionCommandFactory;
            _workspace = workspace;
            _symbolMapper = symbolMapper;
        }

        public async Task<TCommandType> Get(DecompiledLocationRequest request)
        {
            var document = _workspace.GetDocument(request.FileName);
            if (document == null)
            {
                var fileNotFoundCommand = _gotoDefinitionCommandFactory.GetForFileNotFound(request.FileName);
                return fileNotFoundCommand;
            }

            var projectOutputFilePath = document.Project.OutputFilePath;
            var assemblyFilePath = projectOutputFilePath;
            var roslynSymbol = await GetDefinitionSymbol(document, request.Line, request.Column);

            if (roslynSymbol == null)
            {
                var symbolNotFoundAtLocationCommand = _gotoDefinitionCommandFactory.SymbolNotFoundAtLocation(
                    request.FileName,
                    request.Line,
                    request.Column);
                return symbolNotFoundAtLocationCommand;
            }

            if (roslynSymbol.Kind == SymbolKind.Namespace)
            {
                return _gotoDefinitionCommandFactory.GetForNamespace(roslynSymbol.ToString());
            }

            TCommandType result = default;

            if (roslynSymbol.Locations.Any(location => location.IsInSource))
            {
                result = _gotoDefinitionCommandFactory.GetForInSource(roslynSymbol);
                return result;
            }

            // Roslyn knows the symbol. If it can't be matched in the decompiled assembly that is
            // reported by name rather than jumping somewhere nearby.
            var memberNotFound = _gotoDefinitionCommandFactory.GetForMemberNotFound(SymbolMapper.Describe(roslynSymbol));

            var entity = _symbolMapper.ToIlSpy(roslynSymbol, assemblyFilePath);
            if (entity == null)
            {
                return memberNotFound;
            }

            // A direct call to the static method behind an extension block member
            // (Extensions.get_Twice(text)) goes to the member in the block. Go to definition does
            // that for any start, symbol info only here: from decompiled code it describes the
            // static method.
            if (entity is IMethod method)
            {
                entity = ExtensionBlockMembers.GetDeclaredMember(method);
            }

            return _gotoDefinitionCommandFactory.TryGetForSymbol(entity, projectOutputFilePath, out var command)
                ? command
                : memberNotFound;
        }

        // Some symbols have no declaration of their own to go to. Use the nearest one that does.
        private static ISymbol GetNavigableSymbol(ISymbol symbol)
        {
            while (true)
            {
                switch (symbol)
                {
                    // using Alias = Some.Type: go to the type (or namespace) the alias stands for
                    case IAliasSymbol alias:
                        symbol = alias.Target;
                        continue;
                    // var x = new int[3]: go to int
                    case IArrayTypeSymbol arrayType:
                        symbol = arrayType.ElementType;
                        continue;
                    case IPointerTypeSymbol pointerType:
                        symbol = pointerType.PointedAtType;
                        continue;
                    // tuple.Item1 on a tuple literal: go to ValueTuple.Item1 instead of the literal
                    case IFieldSymbol { IsExplicitlyNamedTupleElement: false, ContainingType.IsTupleType: true } tupleElement
                        when !SymbolEqualityComparer.Default.Equals(
                            (tupleElement.CorrespondingTupleField ?? tupleElement).OriginalDefinition, symbol):
                        symbol = (tupleElement.CorrespondingTupleField ?? tupleElement).OriginalDefinition;
                        continue;
                    // A named argument of a method from another assembly: go to the method
                    case IParameterSymbol parameter when !parameter.Locations.Any(location => location.IsInSource):
                        symbol = parameter.ContainingSymbol;
                        continue;
                    default:
                        return symbol;
                }
            }
        }

        internal async Task<ISymbol> GetDefinitionSymbol(Document document, int line, int column)
        {
            var sourceText = await document.GetTextAsync(CancellationToken.None);
            var position = GetPositionFromLineAndOffset(sourceText, line - 1, column);
            var symbol = await SymbolFinder.FindSymbolAtPositionAsync(document, position, CancellationToken.None);

            symbol = GetNavigableSymbol(symbol);

            return symbol switch
            {
                INamespaceSymbol => symbol,
                // Always prefer the partial implementation over the definition
                IMethodSymbol { IsPartialDefinition: true, PartialImplementationPart: var impl } => impl ?? symbol,
                // Don't return property getters/settings/initers
                IMethodSymbol { AssociatedSymbol: IPropertySymbol } => null,
                _ => symbol
            };
        }

        public static int GetPositionFromLineAndOffset(SourceText text, int lineNumber, int offset)
            => text.Lines[lineNumber].Start + offset;
    }
}