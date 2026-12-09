using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CsDecompileLib.IlSpy;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;

namespace CsDecompileLib.FindUsages;

// The usages found in one decompiled root type
public record UsagesInType(
    ITypeDefinition Type,
    SyntaxTree SyntaxTree,
    string SourceText,
    IReadOnlyList<AstNode> Usages);

public class IlSpyUsagesFinderBase<T>: IlSpyToSourceInfoBase
{
    private readonly DecompilerFactory _decompilerFactory;
    private readonly IMetadataUsagesScanner<T> _typeUsedByTypeIlScanner;
    private readonly IEntityUsedInTypeFinder<T> _usageFinder;

    public IlSpyUsagesFinderBase(
        DecompilerFactory decompilerFactory,
        IMetadataUsagesScanner<T> typeUsedByTypeIlScanner,
        IEntityUsedInTypeFinder<T> usageFinder)
    {
        _usageFinder = usageFinder;
        _typeUsedByTypeIlScanner = typeUsedByTypeIlScanner;
        _decompilerFactory = decompilerFactory;
    }
        
    public IEnumerable<DecompileInfo> Run(T symbol)
    {
        var result = new List<DecompileInfo>();

        foreach (var usagesInType in FindNodes(symbol))
        {
            MapToSourceInfos(usagesInType.Type, usagesInType.SourceText, usagesInType.Usages, result);
        }

        return result;
    }

    // The usages as they are in the decompiled types, for what needs more of a usage than where
    // it is: the member it is in, for one.
    public IReadOnlyList<UsagesInType> FindNodes(T symbol)
    {
        var result = new List<UsagesInType>();

        var typesThatUseType = _typeUsedByTypeIlScanner.GetRootTypesThatUseSymbol(symbol);
            
        var decompiledTypeDefinitions = new ConcurrentDictionary<string, (SyntaxTree, string)>();
        Parallel.ForEach(typesThatUseType, new ParallelOptions {MaxDegreeOfParallelism = 25} , typeToDecompile =>
        {
            var decompiledTypeDefinition = DecompileTypeDefinition(typeToDecompile);
            decompiledTypeDefinitions.TryAdd(typeToDecompile.ReflectionName, decompiledTypeDefinition);
        });

        foreach (var typeToSearch in typesThatUseType)
        {
            if (decompiledTypeDefinitions.TryGetValue(
                    typeToSearch.ReflectionName,
                    out (SyntaxTree syntaxTree, string sourceText) decompiledParentType))
            {
                var usages = _usageFinder.Find(
                    decompiledParentType.syntaxTree,
                    typeToSearch,
                    symbol);

                result.Add(new UsagesInType(
                    typeToSearch,
                    decompiledParentType.syntaxTree,
                    decompiledParentType.sourceText,
                    usages.ToList()));
            }
        }

        return result;
    }

    protected (SyntaxTree, string) DecompileTypeDefinition(ITypeDefinition typeDefinition)
    {
        var fileName = typeDefinition.Compilation.MainModule.MetadataFile.FileName;
        var cachingDecompiler = _decompilerFactory.Get(fileName);

        var (syntaxTree, sourceText) = cachingDecompiler.Run(typeDefinition);
        return (syntaxTree, sourceText);
    }
}