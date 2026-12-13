using SmoExporter.Core;
using SmoViewer.Core;

if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine("Usage: smo-export <input.smo> [--output directory] [--glb] [--fbx] [--obj] [--pmx] [--animation clip.san]...");
    Console.WriteLine("Level modes: --level-only | --bake-instances | --preserve-instances | --mesh objectIndex ...");
    Console.WriteLine("Without format switches both GLB and OBJ are exported.");
    Console.WriteLine("--bake-vertex-colors [--bake-size 512] writes supported vertex-color materials as textures.");
    Console.WriteLine("--pmx exports an MMD model with source names and automatically bakes supported vertex colors.");
    return args.Length == 0 ? 2 : 0;
}

try
{
    return Run(args);
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

static int Run(string[] args)
{
    string input = Path.GetFullPath(args[0]);
    string outputDirectory = GetOption(args, "--output") is string requested
        ? Path.GetFullPath(requested)
        : Path.Combine(Path.GetDirectoryName(input)!, Path.GetFileNameWithoutExtension(input) + "_export");
    bool glb = args.Contains("--glb");
    bool obj = args.Contains("--obj");
    bool fbx = args.Contains("--fbx");
    bool pmx = args.Contains("--pmx");
    if (!glb && !obj && !fbx && !pmx) glb = obj = true;
    bool objOnly = obj && !glb && !fbx && !pmx;
    string[] requestedAnimations = GetOptions(args, "--animation")
        .Select(Path.GetFullPath).ToArray();
    int[] selectedMeshes = GetOptions(args, "--mesh")
        .Select(value => int.TryParse(value, out int index) && index >= 0
            ? index
            : throw new ArgumentException($"Invalid mesh object index: {value}"))
        .Distinct().ToArray();
    int requestedLevelModes = new[]
    {
        args.Contains("--level-only"),
        args.Contains("--bake-instances"),
        args.Contains("--preserve-instances"),
        selectedMeshes.Length > 0
    }.Count(value => value);
    if (requestedLevelModes > 1)
        throw new ArgumentException("Select only one level export mode.");
    SmoExportSceneMode sceneMode = selectedMeshes.Length > 0
        ? SmoExportSceneMode.SeparateMeshes
        : args.Contains("--level-only")
            ? SmoExportSceneMode.LevelOnly
            : args.Contains("--bake-instances")
                ? SmoExportSceneMode.LevelWithBakedObjects
                : args.Contains("--preserve-instances")
                    ? SmoExportSceneMode.LevelWithInstances
                    : SmoExportSceneMode.All;
    if (sceneMode == SmoExportSceneMode.LevelWithInstances && objOnly)
        throw new ArgumentException(
            "OBJ cannot preserve instances. Use GLB/FBX or --bake-instances.");
    string[] animations = glb || fbx ? requestedAnimations : [];
    SmoExportResourceTypes resources = objOnly
        ? SmoExportResourceTypes.Meshes |
          SmoExportResourceTypes.Materials |
          SmoExportResourceTypes.Textures
        : pmx && !glb && !fbx ? SmoExportResourceTypes.All & ~SmoExportResourceTypes.Animations
        : SmoExportResourceTypes.All;

    bool bakeVertexColors = args.Contains("--bake-vertex-colors");
    int? bakeSize = null;
    if (GetOption(args, "--bake-size") is { } size)
    {
        if (!(bakeVertexColors || pmx) || !int.TryParse(size, out int requestedSize) || requestedSize is < 16 or > 2048)
            throw new ArgumentException("--bake-size accepts an integer from 16 to 2048 with --bake-vertex-colors or --pmx.");
        bakeSize = requestedSize;
    }

    SmoDocument document = SmoDocument.Load(input);
    SmoExportContentProfile profile = SmoExportContentProfileAnalyzer.Analyze(document);
    SmoExportScene scene = SmoSceneBuilder.Build(
        document, new SmoExportOptions(
            AnimationPaths: animations,
            Resources: resources,
            SceneMode: sceneMode,
            SelectedMeshObjectIndices: selectedMeshes.ToHashSet())
        {
            BakeVertexColors = bakeVertexColors,
            BakedTextureSize = bakeSize
        });
    SmoExportFormat formats = (glb ? SmoExportFormat.Glb : 0) |
        (fbx ? SmoExportFormat.Fbx : 0) | (obj ? SmoExportFormat.Obj : 0) | (pmx ? SmoExportFormat.Pmx : 0);
    var results = SmoExportFiles.Write(scene, outputDirectory, formats, pmxTextureBakeSize: bakeSize);
    if (pmx && !(glb || fbx) && requestedAnimations.Length > 0)
        Console.Error.WriteLine("warning: PMX_MODEL_ONLY: SAN clips are exported with GLB or FBX.");
    foreach (var result in results)
    {
        if (result.Error is null)
        {
            Console.WriteLine($"{result.Format.ToString().ToUpperInvariant()}: {result.Path}");
            foreach (string note in result.Notes)
                Console.WriteLine(note);
        }
        else
            Console.Error.WriteLine($"Failed {result.Path}: {result.Error}");
    }
    Console.WriteLine($"Detected: {profile.Kind} ({profile.Reason})");
    var warnings = results.SelectMany(result => result.Warnings).Distinct().ToArray();
    Console.WriteLine($"Meshes: {scene.Meshes.Count}; placements: " +
                      $"{scene.MeshPlacements.Count}; warnings: {warnings.Length}");
    foreach (string warning in warnings)
        Console.Error.WriteLine($"warning: {warning}");
    return scene.Meshes.Count == 0 || results.Any(result => result.Error is not null) ? 1 : 0;
}

static IEnumerable<string> GetOptions(string[] values, string name)
{
    for (int index = 0; index < values.Length; index++)
        if (values[index].Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            if (index == values.Length - 1)
                throw new ArgumentException($"Missing value after {name}.");
            yield return values[index + 1];
        }
}

static string? GetOption(string[] values, string name)
{
    int index = Array.IndexOf(values, name);
    if (index < 0) return null;
    if (index == values.Length - 1)
        throw new ArgumentException($"Missing value after {name}.");
    return values[index + 1];
}
