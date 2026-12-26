using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using SmoExporter.Core;
using SmoViewer.Core;

int checks = 0;
if (args is ["--pmx-format", string pmxOutput])
    return PmxFormatRegression.Run(pmxOutput);
if (args is ["--pmx-motion", string motionOutput, string motionSmo, .. var motionClips] && motionClips.Length != 0)
    return PmxMotionRegression.Run(motionOutput, motionSmo, motionClips);
if (args is ["--texture-color-bake"])
    return TextureColorBakeRegression.Run();
if (args is ["--material-playback", string playbackSmo, string playbackOutput])
    return MaterialPlaybackRegression.Run(playbackSmo, playbackOutput);
if (args is ["--glb-skin-weights", string weightSmo, string weightOutput])
    return SkinWeightExportRegression.Run(weightSmo, weightOutput);
if (args is ["--fbx-skin-weights", string fbxWeightSmo, string fbxWeightOutput, string fbxBridge])
    return SkinWeightExportRegression.Run(fbxWeightSmo, fbxWeightOutput, "FBX", fbxBridge);
if (args is ["--export-selection", string selectionSmo, string selectionSkin, string selectionOutput])
    return ExportSelectionRegression.Run(selectionSmo, selectionSkin, selectionOutput);
if (args is ["--export-diagnostics", string alfea, string character, string validSan, string invalidSan, string diagnosticsOutput])
    return ExportDiagnosticsRegression.Run(alfea, character, validSan, invalidSan, diagnosticsOutput);
if (args is ["--export-occurrences", string occurrenceSmo, string occurrenceOutput])
    return ExportOccurrenceRegression.Run(occurrenceSmo, occurrenceOutput, false);
if (args is ["--export-occurrences", string fbxOccurrenceSmo, string fbxOccurrenceOutput, "--fbx"])
    return ExportOccurrenceRegression.Run(fbxOccurrenceSmo, fbxOccurrenceOutput, true);
if (args is ["--loaded-node-export", string nodeSmo, string nodeOutput])
    return LoadedNodeExportRegression.Run(nodeSmo, nodeOutput);

if (args is ["--san-animation-regression", string sanOutput, string repository, string nativeReport])
    return SanAnimationRegression.Run(sanOutput, repository, nativeReport);
if (args is ["--san-animation-regression", string boundaryOutput, string boundaryRepository, string boundaryReport, "--fixtures-only"])
    return SanAnimationRegression.Run(boundaryOutput, boundaryRepository, boundaryReport, includeReal: false);

if (args.Length >= 2 && args[0] == "--fbx-alpha-regression")
    return FbxAlphaRegression.Run(args[1], args.Skip(2).ToArray());
if (args is ["--fbx-pose-regression", string poseOutput, string poseSmo, string poseSan])
    return FbxPoseRegression.Run(poseOutput, poseSmo, poseSan);

if (args is ["--native-fbx-path-tests"])
    return TestNativeFbxPathResolution();

if (args.Length != 1 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Usage: SmoExporter.FormatTests <sample.smo> | --native-fbx-path-tests");
    return 2;
}

