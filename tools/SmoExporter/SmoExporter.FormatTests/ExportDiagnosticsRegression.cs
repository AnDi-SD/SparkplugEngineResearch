using System.Buffers.Binary;
using System.Text.Json;
using SmoExporter.Core;
using SmoViewer.Core;

internal static class ExportDiagnosticsRegression
{
    public static int Run(string alfea, string character, string validSan, string invalidSan, string output)
    {
        int checks = 0;
        var source = SmoSceneBuilder.Build(SmoDocument.Load(alfea));
        Check(source.Diagnostics.Any(issue => issue.Message.Contains("NULL_MATERIAL_RENDER_CONTEXT", StringComparison.Ordinal)),
            "The complete scene retains material warnings on individual placements.");
        var phone = source.MeshPlacements.Single(placement => placement.SceneObjectIndex == 405 && placement.MeshObjectIndex == 408);
        var selected = SmoExportSceneSelection.Create(source, [new(phone.MeshObjectIndex, phone.SceneObjectIndex,
            SmoExportCoordinateSystem.ToExportMatrix(phone.WorldMatrix)) { OccurrenceKey = phone.OccurrenceKey }]);
        Check(selected.MeshPlacements.Single().PlacementKey == phone.PlacementKey, "The phone retains its exact placement.");
        Check(selected.Warnings.Count == 0 && selected.Diagnostics.Count == 0, "The phone has no unrelated warnings.");
        var particle = selected.LevelDiagnostics.Single(issue => issue.Message.StartsWith("RENDER_OCCURRENCE:", StringComparison.Ordinal));
        Check(particle.Occurrence == new SmoRenderOccurrenceKey(409, 0), "The omitted particle system remains a level issue.");
        Check(selected.LevelDiagnostics.All(issue => !issue.Message.StartsWith("NULL_MATERIAL_RENDER_CONTEXT:", StringComparison.Ordinal)),
            "No neighboring material warning is promoted to a level issue.");
        var results = SmoExportFiles.Write(selected, Path.Combine(output, "phone"), SmoExportFormat.Glb | SmoExportFormat.Obj);
        var glb = results.Single(result => result.Format == SmoExportFormat.Glb);
        var obj = results.Single(result => result.Format == SmoExportFormat.Obj);
        Check(glb.Error is null && obj.Error is null, "The phone writes in both formats.");
        Check(glb.Diagnostics.Count == 0 && obj.Diagnostics.Any(issue => issue.Mesh == phone.EffectiveMeshKey &&
            issue.Formats == SmoExportFormat.Obj), "The OBJ color warning belongs only to the phone OBJ.");
        using (var json = ReadGlb(glb.Path))
        {
            var extras = json.RootElement.GetProperty("extras");
            Check(extras.GetProperty("warnings").GetArrayLength() == 0, "GLB has no warnings for the selected phone.");
            Check(extras.GetProperty("levelDiagnostics").EnumerateArray().Any(issue =>
                issue.GetProperty("Message").GetString() == particle.Message), "GLB retains level diagnostics separately.");
        }
        var paired = SmoSceneBuilder.Build(SmoDocument.Load(alfea), new SmoExportOptions(
            SceneMode: SmoExportSceneMode.SeparateMeshes, SelectedMeshObjectIndices: new HashSet<int> { 408, 3894 })
        { MaterialTimeSeconds = .25f });
        var phoneFile = SmoExportSceneSplitter.CreateSingleMeshScene(paired, 408);
        var crystal = SmoExportSceneSplitter.CreateSingleMeshScene(paired, 3894);
        Check(paired.SummaryNotes.Any(note => note.StartsWith("MATERIAL_FRAME_SAMPLED:", StringComparison.Ordinal)) &&
            phoneFile.SummaryNotes.Count == 0 && phoneFile.Warnings.Count == 0,
            "The job summary and crystal warning do not enter the phone file.");
        Check(crystal.Diagnostics.Any(issue => issue.Mesh == crystal.Meshes.Single().VariantKey &&
            issue.Message.StartsWith("MATERIAL_FRAME_ADDITIVE_APPROXIMATION:", StringComparison.Ordinal)),
            "The independent crystal retains its dynamic material warning.");

        var document = SmoDocument.Load(character);
        var rig = SmoSceneBuilder.Build(document, new SmoExportOptions(AnimationPaths: [validSan, invalidSan])
        { AllowPartialAnimations = true });
        var motion = SmoExportFiles.Write(rig, Path.Combine(output, "mixed"), SmoExportFormat.Glb | SmoExportFormat.Pmx,
            pmxMotion: new(document, [validSan, invalidSan]));
        var embedded = motion.Single(result => result.Format == SmoExportFormat.Glb);
        var pmx = motion.Single(result => result.Format == SmoExportFormat.Pmx);
        var good = motion.Single(result => result.ClipPath == validSan);
        var bad = motion.Single(result => result.ClipPath == invalidSan);
        Check(embedded.Error is null && pmx.Error is null && good.Error is null && bad.Error is not null,
            "A broken SAN leaves GLB, PMX and the valid VMD available.");
        Check(embedded.Diagnostics.Any(issue => issue.Clip == invalidSan && issue.Formats == SmoExportFormat.Glb) &&
            pmx.Diagnostics.All(issue => issue.Clip is null), "The skipped embedded clip warning is format-scoped.");
        Check(bad.Diagnostics.Count == 1 && bad.Diagnostics[0].Clip == invalidSan &&
            bad.Diagnostics[0].Formats == SmoExportFormat.Vmd, "The VMD error is attached to the failing clip.");
        Check(good.Diagnostics.All(issue => issue.Clip == validSan), "The successful VMD carries its own clip diagnostics.");
        Console.WriteLine($"PASS: {checks} scoped export diagnostics checks");
        return 0;

        void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
            checks++;
        }
    }

    private static JsonDocument ReadGlb(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        return JsonDocument.Parse(bytes.AsMemory(20, length));
    }
}
