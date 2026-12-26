using System.Numerics;

namespace SmoExporter.Core;

internal sealed record PmxBone(string Name, Vector3 Position, int Parent, bool Visible,
    int? SourceNode = null, Matrix4x4? SourceInverseBind = null);

internal readonly record struct PmxWeights(int Bone0, int Bone1, int Bone2, int Bone3, Vector4 Values)
{
    public static PmxWeights Rigid(int bone) => new(bone, bone, bone, bone, Vector4.UnitX);
}

internal sealed class PmxRig
{
    private readonly Dictionary<int, int> _nodeBones = [];
    private readonly Dictionary<(int Skin, int Slot), int> _paletteBones = [];
    private readonly List<PmxBone> _bones = [];
    private readonly string _modelName;
    private int? _staticBone;

    public PmxRig(SmoExportScene scene, string modelName)
    {
        _modelName = modelName;
        var sourceNodes = scene.Nodes.ToDictionary(node => node.ObjectIndex);
        var sourceSkins = scene.Skins.ToDictionary(skin => skin.ObjectIndex);
        var slots = new Dictionary<(int Skin, int Slot), (int Node, Matrix4x4 InverseBind)>();
        var primaryBinds = new Dictionary<int, Matrix4x4>();
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.SkinObjectIndex is not int skinIndex)
                continue;
            if (!sourceSkins.TryGetValue(skinIndex, out var skin) ||
                skin.JointObjectIndices.Count != skin.InverseBindMatrices.Count ||
                mesh.JointIndices.Length != mesh.Positions.Length || mesh.BlendWeights.Length != mesh.Positions.Length)
                throw new InvalidDataException($"Invalid PMX skin on mesh [{mesh.ObjectIndex}].");

            for (int vertex = 0; vertex < mesh.Positions.Length; vertex++)
            for (int influence = 0; influence < 4; influence++)
            {
                float weight = mesh.BlendWeights[vertex][influence];
                if (!float.IsFinite(weight) || weight < 0f)
                    throw new InvalidDataException($"Invalid PMX skin weight on mesh [{mesh.ObjectIndex}].");
                if (weight == 0f)
                    continue;
                float joint = mesh.JointIndices[vertex][influence];
                if (!float.IsFinite(joint) || joint < 0 || joint >= skin.JointObjectIndices.Count || joint != (int)joint)
                    throw new InvalidDataException($"Invalid PMX palette index on mesh [{mesh.ObjectIndex}].");
                int slot = (int)joint;
                int node = skin.JointObjectIndices[slot];
                Matrix4x4 inverseBind = skin.InverseBindMatrices[slot];
                if (!sourceNodes.ContainsKey(node))
                    throw new InvalidDataException($"PMX skin refers to missing node [{node}].");
                slots.TryAdd((skinIndex, slot), (node, inverseBind));
                primaryBinds.TryAdd(node, inverseBind);
            }
        }

        bool hasSkin = slots.Count != 0;
        IEnumerable<int> requiredNodes = hasSkin ? scene.Nodes.Select(node => node.ObjectIndex) :
            scene.MeshPlacements.Where(placement => placement.ParentNodeObjectIndex.HasValue)
                .Select(placement => placement.ParentNodeObjectIndex!.Value).Distinct();
        foreach (int index in requiredNodes)
        {
            var pending = new Stack<SmoExportNode>();
            var visited = new HashSet<int>();
            int current = index;
            while (!_nodeBones.ContainsKey(current))
            {
                if (!visited.Add(current) || !sourceNodes.TryGetValue(current, out var node))
                    throw new InvalidDataException($"Cannot resolve PMX node hierarchy at [{current}].");
                pending.Push(node);
                if (node.ParentObjectIndex is not int parent)
                    break;
                current = parent;
            }
            while (pending.TryPop(out var node))
            {
                int parent = node.ParentObjectIndex is int parentIndex ? _nodeBones[parentIndex] : -1;
                Vector3 position;
                Matrix4x4? motionInverseBind;
                if (primaryBinds.TryGetValue(node.ObjectIndex, out var inverseBind))
                {
                    position = BindPosition(inverseBind, node.ObjectIndex);
                    motionInverseBind = SmoExportCoordinateSystem.ToExportMatrix(inverseBind);
                }
                else
                {
                    var nativeBind = SmoExportCoordinateSystem.ToExportMatrix(node.BindWorldMatrix);
                    position = nativeBind.Translation;
                    motionInverseBind = Matrix4x4.Invert(nativeBind, out var inverse) ? inverse : null;
                }
                _nodeBones.Add(node.ObjectIndex, Add(node.Name, position, parent, hasSkin, node.ObjectIndex, motionInverseBind));
            }
        }

        var bindVariants = primaryBinds.ToDictionary(pair => (pair.Key, pair.Value), pair => _nodeBones[pair.Key]);
        foreach (var (slot, (node, inverseBind)) in slots)
        {
            if (!bindVariants.TryGetValue((node, inverseBind), out int bone))
            {
                // Identical source names deliberately survive alternate skin bindings.
                bone = Add(sourceNodes[node].Name, BindPosition(inverseBind, node), _nodeBones[node], visible: false,
                    node, SmoExportCoordinateSystem.ToExportMatrix(inverseBind));
                bindVariants.Add((node, inverseBind), bone);
            }
            _paletteBones.Add(slot, bone);
        }
    }

    public IReadOnlyList<PmxBone> Bones => _bones;

    public PmxWeights RigidWeights(SmoExportMeshPlacement placement)
    {
        if (placement.ParentNodeObjectIndex is int parent && _nodeBones.TryGetValue(parent, out int bone))
            return PmxWeights.Rigid(bone);
        _staticBone ??= Add(_modelName, Vector3.Zero, -1, visible: false);
        return PmxWeights.Rigid(_staticBone.Value);
    }

    public PmxWeights SkinWeights(SmoExportMesh mesh, int vertex)
    {
        int skin = mesh.SkinObjectIndex!.Value;
        Vector4 weights = mesh.BlendWeights[vertex];
        Vector4 joints = mesh.JointIndices[vertex];
        Span<int> indices = stackalloc int[4];
        int count = 0;
        Vector4 values = Vector4.Zero;
        for (int influence = 0; influence < 4; influence++)
        {
            if (weights[influence] == 0f)
                continue;
            int bone = _paletteBones[(skin, (int)joints[influence])];
            int slot = indices[..count].IndexOf(bone);
            if (slot < 0)
            {
                slot = count++;
                indices[slot] = bone;
            }
            values[slot] += weights[influence];
        }
        float total = values.X + values.Y + values.Z + values.W;
        if (MathF.Abs(total - 1f) > 0.0001f)
            throw new InvalidDataException($"PMX cannot preserve non-unit skin weights on mesh [{mesh.ObjectIndex}], vertex {vertex}.");
        indices[count..].Fill(indices[0]);
        return new(indices[0], indices[1], indices[2], indices[3], values / total);
    }

    private static Vector3 BindPosition(Matrix4x4 inverseBind, int node)
    {
        if (!Matrix4x4.Invert(inverseBind, out var bind))
            throw new InvalidDataException($"PMX bone [{node}] has a singular inverse bind matrix.");
        return PmxModel.Native(bind.Translation);
    }

    private int Add(string name, Vector3 position, int parent, bool visible,
        int? sourceNode = null, Matrix4x4? sourceInverseBind = null)
    {
        PmxModel.ValidateFinite(position);
        _bones.Add(new(name, position, parent, visible, sourceNode, sourceInverseBind));
        return _bones.Count - 1;
    }
}
