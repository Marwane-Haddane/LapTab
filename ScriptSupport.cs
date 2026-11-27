using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace LapTab;

internal sealed class ScriptCursor
{
    private readonly string[] tokens;
    private readonly string[] words;
    private int preview;
    public int Position { get; private set; }
    public int Length => tokens.Length;
    public int VisiblePosition => Math.Max(Position, preview);
    public string this[int index] => tokens[index];

    public ScriptCursor(string script)
    {
        tokens = Regex.Matches(script, @"\S+").Select(match => match.Value).ToArray();
        words = tokens.Select(Normalize).ToArray();
    }

    public void Move(int distance)
    {
        if (Length == 0) return;
        Position = Math.Clamp(Position + distance, 0, Length - 1);
        preview = Position;
    }

    public void ResetPreview() => preview = Position;

    public void Follow(string spoken, bool final)
    {
        if (Length == 0) return;
        var phrase = Regex.Matches(spoken, @"\S+").Select(match => Normalize(match.Value)).Where(word => word.Length > 0).ToArray();
        if (phrase.Length == 0) return;
        var winner = -1;
        var longest = 0;
        var floor = Math.Max(0, Position - 2);
        for (var start = floor; start < Math.Min(Length, Position + 8); start++)
        {
            var matched = 0;
            var scriptAt = start;
            while (scriptAt < Length && matched < phrase.Length)
            {
                if (words[scriptAt].Length == 0) { scriptAt++; continue; }
                if (words[scriptAt] != phrase[matched]) break;
                matched++;
                scriptAt++;
            }
            if (matched <= longest || (matched == 1 && (start != Position || phrase[0].Length < 4 || phrase.Length != 1))) continue;
            if (matched < Math.Min(phrase.Length, 3) && start > Position + 1) continue;
            longest = matched;
            winner = scriptAt;
        }
        if (winner < 0) return;
        if (final) Move(Math.Max(0, winner - Position));
        else preview = Math.Max(preview, Math.Clamp(winner, Position, Length - 1));
    }

    private static string Normalize(string word) => string.Concat(word.Normalize().Where(char.IsLetterOrDigit)).ToLowerInvariant();
}

internal static class ScriptImport
{
    public static async Task<string> Read(string path)
    {
        if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            return await Task.Run(() => string.Join("\n\n", LocalDocuments.Sections(path)));

        var ocr = OcrEngine.TryCreateFromUserProfileLanguages() ?? throw new InvalidOperationException("Install a Windows OCR language or paste the script text.");
        var file = await StorageFile.GetFileFromPathAsync(path);
        var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        var text = new StringBuilder();
        for (uint i = 0; i < pdf.PageCount; i++)
        {
            using var page = pdf.GetPage(i);
            using var stream = new InMemoryRandomAccessStream();
            var width = (uint)Math.Max(1, Math.Min(page.Size.Width * 2, OcrEngine.MaxImageDimension * page.Size.Width / Math.Max(page.Size.Width, page.Size.Height)));
            await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = width });
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var image = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var result = await ocr.RecognizeAsync(image);
            foreach (var line in result.Lines) text.AppendLine(line.Text);
            text.AppendLine();
        }
        return text.ToString();
    }
}

internal sealed class OfflineSpeech : IDisposable
{
    private Process? worker;

    public void Start(Action<string, string> notify)
    {
        Stop();
        var engine = Path.Combine(AppContext.BaseDirectory, "LapTab.Speech.exe");
        if (!File.Exists(engine)) throw new FileNotFoundException("LapTab.Speech.exe is missing from the app folder.");
        var start = new ProcessStartInfo(engine) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        start.ArgumentList.Add(CultureInfo.CurrentUICulture.Name);
        var process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) =>
        {
            if (!ReferenceEquals(worker, process) || e.Data is not { } line) return;
            var split = line.IndexOf('\t');
            if (split < 0) return;
            try { notify(line[..split], Encoding.UTF8.GetString(Convert.FromBase64String(line[(split + 1)..]))); }
            catch (FormatException) { }
        };
        process.Exited += (_, _) =>
        {
            if (ReferenceEquals(worker, process)) notify("Stopped", "Voice tracking stopped");
        };
        worker = process;
        try
        {
            process.Start();
            process.BeginOutputReadLine();
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        var process = worker;
        worker = null;
        if (process == null) return;
        try { if (!process.HasExited) process.Kill(); }
        catch (InvalidOperationException) { }
        finally { process.Dispose(); }
    }

    public void Dispose() => Stop();
}