string directory = Path.Combine(Path.GetTempPath(), "smo-export-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    string sourceName = Path.GetFileName(args[0]);
    string? animationPath = sourceName.Equals(
            "knut.smo", StringComparison.OrdinalIgnoreCase)
        ? Path.Combine(Path.GetDirectoryName(args[0])!, "Knid.san")
        : null;
    SmoExportOptions options = new(
        AnimationPaths: animationPath is not null && File.Exists(animationPath)
            ? [animationPath]
            : null);
    SmoDocument sourceDocument = SmoDocument.Load(args[0]);
    SmoExportContentProfile contentProfile =
        SmoExportContentProfileAnalyzer.Analyze(sourceDocument);
    SmoExportScene scene = SmoSceneBuilder.Build(sourceDocument, options);
    Check(scene.Meshes.Count > 0, "scene contains meshes");
    Check(scene.MeshPlacements.Count >= scene.Meshes.Count,
        "scene separates physical meshes from placements");
    Check(scene.Meshes.All(mesh => mesh.Colors.Length == 0 ||
        mesh.Colors.Any(color => color.X > 0 || color.Y > 0 || color.Z > 0)),
        "COLOR_0 is omitted for all-zero diffuse placeholders");
    Check(scene.Meshes.All(mesh =>
            (mesh.MaterialColor.W >= 1f &&
             mesh.Colors.All(color => color.W >= 1f)) ||
            mesh.UsesAlphaBlend),
        "explicit material/COLOR_0 alpha enables the transparent pass");
    if (sourceName.Equals("Alfea03.smo", StringComparison.OrdinalIgnoreCase))
    {
        TestAlfea03LevelExports(sourceDocument, contentProfile, options, directory);
        Console.WriteLine($"PASS: {checks} assertions; Alfea03 level export");
        return 0;
    }
    SmoExportTexture[] textures = scene.Meshes
        .SelectMany(mesh => new[] { mesh.Texture, mesh.EffectTexture })
        .Where(texture => texture is not null)
        .Cast<SmoExportTexture>()
        .DistinctBy(texture => texture.ObjectIndex)
        .ToArray();
    foreach (SmoExportTexture texture in textures)
    {
        bool hasOpacityMask = texture.OpacityMaskPngBytes is not null;
        Check(PngColorType(texture.PngBytes) == (hasOpacityMask ? 6 : 2),
            $"texture [{texture.ObjectIndex}] uses RGB unless source alpha is present");
        if (texture.OpacityMaskPngBytes is byte[] opacityMask)
        {
            Check(PngColorType(opacityMask) == 0,
                $"texture [{texture.ObjectIndex}] opacity mask is grayscale");
        }
        Check((texture.OpaqueRgbPngBytes is not null) == hasOpacityMask,
            $"texture [{texture.ObjectIndex}] only stores a distinct RGB variant when needed");
        if (texture.OpaqueRgbPngBytes is byte[] opaqueRgb)
        {
            Check(PngColorType(opaqueRgb) == 2,
                $"texture [{texture.ObjectIndex}] opaque variant is RGB");
        }
    }
    string glb = Path.Combine(directory, "sample.glb");
    string obj = Path.Combine(directory, "sample.obj");
    string fbx = Path.Combine(directory, "sample.fbx");
    GlbExporter.Export(scene, glb);
    ObjExporter.Export(scene, obj);
    FbxExporter.Export(scene, fbx);

    byte[] fbxBytes = File.ReadAllBytes(fbx);
    Check(fbxBytes.Length > 27, "native FBX is not empty");
    Check(fbxBytes.AsSpan(0, 20).SequenceEqual("Kaydara FBX Binary  "u8),
        "native FBX binary signature");

    byte[] bytes = File.ReadAllBytes(glb);
    Check(BinaryPrimitives.ReadUInt32LittleEndian(bytes) == 0x46546C67, "GLB magic");
    Check(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) == 2, "GLB version 2");
    Check(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8)) == bytes.Length, "GLB length");
    int jsonLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12)));
    Check(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16)) == 0x4E4F534A, "JSON chunk");
    using JsonDocument json = JsonDocument.Parse(bytes.AsMemory(20, jsonLength));
    JsonElement gltf = json.RootElement;
    Check(gltf.GetProperty("asset").GetProperty("version").GetString() == "2.0", "glTF version");
    JsonElement gltfNodes = gltf.GetProperty("nodes");
    JsonElement[] meshNodes = gltfNodes.EnumerateArray().Where(node => node.TryGetProperty("mesh", out _)).ToArray();
    Check(meshNodes.Length == scene.MeshPlacements.Count, "GLB has one node per mesh placement");
    var gltfMeshByVariant = new Dictionary<SmoExportMeshKey, int>();
    for (int i = 0; i < meshNodes.Length; i++)
        gltfMeshByVariant[scene.MeshPlacements[i].EffectiveMeshKey] = meshNodes[i].GetProperty("mesh").GetInt32();
    JsonElement gltfMaterials = gltf.GetProperty("materials");
    JsonElement MaterialFor(SmoExportMesh mesh) => gltfMaterials[gltf.GetProperty("meshes")[gltfMeshByVariant[mesh.VariantKey]]
        .GetProperty("primitives")[0].GetProperty("material").GetInt32()];
    foreach (SmoExportMesh mesh in scene.Meshes)
    {
        JsonElement material = MaterialFor(mesh);
        bool hasExplicitAlpha = mesh.MaterialColor.W < 1f ||
                                mesh.Colors.Any(color => color.W < 1f);
        if (hasExplicitAlpha)
        {
            Check(material.TryGetProperty(
                      "alphaMode", out JsonElement alphaMode) &&
                  alphaMode.GetString() == "BLEND",
                $"mesh [{mesh.ObjectIndex}] explicit alpha has GLB BLEND mode");
        }
        if (mesh.Texture is not null)
        {
            JsonElement pbr = material
                .GetProperty("pbrMetallicRoughness");
            int textureIndex = pbr.GetProperty("baseColorTexture")
                .GetProperty("index").GetInt32();
            int imageIndex = gltf.GetProperty("textures")[textureIndex]
                .GetProperty("source").GetInt32();
            byte expectedColorType = mesh.UsesAlphaBlend
                ? PngColorType(mesh.Texture.PngBytes)
                : (byte)2;
            Check(EmbeddedPngColorType(bytes, gltf, imageIndex, jsonLength) ==
                  expectedColorType,
                $"mesh [{mesh.ObjectIndex}] GLB uses the correct alpha texture variant");
        }
        if (mesh.EffectTexture is not null)
        {
            int textureIndex = material
                .GetProperty("emissiveTexture").GetProperty("index").GetInt32();
            int imageIndex = gltf.GetProperty("textures")[textureIndex]
                .GetProperty("source").GetInt32();
            Check(EmbeddedPngColorType(bytes, gltf, imageIndex, jsonLength) == 2,
                $"mesh [{mesh.ObjectIndex}] GLB emissive texture ignores service alpha");
        }
    }
    var expectedImageVariants = new HashSet<(int ObjectIndex, bool OpaqueRgb)>();
    foreach (SmoExportMesh mesh in scene.Meshes)
    {
        if (mesh.Texture is not null)
        {
            bool opaqueRgb = !mesh.UsesAlphaBlend &&
                             mesh.Texture.OpacityMaskPngBytes is not null &&
                             mesh.Texture.OpaqueRgbPngBytes is not null;
            expectedImageVariants.Add((mesh.Texture.ObjectIndex, opaqueRgb));
        }
        if (mesh.EffectTexture is not null)
        {
            bool opaqueRgb = mesh.EffectTexture.OpacityMaskPngBytes is not null &&
                             mesh.EffectTexture.OpaqueRgbPngBytes is not null;
            expectedImageVariants.Add((mesh.EffectTexture.ObjectIndex, opaqueRgb));
        }
    }
    int imageCount = gltf.TryGetProperty("images", out JsonElement gltfImages)
        ? gltfImages.GetArrayLength()
        : 0;
    Check(imageCount == expectedImageVariants.Count,
        "GLB caches only distinct RGB/RGBA texture variants");
    int[] gltfMeshReferences = meshNodes
        .Select(node => node.GetProperty("mesh").GetInt32()).ToArray();
    Check(gltfMeshReferences.Distinct().Count() == gltf.GetProperty("meshes").GetArrayLength(),
        "Every written GLB mesh is referenced by a placement");
    Check(gltfNodes.GetArrayLength() >= scene.Nodes.Count + scene.MeshPlacements.Count,
        "node count includes source nodes, placements and optional palette clones");
    int?[] nodeParents = BuildNodeParents(gltfNodes, out bool validNodeHierarchy);
    Check(validNodeHierarchy, "glTF node hierarchy indices and parents");

    bool uniqueSkinJoints = true;
    bool validSkeletonRoots = true;
    int gltfSkinCount = 0;
    if (gltf.TryGetProperty("skins", out JsonElement gltfSkins))
    {
        gltfSkinCount = gltfSkins.GetArrayLength();
        foreach (JsonElement skin in gltfSkins.EnumerateArray())
        {
            int[] joints = skin.GetProperty("joints").EnumerateArray()
                .Select(value => value.GetInt32()).ToArray();
            uniqueSkinJoints &= joints.Distinct().Count() == joints.Length;
            if (skin.TryGetProperty("skeleton", out JsonElement skeleton))
            {
                int rootNode = skeleton.GetInt32();
                validSkeletonRoots &= joints.All(joint =>
                    IsAncestor(rootNode, joint, nodeParents));
            }
        }
    }
    Check(gltfSkinCount == scene.Skins.Count(skin => skin.JointObjectIndices.Count > 0),
        "non-empty skin count");
    Check(uniqueSkinJoints, "skin joints are unique within every skin");
    Check(validSkeletonRoots, "skin skeleton is a common ancestor when present");

    bool uniqueAnimationTargets = true;
    bool animationViewsHaveNoTarget = true;
    if (gltf.TryGetProperty("animations", out JsonElement gltfAnimations))
    {
        JsonElement accessors = gltf.GetProperty("accessors");
        JsonElement bufferViews = gltf.GetProperty("bufferViews");
        foreach (JsonElement animation in gltfAnimations.EnumerateArray())
        {
            var targets = new HashSet<(int Node, string Path)>();
            foreach (JsonElement channel in animation.GetProperty("channels").EnumerateArray())
            {
                JsonElement target = channel.GetProperty("target");
                uniqueAnimationTargets &= targets.Add((
                    target.GetProperty("node").GetInt32(),
                    target.GetProperty("path").GetString() ?? string.Empty));
            }
            foreach (JsonElement sampler in animation.GetProperty("samplers").EnumerateArray())
            {
                animationViewsHaveNoTarget &= AccessorViewHasNoTarget(
                    accessors, bufferViews, sampler.GetProperty("input").GetInt32());
                animationViewsHaveNoTarget &= AccessorViewHasNoTarget(
                    accessors, bufferViews, sampler.GetProperty("output").GetInt32());
            }
        }
    }
    Check(uniqueAnimationTargets, "animation node/path targets are unique within each clip");
    Check(animationViewsHaveNoTarget, "animation accessor bufferViews have no GPU target");
    Check(scene.Meshes.Where(mesh => mesh.SkinObjectIndex is not null).All(mesh =>
        mesh.BlendWeights.Length == mesh.Positions.Length &&
        mesh.JointIndices.Length == mesh.Positions.Length), "skinned vertex attributes");
    string objText = File.ReadAllText(obj);
    string mtlText = File.ReadAllText(Path.ChangeExtension(obj, ".mtl"));
    Check(objText.Contains("mtllib sample.mtl"), "OBJ material library");
    Check(objText.Split('\n').Count(line => line.StartsWith("o ")) ==
          scene.MeshPlacements.Count, "OBJ expands every placement");
    Check(objText.Contains("\nf "), "OBJ faces");
    string[] usedMaterials = objText.Split('\n').Where(line => line.StartsWith("usemtl ", StringComparison.Ordinal))
        .Select(line => line["usemtl ".Length..].TrimEnd('\r')).ToArray();
    Check(usedMaterials.Length == scene.MeshPlacements.Count, "OBJ material assignment for every placement");
    var objMaterialByVariant = scene.MeshPlacements.Zip(usedMaterials).GroupBy(pair => pair.First.EffectiveMeshKey)
        .ToDictionary(group => group.Key, group => group.Select(pair => pair.Second).Distinct().Single());
    foreach (SmoExportMesh mesh in scene.Meshes)
    {
        string materialBlock = GetNamedMaterialBlock(mtlText, objMaterialByVariant[mesh.VariantKey]);
        float vertexAlpha = mesh.Colors.Length == mesh.Positions.Length &&
                            mesh.Colors.Length > 0
            ? mesh.Colors[0].W
            : 1f;
        float expectedOpacity = mesh.UsesAlphaBlend
            ? mesh.MaterialColor.W * vertexAlpha
            : 1f;
        Check(materialBlock.Split('\n').Contains(
                FormattableString.Invariant($"d {expectedOpacity:R}")),
            $"OBJ material [{mesh.ObjectIndex}] writes its scalar opacity");
        string? opacityMap = materialBlock.Split('\n')
            .SingleOrDefault(line => line.StartsWith("map_d ", StringComparison.Ordinal));
        bool expectsOpacityMap = mesh.UsesAlphaBlend &&
                                 mesh.Texture?.OpacityMaskPngBytes is not null;
        Check((opacityMap is not null) == expectsOpacityMap,
            $"OBJ material [{mesh.ObjectIndex}] emits only the required opacity map");
        if (mesh.Texture is not null)
        {
            string colorMap = materialBlock.Split('\n')
                .Single(line => line.StartsWith("map_Kd ", StringComparison.Ordinal));
            string colorFile = colorMap["map_Kd ".Length..];
            Check(PngColorType(File.ReadAllBytes(Path.Combine(directory, colorFile))) == 2,
                $"OBJ material [{mesh.ObjectIndex}] map_Kd is RGB");
        }
        if (opacityMap is not null)
        {
            string opacityFile = opacityMap["map_d ".Length..];
            Check(opacityFile.EndsWith("_opacity.png", StringComparison.Ordinal),
                $"OBJ material [{mesh.ObjectIndex}] does not reuse its color atlas as map_d");
            Check(PngColorType(File.ReadAllBytes(Path.Combine(directory, opacityFile))) == 0,
                $"OBJ material [{mesh.ObjectIndex}] map_d is grayscale");
        }
    }
    TestUnsupportedAlphaCases(scene, directory);

    if (sourceName.Equals("knutBoss.smo", StringComparison.OrdinalIgnoreCase))
    {
        SmoExportMesh shield = scene.Meshes.Single(mesh => mesh.ObjectIndex == 13);
        SmoExportMesh body = scene.Meshes.Single(mesh => mesh.ObjectIndex == 28);
        Check(shield.Texture?.Name == "gr_01", "knutBoss shield texture");
        Check(shield.UsesAlphaBlend, "knutBoss shield alpha-blend state");
        Check(!body.UsesAlphaBlend, "knutBoss body remains opaque");
        JsonElement shieldMaterial = MaterialFor(shield);
        Check(shieldMaterial.GetProperty("alphaMode").GetString() == "BLEND",
            "knutBoss GLB shield alphaMode");
        string shieldMaterialBlock = GetNamedMaterialBlock(mtlText, objMaterialByVariant[shield.VariantKey]);
        Check(shieldMaterialBlock.Contains(
                $"map_d sample_texture_{shield.Texture!.ObjectIndex}_opacity.png"),
            "knutBoss OBJ uses the separate shield opacity map");
    }
    else if (sourceName.Equals("knut.smo", StringComparison.OrdinalIgnoreCase))
    {
        SmoExportMesh glasses = scene.Meshes.Single(mesh => mesh.ObjectIndex == 6);
        Check(glasses.Texture is null, "Knut glasses stay untextured");
        Check(glasses.MaterialColor.X == 0 && glasses.MaterialColor.Y == 0 &&
              glasses.MaterialColor.Z == 0, "Knut glasses export as black");
        Check(glasses.ParentNodeObjectIndex == 2,
            "Knut glasses attach to animated render node");
        Check(scene.Nodes.Any(node => node.ObjectIndex == 2 &&
              node.Name == "Knut_TEMP_glasses"),
            "Knut animated render node is exported");
        Check(scene.Animations.SelectMany(animation => animation.Tracks)
              .Any(track => track.NodeObjectIndex == 2),
            "Knut rigid animation track is exported");

        int parentNode = scene.Nodes.ToList().FindIndex(node => node.ObjectIndex == 2);
        int glassesMesh = gltfMeshByVariant[glasses.VariantKey];
        int glassesNode = FindMeshNode(gltfNodes, glassesMesh);
        Check(glassesNode >= 0, "Knut GLB glasses mesh node exists");
        Check(gltfNodes[parentNode]
              .GetProperty("children").EnumerateArray()
              .Any(child => child.GetInt32() == glassesNode),
            "Knut GLB glasses node is parented to render node");
    }
    else if (sourceName.Equals("Spirit.smo", StringComparison.OrdinalIgnoreCase))
    {
        SmoExportMesh[] compactSkins = scene.Meshes
            .Where(mesh => mesh.VertexFormat == 0x093E)
            .ToArray();
        Check(compactSkins.Length > 0, "Spirit compact skin meshes");
        Check(compactSkins.All(mesh =>
              mesh.BlendWeights.Length == mesh.Positions.Length &&
              mesh.JointIndices.Length == mesh.Positions.Length),
            "Spirit compact skin attributes are exported");
    }
    else if (sourceName.Equals("Icy.smo", StringComparison.OrdinalIgnoreCase))
    {
        SmoExportMesh translucent = scene.Meshes.Single(mesh =>
            mesh.MaterialColor.W is > 0f and < 1f);
        Check(translucent.UsesAlphaBlend,
            "Icy half-alpha material enables blending");
        Check(translucent.Texture is not null &&
              translucent.Texture.OpacityMaskPngBytes is null &&
              PngColorType(translucent.Texture.PngBytes) == 2,
            "Icy uses scalar material alpha with an opaque RGB texture");
        Check(MaterialFor(translucent).GetProperty("alphaMode").GetString() == "BLEND",
            "Icy half-alpha material keeps transparency in GLB");
    }
    else if (sourceName.Equals("bloomx.smo", StringComparison.OrdinalIgnoreCase))
    {
        foreach (int meshIndex in new[] { 103, 105 })
        {
            SmoExportMesh layered = scene.Meshes.Single(mesh => mesh.ObjectIndex == meshIndex);
            Check(layered.Texture?.Name == "bloom_xc",
                $"bloomx [{meshIndex}] base texture");
            Check(layered.MaterialDraw?.Passes.Count == 3 && scene.Warnings.Any(warning =>
                warning.StartsWith("MATERIAL_ANIMATION_NOT_EXPORTED:", StringComparison.Ordinal)),
                $"bloomx [{meshIndex}] retains all source passes and reports the animated effect limit");
            Check(MaterialFor(layered).GetProperty("pbrMetallicRoughness").TryGetProperty("baseColorTexture", out _),
                $"bloomx [{meshIndex}] GLB writes the captured base pass texture");
        }
    }

    Console.WriteLine($"PASS: {checks} assertions; meshes={scene.Meshes.Count}; GLB={bytes.Length} bytes");
    return 0;
}
finally
{
    Directory.Delete(directory, true);
}

