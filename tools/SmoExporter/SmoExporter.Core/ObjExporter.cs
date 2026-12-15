using System.Globalization;
using System.Numerics;
using System.Text;

namespace SmoExporter.Core;

public static class ObjExporter
{
    public static void Export(SmoExportScene scene, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ValidateCompatibility(scene);

        bool includeMaterials = Includes(scene, SmoExportResourceTypes.Materials);
        bool includeTextures = includeMaterials &&
            Includes(scene, SmoExportResourceTypes.Textures);
        string fullPath = Path.GetFullPath(outputPath);
        string directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        string stem = Path.GetFileNameWithoutExtension(fullPath);
        string materialFile = stem + ".mtl";
        var obj = new StringBuilder();
        var mtl = new StringBuilder();
        obj.AppendLine("# Sparkplug SmoExporter OBJ compatibility export");
        obj.AppendLine($"# source-sha256 {scene.SourceSha256}");
        int sharedInstanceCount = scene.MeshPlacements.Count(
            placement => placement.IsSharedInstance);
        if (sharedInstanceCount > 0)
        {
            obj.AppendLine(
                $"# WARNING: OBJ has no mesh instancing; {sharedInstanceCount} " +
                "shared SMO placements are expanded into transformed vertices.");
        }
        if (includeMaterials)
            obj.AppendLine($"mtllib {materialFile}");
        var writtenTextures = new Dictionary<int, string>();
        var writtenOpacityMasks = new Dictionary<int, string>();
        var materialNames = new Dictionary<(Vector3 Color, float Opacity, int? Texture, bool Mask), string>();
        Dictionary<SmoExportMeshKey, SmoExportMesh> meshesByObjectIndex = scene.Meshes
            .ToDictionary(mesh => mesh.VariantKey);
        int vertexBase = 1;
        int uvBase = 1;
        int normalBase = 1;

        foreach (SmoExportMeshPlacement placement in scene.MeshPlacements)
        {
            if (!meshesByObjectIndex.TryGetValue(
                    placement.EffectiveMeshKey, out SmoExportMesh? mesh))
            {
                throw new InvalidDataException(
                    $"OBJ placement [{placement.SceneObjectIndex}] {placement.Name} " +
                    $"references unavailable mesh [{placement.MeshObjectIndex}].");
            }
            string name = SafeName(
                placement.Name,
                $"placement_{placement.SceneObjectIndex}");
            obj.AppendLine($"o {name}");
            obj.AppendLine($"g {name}");
            if (includeMaterials)
                obj.AppendLine($"usemtl {GetMaterialName(mesh)}");
            bool hasUv = mesh.TextureCoordinates0.Length == mesh.Positions.Length;
            bool hasNormals = mesh.Normals.Length == mesh.Positions.Length;
            foreach (Vector3 source in mesh.Positions)
            {
                Vector3 value = Vector3.Transform(source, placement.WorldMatrix);
                obj.AppendLine(FormattableString.Invariant($"v {value.X:R} {value.Y:R} {value.Z:R}"));
            }
            if (hasUv)
            {
                foreach (Vector2 value in mesh.TextureCoordinates0)
                    obj.AppendLine(FormattableString.Invariant(
                        $"vt {value.X:R} {1f - value.Y:R}"));
            }
            Matrix4x4 normalMatrix = placement.WorldMatrix;
            if (Matrix4x4.Invert(placement.WorldMatrix, out Matrix4x4 inverseWorld))
                normalMatrix = Matrix4x4.Transpose(inverseWorld);
            if (hasNormals)
            {
                foreach (Vector3 source in mesh.Normals)
                {
                    Vector3 value = Vector3.TransformNormal(source, normalMatrix);
                    if (value.LengthSquared() > 0.000001f)
                        value = Vector3.Normalize(value);
                    obj.AppendLine(FormattableString.Invariant(
                        $"vn {value.X:R} {value.Y:R} {value.Z:R}"));
                }
            }

            bool reversesWinding = placement.WorldMatrix.GetDeterminant() < 0;
            for (int index = 0; index < mesh.TriangleIndices.Length; index += 3)
            {
                string[] corners = new string[3];
                for (int corner = 0; corner < 3; corner++)
                {
                    int sourceCorner = reversesWinding && corner > 0 ? 3 - corner : corner;
                    int local = checked((int)mesh.TriangleIndices[index + sourceCorner]);
                    int position = vertexBase + local;
                    corners[corner] = hasUv && hasNormals
                        ? $"{position}/{uvBase + local}/{normalBase + local}"
                        : hasUv ? $"{position}/{uvBase + local}"
                        : hasNormals ? $"{position}//{normalBase + local}"
                        : position.ToString(CultureInfo.InvariantCulture);
                }
                obj.AppendLine($"f {corners[0]} {corners[1]} {corners[2]}");
            }

            vertexBase += mesh.Positions.Length;
            if (hasUv) uvBase += mesh.TextureCoordinates0.Length;
            if (hasNormals) normalBase += mesh.Normals.Length;
        }

        string GetMaterialName(SmoExportMesh mesh)
        {
            Vector3 color = new(mesh.MaterialColor.X, mesh.MaterialColor.Y, mesh.MaterialColor.Z);
            float opacity = mesh.UsesAlphaBlend ? mesh.MaterialColor.W * GetUniformVertexAlpha(mesh) : 1f;
            SmoExportTexture? texture = includeTextures ? mesh.Texture : null;
            byte[]? opacityMask = mesh.UsesAlphaBlend ? texture?.OpacityMaskPngBytes : null;
            var key = (color, opacity, texture?.ObjectIndex, opacityMask is not null);
            if (materialNames.TryGetValue(key, out string? existingName))
                return existingName;

            string material = $"material_{mesh.ObjectIndex}" + (mesh.RenderableObjectIndex is int model ? $"_model_{model}" : string.Empty);
            materialNames.Add(key, material);
            mtl.AppendLine($"newmtl {material}");
            mtl.AppendLine(FormattableString.Invariant($"Kd {color.X:R} {color.Y:R} {color.Z:R}"));
            mtl.AppendLine(FormattableString.Invariant($"d {opacity:R}"));
            mtl.AppendLine("illum 2");
            if (texture is not null)
            {
                if (!writtenTextures.TryGetValue(texture.ObjectIndex, out string? fileName))
                {
                    fileName = $"{stem}_texture_{texture.ObjectIndex}.png";
                    File.WriteAllBytes(Path.Combine(directory, fileName), texture.OpaqueRgbPngBytes ?? texture.PngBytes);
                    writtenTextures.Add(texture.ObjectIndex, fileName);
                }
                mtl.AppendLine($"map_Kd {fileName}");
                if (opacityMask is not null)
                {
                    if (!writtenOpacityMasks.TryGetValue(texture.ObjectIndex, out string? opacityFileName))
                    {
                        opacityFileName = $"{stem}_texture_{texture.ObjectIndex}_opacity.png";
                        File.WriteAllBytes(Path.Combine(directory, opacityFileName), opacityMask);
                        writtenOpacityMasks.Add(texture.ObjectIndex, opacityFileName);
                    }
                    mtl.AppendLine($"map_d {opacityFileName}");
                }
            }
            mtl.AppendLine();
            return material;
        }

        File.WriteAllText(fullPath, obj.ToString(), new UTF8Encoding(false));
        if (includeMaterials)
            File.WriteAllText(
                Path.Combine(directory, materialFile), mtl.ToString(), new UTF8Encoding(false));
    }

