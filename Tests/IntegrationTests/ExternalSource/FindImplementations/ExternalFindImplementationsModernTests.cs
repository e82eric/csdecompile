using System.Linq;
using CsDecompileLib;
using NUnit.Framework;

namespace IntegrationTests;

[TestFixture]
public class ExternalFindImplementationsModernTests
{
    // A member of an extension block can't be overridden or implemented, so asking for its
    // implementations gives what it gives for any other static method in a compiled assembly.
    // That is: it succeeds and finds nothing. The first two cases are the ordinary methods.
    [TestCase("ArrInt(", 0)]
    [TestCase("Classic()", 0)]
    [TestCase("text.Thrice()", 5)]
    [TestCase("text.Twice", 5)]
    [TestCase("text.Width;", 5)]
    [TestCase("Second()", 0)]
    public void StaticAndExtensionBlockMembersHaveNoImplementations(string textToFind, int offset)
    {
        var response = Execute(
            Endpoints.DecompileFindImplementations,
            ModernSource.Request(ModernSource.ExternalUser, textToFind, offset));

        AssertNoImplementations(response);
    }

    // The same, asked from the declaration in the decompiled code
    [TestCase("ArrInt(", 0)]
    [TestCase("Classic()", 0)]
    [TestCase("text.Thrice()", 5)]
    [TestCase("text.Twice", 5)]
    [TestCase("text.Width;", 5)]
    [TestCase("Second()", 0)]
    public void FromDecompiledDeclarationHaveNoImplementations(string textToFind, int offset)
    {
        var definitions = Execute(
            Endpoints.DecompileGotoDefinition,
            ModernSource.Request(ModernSource.ExternalUser, textToFind, offset));
        Assert.True(definitions.Success, definitions.Message);
        var definition = (DecompileInfo)definitions.Body.Locations.Single();

        var response = Execute(Endpoints.DecompileFindImplementations, new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            Line = definition.Line,
            Column = definition.Column,
            AssemblyFilePath = definition.AssemblyFilePath,
            ParentAssemblyFilePath = definition.ParentAssemblyFilePath,
            ContainingTypeFullName = definition.ContainingTypeFullName
        });

        AssertNoImplementations(response);
    }

    // The same, asked from a usage in the decompiled code of a compiled assembly, where a property
    // of an extension block shows as a call to the static method of its accessor
    [TestCase("text.Thrice()", "Thrice")]
    [TestCase("get_Twice(text)", "get_Twice")]
    [TestCase("text.Thrice(7)", "Thrice")]
    [TestCase("get_Width(text)", "get_Width")]
    [TestCase("set_Width(text, 8)", "set_Width")]
    [TestCase("Blank()", "Blank")]
    [TestCase("count.Thrice()", "Thrice")]
    [TestCase("items.Second()", "Second")]
    public void FromDecompiledUsageHaveNoImplementations(string decompiledLineContains, string decompiledToken)
    {
        var response = Execute(
            Endpoints.DecompileFindImplementations,
            ModernSource.DecompiledExtensionUserRequest(decompiledLineContains, decompiledToken));

        AssertNoImplementations(response);
    }

    // Members of the other kinds that are not virtual, from source, from their declaration in
    // decompiled code and from their use in the decompiled code of a compiled assembly
    [TestCase("ModernOuter.Inner()", 12, "new ModernOuter.Inner()", "Inner")]
    [TestCase("InnerMethod()", 0, ".InnerMethod();", "InnerMethod")]
    [TestCase("Arity<string>(1)", 0, "Arity<string>(3)", "Arity")]
    [TestCase("inner.InnerProp", 6, ".InnerProp = 2", "InnerProp")]
    [TestCase("InnerEvent +=", 0, "InnerEvent +=", "InnerEvent")]
    [TestCase("ModernAttributed(1)", 0, null, null)]
    public void MemberOfEachKindFromEveryStartHasNoImplementations(
        string textToFind,
        int offset,
        string decompiledUsageLineContains,
        string decompiledUsageToken)
    {
        var requests = ModernSource.RequestsFromEveryStart(textToFind, offset, decompiledUsageLineContains, decompiledUsageToken);
        foreach (var started in requests)
        {
            var response = Execute(Endpoints.DecompileFindImplementations, started.Value);

            Assert.True(response.Success, $"{started.Key}: {response.Message}");
            CollectionAssert.IsEmpty(response.Body.Locations.Select(l => l.SourceText), started.Key);
        }
    }

    // A type parameter in decompiled code stands for the type or method that declares it
    [TestCase("Take(1)", "public void Take\\(T item\\)", "Take\\((?<token>T) item\\)")]
    [TestCase("GenericParam(new List<int>", "GenericParam<T>\\(List<T> items\\)", "List<(?<token>T)> items")]
    public void TypeParameterInDecompiledCodeHasNoImplementations(string textToFind, string lineToFind, string tokenToRequest)
    {
        var response = Execute(
            Endpoints.DecompileFindImplementations,
            ModernSource.DecompiledTokenRequest(textToFind, lineToFind, tokenToRequest));

        AssertNoImplementations(response);
    }

    // int + int is declared nowhere in source and has no counterpart in a compiled assembly
    [Test]
    public void BuiltInOperatorIsReportedAsNotFound()
    {
        var response = Execute(
            Endpoints.DecompileFindImplementations,
            ModernSource.Request(ModernSource.ExternalUser, "number + 2", 7));

        Assert.False(response.Success);
        Assert.AreEqual("MEMBER_NOT_FOUND System.Int32.op_Addition", response.Message);
    }

    private static void AssertNoImplementations(ResponsePacket<LocationsResponse> response)
    {
        Assert.True(response.Success, response.Message);
        CollectionAssert.IsEmpty(response.Body.Locations.Select(l => l.SourceText));
    }

    private static ResponsePacket<LocationsResponse> Execute(string command, DecompiledLocationRequest arguments)
    {
        return TestHarness.DotNetCoreIoClient.ExecuteCommand<DecompiledLocationRequest, LocationsResponse>(
            new CommandPacket<DecompiledLocationRequest> { Command = command, Arguments = arguments });
    }
}
