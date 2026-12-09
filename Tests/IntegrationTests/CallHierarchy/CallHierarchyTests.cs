using System.Linq;
using CsDecompileLib;
using NUnit.Framework;

namespace IntegrationTests;

[TestFixture]
public class CallHierarchyTests : CallHierarchyTestBase
{
    private const string TargetType = Framework + ".ExternalFindUsagesMethodTarget";
    private const string UserType = Framework + ".ExternalFindUsagesMethodUser";

    private static readonly ExpectedCall Target = new(
        LocationType.Decompiled,
        "ExternalFindUsagesMethodTarget.ExternalBasicMethod()",
        "Method",
        TargetType,
        "public void ExternalBasicMethod()");

    [Test]
    public void PrepareAtDeclarationInDecompiledCode()
    {
        var request = InDecompiled(TargetType, @"public void ExternalBasicMethod\(\)", "(?<token>ExternalBasicMethod)");

        var response = Execute(Endpoints.PrepareCallHierarchy, request);

        AssertCalls(response, Target);
    }

    [Test]
    public void PrepareAtUsageInDecompiledCodeIsTheDeclaration()
    {
        var request = InDecompiled(
            UserType,
            @"new ExternalFindUsagesMethodTarget\(\)\.ExternalBasicMethod\(\);",
            "(?<token>ExternalBasicMethod)");

        var response = Execute(Endpoints.PrepareCallHierarchy, request);

        AssertCalls(response, Target);
    }

    [Test]
    public void PrepareAtUsageInSourceOfCompiledMemberIsTheDeclaration()
    {
        var request = InSource(
            TestHarness.GetLibraryThatReferencesLibraryFilePath("ExternalFindUsagesMethodCaller.cs"),
            line: 10,
            column: 50);

        var response = Execute(Endpoints.PrepareCallHierarchy, request);

        AssertCalls(response, Target);
    }

