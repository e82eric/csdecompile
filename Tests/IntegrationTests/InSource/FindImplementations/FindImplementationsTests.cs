using CsDecompileLib;
using NUnit.Framework;

namespace IntegrationTests;

[TestFixture]
public class FindImplementationsTests : FindImplementationsTestsBase
{
    private static string FilePath = TestHarness.GetLibraryThatReferencesLibraryFilePath(
        "InSourceFindImplementationsBaseClassInheritor.cs");
    [Test]
    public void Test1()
    {
        RequestAndAssertCorrectLine(
            command: Endpoints.DecompileFindImplementations,
            filePath:FilePath,
            column:62,
            line:1,
            new []
            {
                // The position is on the declaration of the inheritor. Nothing derives from it,
                // the declaration itself is part of the answer.
                new ExpectedImplementation(
                    LocationType.SourceCode,
                    "public class InSourceFindImplementationsBaseClassInheritor : InSourceFindImplementationsBaseClass",
                    "InSourceFindImplementationsBaseClassInheritor",
                    "LibraryThatReferencesLibrary.InSourceFindImplementationsBaseClassInheritor")
            });
    }
}