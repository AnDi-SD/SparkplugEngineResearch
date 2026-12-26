using System.Numerics;
using SmoExporter.Core;
using SmoViewer.Core;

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
        CheckMaterialFrame(Check);
        CheckUniformOverlay(Check);
        Console.WriteLine($"PASS: {checks} format-independent texture baking checks");
        return 0;
    }

    private static void CheckMaterialFrame(Action<bool, string> check)
    {
        const int center = (8 * 32 + 8) * 4;
        uint[] triangle = [0, 1, 2];
        Vector2[] uv = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY];
        var opaqueRed = new MaterialTexturePass([], null, new(1, 0, 0, 0),
            MaterialVertexColor.None, false, MaterialPassBlend.Opaque);
        var blueGlow = new MaterialTexturePass(uv, new(1, 1, new byte[] { 255, 0, 0, 64 }, true),
            new(1, 1, 1, 0), MaterialVertexColor.None, true, MaterialPassBlend.Additive);
        var opaque = TextureColorBaker.BakeMaterialFrame(3, [], triangle, [opaqueRed, blueGlow], 32);
        check(opaque.Bgra32.AsSpan(center, 4).SequenceEqual(new byte[] { 64, 0, 255, 255 }),
            "The opaque pass covers the surface, and SELECTARG1 uses texture alpha for the additive pass.");
        var transparentRed = opaqueRed with { Blend = MaterialPassBlend.Alpha, VertexColor = MaterialVertexColor.Replace };
        Vector4[] colors = [new(1, 0, 0, 128f / 255), new(1, 0, 0, 128f / 255), new(1, 0, 0, 128f / 255)];
        var transparent = TextureColorBaker.BakeMaterialFrame(3, colors, triangle, [transparentRed, blueGlow], 32);
        check(transparent.Bgra32.AsSpan(center, 4).SequenceEqual(new byte[] { 128, 0, 255, 128 }),
            "The transparent pass retains vertex coverage and stores the additive contribution in straight RGB.");
        var colored = transparentRed with { Diffuse = new(0, .5f, 1, .25f), VertexColor = MaterialVertexColor.None };
        var frame = TextureColorBaker.BakeMaterialFrame(3, [], triangle, [colored], 32);
        check(frame.Bgra32.AsSpan(center, 4).SequenceEqual(new byte[] { 255, 128, 0, 64 }),
            "An untextured pass preserves the sampled material RGB and diffuse alpha.");
    }

    private static void CheckUniformOverlay(Action<bool, string> check)
    {
        const int materialIndex = 3;
        const int atlasSize = 32;
        const int atlasPixel = (8 * atlasSize + 8) * 4;
        string layerWarning = SmoSceneBuilder.LayerProjectionWarning(materialIndex);
        var baseTexture = new SmoLoadedTexture(4, 4,
            SmoTexture.CreateTransient("base", 1, 1, [0, 0, 255, 0], 4), null);
        var overlayTexture = new SmoLoadedTexture(5, 5,
            SmoTexture.CreateTransient("overlay", 1, 1, [255, 0, 0, 128], 5), null);
        var baseLayer = new SmoLoadedMaterialLayer(0, baseTexture, null, 0, false, [], [], false, false);
        var overlayLayer = baseLayer with { Texture = overlayTexture };
        var renderStates = new uint[11];
        renderStates[8] = 2; // The PC draw uses vertex diffuse.
        var material = new SmoLoadedMaterial(3, materialIndex, renderStates, 0, [], null, 0,
            [new(0, [baseLayer]), new(2, [overlayLayer])]);
        var baseRaster = new SmoMaterialRasterState(KnownMask: 65535, DepthEnable: 1,
            FillMode: 3, ShadeMode: 2, DepthWrite: 1, AlphaTest: 1, SourceBlend: 2,
            DestinationBlend: 1, CullMode: 3, DepthFunction: 4, AlphaReference: 0,
            AlphaFunction: 7, BlendEnable: 1, SpecularEnable: 0, LightingEnable: 0,
            DiffuseSource: 1, AmbientSource: 0);
        var baseStage = new SmoMaterialTextureStage(baseTexture, KnownMask: 1023, ColorOperation: 4,
            AlphaOperation: 4, AddressU: 1, AddressV: 1, BorderColor: 0, Magnification: 2,
            Minification: 2, MipFilter: 2, Coordinates: 0, TransformFlags: 0, UVTransform: null);
        var disabledStage = baseStage with { Texture = null, ColorOperation = 1 };
        var basePass = new SmoMaterialDrawPass(0, 0, baseRaster, Vector4.One, Vector4.Zero,
            Vector4.Zero, Vector4.Zero, null, [baseStage, disabledStage]);
        var overlayPass = basePass with
        {
            Ordinal = 1,
            Raster = baseRaster with { SourceBlend = 5, DestinationBlend = 6 },
            Stages = [baseStage with { Texture = overlayTexture, Coordinates = 1 }, disabledStage]
        };
        Matrix4x4 identity = Matrix4x4.Identity;
        var mesh = new SmoExportMesh(6, 6, "uniform", 0, 0, 0, 0, 0,
            [Vector3.Zero, Vector3.UnitX, Vector3.UnitY], [],
            [Vector2.Zero, Vector2.UnitX, Vector2.UnitY], [Vector2.One, new(2, 1), new(1, 2)],
            [], [], [], [0, 1, 2], null, null, Vector4.One, true, null, null, identity, identity)
        {
            RenderableObjectIndex = 101,
            UniformVertexColor = new(0.5f, 1, 1, 0),
            LoadedMaterial = material,
            MaterialDraw = new(materialIndex, 1, [basePass, overlayPass])
        };
        var tinted = mesh with { RenderableObjectIndex = 102, UniformVertexColor = new(1, 1, 0.5f, 0.5f) };
        var shared = mesh with { RenderableObjectIndex = 103 };
        var scene = new SmoExportScene("uniform-overlay.smo", string.Empty, 1,
            SmoExportResourceTypes.Meshes | SmoExportResourceTypes.Materials | SmoExportResourceTypes.Textures,
            SmoExportSceneMode.All, [mesh, tinted, shared], [], [], [], [], [layerWarning]);

        var baked = SmoBakedTextures.Apply(scene, atlasSize);
        check(baked.Meshes[0].Texture is { } darkTexture &&
            darkTexture.Bgra32Pixels.Span.Slice(atlasPixel, 4).SequenceEqual(new byte[] { 0, 0, 128, 255 }),
            "Zero uniform vertex alpha hides the overlay and keeps the tinted base opaque.");
        check(baked.Meshes[1].Texture is { } tintedTexture &&
            tintedTexture.Bgra32Pixels.Span.Slice(atlasPixel, 4).SequenceEqual(new byte[] { 32, 0, 191, 255 }),
            "Uniform RGB and alpha affect the base and overlay once with a distinct cached outcome.");
        check(ReferenceEquals(baked.Meshes[0].Texture, baked.Meshes[2].Texture),
            "Uniform variants with the same tint reuse the baked texture.");
        check(baked.Meshes.All(value => value.UniformVertexColor is null && value.MaterialColor == Vector4.One &&
            !value.UsesAlphaBlend && value.Texture?.OpacityMaskPngBytes is null),
            "A flattened overlay clears the source tint and exports an opaque material.");
        check(!baked.Warnings.Contains(layerWarning), "A fully baked material clears its fallback warning.");

        var cutoffPass = overlayPass with { Raster = overlayPass.Raster with { AlphaReference = 32 } };
        var unsupported = mesh with { RenderableObjectIndex = 104, MaterialDraw = new(materialIndex, 1, [basePass, cutoffPass]) };
        var partial = SmoBakedTextures.Apply(scene with { Meshes = [mesh, unsupported] }, atlasSize);
        check(ReferenceEquals(partial.Meshes[1], unsupported) && partial.Warnings.Contains(layerWarning),
            "An unsupported alpha test preserves its source variant and the shared material warning.");
        var repeated = SmoBakedTextures.Apply(baked, atlasSize);
        check(repeated.Meshes.SequenceEqual(baked.Meshes) && repeated.Warnings.SequenceEqual(baked.Warnings),
            "A second bake keeps the flattened variants and their existing diagnostics.");

        var opaqueBases = SmoBakedTextures.ApplyOpaqueBases(scene);
        check(opaqueBases.Meshes[0].Texture is { } baseImage &&
            baseImage.Bgra32Pixels.Span[..4].SequenceEqual(new byte[] { 0, 0, 128, 255 }) &&
            !opaqueBases.Meshes[0].UsesAlphaBlend && ReferenceEquals(opaqueBases.Meshes[1], tinted),
            "Default projection bakes only the opaque base with a uniformly zero-alpha overlay.");
        check(opaqueBases.Warnings.Contains(layerWarning) &&
            opaqueBases.SummaryNotes.Any(note => note.StartsWith("STATIC_OPAQUE_BASE_BAKED:", StringComparison.Ordinal)),
            "Partial default projection reports the baked base and keeps the warning for the remaining overlay.");

        var completed = SmoBakedTextures.Apply(opaqueBases, atlasSize);
        check(ReferenceEquals(completed.Meshes[0], opaqueBases.Meshes[0]) &&
            ReferenceEquals(completed.Meshes[2], opaqueBases.Meshes[2]),
            "A full bake reuses the already flattened geometry and base textures.");
        check(!completed.Warnings.Contains(layerWarning) && completed.Meshes[1].Texture is { } completedTint &&
            baked.Meshes[1].Texture is { } directTint &&
            completedTint.Bgra32Pixels.Span.SequenceEqual(directTint.Bgra32Pixels.Span),
            "A full bake completes the remaining overlay and clears the shared material warning.");

        var cutout = mesh with
        {
            UniformVertexColor = null,
            Colors = [new(.5f, 1, 1, .5f), new(.5f, 1, 1, .5f), new(.5f, 1, 1, .5f)],
            Texture = SmoSceneBuilder.BuildExportTexture(5, "overlay", 1, 1, overlayTexture.Texture!.Bgra32Pixels),
            LoadedMaterial = material with { ColorControllerId = 123, Passes = [new(2, [overlayLayer])] },
            MaterialDraw = new(materialIndex, 1, [overlayPass with
            {
                Raster = overlayPass.Raster with { AlphaReference = 64 },
                Stages = [baseStage with { Texture = overlayTexture }, disabledStage]
            }])
        };
        var cutoutPass = cutout.MaterialDraw!.Passes[0];
        var stricter = cutout with
        {
            MaterialDraw = new(materialIndex, 1, [cutoutPass with { Raster = cutoutPass.Raster with { AlphaReference = 65 } }])
        };
        var cutouts = SmoBakedTextures.Apply(scene with { Meshes = [cutout, stricter], Warnings = [] }, atlasSize);
        check(cutouts.Meshes[0].Texture?.Bgra32Pixels.Span[atlasPixel + 3] == 64 &&
            cutouts.Meshes[1].Texture?.Bgra32Pixels.Span[atlasPixel + 3] == 0,
            "The exact GREATER_EQUAL alpha reference passes while the higher reference clears the same texel.");
        check(cutouts.Meshes.All(value => value.Colors.Length == 0) && cutouts.Warnings.Count == 0,
            "A material color controller does not suppress baking a confirmed vertex-diffuse pass.");
    }
}
