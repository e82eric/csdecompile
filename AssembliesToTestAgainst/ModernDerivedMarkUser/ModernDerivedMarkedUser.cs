using ModernLibrary;

namespace ModernDerivedMarkUser;

// The only thing this assembly uses from ModernLibrary is DerivedMarkAttribute. The named argument
// is a member of its base class, which this assembly has no reference to: all it stores is the name.
[DerivedMark(Num = 40)]
public class ModernDerivedMarkedUser
{
}