void TestAlfea03LevelExports(
    SmoDocument document,
    SmoExportContentProfile profile,
    SmoExportOptions baseOptions,
    string outputDirectory)
{
    Check(profile.Kind == SmoExportContentKind.Level,
        "Alfea03 is automatically classified as a level");
    SmoExportScene instanced = SmoSceneBuilder.Build(
        document,
        baseOptions with { SceneMode = SmoExportSceneMode.LevelWithInstances });
    Check(instanced.Meshes.Select(mesh => mesh.ObjectIndex).Distinct().Count() == 510, "Alfea03 physical mesh count");
    Check(instanced.MeshPlacements.Count == 1268,
        "Alfea03 assembled placement count");
    Check(instanced.MeshPlacements.Count(item => item.IsSharedInstance) == 758,
        "Alfea03 shared placement count");

    string instancedGlb = Path.Combine(outputDirectory, "alfea03-instanced.glb");
    GlbExporter.Export(instanced, instancedGlb);
    using JsonDocument instancedJson = ReadGlbJson(instancedGlb);
    JsonElement instancedRoot = instancedJson.RootElement;
    int[] instancedMeshReferences = instancedRoot.GetProperty("nodes")
        .EnumerateArray()
        .Where(node => node.TryGetProperty("mesh", out _))
        .Select(node => node.GetProperty("mesh").GetInt32()).ToArray();
    Check(instancedMeshReferences.Length == instanced.MeshPlacements.Count &&
          instancedMeshReferences.Distinct().Count() == instancedRoot.GetProperty("meshes").GetArrayLength() &&
          instancedMeshReferences.Distinct().Count() < instancedMeshReferences.Length,
        "Alfea03 GLB keeps links instead of duplicating mesh buffers");

    SmoExportScene levelOnly = SmoSceneBuilder.Build(
        document,
        baseOptions with { SceneMode = SmoExportSceneMode.LevelOnly });
    Check(levelOnly.MeshPlacements.Count == levelOnly.Meshes.Count &&
          levelOnly.MeshPlacements.All(item => !item.IsSharedInstance),
        "Alfea03 level-only mode excludes reference-only placements");

    SmoExportScene baked = SmoSceneBuilder.Build(
        document,
        baseOptions with { SceneMode = SmoExportSceneMode.LevelWithBakedObjects });
    string bakedGlb = Path.Combine(outputDirectory, "alfea03-baked.glb");
    GlbExporter.Export(baked, bakedGlb);
    using JsonDocument bakedJson = ReadGlbJson(bakedGlb);
    JsonElement bakedRoot = bakedJson.RootElement;
    int[] bakedMeshReferences = bakedRoot.GetProperty("nodes").EnumerateArray()
        .Where(node => node.TryGetProperty("mesh", out _))
        .Select(node => node.GetProperty("mesh").GetInt32()).ToArray();
    Check(bakedRoot.GetProperty("meshes").GetArrayLength() == baked.MeshPlacements.Count &&
          bakedMeshReferences.Distinct().Count() == baked.MeshPlacements.Count,
        "Alfea03 baked GLB gives every placement independent geometry");

    int[] selected = profile.Elements.Take(2)
        .Select(item => item.MeshObjectIndex).ToArray();
    SmoExportScene selectedScene = SmoSceneBuilder.Build(
        document,
        baseOptions with
        {
            SceneMode = SmoExportSceneMode.SeparateMeshes,
            SelectedMeshObjectIndices = selected.ToHashSet()
        });
    Check(selectedScene.Meshes.Select(mesh => mesh.ObjectIndex).Distinct().Order().SequenceEqual(selected.Order()),
        "Alfea03 separate mode keeps selected physical meshes only");
    SmoExportScene single = SmoExportSceneSplitter.CreateSingleMeshScene(
        selectedScene, selectedScene.Meshes.First(mesh => mesh.ObjectIndex == selected[0]).VariantKey);
    Check(single.Meshes.Count == 1 && single.MeshPlacements.Count == 1 &&
          single.MeshPlacements[0].WorldMatrix == Matrix4x4.Identity,
        "separate mesh file uses one reusable local-space asset");

    SmoExportScene geometryOnly = SmoSceneBuilder.Build(
        document,
        new SmoExportOptions(
            Resources: SmoExportResourceTypes.Meshes,
            SceneMode: SmoExportSceneMode.LevelWithInstances));
    string fbx = Path.Combine(outputDirectory, "alfea03-instanced.fbx");
    FbxExporter.Export(geometryOnly, fbx);
    byte[] fbxBytes = File.ReadAllBytes(fbx);
    Check(fbxBytes.AsSpan(0, 20).SequenceEqual("Kaydara FBX Binary  "u8),
        "Alfea03 instanced FBX is written by the native bridge");
    SmoExportScene bakedGeometry = SmoSceneBuilder.Build(
        document,
        new SmoExportOptions(
            Resources: SmoExportResourceTypes.Meshes,
            SceneMode: SmoExportSceneMode.LevelWithBakedObjects));
    string bakedFbx = Path.Combine(outputDirectory, "alfea03-baked.fbx");
    FbxExporter.Export(bakedGeometry, bakedFbx);
    Check(new FileInfo(bakedFbx).Length > new FileInfo(fbx).Length,
        "FBX instance mode serializes less geometry than baked mode");

    SmoExportElementInfo family = profile.Elements.First(item =>
        item.IsInstancedFamily);
    SmoExportMesh[] familyMeshes = geometryOnly.Meshes.Where(mesh => mesh.ObjectIndex == family.MeshObjectIndex).ToArray();
    SmoExportMeshPlacement[] familyPlacements = geometryOnly.MeshPlacements
        .Where(item => item.MeshObjectIndex == family.MeshObjectIndex).ToArray();
    SmoExportScene objFamily = geometryOnly with
    {
        Meshes = familyMeshes,
        MeshPlacements = familyPlacements
    };
    string obj = Path.Combine(outputDirectory, "alfea03-family.obj");
    ObjExporter.Export(objFamily, obj);
    string objText = File.ReadAllText(obj);
    Check(objText.Contains("OBJ has no mesh instancing", StringComparison.Ordinal) &&
          objText.Split('\n').Count(line => line.StartsWith("o ")) ==
          familyPlacements.Length,
        "OBJ explicitly expands a shared level family");
}

