using System.Numerics;
using System.Text;
using SmoViewer.Core;
using SmoViewer.Sparkplug;

namespace SmoExporter.Core;

internal static class PmxMotionExporter
{
    private const int FramesPerSecond = 30;
    private const float RigidTolerance = 0.0003f;
    private static readonly Encoding NameEncoding = CodePagesEncodingProvider.Instance.GetEncoding(
        932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
    private static readonly byte[] LinearInterpolation = CreateLinearInterpolation();

    public static IReadOnlyList<string> Export(SmoDocument document, SmoExportScene scene,
        PmxModel model, string animationPath, string destination)
    {
        if (!scene.Meshes.Any(mesh => mesh.SkinObjectIndex.HasValue))
            throw new InvalidDataException("VMD export requires a PMX with a skinned mesh and its source skeleton.");

        using var clip = SparkplugAnimationClip.Load(animationPath);
        if (!float.IsFinite(clip.Duration) || clip.Duration is < 0 or > 600)
            throw new InvalidDataException("VMD requires a finite SAN duration from zero to 600 seconds.");

        bool[] deformHierarchy = GetDeformHierarchy(model);
        var sourceNames = model.Bones.Where((bone, index) => bone.SourceNode.HasValue && deformHierarchy[index])
            .Select(bone => bone.Name).ToHashSet(StringComparer.Ordinal);
        var tracks = clip.Tracks.Where(track => track.PositionKeys > 0 || track.RotationKeys > 0 || track.ScaleKeys > 0).ToArray();
        if (!tracks.Any(track => sourceNames.Contains(track.NodeName)))
            throw new InvalidDataException("SAN has no animated tracks matching the exported PMX skeleton.");

        var names = model.Bones.GroupBy(bone => bone.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var keyNames = model.Bones.Select((bone, index) => deformHierarchy[index] && bone.SourceNode.HasValue && names[bone.Name] == 1
            ? EncodeName(bone.Name, 15) : null).ToArray();
        int boneCount = keyNames.Count(name => name is not null);
        int lastFrame = (int)Math.Ceiling(clip.Duration * FramesPerSecond - 0.00001);
        if (boneCount == 0 || (long)(lastFrame + 1) * boneCount > 2_000_000)
            throw new InvalidDataException("VMD requires addressable bones and supports up to 2000000 keys per clip.");

        var modelName = EncodeName(model.Name, 20);
        var notes = new List<string>();
        if (modelName is null)
            notes.Add("VMD_MODEL_NAME_OMITTED: The PMX model name does not fit the 20-byte CP932 header.");
        var unbound = tracks.Select(track => track.NodeName).Distinct(StringComparer.Ordinal)
            .Where(name => !sourceNames.Contains(name)).ToArray();
        var missing = unbound.Where(name => !names.ContainsKey(name)).ToArray();
        var auxiliary = unbound.Where(names.ContainsKey).ToArray();
        if (missing.Length > 0)
            notes.Add($"VMD_UNMATCHED_TRACKS: {string.Join(", ", missing)}.");
        if (auxiliary.Length > 0)
            notes.Add($"VMD_AUXILIARY_TRACKS: Omitted non-deforming tracks {string.Join(", ", auxiliary)}.");

        // The world matrices come from the same native graph and SAN evaluator as SmoViewer.
        using var runtime = new SparkplugSceneRuntime(document, new Dictionary<int, SmoSkin>());
        notes.AddRange(runtime.Bind(clip));
        var worldPositions = new Vector3[model.Bones.Count];
        var worldRotations = new Quaternion[model.Bones.Count];
        var previousRotations = new Quaternion[model.Bones.Count];
        PmxExporter.WriteAtomically(destination, stream =>
        {
            using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
            writer.Write("Vocaloid Motion Data 0002"u8);
            writer.Write(new byte[5]);
            writer.Write(modelName ?? new byte[20]);
            writer.Write((lastFrame + 1) * boneCount);
            for (int frame = 0; frame <= lastFrame; frame++)
            {
                runtime.Sample(frame == lastFrame ? clip.Duration : frame / (float)FramesPerSecond);
                for (int i = 0; i < model.Bones.Count; i++)
                {
                    if (!deformHierarchy[i]) continue;
                    var bone = model.Bones[i];
                    var position = bone.Position;
                    var rotation = Quaternion.Identity;
                    if (bone.SourceNode is int sourceNode)
                    {
                        if (bone.SourceInverseBind is not Matrix4x4 inverseBind || !runtime.Worlds.TryGetValue(sourceNode, out var world))
                            throw new InvalidDataException($"Missing bind pose for PMX bone '{bone.Name}' [{sourceNode}].");
                        position = world.Translation;
                        rotation = RigidRotation(inverseBind * world, bone, frame);
                    }
                    PmxModel.ValidateFinite(position);
                    worldPositions[i] = position;
                    worldRotations[i] = rotation;

                    Vector3 localPosition = position - bone.Position;
                    Quaternion localRotation = rotation;
                    if (bone.Parent >= 0)
                    {
                        // PMX rest bones have world-space positions but no rest orientation.
                        // Recover their local VMD deltas from the parent world pose and rest offset.
                        Quaternion parentInverse = Quaternion.Conjugate(worldRotations[bone.Parent]);
                        localPosition = Vector3.Transform(position - worldPositions[bone.Parent], parentInverse) -
                            (bone.Position - model.Bones[bone.Parent].Position);
                        localRotation = Quaternion.Normalize(parentInverse * rotation);
                    }
                    PmxModel.ValidateFinite(localPosition);

                    if (keyNames[i] is not byte[] name)
                    {
                        if (localPosition.LengthSquared() > 0.001f * 0.001f ||
                            new Vector3(localRotation.X, localRotation.Y, localRotation.Z).LengthSquared() > 0.00001f * 0.00001f)
                        {
                            string reason = names[bone.Name] > 1 ? "the name is duplicated in the PMX" :
                                "the original name cannot be represented in 15 CP932 bytes";
                            throw new InvalidDataException($"VMD cannot bind moving bone '{bone.Name}' at frame {frame}: {reason}.");
                        }
                        continue;
                    }
                    if (frame > 0 && Quaternion.Dot(previousRotations[i], localRotation) < 0)
                        localRotation = Quaternion.Negate(localRotation);
                    previousRotations[i] = localRotation;
                    writer.Write(name);
                    writer.Write(frame);
                    writer.Write(localPosition.X);
                    writer.Write(localPosition.Y);
                    writer.Write(localPosition.Z);
                    writer.Write(localRotation.X);
                    writer.Write(localRotation.Y);
                    writer.Write(localRotation.Z);
                    writer.Write(localRotation.W);
                    writer.Write(LinearInterpolation);
                }
            }
            // Morph, camera, light, self-shadow and visibility/IK tracks.
            writer.Write(new byte[5 * sizeof(uint)]);
        }, overwrite: true);
        notes.Add($"VMD_BAKED: {lastFrame + 1} frames at 30 fps, {boneCount} bones.");
        return notes;
    }

    private static bool[] GetDeformHierarchy(PmxModel model)
    {
        var required = new bool[model.Bones.Count];
        foreach (var vertex in model.Vertices)
        {
            PmxWeights weights = vertex.Weights;
            required[weights.Bone0] = true;
            if (weights.Values.Y > 0) required[weights.Bone1] = true;
            if (weights.Values.Z > 0) required[weights.Bone2] = true;
            if (weights.Values.W > 0) required[weights.Bone3] = true;
        }
        for (int i = required.Length - 1; i >= 0; i--)
            if (required[i] && model.Bones[i].Parent >= 0)
                required[model.Bones[i].Parent] = true;
        return required;
    }

    private static Quaternion RigidRotation(Matrix4x4 delta, PmxBone bone, int frame)
    {
        if (!(MathF.Abs(delta.M14) <= RigidTolerance && MathF.Abs(delta.M24) <= RigidTolerance &&
              MathF.Abs(delta.M34) <= RigidTolerance && MathF.Abs(delta.M44 - 1f) <= RigidTolerance))
            throw new InvalidDataException($"VMD requires an affine pose on '{bone.Name}' at frame {frame}.");
        if (!Matrix4x4.Decompose(delta, out var scale, out var rotation, out _) ||
            !float.IsFinite(rotation.LengthSquared()) || Vector3.Distance(scale, Vector3.One) > RigidTolerance)
            throw new InvalidDataException($"VMD cannot represent scale on '{bone.Name}' at frame {frame}.");
        rotation = Quaternion.Normalize(rotation);
        Matrix4x4 rigid = Matrix4x4.CreateFromQuaternion(rotation);
        for (int row = 0; row < 3; row++)
        for (int column = 0; column < 3; column++)
        {
            if (!(MathF.Abs(delta[row, column] - rigid[row, column]) <= RigidTolerance))
                throw new InvalidDataException($"VMD cannot represent shear on '{bone.Name}' at frame {frame}.");
        }
        return rotation;
    }

    private static byte[]? EncodeName(string name, int capacity)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('\0')) return null;
        try
        {
            var bytes = NameEncoding.GetBytes(name);
            if (bytes.Length > capacity || NameEncoding.GetString(bytes) != name) return null;
            Array.Resize(ref bytes, capacity);
            return bytes;
        }
        catch (ArgumentException) { return null; }
    }

    private static byte[] CreateLinearInterpolation()
    {
        byte[] source = [20, 20, 20, 20, 20, 20, 20, 20, 107, 107, 107, 107, 107, 107, 107, 107];
        var result = new byte[64];
        for (int channel = 0; channel < 4; channel++)
            Array.Copy(source, channel, result, channel * 16, source.Length - channel);
        return result;
    }
}
