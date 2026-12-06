using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Prisma.App.Interop;

namespace Prisma.App.Capture;

/// <summary>Captura congelada de todo el escritorio virtual, en píxeles físicos (BGRA).</summary>
public sealed class ScreenCapture
{
    public int X { get; }
    public int Y { get; }
    public int Width { get; }
    public int Height { get; }
    public int Stride => Width * 4;
    public byte[] Pixels { get; }
    public BitmapSource Bitmap { get; }

    private ScreenCapture(int x, int y, int w, int h, byte[] pixels)
    {
        (X, Y, Width, Height, Pixels) = (x, y, w, h, pixels);
        Bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, Stride);
        Bitmap.Freeze();
    }

    public static ScreenCapture CaptureVirtualScreen()
    {
        int x = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), y = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
        int w = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), h = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);

        var screenDc = Native.GetDC(IntPtr.Zero);
        var memDc = Native.CreateCompatibleDC(screenDc);
        var bmp = Native.CreateCompatibleBitmap(screenDc, w, h);
        var old = Native.SelectObject(memDc, bmp);
        try
        {
            Native.BitBlt(memDc, 0, 0, w, h, screenDc, x, y, Native.SRCCOPY | Native.CAPTUREBLT);
            Native.SelectObject(memDc, old);

            var bmi = new Native.BITMAPINFOHEADER
            {
                biSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            var pixels = new byte[w * h * 4];
            Native.GetDIBits(memDc, bmp, 0, (uint)h, pixels, ref bmi, 0);
            return new ScreenCapture(x, y, w, h, pixels);
        }
        finally
        {
            Native.DeleteObject(bmp);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>Color del píxel en coordenadas de pantalla físicas.</summary>
    public (byte R, byte G, byte B) PixelAt(int screenX, int screenY)
    {
        var px = Math.Clamp(screenX - X, 0, Width - 1);
        var py = Math.Clamp(screenY - Y, 0, Height - 1);
        var i = py * Stride + px * 4;
        return (Pixels[i + 2], Pixels[i + 1], Pixels[i]);
    }

    /// <summary>Recorte en coordenadas de pantalla físicas.</summary>
    public BitmapSource Crop(Int32Rect screenRect)
    {
        var r = new Int32Rect(screenRect.X - X, screenRect.Y - Y, screenRect.Width, screenRect.Height);
        r.X = Math.Clamp(r.X, 0, Width - 1);
        r.Y = Math.Clamp(r.Y, 0, Height - 1);
        r.Width = Math.Clamp(r.Width, 1, Width - r.X);
        r.Height = Math.Clamp(r.Height, 1, Height - r.Y);
        var crop = new CroppedBitmap(Bitmap, r);
        crop.Freeze();
        return crop;
    }

    /// <summary>Copia BGRA (alfa = 255) de una región, para OCR.</summary>
    public byte[] CopyRegion(Int32Rect screenRect, out int width, out int height)
    {
        var src = Crop(screenRect);
        width = src.PixelWidth;
        height = src.PixelHeight;
        var buffer = new byte[width * height * 4];
        src.CopyPixels(buffer, width * 4, 0);
        for (var i = 3; i < buffer.Length; i += 4) buffer[i] = 255;
        return buffer;
    }
}
