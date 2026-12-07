using System.Xml.Linq;

namespace JollyPLCRuntime
{
    public static class NativeLadder
    {
        public static XElement Parse(string source)
        {
            int start = source.IndexOf("<networks", StringComparison.Ordinal);
            int end = source.LastIndexOf("</networks>", StringComparison.Ordinal);
            if (start < 0 || end < start)
            {
                throw new FormatException("No complete networks section.");
            }

            using var reader = System.Xml.XmlReader.Create(new StringReader(source[start..(end + 11)]), new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null
            });

            return XElement.Load(reader);
        }
    }
}
