using System;
using System.IO;
using System.Linq;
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
