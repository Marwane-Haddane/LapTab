using System.Net.Http;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LapTab;

internal static class DropContent
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(18) };

    public static string[] Files(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths)
            return paths.Where(File.Exists).ToArray();
        return [];
    }

    public static BitmapSource? Image(IDataObject data) => data.GetDataPresent(DataFormats.Bitmap) ? data.GetData(DataFormats.Bitmap) as BitmapSource : null;

    public static string? Text(IDataObject data)
    {
        if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text) return text.Trim('\0');
        if (data.GetDataPresent("text/uri-list") && data.GetData("text/uri-list") is string link) return link.Trim();
        if (!data.GetDataPresent("UniformResourceLocatorW")) return null;
        return data.GetData("UniformResourceLocatorW") switch
        {
            string value => value.TrimEnd('\0'),
            MemoryStream value => System.Text.Encoding.Unicode.GetString(value.ToArray()).TrimEnd('\0'),
            _ => null
        };
    }

    public static Uri? WebImage(IDataObject data) => Uri.TryCreate(Text(data)?.Trim(), UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && !uri.IsLoopback && uri.UserInfo.Length == 0 && ConversionService.IsImage(uri.AbsolutePath) ? uri : null;

    public static async Task FetchImage(Uri uri, string output)
    {
        const int limit = 24 * 1024 * 1024;
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(18));
        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, time.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > limit || response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
            throw new InvalidDataException("The link does not provide a supported image up to 24 MB.");
        await using var input = await response.Content.ReadAsStreamAsync(time.Token);
        await using var file = File.Create(output);
        var buffer = new byte[64 * 1024];
        var total = 0;
        int count;
        while ((count = await input.ReadAsync(buffer, time.Token)) > 0)
        {
            if ((total += count) > limit) throw new InvalidDataException("The linked image exceeds 24 MB.");
            await file.WriteAsync(buffer.AsMemory(0, count), time.Token);
        }
    }
}
