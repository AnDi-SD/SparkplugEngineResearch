namespace SmoExporter.Core;

[Flags]
public enum SmoExportFormat
{
    Glb = 1,
    Fbx = 2,
    Obj = 4,
    Pmx = 8,
    All = Glb | Fbx | Obj | Pmx
}

public sealed record SmoExportFileResult(string Path, SmoExportFormat Format, string? Error)
{
    public IReadOnlyList<string> Notes { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

/// <summary>Plans and runs the same output operation for the GUI and CLI.</summary>
public static class SmoExportFiles
{
    public static IReadOnlyList<SmoExportFileResult> Write(
        SmoExportScene scene,
        string outputDirectory,
        SmoExportFormat formats,
        string? fbxBridgePath = null,
        Action<string>? starting = null,
        int? pmxTextureBakeSize = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (formats == 0 || (formats & ~SmoExportFormat.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(formats));
        string stem = Path.GetFileNameWithoutExtension(scene.SourcePath);
        string directory = Path.GetFullPath(outputDirectory);
        (SmoExportScene Scene, string Stem)[] units = scene.SceneMode == SmoExportSceneMode.SeparateMeshes
            ? scene.Meshes.Select(mesh => (SmoExportSceneSplitter.CreateSingleMeshScene(scene, mesh.VariantKey),
                $"{stem}_{SafeFileName(mesh.Name)}_{mesh.ObjectIndex}_model_{mesh.RenderableObjectIndex}")).ToArray()
            : [(scene, stem)];
        if (units.Length == 0)
            throw new InvalidDataException("The selection contains no exportable meshes.");

        var jobs = from unit in units
                   from format in new[] { SmoExportFormat.Glb, SmoExportFormat.Fbx, SmoExportFormat.Obj, SmoExportFormat.Pmx }
                   where (formats & format) != 0
                   select (unit.Scene, Format: format, Path: Path.Combine(directory,
                       unit.Stem + "." + format.ToString().ToLowerInvariant()));
        var checkedJobs = jobs.Select(job => (Job: job, Error: GetFileError(() =>
        {
            if (job.Format == SmoExportFormat.Obj)
                ObjExporter.ValidateCompatibility(job.Scene);
            if (job.Format == SmoExportFormat.Fbx)
                FbxExporter.ValidateCompatibility(job.Scene, fbxBridgePath);
            if (job.Format == SmoExportFormat.Pmx)
                PmxExporter.ValidateCompatibility(job.Scene);
        }))).ToArray();

        var results = new List<SmoExportFileResult>(checkedJobs.Length);
        foreach (var (job, validationError) in checkedJobs)
        {
            string? error = validationError;
            IReadOnlyList<string> pmxNotes = [];
            IReadOnlyList<string> warnings = job.Scene.Warnings;
            if (error is null)
            {
                starting?.Invoke(job.Path);
                error = GetFileError(() =>
                {
                    switch (job.Format)
                    {
                        case SmoExportFormat.Glb: GlbExporter.Export(job.Scene, job.Path); break;
                        case SmoExportFormat.Fbx: FbxExporter.Export(job.Scene, job.Path, fbxBridgePath); break;
                        case SmoExportFormat.Obj: ObjExporter.Export(job.Scene, job.Path); break;
                        case SmoExportFormat.Pmx:
                            (warnings, pmxNotes) = PmxExporter.Export(job.Scene, job.Path, pmxTextureBakeSize);
                            break;
                    }
                });
            }
            IReadOnlyList<string> notes = error is not null ? [] : job.Format switch
            {
                SmoExportFormat.Fbx => FbxExporter.GetConversionNotes(job.Scene),
                SmoExportFormat.Pmx => pmxNotes,
                SmoExportFormat.Obj when job.Scene.Meshes.Any(mesh => mesh.Colors.Length != 0) =>
                    ["OBJ_VERTEX_COLORS_OMITTED: Remaining vertex RGB was omitted. Bake the colors or export to GLB or FBX."],
                _ => []
            };
            results.Add(new(job.Path, job.Format, error) { Notes = notes, Warnings = warnings });
        }
        return results;
    }

    private static string? GetFileError(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or InvalidDataException)
        {
            return exception.Message;
        }
    }

    private static string SafeFileName(string value)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string result = new(value.Select(character =>
            invalid.Contains(character) || char.IsControl(character) ? '_' : character).ToArray());
        result = result.Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(result) ? "mesh" : result;
    }
}
