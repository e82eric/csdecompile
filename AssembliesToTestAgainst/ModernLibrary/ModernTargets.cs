using System;
using System.Collections.Generic;

namespace ModernLibrary;

public record ModernPerson(string Name, int Age);

public class ModernOuter
{
    public class Inner
    {
        public void InnerMethod() { }
        public event EventHandler? InnerEvent;
        public int InnerField;
        public int InnerProp { get; set; }
        public void Raise() => InnerEvent?.Invoke(this, EventArgs.Empty);

        public class Deepest
        {
            public void DeepestMethod() { }
        }
    }

    public event EventHandler? OuterEvent;
    public int this[int i] => i;
    public int this[string s] => 0;
    public required string Req { get; init; }
    public void Raise() => OuterEvent?.Invoke(this, EventArgs.Empty);
}

public class ModernGeneric<T>
{
    public event EventHandler? GenEvent;
    public void Take(T item) { }
    public T? GenProp { get; set; }
    public void Raise() => GenEvent?.Invoke(this, EventArgs.Empty);
}

public enum ModernColor
{
    Red,
    Green,
    Blue
}

// Types nothing can derive from, and one that a class here and a class in source derive from
public sealed class ModernSealed
{
}

public struct ModernPoint
{
    public int X;
}

public class ModernBase
{
}

public class ModernDerived : ModernBase
{
}

public class ModernPrimary(int seed)
{
    public int Next() => seed + 1;
}

public static class ModernApi
{
    public static void ArrInt(int[] values) { }
    public static void Arr(int[] values) { }
    public static void Arr(string[] values) { }
    public static void Jagged(int[][] values) { }
    public static void Jagged(int[,] values) { }
    public static void MaybeInt(int? value) { }
    public static void Seq(IEnumerable<string> values) { }
    public static void Seq(IEnumerable<int> values) { }
    public static void Nested(Dictionary<string, List<int>> values) { }
    public static void Nested(Dictionary<string, List<string>> values) { }
    public static void Arity(int x) { }
    public static void Arity<T>(int x) { }
    public static void Arity<T1, T2>(int x) { }
    public static void ByRef(int x) { }
    public static void ByRef(ref int x) { }
    public static void GenericParam<T>(T item) { }
    public static void GenericParam<T>(List<T> items) { }
    public static void Spans(ReadOnlySpan<char> s) { }
    public static void ParamsSpan(params ReadOnlySpan<int> xs) { }
    public static void Tuples((int a, string b) pair) { }
    public static void Named(int first, int second) { }
    public static int Classic(this string s) => s.Length;
}

public static class ModernExtensions
{
    extension(string s)
    {
        public int Twice => s.Length * 2;
        public int Thrice() => s.Length * 3;
        public int Thrice(int extra) => s.Length * 3 + extra;
        public int Width { get => s.Length; set { } }
        public static string Blank() => "";
    }

    extension(int n)
    {
        public int Thrice() => n * 3;
    }

    extension<T>(List<T> list)
    {
        public T Second() => list[1];
    }

    public static int Old(this string s) => 1;
}

public class ModernLocals
{
    public int Sum(List<string> items)
    {
        var total = 0;
        foreach (var item in items)
        {
            total += item.Length;
        }

        try
        {
            total += int.Parse(items[0]);
        }
        catch (FormatException error)
        {
            total += error.Message.Length;
        }

        return total;
    }
}

public class ModernCtor
{
    public ModernCtor(int a) { A = a; }
    public ModernCtor(string a) { A = a.Length; }
    public int A;

    public int Describe(string prefix)
    {
        var made = new ModernCtor(prefix.Length);
        return made.A;
    }
}

// Every member has an attribute, which the decompiler prints on its own line above the member
public class ModernAttributed
{
    [System.ComponentModel.Description("field")]
    public int MarkedField;

    [System.ComponentModel.Description("constructor")]
    public ModernAttributed(int a) { MarkedField = a; }

    [System.ComponentModel.Description("indexer")]
    public int this[int i] => i;

    [System.ComponentModel.Description("operator")]
    public static ModernAttributed operator +(ModernAttributed a, ModernAttributed b) => a;

    [System.ComponentModel.Description("method")]
    public void MarkedMethod() { }

    public ModernAttributed Doubled() { return this + this; }
    public int First() { return this[0]; }
}

[AttributeUsage(AttributeTargets.All)]
public class ModernMarkAttribute : Attribute
{
    public ModernMarkAttribute() { }
    public ModernMarkAttribute(Type type) { }
    public int Num;
    public string? Text { get; set; }
}

// In the same assembly as the attribute it derives from, like RequiredAttribute and ValidationAttribute
public class DerivedMarkAttribute : ModernMarkAttribute
{
}
