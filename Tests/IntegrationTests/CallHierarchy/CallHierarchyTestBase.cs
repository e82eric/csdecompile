using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CsDecompileLib;
using CsDecompileLib.CallHierarchy;
using CsDecompileLib.GetSource;
using NUnit.Framework;

namespace IntegrationTests;

// A member that is expected in an answer: what it is called, where it is declared, and the lines
// it is called at
public class ExpectedCall
{
    public ExpectedCall(
        LocationType type,
        string name,
        string kind,
        string containingTypeFullName,
        string declarationLine,
        params string[] callSiteLines)
    {
        Type = type;
        Name = name;
        Kind = kind;
        ContainingTypeFullName = containingTypeFullName;
        DeclarationLine = declarationLine;
        CallSiteLines = callSiteLines;
    }

    public LocationType Type { get; }
    public string Name { get; }
    public string Kind { get; }
    public string ContainingTypeFullName { get; }
    public string DeclarationLine { get; }
    public string[] CallSiteLines { get; }
    public bool IsInterfaceMember { get; set; }
}

public class CallHierarchyTestBase : ExternalTestBase
{
    protected const string Framework = "LibraryThatJustReferencesFramework";

    protected ResponsePacket<CallHierarchyResponse> Execute(string command, DecompiledLocationRequest arguments)
    {
        var request = new CommandPacket<DecompiledLocationRequest>
        {
            Command = command,
            Arguments = arguments
        };
        return IoClient.ExecuteCommand<DecompiledLocationRequest, CallHierarchyResponse>(request);
    }

    protected static DecompiledLocationRequest InSource(string filePath, int line, int column)
    {
        return new DecompiledLocationRequest
        {
            FileName = filePath,
            Type = LocationType.SourceCode,
            Line = line,
            Column = column
        };
    }

