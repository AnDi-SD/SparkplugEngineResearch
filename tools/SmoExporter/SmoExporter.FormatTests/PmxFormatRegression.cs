using System.Numerics;
using System.Text;
using SmoExporter.Core;

internal static class PmxFormatRegression
{
    public static int Run(string directory)
    {
        int checks = 0;
        void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidDataException(description);
            checks++;
        }

        const string boneName = "Кость 左 (mirrored) — без сокращения";
        Matrix4x4 identity = Matrix4x4.Identity;
        var skin = new SmoExportSkin(7, "Skin", [3, 5, 3], [identity, identity, Matrix4x4.CreateTranslation(0, -2, 0)]);
        Vector3[] positions = [new(0, 0, 3), new(1, 0, 3), new(0, 1, 3)];
        Vector2[] uv = [Vector2.Zero, Vector2.UnitX, Vector2.UnitY];
        var mesh = new SmoExportMesh(9, 0, "Меш 左", 0, 0, 0, 0, 0, positions,
            [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], uv, uv,
            [new(1f, 0.1f, 0.1f, 0.5f), new(0.1f, 1f, 0.1f, 1f), new(0.1f, 0.1f, 1f, 1f)],
            [Vector4.UnitX, new(.25f, .75f, 0f, 0f), new(.25f, .25f, .5f, 0f)],
            [Vector4.Zero, Vector4.UnitY, new(0f, 1f, 2f, 0f)], [0u, 1u, 2u], null, null,
            Vector4.One, true, 7, null, identity, identity);
        var placement = new SmoExportMeshPlacement(11, "Размещение 左", 9, false, null, null, null, identity, identity);
        var scene = new SmoExportScene("Модель.smo", string.Empty, 1, SmoExportResourceTypes.All,
            SmoExportSceneMode.All, [mesh], [placement],
            [new(3, boneName, null, identity, identity), new(5, boneName, 3, identity, identity)], [skin], [], []);
        string path = Path.Combine(directory, "Модель.pmx");
        var result = SmoExportFiles.Write(scene, directory, SmoExportFormat.Pmx, pmxTextureBakeSize: 32).Single();
        Check(result.Error is null && result.Path == Path.GetFullPath(path), "PMX is reachable from the shared export entry point.");
        byte[] first = File.ReadAllBytes(path);
        PmxExporter.Export(scene, path, 32);
        Check(first.SequenceEqual(File.ReadAllBytes(path)), "Re-export is deterministic.");
        using var input = new BinaryReader(new MemoryStream(first));
        string Text() => Encoding.Unicode.GetString(input.ReadBytes(input.ReadInt32()));
        Vector3 Vector() => new(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());

        Check(input.ReadBytes(4).AsSpan().SequenceEqual("PMX "u8) && input.ReadSingle() == 2f &&
              input.ReadByte() == 8 && input.ReadBytes(8).SequenceEqual(new byte[] { 0, 1, 4, 4, 4, 4, 4, 4 }),
            "PMX 2.0 header uses Unicode, explicit index sizes, and the extra UV channel.");
        Check(Text() == "Модель" && Text() == "Модель", "Model name round-trips unmodified in both fields.");
        _ = Text(); _ = Text();
        Check(input.ReadInt32() == 3, "One triangle retains its vertices after baking.");
        byte[] expectedWeights = [0, 1, 2];
        for (int vertex = 0; vertex < positions.Length; vertex++)
        {
            Check(Vector() == new Vector3(positions[vertex].X, positions[vertex].Y, -3f), "Native scale and handedness.");
            Check(Vector() == -Vector3.UnitZ, "Normals are reflected with positions.");
            _ = input.ReadSingle(); _ = input.ReadSingle();
            Check(input.ReadSingle() == uv[vertex].X && input.ReadSingle() == uv[vertex].Y, "Source UV1 is retained.");
            _ = input.ReadSingle(); _ = input.ReadSingle();
            Check(input.ReadByte() == expectedWeights[vertex], "BDEF records keep one, two or four influences.");
            input.ReadBytes(vertex == 0 ? 4 : vertex == 1 ? 12 : 32);
            _ = input.ReadSingle();
        }
        Check(input.ReadInt32() == 3 && input.ReadInt32() == 0 && input.ReadInt32() == 2 && input.ReadInt32() == 1,
            "Triangle winding is reflected.");
        Check(input.ReadInt32() == 1, "PMX automatically invokes the vertex-color texture baker.");
        Check(File.Exists(Path.Combine(directory, Text())), "PMX references its generated PNG by relative path.");
        Check(input.ReadInt32() == 1 && Text() == placement.Name && Text() == placement.Name,
            "Material contains the original placement name.");
        input.ReadBytes(79); // Material parameters through the external toon reference.
        string memo = Text();
        Check(memo.Contains(mesh.Name, StringComparison.Ordinal) && input.ReadInt32() == 3,
            "Mesh name survives in the material memo and the material owns the complete triangle.");
        Check(input.ReadInt32() == 3, "Different authored bindings remain separate bones.");
        for (int bone = 0; bone < 3; bone++)
        {
            Check(Text() == boneName && Text() == boneName, "Repeated Unicode bone names are preserved exactly.");
            Vector3 position = Vector();
            int parent = input.ReadInt32();
            _ = input.ReadInt32();
            ushort flags = input.ReadUInt16();
            Check(parent == (bone == 0 ? -1 : 0) && position.Y == (bone == 2 ? 2f : 0f),
                "Parent hierarchy and alternate bind position are preserved.");
            input.ReadBytes((flags & 1) == 0 ? 12 : 4);
        }

        try
        {
            PmxExporter.Export(scene with { MeshPlacements = [placement with { MeshObjectIndex = 99 }] }, path);
            throw new InvalidOperationException("Invalid PMX unexpectedly succeeded.");
        }
        catch (InvalidDataException)
        {
            Check(first.SequenceEqual(File.ReadAllBytes(path)), "A failed conversion preserves the last complete PMX.");
        }
        Console.WriteLine($"PASS: {checks} PMX format checks");
        return 0;
    }
}
