using System.Globalization;
using System.Text;

namespace LapTab;

internal static class JpegPdf
{
    internal readonly record struct Page(byte[] Jpeg, int PixelsWide, int PixelsHigh, double Width, double Height);

    public static void Write(string path, IEnumerable<Page> pages)
    {
        using var stream = File.Create(path);
        var xref = new List<long> { 0, 0, 0 };
        var children = new List<string>();

        void Ascii(string text) => stream.Write(Encoding.ASCII.GetBytes(text));
        void Start(int id)
        {
            while (xref.Count <= id) xref.Add(0);
            xref[id] = stream.Position;
            Ascii($"{id} 0 obj\n");
        }
        void Object(int id, string data) { Start(id); Ascii(data + "\nendobj\n"); }

        Ascii("%PDF-1.4\n");
        stream.Write(new byte[] { 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A });
        Object(1, "<< /Type /Catalog /Pages 2 0 R >>");
        foreach (var page in pages)
        {
            var id = xref.Count;
            var width = page.Width.ToString("0.###", CultureInfo.InvariantCulture);
            var height = page.Height.ToString("0.###", CultureInfo.InvariantCulture);
            children.Add($"{id} 0 R");
            Object(id, $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {width} {height}] /Resources << /XObject << /Im0 {id + 1} 0 R >> >> /Contents {id + 2} 0 R >>");
            Start(id + 1);
            Ascii($"<< /Type /XObject /Subtype /Image /Width {page.PixelsWide} /Height {page.PixelsHigh} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {page.Jpeg.Length} >>\nstream\n");
            stream.Write(page.Jpeg);
            Ascii("\nendstream\nendobj\n");
            var paint = $"q\n{width} 0 0 {height} 0 0 cm\n/Im0 Do\nQ\n";
            Object(id + 2, $"<< /Length {paint.Length} >>\nstream\n{paint}endstream");
        }
        if (children.Count == 0) throw new InvalidDataException("The source has no pages.");
        Object(2, $"<< /Type /Pages /Count {children.Count} /Kids [{string.Join(' ', children)}] >>");
        var start = stream.Position;
        Ascii($"xref\n0 {xref.Count}\n0000000000 65535 f \n");
        foreach (var offset in xref.Skip(1)) Ascii(offset.ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        Ascii($"trailer\n<< /Size {xref.Count} /Root 1 0 R >>\nstartxref\n{start}\n%%EOF\n");
    }
}
