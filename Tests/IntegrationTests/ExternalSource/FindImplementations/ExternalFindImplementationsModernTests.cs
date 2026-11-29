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
