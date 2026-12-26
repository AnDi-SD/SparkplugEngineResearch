using System.Numerics;
using SmoViewer.Core;
using SmoViewer.Sparkplug;

namespace SmoExporter.Core;

internal sealed record SmoGlbMaterialPlayback(int MaterialObjectIndex, SmoExportMesh ProjectedMesh,
    float[] Times, Vector2[] Offsets, bool LightingApproximation, bool AdditiveApproximation);

/// <summary>Projects the game's discrete texture controllers as animated UV offsets over baked frames.</summary>
internal static class SmoMaterialPlaybackProjection
{
    private const int MaxKeys = 512;
    private const int MaxSheetSide = 4096;
    private const long MaxSheetBytesPerExport = 128L * 1024 * 1024;

    public static SmoExportScene Attach(SmoDocument document, SmoExportScene scene,
        IReadOnlyDictionary<int, SmoMesh> sources, int? requestedSize)
    {
        if (requestedSize is < 16 or > 2048) throw new ArgumentOutOfRangeException(nameof(requestedSize));
        var targets = scene.Meshes.Where(mesh => mesh.LoadedMaterial?.Passes
                .Any(pass => pass.Layers.Any(layer => layer.Animation is not null)) == true)
            .GroupBy(mesh => mesh.LoadedMaterial!.ObjectIndex);
        var tracks = new Dictionary<SmoExportMeshKey, SmoGlbMaterialPlayback>();
        var issues = new List<SmoExportDiagnostic>();
        // SMO object indices are nonnegative; reserve the negative range for GLB-only textures.
        int nextTexture = int.MinValue;
        long remainingBytes = MaxSheetBytesPerExport;
        foreach (var target in targets)
        {
            var material = target.First().LoadedMaterial!;
            MaterialFrames frames;
            try { frames = Sample(document, material); }
            catch (InvalidDataException error)
            {
                AddIssue(material, error.Message);
                continue;
            }

            if (frames.Draws.Count < 2) continue;
            foreach (var variants in target.GroupBy(mesh => (mesh.ObjectIndex, Skinned: mesh.SkinObjectIndex.HasValue)))
            {
                var mesh = variants.First();
                try
                {
                    var track = Bake(mesh, sources[mesh.ObjectIndex], material, frames,
                        requestedSize, nextTexture++, ref remainingBytes);
                    foreach (var variant in variants)
                        tracks.Add(variant.VariantKey, track);
                }
                catch (InvalidDataException error)
                {
                    foreach (var variant in variants)
                        AddIssue(material, error.Message, variant.VariantKey);
                }
            }
        }
        if (tracks.Count == 0 && issues.Count == 0) return scene;
        return scene with
        {
            Meshes = scene.Meshes.Select(mesh => tracks.TryGetValue(mesh.VariantKey, out var track)
                ? mesh with { GlbMaterialPlayback = track } : mesh).ToArray(),
            Diagnostics = [.. scene.Diagnostics, .. issues]
        };

        void AddIssue(SmoLoadedMaterial material, string error, SmoExportMeshKey? mesh = null) =>
            issues.Add(new($"GLB_MATERIAL_ANIMATION_SKIPPED: Material [{material.ObjectIndex}]: {error}",
                Mesh: mesh, MaterialObjectIndex: material.ObjectIndex, Formats: SmoExportFormat.Glb));
    }

