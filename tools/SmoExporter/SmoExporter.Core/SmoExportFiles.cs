using System.Security.Cryptography;
using SmoViewer.Core;

namespace SmoExporter.Core;

[Flags]
public enum SmoExportFormat
{
    Glb = 1,
    Fbx = 2,
    Obj = 4,
    Pmx = 8,
    Vmd = 16, // Companion result produced for PMX, outside the format selection.
    All = Glb | Fbx | Obj | Pmx
}

public sealed record SmoPmxMotionRequest(SmoDocument Source, IReadOnlyList<string> ClipPaths);

public sealed record SmoExportFileResult(string Path, SmoExportFormat Format, string? Error)
{
    public IReadOnlyList<string> Notes { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public IReadOnlyList<SmoExportDiagnostic> Diagnostics { get; init; } = [];
    public string? ClipPath { get; init; }

    public IEnumerable<string> DescribeWarnings(bool includeNotes = false)
    {
        var scopes = Diagnostics.ToLookup(issue => issue.Message, StringComparer.Ordinal);
        foreach (string message in (includeNotes ? Warnings.Concat(Notes) : Warnings).Distinct(StringComparer.Ordinal))
        {
            string[] targets = scopes[message].Select(issue => issue.DescribeTarget()).OfType<string>()
                .Distinct(StringComparer.Ordinal).ToArray();
            yield return targets.Length == 0 ? message : $"{message} ({string.Join("; ", targets)})";
        }
    }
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
        int? pmxTextureBakeSize = null,
        SmoPmxMotionRequest? pmxMotion = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (formats == 0 || (formats & ~SmoExportFormat.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(formats));
        if (pmxMotion is { ClipPaths.Count: > 0 } &&
            ((formats & SmoExportFormat.Pmx) == 0 || !scene.SourceSha256.Equals(
                Convert.ToHexString(SHA256.HashData(pmxMotion.Source.Data.Span)), StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("VMD export requires the original SMO document for the PMX scene.", nameof(pmxMotion));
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
                   select (Scene: SmoExportDiagnostics.ForFormat(unit.Scene, format), Format: format, Path: Path.Combine(directory,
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
            SmoExportScene writtenScene = job.Scene;
            PmxModel? pmxModel = null;
            if (error is null)
            {
                starting?.Invoke(job.Path);
                error = GetFileError(() =>
                {
                    switch (job.Format)
                    {
                        case SmoExportFormat.Glb: writtenScene = GlbExporter.ExportWithDiagnostics(job.Scene, job.Path); break;
                        case SmoExportFormat.Fbx: FbxExporter.Export(job.Scene, job.Path, fbxBridgePath); break;
                        case SmoExportFormat.Obj: ObjExporter.Export(job.Scene, job.Path); break;
                        case SmoExportFormat.Pmx:
                            (writtenScene, pmxNotes) = PmxExporter.Export(job.Scene, job.Path, pmxTextureBakeSize, out pmxModel);
                            break;
                    }
                });
            }
            IReadOnlyList<string> notes = error is not null ? [] :
                job.Format == SmoExportFormat.Pmx ? pmxNotes : GetFormatNotes(writtenScene, job.Format);
            var diagnostics = writtenScene.Diagnostics.Select(issue => issue with { Formats = job.Format }).ToList();
            foreach (string note in notes)
                diagnostics.AddRange(DescribeNote(writtenScene, job.Format, note));
            if (error is not null)
                diagnostics.Add(new(error,
                    Mesh: writtenScene.Meshes is [var mesh] ? mesh.VariantKey : null, Formats: job.Format));
            results.Add(new(job.Path, job.Format, error)
            {
                Notes = notes,
                Warnings = writtenScene.Warnings,
                Diagnostics = diagnostics
            });
            if (error is null && pmxModel is not null && pmxMotion is { ClipPaths.Count: > 0 })
            {
                var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string modelStem = Path.GetFileNameWithoutExtension(job.Path);
                foreach (string clip in pmxMotion.ClipPaths.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string clipStem = $"{modelStem}_{SafeFileName(Path.GetFileNameWithoutExtension(clip), "clip")}";
                    string fileName = clipStem + ".vmd";
                    for (int suffix = 2; !reserved.Add(fileName); suffix++)
                        fileName = $"{clipStem}_{suffix}.vmd";
                    string motionPath = Path.Combine(directory, fileName);
                    starting?.Invoke(motionPath);
                    IReadOnlyList<string> motionNotes = [];
                    string? motionError = GetFileError(() => motionNotes =
                        PmxMotionExporter.Export(pmxMotion.Source, job.Scene, pmxModel, clip, motionPath));
                    results.Add(new(motionPath, SmoExportFormat.Vmd, motionError)
                    {
                        ClipPath = clip,
                        Notes = motionNotes,
                        Diagnostics = (motionError is null ? motionNotes : [motionError])
                            .Select(message => new SmoExportDiagnostic(message, Clip: clip, Formats: SmoExportFormat.Vmd)).ToArray()
                    });
                }
            }
        }
        return results;
    }

    public static IReadOnlyList<string> GetFormatNotes(SmoExportScene scene, SmoExportFormat format) => format switch
    {
        SmoExportFormat.Glb => scene.SummaryNotes.Where(note => note.StartsWith("GLB_MATERIAL_ANIMATION:", StringComparison.Ordinal)).ToArray(),
        SmoExportFormat.Fbx => FbxExporter.GetConversionNotes(scene),
        SmoExportFormat.Obj when scene.Meshes.Any(mesh => mesh.Colors.Length != 0) =>
            ["OBJ_VERTEX_COLORS_OMITTED: Remaining vertex RGB was omitted. Bake the colors or export to GLB or FBX."],
        _ => []
    };

    private static IEnumerable<SmoExportDiagnostic> DescribeNote(SmoExportScene scene, SmoExportFormat format, string note)
    {
        var sourceMeshes = format switch
        {
            SmoExportFormat.Obj => scene.Meshes.Where(mesh => mesh.Colors.Length != 0),
            SmoExportFormat.Fbx => scene.Meshes.Where(mesh => FbxExporter.RequiresTextureAlphaBake(scene, mesh)),
            SmoExportFormat.Pmx when note.StartsWith("PMX_VERTEX_COLORS_OMITTED:", StringComparison.Ordinal) =>
                scene.Meshes.Where(mesh => mesh.Colors.Length != 0),
            SmoExportFormat.Pmx when note.StartsWith("PMX_EFFECT_TEXTURE_OMITTED:", StringComparison.Ordinal) =>
                scene.Meshes.Where(mesh => mesh.EffectTexture is not null),
            _ => Enumerable.Empty<SmoExportMesh>()
        };
        var issues = sourceMeshes.Select(mesh => new SmoExportDiagnostic(note, Mesh: mesh.VariantKey, Formats: format)).ToArray();
        return issues.Length > 0 ? issues : [new(note, Formats: format)];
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

    private static string SafeFileName(string value, string fallback = "mesh")
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string result = new(value.Select(character =>
            invalid.Contains(character) || char.IsControl(character) ? '_' : character).ToArray());
        result = result.Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(result) ? fallback : result;
    }
}
