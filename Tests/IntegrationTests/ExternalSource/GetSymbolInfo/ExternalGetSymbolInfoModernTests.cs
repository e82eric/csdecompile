using System.Collections.Generic;
using System.Linq;
using CsDecompileLib;
using CsDecompileLib.Roslyn;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace IntegrationTests;

// Symbol info of the members of the extension blocks of ModernLibrary, asked from a net10.0 project
[TestFixture]
public class ExternalGetSymbolInfoModernTests
{
    // What is described is the member as it is declared in the block: without the receiver as a
    // parameter, and a property as a property rather than as its accessor methods. Parameters are
    // name:type pairs, overloads the other members of the same name in the same block.
    // The full name has the generated name of the type the block is compiled to, a hash that is
    // not spelled out here.
    [TestCase("text.Thrice()", 5, "Thrice", "Method", "System.Int32", "", "Int32 Thrice(Int32 extra)")]
    [TestCase("Thrice(4)", 0, "Thrice", "Method", "System.Int32", "extra:System.Int32", "Int32 Thrice()")]
    [TestCase("text.Twice", 5, "Twice", "Property", "System.Int32", null, "")]
    [TestCase("get_Twice(text)", 0, "Twice", "Property", "System.Int32", null, "")]
    [TestCase("text.Width;", 5, "Width", "Property", "System.Int32", null, "")]
    [TestCase("text.Width = 5", 5, "Width", "Property", "System.Int32", null, "")]
    [TestCase("Blank()", 0, "Blank", "Method", "System.String", "", "")]
    [TestCase("number.Thrice()", 7, "Thrice", "Method", "System.Int32", "", "")]
    [TestCase("Second()", 0, "Second", "Method", "`0", "", "")]
    public void ExtensionBlockMember(
        string textToFind,
        int offset,
        string expectedName,
        string expectedKind,
        string expectedReturnType,
        string expectedParameters,
        string expectedOverloads)
    {
        var sourceRequest = ModernSource.Request(ModernSource.ExternalUser, textToFind, offset);
        var definition = (DecompileInfo)Execute<LocationsResponse>(Endpoints.DecompileGotoDefinition, sourceRequest)
            .Locations.Single();
        var symbolInfos = new Dictionary<string, SymbolInfo>
        {
            ["from source"] = Execute<SymbolInfo>(Endpoints.SymbolInfo, sourceRequest),
            ["from the decompiled declaration"] = Execute<SymbolInfo>(Endpoints.SymbolInfo, new DecompiledLocationRequest
            {
                Type = LocationType.Decompiled,
                Line = definition.Line,
                Column = definition.Column,
                AssemblyFilePath = definition.AssemblyFilePath,
                ParentAssemblyFilePath = definition.ParentAssemblyFilePath,
                ContainingTypeFullName = definition.ContainingTypeFullName
            })
        };

        foreach (var started in symbolInfos)
        {
            var symbolInfo = started.Value;
            Assert.AreEqual(expectedName, symbolInfo.DisplayName, started.Key);
            Assert.AreEqual(expectedKind, symbolInfo.Kind, started.Key);
            Assert.AreEqual("ModernLibrary", symbolInfo.ParentAssemblyName, started.Key);
            Assert.AreEqual("ModernLibrary", symbolInfo.HeaderProperties["Namespace"], started.Key);
            Assert.AreEqual(expectedReturnType, symbolInfo.Properties["ReturnType"], started.Key);
            Assert.AreEqual(expectedParameters, Parameters(symbolInfo), started.Key);
            Assert.AreEqual(expectedOverloads, Overloads(symbolInfo), started.Key);
            var fullName = (string)symbolInfo.Properties["FullName"];
            StringAssert.StartsWith("ModernLibrary.ModernExtensions+<G>$", fullName, started.Key);
            StringAssert.EndsWith("." + expectedName, fullName, started.Key);
        }
    }

    // From a usage in the decompiled code of a compiled assembly the answer is deliberately a
    // different one: what ILSpy resolves there, the static method the member is compiled to. It has
    // the receiver as its first parameter, a property is the method of one of its accessors, and
    // the overloads are those of the class, across the blocks.
    [TestCase("text.Thrice()", "Thrice", "System.Int32", "s:System.String", "Int32 Thrice(String s, Int32 extra)")]
    [TestCase("get_Twice(text)", "get_Twice", "System.Int32", "s:System.String", "")]
    [TestCase("text.Thrice(7)", "Thrice", "System.Int32", "s:System.String|extra:System.Int32", "Int32 Thrice(String s)|Int32 Thrice(Int32 n)")]
    [TestCase("get_Width(text)", "get_Width", "System.Int32", "s:System.String", "")]
    [TestCase("set_Width(text, 8)", "set_Width", "System.Void", "s:System.String|value:System.Int32", "")]
    [TestCase("Blank()", "Blank", "System.String", "", "")]
    [TestCase("count.Thrice()", "Thrice", "System.Int32", "n:System.Int32", "Int32 Thrice(String s, Int32 extra)")]
    [TestCase("items.Second()", "Second", "System.Int32", "list:System.Collections.Generic.List`1[[System.Int32]]", "")]
    public void ExtensionBlockMemberFromDecompiledUsage(
        string decompiledLineContains,
        string expectedName,
        string expectedReturnType,
        string expectedParameters,
        string expectedOverloads)
    {
        var symbolInfo = Execute<SymbolInfo>(
            Endpoints.SymbolInfo,
            ModernSource.DecompiledExtensionUserRequest(decompiledLineContains, expectedName));

        Assert.AreEqual(expectedName, symbolInfo.DisplayName);
        Assert.AreEqual("Method", symbolInfo.Kind);
        Assert.AreEqual("ModernLibrary", symbolInfo.ParentAssemblyName);
        Assert.AreEqual("ModernLibrary", symbolInfo.HeaderProperties["Namespace"]);
        Assert.AreEqual("ModernLibrary.ModernExtensions." + expectedName, symbolInfo.Properties["FullName"]);
        Assert.AreEqual(expectedReturnType, symbolInfo.Properties["ReturnType"]);
        Assert.AreEqual(expectedParameters, Parameters(symbolInfo));
        Assert.AreEqual(expectedOverloads, Overloads(symbolInfo));
    }