    public static SmoExportScene ForGlb(SmoExportScene scene)
    {
        var tracks = scene.Meshes.Select(mesh => mesh.GlbMaterialPlayback).OfType<SmoGlbMaterialPlayback>().ToArray();
        var warnings = scene.Warnings.Concat(scene.Diagnostics.Where(issue => issue.Formats == SmoExportFormat.Glb)
            .Select(issue => issue.Message)).ToHashSet(StringComparer.Ordinal);
        if (tracks.Length == 0)
            return scene with { Warnings = warnings.ToArray() };

        var complete = tracks.Select(track => track.MaterialObjectIndex)
            .Except(scene.Meshes.Where(mesh => mesh.GlbMaterialPlayback is null)
                .Select(mesh => mesh.LoadedMaterial?.ObjectIndex).OfType<int>()).ToArray();
        var resolved = complete.SelectMany(index => new[]
            { SmoSceneBuilder.LayerProjectionWarning(index), SmoSceneBuilder.MaterialAnimationWarning(index) })
            .ToHashSet(StringComparer.Ordinal);
        var diagnostics = scene.Diagnostics.Where(issue => !resolved.Contains(issue.Message)).ToList();
        warnings.ExceptWith(resolved);
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.GlbMaterialPlayback is not { } track) continue;
            if (track.LightingApproximation)
                Warn($"MATERIAL_FRAME_LIGHTING_APPROXIMATION: Material [{track.MaterialObjectIndex}] uses baked material colors with lighting supplied by the target application.");
            if (track.AdditiveApproximation)
                Warn($"MATERIAL_FRAME_ADDITIVE_APPROXIMATION: Material [{track.MaterialObjectIndex}] approximates additive highlights over a transparent base.");