JsonDocument ReadGlbJson(string path)
{
    byte[] bytes = File.ReadAllBytes(path);
    int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(
        bytes.AsSpan(12)));
    return JsonDocument.Parse(bytes.AsMemory(20, length));
}

void Check(bool condition, string description)
{
    checks++;
    if (!condition) throw new InvalidOperationException("FAIL: " + description);
}

byte PngColorType(ReadOnlySpan<byte> png)
{
    if (png.Length < 26 ||
        !png[..8].SequenceEqual(
            new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
    {
        throw new InvalidDataException("Expected a PNG image.");
    }
    return png[25];
}

byte EmbeddedPngColorType(
    byte[] glb,
    JsonElement root,
    int imageIndex,
    int jsonChunkLength)
{
    JsonElement image = root.GetProperty("images")[imageIndex];
    JsonElement view = root.GetProperty("bufferViews")[
        image.GetProperty("bufferView").GetInt32()];
    int byteOffset = view.TryGetProperty("byteOffset", out JsonElement offset)
        ? offset.GetInt32()
        : 0;
    int byteLength = view.GetProperty("byteLength").GetInt32();
    int binaryDataOffset = checked(28 + jsonChunkLength);
    return PngColorType(glb.AsSpan(
        checked(binaryDataOffset + byteOffset), byteLength));
}

string GetNamedMaterialBlock(string mtl, string name)
{
    string normalized = mtl.Replace("\r", string.Empty, StringComparison.Ordinal);
    string marker = $"newmtl {name}\n";
    int start = normalized.IndexOf(marker, StringComparison.Ordinal);
    if (start < 0)
        throw new InvalidOperationException($"Missing OBJ material {name}.");
    int end = normalized.IndexOf("\nnewmtl ", start + marker.Length,
        StringComparison.Ordinal);
    return end >= 0 ? normalized[start..end] : normalized[start..];
}

void TestUnsupportedAlphaCases(SmoExportScene scene, string outputDirectory)
{
    SmoExportMesh source = scene.Meshes.First(mesh => mesh.Positions.Length >= 2);

    Vector4[] varyingAlpha = Enumerable.Repeat(Vector4.One, source.Positions.Length).ToArray();
    varyingAlpha[0] = new Vector4(1f, 1f, 1f, 0.5f);
    SmoExportMesh varyingVertexMesh = source with
    {
        Colors = varyingAlpha,
        Texture = null,
        EffectTexture = null,
        MaterialColor = Vector4.One,
        UsesAlphaBlend = true
    };
    SmoExportMeshPlacement[] sourcePlacements = scene.MeshPlacements
        .Where(item => item.MeshObjectIndex == source.ObjectIndex).ToArray();
    SmoExportScene varyingVertexScene = scene with
    {
        Meshes = [varyingVertexMesh],
        MeshPlacements = sourcePlacements
    };
    ExpectThrows<InvalidDataException>(
        () => ObjExporter.Export(
            varyingVertexScene, Path.Combine(outputDirectory, "unsupported-alpha.obj")),
        "OBJ rejects varying COLOR_0 alpha");
    string varyingFbx = Path.Combine(outputDirectory, "vertex-alpha.fbx");
    FbxExporter.Export(varyingVertexScene, varyingFbx);
    Check(File.ReadAllBytes(varyingFbx).AsSpan(0, 20)
          .SequenceEqual("Kaydara FBX Binary  "u8),
        "FBX preserves COLOR_0 alpha through its vertex-color layer");

    var alphaTexture = new SmoExportTexture(
        -1, "synthetic alpha", 1, 1,
        [137, 80, 78, 71, 13, 10, 26, 10],
        [137, 80, 78, 71, 13, 10, 26, 10]);
    SmoExportMesh compoundedAlphaMesh = source with
    {
        Colors = [],
        Texture = alphaTexture,
        EffectTexture = null,
        MaterialColor = new Vector4(1f, 1f, 1f, 0.5f),
        UsesAlphaBlend = true
    };
    ExpectThrows<InvalidDataException>(
        () => FbxExporter.Export(
            scene with
            {
                Meshes = [compoundedAlphaMesh],
                MeshPlacements = sourcePlacements
            },
            Path.Combine(outputDirectory, "compounded-alpha.fbx"),
            Path.Combine(outputDirectory, "missing-blender.exe")),
        "FBX rejects combined alpha with missing original pixels before invoking the native bridge");

    SmoExportMesh invalidAlphaMesh = source with
    {
        Colors = [],
        Texture = null,
        EffectTexture = null,
        MaterialColor = new Vector4(1f, 1f, 1f, float.NaN),
        UsesAlphaBlend = true
    };
    SmoExportScene invalidAlphaScene = scene with
    {
        Meshes = [invalidAlphaMesh],
        MeshPlacements = sourcePlacements
    };
    ExpectThrows<InvalidDataException>(
        () => ObjExporter.Export(
            invalidAlphaScene, Path.Combine(outputDirectory, "invalid-alpha.obj")),
        "OBJ rejects non-finite alpha before writing output");
    ExpectThrows<InvalidDataException>(
        () => FbxExporter.Export(
            invalidAlphaScene, Path.Combine(outputDirectory, "invalid-alpha.fbx"),
            Path.Combine(outputDirectory, "missing-blender.exe")),
        "FBX rejects non-finite alpha before invoking the native bridge");
}

void ExpectThrows<TException>(Action action, string description)
    where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        Check(true, description);
        return;
    }
    Check(false, description);
}

