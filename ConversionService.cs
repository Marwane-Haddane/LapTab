using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using PdfDocument = Windows.Data.Pdf.PdfDocument;

namespace LapTab;

internal enum Operation { MergePdf, Pdf, Png, Jpg, Webp, Bmp, Text, Html, Odt, Epub, Rotate, Crop, Background, Zip, More }

internal static class Operations
{
    public static string Label(this Operation operation) => operation switch
    {
        Operation.MergePdf => "Merge PDF", Operation.Bmp => "BMP", Operation.Jpg => "JPG", Operation.Webp => "WEBP",
        Operation.Png => "PNG", Operation.Pdf => "PDF", Operation.Text => "TXT", Operation.Html => "HTML",
        Operation.Odt => "ODT", Operation.Epub => "EPUB", Operation.Rotate => "Rotate 90�", Operation.Crop => "Square crop",
        Operation.Background => "Remove solid BG", Operation.Zip => "ZIP", _ => "More"
    };

    public static string Icon(this Operation operation) => operation switch
    {
        Operation.MergePdf => "\uE8C8", Operation.Pdf or Operation.Text or Operation.Html or Operation.Odt or Operation.Epub => "\uE8A5",
        Operation.Rotate => "\uE7AD", Operation.Crop => "\uE7A8", Operation.Background => "\uE91F", Operation.Zip => "\uE8B7",
        Operation.More => "\uE712", _ => "\uEB9F"
    };
}

