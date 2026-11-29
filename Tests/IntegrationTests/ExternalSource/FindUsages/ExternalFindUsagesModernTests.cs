using System;
using System.Collections.Generic;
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
    private const string CompiledExtensionUser = ModernSource.CompiledExtensionUser;
    private const string CompiledMarkedUser = "ModernLibraryUser.ModernMarkedUser";
    private const string CompiledDerivedMarkedUser = "ModernDerivedMarkUser.ModernDerivedMarkedUser";

    [TestCase("ModernOuter.Inner()", 12, "ModernOuter.Inner inner = new ModernOuter.Inner();")]
    [TestCase("InnerMethod()", 0, "inner.InnerMethod();")]
    [TestCase("inner.InnerField", 6, "inner.InnerField = 1;")]
    [TestCase("inner.InnerProp", 6, "inner.InnerProp = 2;")]
    [TestCase("Inner.Deepest()", 6, "ModernOuter.Inner.Deepest deepest = new ModernOuter.Inner.Deepest();")]
    [TestCase("DeepestMethod()", 0, "deepest.DeepestMethod();")]
    public void NestedTypeUsedByAnotherCompiledAssembly(string textToFind, int offset, string expectedLine)
    {
        var response = FindUsages(textToFind, offset);

        CollectionAssert.Contains(CompiledLines(response, CompiledUser), expectedLine);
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
        var response = FindUsagesFromDefinition(textToFind, offset);

        CollectionAssert.Contains(SourceLines(response), expectedLine);
    }

    // A member of an extension block is compiled to a static method, which is what compiled callers
    // reference. Source callers reference the member itself. Both have to be found, from source and
    // from the declaration in the decompiled block. The compiled user has one statement per member,
    // so the number of usages found there shows that no other member was mixed in.
    [TestCase("text.Thrice()", 5, "text.Thrice()", "var thrice = text.Thrice();")]
    [TestCase("text.Twice", 5, "get_Twice(text)", "var twice = text.Twice;|var direct = ModernExtensions.get_Twice(text);")]
    [TestCase("Thrice(4)", 0, "text.Thrice(7)", "var thriceAnd = text.Thrice(4);")]
    [TestCase("text.Width;", 5, "get_Width(text)|set_Width(text, 8)", "var width = text.Width;|text.Width = 5;")]
    [TestCase("Blank()", 0, "Blank()", "var blank = string.Blank();")]
    [TestCase("number.Thrice()", 7, "count.Thrice()", "var numberThrice = number.Thrice();")]
    [TestCase("Second()", 0, "items.Second()", "var second = new List<int>().Second();")]
    public void ExtensionBlockMember(string textToFind, int offset, string expectedCompiledContain, string expectedSourceLines)
    {
        var responses = new Dictionary<string, LocationsResponse>
        {
            ["from source"] = FindUsages(textToFind, offset),
            ["from the decompiled declaration"] = FindUsagesFromDefinition(textToFind, offset)
        };

        foreach (var started in responses)
        {
            AssertExtensionUsages(started.Key, started.Value, expectedCompiledContain, expectedSourceLines);
        }
    }

    // Starts from the call in the decompiled code of the compiled user rather than from a declaration
    [TestCase("text.Thrice()", "Thrice", "text.Thrice()", "var thrice = text.Thrice();")]
    [TestCase("get_Twice(text)", "get_Twice", "get_Twice(text)", "var twice = text.Twice;|var direct = ModernExtensions.get_Twice(text);")]
    [TestCase("text.Thrice(7)", "Thrice", "text.Thrice(7)", "var thriceAnd = text.Thrice(4);")]
    [TestCase("get_Width(text)", "get_Width", "get_Width(text)|set_Width(text, 8)", "var width = text.Width;|text.Width = 5;")]
    [TestCase("set_Width(text, 8)", "set_Width", "get_Width(text)|set_Width(text, 8)", "var width = text.Width;|text.Width = 5;")]
    [TestCase("Blank()", "Blank", "Blank()", "var blank = string.Blank();")]
    [TestCase("count.Thrice()", "Thrice", "count.Thrice()", "var numberThrice = number.Thrice();")]
    [TestCase("items.Second()", "Second", "items.Second()", "var second = new List<int>().Second();")]
    public void ExtensionBlockMemberFromDecompiledUsage(
        string decompiledLineContains,
        string decompiledToken,
        string expectedCompiledContain,
        string expectedSourceLines)
    {
        var response = Send(
            Endpoints.DecompileFindUsages,
            ModernSource.DecompiledExtensionUserRequest(decompiledLineContains, decompiledToken));

        AssertExtensionUsages("from a decompiled usage", response, expectedCompiledContain, expectedSourceLines);
    }

    private static void AssertExtensionUsages(
        string startedFrom,
        LocationsResponse response,
        string expectedCompiledContain,
        string expectedSourceLines)
    {
        var compiledLines = CompiledLines(response, CompiledExtensionUser);
        AssertLinesContain(startedFrom, expectedCompiledContain, compiledLines);

        var sourceLines = SourceLines(response);
        foreach (var expectedSourceLine in expectedSourceLines.Split('|'))
        {
            CollectionAssert.Contains(sourceLines, expectedSourceLine, startedFrom);
        }
    }

    // An attribute uses a constructor and, for named arguments, fields and properties. It can sit on
    // a type, a member, an accessor, a parameter, a type parameter or a return value.
    [TestCase("[ModernMark(typeof", 1, "[ModernMark(typeof(ModernPerson), Text = \"onType\")]")]
    [TestCase("[ModernMark(Num = 3", 1, "[ModernMark]|[ModernMark(Num = 1)]|[ModernMark(Text = \"onMethod\")]|[ModernMark] int markedParameter|ModernMark(Num = 2)|ModernMark(Num = 4)|ModernMark(Num = 5)|ModernMark(Num = 6)")]
    [TestCase("Text = \"inSource\"", 0, "Text = \"onType\"|Text = \"onMethod\"")]
    [TestCase("Num = 3", 0, "Num = 1|Num = 2|Num = 4|Num = 5|Num = 6")]
    public void AttributeUsedByAnotherCompiledAssembly(string textToFind, int offset, string expectedLinesContain)
    {
        var responses = new Dictionary<string, LocationsResponse>
        {
            ["from source"] = FindUsages(textToFind, offset),
            ["from the decompiled declaration"] = FindUsagesFromDefinition(textToFind, offset)
        };

        foreach (var started in responses)
        {
            AssertLinesContain(started.Key, expectedLinesContain, CompiledLines(started.Value, CompiledMarkedUser));
        }
    }

    // [DerivedMark(Num = 40)] sets a field of the base class of DerivedMarkAttribute. The assembly
    // using it has no reference to that base class at all, only to DerivedMarkAttribute.
    [Test]
    public void NamedArgumentOfDerivedAttribute()
    {
        var responses = new Dictionary<string, LocationsResponse>
        {
            ["from source"] = FindUsages("Num = 3", 0),
            ["from the decompiled declaration"] = FindUsagesFromDefinition("Num = 3", 0)
        };

        foreach (var started in responses)
        {
            AssertLinesContain(started.Key, "[DerivedMark(Num = 40)]", CompiledLines(started.Value, CompiledDerivedMarkedUser));
        }
    }

    // Every expected text is in one of the lines and there are no lines besides those
    private static void AssertLinesContain(string startedFrom, string expectedLinesContain, List<string> lines)
    {
        var found = $"{startedFrom}, found:\r\n{string.Join("\r\n", lines)}";
        var expected = expectedLinesContain.Split('|');
        foreach (var expectedText in expected)
        {
            Assert.True(lines.Any(line => line.Contains(expectedText)), $"No usage containing '{expectedText}' {found}");
        }

        Assert.AreEqual(expected.Length, lines.Count, found);
    }

    private static List<string> SourceLines(LocationsResponse response)
    {
        return response.Locations
            .Where(l => l.Type == LocationType.SourceCode)
            .Select(l => l.SourceText.Trim())
            .ToList();
    }

    private static List<string> CompiledLines(LocationsResponse response, string containingType)
    {
        return response.Locations
            .Where(l => l.Type == LocationType.Decompiled && l.ContainingTypeFullName == containingType)
            .Select(l => l.SourceText.Trim())
            .ToList();
    }

    // Goes to the definition from source, then asks for the usages of the declaration it landed on
    private static LocationsResponse FindUsagesFromDefinition(string textToFind, int offset)
    {
        var definition = (DecompileInfo)Send(Endpoints.DecompileGotoDefinition, SourceRequest(textToFind, offset))
            .Locations.Single();

        return Send(Endpoints.DecompileFindUsages, new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            Line = definition.Line,
            Column = definition.Column,
            AssemblyFilePath = definition.AssemblyFilePath,
            ParentAssemblyFilePath = definition.ParentAssemblyFilePath,
            ContainingTypeFullName = definition.ContainingTypeFullName
        });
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
        return ModernSource.Request(ModernSource.ExternalUser, textToFind, offset);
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
