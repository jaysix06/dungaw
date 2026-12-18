using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Dungaw.Address;
using Dungaw.Look;
using Dungaw.Share;
using Dungaw.Tabs;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;
using Windows.System;

namespace Dungaw;

/// Share as QR code (a page's or a link's right-click menu): a card over the page
/// with the address as a QR code, for a phone's camera to open it straight away.
public sealed partial class MainWindow
{
    /// The quiet border the standard asks for round the code, in modules.
    const int QrQuietZone = 4;
    /// About how big the code is drawn, in the window's units.
    const double QrSide = 240;

    /// The code as shown, for Copy image: straight RGBA and its size in pixels.
    byte[]? _qrPixels;
    int _qrPixelSide;

    void ShowShareQr(Tab from, string url)
    {
        if (QrCode.Encode(url) is not { } code)
        {
            ShowNotice("That address is too long for a QR code.");
            return;
        }
        ClosePeek(refocus: false);
        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        // Whole pixels for each module, so every edge is sharp at the screen's scale.
        int modules = code.Size + QrQuietZone * 2;
        int perModule = Math.Max(2, (int)Math.Floor(QrSide * scale / modules));
        int side = modules * perModule;
        var (bgra, rgba) = QrPixels(code, perModule, side);
        var bitmap = new WriteableBitmap(side, side);
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(bgra, 0, bgra.Length);
        bitmap.Invalidate();
        _qrPixels = rgba;
        _qrPixelSide = side;

        QrImage.Source = bitmap;
        QrImage.Width = QrImage.Height = side / scale;
        var host = Domains.WithoutWww(Domains.HostOf(url));
        QrHost.Text = host;
        QrUrl.Text = Omnibox.Display(url);
        var icon = from.Url == url && from.Icon is { } own ? own : IconCache.Load(Domains.HostOf(url));
        QrSiteIcon.Source = icon;
        QrSiteIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        QrSiteGlyph.Visibility = icon is null ? Visibility.Visible : Visibility.Collapsed;
        QrCopyButton.Content = "Copy image";

        _ = Motion.Open(QrOverlay, e => Motion.FadeIn(e, 200));
        _ = Motion.Rise(QrCard);
        DispatcherQueue.TryEnqueue(() => QrCopyButton.Focus(FocusState.Programmatic));
    }

    /// Black modules on white, with the quiet zone: premultiplied BGRA for the
    /// screen, and straight RGBA for a PNG (the same, as it's all opaque grey).
    static (byte[] Bgra, byte[] Rgba) QrPixels(QrCode code, int perModule, int side)
    {
        var pixels = new byte[side * side * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < code.Size; y++)
            for (int x = 0; x < code.Size; x++)
            {
                if (!code[x, y]) continue;
                int left = (x + QrQuietZone) * perModule, top = (y + QrQuietZone) * perModule;
                for (int py = top; py < top + perModule; py++)
                {
                    int row = py * side * 4;
                    for (int px = left; px < left + perModule; px++)
                    {
                        int i = row + px * 4;
                        pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
                    }
                }
            }
        return (pixels, pixels);
    }

    void CloseShareQr()
    {
        if (!Motion.IsShown(QrOverlay)) return;
        _ = Motion.Close(QrOverlay, e => Motion.FadeOut(e, 160));
        if (_tabs.Selected is { Url.Length: > 0 } tab) _pages.Focus(tab);
    }

    void OnQrBackgroundTapped(object sender, TappedRoutedEventArgs e) => CloseShareQr();
    void OnQrCloseClick(object sender, RoutedEventArgs e) => CloseShareQr();

    void OnQrKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        CloseShareQr();
        e.Handled = true;
    }

    /// The code as a picture on the clipboard, to paste into a chat or a document.
    async void OnQrCopyClick(object sender, RoutedEventArgs e)
    {
        if (_qrPixels is not { } pixels) return;
        try
        {
            var png = Wall.Png.Encode(_qrPixelSide, _qrPixelSide, pixels);
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);
            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            Clipboard.SetContent(package);
            QrCopyButton.Content = "Copied";
        }
        catch (Exception ex)
        {
            App.Debug("qr copy: " + ex.Message);
            ShowNotice("Couldn't copy the picture.");
        }
    }
}