int?[] BuildNodeParents(JsonElement nodes, out bool valid)
{
    var parents = new int?[nodes.GetArrayLength()];
    valid = true;
    for (int parent = 0; parent < nodes.GetArrayLength(); parent++)
    {
        if (!nodes[parent].TryGetProperty("children", out JsonElement children))
            continue;
        foreach (JsonElement childValue in children.EnumerateArray())
        {
            int child = childValue.GetInt32();
            if ((uint)child >= (uint)parents.Length)
            {
                valid = false;
                continue;
            }
            if (parents[child] is int existing && existing != parent)
                valid = false;
            else
                parents[child] = parent;
        }
    }
    return parents;
}

bool IsAncestor(int ancestor, int node, IReadOnlyList<int?> parents)
{
    var visited = new HashSet<int>();
    while ((uint)node < (uint)parents.Count && visited.Add(node))
    {
        if (node == ancestor)
            return true;
        if (parents[node] is not int parent)
            return false;
        node = parent;
    }
    return false;
}

bool AccessorViewHasNoTarget(
    JsonElement accessors,
    JsonElement bufferViews,
    int accessorIndex)
{
    if ((uint)accessorIndex >= (uint)accessors.GetArrayLength() ||
        !accessors[accessorIndex].TryGetProperty("bufferView", out JsonElement viewValue))
    {
        return false;
    }
    int viewIndex = viewValue.GetInt32();
    return (uint)viewIndex < (uint)bufferViews.GetArrayLength() &&
           !bufferViews[viewIndex].TryGetProperty("target", out _);
}

