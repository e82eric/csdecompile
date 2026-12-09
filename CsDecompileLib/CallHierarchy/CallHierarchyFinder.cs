using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CsDecompileLib.FindUsages;
using CsDecompileLib.IlSpy;
using CsDecompileLib.Roslyn;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.OutputVisitor;
using ICSharpCode.Decompiler.Output;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using ISymbol = Microsoft.CodeAnalysis.ISymbol;
using SyntaxTree = ICSharpCode.Decompiler.CSharp.Syntax.SyntaxTree;
using TypeKind = ICSharpCode.Decompiler.TypeSystem.TypeKind;

namespace CsDecompileLib.CallHierarchy;

public enum CallHierarchyOperation
{
    // The member at a place
    Prepare,
    // The members that call it
    IncomingCalls,
    // The members it calls
    OutgoingCalls,
    // The members it implements or overrides
    BaseMembers
}

// What calls a member, what it calls, and what it implements or overrides. A member is one of a
// compiled assembly, which is decompiled, or one of the source projects.
//
// A member that is named in an answer is given where it is declared: in the source when a source
// project declares it, in the decompiled code of its type otherwise.
public class CallHierarchyFinder
{
    private static readonly SymbolDisplayFormat NameFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        memberOptions: SymbolDisplayMemberOptions.IncludeContainingType | SymbolDisplayMemberOptions.IncludeParameters,
        parameterOptions: SymbolDisplayParameterOptions.IncludeType,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes);

    private readonly DecompilerFactory _decompilerFactory;
    private readonly SymbolMapper _symbolMapper;
    private readonly ICsDecompileWorkspace _workspace;
    private readonly IlSpyUsagesFinderBase<IMember> _methodUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _propertyUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _eventUsagesFinder;
    private readonly IlSpyUsagesFinderBase<IMember> _fieldUsagesFinder;

    public CallHierarchyFinder(
        DecompilerFactory decompilerFactory,
        SymbolMapper symbolMapper,
        ICsDecompileWorkspace workspace,
        IlSpyUsagesFinderBase<IMember> methodUsagesFinder,
        IlSpyUsagesFinderBase<IMember> propertyUsagesFinder,
        IlSpyUsagesFinderBase<IMember> eventUsagesFinder,
        IlSpyUsagesFinderBase<IMember> fieldUsagesFinder)
    {
        _decompilerFactory = decompilerFactory;
        _symbolMapper = symbolMapper;
        _workspace = workspace;
        _methodUsagesFinder = methodUsagesFinder;
        _propertyUsagesFinder = propertyUsagesFinder;
        _eventUsagesFinder = eventUsagesFinder;
        _fieldUsagesFinder = fieldUsagesFinder;
    }

    // For a member of a compiled assembly
    public async Task<CallHierarchyResponse> Run(CallHierarchyOperation operation, IMember member)
    {
        member = GetDeclaredMember(member);
        var types = new DecompiledTypes(_decompilerFactory);
        var calls = new Calls();
        switch (operation)
        {
            case CallHierarchyOperation.Prepare:
                calls.Add(GetItem(member, types));
                break;
            case CallHierarchyOperation.IncomingCalls:
                AddDecompiledCallers(member, calls);
                var roslynSymbol = _symbolMapper.ToRoslyn(member);
                if (roslynSymbol != null)
                {
                    await AddSourceCallers(roslynSymbol, calls);
                }

                break;
            case CallHierarchyOperation.OutgoingCalls:
                AddDecompiledCallees(member, types, calls);
                break;
            case CallHierarchyOperation.BaseMembers:
                foreach (var baseMember in InheritanceHelper.GetBaseMembers(member, true))
                {
                    var declared = GetDeclaredMember(baseMember);
                    calls.Add(
                        GetItem(declared, types),
                        declared.DeclaringTypeDefinition?.Kind == TypeKind.Interface);
                }

                break;
        }

        return calls.ToResponse();
    }

    // For a member of a source project
    public async Task<CallHierarchyResponse> Run(CallHierarchyOperation operation, ISymbol symbol)
    {
        symbol = GetDeclaredSymbol(symbol);
        var calls = new Calls();
        if (symbol is not (IMethodSymbol or IPropertySymbol or IEventSymbol or IFieldSymbol))
        {
            return calls.ToResponse();
        }

        switch (operation)
        {
            case CallHierarchyOperation.Prepare:
                calls.Add(GetSourceItem(symbol));
                break;
            case CallHierarchyOperation.IncomingCalls:
                await AddSourceCallers(symbol, calls);
                break;
            case CallHierarchyOperation.OutgoingCalls:
                // What a member of a source project calls is not asked for here: a source file
                // has its own language server, and no compiled assembly calls into the projects.
                break;
            case CallHierarchyOperation.BaseMembers:
                var types = new DecompiledTypes(_decompilerFactory);
                var projectAssemblyFilePath =
                    _workspace.CurrentSolution?.GetProject(symbol.ContainingAssembly)?.OutputFilePath;
                foreach (var baseSymbol in GetBaseSymbols(symbol))
                {
                    calls.Add(
                        GetItem(baseSymbol, projectAssemblyFilePath, types),
                        baseSymbol.ContainingType?.TypeKind == Microsoft.CodeAnalysis.TypeKind.Interface);
                }

                break;
        }

        return calls.ToResponse();
    }

    // Callers in the compiled assemblies: the usages, each in the member it is in
    private void AddDecompiledCallers(IMember member, Calls calls)
    {
        // Compiled code calls the static methods an extension block member is compiled to
        IReadOnlyList<IMember> searchedFor = ExtensionBlockMembers.GetImplementations(member);
        if (searchedFor.Count == 0)
        {
            searchedFor = new[] { member };
        }

        foreach (var searched in searchedFor)
        {
            var usagesFinder = searched switch
            {
                IProperty => _propertyUsagesFinder,
                IEvent => _eventUsagesFinder,
                IField => _fieldUsagesFinder,
                _ => _methodUsagesFinder
            };

            foreach (var usagesInType in usagesFinder.FindNodes(searched))
            {
                var decompiled = new DecompiledType(usagesInType.Type, usagesInType.SyntaxTree, usagesInType.SourceText);
                foreach (var usage in usagesInType.Usages)
                {
                    // A declaration is found too, of the member itself or of one that overrides
                    // it. It is no call.
                    if (usage is EntityDeclaration)
                    {
                        continue;
                    }

                    var declaration = usage.FindParentMemberNode();
                    if (declaration?.GetSymbol() is not IMember caller)
                    {
                        continue;
                    }

                    calls.Add(
                        GetItem(caller, declaration, decompiled),
                        GetLocation(GetNameNode(usage), decompiled));
                }
            }
        }
    }

    // Callers in the source projects
    private async Task AddSourceCallers(ISymbol symbol, Calls calls)
    {
        var solution = _workspace.CurrentSolution;
        if (solution == null)
        {
            return;
        }

        var definition = await SymbolFinder.FindSourceDefinitionAsync(symbol, solution) ?? symbol;
        var callers = await SymbolFinder.FindCallersAsync(definition, solution);
        foreach (var caller in callers)
        {
            // A call through a member the symbol implements or overrides is a call of that
            // member, which has its own callers
            if (!caller.IsDirect)
            {
                continue;
            }

            var item = GetSourceItem(GetDeclaredSymbol(caller.CallingSymbol));
            if (item == null)
            {
                continue;
            }

            foreach (var location in caller.Locations)
            {
                if (location.IsInSource)
                {
                    calls.Add(item, GetLocation(location));
                }
            }
        }
    }

    // What the member calls, from its decompiled body
    private void AddDecompiledCallees(IMember member, DecompiledTypes types, Calls calls)
    {
        var rootType = SymbolHelper.FindContainingType(member);
        if (rootType?.ParentModule?.MetadataFile == null)
        {
            return;
        }

        var decompiled = types.Get(rootType);
        var declaration = FindDeclaration(decompiled.SyntaxTree, member);
        if (declaration == null)
        {
            return;
        }

        var found = new List<(IMember Callee, AstNode Site)>();
        foreach (var node in declaration.Descendants)
        {
            if (node is not (InvocationExpression or ObjectCreateExpression or MemberReferenceExpression or IdentifierExpression))
            {
                continue;
            }

            // In a.Run() the invocation and what is invoked are the same call
            if (node.Parent is InvocationExpression invocation && invocation.Target == node)
            {
                continue;
            }

            if (node.GetSymbol() is not IMember callee || callee is IField)
            {
                continue;
            }

            // A local function is part of the member, and calling a delegate calls nothing that
            // is declared anywhere
            if (callee is IMethod { IsLocalFunction: true } || callee.DeclaringTypeDefinition?.Kind == TypeKind.Delegate)
            {
                continue;
            }

            found.Add((GetDeclaredMember(callee), node));
        }

        // The types of what is called are decompiled to find where it is declared: all at once
        var calleeTypes = found
            .Select(call => SymbolHelper.FindContainingType(call.Callee))
            .Where(type => type?.ParentModule?.MetadataFile != null)
            .GroupBy(DecompiledTypes.GetKey)
            .Select(group => group.First())
            .ToList();
        Parallel.ForEach(calleeTypes, new ParallelOptions { MaxDegreeOfParallelism = 25 }, type => types.TryGet(type));

        foreach (var (callee, site) in found)
        {
            calls.Add(GetItem(callee, types), GetLocation(GetNameNode(site), decompiled));
        }
    }

    // The member as it is declared: the property of an accessor, the member in the extension
    // block of the static method it is compiled to, the definition of a member of a constructed type.
    private static IMember GetDeclaredMember(IMember member)
    {
        if (member is IMethod method)
        {
            member = method.AccessorOwner as IMember ?? ExtensionBlockMembers.GetDeclaredMember(method);
        }

        return member.MemberDefinition ?? member;
    }

    // The same for a symbol of a source project. What is in a lambda or a local function is in
    // the member they are written in.
    private static ISymbol GetDeclaredSymbol(ISymbol symbol)
    {
        while (symbol != null)
        {
            if (symbol is IMethodSymbol { MethodKind: MethodKind.LocalFunction or MethodKind.AnonymousFunction })
            {
                symbol = symbol.ContainingSymbol;
            }
            else if (symbol is IMethodSymbol { AssociatedSymbol: IPropertySymbol or IEventSymbol } accessor)
            {
                symbol = accessor.AssociatedSymbol;
            }
            else if (symbol is IMethodSymbol { IsPartialDefinition: true, PartialImplementationPart: { } implementation })
            {
                symbol = implementation;
            }
            else
            {
                break;
            }
        }

        return symbol?.OriginalDefinition;
    }

    // The members a symbol of a source project overrides, and the interface members it implements
    private static IEnumerable<ISymbol> GetBaseSymbols(ISymbol symbol)
    {
        var found = new List<ISymbol>();

        void Add(ISymbol baseSymbol)
        {
            baseSymbol = baseSymbol?.OriginalDefinition;
            if (baseSymbol != null && !found.Contains(baseSymbol, SymbolEqualityComparer.Default))
            {
                found.Add(baseSymbol);
            }
        }

        for (var overridden = GetOverridden(symbol); overridden != null; overridden = GetOverridden(overridden))
        {
            Add(overridden);
        }

        var type = symbol.ContainingType;
        if (type != null)
        {
            foreach (var implemented in type.AllInterfaces)
            {
                foreach (var interfaceMember in implemented.GetMembers())
                {
                    if (interfaceMember.Kind != symbol.Kind)
                    {
                        continue;
                    }

                    var implementation = type.FindImplementationForInterfaceMember(interfaceMember);
                    if (SymbolEqualityComparer.Default.Equals(implementation?.OriginalDefinition, symbol))
                    {
                        Add(interfaceMember);
                    }
                }
            }
        }

        return found;
    }

    private static ISymbol GetOverridden(ISymbol symbol)
    {
        return symbol switch
        {
            IMethodSymbol method => method.OverriddenMethod,
            IPropertySymbol property => property.OverriddenProperty,
            IEventSymbol @event => @event.OverriddenEvent,
            _ => null
        };
    }

    // Where a member of a compiled assembly is declared: in the source when a source project
    // declares it, in the decompiled code of its type otherwise. Null when it is declared in
    // neither, as a constructor that isn't written out.
    private CallHierarchyMember GetItem(IMember member, DecompiledTypes types)
    {
        var roslynSymbol = _symbolMapper.ToRoslyn(member);
        if (roslynSymbol != null && roslynSymbol.Locations.Any(location => location.IsInSource))
        {
            return GetSourceItem(roslynSymbol);
        }

        var rootType = SymbolHelper.FindContainingType(member);
        if (rootType?.ParentModule?.MetadataFile == null)
        {
            return null;
        }

        var decompiled = types.TryGet(rootType);
        if (decompiled == null)
        {
            return null;
        }

        var declaration = FindDeclaration(decompiled.SyntaxTree, member);
        return declaration == null ? null : GetItem(member, declaration, decompiled);
    }

    // The same for a symbol the source projects know: it is declared in one of them, or in one
    // of the assemblies they reference
    private CallHierarchyMember GetItem(ISymbol symbol, string projectAssemblyFilePath, DecompiledTypes types)
    {
        if (symbol.Locations.Any(location => location.IsInSource))
        {
            return GetSourceItem(symbol);
        }

        if (projectAssemblyFilePath == null)
        {
            return null;
        }

        return _symbolMapper.ToIlSpy(symbol, projectAssemblyFilePath) is IMember member
            ? GetItem(GetDeclaredMember(member), types)
            : null;
    }

    private static CallHierarchyMember GetItem(IMember member, AstNode declaration, DecompiledType decompiled)
    {
        var kind = member switch
        {
            IMethod { IsConstructor: true } => "Constructor",
            IMethod => "Method",
            IProperty => "Property",
            IEvent => "Event",
            _ => "Field"
        };

        return new CallHierarchyMember
        {
            Name = GetName(member),
            Kind = kind,
            ContainerName = member.DeclaringTypeDefinition?.FullName,
            Location = GetLocation(declaration.FindNameIdentifier(member.Name), decompiled)
        };
    }

    // Type.Member(ParameterTypes), written as C# writes them: List<T>.Add(T)
    private static string GetName(IMember member)
    {
        try
        {
            var ambience = new CSharpAmbience
            {
                ConversionFlags = ConversionFlags.ShowDeclaringType |
                                  ConversionFlags.ShowParameterList |
                                  ConversionFlags.ShowTypeParameterList
            };
            return ambience.ConvertSymbol(member);
        }
        catch (Exception)
        {
            return $"{member.DeclaringTypeDefinition?.Name}.{member.Name}";
        }
    }

    private CallHierarchyMember GetSourceItem(ISymbol symbol)
    {
        var location = symbol?.Locations.FirstOrDefault(l => l.IsInSource);
        if (location == null)
        {
            return null;
        }

        var kind = symbol switch
        {
            IMethodSymbol { MethodKind: MethodKind.Constructor or MethodKind.StaticConstructor } => "Constructor",
            IMethodSymbol => "Method",
            IPropertySymbol => "Property",
            IEventSymbol => "Event",
            _ => "Field"
        };

        var sourceFileInfo = GetLocation(location);
        sourceFileInfo.ContainingTypeFullName = symbol.ContainingType?.GetMetadataName();
        sourceFileInfo.ContainingTypeShortName = symbol.ContainingType?.Name;
        return new CallHierarchyMember
        {
            Name = symbol.ToDisplayString(NameFormat),
            Kind = kind,
            ContainerName = symbol.ContainingType?.ToDisplayString(),
            Location = sourceFileInfo
        };
    }

    private SourceFileInfo GetLocation(Location location)
    {
        var sourceFileInfo = location.GetSourceLineInfo(_workspace);
        var lineSpan = location.GetMappedLineSpan();
        sourceFileInfo.EndColumn = lineSpan.EndLinePosition.Line == lineSpan.StartLinePosition.Line
            ? lineSpan.EndLinePosition.Character + 1
            : sourceFileInfo.Column;
        return sourceFileInfo;
    }

    private static DecompileInfo GetLocation(AstNode node, DecompiledType decompiled)
    {
        var location = new DecompileInfo
        {
            SourceText = decompiled.Lines[node.StartLocation.Line - 1].Trim()
        };
        location.FillFromAstNode(node);
        location.FillFromContainingType(decompiled.RootType);
        // The location is of one line
        if (node.EndLocation.Line != node.StartLocation.Line)
        {
            location.EndColumn = location.StartColumn;
        }

        return location;
    }

    // What names the member in a usage of it: Run in target.Run(1), Target in new Target()
    private static AstNode GetNameNode(AstNode usage)
    {
        switch (usage)
        {
            case InvocationExpression invocation:
                return GetNameNode(invocation.Target);
            case MemberReferenceExpression memberReference when memberReference.MemberNameToken != null:
                return memberReference.MemberNameToken;
            case IdentifierExpression identifier when identifier.IdentifierToken != null:
                return identifier.IdentifierToken;
            case ObjectCreateExpression objectCreate when objectCreate.Type != null:
                return objectCreate.Type;
            default:
                return usage;
        }
    }

    // The declaration of a member in the decompiled code of its root type
    private static AstNode FindDeclaration(AstNode node, IMember member)
    {
        if (node.IsMemberNode())
        {
            return node.GetSymbol() is IMember declared && declared.AreSameUsingToken(member) ? node : null;
        }

        foreach (var child in node.Children)
        {
            var declaration = FindDeclaration(child, member);
            if (declaration != null)
            {
                return declaration;
            }
        }

        return null;
    }

    private record DecompiledType(ITypeDefinition RootType, SyntaxTree SyntaxTree, string SourceText)
    {
        public string[] Lines { get; } = SourceText.Split(new[] { "\r\n" }, StringSplitOptions.None);
    }

    // The root types decompiled for one request: several members of an answer are often of the
    // same type
    private class DecompiledTypes
    {
        private readonly DecompilerFactory _decompilerFactory;
        private readonly ConcurrentDictionary<string, Lazy<DecompiledType>> _types = new();

        public DecompiledTypes(DecompilerFactory decompilerFactory)
        {
            _decompilerFactory = decompilerFactory;
        }

        public static string GetKey(ITypeDefinition rootType)
        {
            return $"{rootType.ParentModule.MetadataFile.FileName}|{rootType.ReflectionName}";
        }

        public DecompiledType Get(ITypeDefinition rootType)
        {
            return _types.GetOrAdd(GetKey(rootType), _ => new Lazy<DecompiledType>(() =>
            {
                var decompiler = _decompilerFactory.Get(rootType.ParentModule.MetadataFile.FileName);
                var (syntaxTree, sourceText) = decompiler.Run(rootType);
                return new DecompiledType(rootType, syntaxTree, sourceText);
            })).Value;
        }

        // Null for a type that can't be decompiled: what is declared in it is left out of the answer
        public DecompiledType TryGet(ITypeDefinition rootType)
        {
            try
            {
                return Get(rootType);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    // The calls of an answer: one for each member, with all the places it is called at
    private class Calls
    {
        private readonly List<CallHierarchyCall> _calls = new();
        private readonly Dictionary<string, CallHierarchyCall> _byMember = new();
        private readonly HashSet<string> _sites = new();

        public void Add(CallHierarchyMember member, bool isInterfaceMember = false)
        {
            GetCall(member, isInterfaceMember);
        }

        public void Add(CallHierarchyMember member, ResponseLocation callSite)
        {
            var call = GetCall(member, false);
            // The same call can be found more than once: as the invocation and as what is invoked
            if (call != null && _sites.Add($"{GetKey(member.Location)}>{GetKey(callSite)}"))
            {
                call.CallSites.Add(callSite);
            }
        }

        public CallHierarchyResponse ToResponse()
        {
            var response = new CallHierarchyResponse();
            foreach (var call in _calls)
            {
                response.Calls.Add(call);
            }

            return response;
        }

        private CallHierarchyCall GetCall(CallHierarchyMember member, bool isInterfaceMember)
        {
            if (member == null)
            {
                return null;
            }

            var key = GetKey(member.Location);
            if (!_byMember.TryGetValue(key, out var call))
            {
                call = new CallHierarchyCall { Member = member, IsInterfaceMember = isInterfaceMember };
                _byMember.Add(key, call);
                _calls.Add(call);
            }

            return call;
        }

        private static string GetKey(ResponseLocation location)
        {
            var file = location switch
            {
                SourceFileInfo sourceFileInfo => sourceFileInfo.FileName,
                DecompileInfo decompileInfo => $"{decompileInfo.ParentAssemblyFilePath}|{decompileInfo.ContainingTypeFullName}",
                _ => null
            };
            return $"{file}:{location.Line}:{location.Column}";
        }
    }
}