            void Warn(string message)
            {
                warnings.Add(message);
                diagnostics.Add(new(message, Mesh: mesh.VariantKey, MaterialObjectIndex: track.MaterialObjectIndex));
            }
        }
        return scene with
        {
            Meshes = scene.Meshes.Select(ProjectMesh).ToArray(),
            Warnings = warnings.ToArray(),
            Diagnostics = diagnostics.ToArray(),
            SummaryNotes = [.. scene.SummaryNotes,
                $"GLB_MATERIAL_ANIMATION: {tracks.Select(track => track.MaterialObjectIndex).Distinct().Count()} animated materials. Playback requires KHR_animation_pointer and KHR_texture_transform."]
        };
    }

    private static SmoExportMesh ProjectMesh(SmoExportMesh mesh) =>
        mesh.GlbMaterialPlayback is { } track ? track.ProjectedMesh with
        {
            RenderableObjectIndex = mesh.RenderableObjectIndex,
            Name = mesh.Name,
            ParentNodeObjectIndex = mesh.ParentNodeObjectIndex,
            SkinObjectIndex = mesh.SkinObjectIndex,
            BindLocalMatrix = mesh.BindLocalMatrix,
            BindWorldMatrix = mesh.BindWorldMatrix,
            GlbMaterialPlayback = track
        } : mesh;

    private static MaterialFrames Sample(SmoDocument document, SmoLoadedMaterial material)
    {
        var layers = material.Passes.SelectMany(pass => pass.Layers).ToArray();
        if (layers.Any(layer => layer.UvControllerId != 0) ||
            material.ColorControllerId != 0 && (material.RenderStates.Count <= 8 || material.RenderStates[8] != 2))
            throw new InvalidDataException("Texture switches combined with animated UVs or color require a different projection.");

        using var native = new SparkplugSceneRuntime(document, new Dictionary<int, SmoSkin>());
        var runtime = native.Materials;
        var active = layers.Select(layer => layer.Animation).OfType<SmoLoadedTextureAnimation>()
            .DistinctBy(animation => animation.ObjectIndex)
            .Select(animation => (Animation: animation, Clock: runtime.ReadClock(animation.ObjectIndex)))
            .Where(item => item.Clock.Enabled).ToArray();
        if (active.Any(item => item.Clock is not { Playback: 0f, Accumulated: 0f, Applied: 0f }))
            throw new InvalidDataException("A texture controller starts at a nonzero playback phase.");
        var enabled = active.Select(item => item.Animation).ToArray();
        if (enabled.Length == 0) return new([], [], []);
        float duration = enabled[0].Duration;
        if (!float.IsFinite(duration) || duration <= 0f || enabled.Any(animation => animation.Duration != duration ||
            animation.Keys.Count == 0 || animation.Keys.Count > MaxKeys ||
            animation.Keys.Any(key => !float.IsFinite(key.Time) || key.Time < 0f || key.Time > duration)))
            throw new InvalidDataException("The enabled texture tracks need a single finite cycle with bounded key times.");
        float[] times = enabled.SelectMany(animation => animation.Keys).Select(key => key.Time)
            .Append(0f).Append(duration).Distinct().Order().ToArray();
        if (times.Length > MaxKeys)
            throw new InvalidDataException("The texture cycle has too many distinct key times.");

        int[] controllers = enabled.Select(animation => animation.ObjectIndex).ToArray();
        uint frame = 2;
        float previous = 0f;
        var unique = new Dictionary<string, int>(StringComparer.Ordinal);
        var draws = new List<SmoMaterialDraw>();
        var keys = new List<int>();
        var keyTimes = new List<float>();
        for (int i = 0; i < times.Length; i++)
        {
            float time = times[i];
            // Source key times are the ends of frame intervals. Sample inside an interval
            // to avoid rounding to its opposite side when advancing the native clocks.
            float sample = i + 1 < times.Length ? time + (times[i + 1] - time) / 2f : time;
            if (sample > previous)
                runtime.ApplyControllers(controllers, sample - previous);
            var draw = runtime.CaptureDraw(material.ObjectIndex, frame++);
            previous = sample;
            string signature = string.Join(',', draw.Passes.SelectMany(pass => pass.Stages)
                .Select(stage => stage.Texture?.ObjectIndex ?? -1));
            if (!unique.TryGetValue(signature, out int tile))
            {
                tile = draws.Count;
                unique.Add(signature, tile);
                draws.Add(draw);
            }
            if (keys.Count == 0 || keys[^1] != tile || i == times.Length - 1)
            {
                keys.Add(tile);
                keyTimes.Add(time);
            }
        }
        return new(draws, keyTimes.ToArray(), keys.ToArray());
    }

    private static SmoGlbMaterialPlayback Bake(SmoExportMesh mesh, SmoMesh source, SmoLoadedMaterial material,
        MaterialFrames frames, int? requestedSize, int textureIndex, ref long remainingBytes)
    {
        int columns = (int)Math.Ceiling(Math.Sqrt(frames.Draws.Count));
        int rows = (frames.Draws.Count + columns - 1) / columns;
        int size = SmoBakedTextures.GetAtlasSize(mesh.TriangleIndices.Length, requestedSize);
        if (!requestedSize.HasValue)
            size = Math.Min(size, MaxSheetSide / Math.Max(columns, rows));
        int width = columns * size;
        int height = rows * size;
        long sheetBytes = (long)width * height * 4;
        if (width > MaxSheetSide || height > MaxSheetSide || sheetBytes > remainingBytes)
            throw new InvalidDataException("The animated texture atlas exceeds the export size budget.");

        byte[] pixels = new byte[(int)sheetBytes];
        BakedColorTexture? geometry = null;
        bool blend = false;
        bool additive = false;
        for (int index = 0; index < frames.Draws.Count; index++)
        {
            var (baked, frameBlend, approximation) =
                SmoMaterialFrameProjection.BakeFrame(mesh, source, material, frames.Draws[index], size);
            geometry ??= baked with { Bgra32 = [] };
            blend |= frameBlend;
            additive |= approximation;
            int start = index / columns * size * width + index % columns * size;
            for (int row = 0; row < size; row++)
                baked.Bgra32.AsSpan(row * size * 4, size * 4)
                    .CopyTo(pixels.AsSpan((start + row * width) * 4, size * 4));
        }
        string name = $"material_{material.ObjectIndex}_mesh_{mesh.ObjectIndex}_frames";
        byte[] png = blend ? PngEncoder.EncodeBgra32(width, height, pixels) :
            PngEncoder.EncodeBgr24(width, height, pixels);
        var atlas = new SmoExportTexture(textureIndex, name, width, height, png);
        Vector2 grid = new(columns, rows);
        var bakedGeometry = geometry! with
        {
            TextureCoordinates = geometry!.TextureCoordinates.Select(uv => uv / grid).ToArray()
        };
        var projected = SmoBakedTextures.ApplyTexture(mesh, atlas, bakedGeometry, blend, new()) with { EffectTexture = null };
        var offsets = frames.Tiles.Select(index => new Vector2(index % columns, index / columns) / grid).ToArray();
        remainingBytes -= sheetBytes;
        return new(material.ObjectIndex, projected, frames.Times, offsets,
            frames.Draws.Any(draw => draw.Passes.Any(pass => pass.Raster.LightingEnable != 0)), additive);
    }

    private sealed record MaterialFrames(IReadOnlyList<SmoMaterialDraw> Draws, float[] Times, int[] Tiles);
}
