using System.Numerics;
using SmoExporter.Core;

internal static class TextureColorBakeRegression
{
    public static int Run()
    {
        int checks = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidDataException(name);
            checks++;
        }

        Vector2[] uv = [new(-1, 0), new(1, 0), new(-1, 2), new(1, 2)];
        Vector4[] colors = [new(.25f, .5f, 1, .5f), new(.25f, .5f, 1, .5f),
            new(.25f, .5f, 1, .5f), new(.25f, .5f, 1, .5f)];
        uint[] faces = [0, 1, 2, 1, 3, 2];
        var source = new DecodedColorTexture(1, 1, new byte[] { 64, 128, 255, 128 }, UseAlpha: true);
        var result = TextureColorBaker.Bake(uv, colors, faces, new(1, 1, 1, .5f), source, 32);
        var center = result.Bgra32.AsSpan((16 * 32 + 16) * 4, 4);
        Check(center[0] == 64 && center[1] == 92 && center[2] == 137, "Texture and linear vertex RGB multiply in the expected channels.");
        Check(center[3] == 32, "Texture, vertex and material alpha multiply exactly once.");
        Check(result.TextureCoordinates[0] == new Vector2(.0625f, .0625f) &&
              result.TextureCoordinates[3] == new Vector2(.9375f, .9375f), "Tiled and integer UVs map to the full padded chart.");
        Check(result.Bgra32.AsSpan(16 * 4, 4).SequenceEqual(center), "The edge of the chart has matching padding.");
        Check(uv[0] == new Vector2(-1, 0) && colors[0].W == .5f, "Source UV and colors are unchanged.");

        var serviceAlpha = TextureColorBaker.Bake(uv, colors, faces, Vector4.One,
            source with { UseAlpha = false }, 32);
        Check(serviceAlpha.Bgra32[(16 * 32 + 16) * 4 + 3] == 128, "Opaque source ignores service alpha.");

        Vector2[] overlap = [.. uv, .. uv];
        Vector4[] unequal = [.. colors, Vector4.One, Vector4.One, Vector4.One, Vector4.One];
        try
        {
            TextureColorBaker.Bake(overlap, unequal, [.. faces, 4, 5, 6, 5, 7, 6], Vector4.One, size: 32);
            throw new InvalidOperationException("Conflicting UVs were silently overwritten.");
        }
        catch (ColorBakeLayoutException exception)
        {
            Check(exception.Message.Contains("Overlapping UV", StringComparison.Ordinal), "Conflicting UV samples are reported.");
        }
        var atlas = TextureColorBaker.BakeAtlas(overlap, unequal, [..faces, 4, 5, 6, 5, 7, 6], Vector4.One, size: 32);
        Check(atlas.SourceVertices!.SequenceEqual(new uint[] { 0, 1, 2, 1, 3, 2, 4, 5, 6, 5, 7, 6 }),
            "An atlas fallback preserves triangle and corner identity.");
        Check(atlas.Bgra32[(2 * 32 + 2) * 4 + 3] == 128 && atlas.Bgra32[(18 * 32 + 2) * 4 + 3] == 255,
            "Triangles with overlapping source UVs retain independent alpha.");
        var gradient = TextureColorBaker.Bake([Vector2.Zero, Vector2.UnitX, Vector2.UnitY],
            [new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1)], [0, 1, 2], Vector4.One, size: 32);
        var gradientPixel = gradient.Bgra32.AsSpan((8 * 32 + 8) * 4, 4);
        Check(gradientPixel[0] == gradientPixel[1] && gradientPixel[0] > 100 && gradientPixel[2] > gradientPixel[0],
            "Textureless vertex colors interpolate in barycentric coordinates.");
        var overlay = TextureColorBaker.BakeOverlay([Vector2.Zero, Vector2.UnitX, Vector2.UnitY],
            [Vector2.One, new(2, 1), new(1, 2)], [new(1, 1, 1, .5f), new(1, 1, 1, .5f), new(1, 1, 1, .5f)],
            [0, 1, 2], new(1, 1, new byte[] { 0, 0, 255, 0 }, false),
            new(1, 1, new byte[] { 255, 0, 0, 128 }, true), 32);
        Check(overlay.Bgra32.AsSpan((8 * 32 + 8) * 4, 4).SequenceEqual(new byte[] { 64, 0, 191, 255 }),
            "Opaque base plus source-alpha overlay composites colors and keeps the surface opaque.");
        Console.WriteLine($"PASS: {checks} format-independent vertex color bake checks");
        return 0;
    }
}
