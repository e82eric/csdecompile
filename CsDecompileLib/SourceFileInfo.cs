namespace CsDecompileLib;

public class SourceFileInfo : ResponseLocation
{
    public string FileName { get; set; }

    // The column after the last one, where that is known: 0 where it is not
    public int EndColumn { get; set; }
    public override LocationType Type => LocationType.SourceCode;
}
