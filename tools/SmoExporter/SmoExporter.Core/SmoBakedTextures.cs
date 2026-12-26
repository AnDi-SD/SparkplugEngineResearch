using System.Numerics;
using System.Security.Cryptography;
using SmoViewer.Core;

namespace SmoExporter.Core;

/// <summary>Applies the format-independent color baker to an export scene.</summary>
public static class SmoBakedTextures
{
    public static SmoExportScene Apply(SmoExportScene scene, int? size = null) =>
        Apply(scene, size, opaqueBasesOnly: false);

    internal static SmoExportScene ApplyOpaqueBases(SmoExportScene scene, int? size = null) =>
        Apply(scene, size, opaqueBasesOnly: true);

    private static SmoExportScene Apply(SmoExportScene scene, int? size, bool opaqueBasesOnly)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if ((scene.Resources & SmoExportResourceTypes.Textures) == 0)
            throw new InvalidOperationException("Baking vertex colors requires texture export.");
        if (size is < 16 or > 2048)
            throw new ArgumentOutOfRangeException(nameof(size));

        int nextTextureIndex = scene.Meshes.SelectMany(mesh => new[] { mesh.Texture, mesh.EffectTexture })
            .Select(texture => texture?.ObjectIndex ?? -1).DefaultIfEmpty(-1).Max();
        var images = new Dictionary<(string Hash, bool Blend), SmoExportTexture>();
        var outcomes = new Dictionary<(Vector2[] Uv, Vector4[] Colors, Vector4? UniformColor, uint[] Indices,
            SmoExportTexture? Base, Vector4 Tint, bool Blend, StaticOverlay? Overlay, byte? Cutoff), BakeOutcome>();
        var warnings = scene.Warnings.ToList();
        var diagnostics = scene.Diagnostics.ToList();
        var summary = scene.SummaryNotes.ToList();
        var result = new List<SmoExportMesh>(scene.Meshes.Count);
        var remappedStreams = new Dictionary<(Array Data, uint[] Vertices), Array>();
        int atlasCount = 0;
        int enlargedCount = 0;
        int overlayCount = 0;
        var resolvedLayers = new HashSet<int>();
        foreach (var mesh in scene.Meshes)
        {
            // With a uniform zero alpha, the verified second pass has no visible contribution.
            if (opaqueBasesOnly && (mesh.Colors.Length != 0 || mesh.UniformVertexColor is not { W: 0f }))
            {
                result.Add(mesh);
                continue;
            }
            StaticOverlay? overlay = mesh.Colors.Length != 0 || mesh.UniformVertexColor.HasValue
                ? GetStaticOverlay(mesh) : null;
            if (overlay is null && (opaqueBasesOnly || mesh.Colors.Length == 0))
            {
                result.Add(mesh);
                continue;
            }
            byte? vertexDiffuseCutoff = overlay is null ? GetVertexDiffuseCutoff(mesh) : null;
            if (overlay is null && (mesh.EffectTexture is not null || mesh.LoadedMaterial is { } material &&
                (material.Passes.Count > 1 || SmoMaterialFrameProjection.HasMaterialControllers(material) ||
                    material.Passes.Any(pass => pass.Layers.Count > 1) ||
                    material.ColorControllerId != 0 && vertexDiffuseCutoff is null)))
            {
                AddSkipped(mesh, "separate material passes or controllers affect the result.");
                result.Add(mesh);
                continue;
            }

            bool blend = overlay is null && mesh.UsesAlphaBlend;
            Vector4 tint = vertexDiffuseCutoff.HasValue ? Vector4.One : mesh.MaterialColor;
            if (!blend)
                tint.W = 1f;
            var key = (mesh.TextureCoordinates0, mesh.Colors, mesh.UniformVertexColor, mesh.TriangleIndices, mesh.Texture,
                tint, blend, overlay, vertexDiffuseCutoff);
            if (!outcomes.TryGetValue(key, out BakeOutcome? outcome))
            {
                try
                {
                    var source = mesh.Texture is { } texture
                        ? new DecodedColorTexture(texture.Width, texture.Height, texture.Bgra32Pixels, mesh.UsesAlphaBlend)
                        : null;
                    int atlasSize = GetAtlasSize(mesh.TriangleIndices.Length, size);
                    var baked = overlay is null ? BakeMesh(mesh, tint, source, size ?? 512, atlasSize) :
                        TextureColorBaker.BakeOverlay(overlay.BaseUv, overlay.OverlayUv, GetOverlayColors(mesh), mesh.TriangleIndices,
                            Decode(overlay.Base, useAlpha: false), Decode(overlay.Overlay, useAlpha: true), atlasSize);
                    if (vertexDiffuseCutoff is > 0)
                        for (int alpha = 3; alpha < baked.Bgra32.Length; alpha += 4)
                            if (baked.Bgra32[alpha] < vertexDiffuseCutoff.Value)
                                baked.Bgra32[alpha] = 0;
                    var imageKey = (Convert.ToHexString(SHA256.HashData(baked.Bgra32)), blend);
                    if (!images.TryGetValue(imageKey, out var image))
                    {
                        int index = checked(++nextTextureIndex);
                        image = SmoSceneBuilder.BuildExportTexture(index, $"baked_color_{index}",
                            baked.Width, baked.Height, baked.Bgra32);
                        images.Add(imageKey, image);
                    }
                    outcome = new(image, baked with { Bgra32 = [] }, null);
                }
                catch (InvalidDataException exception)
                {
                    outcome = new(null, null, exception.Message);
                }
                outcomes.Add(key, outcome);
            }
            if (outcome.Error is not null)
            {
                AddSkipped(mesh, outcome.Error);
                result.Add(mesh);
                continue;
            }
            if (outcome.Baked!.SourceVertices is not null)
                atlasCount++;
            if (size is null && outcome.Texture?.Width > 512)
                enlargedCount++;
            if (overlay is not null)
            {
                overlayCount++;
                resolvedLayers.Add(mesh.LoadedMaterial!.ObjectIndex);
            }
            result.Add(ApplyTexture(mesh, outcome.Texture!, outcome.Baked, blend, remappedStreams) with
                { StaticOverlayBaked = overlay is not null });
        }
        if (overlayCount > 0)
        {
            foreach (int resolved in resolvedLayers)
                if (!result.Any(mesh => mesh.LoadedMaterial?.ObjectIndex == resolved && !mesh.StaticOverlayBaked))
                    warnings.Remove(SmoSceneBuilder.LayerProjectionWarning(resolved));
            summary.Add(opaqueBasesOnly
                ? $"STATIC_OPAQUE_BASE_BAKED: {overlayCount} mesh variants use an opaque base with a zero-alpha overlay."
                : $"STATIC_OVERLAY_BAKED: {overlayCount} mesh variants compose an opaque base and source-alpha overlay.");
        }
        if (opaqueBasesOnly && overlayCount == 0 && warnings.Count == scene.Warnings.Count)
            return scene;
        if (atlasCount > 0)
            summary.Add($"COLOR_BAKE_ATLAS: {atlasCount} mesh variants use separate UV charts per triangle. Texture detail depends on atlas resolution.");
        if (enlargedCount > 0)
            summary.Add($"COLOR_BAKE_ATLAS_SIZE: {enlargedCount} mesh variants needed a larger atlas than 512 pixels to fit their charts.");
        var messages = warnings.ToHashSet(StringComparer.Ordinal);
        return scene with
        {
            Meshes = result,
            Warnings = warnings.Distinct().ToArray(),
            Diagnostics = diagnostics.Where(issue => messages.Contains(issue.Message)).Distinct().ToArray(),
            SummaryNotes = summary
        };

