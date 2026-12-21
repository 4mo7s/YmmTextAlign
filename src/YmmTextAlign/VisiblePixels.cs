using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct2D1;
using Vortice.DXGI;
using Vortice.Mathematics;
using Rect = System.Windows.Rect;

namespace YmmTextAlign;

// Local image bounds include the whole transparent bitmap and the corners
// of a rotated shape. Render in project pixels, even outside the frame.
internal static class VisiblePixels
{
    private const int TileSize = 2048;

    internal static Rect Measure(ID2D1DeviceContext dc, ID2D1Image image, Rect extent)
    {
        // Keep memory bounded for large photos. Reject extreme effect outputs
        // before converting to integer dimensions or allocating GPU resources.
        const int padding = 2;
        var originX = Math.Floor(extent.Left) - padding;
        var originY = Math.Floor(extent.Top) - padding;
        var w = Math.Ceiling(extent.Right) + padding - originX;
        var h = Math.Ceiling(extent.Bottom) + padding - originY;
        if (w <= 0 || h <= 0 || w * h > 80_000_000 || w > 100_000 || h > 100_000)
            throw new InvalidOperationException("描画範囲が大きすぎます。拡大率やエフェクトを確認してください");

        int width = (int)w, height = (int)h;
        var size = new SizeI(Math.Min(TileSize, width), Math.Min(TileSize, height));
        var format = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied);
        using var target = dc.CreateBitmap(size, IntPtr.Zero, 0, new BitmapProperties1(format, 96, 96, BitmapOptions.Target));
        using var cpu = dc.CreateBitmap(size, IntPtr.Zero, 0,
            new BitmapProperties1(format, 96, 96, BitmapOptions.CpuRead | BitmapOptions.CannotDraw));
        var row = new int[size.Width];
        var result = Rect.Empty;
        var oldTransform = dc.Transform;
        using var oldTarget = dc.Target;
        try
        {
            for (int y = 0; y < height; y += size.Height)
            for (int x = 0; x < width; x += size.Width)
            {
                dc.Target = target;
                dc.Transform = Matrix3x2.CreateTranslation((float)(-originX - x), (float)(-originY - y));
                dc.BeginDraw();
                try
                {
                    dc.Clear(new Color4(0, 0, 0, 0));
                    dc.DrawImage(image);
                }
                finally { dc.EndDraw(); }
                dc.Target = null;
                cpu.CopyFromBitmap(target);
                var mapped = cpu.Map(MapOptions.Read);
                try
                {
                    int columns = Math.Min(size.Width, width - x);
                    int rows = Math.Min(size.Height, height - y);
                    for (int r = 0; r < rows; r++)
                    {
                        Marshal.Copy(mapped.Bits + r * mapped.Pitch, row, 0, columns);
                        // In BGRA little-endian format, a zero alpha byte puts
                        // the entire signed pixel in [0, 0x00ffffff].
                        var pixels = row.AsSpan(0, columns);
                        int first = pixels.IndexOfAnyExceptInRange(0, 0x00ffffff);
                        if (first < 0) continue;
                        int last = pixels.LastIndexOfAnyExceptInRange(0, 0x00ffffff);
                        result.Union(new Rect(originX + x + first, originY + y + r, last - first + 1, 1));
                    }
                }
                finally { cpu.Unmap(); }
            }
        }
        finally
        {
            dc.Target = oldTarget;
            dc.Transform = oldTransform;
        }
        return result;
    }
}
