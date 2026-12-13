using System.Numerics;
using System.Security.Cryptography;

namespace SmoExporter.Core;

internal readonly record struct PmxVertex(Vector3 Position, Vector3 Normal, Vector2 Uv, Vector2 Uv1, PmxWeights Weights);

internal sealed record PmxTexture(string FileName, byte[] Bytes);

internal sealed class PmxMaterial(string name, Vector4 diffuse, int texture, bool transparent)
{
    public string Name { get; } = name;
    public Vector4 Diffuse { get; } = diffuse;
    public int Texture { get; } = texture;
    public bool Transparent { get; } = transparent;
    public List<int> Indices { get; } = [];
    public HashSet<string> SourceNames { get; } = new(StringComparer.Ordinal);
}

internal sealed class PmxModel
{
    private readonly Dictionary<byte[], int> _textureIndices = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, int> _textureContents = new(StringComparer.Ordinal);

    public PmxModel(SmoExportScene scene)
    {
        Name = Path.GetFileNameWithoutExtension(scene.SourcePath);
        HasUv1 = scene.Meshes.Any(mesh => mesh.TextureCoordinates1.Length > 0);
        var rig = new PmxRig(scene, Name);
        var variants = scene.Meshes.ToDictionary(mesh => mesh.VariantKey);
        var opaqueMaterials = new Dictionary<(Vector4 Diffuse, int Texture), PmxMaterial>();
        var normalsByMesh = new Dictionary<SmoExportMeshKey, Vector3[]>();
        int omittedColorVariants = scene.Meshes.Count(mesh => mesh.Colors.Length > 0);
        if (omittedColorVariants > 0)
            Notes.Add($"PMX_VERTEX_COLORS_OMITTED: {omittedColorVariants} mesh variants have vertex colors that could not be baked into PMX textures.");
        if (scene.Meshes.Any(mesh => mesh.EffectTexture is not null))
            Notes.Add("PMX_EFFECT_TEXTURE_OMITTED: Separate effect textures require their own material conversion.");

        foreach (var placement in scene.MeshPlacements)
        {
            if (!variants.TryGetValue(placement.EffectiveMeshKey, out var mesh))
                throw new InvalidDataException($"PMX placement [{placement.SceneObjectIndex}] refers to a missing mesh.");
            if (mesh.Positions.Length == 0 || mesh.TriangleIndices.Length == 0)
                throw new InvalidDataException($"PMX mesh [{mesh.ObjectIndex}] has no triangles.");
            if (!normalsByMesh.TryGetValue(mesh.VariantKey, out var normals))
                normalsByMesh.Add(mesh.VariantKey, normals = GetNormals(mesh));

            bool rigid = mesh.SkinObjectIndex is null;
            Matrix4x4 world = rigid ? placement.WorldMatrix : Matrix4x4.Identity;
            if (!Matrix4x4.Invert(world, out var inverse))
                throw new InvalidDataException($"PMX placement [{placement.SceneObjectIndex}] has a singular transform.");
            Matrix4x4 normalMatrix = Matrix4x4.Transpose(inverse);
            PmxWeights rigidWeights = rigid ? rig.RigidWeights(placement) : default;
            int offset = Vertices.Count;
            for (int vertex = 0; vertex < mesh.Positions.Length; vertex++)
            {
                Vector3 position = Native(Vector3.Transform(mesh.Positions[vertex], world));
                Vector3 normal = Native(Vector3.TransformNormal(normals[vertex], normalMatrix));
                ValidateFinite(position);
                ValidateFinite(normal);
                normal = normal.LengthSquared() > 0f ? Vector3.Normalize(normal) : Vector3.UnitY;
                Vector2 uv = GetUv(mesh.TextureCoordinates0, vertex);
                Vector2 uv1 = GetUv(mesh.TextureCoordinates1, vertex);
                Vertices.Add(new(position, normal, uv, uv1, rigid ? rigidWeights : rig.SkinWeights(mesh, vertex)));
            }

            int texture = GetTexture(mesh);
            Vector4 diffuse = GetDiffuse(mesh);
            bool transparent = diffuse.W < 1f || mesh.UsesAlphaBlend && mesh.Texture?.OpacityMaskPngBytes is not null;
            string materialName = string.IsNullOrEmpty(placement.Name) ? mesh.Name : placement.Name;
            var material = GetMaterial(opaqueMaterials, materialName, diffuse, texture, transparent);
            material.SourceNames.Add(placement.Name);
            material.SourceNames.Add(mesh.Name);
            bool mirror = world.GetDeterminant() < 0f;
            for (int triangle = 0; triangle < mesh.TriangleIndices.Length; triangle += 3)
            {
                // Undo the export scene's Z reflection and account for mirrored placements.
                material.Indices.Add(checked(offset + (int)mesh.TriangleIndices[triangle]));
                material.Indices.Add(checked(offset + (int)mesh.TriangleIndices[triangle + (mirror ? 1 : 2)]));
                material.Indices.Add(checked(offset + (int)mesh.TriangleIndices[triangle + (mirror ? 2 : 1)]));
            }
        }
        Bones = rig.Bones;
    }

