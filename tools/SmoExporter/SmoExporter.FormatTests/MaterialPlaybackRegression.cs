using System.Buffers.Binary;
using System.Text.Json;
using SmoExporter.Core;
using SmoViewer.Core;

internal static class MaterialPlaybackRegression
{
    public static int Run(string source, string output)
    {
        var document = SmoDocument.Load(source);
        var scene = SmoSceneBuilder.Build(document, new SmoExportOptions { AnimateGlbMaterials = true });
        var files = SmoExportFiles.Write(scene, output, SmoExportFormat.Glb | SmoExportFormat.Obj);
        var glb = files.Single(file => file.Format == SmoExportFormat.Glb);
        Check(glb.Error is null && glb.Notes.Any(note => note.StartsWith("GLB_MATERIAL_ANIMATION:", StringComparison.Ordinal)),
            "BloomX writes GLB material animation diagnostics");
        Check(glb.Warnings.All(message => !message.StartsWith("MATERIAL_ANIMATION_NOT_EXPORTED:", StringComparison.Ordinal)),
            "The GLB no longer reports the exported animation as missing");
        var obj = files.Single(file => file.Format == SmoExportFormat.Obj);
        Check(obj.Error is null &&
            obj.Warnings.Any(message => message.StartsWith("MATERIAL_ANIMATION_NOT_EXPORTED:", StringComparison.Ordinal)),
            "The same scene retains the static OBJ diagnostic");
        using var json = ReadGlb(glb.Path);
        var asset = json.RootElement;
        string?[] used = asset.GetProperty("extensionsUsed").EnumerateArray().Select(value => value.GetString()).ToArray();
        Check(used.SequenceEqual(["KHR_animation_pointer", "KHR_texture_transform"]), "GLB declares both playback extensions");
        var clip = asset.GetProperty("animations").EnumerateArray().Single();
        var channels = clip.GetProperty("channels").EnumerateArray().ToArray();
        Check(channels.Length == 2, "Both BloomX sparkle materials have animated offsets");
        foreach (var channel in channels)
        {
            var target = channel.GetProperty("target");
            var pointer = target.GetProperty("extensions").GetProperty("KHR_animation_pointer")
                .GetProperty("pointer").GetString()!.Split('/');
            var transform = asset.GetProperty("materials")[int.Parse(pointer[2])]
                .GetProperty("pbrMetallicRoughness").GetProperty("baseColorTexture")
                .GetProperty("extensions").GetProperty("KHR_texture_transform");
            Check(transform.GetProperty("offset").GetArrayLength() == 2, "Animation targets a declared UV offset");
            var sampler = clip.GetProperty("samplers")[channel.GetProperty("sampler").GetInt32()];
            Check(sampler.GetProperty("interpolation").GetString() == "STEP", "Texture switches use discrete sampling");
            var time = asset.GetProperty("accessors")[sampler.GetProperty("input").GetInt32()];
            Check(time.GetProperty("min")[0].GetSingle() == 0 &&
                Math.Abs(time.GetProperty("max")[0].GetSingle() - 1.2666668f) < 1e-6f,
                "Material clip retains the original controller duration");
        }

        var snapshot = SmoSceneBuilder.Build(document, new SmoExportOptions
            { AnimateGlbMaterials = true, MaterialTimeSeconds = 0.25f });
        string snapshotPath = Path.Combine(output, "snapshot.glb");
        GlbExporter.Export(snapshot, snapshotPath);
        using var snapshotJson = ReadGlb(snapshotPath);
        Check(!snapshotJson.RootElement.TryGetProperty("animations", out _),
            "Explicit material time overrides playback");
        Console.WriteLine("PASS: BloomX material playback and static export compatibility");
        return 0;
    }

    private static JsonDocument ReadGlb(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return JsonDocument.Parse(bytes.AsMemory(20, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12))));
    }

    private static void Check(bool ok, string description)
    {
        if (!ok) throw new InvalidOperationException(description);
    }
}
