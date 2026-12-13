using System.Numerics;
using System.Text;

namespace SmoExporter.Core;

internal static class PmxBinaryWriter
{
    private static readonly Encoding TextEncoding = new UnicodeEncoding(false, false, true);

    public static void Write(Stream stream, PmxModel model, string textureFolder)
    {
        using var output = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        output.Write("PMX "u8);
        output.Write(2f);
        output.Write((byte)8);
        // UTF-16LE, one optional UV channel, 32-bit indices for every table.
        output.Write((byte)0);
        output.Write((byte)(model.HasUv1 ? 1 : 0));
        output.Write(new byte[] { 4, 4, 4, 4, 4, 4 });
        WriteNames(output, model.Name);
        WriteNames(output, string.Empty);

        output.Write(model.Vertices.Count);
        foreach (var vertex in model.Vertices)
        {
            Write(output, vertex.Position);
            Write(output, vertex.Normal);
            output.Write(vertex.Uv.X);
            output.Write(vertex.Uv.Y);
            if (model.HasUv1)
                Write(output, new Vector4(vertex.Uv1, 0f, 0f));
            WriteWeights(output, vertex.Weights);
            output.Write(0f); // Outline scale.
        }

        output.Write(model.Materials.Sum(material => material.Indices.Count));
        foreach (var material in model.Materials)
            foreach (int index in material.Indices)
                output.Write(index);

        output.Write(model.Textures.Count);
        foreach (var texture in model.Textures)
            WriteText(output, $"{textureFolder}\\{texture.FileName}");

        output.Write(model.Materials.Count);
        foreach (var material in model.Materials)
        {
            WriteNames(output, material.Name);
            Write(output, material.Diffuse);
            Write(output, Vector3.Zero); // Specular RGB.
            output.Write(1f); // Specular power.
            Write(output, new Vector3(material.Diffuse.X, material.Diffuse.Y, material.Diffuse.Z) * 0.5f);
            output.Write((byte)1); // Double-sided.
            Write(output, Vector4.Zero); // Outline color.
            output.Write(0f); // Outline width.
            output.Write(material.Texture);
            output.Write(-1); // No environment map.
            output.Write((byte)0); // No environment blend.
            output.Write((byte)0); // External toon table.
            output.Write(-1); // No toon texture.
            WriteText(output, string.Join('\n', material.SourceNames));
            output.Write(material.Indices.Count);
        }

        WriteBones(output, model.Bones);
        output.Write(0); // Morphs.
        WriteDisplayFrames(output, model.Bones);
        output.Write(0); // Rigid bodies.
        output.Write(0); // Physics joints. PMX 2.0 ends here.
    }

    private static void WriteWeights(BinaryWriter output, PmxWeights weights)
    {
        if (weights.Values.Y == 0f)
        {
            output.Write((byte)0); // BDEF1.
            output.Write(weights.Bone0);
        }
        else if (weights.Values.Z == 0f)
        {
            output.Write((byte)1); // BDEF2.
            output.Write(weights.Bone0);
            output.Write(weights.Bone1);
            output.Write(weights.Values.X);
        }
        else
        {
            output.Write((byte)2); // BDEF4.
            output.Write(weights.Bone0);
            output.Write(weights.Bone1);
            output.Write(weights.Bone2);
            output.Write(weights.Bone3);
            Write(output, weights.Values);
        }
    }

    private static void WriteBones(BinaryWriter output, IReadOnlyList<PmxBone> bones)
    {
        int[] tails = Enumerable.Repeat(-1, bones.Count).ToArray();
        for (int index = 0; index < bones.Count; index++)
        {
            int parent = bones[index].Parent;
            if (parent >= 0 && tails[parent] < 0 && bones[index].Visible && bones[index].Position != bones[parent].Position)
                tails[parent] = index;
        }

        output.Write(bones.Count);
        for (int index = 0; index < bones.Count; index++)
        {
            PmxBone bone = bones[index];
            WriteNames(output, bone.Name);
            Write(output, bone.Position);
            output.Write(bone.Parent);
            output.Write(0); // Deform layer.
            ushort flags = bone.Visible ? (ushort)0x001E : (ushort)0;
            if (tails[index] >= 0)
                flags |= 1;
            output.Write(flags);
            if (tails[index] >= 0)
                output.Write(tails[index]);
            else
                Write(output, Vector3.Zero);
        }
    }

    private static void WriteDisplayFrames(BinaryWriter output, IReadOnlyList<PmxBone> bones)
    {
        int[] visible = Enumerable.Range(0, bones.Count).Where(index => bones[index].Visible).ToArray();
        int[] roots = visible.Where(index => bones[index].Parent < 0).ToArray();
        int[] body = visible.Where(index => bones[index].Parent >= 0).ToArray();
        output.Write(body.Length == 0 ? 2 : 3);
        WriteFrame("Root", "Root", special: true, roots);
        WriteFrame("表情", "Facial", special: true, []);
        if (body.Length > 0)
            WriteFrame("Bones", "Bones", special: false, body);

        void WriteFrame(string local, string universal, bool special, int[] indices)
        {
            WriteText(output, local);
            WriteText(output, universal);
            output.Write((byte)(special ? 1 : 0));
            output.Write(indices.Length);
            foreach (int index in indices)
            {
                output.Write((byte)0); // Bone entry.
                output.Write(index);
            }
        }
    }

    private static void WriteNames(BinaryWriter output, string text)
    {
        WriteText(output, text);
        WriteText(output, text);
    }

    private static void WriteText(BinaryWriter output, string text)
    {
        byte[] bytes = TextEncoding.GetBytes(text);
        output.Write(bytes.Length);
        output.Write(bytes);
    }

    private static void Write(BinaryWriter output, Vector3 value)
    {
        output.Write(value.X);
        output.Write(value.Y);
        output.Write(value.Z);
    }

    private static void Write(BinaryWriter output, Vector4 value)
    {
        output.Write(value.X);
        output.Write(value.Y);
        output.Write(value.Z);
        output.Write(value.W);
    }
}
