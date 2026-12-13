using System.Numerics;

namespace SmoExporter.Core;

public static partial class TextureColorBaker
{
    internal static int MinimumAtlasSize(int triangleIndexCount) =>
        (int)Math.Ceiling(Math.Sqrt(triangleIndexCount / 3)) * (2 * Padding + 4);

    /// <summary>Uses one padded UV chart per triangle so distinct vertex colors
    /// can sample the same source UVs without overwriting each other.</summary>
    public static BakedColorTexture BakeAtlas(ReadOnlySpan<Vector2> uv, ReadOnlySpan<Vector4> colors,
        ReadOnlySpan<uint> triangles, Vector4 tint, DecodedColorTexture? texture = null, int size = 512) =>
        BakeAtlas(uv, colors, triangles, tint, texture, size, [], null);

    /// <summary>Bakes two diffuse-modulated maps with separate UVs, an opaque
    /// base pass and a source-alpha overlay using normalized texture bytes.</summary>
    public static BakedColorTexture BakeOverlay(ReadOnlySpan<Vector2> baseUv, ReadOnlySpan<Vector2> overlayUv,
        ReadOnlySpan<Vector4> colors, ReadOnlySpan<uint> triangles, DecodedColorTexture baseTexture,
        DecodedColorTexture overlayTexture, int size = 512) =>
        BakeAtlas(baseUv, colors, triangles, Vector4.One, baseTexture, size, overlayUv, overlayTexture);

    private static BakedColorTexture BakeAtlas(ReadOnlySpan<Vector2> uv, ReadOnlySpan<Vector4> colors,
        ReadOnlySpan<uint> triangles, Vector4 tint, DecodedColorTexture? texture, int size,
        ReadOnlySpan<Vector2> overlayUv, DecodedColorTexture? overlay)
    {
        if (size is < 16 or > 2048)
            throw new ArgumentOutOfRangeException(nameof(size));
        if (colors.IsEmpty || triangles.IsEmpty || triangles.Length % 3 != 0 || !IsUnitColor(tint) ||
            texture is not null && (uv.Length != colors.Length || texture.Width <= 0 || texture.Height <= 0 ||
                (long)texture.Width * texture.Height * 4 != texture.Bgra32.Length) ||
            overlay is not null && (overlayUv.Length != colors.Length || overlay.Width <= 0 || overlay.Height <= 0 ||
                (long)overlay.Width * overlay.Height * 4 != overlay.Bgra32.Length))
            throw new InvalidDataException("Invalid inputs for the vertex-color atlas.");

        int triangleCount = triangles.Length / 3;
        int columns = (int)Math.Ceiling(Math.Sqrt(triangleCount));
        int cell = size / columns;
        if (cell < 2 * Padding + 4)
            throw new InvalidDataException("Too many triangles for a padded color atlas at the selected resolution.");

        var pixels = new byte[size * size * 4];
        var outputUv = new Vector2[triangles.Length];
        var outputIndices = new uint[triangles.Length];
        float inner = cell - 2 * Padding - 1;
        for (int tri = 0; tri < triangleCount; tri++)
        {
            int index = tri * 3;
            uint a = triangles[index], b = triangles[index + 1], c = triangles[index + 2];
            if (a >= colors.Length || b >= colors.Length || c >= colors.Length ||
                !IsUnitColor(colors[(int)a]) || !IsUnitColor(colors[(int)b]) || !IsUnitColor(colors[(int)c]))
                throw new InvalidDataException("Invalid vertex index or color in the atlas triangle list.");

            Vector2 uvA = Vector2.Zero, uvB = Vector2.Zero, uvC = Vector2.Zero;
            Vector2 overlayA = Vector2.Zero, overlayB = Vector2.Zero, overlayC = Vector2.Zero;
            if (texture is not null)
            {
                uvA = uv[(int)a]; uvB = uv[(int)b]; uvC = uv[(int)c];
                if (!Finite(uvA) || !Finite(uvB) || !Finite(uvC))
                    throw new InvalidDataException("Color baking requires finite UVs.");
            }
            if (overlay is not null)
            {
                overlayA = overlayUv[(int)a]; overlayB = overlayUv[(int)b]; overlayC = overlayUv[(int)c];
                if (!Finite(overlayA) || !Finite(overlayB) || !Finite(overlayC))
                    throw new InvalidDataException("Color baking requires finite overlay UVs.");
            }

            int left = tri % columns * cell, top = tri / columns * cell;
            Vector2 origin = new(left + Padding + 0.5f, top + Padding + 0.5f);
            outputUv[index] = origin / size;
            outputUv[index + 1] = (origin + new Vector2(inner, 0)) / size;
            outputUv[index + 2] = (origin + new Vector2(0, inner)) / size;
            outputIndices[index] = (uint)index;
            outputIndices[index + 1] = (uint)(index + 1);
            outputIndices[index + 2] = (uint)(index + 2);

            for (int y = 0; y < cell; y++)
            for (int x = 0; x < cell; x++)
            {
                float wb = Math.Clamp((x - Padding) / inner, 0f, 1f);
                float wc = Math.Clamp((y - Padding) / inner, 0f, 1f);
                if (wb + wc > 1f)
                {
                    float excess = (wb + wc - 1f) * 0.5f;
                    wb -= excess;
                    wc -= excess;
                }
                float wa = 1f - wb - wc;
                Vector4 color = tint * (wa * colors[(int)a] + wb * colors[(int)b] + wc * colors[(int)c]);
                Vector4 composed = color;
                if (texture is not null)
                    composed *= SampleRepeated(texture, wa * uvA + wb * uvB + wc * uvC, linearRgb: overlay is null);
                if (overlay is not null)
                {
                    Vector4 foreground = color * SampleRepeated(overlay, wa * overlayA + wb * overlayB + wc * overlayC, linearRgb: false);
                    composed = Vector4.Lerp(composed, foreground, foreground.W);
                    composed.W = 1f;
                }
                Store(pixels.AsSpan(((top + y) * size + left + x) * 4, 4), false, composed, linearRgb: overlay is null);
            }
        }
        return new(size, size, pixels, outputUv)
        {
            SourceVertices = triangles.ToArray(),
            TriangleIndices = outputIndices
        };
    }

    private static bool Finite(Vector2 value) => float.IsFinite(value.X) && float.IsFinite(value.Y);
}