internal sealed class ConversionService
{
    private static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" };
    private static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".pptx", ".txt", ".md" };
    private readonly string? ffmpeg = FindCommand("ffmpeg.exe");

    public static bool IsImage(string file) => Images.Contains(Path.GetExtension(file));
    private static bool IsPdf(string file) => Path.GetExtension(file).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
    private static bool IsText(string file) => Texts.Contains(Path.GetExtension(file));

    public IReadOnlyList<Operation> Options(IReadOnlyList<string> files, bool secondary = false)
    {
        if (files.Count == 0) return [];
        var images = files.All(IsImage);
        if (secondary) return images ? [Operation.Rotate, Operation.Crop, Operation.Background, Operation.Zip] : [Operation.Zip];

        var options = new List<Operation>();
        if (files.Count > 1 && files.All(file => IsImage(file) || IsPdf(file) || IsText(file))) options.Add(Operation.MergePdf);
        if (files.All(file => IsImage(file) || IsText(file)) && options.Count == 0) options.Add(Operation.Pdf);
        if (images || files.All(IsPdf))
        {
            options.Add(Operation.Png);
            options.Add(Operation.Jpg);
            if (ffmpeg != null) options.Add(Operation.Webp);
            if (images) options.Add(Operation.Bmp);
        }
        if (files.All(IsText)) options.AddRange([Operation.Pdf, Operation.Text, Operation.Html, Operation.Epub, Operation.Odt]);
        return options.Distinct().ToArray();
    }

    public Task<IReadOnlyList<string>> Run(IReadOnlyList<string> files, Operation operation, string? folder)
    {
        var completion = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { completion.SetResult(Convert(files, operation, folder)); }
            catch (Exception error) { completion.SetException(error); }
        }) { IsBackground = true, Name = "LapTab conversion" };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    public static string Success(IReadOnlyList<string> files) => files.Count == 1 ? "Saved " + Path.GetFileName(files[0]) : $"Saved {files.Count} files";

    public static string Failure(Exception error) => error switch
    {
        UnauthorizedAccessException => "Windows blocked access. Choose a writable output folder.",
        FileNotFoundException => "A source file was moved or is no longer available.",
        _ => "Could not finish conversion. " + error.Message
    };

    private IReadOnlyList<string> Convert(IReadOnlyList<string> files, Operation operation, string? folder)
    {
        if (!Options(files).Concat(Options(files, true)).Contains(operation)) throw new InvalidOperationException("This format is unavailable for the selected files.");
        foreach (var file in files) if (!File.Exists(file)) throw new FileNotFoundException(file);
        folder ??= Path.GetDirectoryName(files[0])!;
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The output folder is missing.");
        var staging = Directory.CreateDirectory(Path.Combine(folder, ".laptab-" + Guid.NewGuid().ToString("N"))).FullName;
        var completed = new List<string>();
        var staged = new List<(string Path, string Name)>();

        string Reserve(string name)
        {
            var temp = Path.Combine(staging, staged.Count.ToString(CultureInfo.InvariantCulture) + Path.GetExtension(name));
            staged.Add((temp, name));
            return temp;
        }

        try
        {
            var first = Path.GetFileNameWithoutExtension(files[0]);
            if (operation is Operation.MergePdf)
            {
                JpegPdf.Write(Reserve(first + " - merged.pdf"), files.SelectMany(file => PdfPages(file, staging)));
            }
            else if (operation is Operation.Zip)
            {
                using var archive = ZipFile.Open(Reserve(first + (files.Count > 1 ? " - files.zip" : ".zip")), ZipArchiveMode.Create);
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    var name = Path.GetFileName(file);
                    for (var i = 2; !names.Add(name); i++) name = $"{Path.GetFileNameWithoutExtension(file)} ({i}){Path.GetExtension(file)}";
                    archive.CreateEntryFromFile(file, name, CompressionLevel.Optimal);
                }
            }
            else
            {
                foreach (var file in files)
                {
                    var stem = Path.GetFileNameWithoutExtension(file);
                    if (operation == Operation.Pdf)
                    {
                        JpegPdf.Write(Reserve(stem + ".pdf"), PdfPages(file, staging));
                    }
                    else if (operation is Operation.Text or Operation.Html or Operation.Epub or Operation.Odt)
                    {
                        var extension = operation == Operation.Text ? ".txt" : "." + operation.Label().ToLowerInvariant();
                        LocalDocuments.Write(file, Reserve(stem + extension), operation);
                    }
                    else
                    {
                        var page = 0;
                        foreach (var image in IsPdf(file) ? RenderPdf(file).Select(p => p.Image) : new[] { ReadImage(file, staging) })
                        {
                            page++;
                            var name = stem + (IsPdf(file) ? $" - page {page}" : "");
                            SaveImage(image, operation, name, Reserve, staging);
                        }
                    }
                }
            }

            foreach (var (path, name) in staged)
            {
                for (var i = 1; ; i++)
                {
                    var filename = i == 1 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
                    var target = Path.Combine(folder, filename);
                    try { File.Move(path, target); completed.Add(target); break; }
                    catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { }
                }
            }
            return completed;
        }
        catch
        {
            foreach (var path in completed) TryDelete(path);
            throw;
        }
        finally
        {
            try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private IEnumerable<JpegPdf.Page> PdfPages(string file, string staging)
    {
        if (IsPdf(file))
        {
            foreach (var page in RenderPdf(file)) yield return ToPdfPage(page.Image, page.Width, page.Height);
        }
        else if (IsImage(file))
        {
            var image = ReadImage(file, staging);
            var scale = Math.Min(0.75, Math.Min(842d / image.PixelWidth, 842d / image.PixelHeight));
            yield return ToPdfPage(image, image.PixelWidth * scale, image.PixelHeight * scale);
        }
        else
        {
            foreach (var image in LocalDocuments.Render(file)) yield return ToPdfPage(image, image.PixelWidth * 0.5, image.PixelHeight * 0.5);
        }
    }

    private static IEnumerable<(BitmapSource Image, double Width, double Height)> RenderPdf(string path)
    {
        var storageFile = StorageFile.GetFileFromPathAsync(path).AsTask().GetAwaiter().GetResult();
        var pdf = PdfDocument.LoadFromFileAsync(storageFile).AsTask().GetAwaiter().GetResult();
        for (uint i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.GetPage(i);
            using var memory = new InMemoryRandomAccessStream();
            var size = page.Size;
            var scale = Math.Min(2, 3200d / Math.Max(size.Width, size.Height));
            var options = new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, Math.Round(size.Width * scale)) };
            page.RenderToStreamAsync(memory, options).AsTask().GetAwaiter().GetResult();
            memory.Seek(0);
            using var stream = memory.AsStreamForRead();
            yield return (Decode(stream), size.Width * 0.75, size.Height * 0.75);
        }
    }

    internal static BitmapSource Decode(Stream stream)
    {
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        image.Freeze();
        return image;
    }

    private BitmapSource ReadImage(string path, string staging)
    {
        try { using var input = File.OpenRead(path); return Decode(input); }
        catch (NotSupportedException) when (ffmpeg != null)
        {
            var temp = Path.Combine(staging, Guid.NewGuid().ToString("N") + ".png");
            RunFfmpeg(path, temp);
            using var decoded = File.OpenRead(temp);
            return Decode(decoded);
        }
    }

    private void SaveImage(BitmapSource image, Operation operation, string stem, Func<string, string> reserve, string staging)
    {
        switch (operation)
        {
            case Operation.Rotate:
                image = new TransformedBitmap(image, new RotateTransform(90));
                stem += " - rotated";
                break;
            case Operation.Crop:
                var side = Math.Min(image.PixelWidth, image.PixelHeight);
                image = new CroppedBitmap(image, new Int32Rect((image.PixelWidth - side) / 2, (image.PixelHeight - side) / 2, side, side));
                stem += " - square";
                break;
            case Operation.Background:
                image = RemoveSolidBackground(image);
                stem += " - cutout";
                break;
        }

        if (operation == Operation.Webp)
        {
            var temp = Path.Combine(staging, Guid.NewGuid().ToString("N") + ".png");
            using (var stream = File.Create(temp)) Encode(image, new PngBitmapEncoder(), stream);
            RunFfmpeg(temp, reserve(stem + ".webp"));
            return;
        }

        var (extension, encoder) = operation switch
        {
            Operation.Jpg => (".jpg", (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 92 }),
            Operation.Bmp => (".bmp", new BmpBitmapEncoder()),
            _ => (".png", new PngBitmapEncoder())
        };
        if (operation == Operation.Jpg) image = Flatten(image);
        using var output = File.Create(reserve(stem + extension));
        Encode(image, encoder, output);
    }

    private static JpegPdf.Page ToPdfPage(BitmapSource image, double width, double height)
    {
        using var memory = new MemoryStream();
        Encode(Flatten(image), new JpegBitmapEncoder { QualityLevel = 92 }, memory);
        return new JpegPdf.Page(memory.ToArray(), image.PixelWidth, image.PixelHeight, width, height);
    }

    internal static void Encode(BitmapSource image, BitmapEncoder encoder, Stream output)
    {
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(output);
    }

    private static BitmapSource Flatten(BitmapSource image)
    {
        var visual = new DrawingVisual();
        var bounds = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(Brushes.White, null, bounds);
            context.DrawImage(image, bounds);
        }
        var flattened = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        flattened.Render(visual);
        return new FormatConvertedBitmap(flattened, PixelFormats.Bgr24, null, 0);
    }

    private static BitmapSource RemoveSolidBackground(BitmapSource bitmap)
    {
        var image = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var width = image.PixelWidth;
        var height = image.PixelHeight;
        if ((long)width * height > 32_000_000) throw new InvalidOperationException("Solid background removal supports images up to 32 megapixels.");
        var pixels = new byte[width * height * 4];
        image.CopyPixels(pixels, width * 4, 0);
        var (blue, green, red) = (pixels[0], pixels[1], pixels[2]);
        var seen = new bool[width * height];
        var pending = new Queue<int>();

        void Add(int index)
        {
            if (seen[index]) return;
            seen[index] = true;
            var p = index * 4;
            if (pixels[p + 3] == 0 || Math.Abs(pixels[p] - blue) + Math.Abs(pixels[p + 1] - green) + Math.Abs(pixels[p + 2] - red) <= 55)
                pending.Enqueue(index);
        }

        for (var x = 0; x < width; x++) { Add(x); Add(x + (height - 1) * width); }
        for (var y = 0; y < height; y++) { Add(y * width); Add(y * width + width - 1); }
        while (pending.TryDequeue(out var index))
        {
            pixels[index * 4 + 3] = 0;
            if (index % width > 0) Add(index - 1);
            if (index % width < width - 1) Add(index + 1);
            if (index >= width) Add(index - width);
            if (index < width * (height - 1)) Add(index + width);
        }
        return BitmapSource.Create(width, height, image.DpiX, image.DpiY, PixelFormats.Bgra32, null, pixels, width * 4);
    }

    private void RunFfmpeg(string input, string output)
    {
        if (ffmpeg == null) throw new InvalidOperationException("FFmpeg is required for this WebP conversion.");
        var start = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-v", "error", "-nostdin", "-i", input, "-frames:v", "1", output }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(90_000)) { process.Kill(); throw new IOException("Image processing timed out."); }
        if (process.ExitCode != 0 || !File.Exists(output)) throw new IOException("The image could not be decoded or encoded. " + errors.GetAwaiter().GetResult().Trim());
    }

    private static string? FindCommand(string name) => (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
        .Select(directory => Path.Combine(directory.Trim('"'), name)).FirstOrDefault(File.Exists);

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
