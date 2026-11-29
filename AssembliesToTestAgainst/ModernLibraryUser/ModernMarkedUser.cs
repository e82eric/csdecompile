using System;
using ModernLibrary;

namespace ModernLibraryUser;

// Uses ModernMarkAttribute on everything an attribute can be put on, with each of its constructors
// and named arguments.
[ModernMark(typeof(ModernPerson), Text = "onType")]
public class ModernMarkedUser
{
    [ModernMark]
    public int MarkedField;

    [ModernMark(Num = 1)]
    public int MarkedProperty { get; set; }

    [ModernMark(Text = "onMethod")]
    public void MarkedMethod([ModernMark] int markedParameter) { }

    public int MarkedAccessor { [ModernMark(Num = 2)] get; set; }

    [return: ModernMark(Num = 4)]
    public int MarkedReturn() { return 0; }

    public void MarkedTypeParameter<[ModernMark(Num = 5)] T>() { }

    [ModernMark(Num = 6)]
    public event EventHandler? MarkedEvent;

    public void Raise() => MarkedEvent?.Invoke(this, EventArgs.Empty);
}
