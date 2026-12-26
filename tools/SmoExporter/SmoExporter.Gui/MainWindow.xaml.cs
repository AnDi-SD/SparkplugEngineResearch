using System.IO;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SmoExporter.Core;
using SmoViewer.Core;

namespace SmoExporter.Gui;

public partial class MainWindow : Window
{
    private string? _sourcePath;
    private string? _outputDirectory;
    private string? _blenderPath;
    private string? _configuredBlenderPath;
    private string _language = "system";
    private bool _busy;
    private bool _resourceUiReady;
    private bool _updatingResourceTypes;
    private bool _updatingAnimationGroups;
    private bool _updatingContentMode;
    private SmoExportContentProfile? _contentProfile;
    private readonly ObservableCollection<AnimationChoice> _animations = [];
    private readonly ObservableCollection<LevelElementChoice> _levelElements = [];
    private readonly List<LevelElementChoice> _allLevelElements = [];
    private readonly Dictionary<string, HashSet<string>> _animationGroupsByPath =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _enabledAnimationGroups =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly string SettingsPath = Path.Combine(
        GetLocalApplicationDataPath(),
        "SparkplugEngineResearch", "SmoExporter", "settings.json");

    private static string GetLocalApplicationDataPath()
    {
        string? configured = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        return string.IsNullOrWhiteSpace(configured)
            ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            : Path.GetFullPath(configured);
    }

    public MainWindow()
    {
        InitializeComponent();
        ExporterSettings? settings = LoadSettings();
        _language = settings?.Language is "en" or "ru" ? settings.Language : "system";
        LanguageBox.SelectedIndex = _language == "ru" ? 1 : _language == "en" ? 2 : 0;
        ExportText.Apply(Resources, _language);
        _resourceUiReady = true;
        SetSelectedResourceTypes(SmoExportResourceTypes.All);
        AnimationList.ItemsSource = _animations;
        LevelElementList.ItemsSource = _levelElements;
        _configuredBlenderPath = settings?.FbxBridgePath ?? settings?.BlenderPath;
        BlenderPathTextBox.Text = _configuredBlenderPath ?? string.Empty;
        CheckBlenderAvailability(writeLog: true);
        AddLog(L("Started"));
        Loaded += OpenStartupModel;
    }

