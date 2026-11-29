using System.Collections.Generic;
using ModernLibrary;

namespace ModernLibraryUser;

// Uses each kind of member an extension block can declare. One member per statement, so a usage
// found for one of them can't be mistaken for a usage of another.
public class ModernExtensionUser
{
    public void Run(string text, int count, List<int> items)
    {
        var compiledThrice = text.Thrice();
        var compiledTwice = text.Twice;
        var compiledThriceAnd = text.Thrice(7);
        var compiledWidth = text.Width;
        text.Width = 8;
        var compiledBlank = string.Blank();
        var compiledCountThrice = count.Thrice();
        var compiledSecond = items.Second();
        var compiledOld = text.Old();
    }
}
