using SmoViewer.Core;

namespace SmoExporter.Core;

public sealed record SmoExportDiagnostic(string Message, SmoExportMeshKey? Mesh = null,
    SmoRenderOccurrenceKey? Occurrence = null, int? MaterialObjectIndex = null,
    string? Clip = null, SmoExportFormat? Formats = null)
{
    internal string? DescribeTarget()
    {
        var parts = new List<string>(3);
        if (Mesh is { } mesh)
            parts.Add(mesh.RenderableObjectIndex is int model
                ? $"Mesh [{mesh.MeshObjectIndex}] / Model [{model}]" : $"Mesh [{mesh.MeshObjectIndex}]");
        if (Occurrence is { } occurrence)
            parts.Add($"container [{occurrence.ContainerObjectIndex}] slot {occurrence.MemberSlot}");
        if (Clip is not null)
            parts.Add(Path.GetFileName(Clip));
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }
}

internal static class SmoExportDiagnostics
{
    internal static SmoExportScene Restrict(SmoExportScene scene, IReadOnlyList<SmoExportMeshPlacement> sourcePlacements,
        bool includeAnimations)
    {
        var meshes = sourcePlacements.Select(placement => placement.EffectiveMeshKey).ToHashSet();
        var occurrences = sourcePlacements.Select(placement => placement.OccurrenceKey).OfType<SmoRenderOccurrenceKey>().ToHashSet();
        var materials = sourcePlacements.Select(placement => placement.MaterialObjectIndex).OfType<int>().ToHashSet();
        return Keep(scene, issue =>
            (issue.Mesh is null || meshes.Contains(issue.Mesh.Value)) &&
            (issue.Occurrence is null || occurrences.Contains(issue.Occurrence.Value)) &&
            (issue.MaterialObjectIndex is null || materials.Contains(issue.MaterialObjectIndex.Value)) &&
            (includeAnimations || issue.Clip is null));
    }

    internal static SmoExportScene ForFormat(SmoExportScene scene, SmoExportFormat format) =>
        Keep(scene, issue => issue.Formats is null || (issue.Formats.Value & format) != 0);

    private static SmoExportScene Keep(SmoExportScene scene, Func<SmoExportDiagnostic, bool> include)
    {
        var kept = scene.Diagnostics.Where(include).ToArray();
        var scopedMessages = scene.Diagnostics.Select(issue => issue.Message).ToHashSet(StringComparer.Ordinal);
        var keptMessages = kept.Select(issue => issue.Message).ToHashSet(StringComparer.Ordinal);
        return scene with
        {
            Diagnostics = kept,
            Warnings = scene.Warnings.Where(message => !scopedMessages.Contains(message) || keptMessages.Contains(message)).ToArray()
        };
    }
}
