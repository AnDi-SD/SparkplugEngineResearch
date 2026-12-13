using System.Numerics;

namespace SmoExporter.Core;

public sealed record DecodedColorTexture(int Width, int Height, ReadOnlyMemory<byte> Bgra32,
    bool UseAlpha);

public sealed record BakedColorTexture(int Width, int Height, byte[] Bgra32, Vector2[] TextureCoordinates)
{
    /// <summary>When populated, the atlas duplicates vertices by triangle corner.</summary>
    public uint[]? SourceVertices { get; init; }
    public uint[]? TriangleIndices { get; init; }
}

/// <summary>Rasterizes the exported base color into a top-down BGRA image. Vertex
/// colors and the tint are linear, while source and destination RGB bytes are sRGB.</summary>
public static partial class TextureColorBaker
{
    private const int Padding = 2;
    private static readonly float[] LinearFromByte = Enumerable.Range(0, 256).Select(value =>
    {
        float srgb = value / 255f;
        return srgb <= 0.04045f ? srgb / 12.92f : MathF.Pow((srgb + 0.055f) / 1.055f, 2.4f);
    }).ToArray();

    public static BakedColorTexture Bake(ReadOnlySpan<Vector2> uv, ReadOnlySpan<Vector4> colors,
        ReadOnlySpan<uint> triangles, Vector4 tint, DecodedColorTexture? texture = null, int size = 512)
    {
        if (size is < 16 or > 2048)
            throw new ArgumentOutOfRangeException(nameof(size));
        if (uv.IsEmpty || colors.Length != uv.Length || triangles.IsEmpty || triangles.Length % 3 != 0)
            throw new InvalidDataException("Color baking requires UVs and colors for every vertex and a triangle list.");
        if (!IsUnitColor(tint) || texture is not null &&
            (texture.Width <= 0 || texture.Height <= 0 || (long)texture.Width * texture.Height * 4 != texture.Bgra32.Length))
            throw new InvalidDataException("Invalid color or source texture for color baking.");

        Vector2 min = new(float.PositiveInfinity);
        Vector2 max = new(float.NegativeInfinity);
        foreach (var coord in uv)
        {
            if (!float.IsFinite(coord.X) || !float.IsFinite(coord.Y))
                throw new InvalidDataException("Color baking requires finite UVs.");
            min = Vector2.Min(min, coord);
            max = Vector2.Max(max, coord);
        }
        foreach (Vector4 color in colors)
            if (!IsUnitColor(color))
                throw new InvalidDataException("Color baking requires RGBA in the range [0, 1].");

        Vector2 span = max - min;
        if (span.X <= 0 || span.Y <= 0 || !float.IsFinite(span.X) || !float.IsFinite(span.Y))
            throw new ColorBakeLayoutException("The UV layout has no two-dimensional area.");

        var pixelUv = new Vector2[uv.Length];
        var outputUv = new Vector2[uv.Length];
        for (int vertex = 0; vertex < uv.Length; vertex++)
        {
            Vector2 normalized = (uv[vertex] - min) / span;
            pixelUv[vertex] = normalized * (size - 2 * Padding) + new Vector2(Padding);
            outputUv[vertex] = pixelUv[vertex] / size;
        }

        var pixels = new byte[size * size * 4];
        var covered = new bool[size * size];
        int remainingWork = Math.Max(1_000_000, size * size * 16);
        for (int index = 0; index < triangles.Length; index += 3)
        {
            uint first = triangles[index], second = triangles[index + 1], third = triangles[index + 2];
            if (first >= uv.Length || second >= uv.Length || third >= uv.Length)
                throw new InvalidDataException("Color-bake triangle index is outside the vertex array.");
            int a = (int)first, b = (int)second, c = (int)third;
            Vector2 origin = pixelUv[a];
            Vector2 edge1 = pixelUv[b] - origin, edge2 = pixelUv[c] - origin;
            float area = Cross(edge1, edge2);
            if (MathF.Abs(area) < 0.00001f)
                throw new ColorBakeLayoutException("A UV triangle has zero area at the requested resolution.");
            Vector2 low = Vector2.Min(origin, Vector2.Min(pixelUv[b], pixelUv[c]));
            Vector2 high = Vector2.Max(origin, Vector2.Max(pixelUv[b], pixelUv[c]));
            int x0 = (int)MathF.Floor(low.X), x1 = (int)MathF.Ceiling(high.X);
            int y0 = (int)MathF.Floor(low.Y), y1 = (int)MathF.Ceiling(high.Y);
            remainingWork -= (x1 - x0) * (y1 - y0);
            if (remainingWork < 0)
                throw new ColorBakeLayoutException("The UV layout exceeds the color-bake rasterization budget.");

            bool hit = false;
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                Vector2 offset = new Vector2(x + 0.5f, y + 0.5f) - origin;
                float wb = Cross(offset, edge2) / area, wc = Cross(edge1, offset) / area;
                float wa = 1 - wb - wc;
                if (wa < -0.00001f || wb < -0.00001f || wc < -0.00001f)
                    continue;

                hit = true;
                Vector4 color = tint * (wa * colors[a] + wb * colors[b] + wc * colors[c]);
                if (texture is not null)
                    color *= SampleRepeated(texture, wa * uv[a] + wb * uv[b] + wc * uv[c]);
                int pixel = y * size + x;
                Store(pixels.AsSpan(pixel * 4, 4), covered[pixel], color);
                covered[pixel] = true;
            }
            if (!hit)
                throw new ColorBakeLayoutException("A UV triangle covers no texels. Increase the bake resolution.");
        }
        FillGutter(pixels, covered, size);
        return new(size, size, pixels, outputUv);
    }

    private static bool IsUnitColor(Vector4 color) =>
        color.X is >= 0 and <= 1 && color.Y is >= 0 and <= 1 &&
        color.Z is >= 0 and <= 1 && color.W is >= 0 and <= 1;

    private static float Cross(Vector2 left, Vector2 right) => left.X * right.Y - left.Y * right.X;

    private static Vector4 SampleRepeated(DecodedColorTexture texture, Vector2 uv, bool linearRgb = true)
    {
        float x = (uv.X - MathF.Floor(uv.X)) * texture.Width - 0.5f;
        float y = (uv.Y - MathF.Floor(uv.Y)) * texture.Height - 0.5f;
        int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y);
        return Vector4.Lerp(
            Vector4.Lerp(ReadTexel(texture, left, top, linearRgb), ReadTexel(texture, left + 1, top, linearRgb), x - left),
            Vector4.Lerp(ReadTexel(texture, left, top + 1, linearRgb), ReadTexel(texture, left + 1, top + 1, linearRgb), x - left), y - top);
    }

    private static Vector4 ReadTexel(DecodedColorTexture texture, int x, int y, bool linearRgb)
    {
        int px = (x + texture.Width) % texture.Width, py = (y + texture.Height) % texture.Height;
        var bytes = texture.Bgra32.Span;
        int index = (py * texture.Width + px) * 4;
        if (!linearRgb)
            return new(bytes[index + 2] / 255f, bytes[index + 1] / 255f, bytes[index] / 255f,
                texture.UseAlpha ? bytes[index + 3] / 255f : 1f);
        return new(LinearFromByte[bytes[index + 2]], LinearFromByte[bytes[index + 1]],
            LinearFromByte[bytes[index]], texture.UseAlpha ? bytes[index + 3] / 255f : 1f);
    }

    private static void Store(Span<byte> destination, bool covered, Vector4 color, bool linearRgb = true)
    {
        Span<byte> value = stackalloc byte[4]
        {
            linearRgb ? ToSrgbByte(color.Z) : ToByte(color.Z),
            linearRgb ? ToSrgbByte(color.Y) : ToByte(color.Y),
            linearRgb ? ToSrgbByte(color.X) : ToByte(color.X), ToByte(color.W)
        };
        if (covered)
        {
            for (int channel = 0; channel < value.Length; channel++)
                if (Math.Abs(destination[channel] - value[channel]) > 1)
                    throw new ColorBakeLayoutException("Overlapping UV triangles require different colors in the same texel.");
            return;
        }
        value.CopyTo(destination);
    }

    private static byte ToSrgbByte(float linear) => ToByte(linear <= 0.0031308f
        ? 12.92f * linear : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f);

    private static byte ToByte(float value) => (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);

    private static void FillGutter(byte[] pixels, bool[] covered, int size)
    {
        for (int pass = 0; pass < Padding; pass++)
        {
            var old = (bool[])covered.Clone();
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int pixel = y * size + x;
                if (old[pixel])
                    continue;
                int source = x > 0 && old[pixel - 1] ? pixel - 1 :
                    x < size - 1 && old[pixel + 1] ? pixel + 1 :
                    y > 0 && old[pixel - size] ? pixel - size :
                    y < size - 1 && old[pixel + size] ? pixel + size : -1;
                if (source < 0)
                    continue;
                pixels.AsSpan(source * 4, 4).CopyTo(pixels.AsSpan(pixel * 4, 4));
                covered[pixel] = true;
            }
        }
    }
}

public sealed class ColorBakeLayoutException(string message) : Exception(message);
