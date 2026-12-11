namespace PsvPrint.Protocol;

public enum PageOrientation
{
    Portrait,
    Landscape
}

public enum DuplexMode
{
    Simplex,
    LongEdge,
    ShortEdge
}

public sealed record PrintSettings(
    string PaperSize = "A4",
    PageOrientation Orientation = PageOrientation.Portrait,
    int Copies = 1,
    DuplexMode Duplex = DuplexMode.Simplex)
{
    public void Validate()
    {
        if (PaperSize is not ("A4" or "Letter"))
        {
            throw new InvalidDataException("Only A4 and Letter paper are supported in the first release.");
        }

        if (Copies is < 1 or > 99)
        {
            throw new InvalidDataException("Copies must be between 1 and 99.");
        }

        if (Orientation is not (PageOrientation.Portrait or PageOrientation.Landscape))
        {
            throw new InvalidDataException("Page orientation is invalid.");
        }

        if (Duplex is not (DuplexMode.Simplex or DuplexMode.LongEdge or DuplexMode.ShortEdge))
        {
            throw new InvalidDataException("Duplex setting is invalid.");
        }
    }
}