    internal static void ValidateCompatibility(SmoExportScene scene)
    {
        if (!Includes(scene, SmoExportResourceTypes.Meshes) || scene.Meshes.Count == 0)
            throw new InvalidOperationException("OBJ export requires at least one selected mesh.");
        if (!Includes(scene, SmoExportResourceTypes.Materials))
            return;
        foreach (SmoExportMesh mesh in scene.Meshes)
        {
            ValidateAlpha(mesh.MaterialColor.W, "material factor", mesh);
            if (mesh.UsesAlphaBlend)
                _ = GetUniformVertexAlpha(mesh);
        }
    }

    private static string SafeName(string value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        var result = new string(value.Select(character =>
            char.IsWhiteSpace(character) || character is '#' or '/' or '\\' ? '_' : character).ToArray());
        return string.IsNullOrWhiteSpace(result) ? fallback : result;
    }

    private static bool Includes(
        SmoExportScene scene, SmoExportResourceTypes resource) =>
        (scene.Resources & resource) != 0;

    private static float GetUniformVertexAlpha(SmoExportMesh mesh)
    {
        if (mesh.Colors.Length == 0 || mesh.Colors.Length != mesh.Positions.Length)
            return 1f;

        float alpha = mesh.Colors[0].W;
        ValidateAlpha(alpha, "COLOR_0", mesh);
        for (int index = 1; index < mesh.Colors.Length; index++)
        {
            float value = mesh.Colors[index].W;
            ValidateAlpha(value, "COLOR_0", mesh);
            if (value != alpha)
            {
                throw new InvalidDataException(
                    $"OBJ cannot represent varying COLOR_0 alpha on mesh " +
                    $"[{mesh.ObjectIndex}] {mesh.Name} without changing its transparency.");
            }
        }
        return alpha;
    }

    private static void ValidateAlpha(
        float alpha, string source, SmoExportMesh mesh)
    {
        if (!float.IsFinite(alpha) || alpha is < 0f or > 1f)
        {
            throw new InvalidDataException(
                $"OBJ mesh [{mesh.ObjectIndex}] {mesh.Name} has an invalid " +
                $"{source} alpha value ({alpha}).");
        }
    }
}
