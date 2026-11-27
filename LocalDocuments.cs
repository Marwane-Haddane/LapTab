using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace LapTab;

internal static class LocalDocuments
{
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace Presentation = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace Relationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRelationship = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static XDocument Read(ZipArchive archive, string path)
    {
        using var stream = (archive.GetEntry(path) ?? throw new InvalidDataException("The document is missing " + path)).Open();
        return XDocument.Load(stream);
    }

    public static IReadOnlyList<string> Sections(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is ".txt" or ".md") return [File.ReadAllText(path)];
        using var archive = ZipFile.OpenRead(path);
        if (extension == ".docx")
        {
            var main = Read(archive, "word/document.xml");
            var paragraphs = main.Descendants(Word + "p").Select(p => string.Concat(p.Descendants().Where(x => x.Name == Word + "t" || x.Name == Word + "tab" || x.Name == Word + "br")
                .Select(x => x.Name.LocalName switch { "tab" => "\t", "br" => "\n", _ => x.Value })));
            return [string.Join('\n', paragraphs)];
        }
        if (extension == ".pptx")
        {
            var slides = Read(archive, "ppt/presentation.xml");
            var entries = Read(archive, "ppt/_rels/presentation.xml.rels").Descendants(PackageRelationship + "Relationship")
                .Where(row => row.Attribute("TargetMode")?.Value != "External")
                .ToDictionary(row => (string)row.Attribute("Id")!, row => (string)row.Attribute("Target")!);
            return slides.Descendants(Presentation + "sldId").Select(slide =>
            {
                var target = entries[(string)slide.Attribute(Relationship + "id")!];
                var entry = target.StartsWith('/') ? target.TrimStart('/') : "ppt/" + target;
                return string.Join('\n', Read(archive, entry).Descendants(Drawing + "p").Select(p => string.Concat(p.Descendants(Drawing + "t").Select(t => t.Value))));
            }).ToArray();
        }
        throw new InvalidDataException("Choose a TXT, DOCX or PPTX file.");
    }

    public static IEnumerable<BitmapSource> Render(string path)
    {
        var isSlide = Path.GetExtension(path).Equals(".pptx", StringComparison.OrdinalIgnoreCase);
        var width = isSlide ? 1440 : 1190;
        var height = isSlide ? 810 : 1684;
        var margin = isSlide ? 84 : 112;
        var size = isSlide ? 34 : 26;
        var lineHeight = size * 1.45;
        foreach (var section in Sections(path))
        {
            var formatted = new List<FormattedText>();
            foreach (var line in section.Replace("\r\n", "\n").Split('\n'))
            {
                var text = new FormattedText(line.Length == 0 ? " " : line, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), size, Brushes.Black, 1) { MaxTextWidth = width - margin * 2 };
                formatted.Add(text);
            }

            var index = 0;
            while (index < formatted.Count)
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                    double y = margin;
                    while (index < formatted.Count)
                    {
                        var text = formatted[index];
                        var actualHeight = Math.Max(text.Height, lineHeight);
                        if (index > 0 && y > margin && y + actualHeight > height - margin) break;
                        text.MaxTextHeight = height - margin - y;
                        context.DrawText(text, new Point(margin, y));
                        y += actualHeight;
                        index++;
                    }
                }
                var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                image.Render(visual);
                yield return image;
            }
        }
    }

    public static void Write(string input, string output, Operation operation)
    {
        var text = string.Join("\n\n", Sections(input));
        if (operation == Operation.Text) { File.WriteAllText(output, text); return; }
        var name = Path.GetFileNameWithoutExtension(input);
        var paragraphs = text.Replace("\r\n", "\n").Split('\n');
        var html = string.Concat(paragraphs.Select(line => "<p>" + System.Net.WebUtility.HtmlEncode(line) + "</p>"));
        var title = System.Net.WebUtility.HtmlEncode(name);
        if (operation == Operation.Html)
        {
            File.WriteAllText(output, $"<!doctype html><html><head><meta charset=\"utf-8\"><title>{title}</title></head><body>{html}</body></html>");
            return;
        }

        using var zip = ZipFile.Open(output, ZipArchiveMode.Create);
        void Entry(string path, string contents, CompressionLevel compression = CompressionLevel.Optimal)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path, compression).Open(), new UTF8Encoding(false));
            writer.Write(contents);
        }

        if (operation == Operation.Odt)
        {
            Entry("mimetype", "application/vnd.oasis.opendocument.text", CompressionLevel.NoCompression);
            Entry("META-INF/manifest.xml", "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.2\"><manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"application/vnd.oasis.opendocument.text\"/><manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"/></manifest:manifest>");
            var content = string.Concat(paragraphs.Select(line => new XElement(XName.Get("p", "urn:oasis:names:tc:opendocument:xmlns:text:1.0"), line).ToString(SaveOptions.DisableFormatting)));
            Entry("content.xml", $"<office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" office:version=\"1.2\"><office:body><office:text>{content}</office:text></office:body></office:document-content>");
            return;
        }

        Entry("mimetype", "application/epub+zip", CompressionLevel.NoCompression);
        Entry("META-INF/container.xml", "<container version=\"1.0\" xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"book.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>");
        Entry("book.opf", $"<package xmlns=\"http://www.idpf.org/2007/opf\" version=\"3.0\" unique-identifier=\"id\"><metadata xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:identifier id=\"id\">urn:uuid:{Guid.NewGuid()}</dc:identifier><dc:title>{title}</dc:title><dc:language>en</dc:language><meta property=\"dcterms:modified\">{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}</meta></metadata><manifest><item id=\"body\" href=\"body.xhtml\" media-type=\"application/xhtml+xml\"/><item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\"/></manifest><spine><itemref idref=\"body\"/></spine></package>");
        Entry("body.xhtml", $"<html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>{title}</title></head><body>{html}</body></html>");
        Entry("nav.xhtml", $"<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\"><head><title>Contents</title></head><body><nav epub:type=\"toc\"><ol><li><a href=\"body.xhtml\">{title}</a></li></ol></nav></body></html>");
    }
}
