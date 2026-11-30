using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsDecompileLib;
using CsDecompileLib.GetSource;
using NUnit.Framework;

namespace IntegrationTests;

// The source files of LibraryThatReferencesModernLibrary, where the tests of modern C# start from.
// A position is given as a piece of text that is unique in the file.
public static class ModernSource
{
    public const string ExternalUser = "ModernExternalUser.cs";
    public const string CompiledExtensionUser = "ModernLibraryUser.ModernExtensionUser";
    public const string CompiledNestedUser = "ModernLibraryUser.ModernNestedUser";

    // A request for the first place textToFind is at in the file, offset characters into it
    public static DecompiledLocationRequest Request(string fileName, string textToFind, int offset)
    {
        var filePath = TestHarness.GetLibraryThatReferencesModernLibraryFilePath(fileName);
        var lines = File.ReadAllLines(filePath);
        var lineIndex = Array.FindIndex(lines, l => l.Contains(textToFind));
        Assert.GreaterOrEqual(lineIndex, 0, $"'{textToFind}' not found in {filePath}");

        return new DecompiledLocationRequest
        {
            FileName = filePath,
            Type = LocationType.SourceCode,
            Line = lineIndex + 1,
            Column = lines[lineIndex].IndexOf(textToFind, StringComparison.Ordinal) + offset
        };
    }

    // A request for a position in the decompiled code of ModernExtensionUser, the compiled class
    // that uses every member of the extension blocks: on token, in the line that has lineContains
    public static DecompiledLocationRequest DecompiledExtensionUserRequest(string lineContains, string token)
    {
        return DecompiledUserRequest("text.Thrice()", 5, CompiledExtensionUser, lineContains, token);
    }

    // The same in ModernNestedUser, the compiled class that uses one member of each other kind
    public static DecompiledLocationRequest DecompiledNestedUserRequest(string lineContains, string token)
    {
        return DecompiledUserRequest("InnerMethod()", 0, CompiledNestedUser, lineContains, token);
    }

    // A request for the declaration in decompiled code that go to definition lands on from source
    public static DecompiledLocationRequest DecompiledDeclarationRequest(string textToFind, int offset)
    {
        var definitions = TestHarness.DotNetCoreIoClient.ExecuteCommand<DecompiledLocationRequest, LocationsResponse>(
            new CommandPacket<DecompiledLocationRequest>
            {
                Command = Endpoints.DecompileGotoDefinition,
                Arguments = Request(ExternalUser, textToFind, offset)
            });
        Assert.True(definitions.Success, definitions.Message);
        var definition = (DecompileInfo)definitions.Body.Locations.Single();

        return new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            Line = definition.Line,
            Column = definition.Column,
            AssemblyFilePath = definition.AssemblyFilePath,
            ParentAssemblyFilePath = definition.ParentAssemblyFilePath,
            ContainingTypeFullName = definition.ContainingTypeFullName
        };
    }

    // A request for a position in the decompiled code go to definition lands in from source: in the
    // first line that matches lineRegex, on the group named token of tokenRegex
    public static DecompiledLocationRequest DecompiledTokenRequest(string textToFind, string lineRegex, string tokenRegex)
    {
        var declaration = DecompiledDeclarationRequest(textToFind, 0);
        var decompiled = TestHarness.DotNetCoreIoClient.ExecuteCommand<DecompileInfo, DecompiledSourceResponse>(
            new CommandPacket<DecompileInfo>
            {
                Command = Endpoints.DecompiledSource,
                Arguments = new DecompileInfo
                {
                    Line = declaration.Line,
                    Column = declaration.Column,
                    AssemblyFilePath = declaration.AssemblyFilePath,
                    ParentAssemblyFilePath = declaration.ParentAssemblyFilePath,
                    ContainingTypeFullName = declaration.ContainingTypeFullName
                }
            });
        Assert.True(decompiled.Success, decompiled.Message);
        var lines = decompiled.Body.SourceText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        var lineIndex = Array.FindIndex(lines, l => Regex.IsMatch(l, lineRegex));
        Assert.GreaterOrEqual(lineIndex, 0, $"'{lineRegex}' not found in:\r\n{decompiled.Body.SourceText}");

        declaration.Line = lineIndex + 1;
        declaration.Column = Regex.Match(lines[lineIndex], tokenRegex).Groups["token"].Index + 1;
        return declaration;
    }

    // The requests for one symbol from every place a request can start at: its use in
    // ModernExternalUser.cs, its declaration in decompiled code and, when usageLineContains is
    // given, its use in the decompiled code of ModernNestedUser
    public static Dictionary<string, DecompiledLocationRequest> RequestsFromEveryStart(
        string textToFind,
        int offset,
        string usageLineContains,
        string usageToken)
    {
        var result = new Dictionary<string, DecompiledLocationRequest>
        {
            ["from source"] = Request(ExternalUser, textToFind, offset),
            ["from the decompiled declaration"] = DecompiledDeclarationRequest(textToFind, offset)
        };
        if (usageLineContains != null)
        {
            result["from a decompiled usage"] = DecompiledNestedUserRequest(usageLineContains, usageToken);
        }

        return result;
    }

    // The same for any class of ModernLibraryUser. The usages of a member the class uses are the
    // way to its location, usedMemberText is where that member is at in ModernExternalUser.cs.
    public static DecompiledLocationRequest DecompiledUserRequest(
        string usedMemberText,
        int usedMemberOffset,
        string containingType,
        string lineContains,
        string token)
    {
        var client = TestHarness.DotNetCoreIoClient;

        var usages = client.ExecuteCommand<DecompiledLocationRequest, LocationsResponse>(
            new CommandPacket<DecompiledLocationRequest>
            {
                Command = Endpoints.DecompileFindUsages,
                Arguments = Request(ExternalUser, usedMemberText, usedMemberOffset)
            });
        Assert.True(usages.Success, usages.Message);
        var user = usages.Body.Locations
            .OfType<DecompileInfo>()
            .First(l => l.ContainingTypeFullName == containingType);

        var decompiled = client.ExecuteCommand<DecompileInfo, DecompiledSourceResponse>(
            new CommandPacket<DecompileInfo> { Command = Endpoints.DecompiledSource, Arguments = user });
        Assert.True(decompiled.Success, decompiled.Message);
        var lines = decompiled.Body.SourceText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        var lineIndex = Array.FindIndex(lines, l => l.Contains(lineContains));
        Assert.GreaterOrEqual(lineIndex, 0, $"'{lineContains}' not found in:\r\n{decompiled.Body.SourceText}");

        return new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            Line = lineIndex + 1,
            Column = lines[lineIndex].IndexOf(token, StringComparison.Ordinal) + 1,
            AssemblyFilePath = user.AssemblyFilePath,
            ParentAssemblyFilePath = user.ParentAssemblyFilePath,
            ContainingTypeFullName = user.ContainingTypeFullName
        };
    }
}