    // The place a member of an answer is asked about again: where it is declared
    protected static DecompiledLocationRequest At(CallHierarchyMember member)
    {
        if (member.Location is SourceFileInfo sourceFileInfo)
        {
            // A source file is asked about by column from 0
            return InSource(sourceFileInfo.FileName, sourceFileInfo.Line, sourceFileInfo.Column - 1);
        }

        var decompileInfo = (DecompileInfo)member.Location;
        return new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            AssemblyFilePath = decompileInfo.ParentAssemblyFilePath,
            ParentAssemblyFilePath = decompileInfo.ParentAssemblyFilePath,
            ContainingTypeFullName = decompileInfo.ContainingTypeFullName,
            Line = decompileInfo.Line,
            Column = decompileInfo.Column
        };
    }

    // The path of the compiled library the source projects reference, as the decompiler has it
    protected string GetFrameworkLibraryFilePath()
    {
        var request = new CommandPacket<DecompiledLocationRequest>
        {
            Command = Endpoints.DecompileGotoDefinition,
            Arguments = InSource(
                TestHarness.GetLibraryThatReferencesLibraryFilePath("ExternalFindUsagesMethodCaller.cs"),
                line: 10,
                column: 50)
        };
        var response = IoClient.ExecuteCommand<DecompiledLocationRequest, LocationsResponse>(request);
        Assert.True(response.Success, response.Message);
        return ((DecompileInfo)response.Body.Locations.Single()).ParentAssemblyFilePath;
    }

    // A place in the decompiled code of a type of the compiled library: the token in the first
    // line that matches
    protected DecompiledLocationRequest InDecompiled(string typeFullName, string lineToFind, string tokenRegex)
    {
        var assemblyFilePath = GetFrameworkLibraryFilePath();
        var lines = GetDecompiledLines(assemblyFilePath, typeFullName);
        var lineText = lines.First(line => Regex.IsMatch(line, lineToFind));
        var token = Regex.Match(lineText, tokenRegex).Groups["token"];
        Assert.True(token.Success, $"No {tokenRegex} in {lineText}");
        return new DecompiledLocationRequest
        {
            Type = LocationType.Decompiled,
            AssemblyFilePath = assemblyFilePath,
            ParentAssemblyFilePath = assemblyFilePath,
            ContainingTypeFullName = typeFullName,
            Line = Array.IndexOf(lines, lineText) + 1,
            Column = token.Index + 1
        };
    }

    protected string[] GetDecompiledLines(string assemblyFilePath, string typeFullName)
    {
        var request = new CommandPacket<DecompileInfo>
        {
            Command = Endpoints.DecompiledSource,
            Arguments = new DecompileInfo
            {
                ParentAssemblyFilePath = assemblyFilePath,
                AssemblyFilePath = assemblyFilePath,
                ContainingTypeFullName = typeFullName,
                Line = 1,
                Column = 1
            }
        };
        var response = IoClient.ExecuteCommand<DecompileInfo, DecompiledSourceResponse>(request);
        Assert.True(response.Success, response.Message);
        return GetLines(response.Body.SourceText);
    }

    // The answer has the expected members, each called at the expected lines, and nothing else.
    // The order doesn't matter. Each place is checked against the text it is in: the line is the
    // line there, and the columns are those of the name.
    protected void AssertCalls(ResponsePacket<CallHierarchyResponse> response, params ExpectedCall[] expected)
    {
        Assert.True(response.Success, response.Message);

        var notFoundYet = expected.ToList();
        foreach (var call in response.Body.Calls)
        {
            var member = call.Member;
            var found = notFoundYet.FirstOrDefault(e =>
                e.Name == member.Name &&
                e.Kind == member.Kind &&
                e.Type == member.Location.Type &&
                e.ContainingTypeFullName == member.Location.ContainingTypeFullName &&
                e.DeclarationLine == member.Location.SourceText &&
                e.IsInterfaceMember == call.IsInterfaceMember &&
                e.CallSiteLines.OrderBy(l => l).SequenceEqual(call.CallSites.Select(s => s.SourceText).OrderBy(l => l)));
            Assert.NotNull(found, $"Returned but not expected: {Describe(call)}\r\nEverything returned:\r\n{Describe(response)}");
            notFoundYet.Remove(found);

            AssertIsAt(member.Location, GetMemberName(member.Name));
            foreach (var callSite in call.CallSites)
            {
                AssertIsAt(callSite, null);
            }
        }

        Assert.IsEmpty(
            notFoundYet,
            "Expected but not returned:\r\n" +
            string.Join("\r\n", notFoundYet.Select(e => $"\t{e.Kind} {e.Name}: {e.DeclarationLine}")) +
            $"\r\nEverything returned:\r\n{Describe(response)}");
    }

    // Run in Type.Run(string)
    private static string GetMemberName(string name)
    {
        var withoutParameters = name.Split('(')[0];
        return withoutParameters.Substring(withoutParameters.LastIndexOf('.') + 1);
    }

    private void AssertIsAt(ResponseLocation location, string expectedText)
    {
        string[] lines;
        int endColumn;
        if (location is SourceFileInfo sourceFileInfo)
        {
            lines = File.ReadAllLines(sourceFileInfo.FileName);
            endColumn = sourceFileInfo.EndColumn;
        }
        else
        {
            var decompileInfo = (DecompileInfo)location;
            lines = GetDecompiledLines(decompileInfo.ParentAssemblyFilePath, decompileInfo.ContainingTypeFullName);
            endColumn = decompileInfo.EndColumn;
        }

        var line = lines[location.Line - 1];
        Assert.AreEqual(location.SourceText, line.Trim());
        Assert.Greater(endColumn, location.Column, $"No end for {location.SourceText}");
        var text = line.Substring(location.Column - 1, endColumn - location.Column);
        Assert.True(Regex.IsMatch(text, @"^\w+$"), $"Not a name: '{text}' in {line}");
        if (expectedText != null)
        {
            Assert.AreEqual(expectedText, text);
        }
    }

    private static string Describe(ResponsePacket<CallHierarchyResponse> response)
    {
        return string.Join("\r\n", response.Body.Calls.Select(Describe));
    }

    private static string Describe(CallHierarchyCall call)
    {
        var location = call.Member.Location;
        var callSites = string.Join(" | ", call.CallSites.Select(s => s.SourceText));
        return $"\t{call.Member.Kind} {call.Member.Name} {location.Type} {location.ContainingTypeFullName}: " +
               $"{location.SourceText} interface={call.IsInterfaceMember} [{callSites}]";
    }
}