    // One symbol of each other kind, from source, from its declaration in decompiled code and from
    // its use in the decompiled code of a compiled assembly. An enum member is a field.
    [TestCase("InnerMethod()", 0, ".InnerMethod();", "InnerMethod", "Method", "ModernLibrary.ModernOuter+Inner.InnerMethod")]
    [TestCase("Arity<string>(1)", 0, "Arity<string>(3)", "Arity", "Method", "ModernLibrary.ModernApi.Arity")]
    [TestCase("inner.InnerProp", 6, ".InnerProp = 2", "InnerProp", "Property", "ModernLibrary.ModernOuter+Inner.InnerProp")]
    [TestCase("InnerEvent +=", 0, "InnerEvent +=", "InnerEvent", "Event", "ModernLibrary.ModernOuter+Inner.InnerEvent")]
    [TestCase("inner.InnerField", 6, ".InnerField = 1", "InnerField", "Field", "ModernLibrary.ModernOuter+Inner.InnerField")]
    [TestCase("ModernColor.Green", 12, "ModernColor.Green", "Green", "Field", "ModernLibrary.ModernColor.Green")]
    [TestCase("ModernColor.Green", 0, "ModernColor.Green", "ModernColor", "TypeDefinition", "ModernLibrary.ModernColor")]
    [TestCase("ModernAttributed(1)", 0, null, ".ctor", "Constructor", "ModernLibrary.ModernAttributed..ctor")]
    public void SymbolOfEachKindFromEveryStart(
        string textToFind,
        int offset,
        string decompiledUsageLineContains,
        string expectedName,
        string expectedKind,
        string expectedFullName)
    {
        var requests = ModernSource.RequestsFromEveryStart(textToFind, offset, decompiledUsageLineContains, expectedName);
        foreach (var started in requests)
        {
            var symbolInfo = Execute<SymbolInfo>(Endpoints.SymbolInfo, started.Value);

            Assert.AreEqual(expectedName, symbolInfo.DisplayName, started.Key);
            Assert.AreEqual(expectedKind, symbolInfo.Kind, started.Key);
            Assert.AreEqual("ModernLibrary", symbolInfo.ParentAssemblyName, started.Key);
            Assert.AreEqual(expectedFullName, symbolInfo.Properties["FullName"], started.Key);
        }
    }

    // int + int is declared nowhere in source and has no counterpart in a compiled assembly
    [Test]
    public void BuiltInOperatorIsReportedAsNotFound()
    {
        var response = TestHarness.DotNetCoreIoClient.ExecuteCommand<DecompiledLocationRequest, SymbolInfo>(
            new CommandPacket<DecompiledLocationRequest>
            {
                Command = Endpoints.SymbolInfo,
                Arguments = ModernSource.Request(ModernSource.ExternalUser, "number + 2", 7)
            });

        Assert.False(response.Success);
        Assert.AreEqual("MEMBER_NOT_FOUND System.Int32.op_Addition", response.Message);
    }

    // name:type of each parameter, null when the symbol is not a method
    private static string Parameters(SymbolInfo symbolInfo)
    {
        if (!symbolInfo.Properties.TryGetValue("Parameters", out var parameters))
        {
            return null;
        }

        return string.Join("|", ((JObject)parameters).Properties().Select(p => $"{p.Name}:{p.Value}"));
    }

    private static string Overloads(SymbolInfo symbolInfo)
    {
        return symbolInfo.Properties.TryGetValue("Overloads", out var overloads)
            ? string.Join("|", ((JArray)overloads).Select(o => o.ToString()))
            : "";
    }

    private static TResponse Execute<TResponse>(string command, DecompiledLocationRequest arguments)
    {
        var response = TestHarness.DotNetCoreIoClient.ExecuteCommand<DecompiledLocationRequest, TResponse>(
            new CommandPacket<DecompiledLocationRequest> { Command = command, Arguments = arguments });

        Assert.True(response.Success, response.Message);
        return response.Body;
    }
}
