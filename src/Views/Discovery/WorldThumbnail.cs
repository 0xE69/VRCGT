using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VRCGroupTools.ViewModels;

namespace VRCGroupTools.Views.Discovery;

// Public thumbnails only. Never reuse the client's signed-in session for artwork.
public sealed class WorldThumbnail : Border
{
    private static readonly HttpClient Images = new(new HttpClientHandler { UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 4 * 1024 * 1024
    };
    private static readonly Dictionary<string, ImageBrush> Cache = [];
    private CancellationTokenSource? _loading;

    public WorldThumbnail()
    {
        Loaded += (_, _) => Load();
        DataContextChanged += (_, _) => { if (IsLoaded) Load(); };
        Unloaded += (_, _) => { _loading?.Cancel(); _loading = null; };
    }

    private async void Load()
    {
        _loading?.Cancel();
        Background = null;
        if (DataContext is not WorldCard { Thumbnail: string url }) return;
        if (Cache.TryGetValue(url, out var existing)) { Background = existing; return; }
        using var request = new CancellationTokenSource();
        _loading = request;
        try
        {
            using var get = new HttpRequestMessage(HttpMethod.Get, url);
            get.Headers.UserAgent.ParseAdd($"VRCGT/{App.Version} (+https://github.com/0xE69/VRCGT)");
            using var response = await Images.SendAsync(get, request.Token);
            if (!response.IsSuccessStatusCode) return;
            var bytes = await response.Content.ReadAsByteArrayAsync(request.Token);
            var brush = await Task.Run(() =>
            {
                using var stream = new MemoryStream(bytes);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 576;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                var image = new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
                image.Freeze();
                return image;
            }, request.Token);
            if (request.IsCancellationRequested) return;
            if (Cache.Count >= 48) Cache.Remove(Cache.Keys.First());
            Cache[url] = brush;
            Background = brush;
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException
            or NotSupportedException or ArgumentException or InvalidOperationException or FormatException
            or System.Runtime.InteropServices.COMException) { /* Keep the labelled theme art. */ }
        finally { if (_loading == request) _loading = null; }
    }
}
