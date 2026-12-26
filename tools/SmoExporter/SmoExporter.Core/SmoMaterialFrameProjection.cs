using System.Numerics;
using System.Security.Cryptography;
using SmoViewer.Core;
using SmoViewer.Sparkplug;

namespace SmoExporter.Core;

internal static class SmoMaterialFrameProjection
{
    public static SmoExportScene Apply(SmoDocument document, SmoExportScene scene,
        IReadOnlyDictionary<int, SmoMesh> sourceMeshes, float elapsed, int? size)
    {
        if (size is < 16 or > 2048) throw new ArgumentOutOfRangeException(nameof(size));
        var materials = scene.Meshes.Select(mesh => mesh.LoadedMaterial).OfType<SmoLoadedMaterial>()
            .Where(HasMaterialControllers).DistinctBy(material => material.ObjectIndex).OrderBy(material => material.ObjectIndex).ToArray();
        if (materials.Length == 0) return scene;

        using var nativeScene = new SparkplugSceneRuntime(document, new Dictionary<int, SmoSkin>());
        var runtime = nativeScene.Materials;
        var controllers = new Dictionary<int, bool>();
        var targets = new List<SmoLoadedMaterial>(materials.Length);
        var warnings = scene.Warnings.ToList();
        var diagnostics = scene.Diagnostics.ToList();
        foreach (var material in materials)
        {
            try
            {
                var newControllers = runtime.ReferencedControllers(material.ObjectIndex)
                    .Where(index => !controllers.ContainsKey(index))
                    .Select(index => (Index: index, runtime.ReadClock(index).Enabled)).ToArray();
                foreach (var controller in newControllers)
                    controllers.Add(controller.Index, controller.Enabled);
                targets.Add(material);
            }
            catch (InvalidDataException error)
            {
                AddWarning(Skipped(material, error.Message), material.ObjectIndex);
            }
        }
        const uint snapshotFrame = 2;
        if (elapsed != 0f)
            foreach (var batch in controllers.Where(controller => controller.Value).Select(controller => controller.Key).Chunk(4096))
                runtime.ApplyControllers(batch, elapsed);

        // The native submission copies lighting colors before its frame update.
        // Resolve all pending colors first so the draw captures this time even
        // when a controller is shared by several materials.
        var colorFailures = new HashSet<int>();
        foreach (var material in targets.Where(material => material.ColorControllerId != 0))
        {
            try { runtime.UpdateColor(material.ObjectIndex, snapshotFrame); }
            catch (InvalidDataException error)
            {
                colorFailures.Add(material.ObjectIndex);
                AddWarning(Skipped(material, error.Message), material.ObjectIndex);
            }
        }
        var snapshots = new Dictionary<int, SmoMaterialDraw>();
        foreach (var material in targets.Where(material => !colorFailures.Contains(material.ObjectIndex)))
        {
            try { snapshots.Add(material.ObjectIndex, runtime.CaptureDraw(material.ObjectIndex, snapshotFrame)); }
            catch (InvalidDataException error) { AddWarning(Skipped(material, error.Message), material.ObjectIndex); }
        }

        var images = new Dictionary<string, SmoExportTexture>(StringComparer.Ordinal);
        var outcomes = new Dictionary<(int Material, int Mesh), FrameBake>();
        var remappedStreams = new Dictionary<(Array Data, uint[] Vertices), Array>();
        int nextTexture = scene.Meshes.SelectMany(mesh => new[] { mesh.Texture, mesh.EffectTexture })
            .Select(texture => texture?.ObjectIndex ?? -1).DefaultIfEmpty(-1).Max();
        var result = new List<SmoExportMesh>(scene.Meshes.Count);
        var complete = snapshots.Keys.ToHashSet();
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.LoadedMaterial is not { } material || !snapshots.TryGetValue(material.ObjectIndex, out var draw))
            {
                result.Add(mesh);
                continue;
            }
            var key = (material.ObjectIndex, mesh.ObjectIndex);
            if (!outcomes.TryGetValue(key, out var outcome))
            {
                try
                {
                    var source = sourceMeshes[mesh.ObjectIndex];
                    var (baked, blend, additiveApproximation) = BakeFrame(mesh, source, material, draw,
                        SmoBakedTextures.GetAtlasSize(mesh.TriangleIndices.Length, size));
                    string hash = Convert.ToHexString(SHA256.HashData(baked.Bgra32));
                    if (!images.TryGetValue(hash, out var texture))
                    {
                        int index = checked(++nextTexture);
                        texture = SmoSceneBuilder.BuildExportTexture(index, $"material_frame_{material.ObjectIndex}_{index}",
                            baked.Width, baked.Height, baked.Bgra32);
                        images.Add(hash, texture);
                    }
                    outcome = new(texture, baked with { Bgra32 = [] }, blend, additiveApproximation);
                }
                catch (InvalidDataException error)
                {
                    complete.Remove(material.ObjectIndex);
                    outcome = new(null, null, false, Error: error.Message);
                }
                outcomes.Add(key, outcome);
            }