        void AddSkipped(SmoExportMesh mesh, string reason)
        {
            string message = $"COLOR_BAKE_SKIPPED: Model [{mesh.RenderableObjectIndex}] {mesh.Name}: {reason}";
            warnings.Add(message);
            diagnostics.Add(new(message, Mesh: mesh.VariantKey));
        }
    }

    internal static SmoExportMesh ApplyTexture(SmoExportMesh mesh, SmoExportTexture texture, BakedColorTexture baked,
        bool blend, Dictionary<(Array Data, uint[] Vertices), Array> remappedStreams)
    {
        T[] Remap<T>(T[] data)
        {
            if (baked.SourceVertices is not uint[] vertices || data.Length == 0)
                return data;
            var key = (data, vertices);
            if (!remappedStreams.TryGetValue(key, out Array? remapped))
                remappedStreams.Add(key, remapped = vertices.Select(index => data[(int)index]).ToArray());
            return (T[])remapped;
        }

        return mesh with
        {
            Texture = texture,
            TextureCoordinates0 = baked.TextureCoordinates,
            Positions = Remap(mesh.Positions),
            Normals = Remap(mesh.Normals),
            TextureCoordinates1 = Remap(mesh.TextureCoordinates1),
            BlendWeights = Remap(mesh.BlendWeights),
            JointIndices = Remap(mesh.JointIndices),
            TriangleIndices = baked.TriangleIndices ?? mesh.TriangleIndices,
            Colors = [],
            UniformVertexColor = null,
            MaterialColor = Vector4.One,
            UsesAlphaBlend = blend
        };
    }

    internal static int GetAtlasSize(int triangleIndexCount, int? requested)
    {
        if (requested is int size)
            return size;
        int minimum = TextureColorBaker.MinimumAtlasSize(triangleIndexCount);
        return minimum <= 512 ? 512 : minimum <= 1024 ? 1024 : 2048;
    }

    private static DecodedColorTexture Decode(SmoTexture texture, bool useAlpha) =>
        new(texture.Width, texture.Height, texture.Bgra32Pixels, useAlpha);

    private static Vector4[] GetOverlayColors(SmoExportMesh mesh)
    {
        if (mesh.Colors.Length != 0)
            return mesh.Colors;
        var colors = new Vector4[mesh.Positions.Length];
        Array.Fill(colors, mesh.UniformVertexColor!.Value);
        return colors;
    }

    private static byte? GetVertexDiffuseCutoff(SmoExportMesh mesh)
    {
        if (mesh.LoadedMaterial is not { RenderStates.Count: > 8 } material || material.RenderStates[8] != 2 ||
            mesh.MaterialDraw?.Passes is not [var pass] ||
            pass.Raster is not { KnownMask: 65535, LightingEnable: 0, FillMode: 3, ShadeMode: 2 } raster ||
            pass.Stages is not [{ KnownMask: 1023 } stage, { KnownMask: 1023, ColorOperation: 1 }, ..] ||
            stage.Texture?.ObjectIndex != mesh.Texture?.ObjectIndex)
            return null;
        if (mesh.Texture is not null && stage is not
            { ColorOperation: 4, AlphaOperation: 4, AddressU: 1, AddressV: 1, Coordinates: 0, TransformFlags: 0 })
            return null;

        if (raster.BlendEnable != 0 && raster is not
            ({ SourceBlend: 2, DestinationBlend: 1 } or { SourceBlend: 5, DestinationBlend: 6 }))
            return null;
        if (SmoSceneBuilder.AllSamplesPassAlphaTest(raster))
            return 0;
        return mesh.UsesAlphaBlend && raster is
            { SourceBlend: 5, DestinationBlend: 6, AlphaFunction: 7, AlphaReference: <= byte.MaxValue }
            ? (byte)raster.AlphaReference : null;
    }

    private static StaticOverlay? GetStaticOverlay(SmoExportMesh mesh)
    {
        if (mesh.EffectTexture is not null || mesh.LoadedMaterial is not { ColorControllerId: 0 } material ||
            material.RenderStates.Count <= 8 || material.RenderStates[8] != 2 ||
            material.Passes.Count != 2 || material.Passes.Any(pass => pass.Layers is not [
                { Animation: null, UvEnabled: false, UvControllerId: 0 }]) ||
            mesh.MaterialDraw?.Passes is not [var basePass, var overlayPass] ||
            !MatchesRaster(basePass.Raster, source: 2, destination: 1) ||
            !MatchesRaster(overlayPass.Raster, source: 5, destination: 6) ||
            !GetStage(basePass, out var first) || !GetStage(overlayPass, out var second))
            return null;

        var baseUv = first.Coordinates == 0 ? mesh.TextureCoordinates0 : mesh.TextureCoordinates1;
        var overlayUv = second.Coordinates == 0 ? mesh.TextureCoordinates0 : mesh.TextureCoordinates1;
        if (baseUv.Length != mesh.Positions.Length || overlayUv.Length != mesh.Positions.Length)
            return null;
        return new(first.Texture!.Texture!, second.Texture!.Texture!, baseUv, overlayUv);
    }

    private static bool MatchesRaster(SmoMaterialRasterState raster, uint source, uint destination) =>
        raster is { KnownMask: 65535, LightingEnable: 0, BlendEnable: 1, ShadeMode: 2,
            FillMode: 3, CullMode: 3, DepthEnable: 1, DepthWrite: 1, DepthFunction: 4 } &&
        SmoSceneBuilder.AllSamplesPassAlphaTest(raster) &&
        raster.SourceBlend == source && raster.DestinationBlend == destination;

    private static bool GetStage(SmoMaterialDrawPass pass, out SmoMaterialTextureStage stage)
    {
        if (pass.Stages is [
            { KnownMask: 1023, ColorOperation: 4, AlphaOperation: 4, AddressU: 1, AddressV: 1,
              TransformFlags: 0, Coordinates: <= 1, Texture.Texture: not null } first,
            { KnownMask: 1023, ColorOperation: 1 }, ..])
        {
            stage = first;
            return true;
        }
        stage = null!;
        return false;
    }

    private static BakedColorTexture BakeMesh(SmoExportMesh mesh, Vector4 tint, DecodedColorTexture? source,
        int size, int atlasSize)
    {
        if (source is null && mesh.TextureCoordinates0.Length != mesh.Colors.Length)
            return TextureColorBaker.BakeAtlas([], mesh.Colors, mesh.TriangleIndices, tint, size: atlasSize);
        try
        {
            return TextureColorBaker.Bake(mesh.TextureCoordinates0, mesh.Colors, mesh.TriangleIndices, tint, source, size);
        }
        catch (ColorBakeLayoutException)
        {
            return TextureColorBaker.BakeAtlas(mesh.TextureCoordinates0, mesh.Colors, mesh.TriangleIndices, tint, source, atlasSize);
        }
    }

    private sealed record BakeOutcome(SmoExportTexture? Texture, BakedColorTexture? Baked, string? Error);

    private sealed record StaticOverlay(SmoTexture Base, SmoTexture Overlay, Vector2[] BaseUv, Vector2[] OverlayUv);
}
