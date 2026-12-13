using System.Security.Cryptography;

namespace SmoExporter.Core;

public static class PmxExporter
{
    public static (IReadOnlyList<string> Warnings, IReadOnlyList<string> Notes) Export(
        SmoExportScene scene, string path, int? textureBakeSize = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ValidateCompatibility(scene);

        // PMX has no vertex-color stream. Prepare just this output's scene so
        // GLB and FBX can retain their original streams in a combined export.
        var prepared = (scene.Resources & SmoExportResourceTypes.Textures) != 0 &&
            scene.Meshes.Any(mesh => mesh.Colors.Length > 0)
            ? SmoBakedTextures.Apply(scene, textureBakeSize) : scene;
        var model = new PmxModel(prepared);
        var notes = model.Notes.ToList();
        if (scene.Animations.Count > 0)
            notes.Add("PMX_MODEL_ONLY: SAN clips belong to the selected GLB/FBX outputs.");
        if (scene.MeshPlacements.Any(placement => placement.IsSharedInstance))
            notes.Add("PMX_EXPANDED_PLACEMENTS: Shared geometry is expanded into a single PMX model.");

        string fullPath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(fullPath)!;
        string textureFolder = Path.GetFileNameWithoutExtension(fullPath) + "_textures";
        Directory.CreateDirectory(directory);
        if (model.Textures.Count > 0)
        {
            string textureDirectory = Path.Combine(directory, textureFolder);
            Directory.CreateDirectory(textureDirectory);
            foreach (var texture in model.Textures)
                WriteTexture(Path.Combine(textureDirectory, texture.FileName), texture);
        }

        WriteAtomically(fullPath, stream => PmxBinaryWriter.Write(stream, model, textureFolder), overwrite: true);
        return (prepared.Warnings, notes);
    }

    internal static void ValidateCompatibility(SmoExportScene scene)
    {
        if ((scene.Resources & SmoExportResourceTypes.Meshes) == 0 || scene.MeshPlacements.Count == 0)
            throw new InvalidDataException("PMX requires at least one mesh placement.");
    }

    private static void WriteTexture(string path, PmxTexture texture)
    {
        if (!File.Exists(path))
        {
            try
            {
                WriteAtomically(path, stream => stream.Write(texture.Bytes), overwrite: false);
                return;
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another export may have published this same content address.
            }
        }
        using var existing = File.OpenRead(path);
        if (!Convert.ToHexString(SHA256.HashData(existing)).Equals(
                Path.GetFileNameWithoutExtension(texture.FileName), StringComparison.OrdinalIgnoreCase))
            throw new IOException($"A different file already occupies the PMX texture path '{path}'.");
    }

    private static void WriteAtomically(string path, Action<Stream> write, bool overwrite)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".smo-pmx-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(stream);
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