    public string Name { get; }
    public bool HasUv1 { get; }
    public List<PmxVertex> Vertices { get; } = [];
    public List<PmxMaterial> Materials { get; } = [];
    public List<PmxTexture> Textures { get; } = [];
    public IReadOnlyList<PmxBone> Bones { get; }
    public List<string> Notes { get; } = [];

    public static Vector3 Native(Vector3 vector) => new(vector.X, vector.Y, -vector.Z);

    public static void ValidateFinite(Vector3 vector)
    {
        if (!float.IsFinite(vector.X) || !float.IsFinite(vector.Y) || !float.IsFinite(vector.Z))
            throw new InvalidDataException("PMX geometry contains a non-finite coordinate.");
    }

    private PmxMaterial GetMaterial(Dictionary<(Vector4 Diffuse, int Texture), PmxMaterial> opaqueMaterials,
        string name, Vector4 diffuse, int texture, bool transparent)
    {
        if (transparent)
        {
            // A PMX material owns a contiguous range of faces. Keep the order of blended surfaces.
            opaqueMaterials.Clear();
            if (Materials.LastOrDefault() is { Transparent: true } previous &&
                previous.Diffuse == diffuse && previous.Texture == texture)
                return previous;
        }
        else if (opaqueMaterials.TryGetValue((diffuse, texture), out var existing))
            return existing;

        var material = new PmxMaterial(name, diffuse, texture, transparent);
        Materials.Add(material);
        if (!transparent)
            opaqueMaterials.Add((diffuse, texture), material);
        return material;
    }

    private int GetTexture(SmoExportMesh mesh)
    {
        if (mesh.Texture is not { } texture || mesh.TextureCoordinates0.Length == 0)
            return -1;
        byte[] bytes = mesh.UsesAlphaBlend ? texture.PngBytes : texture.OpaqueRgbPngBytes ?? texture.PngBytes;
        if (_textureIndices.TryGetValue(bytes, out int index))
            return index;
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!_textureContents.TryGetValue(hash, out index))
        {
            index = Textures.Count;
            Textures.Add(new(hash + ".png", bytes));
            _textureContents.Add(hash, index);
        }
        _textureIndices.Add(bytes, index);
        return index;
    }

    private static Vector4 GetDiffuse(SmoExportMesh mesh)
    {
        Vector4 diffuse = mesh.MaterialColor;
        ValidateFinite(new(diffuse.X, diffuse.Y, diffuse.Z));
        if (!float.IsFinite(diffuse.W) || diffuse.W is < 0f or > 1f)
            throw new InvalidDataException($"Invalid PMX material alpha on mesh [{mesh.ObjectIndex}].");
        if (mesh.UsesAlphaBlend && mesh.Colors.Length > 0 && mesh.Colors.All(color => color.W == mesh.Colors[0].W))
            diffuse.W *= Math.Clamp(mesh.Colors[0].W, 0f, 1f);
        return diffuse;
    }

    private static Vector2 GetUv(Vector2[] values, int index)
    {
        if (values.Length == 0)
            return Vector2.Zero;
        if (index >= values.Length || !float.IsFinite(values[index].X) || !float.IsFinite(values[index].Y))
            throw new InvalidDataException("PMX mesh has incomplete or non-finite UVs.");
        return values[index];
    }

    private static Vector3[] GetNormals(SmoExportMesh mesh)
    {
        bool useSource = mesh.Normals.Length == mesh.Positions.Length;
        var normals = useSource ? mesh.Normals : new Vector3[mesh.Positions.Length];
        if (mesh.TriangleIndices.Length % 3 != 0)
            throw new InvalidDataException($"PMX mesh [{mesh.ObjectIndex}] has an invalid triangle list.");
        for (int triangle = 0; triangle < mesh.TriangleIndices.Length; triangle += 3)
        {
            uint a = mesh.TriangleIndices[triangle], b = mesh.TriangleIndices[triangle + 1], c = mesh.TriangleIndices[triangle + 2];
            if (a >= mesh.Positions.Length || b >= mesh.Positions.Length || c >= mesh.Positions.Length)
                throw new InvalidDataException($"PMX mesh [{mesh.ObjectIndex}] refers to a missing vertex.");
            if (useSource)
                continue;
            Vector3 normal = Vector3.Cross(mesh.Positions[b] - mesh.Positions[a], mesh.Positions[c] - mesh.Positions[a]);
            normals[a] += normal;
            normals[b] += normal;
            normals[c] += normal;
        }
        return normals;
    }
}