            if (outcome.Error is { } errorMessage)
            {
                AddWarning(Skipped(material, $"Mesh [{mesh.ObjectIndex}]: {errorMessage}"), material.ObjectIndex, mesh.VariantKey);
                result.Add(mesh);
                continue;
            }
            if (outcome.AdditiveApproximation)
                AddWarning($"MATERIAL_FRAME_ADDITIVE_APPROXIMATION: Material [{material.ObjectIndex}] retains base opacity. Additive highlights are limited by the RGB range of a straight-alpha texture.", material.ObjectIndex, mesh.VariantKey);
            if (draw.Passes.Any(pass => pass.Raster.LightingEnable != 0))
                AddWarning($"MATERIAL_FRAME_LIGHTING_APPROXIMATION: Material [{material.ObjectIndex}] uses the sampled material colors. Scene lighting is supplied by the target application.", material.ObjectIndex, mesh.VariantKey);
            result.Add(SmoBakedTextures.ApplyTexture(mesh, outcome.Texture!, outcome.Image!,
                outcome.Blend, remappedStreams) with { MaterialDraw = draw, EffectTexture = null });
        }
        foreach (int index in complete)
        {
            warnings.Remove(SmoSceneBuilder.LayerProjectionWarning(index));
            warnings.Remove(SmoSceneBuilder.MaterialAnimationWarning(index));
        }
        var messages = warnings.ToHashSet(StringComparer.Ordinal);
        return scene with
        {
            Meshes = result,
            Warnings = warnings.Distinct().ToArray(),
            Diagnostics = diagnostics.Where(issue => messages.Contains(issue.Message)).Distinct().ToArray(),
            SummaryNotes = [.. scene.SummaryNotes, FormattableString.Invariant(
                $"MATERIAL_FRAME_SAMPLED: {elapsed:G9} s, {complete.Count} of {materials.Length} dynamic materials projected into static textures.")]
        };

        void AddWarning(string message, int material, SmoExportMeshKey? mesh = null)
        {
            warnings.Add(message);
            diagnostics.Add(new(message, Mesh: mesh, MaterialObjectIndex: material));
        }
    }

    // At color mode 2 the incoming diffuse RGBA comes from the vertex stream.
    // Material color controllers are still in the graph but do not feed it.
    internal static bool HasMaterialControllers(SmoLoadedMaterial material) =>
        material.ColorControllerId != 0 && (material.RenderStates.Count <= 8 || material.RenderStates[8] != 2) ||
        material.Passes.Any(pass => pass.Layers.Any(layer => layer.Animation is not null || layer.UvControllerId != 0 || layer.UvEnabled));

    internal static (BakedColorTexture Baked, bool Blend, bool AdditiveApproximation) BakeFrame(
        SmoExportMesh mesh, SmoMesh source, SmoLoadedMaterial material, SmoMaterialDraw draw, int size)
    {
        MaterialTexturePass[] passes = BuildPasses(mesh, material, draw, source.HasDiffuseColors);
        bool blend = passes[0].Blend == MaterialPassBlend.Alpha;
        var colors = passes.Any(pass => pass.VertexColor != MaterialVertexColor.None) && source.HasDiffuseColors
            ? source.DiffuseColorsArgb.Select(SmoSceneBuilder.DecodeArgb).ToArray() : [];
        var baked = TextureColorBaker.BakeMaterialFrame(mesh.Positions.Length, colors, mesh.TriangleIndices, passes, size);
        return (baked, blend, blend && passes.Any(pass => pass.Blend == MaterialPassBlend.Additive));
    }

    private static MaterialTexturePass[] BuildPasses(SmoExportMesh mesh, SmoLoadedMaterial material, SmoMaterialDraw draw,
        bool hasVertexColors)
    {
        if (draw.Passes.Count == 0 || draw.Passes.Count != material.Passes.Count ||
            material.RenderStates.Count <= 8 || material.RenderStates[8] > 7)
            throw new InvalidDataException("The sampled draw has an unsupported pass or color mode.");

        var initial = draw.Passes[0].Raster;
        var result = new MaterialTexturePass[draw.Passes.Count];
        for (int i = 0; i < result.Length; i++)
        {
            var pass = draw.Passes[i];
            var raster = pass.Raster;
            if (raster is not { KnownMask: 65535, FillMode: 3, ShadeMode: 2 } || !SmoSceneBuilder.AllSamplesPassAlphaTest(raster) ||
                raster.DepthEnable != initial.DepthEnable || raster.DepthWrite != initial.DepthWrite ||
                raster.DepthFunction != initial.DepthFunction || raster.CullMode != initial.CullMode)
                throw new InvalidDataException("The sampled pass requires a separate depth, culling or alpha-test operation.");
            var blend = raster switch
            {
                { BlendEnable: 0 } or { SourceBlend: 2, DestinationBlend: 1 } => MaterialPassBlend.Opaque,
                { SourceBlend: 5, DestinationBlend: 6 } => MaterialPassBlend.Alpha,
                { SourceBlend: 5, DestinationBlend: 2 } => MaterialPassBlend.Additive,
                _ => throw new InvalidDataException("The sampled blend factors have no texture projection.")
            };
            if (i == 0 ? blend == MaterialPassBlend.Additive : blend == MaterialPassBlend.Opaque ||
                initial is not { DepthEnable: 1, DepthWrite: 1, DepthFunction: 4 })
                throw new InvalidDataException("The sampled passes have no compatible base surface.");

            if (pass.Stages is not [{ KnownMask: 1023 } stage, { KnownMask: 1023, ColorOperation: 1 }, ..])
                throw new InvalidDataException("The sampled pass has unsupported texture stages.");
            DecodedColorTexture? texture = null;
            Vector2[] uv = [];
            if (stage.ColorOperation != 1)
            {
                if (stage is not { ColorOperation: 4, AlphaOperation: 2 or 4,
                        AddressU: 1, AddressV: 1, Coordinates: <= 1, TransformFlags: 0 or 2, Texture.Texture: { } source })
                    throw new InvalidDataException("The sampled pass needs unsupported texture stages, coordinates or addressing.");
                texture = new(source.Width, source.Height, source.Bgra32Pixels, UseAlpha: true);
                uv = stage.Coordinates == 0 ? mesh.TextureCoordinates0 : mesh.TextureCoordinates1;
                if (stage.TransformFlags == 2)
                {
                    if (stage.UVTransform is not Matrix4x4 transform)
                        throw new InvalidDataException("The sampled pass did not supply its UV matrix.");
                    var matrix = new Matrix3x2(transform.M11, transform.M12, transform.M21, transform.M22, transform.M31, transform.M32);
                    uv = uv.Select(value => Vector2.Transform(value, matrix)).ToArray();
                }
            }
            uint mode = material.RenderStates[8];
            Vector4 diffuse = mode switch
            {
                0 => Vector4.One,
                6 => pass.Emissive,
                _ => pass.Diffuse
            };
            var vertexColor = mode switch
            {
                2 => MaterialVertexColor.Replace,
                4 when hasVertexColors => MaterialVertexColor.AddRgb,
                5 => MaterialVertexColor.Multiply,
                _ => MaterialVertexColor.None
            };
            result[i] = new(uv, texture, Vector4.Clamp(diffuse, Vector4.Zero, Vector4.One), vertexColor,
                TextureAlphaOnly: texture is not null && stage.AlphaOperation == 2, blend);
        }
        return result;
    }

    private static string Skipped(SmoLoadedMaterial material, string error) =>
        $"MATERIAL_FRAME_NOT_PROJECTED: Material [{material.ObjectIndex}]: {error}";

    private sealed record FrameBake(SmoExportTexture? Texture, BakedColorTexture? Image, bool Blend,
        bool AdditiveApproximation = false, string? Error = null);
}
