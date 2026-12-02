using System.Xml;
using System.Xml.Linq;

namespace SchoolLibrary.Services.Common;

/// <summary>
/// Reads XML that comes from users or other sites with DTDs forbidden: no entities to expand
/// (the "billion laughs" attack) and no outside files or addresses to fetch (XXE). A document with a
/// DOCTYPE is refused with an <see cref="XmlException"/>, as any invalid XML.
/// </summary>
public static class SafeXml
{
    private static XmlReaderSettings Settings(bool async) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        Async = async
    };

    public static XDocument Parse(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), Settings(async: false));
        return XDocument.Load(reader);
    }

    public static XDocument Load(Stream stream)
    {
        using var reader = XmlReader.Create(stream, Settings(async: false));
        return XDocument.Load(reader);
    }

    public static async Task<XDocument> LoadAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        using var reader = XmlReader.Create(stream, Settings(async: true));
        return await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
    }
}
