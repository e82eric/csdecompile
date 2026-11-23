using System;
using System.IO;
using System.Linq;
using CsDecompileLib;
using NUnit.Framework;

namespace IntegrationTests;

// Find usages from a net10.0 project of symbols in a compiled library (ModernLibrary) that are also
// used by a second compiled library (ModernLibraryUser). The starting position is found by searching
// the source file for a piece of text.
[TestFixture]
public class ExternalFindUsagesModernTests
{
    private const string CompiledUser = "ModernLibraryUser.ModernNestedUser";

    private static readonly string FilePath =
        TestHarness.GetLibraryThatReferencesModernLibraryFilePath("ModernExternalUser.cs");

    [TestCase("ModernOuter.Inner()", 12, "ModernOuter.Inner inner = new ModernOuter.Inner();")]
    [TestCase("InnerMethod()", 0, "inner.InnerMethod();")]
    [TestCase("inner.InnerField", 6, "inner.InnerField = 1;")]
    [TestCase("inner.InnerProp", 6, "inner.InnerProp = 2;")]
    [TestCase("Inner.Deepest()", 6, "ModernOuter.Inner.Deepest deepest = new ModernOuter.Inner.Deepest();")]
    [TestCase("DeepestMethod()", 0, "deepest.DeepestMethod();")]
    public void NestedTypeUsedByAnotherCompiledAssembly(string textToFind, int offset, string expectedLine)
    {
        var response = FindUsages(textToFind, offset);

        var inCompiledUser = response.Locations
            .Where(l => l.Type == LocationType.Decompiled && l.ContainingTypeFullName == CompiledUser)
            .Select(l => l.SourceText.Trim())
            .ToList();
        CollectionAssert.Contains(inCompiledUser, expectedLine);
    }

    // Goes to the definition first, then asks for the usages of the declaration it landed on in the
    // decompiled code. The usages in the source projects have to be part of the answer.
    [TestCase("ModernOuter.Inner()", 12, "var inner = new ModernOuter.Inner();")]
    [TestCase("InnerMethod()", 0, "inner.InnerMethod();")]
    [TestCase("InnerEvent +=", 0, "inner.InnerEvent += (s, e) => { };")]
    [TestCase("inner.InnerField", 6, "var innerField = inner.InnerField;")]
    [TestCase("inner.InnerProp", 6, "var innerProp = inner.InnerProp;")]
    [TestCase("Inner.Deepest()", 6, "var deepest = new ModernOuter.Inner.Deepest();")]
    [TestCase("DeepestMethod()", 0, "deepest.DeepestMethod();")]
    [TestCase("ModernGeneric<int>()", 0, "var generic = new ModernGeneric<int>();")]
    [TestCase("GenEvent +=", 0, "generic.GenEvent += (s, e) => { };")]
    [TestCase("Take(1)", 0, "generic.Take(1);")]
    [TestCase("generic.GenProp", 8, "var genericProp = generic.GenProp;")]
    public void FromDecompiledDeclarationIncludesSourceUsages(string textToFind, int offset, string expectedLine)
    {
        var definition = (DecompileInfo)Send(Endpoints.DecompileGotoDefinition, SourceRequest(textToFind, offset))
            .Locations.Single();

        var response = Send(Endpoints.DecompileFindUsages, new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            Line = definition.Line,
            Column = definition.Column,
            AssemblyFilePath = definition.AssemblyFilePath,
            ParentAssemblyFilePath = definition.ParentAssemblyFilePath,
            ContainingTypeFullName = definition.ContainingTypeFullName
        });

        var inSource = response.Locations
            .Where(l => l.Type == LocationType.SourceCode)
            .Select(l => l.SourceText.Trim())
            .ToList();
        CollectionAssert.Contains(inSource, expectedLine);
    }

    // int + int is declared nowhere in source and has no counterpart Roslyn can point at
    [Test]
    public void BuiltInOperatorIsReportedAsNotFound()
    {
        var response = Execute(Endpoints.DecompileFindUsages, SourceRequest("number + 2", 7));

        Assert.False(response.Success);
        Assert.AreEqual("MEMBER_NOT_FOUND System.Int32.op_Addition", response.Message);
    }

    [TestCase("namespace ModernLibrary;", 10, "NAMESPACE_NOT_SUPPORTED ModernLibrary")]
    [TestCase("using System;", 6, "NAMESPACE_NOT_SUPPORTED System")]
    public void NamespaceInDecompiledCodeIsReportedAsNotSupported(string lineToFind, int offset, string expectedMessage)
    {
        var source = GotoDefinitionHelper.Run(
            TestHarness.DotNetCoreIoClient,
            new CommandPacket<DecompiledLocationRequest>
            {
                Command = Endpoints.DecompileGotoDefinition,
                Arguments = SourceRequest("OuterEvent +=", 0)
            }).Body;
        var location = (DecompileInfo)source.Location;
        var lines = source.SourceText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        var lineIndex = Array.FindIndex(lines, l => l.StartsWith(lineToFind));
        Assert.GreaterOrEqual(lineIndex, 0, $"'{lineToFind}' not found in the decompiled source");

        var response = Execute(Endpoints.DecompileFindUsages, new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            Line = lineIndex + 1,
            Column = offset + 1,
            AssemblyFilePath = location.AssemblyFilePath,
            ParentAssemblyFilePath = location.ParentAssemblyFilePath,
            ContainingTypeFullName = location.ContainingTypeFullName
        });

        Assert.False(response.Success);
        Assert.AreEqual(expectedMessage, response.Message);
    }

    private static LocationsResponse FindUsages(string textToFind, int offset)
    {
        return Send(Endpoints.DecompileFindUsages, SourceRequest(textToFind, offset));
    }

    private static DecompiledLocationRequest SourceRequest(string textToFind, int offset)
    {
        var lines = File.ReadAllLines(FilePath);
        var lineIndex = Array.FindIndex(lines, l => l.Contains(textToFind));
        Assert.GreaterOrEqual(lineIndex, 0, $"'{textToFind}' not found in {FilePath}");

        return new DecompiledLocationRequest
        {
            FileName = FilePath,
            Type = LocationType.SourceCode,
            Line = lineIndex + 1,
            Column = lines[lineIndex].IndexOf(textToFind, StringComparison.Ordinal) + offset
        };
    }

    private static LocationsResponse Send(string command, DecompiledLocationRequest arguments)
    {
        var response = Execute(command, arguments);

        Assert.True(response.Success, response.Message);
        return response.Body;
    }

    private static ResponsePacket<LocationsResponse> Execute(string command, DecompiledLocationRequest arguments)
    {
        return TestHarness.DotNetCoreIoClient
            .ExecuteCommand<DecompiledLocationRequest, LocationsResponse>(
                new CommandPacket<DecompiledLocationRequest> { Command = command, Arguments = arguments });
    }
}
