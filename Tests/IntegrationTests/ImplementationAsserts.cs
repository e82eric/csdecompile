using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CsDecompileLib;
using CsDecompileLib.GetSource;
using NUnit.Framework;

namespace IntegrationTests;

public static class ImplementationAsserts
{
    // The locations are the expected ones: each one is expected, each expected one is there, and
    // one that is expected twice is there twice. The order doesn't matter.
    // Also checks that the text of each location is the text of the line it points at.
    public static void AssertSame(
        ResponsePacket<LocationsResponse> response,
        IEnumerable<ExpectedImplementation> expected)
    {
        Assert.True(response.Success, response.Message);

        var notFoundYet = expected.ToList();
        foreach (var implementation in response.Body.Locations)
        {
            var foundExpected = TakeExpected(notFoundYet, implementation, response);

            string[] lines = null;
            switch (implementation.Type)
            {
                case LocationType.Decompiled:
                    lines = ExternalGetLines(implementation);
                    break;
                case LocationType.SourceCode:
                    lines = InSourceGetLines(implementation);
                    break;
            }

            var sourceLine = lines[implementation.Line - 1].Trim();

            Assert.True(
                foundExpected.Line.Contains(sourceLine),
                "Expected line not in source\r\n" +
                $"\texpected line: {foundExpected.Line}\r\n" +
                $"\tsource line: {sourceLine}\r\n");
            Assert.AreEqual(implementation.SourceText, sourceLine);
        }

        AssertAllFound(notFoundYet, response);
    }

    // The same without reading the lines the locations point at
    public static void AssertSame2(
        ResponsePacket<LocationsResponse> response,
        IEnumerable<ExpectedImplementation> expected)
    {
        Assert.True(response.Success, response.Message);

        var notFoundYet = expected.ToList();
        foreach (var implementation in response.Body.Locations)
        {
            TakeExpected(notFoundYet, implementation, response);
        }

        AssertAllFound(notFoundYet, response);
    }

    // Takes the expected location that the returned one is out of those not found yet, so that a
    // location returned more often than it is expected fails
    private static ExpectedImplementation TakeExpected(
        List<ExpectedImplementation> notFoundYet,
        ResponseLocation implementation,
        ResponsePacket<LocationsResponse> response)
    {
        var foundExpected = notFoundYet.FirstOrDefault(e =>
            e.ShortName == implementation.ContainingTypeShortName &&
            e.FullName == implementation.ContainingTypeFullName &&
            e.Type == implementation.Type &&
            e.Line == implementation.SourceText);

        Assert.NotNull(
            foundExpected,
            "Returned but not expected, or returned more often than expected:\r\n" +
            $"\t{Describe(implementation)}\r\n" +
            $"Everything returned:\r\n{Describe(response)}");
        notFoundYet.Remove(foundExpected);
        return foundExpected;
    }

    private static void AssertAllFound(
        List<ExpectedImplementation> notFoundYet,
        ResponsePacket<LocationsResponse> response)
    {
        var missing = string.Join(
            "\r\n",
            notFoundYet.Select(e => $"\t{e.Type} {e.FullName} ({e.ShortName}): {e.Line}"));
        Assert.IsEmpty(
            notFoundYet,
            $"Expected but not returned:\r\n{missing}\r\nEverything returned:\r\n{Describe(response)}");
    }

    private static string Describe(ResponsePacket<LocationsResponse> response)
    {
        return string.Join("\r\n", response.Body.Locations.Select(l => $"\t{Describe(l)}"));
    }

    private static string Describe(ResponseLocation location)
    {
        return $"{location.Type} {location.ContainingTypeFullName} ({location.ContainingTypeShortName}): {location.SourceText}";
    }

    private static string[] ExternalGetLines(ResponseLocation implementation)
    {
        var decompileInfo = (DecompileInfo)implementation;

        var sourceRequest = new CommandPacket<DecompileInfo>
        {
            Command = Endpoints.DecompiledSource,
            Arguments = new DecompileInfo
            {
                ParentAssemblyFilePath = decompileInfo.ParentAssemblyFilePath,
                AssemblyFilePath = decompileInfo.AssemblyFilePath,
                ContainingTypeFullName = decompileInfo.ContainingTypeFullName,
                Column = decompileInfo.Column,
                Line = decompileInfo.Line
            }
        };

        var sourceResponse = TestHarness.IoClient
            .ExecuteCommand<DecompileInfo, DecompiledSourceResponse>(sourceRequest);

        var lines = GetLines(sourceResponse.Body.SourceText);
        return lines;
    }

    private static string[] InSourceGetLines(ResponseLocation implementation)
    {
        var sourceFileInfo = (SourceFileInfo)implementation;
        var lines = File.ReadAllLines(sourceFileInfo.FileName);
        return lines;
    }

    private static string[] GetLines(string sourceText)
    {
        string[] stringSeparators = { "\r\n" };
        var lines = sourceText.Split(stringSeparators, StringSplitOptions.None);
        return lines;
    }
}