int FindMeshNode(JsonElement nodes, int meshIndex)
{
    for (int index = 0; index < nodes.GetArrayLength(); index++)
    {
        if (nodes[index].TryGetProperty("mesh", out JsonElement mesh) &&
            mesh.GetInt32() == meshIndex)
        {
            return index;
        }
    }
    return -1;
}

int TestNativeFbxPathResolution()
{
    string root = Path.Combine(Path.GetTempPath(), "smo-native-fbx-path-tests-" + Guid.NewGuid().ToString("N"));
    string installation = Path.Combine(root, "Nonstandard Native FBX Location");
    string executable = Path.Combine(installation, NativeFbxBridge.ExecutableName);
    Directory.CreateDirectory(installation);
    File.WriteAllBytes(executable, [0]);
    string? previous = Environment.GetEnvironmentVariable(NativeFbxBridge.EnvironmentVariable);
    try
    {
        Check(NativeFbxBridge.ResolveExecutable(installation) == executable,
            "installation directory resolves native bridge");
        Check(NativeFbxBridge.ResolveExecutable(executable) == executable,
            "direct executable resolves");
        Check(NativeFbxBridge.ResolveExecutable($"\"{executable}\"") == executable,
            "quoted executable resolves");
        Environment.SetEnvironmentVariable(NativeFbxBridge.EnvironmentVariable, installation);
        Check(NativeFbxBridge.ResolveExecutable() == executable,
            "SMO_FBX_BRIDGE_PATH participates in automatic discovery");
        Console.WriteLine($"PASS: {checks} native FBX path assertions");
        return 0;
    }
    finally
    {
        Environment.SetEnvironmentVariable(NativeFbxBridge.EnvironmentVariable, previous);
        Directory.Delete(root, true);
    }
}
