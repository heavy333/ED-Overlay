using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EDOverlay.Vision;

// Pixels are tightly packed BGRA, matching WGC and WPF. Screen frames are never written to disk.
internal sealed record Pixels(int Width, int Height, byte[] Bytes)
{
    internal static Pixels FromBitmap(BitmapSource source)
    {
        int w = source.PixelWidth, h = source.PixelHeight;
        if (w < 1 || h < 1 || w > 16384 || h > 16384 || (long)w * h > 32_000_000)
            throw new InvalidDataException("Image dimensions are outside the supported range.");
        if (source.Format != PixelFormats.Bgra32)
            source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var buffer = GC.AllocateUninitializedArray<byte>(w * h * 4);
        source.CopyPixels(buffer, w * 4, 0);
        return new(w, h, buffer);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Luma(int i) => (Bytes[i] * 19 + Bytes[i + 1] * 183 + Bytes[i + 2] * 54) >> 8;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Light(int x, int y) => Luma((y * Width + x) * 4);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal int Sample(double x, double y, int channel = -1)
    {
        int ix = (int)x, iy = (int)y;
        if ((uint)ix >= Width - 1 || (uint)iy >= Height - 1) return 0;
        int i = 4 * (iy * Width + ix);
        int j = i + Width * 4;
        double tx = x - ix, ty = y - iy;
        if (channel >= 0)
            return (int)(((1 - tx) * Bytes[i + channel] + tx * Bytes[i + 4 + channel]) * (1 - ty) +
                         ((1 - tx) * Bytes[j + channel] + tx * Bytes[j + 4 + channel]) * ty);
        return (int)(((1 - tx) * Luma(i) + tx * Luma(i + 4)) * (1 - ty) + ((1 - tx) * Luma(j) + tx * Luma(j + 4)) * ty);
    }
}

internal sealed class Gray
{
    internal readonly int Width, Height;
    internal readonly byte[] Bytes;
    internal Gray(int width, int height)
    {
        Width = width; Height = height;
        Bytes = GC.AllocateUninitializedArray<byte>(checked(width * height));
        Array.Fill(Bytes, (byte)255);
    }
    internal Gray Cut(int x, int y, int width, int height, int padding = 10)
    {
        var result = new Gray(width + padding * 2, height + padding * 2);
        for (int j = 0; j < height; j++)
            Buffer.BlockCopy(Bytes, (j + y) * Width + x, result.Bytes, (j + padding) * result.Width + padding, width);
        return result;
    }
}