    private static string L(string key, params object?[] values) => ExportText.Get(key, values);

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_resourceUiReady || LanguageBox.SelectedItem is not ComboBoxItem { Tag: string language })
            return;
        _language = language;
        ExportText.Apply(Resources, _language);
        CheckBlenderAvailability(writeLog: false);
        if (_contentProfile is { } profile)
        {
            UpdateAutomaticProfileLabel(profile);
            StatusText.Text = L("OpenedSummary", Path.GetFileName(_sourcePath), GetContentKindDisplayName(profile.Kind),
                profile.PhysicalMeshCount, profile.PlacementCount);
            UpdateLevelProfileText();
            UpdateLevelModeUi();
            LevelElementList.Items.Refresh();
        }
        else
        {
            ModelPathText.Text = L("NoModel");
            OutputPathTextBox.Text = _outputDirectory ?? L("NoOutput");
            StatusText.Text = L("ChooseSource");
        }
        SaveSettings();
    }

    private void Model_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = GetDroppedModel(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void Model_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (GetDroppedModel(e) is { } file)
            await OpenModelAsync(file);
    }

    private string? GetDroppedModel(DragEventArgs e) => !_busy &&
        e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files &&
        Path.GetExtension(files[0]).Equals(".smo", StringComparison.OrdinalIgnoreCase) ? files[0] : null;

    private void OpenOutput_Click(object sender, RoutedEventArgs e)
    {
        if (_outputDirectory is not { } directory || !Directory.Exists(directory))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            StatusText.Text = L("OpenOutputError", exception.Message);
        }
    }

    private async void OpenStartupModel(object sender, RoutedEventArgs e)
    {
        Loaded -= OpenStartupModel;
        string[] arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
        string? path = arguments.FirstOrDefault(argument => argument.EndsWith(".smo", StringComparison.OrdinalIgnoreCase));
        if (path is not null)
            await OpenModelAsync(path, GetOption(arguments, "--viewer-animation-list"));
    }

    private async void SelectModel_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L("ChooseModel"),
            Filter = L("ModelFilter"),
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        await OpenModelAsync(dialog.FileName);
    }

    private async Task OpenModelAsync(string path, string? viewerAnimationList = null)
    {
        if (_busy)
            return;

        SetBusy(true);
        StatusText.Text = L("ReadingModel");
        try
        {
            string fullPath = Path.GetFullPath(path);
            var profile = await Task.Run(() =>
            {
                SmoDocument document = SmoDocument.Load(fullPath);
                if (document.Diagnostics.FirstOrDefault(item => item.Severity == SmoDiagnosticSeverity.Error) is { } error)
                    throw new InvalidDataException(error.Message);
                return SmoExportContentProfileAnalyzer.Analyze(document);
            });
            ApplyOpenedModel(fullPath, profile);
            if (GetEffectiveContentKind() == SmoExportContentKind.Character)
            {
                if (viewerAnimationList is null)
                {
                    DiscoverAnimations();
                    AddLog(L("NearbyCount", _animations.Count));
                }
                else
                    LoadViewerAnimations(viewerAnimationList);
            }
            else if (viewerAnimationList is not null)
            {
                DeleteTemporaryViewerManifest(viewerAnimationList);
                AddLog(L("ViewerLevel"));
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or SmoFormatException or
            UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            StatusText.Text = L("OpenError") + exception.Message;
            AddLog(StatusText.Text);
            LogPanel.IsExpanded = true;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ApplyOpenedModel(string path, SmoExportContentProfile profile)
    {
        _sourcePath = path;
        _contentProfile = profile;
        _updatingContentMode = true;
        try
        {
            UpdateAutomaticProfileLabel(profile);
            ContentModeComboBox.SelectedIndex = 0;
        }
        finally
        {
            _updatingContentMode = false;
        }
        _outputDirectory = Path.Combine(
            Path.GetDirectoryName(_sourcePath)!,
            Path.GetFileNameWithoutExtension(_sourcePath) + "_export");
        ModelPathText.Text = _sourcePath;
        OutputPathTextBox.Text = _outputDirectory;
        StatusText.Text = L("OpenedSummary", Path.GetFileName(path), GetContentKindDisplayName(profile.Kind),
            profile.PhysicalMeshCount, profile.PlacementCount);
        UpdateOutputButton();
        ResetButton.IsEnabled = true;
        SetSelectedResourceTypes(SmoExportResourceTypes.All);
        ResetAnimationCatalog();
        ApplyContentProfile(resetLevelState: true);
        AddLog(L("OpenedFile", _sourcePath));
        AddLog(StatusText.Text);
        UpdateExportAvailability();
    }

    private void UpdateAutomaticProfileLabel(SmoExportContentProfile profile) =>
        AutoContentModeItem.Content = L("AutomaticProfile", GetContentKindDisplayName(profile.Kind));

    private void UpdateOutputButton() => OpenOutputButton.IsEnabled = !_busy && Directory.Exists(_outputDirectory);

    private void LoadViewerAnimations(string manifestPath)
    {
        try
        {
            string manifest = File.ReadAllText(manifestPath);
            int declaredCount;
            string manifestKind;
            if (manifest.TrimStart().StartsWith('{'))
            {
                SmoAnimationCatalogManifest catalog =
                    JsonSerializer.Deserialize<SmoAnimationCatalogManifest>(
                        manifest,
                        new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        }) ?? throw new InvalidDataException(
                            L("ViewerEmpty"));
                if (catalog.Version != SmoAnimationCatalogManifest.CurrentVersion)
                {
                    throw new InvalidDataException(
                        L("ViewerVersion", catalog.Version));
                }

                IReadOnlyList<SmoAnimationCatalogEntry> entries =
                    catalog.Animations ?? throw new InvalidDataException(
                        L("ViewerNoAnimations"));
                declaredCount = entries.Count;
                manifestKind = L("ViewerJson", catalog.Version);
                foreach (SmoAnimationCatalogEntry entry in entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.Path) || !File.Exists(entry.Path))
                        continue;
                    string display = string.IsNullOrWhiteSpace(entry.Display)
                        ? Path.GetFileNameWithoutExtension(entry.Path)
                        : entry.Display;
                    string[] groups = (entry.Groups ?? [])
                        .Where(group => !string.IsNullOrWhiteSpace(group))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    MergeAnimationCatalogItem(
                        entry.Path,
                        display,
                        groups.Length > 0 ? groups : ["SmoViewer"],
                        selected: false);
                }
                RefreshAnimationList();
            }
            else
            {
                string[] paths = File.ReadAllLines(manifestPath)
                    .Where(path => !string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    .ToArray();
                declaredCount = paths.Length;
                manifestKind = L("ViewerLegacy");
                AddAnimationPaths(paths);
                RefreshAnimationList();
            }

            AnimationSourceText.Text = L("ViewerCount", _animations.Count);
            StatusText.Text += L("ViewerStatus", _animations.Count);
            AddLog(L("ViewerLoaded", manifestKind, _animations.Count, declaredCount));
        }
        catch (Exception exception)
        {
            StatusText.Text += L("ViewerWarning");
            AddLog(L("ViewerReadError", exception.Message));
        }
        finally
        {
            DeleteTemporaryViewerManifest(manifestPath);
        }
    }

    private static void DeleteTemporaryViewerManifest(string path)
    {
        const string prefix = "smoviewer-animations-";
        try
        {
            string fullPath = Path.GetFullPath(path);
            string name = Path.GetFileNameWithoutExtension(fullPath);
            if (string.Equals(Path.GetDirectoryName(fullPath), Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                    StringComparison.OrdinalIgnoreCase) &&
                Path.GetExtension(fullPath).Equals(".json", StringComparison.OrdinalIgnoreCase) &&
                name.StartsWith(prefix, StringComparison.Ordinal) &&
                Guid.TryParseExact(name.AsSpan(prefix.Length), "N", out _))
                File.Delete(fullPath);
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // The caller can still use the loaded model if temporary cleanup fails.
        }
    }

    private void ApplyContentProfile(bool resetLevelState = false)
    {
        bool isLevel = GetEffectiveContentKind() == SmoExportContentKind.Level;
        ResourceTypesPanel.Visibility = isLevel
            ? Visibility.Collapsed
            : Visibility.Visible;
        AnimationSelectionPanel.Visibility = isLevel
            ? Visibility.Collapsed
            : Visibility.Visible;
        LevelModePanel.Visibility = isLevel
            ? Visibility.Visible
            : Visibility.Collapsed;
        LevelElementSelectionPanel.Visibility = isLevel
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (isLevel && _contentProfile is not null)
        {
            HashSet<int> selectedElements = resetLevelState
                ? []
                : _allLevelElements.Where(item => item.IsSelected)
                    .Select(item => item.MeshObjectIndex).ToHashSet();
            _allLevelElements.Clear();
            _levelElements.Clear();
            foreach (SmoExportElementInfo element in _contentProfile.Elements)
            {
                _allLevelElements.Add(new LevelElementChoice(element)
                {
                    IsSelected = selectedElements.Contains(element.MeshObjectIndex)
                });
            }
            UpdateLevelProfileText();
            LevelElementFilterBox.Text = string.Empty;
            RefreshLevelElementList();
            if (resetLevelState)
                LevelEverythingRadio.IsChecked = true;
        }
        else if (resetLevelState)
        {
            _allLevelElements.Clear();
            _levelElements.Clear();
        }
        ApplyFormatCapabilities();
        UpdateLevelModeUi();
    }

    private void UpdateLevelProfileText()
    {
        if (_contentProfile is not { } profile || GetEffectiveContentKind() != SmoExportContentKind.Level)
            return;
        LevelProfileSummaryText.Text = L("LevelCounts", profile.PhysicalMeshCount,
            profile.PlacementCount, profile.SharedInstanceCount);
        LevelElementSummaryText.Text = L("ElementCount", _allLevelElements.Count);
    }

    private SmoExportSceneMode GetSelectedLevelMode()
    {
        if (LevelOnlyRadio.IsChecked == true)
            return SmoExportSceneMode.LevelOnly;
        if (LevelBakedRadio.IsChecked == true)
            return SmoExportSceneMode.LevelWithBakedObjects;
        if (LevelInstancesRadio.IsChecked == true)
            return GetSelectedFormat() is "obj" or "pmx" ? SmoExportSceneMode.LevelWithBakedObjects : SmoExportSceneMode.LevelWithInstances;
        if (LevelSeparateRadio.IsChecked == true)
            return SmoExportSceneMode.SeparateMeshes;
        return SmoExportSceneMode.All;
    }

    private void LevelMode_Changed(object sender, RoutedEventArgs e)
    {
        if (!_resourceUiReady)
            return;
        UpdateLevelModeUi();
        UpdateExportAvailability();
    }

    private void UpdateLevelModeUi()
    {
        if (LevelElementSelectionPanel is null)
            return;
        bool separate = GetSelectedLevelMode() == SmoExportSceneMode.SeparateMeshes;
        LevelElementSelectionPanel.IsEnabled = !_busy && separate;
        LevelModeHintText.Text = GetSelectedLevelMode() switch
        {
            SmoExportSceneMode.LevelOnly =>
                L("LevelOnlyHint"),
            SmoExportSceneMode.LevelWithBakedObjects =>
                L("BakedObjectsHint"),
            SmoExportSceneMode.LevelWithInstances =>
                L("InstancesHint"),
            SmoExportSceneMode.SeparateMeshes =>
                L("SeparateHint"),
            _ =>
                L("WholeHint")
        };
    }

    private void LevelElementFilter_Changed(object sender, TextChangedEventArgs e) =>
        RefreshLevelElementList();

    private void RefreshLevelElementList()
    {
        if (LevelElementFilterBox is null)
            return;
        string filter = LevelElementFilterBox.Text.Trim();
        IEnumerable<LevelElementChoice> visible = _allLevelElements;
        if (filter.Length > 0)
        {
            visible = visible.Where(item =>
                item.Display.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }
        _levelElements.Clear();
        foreach (LevelElementChoice item in visible)
            _levelElements.Add(item);
    }

    private void SelectAllLevelElements_Click(object sender, RoutedEventArgs e)
    {
        foreach (LevelElementChoice item in _levelElements)
            item.IsSelected = true;
        LevelElementList.Items.Refresh();
        UpdateExportAvailability();
    }

    private void ClearLevelElements_Click(object sender, RoutedEventArgs e)
    {
        foreach (LevelElementChoice item in _allLevelElements)
            item.IsSelected = false;
        LevelElementList.Items.Refresh();
        UpdateExportAvailability();
    }

    private void LevelElementCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: LevelElementChoice item } checkBox)
            item.IsSelected = checkBox.IsChecked == true;
        UpdateExportAvailability();
    }

    private static string? GetOption(string[] arguments, string name)
    {
        int index = Array.FindIndex(arguments,
            argument => argument.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private void DiscoverAnimations()
    {
        string? directory = _sourcePath is null ? null : Path.GetDirectoryName(_sourcePath);
        if (directory is null || !Directory.Exists(directory))
        {
            RefreshAnimationList();
            return;
        }

        AddAnimationsFromDirectory(directory);
        if (_animations.Count == 0 && _sourcePath is not null &&
            TryFindDefaultBloomAnimationDirectory([_sourcePath], out string bloomDirectory))
        {
            AddAnimationsFromDirectory(bloomDirectory);
            AnimationSourceText.Text = L("BloomFallback", bloomDirectory);
            AddLog(L("BloomFallbackLog", bloomDirectory));
        }
        RefreshAnimationList();
        StatusText.Text += L("SanCount", _animations.Count);
    }

    private void AddAnimationFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L("AddClips"),
            Filter = L("AnimationFiles"),
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        foreach (string file in dialog.FileNames)
        {
            if (Path.GetExtension(file).Equals(".anm", StringComparison.OrdinalIgnoreCase))
                AddAnimationsFromAnm(file, selected: true);
            else
                AddAnimationFile(file, null, L("ManualClips"), selected: true);
        }
        AnimationSourceText.Text = L("ManualAdded", dialog.FileNames.Length);
        RefreshAnimationList();
        AddLog(L("ManualAddedLog", dialog.FileNames.Length));
    }

    private void AddAnimationFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L("AnimationFolder") };
        if (dialog.ShowDialog(this) != true)
            return;

        AddAnimationsFromDirectory(dialog.FolderName);
        AnimationSourceText.Text = dialog.FolderName;
        RefreshAnimationList();
        AddLog(L("ScannedClips", dialog.FolderName));
    }

    private void AddAnimationPaths(IEnumerable<string> paths, bool selected = false)
    {
        foreach (string path in paths.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            AddAnimationFile(path, null, "SmoViewer", selected);
    }

    private void AddAnimationsFromDirectory(string directory, bool selected = false)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (string anm in Directory.EnumerateFiles(
                     directory, "*.anm", SearchOption.AllDirectories))
        {
            AddAnimationsFromAnm(anm, selected);
        }
        foreach (string san in Directory.EnumerateFiles(
                     directory, "*.san", SearchOption.AllDirectories))
        {
            if (_animations.Any(item => item.Path.Equals(
                    Path.GetFullPath(san), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            AddAnimationFile(
                san,
                null,
                L("LooseSan", new DirectoryInfo(Path.GetDirectoryName(san)!).Name),
                selected);
        }
        AnimationSourceText.Text = L("AnimationSearch", directory);
    }

    private static bool TryFindDefaultBloomAnimationDirectory(
        IEnumerable<string> modelPaths,
        out string directory)
    {
        directory = string.Empty;
        IEnumerable<string> starts = modelPaths
            .Select(path => Path.GetDirectoryName(path) ?? string.Empty)
            .Where(path => path.Length > 0)
            .Concat([Environment.CurrentDirectory, AppContext.BaseDirectory]);
        foreach (string start in starts)
        {
            DirectoryInfo? cursor;
            try
            {
                cursor = new DirectoryInfo(start);
            }
            catch
            {
                continue;
            }

            while (cursor is not null)
            {
                string candidate = cursor.Name.Equals("Media", StringComparison.OrdinalIgnoreCase)
                    ? Path.Combine(cursor.FullName, "Characters", "Bloom")
                    : Path.Combine(cursor.FullName, "Media", "Characters", "Bloom");
                if (Directory.Exists(candidate) &&
                    (Directory.EnumerateFiles(candidate, "*.san", SearchOption.AllDirectories).Any() ||
                     Directory.EnumerateFiles(candidate, "*.anm", SearchOption.AllDirectories).Any()))
                {
                    directory = candidate;
                    return true;
                }
                cursor = cursor.Parent;
            }
        }
        return false;
    }

    private void AddAnimationsFromAnm(string anmPath, bool selected = false)
    {
        string directory = Path.GetDirectoryName(anmPath) ?? string.Empty;
        string group = Path.GetFileNameWithoutExtension(anmPath);
        foreach (string line in File.ReadLines(anmPath))
        {
            string clean = line.Trim();
            if (clean.Length == 0 || clean.StartsWith('#') ||
                clean.StartsWith("end", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] fields = clean.TrimEnd(';').Split(',')
                .Select(value => value.Trim()).ToArray();
            if (fields.Length < 8 ||
                !fields[^1].EndsWith(".san", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string san = Path.Combine(directory, fields[^1]);
            string state = string.Join(" / ", fields.Take(6).Where(value =>
                value.Length > 0 &&
                !value.Equals("none", StringComparison.OrdinalIgnoreCase)));
            AddAnimationFile(
                san,
                $"{group}: {state} [{fields[6]}]",
                group,
                selected);
        }
    }

    private void AddAnimationFile(
        string path,
        string? state,
        string group,
        bool selected = false)
    {
        if (!File.Exists(path))
            return;

        string fullPath = Path.GetFullPath(path);
        AnimationChoice? existing = _animations.FirstOrDefault(item =>
            item.Path.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            AddAnimationGroup(fullPath, group);
            existing.IsSelected |= selected;
            if (!string.IsNullOrWhiteSpace(state) &&
                !existing.Display.Contains(state, StringComparison.OrdinalIgnoreCase))
            {
                existing.Display += $" · {state}";
            }
            return;
        }

        string display = Path.GetFileNameWithoutExtension(fullPath);
        if (!string.IsNullOrWhiteSpace(state))
            display += $"  ·  {state}";
        _animations.Add(new AnimationChoice(fullPath, display, selected));
        AddAnimationGroup(fullPath, group);
    }

    private void MergeAnimationCatalogItem(
        string path,
        string display,
        IReadOnlyList<string> groups,
        bool selected = false)
    {
        if (!File.Exists(path))
            return;

        string fullPath = Path.GetFullPath(path);
        AnimationChoice? existing = _animations.FirstOrDefault(item =>
            item.Path.Equals(fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            existing = new AnimationChoice(
                fullPath,
                string.IsNullOrWhiteSpace(display)
                    ? Path.GetFileNameWithoutExtension(fullPath)
                    : display,
                selected);
            _animations.Add(existing);
        }
        else
        {
            existing.IsSelected |= selected;
            if (!string.IsNullOrWhiteSpace(display))
                existing.Display = display;
        }

        string[] usableGroups = groups
            .Where(group => !string.IsNullOrWhiteSpace(group))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (usableGroups.Length == 0)
            usableGroups = ["SmoViewer"];
        foreach (string group in usableGroups)
            AddAnimationGroup(fullPath, group);
    }

    private void AddAnimationGroup(string path, string group)
    {
        if (!_animationGroupsByPath.TryGetValue(path, out HashSet<string>? groups))
        {
            groups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _animationGroupsByPath.Add(path, groups);
        }
        groups.Add(group);
        _enabledAnimationGroups.Add(group);
    }

    private void ResetAnimationCatalog()
    {
        _animations.Clear();
        _animationGroupsByPath.Clear();
        _enabledAnimationGroups.Clear();
        if (AnimationGroupsPanel is not null)
            AnimationGroupsPanel.Children.Clear();
        if (AnimationList is not null)
            AnimationList.ItemsSource = _animations;
        if (AnimationFilterBox is not null)
            AnimationFilterBox.Clear();
        if (AnimationSourceText is not null)
            AnimationSourceText.Text = L("NearbyAnimations");
    }

    private void AnimationFilter_Changed(object sender, TextChangedEventArgs e) =>
        RefreshAnimationList();

    private void RefreshAnimationList()
    {
        if (AnimationList is null || AnimationFilterBox is null)
            return;

        RebuildAnimationGroupControls();
        string filter = AnimationFilterBox.Text.Trim();
        AnimationList.ItemsSource = _animations.Where(item =>
                _animationGroupsByPath.TryGetValue(
                    item.Path, out HashSet<string>? groups) &&
                groups.Any(_enabledAnimationGroups.Contains) &&
                (filter.Length == 0 ||
                 item.Display.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(item => item.Display, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void RebuildAnimationGroupControls()
    {
        if (AnimationGroupsPanel is null)
            return;

        string[] groups = _animationGroupsByPath.Values.SelectMany(value => value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToArray();
        CheckBox[] existing = AnimationGroupsPanel.Children.OfType<CheckBox>().ToArray();
        if (existing.Length == groups.Length &&
            existing.Select(checkBox => checkBox.Tag as string)
                .SequenceEqual(groups, StringComparer.OrdinalIgnoreCase) &&
            existing.All(checkBox => checkBox.Tag is string group &&
                checkBox.IsChecked == _enabledAnimationGroups.Contains(group)))
        {
            return;
        }

        _updatingAnimationGroups = true;
        AnimationGroupsPanel.Children.Clear();
        foreach (string group in groups)
        {
            var checkBox = new CheckBox
            {
                Content = group,
                Tag = group,
                IsChecked = _enabledAnimationGroups.Contains(group),
                Margin = new Thickness(0, 2, 0, 2)
            };
            checkBox.Checked += AnimationGroupCheck_Changed;
            checkBox.Unchecked += AnimationGroupCheck_Changed;
            AnimationGroupsPanel.Children.Add(checkBox);
        }
        _updatingAnimationGroups = false;
    }

    private void AnimationGroupCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingAnimationGroups ||
            sender is not CheckBox { Tag: string group } checkBox)
        {
            return;
        }

        if (checkBox.IsChecked == true)
            _enabledAnimationGroups.Add(group);
        else
            _enabledAnimationGroups.Remove(group);
        RefreshAnimationList();
    }

    private void EnableAllAnimationGroups_Click(object sender, RoutedEventArgs e)
    {
        foreach (string group in _animationGroupsByPath.Values.SelectMany(value => value))
            _enabledAnimationGroups.Add(group);
        SetAnimationGroupChecks(true);
    }

    private void DisableAllAnimationGroups_Click(object sender, RoutedEventArgs e)
    {
        _enabledAnimationGroups.Clear();
        SetAnimationGroupChecks(false);
    }

    private void SetAnimationGroupChecks(bool enabled)
    {
        _updatingAnimationGroups = true;
        foreach (CheckBox checkBox in AnimationGroupsPanel.Children.OfType<CheckBox>())
            checkBox.IsChecked = enabled;
        _updatingAnimationGroups = false;
        RefreshAnimationList();
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = L("ChooseOutput"),
            Multiselect = false,
            InitialDirectory = _outputDirectory ??
                (_sourcePath is null ? null : Path.GetDirectoryName(_sourcePath))
        };
        if (dialog.ShowDialog(this) != true)
            return;

        _outputDirectory = dialog.FolderName;
        UpdateOutputButton();
        OutputPathTextBox.Text = _outputDirectory;
        ResetButton.IsEnabled = true;
        StatusText.Text = _sourcePath is null
            ? L("OutputSetNoModel")
            : L("OutputSet");
        AddLog(L("OutputPathLog", _outputDirectory));
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_sourcePath is null || _outputDirectory is null)
            return;

        string selectedFormat = GetSelectedFormat();
        if (selectedFormat == "fbx" &&
            NativeFbxBridge.ResolveExecutable(_blenderPath) is null)
        {
            CheckBlenderAvailability(writeLog: false);
        }
        if (selectedFormat == "fbx" && _blenderPath is null)
        {
            AddLog(L("FbxDisabledError"));
            UpdateExportAvailability();
            return;
        }

        SmoExportResourceTypes resources = GetResourcesForCurrentProfile();
        string? resourceValidationIssue = GetExportValidationIssue(selectedFormat);
        if (resourceValidationIssue is not null)
        {
            StatusText.Text = resourceValidationIssue;
            UpdateExportAvailability();
            return;
        }
        SmoExportResourceTypes sceneResources = GetSceneResourcesForFormat(
            selectedFormat,
            resources);

        SetBusy(true);
        try
        {
            string sourcePath = _sourcePath;
            string outputDirectory = _outputDirectory;
            string format = selectedFormat;
            string? fbxBridgePath = _blenderPath;
            bool bakeVertexColors = format != "pmx" && BakeVertexColorsCheckBox.IsChecked == true &&
                (sceneResources & SmoExportResourceTypes.Textures) != 0;
            SmoExportSceneMode sceneMode =
                GetEffectiveContentKind() == SmoExportContentKind.Level
                    ? GetSelectedLevelMode()
                    : SmoExportSceneMode.All;
            int[] selectedMeshObjectIndices = sceneMode == SmoExportSceneMode.SeparateMeshes
                ? _allLevelElements.Where(item => item.IsSelected)
                    .Select(item => item.MeshObjectIndex).ToArray()
                : [];
            bool exportMotion = format == "pmx" && GetEffectiveContentKind() != SmoExportContentKind.Level &&
                (resources & SmoExportResourceTypes.Animations) != 0;
            string[] animations = exportMotion || (sceneResources & SmoExportResourceTypes.Animations) != 0
                ? _animations.Where(item => item.IsSelected)
                    .Select(item => item.Path).ToArray()
                : [];
            StatusText.Text = L("Preparing");
            AddLog(L("ExportStarted", Path.GetFileName(sourcePath), format.ToUpperInvariant(),
                sceneResources, sceneMode, animations.Length, selectedMeshObjectIndices.Length));
            IProgress<string> progress = new Progress<string>(message =>
            {
                StatusText.Text = message;
                AddLog(message);
            });

            ExportResult result = await Task.Run(() =>
            {
                progress.Report(L("ReadStructure"));
                SmoDocument document = SmoDocument.Load(sourcePath);
                progress.Report(L("DecodeResources"));
                SmoExportScene scene = SmoSceneBuilder.Build(
                    document, new SmoExportOptions(
                        AnimationPaths: exportMotion ? [] : animations,
                        Resources: sceneResources,
                        SceneMode: sceneMode,
                        SelectedMeshObjectIndices:
                            selectedMeshObjectIndices.ToHashSet())
                    {
                        BakeVertexColors = bakeVertexColors,
                        AnimateGlbMaterials = format is "glb" or "all",
                        AllowPartialAnimations = format == "all"
                    });
                progress.Report(L("ScenePrepared", scene.Meshes.Count, scene.MeshPlacements.Count,
                    scene.Nodes.Count, scene.Skins.Count, scene.Animations.Count));
                SmoExportFormat formats = format switch
                {
                    "fbx" => SmoExportFormat.Fbx,
                    "obj" => SmoExportFormat.Obj,
                    "pmx" => SmoExportFormat.Pmx,
                    "all" => SmoExportFormat.All,
                    _ => SmoExportFormat.Glb
                };
                var files = SmoExportFiles.Write(scene, outputDirectory, formats, fbxBridgePath,
                    path => progress.Report(L("WritingFile", Path.GetFileName(path))),
                    pmxMotion: format is "pmx" or "all" ? new(document, animations) : null);
                var warnings = scene.LevelDiagnostics.Select(issue => issue.Message).Distinct()
                    .Select(message => L("LevelIssue", message)).ToList();
                warnings.AddRange(scene.SummaryNotes);

                int sharedInstances = scene.MeshPlacements.Count(placement =>
                    placement.IsSharedInstance);
                if (sharedInstances > 0 && files.Any(file => file.Format == SmoExportFormat.Obj && file.Error is null))
                {
                    warnings.Add(L("ObjExpanded", sharedInstances));
                }
                return new ExportResult(warnings, files);
            });

            int successful = result.Files.Count(file => file.Error is null);
            int failed = result.Files.Count - successful;
            if (failed > 0 || result.Warnings.Count > 0 || result.Files.Any(file => file.Warnings.Count + file.Notes.Count > 0))
                LogPanel.IsExpanded = true;
            StatusText.Text = failed == 0
                ? L("Finished", successful, outputDirectory)
                : L("FinishedPartial", successful, failed);
            foreach (string warning in result.Warnings)
                AddLog(L("WarningPrefix") + warning);
            foreach (var file in result.Files)
            {
                AddLog(file.Error is null
                    ? L("WrittenFile", file.Path)
                    : L("FailedFile", file.Path, file.Error));
                foreach (string warning in file.DescribeWarnings(includeNotes: true))
                    AddLog(L("WarningPrefix") + $"{Path.GetFileName(file.Path)} · {warning}");
            }
        }
        catch (Exception exception)
        {
            LogPanel.IsExpanded = true;
            StatusText.Text = L("ExportErrorPrefix") + exception.Message;
            AddLog(L("ExportErrorLog", exception.GetType().Name, exception.Message));
            MessageBox.Show(
                this,
                exception.Message,
                L("ExportError"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _sourcePath = null;
        _outputDirectory = null;
        UpdateOutputButton();
        _contentProfile = null;
        ModelPathText.Text = L("NoModel");
        OutputPathTextBox.Text = L("NoOutput");
        FormatComboBox.SelectedIndex = 0;
        BakeVertexColorsCheckBox.IsChecked = false;
        _updatingContentMode = true;
        try
        {
            AutoContentModeItem.Content = L("Automatic");
            ContentModeComboBox.SelectedIndex = 0;
        }
        finally
        {
            _updatingContentMode = false;
        }
        ResetAnimationCatalog();
        _allLevelElements.Clear();
        _levelElements.Clear();
        ApplyContentProfile();
        SetSelectedResourceTypes(SmoExportResourceTypes.All);
        ExportLog.Items.Clear();
        AddLog(L("FormCleared"));
        StatusText.Text = L("ChooseSource");
        ResetButton.IsEnabled = false;
        UpdateExportAvailability();
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SelectButton.IsEnabled = !busy;
        LanguageBox.IsEnabled = !busy;
        UpdateOutputButton();
        ResetButton.IsEnabled = !busy && _sourcePath is not null;
        FormatComboBox.IsEnabled = !busy;
        ContentModeComboBox.IsEnabled = !busy;
        BrowseOutputButton.IsEnabled = !busy;
        BlenderPathTextBox.IsEnabled = !busy;
        BrowseBlenderButton.IsEnabled = !busy;
        ApplyBlenderPathButton.IsEnabled = !busy;
        AutoFindBlenderButton.IsEnabled = !busy;
        BlenderSettingsButton.IsEnabled = !busy;
        if (busy)
            BlenderSettingsPopup.IsOpen = false;
        ResourceTypesPanel.IsEnabled = !busy;
        LevelModePanel.IsEnabled = !busy;
        UpdateAnimationControlsState();
        ApplyFormatCapabilities();
        UpdateLevelModeUi();
        UpdateExportAvailability();
    }

    private void FormatComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ApplyFormatCapabilities();
        UpdateExportAvailability();
    }

    private void ContentModeComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (!_resourceUiReady || _updatingContentMode || _contentProfile is null)
            return;

        SmoExportContentKind effectiveKind = GetEffectiveContentKind()!.Value;
        ApplyContentProfile();
        if (effectiveKind == SmoExportContentKind.Character && _animations.Count == 0)
            DiscoverAnimations();

        string selectedMode = GetSelectedContentMode();
        StatusText.Text = selectedMode == "auto"
            ? L("AutoProfile", GetContentKindDisplayName(effectiveKind).ToLowerInvariant())
            : L("ManualProfile", GetContentKindDisplayName(effectiveKind), GetContentKindDisplayName(_contentProfile.Kind));
        AddLog(StatusText.Text);
        UpdateExportAvailability();
    }

    private void ApplyFormatCapabilities()
    {
        if (!_resourceUiReady || FormatComboBox is null)
            return;
        string format = GetSelectedFormat();
        bool objOnly = format == "obj";
        SkeletonResourceCheckBox.IsEnabled = !objOnly && !_busy;
        ServiceNodesResourceCheckBox.IsEnabled = !objOnly && !_busy;
        AnimationsResourceCheckBox.IsEnabled = format != "obj" && !_busy;
        MeshesResourceCheckBox.IsEnabled = !_busy;
        MaterialsResourceCheckBox.IsEnabled = !_busy;
        TexturesResourceCheckBox.IsEnabled = !_busy;
        LevelInstancesRadio.IsEnabled = format is not ("obj" or "pmx") && !_busy;
        UpdateAnimationControlsState();
        UpdateLevelModeUi();
    }

    private void CheckBlender_Click(object sender, RoutedEventArgs e)
    {
        _configuredBlenderPath = null;
        SaveSettings();
        BlenderPathTextBox.Text = string.Empty;
        CheckBlenderAvailability(writeLog: true);
    }

    private void BlenderSettings_Click(object sender, RoutedEventArgs e) =>
        BlenderSettingsPopup.IsOpen = true;

    private void BrowseBlender_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = L("BridgeChoose"),
            Filter = L("BridgeFilter"),
            CheckFileExists = true,
            Multiselect = false,
            FileName = "SmoFbxBridge.exe",
            InitialDirectory = _blenderPath is null ? null : Path.GetDirectoryName(_blenderPath)
        };
        if (dialog.ShowDialog(this) != true)
            return;
        BlenderPathTextBox.Text = dialog.FileName;
        ApplyBlenderPath();
    }

    private void ApplyBlenderPath_Click(object sender, RoutedEventArgs e) => ApplyBlenderPath();

    private void BlenderPathTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        ApplyBlenderPath();
        e.Handled = true;
    }

    private void ApplyBlenderPath()
    {
        string enteredPath = BlenderPathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(enteredPath))
        {
            _configuredBlenderPath = null;
            SaveSettings();
            CheckBlenderAvailability(writeLog: true);
            return;
        }

        string? resolved = NativeFbxBridge.ResolveCandidate(enteredPath);
        if (resolved is null)
        {
            MessageBox.Show(this,
                L("BridgeInvalid"),
                L("BridgeMissing"), MessageBoxButton.OK, MessageBoxImage.Warning);
            AddLog(L("BridgeInvalidLog", enteredPath));
            return;
        }

        _configuredBlenderPath = resolved;
        BlenderPathTextBox.Text = resolved;
        SaveSettings();
        CheckBlenderAvailability(writeLog: true);
        BlenderSettingsPopup.IsOpen = false;
    }

    private void CheckBlenderAvailability(bool writeLog)
    {
        _blenderPath = FbxExporter.FindNativeBridgeExecutable(_configuredBlenderPath);
        bool found = _blenderPath is not null;
        bool manuallyConfigured = found &&
            NativeFbxBridge.ResolveCandidate(_configuredBlenderPath)?.Equals(
                _blenderPath, StringComparison.OrdinalIgnoreCase) == true;
        if (found)
            BlenderPathTextBox.Text = _blenderPath!;
        BlenderStatusDot.Fill = found ? Brushes.SeaGreen : Brushes.Firebrick;
        BlenderSummaryText.Foreground = found ? Brushes.SeaGreen : Brushes.Firebrick;
        BlenderSummaryText.Text = found ? L("Found") : L("NotFound");
        BlenderSummaryText.ToolTip = found
            ? L("BridgeFound", _blenderPath)
            : L("BridgeMissingNearby");
        BlenderStatusText.Foreground = found ? Brushes.SeaGreen : Brushes.Firebrick;
        BlenderStatusText.Text = found
            ? L(manuallyConfigured ? "ManualBridge" : "AutomaticBridge", _blenderPath)
            : L("BridgeVerifyInstall");
        FbxFormatItem.IsEnabled = found;
        if (!found && GetSelectedFormat() == "fbx")
            FormatComboBox.SelectedIndex = 0;
        if (writeLog)
            AddLog(found ? L("BridgeFoundLog", _blenderPath) : L("BridgeDisabledLog"));
        UpdateExportAvailability();
    }

    private static ExporterSettings? LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return null;
            return JsonSerializer.Deserialize<ExporterSettings>(File.ReadAllText(SettingsPath));
        }
        catch
        {
            return null;
        }
    }

    private void SaveSettings()
    {
        try
        {
            string directory = Path.GetDirectoryName(SettingsPath)!;
            Directory.CreateDirectory(directory);
            string temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath,
                JsonSerializer.Serialize(new ExporterSettings(_configuredBlenderPath, _language),
                    new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }
        catch (Exception exception)
        {
            AddLog(L("SettingsSaveError", exception.Message));
        }
    }

    private string GetSelectedFormat() =>
        (FormatComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "glb";

    private string GetSelectedContentMode() =>
        (ContentModeComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "auto";

    private SmoExportContentKind? GetEffectiveContentKind()
    {
        if (_contentProfile is null)
            return null;
        return GetSelectedContentMode() switch
        {
            "character" => SmoExportContentKind.Character,
            "level" => SmoExportContentKind.Level,
            _ => _contentProfile.Kind
        };
    }

    private static string GetContentKindDisplayName(SmoExportContentKind kind) =>
        kind == SmoExportContentKind.Level ? L("Level") : L("Character");

    private void UpdateExportAvailability()
    {
        if (ExportButton is null) return;
        string selectedFormat = GetSelectedFormat();
        bool pmx = selectedFormat == "pmx";
        bool hasTextures = _sourcePath is not null &&
            (GetResourcesForCurrentProfile() & SmoExportResourceTypes.Textures) != 0;
        BakeVertexColorsCheckBox.IsEnabled = !pmx && !_busy && hasTextures;
        BakeVertexColorsCheckBox.Visibility = pmx ? Visibility.Collapsed : Visibility.Visible;
        PmxTextureBakeStatus.Visibility = pmx && hasTextures ? Visibility.Visible : Visibility.Collapsed;
        bool needsBlender = selectedFormat == "fbx";
        string? resourceValidationIssue = GetExportValidationIssue(selectedFormat);
        ExportButton.IsEnabled = !_busy && _sourcePath is not null &&
            _outputDirectory is not null && resourceValidationIssue is null &&
            (!needsBlender || _blenderPath is not null);
        ExportButton.ToolTip = resourceValidationIssue ??
            (needsBlender && _blenderPath is null
                ? L("BridgeMissingTooltip")
                : null);
    }

    private void ResourceTypeCheckBox_Changed(
        object sender,
        RoutedEventArgs e)
    {
        if (!_resourceUiReady || _updatingResourceTypes)
            return;

        _updatingResourceTypes = true;
        try
        {
            if (ReferenceEquals(sender, MeshesResourceCheckBox) &&
                MeshesResourceCheckBox.IsChecked != true)
            {
                MaterialsResourceCheckBox.IsChecked = false;
                TexturesResourceCheckBox.IsChecked = false;
            }
            else if (ReferenceEquals(sender, MaterialsResourceCheckBox))
            {
                if (MaterialsResourceCheckBox.IsChecked == true)
                    MeshesResourceCheckBox.IsChecked = true;
                else
                    TexturesResourceCheckBox.IsChecked = false;
            }
            else if (ReferenceEquals(sender, TexturesResourceCheckBox) &&
                     TexturesResourceCheckBox.IsChecked == true)
            {
                MaterialsResourceCheckBox.IsChecked = true;
                MeshesResourceCheckBox.IsChecked = true;
            }
            else if (ReferenceEquals(sender, SkeletonResourceCheckBox) &&
                     SkeletonResourceCheckBox.IsChecked != true)
            {
                ServiceNodesResourceCheckBox.IsChecked = false;
                AnimationsResourceCheckBox.IsChecked = false;
            }
            else if (ReferenceEquals(sender, ServiceNodesResourceCheckBox) &&
                     ServiceNodesResourceCheckBox.IsChecked == true)
            {
                SkeletonResourceCheckBox.IsChecked = true;
            }
            else if (ReferenceEquals(sender, AnimationsResourceCheckBox) &&
                     AnimationsResourceCheckBox.IsChecked == true)
            {
                SkeletonResourceCheckBox.IsChecked = true;
            }
        }
        finally
        {
            _updatingResourceTypes = false;
        }

        UpdateAnimationControlsState();
        UpdateExportAvailability();
    }

    private void SelectAllResourceTypes_Click(object sender, RoutedEventArgs e) =>
        SetVisibleResourceTypes(SmoExportResourceTypes.All);

    private void ClearResourceTypes_Click(object sender, RoutedEventArgs e) =>
        SetVisibleResourceTypes(SmoExportResourceTypes.None);

    private void SetVisibleResourceTypes(SmoExportResourceTypes resources)
    {
        const SmoExportResourceTypes objResources = SmoExportResourceTypes.Meshes |
            SmoExportResourceTypes.Materials | SmoExportResourceTypes.Textures;
        if (GetSelectedFormat() == "obj")
            resources = (resources & objResources) | (GetSelectedResourceTypes() & ~objResources);
        SetSelectedResourceTypes(resources);
    }

    private void SetSelectedResourceTypes(SmoExportResourceTypes resources)
    {
        if (!_resourceUiReady)
            return;

        _updatingResourceTypes = true;
        try
        {
            MeshesResourceCheckBox.IsChecked =
                (resources & SmoExportResourceTypes.Meshes) != 0;
            SkeletonResourceCheckBox.IsChecked =
                (resources & SmoExportResourceTypes.Skeleton) != 0;
            ServiceNodesResourceCheckBox.IsChecked =
                (resources & SmoExportResourceTypes.ServiceNodes) != 0;
            MaterialsResourceCheckBox.IsChecked =
                (resources & SmoExportResourceTypes.Materials) != 0;
            TexturesResourceCheckBox.IsChecked =
                (resources & SmoExportResourceTypes.Textures) != 0;
            AnimationsResourceCheckBox.IsChecked =
                (resources & SmoExportResourceTypes.Animations) != 0;
        }
        finally
        {
            _updatingResourceTypes = false;
        }

        UpdateAnimationControlsState();
        UpdateExportAvailability();
    }

    private SmoExportResourceTypes GetSelectedResourceTypes()
    {
        SmoExportResourceTypes resources = SmoExportResourceTypes.None;
        if (MeshesResourceCheckBox.IsChecked == true)
            resources |= SmoExportResourceTypes.Meshes;
        if (SkeletonResourceCheckBox.IsChecked == true)
            resources |= SmoExportResourceTypes.Skeleton;
        if (ServiceNodesResourceCheckBox.IsChecked == true)
            resources |= SmoExportResourceTypes.ServiceNodes;
        if (MaterialsResourceCheckBox.IsChecked == true)
            resources |= SmoExportResourceTypes.Materials;
        if (TexturesResourceCheckBox.IsChecked == true)
            resources |= SmoExportResourceTypes.Textures;
        if (AnimationsResourceCheckBox.IsChecked == true)
            resources |= SmoExportResourceTypes.Animations;
        return resources;
    }

    private static string? GetResourceValidationIssue(
        string selectedFormat,
        SmoExportResourceTypes resources)
    {
        bool hasMeshes = (resources & SmoExportResourceTypes.Meshes) != 0;
        bool hasSkeleton = (resources & SmoExportResourceTypes.Skeleton) != 0;
        if ((selectedFormat is "obj" or "pmx" or "all") && !hasMeshes)
        {
            return selectedFormat switch
            {
                "all" => L("AllNeedsMeshes"),
                "pmx" => L("PmxNeedsMeshes"),
                _ => L("ObjNeedsMeshes")
            };
        }

        return hasMeshes || hasSkeleton
            ? null
            : L("NeedMeshesOrSkeleton");
    }

    private string? GetExportValidationIssue(string selectedFormat)
    {
        if (GetEffectiveContentKind() != SmoExportContentKind.Level)
        {
            return GetResourceValidationIssue(
                selectedFormat, GetSelectedResourceTypes());
        }

        SmoExportSceneMode mode = GetSelectedLevelMode();
        if (mode == SmoExportSceneMode.SeparateMeshes &&
            !_allLevelElements.Any(item => item.IsSelected))
        {
            return L("NeedSelectedMesh");
        }
        return null;
    }

    private SmoExportResourceTypes GetResourcesForCurrentProfile()
    {
        if (GetEffectiveContentKind() != SmoExportContentKind.Level)
            return GetSelectedResourceTypes();
        return GetSelectedLevelMode() == SmoExportSceneMode.All
            ? SmoExportResourceTypes.All
            : SmoExportResourceTypes.Meshes |
              SmoExportResourceTypes.Materials |
              SmoExportResourceTypes.Textures;
    }

    private static SmoExportResourceTypes GetSceneResourcesForFormat(
        string selectedFormat,
        SmoExportResourceTypes resources) =>
        selectedFormat switch
        {
            "obj" => resources & (SmoExportResourceTypes.Meshes |
                                  SmoExportResourceTypes.Materials |
                                  SmoExportResourceTypes.Textures),
            "pmx" => resources & ~SmoExportResourceTypes.Animations,
            _ => resources
        };

    private void UpdateAnimationControlsState()
    {
        if (!_resourceUiReady)
            return;

        AnimationSelectionPanel.IsEnabled =
            !_busy && GetSelectedFormat() != "obj" && AnimationsResourceCheckBox.IsChecked == true;
    }

    private void AddLog(string message)
    {
        if (ExportLog is null) return;
        ExportLog.Items.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
        if (ExportLog.Items.Count > 1000)
            ExportLog.Items.RemoveAt(0);
        ExportLog.ScrollIntoView(ExportLog.Items[^1]);
    }

    private void SelectAllAnimations_Click(object sender, RoutedEventArgs e)
    {
        foreach (AnimationChoice animation in _animations) animation.IsSelected = true;
        AnimationList.Items.Refresh();
    }

    private void ClearAnimations_Click(object sender, RoutedEventArgs e)
    {
        foreach (AnimationChoice animation in _animations) animation.IsSelected = false;
        AnimationList.Items.Refresh();
    }

    private sealed record ExportResult(
        IReadOnlyList<string> Warnings,
        IReadOnlyList<SmoExportFileResult> Files);

    private sealed record ExporterSettings(string? FbxBridgePath, string? Language, string? BlenderPath = null);

    private sealed class AnimationChoice(string path, string display, bool selected)
    {
        public string Path { get; } = path;
        public string Display { get; set; } = display;
        public bool IsSelected { get; set; } = selected;
    }

    private sealed class LevelElementChoice(SmoExportElementInfo element)
    {
        public int MeshObjectIndex { get; } = element.MeshObjectIndex;
        public string Display => $"[{element.MeshObjectIndex}] " +
            (string.IsNullOrWhiteSpace(element.Name) ? $"mesh_{element.MeshObjectIndex}" : element.Name) +
            (string.IsNullOrWhiteSpace(element.OwnerName) || element.OwnerName.Equals(element.Name, StringComparison.OrdinalIgnoreCase)
                ? string.Empty : $" · {element.OwnerName}") +
            (element.PlacementCount > 1 ? L("ElementPlacementCount", element.PlacementCount) : string.Empty);
        public bool IsSelected { get; set; }
    }
}
