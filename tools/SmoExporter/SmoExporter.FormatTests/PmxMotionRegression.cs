using System.Numerics;
using System.Text;
using SmoExporter.Core;
using SmoViewer.Core;
using SmoViewer.Sparkplug;

internal static class PmxMotionRegression
{
    public static int Run(string directory, string source, string[] paths)
    {
        var document = SmoDocument.Load(source);
        var scene = SmoSceneBuilder.Build(document, new SmoExportOptions(Resources:
            SmoExportResourceTypes.Meshes | SmoExportResourceTypes.Skeleton | SmoExportResourceTypes.ServiceNodes));
        var files = SmoExportFiles.Write(scene, directory, SmoExportFormat.Pmx, pmxMotion: new(document, paths));
        Check(files.Count == paths.Length + 1 && files.All(file => file.Error is null),
            string.Join(Environment.NewLine, files.Where(file => file.Error is not null).Select(file => file.Error)));
        var model = new PmxModel(scene);
        var nodes = model.Bones.Select((bone, index) => (bone.Name, Index: index))
            .GroupBy(bone => bone.Name, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single().Index, StringComparer.Ordinal);
        var skinIds = scene.Skins.Select(skin => skin.ObjectIndex).ToHashSet();
        var nativeSkins = SmoRenderableCatalog.Get(document).ByObjectIndex.Values
            .Where(item => item.Skin is not null && skinIds.Contains(item.ObjectIndex))
            .ToDictionary(item => item.ObjectIndex, item => item.Skin!);
        var meshes = scene.Meshes.ToDictionary(mesh => mesh.VariantKey);

        for (int i = 0; i < paths.Length; i++)
        {
            using var clip = SparkplugAnimationClip.Load(paths[i]);
            using var runtime = new SparkplugSceneRuntime(document, nativeSkins);
            runtime.Bind(clip);
            var frames = ReadMotion(files[i + 1].Path, model.Name, nodes);
            int last = frames.Keys.Max();
            Check(frames.Count == last + 1 && Math.Abs(last / 30f - clip.Duration) < 0.034f, "VMD frame range");
            float maximumError = 0f;
            long comparedVertices = 0;
            foreach (var (frame, keys) in frames.OrderBy(frame => frame.Key))
            {
                runtime.Sample(frame == last ? clip.Duration : frame / 30f);
                var world = new (Vector3 Position, Quaternion Rotation)[model.Bones.Count];
                for (int boneIndex = 0; boneIndex < world.Length; boneIndex++)
                {
                    var bone = model.Bones[boneIndex];
                    var (move, turn) = keys.GetValueOrDefault(boneIndex, (Vector3.Zero, Quaternion.Identity));
                    if (bone.Parent < 0)
                    {
                        world[boneIndex] = (bone.Position + move, turn);
                        continue;
                    }
                    var parent = world[bone.Parent];
                    Vector3 offset = bone.Position - model.Bones[bone.Parent].Position;
                    world[boneIndex] = (parent.Position + Vector3.Transform(offset + move, parent.Rotation),
                        parent.Rotation * turn);
                }
                int vertexOffset = 0;
                foreach (var placement in scene.MeshPlacements)
                {
                    var mesh = meshes[placement.EffectiveMeshKey];
                    if (mesh.SkinObjectIndex is int skinIndex)
                    {
                        var palette = runtime.Palette(skinIndex);
                        for (int v = 0; v < mesh.Positions.Length; v++)
                        {
                            var vertex = model.Vertices[vertexOffset + v];
                            var expected = Vector3.Zero;
                            for (int slot = 0; slot < 4; slot++)
                            {
                                float weight = mesh.BlendWeights[v][slot];
                                if (weight != 0f)
                                    expected += weight * Vector3.Transform(vertex.Position, palette[(int)mesh.JointIndices[v][slot]]);
                            }
                            var weights = vertex.Weights;
                            var actual = weights.Values.X * Transform(weights.Bone0, vertex.Position) +
                                weights.Values.Y * Transform(weights.Bone1, vertex.Position) +
                                weights.Values.Z * Transform(weights.Bone2, vertex.Position) +
                                weights.Values.W * Transform(weights.Bone3, vertex.Position);
                            maximumError = Math.Max(maximumError, Vector3.Distance(expected, actual));
                            comparedVertices++;
                        }
                    }
                    vertexOffset += mesh.Positions.Length;
                }

                Vector3 Transform(int bone, Vector3 point) => world[bone].Position +
                    Vector3.Transform(point - model.Bones[bone].Position, world[bone].Rotation);
            }
            Check(comparedVertices > 0 && maximumError <= 0.006f,
                $"{clip.Path}: native skin comparison failed, maximum vertex error {maximumError:G9}.");
            Console.WriteLine($"PASS {Path.GetFileName(clip.Path)}: {frames.Count} frames, {comparedVertices} vertices, max error {maximumError:G9}.");
        }
        return 0;
    }

    private static Dictionary<int, Dictionary<int, (Vector3, Quaternion)>> ReadMotion(string path, string model,
        IReadOnlyDictionary<string, int> nodes)
    {
        Encoding encoding = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
        using var reader = new BinaryReader(File.OpenRead(path));
        Check(Encoding.ASCII.GetString(reader.ReadBytes(30)).TrimEnd('\0') == "Vocaloid Motion Data 0002", "VMD magic");
        Check(encoding.GetString(reader.ReadBytes(20)).TrimEnd('\0') == model, "VMD model name");
        int count = reader.ReadInt32();
        Check(count > 0, "VMD key count");
        var frames = new Dictionary<int, Dictionary<int, (Vector3, Quaternion)>>();
        for (int i = 0; i < count; i++)
        {
            string name = encoding.GetString(reader.ReadBytes(15)).TrimEnd('\0');
            Check(nodes.TryGetValue(name, out int bone), "A VMD name matches a unique original PMX name");
            int frame = reader.ReadInt32();
            var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            Check(Math.Abs(rotation.LengthSquared() - 1f) < 0.00001f, "Unit VMD rotation");
            Check(reader.ReadBytes(64).Length == 64, "VMD interpolation data");
            if (!frames.TryGetValue(frame, out var keys)) frames.Add(frame, keys = []);
            keys.Add(bone, (position, rotation));
        }
        for (int section = 0; section < 5; section++) Check(reader.ReadInt32() == 0, "Empty non-skeletal section");
        Check(reader.BaseStream.Position == reader.BaseStream.Length, "VMD ends after its last section");
        return frames;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