    [Test]
    public void PrepareAtDeclarationInSource()
    {
        var request = InSource(
            TestHarness.GetLibraryThatReferencesLibraryFilePath("InSourceGotoDefinitionMethodTarget.cs"),
            line: 5,
            column: 21);

        var response = Execute(Endpoints.PrepareCallHierarchy, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.SourceCode,
                "InSourceGotoDefinitionMethodTarget.BasicMethod()",
                "Method",
                "LibraryThatReferencesLibrary.InSourceGotoDefinitionMethodTarget",
                "public void BasicMethod()"));
    }

    [Test]
    public void PrepareAtTypeHasNoMember()
    {
        var request = InDecompiled(TargetType, "public class ExternalFindUsagesMethodTarget", "(?<token>ExternalFindUsagesMethodTarget)");

        var response = Execute(Endpoints.PrepareCallHierarchy, request);

        AssertCalls(response);
    }

    [Test]
    public void IncomingCallsOfCompiledMemberAreInDecompiledCodeAndInSource()
    {
        var request = InDecompiled(TargetType, @"public void ExternalBasicMethod\(\)", "(?<token>ExternalBasicMethod)");

        var response = Execute(Endpoints.IncomingCalls, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodUser.Run()",
                "Method",
                UserType,
                "public void Run()",
                "new ExternalFindUsagesMethodTarget().ExternalBasicMethod();",
                "Run1(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"),
            new ExpectedCall(
                LocationType.SourceCode,
                "ExternalFindUsagesMethodCaller.Run()",
                "Method",
                "LibraryThatReferencesLibrary.ExternalFindUsagesMethodCaller",
                "public void Run()",
                "new ExternalFindUsagesMethodTarget().ExternalBasicMethod();"));
    }

    [Test]
    public void IncomingCallsOfACallerThatWasAnswered()
    {
        var request = InDecompiled(TargetType, @"public void ExternalBasicMethod\(\)", "(?<token>ExternalBasicMethod)");
        var callers = Execute(Endpoints.IncomingCalls, request);
        Assert.True(callers.Success, callers.Message);

        // Nothing calls either caller. Each is asked about at the place it was answered with.
        foreach (var caller in callers.Body.Calls)
        {
            var response = Execute(Endpoints.IncomingCalls, At(caller.Member));

            AssertCalls(response);
        }
    }

    [Test]
    public void IncomingCallsOfSourceMember()
    {
        var request = InSource(
            TestHarness.GetLibraryThatReferencesLibraryFilePath("InSourceGotoDefinitionMethodTarget.cs"),
            line: 5,
            column: 21);

        var response = Execute(Endpoints.IncomingCalls, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.SourceCode,
                "InSourceGotoDefinitionMethodCaller.Run()",
                "Method",
                "LibraryThatReferencesLibrary.InSourceGotoDefinitionMethodCaller",
                "public void Run()",
                "new InSourceGotoDefinitionMethodTarget().BasicMethod();"));
    }

    [Test]
    public void IncomingCallsOfInterfaceMemberAreTheCallsThroughTheInterface()
    {
        var request = InDecompiled(
            Framework + ".ExternalFindUsagesMethodOfInterfaceInterface",
            @"void Run2\(\);",
            "(?<token>Run2)");

        var response = Execute(Endpoints.IncomingCalls, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.SourceCode,
                "ExternalFindUsagesMethodOfInterfaceUser1.Run2()",
                "Method",
                "ExternalFindUsagesMethodOfInterfaceUser1",
                "public void Run2()",
                "_externalFindUsagesMethodOfInterfaceInterface1.Run2();"),
            new ExpectedCall(
                LocationType.SourceCode,
                "ExternalFindUsagesMethodOfInterfaceUser2.Run2()",
                "Method",
                "ExternalFindUsagesMethodOfInterfaceUser2",
                "public void Run2()",
                "_externalFindUsagesMethodOfInterfaceInterface2.Run2();"));
    }

    [Test]
    public void OutgoingCallsOfCompiledMember()
    {
        var request = InDecompiled(UserType, @"public void Run\(\)", "(?<token>Run)");

        var response = Execute(Endpoints.OutgoingCalls, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodTarget.ExternalBasicMethod()",
                "Method",
                TargetType,
                "public void ExternalBasicMethod()",
                "new ExternalFindUsagesMethodTarget().ExternalBasicMethod();",
                "Run1(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"),
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodTarget.ExternalBasicMethod(string)",
                "Method",
                TargetType,
                "public void ExternalBasicMethod(string param1)",
                "new ExternalFindUsagesMethodTarget().ExternalBasicMethod(string.Empty);",
                "Run2(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"),
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodTarget.ExternalBasicMethod(string, string)",
                "Method",
                TargetType,
                "public void ExternalBasicMethod(string param1, string param2)",
                "new ExternalFindUsagesMethodTarget().ExternalBasicMethod(string.Empty, string.Empty);",
                "Run3(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"),
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodUser.Run1(Action)",
                "Method",
                UserType,
                "private void Run1(Action action)",
                "Run1(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"),
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodUser.Run2(Action<string>)",
                "Method",
                UserType,
                "private void Run2(Action<string> action)",
                "Run2(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"),
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodUser.Run3(Action<string,string>)",
                "Method",
                UserType,
                "private void Run3(Action<string, string> action)",
                "Run3(new ExternalFindUsagesMethodTarget().ExternalBasicMethod);"));
    }

    [Test]
    public void OutgoingCallsOfMemberThatCallsNothing()
    {
        var request = InDecompiled(TargetType, @"public void ExternalBasicMethod\(\)", "(?<token>ExternalBasicMethod)");

        var response = Execute(Endpoints.OutgoingCalls, request);

        AssertCalls(response);
    }

    [Test]
    public void BaseMembersOfCompiledImplementationOfInterfaceMember()
    {
        var request = InDecompiled(
            Framework + ".ExternalFindUsagesMethodOfInterfaceImplementation",
            @"public void Run2\(string p1\)",
            "(?<token>Run2)");

        var response = Execute(Endpoints.BaseMembers, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodOfInterfaceInterface.Run2(string)",
                "Method",
                Framework + ".ExternalFindUsagesMethodOfInterfaceInterface",
                "void Run2(string p1);")
            {
                IsInterfaceMember = true
            });
    }

    [Test]
    public void BaseMembersOfCompiledOverride()
    {
        var request = InDecompiled(
            Framework + ".ExternalFindUsagesMethodOfAbstractClassImplementation",
            @"public override void Run\(\)",
            "(?<token>Run)");

        var response = Execute(Endpoints.BaseMembers, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodOfAbstractClass.Run()",
                "Method",
                Framework + ".ExternalFindUsagesMethodOfAbstractClass",
                "public abstract void Run();"));
    }

    [Test]
    public void BaseMembersOfSourceImplementationOfCompiledInterfaceMember()
    {
        var request = InSource(
            TestHarness.GetLibraryThatReferencesLibraryFilePath(
                "ExternalFindUsagesMethodWithGenericInParameterSourceImplementation.cs"),
            line: 9,
            column: 22);

        var response = Execute(Endpoints.BaseMembers, request);

        AssertCalls(
            response,
            new ExpectedCall(
                LocationType.Decompiled,
                "ExternalFindUsagesMethodWithGenericInParameterTarget<T,T2>.TryRun(T, T2)",
                "Method",
                Framework + ".ExternalFindUsagesMethodWithGenericInParameterTarget`2",
                "bool TryRun(T val, in T2 result);")
            {
                IsInterfaceMember = true
            });
    }

    [Test]
    public void BaseMembersOfMemberThatImplementsNothing()
    {
        var request = InDecompiled(TargetType, @"public void ExternalBasicMethod\(\)", "(?<token>ExternalBasicMethod)");

        var response = Execute(Endpoints.BaseMembers, request);

        AssertCalls(response);
    }

    [Test]
    public void NothingAtPlaceFails()
    {
        var request = InDecompiled(TargetType, @"public void ExternalBasicMethod\(\)", "(?<token>ExternalBasicMethod)");
        request.Column = 1;

        var response = Execute(Endpoints.PrepareCallHierarchy, request);

        Assert.False(response.Success);
        StringAssert.StartsWith("SYMBOL_NOT_FOUND_AT_LOCATION", response.Message);
    }
}
