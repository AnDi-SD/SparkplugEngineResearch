using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace WinxSaveEditor;

public partial class MainWindow : Window
{
    private const string SaveFilter = "Сохранение Winx (*.wxs)|*.wxs|Все файлы (*.*)|*.*";
    private string? saveFolder;
    private string? documentPath;
    private string? sourcePath;
    private string? checkpointPath;
    private SavedV1? source;
    private SavedV1? checkpoint;
    private byte[]? savedBytes;
    private bool hasDocument;
    private bool simpleEdited;

    private bool InPro => Modes.SelectedItem == ProTab;
    private bool InFolder => StorageMode.SelectedIndex == 0;

    public MainWindow()
    {
        InitializeComponent();
        InitializePro();
        Modes.SelectedItem = ProTab;
        StorageMode.SelectedIndex = 0;
        RestoreHealth.Checked += Health_Changed;
        RestoreHealth.Unchecked += Health_Changed;
        InitializeFolder();
        RefreshSimple();
    }

    private void InitializeFolder()
    {
        try
        {
            saveFolder = SaveFiles.GameSaveFolder();
            FolderPath.Text = saveFolder ?? "";
            if (Directory.Exists(saveFolder))
                ReloadFolder();
            else
                Status.Text = "Выберите папку сохранений.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or System.Security.SecurityException)
        {
            Status.Text = $"Выберите папку сохранений. {error.Message}";
        }
    }

    private void StorageMode_Changed(object sender, SelectionChangedEventArgs e)
    {
        FolderPanel.Visibility = InFolder ? Visibility.Visible : Visibility.Collapsed;
        OpenButton.Visibility = InFolder ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Выбрать папку сохранений",
            InitialDirectory = Directory.Exists(saveFolder) ? saveFolder! : ""
        };
        if (dialog.ShowDialog(this) == true)
            Run(() => UseFolder(dialog.FolderName));
    }

    private void UseFolder(string selectedPath)
    {
        string folder = SaveFiles.ResolveFolder(selectedPath);
        string[] paths = SaveFiles.ListSaves(folder);
        saveFolder = folder;
        ShowFolder(paths);
        Status.Text = paths.Length == 0 ? "В папке пока нет сохранений." : $"Файлов сохранений: {paths.Length}";
    }

    private void ReloadFolder()
    {
        if (saveFolder is not null)
            ShowFolder(SaveFiles.ListSaves(saveFolder));
    }

    private void ShowFolder(string[] paths)
    {
        string? selected = documentPath ?? (FolderSaves.SelectedItem as SaveEntry)?.Path;
        SaveEntry[] entries = paths.Select(path => new SaveEntry(path)).ToArray();
        FolderPath.Text = saveFolder ?? "";
        FolderSaves.ItemsSource = entries;
        FolderSaves.SelectedItem = entries.FirstOrDefault(entry => PathsEqual(entry.Path, selected))
            ?? entries.FirstOrDefault();
    }

    private void RefreshFolder_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (!Directory.Exists(saveFolder))
            throw new DirectoryNotFoundException("Выберите существующую папку сохранений.");
        ReloadFolder();
    });

    private void FolderSaves_Changed(object sender, SelectionChangedEventArgs e) =>
        OpenSlotButton.IsEnabled = FolderSaves.SelectedItem is SaveEntry;

    private void FolderSaves_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !FolderSaves.IsDropDownOpen)
        {
            e.Handled = true;
            OpenSelectedSlot();
        }
    }

    private void OpenSlot_Click(object sender, RoutedEventArgs e) => OpenSelectedSlot();

    private void OpenSelectedSlot()
    {
        if (FolderSaves.SelectedItem is SaveEntry entry && ConfirmDiscard())
            Run(() => OpenFile(entry.Path));
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmDiscard())
            SetDocument(SavedV1.CreateNew(), null);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = CreateOpenDialog("Открыть сохранение");
        if (dialog.ShowDialog(this) == true && ConfirmDiscard())
            Run(() => OpenFile(dialog.FileName));
    }

    private void OpenFile(string path) => SetDocument(File.ReadAllBytes(path), path);

    private void SetDocument(byte[] bytes, string? path)
    {
        hasDocument = true;
        savedBytes = path is null ? null : bytes;
        documentPath = path;
        sourcePath = path;
        checkpointPath = null;
        checkpoint = null;
        RestoreHealth.IsChecked = false;
        simpleEdited = false;
        UpdateDocumentLabel();
        SetByteText(bytes);
        HexBox.IsEnabled = RefreshProButton.IsEnabled = true;
        SavedV1? parsed = ShowProFields(bytes);
        HighlightField(focusEditor: false);
        source = path is null ? null : parsed;
        if (source is null)
            Modes.SelectedItem = ProTab;
        RefreshSimple();
        Status.Text = path is null ? $"Новый WXS v1 · {bytes.Length} байт" : $"Открыто · {bytes.Length} байт";
    }

    private void UpdateDocumentLabel()
    {
        SourceLabel.Text = documentPath ?? "Новый WXS v1";
        SourceLabel.ToolTip = documentPath;
    }

    private void Checkpoint_Click(object sender, RoutedEventArgs e)
    {
        var dialog = CreateOpenDialog("Выбрать контрольную точку из игры");
        if (dialog.ShowDialog(this) != true)
            return;

        Run(() =>
        {
            var candidate = SavedV1.Parse(File.ReadAllBytes(dialog.FileName));
            if (candidate.Story < source!.Story)
                throw new InvalidDataException("Эта точка предшествует исходному сюжетному прогрессу. Для работы с ней откройте её как исходный файл.");
            candidate.PrepareSimple(RestoreHealth.IsChecked == true);
            if (!Confirm($"Взять сохранённое состояние целиком?\n\nУровень {candidate.Level} · сюжетный прогресс {candidate.Story}.\nВ копию перейдут позиция, предметы, валюты и все флаги выбранной точки."))
                return;
            checkpointPath = dialog.FileName;
            checkpoint = candidate;
            simpleEdited = true;
            RefreshSimple();
            Status.Text = "Контрольная точка выбрана. Сохраните копию для игры.";
        });
    }

    private void ResetCheckpoint_Click(object sender, RoutedEventArgs e)
    {
        checkpointPath = null;
        checkpoint = null;
        simpleEdited = RestoreHealth.IsChecked == true;
        RefreshSimple();
        Status.Text = "Выбрана исходная контрольная точка.";
    }

    private void Health_Changed(object sender, RoutedEventArgs e) =>
        simpleEdited = checkpoint is not null || RestoreHealth.IsChecked == true;

    private void RefreshSimple()
    {
        SavedV1? basis = checkpoint ?? source;
        SimplePanel.IsEnabled = basis is not null;
        ResetCheckpoint.Visibility = checkpoint is null ? Visibility.Collapsed : Visibility.Visible;
        CheckpointLabel.Text = basis is null ? "Откройте сохранение, записанное игрой."
            : $"{Path.GetFileName(checkpointPath ?? sourcePath)} · Уровень {basis.Level} · Сюжетный прогресс {basis.Story}";
        CheckpointLabel.ToolTip = checkpointPath ?? sourcePath;
        ProfileLabel.Text = basis is null ? ""
            : $"HP при записи: {basis.CurrentHp} / {basis.MaximumHp}  ·  Fairy Stars: {basis.FairyStars}";
        GemGroup[] groups = basis?.ReadGems() ?? [];
        GemsGrid.ItemsSource = groups;
        int recovered = groups.Sum(group => group.FromMask);
        GemLabel.Text = basis is null ? "" : basis.SpentGems <= recovered
            ? $"Всего по маскам: {recovered}  ·  Потрачено: {basis.SpentGems}  ·  Доступно: {recovered - basis.SpentGems}"
            : $"Всего по маскам: {recovered}  ·  Потрачено: {basis.SpentGems}. Суммы расходятся.";
        UpdateSaveButton();
    }

    private void Save_Click(object sender, RoutedEventArgs e) => Run(() => SaveDocument(saveAs: false));

    private void SaveAs_Click(object sender, RoutedEventArgs e) => Run(() => SaveDocument(saveAs: true));

    private void SaveDocument(bool saveAs)
    {
        if (InPro ? !hasDocument : source is null)
            return;

        byte[] bytes = InPro ? ReadByteText() : (checkpoint ?? source)!.PrepareSimple(RestoreHealth.IsChecked == true);
        string? destination = documentPath;
        bool useCurrent = InPro && !saveAs && destination is not null && savedBytes is not null
            && (!InFolder || PathsEqual(Path.GetDirectoryName(destination), saveFolder));
        if (!useCurrent)
            destination = PickNewPath();
        if (destination is not null)
            PersistDocument(destination, bytes, useCurrent);
    }

    private void PersistDocument(string destination, byte[] bytes, bool useCurrent)
    {
        if (useCurrent)
            SaveFiles.Replace(destination, bytes, savedBytes!);
        else
            SaveFiles.WriteCopy(destination, bytes);

        if (InPro)
        {
            documentPath = destination;
            savedBytes = bytes;
            UpdateDocumentLabel();
        }
        else
            simpleEdited = false;

        Status.Text = $"Сохранено · {destination} · {bytes.Length} байт";
        if (Directory.Exists(saveFolder))
            ReloadFolder();
    }

    private string? PickNewPath()
    {
        string directory = InFolder && Directory.Exists(saveFolder) ? saveFolder!
            : Path.GetDirectoryName(documentPath) ?? "";
        string? slot = InFolder && Directory.Exists(directory) ? SaveFiles.FindFreeSlot(directory) : null;
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить новый файл WXS",
            Filter = SaveFilter,
            DefaultExt = ".wxs",
            AddExtension = true,
            CheckPathExists = true,
            OverwritePrompt = false,
            FileName = slot ?? (documentPath is null ? "NewSave.wxs" : Path.GetFileNameWithoutExtension(documentPath) + "-edited.wxs"),
            InitialDirectory = directory
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private OpenFileDialog CreateOpenDialog(string title) => new()
    {
        Title = title,
        Filter = SaveFilter,
        InitialDirectory = Path.GetDirectoryName(documentPath) ?? (Directory.Exists(saveFolder) ? saveFolder! : "")
    };

    private void Modes_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, Modes))
            UpdateSaveButton();
    }

    private void UpdateSaveButton() => SaveButton.IsEnabled = SaveAsButton.IsEnabled = InPro ? hasDocument : source is not null;

    private void Run(Action operation)
    {
        try
        {
            operation();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or FormatException or ArgumentException)
        {
            MessageBox.Show(this, error.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool ConfirmDiscard() => (!simpleEdited && !HasProChanges()) ||
        Confirm("Есть несохранённые изменения. Закрыть текущие черновики?");

    private bool HasProChanges()
    {
        if (!hasDocument)
            return false;
        try
        {
            return savedBytes is null || !ReadByteText().AsSpan().SequenceEqual(savedBytes);
        }
        catch (FormatException)
        {
            return true;
        }
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, Title,
        MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ConfirmDiscard())
            e.Cancel = true;
        base.OnClosing(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.S && Keyboard.Modifiers is ModifierKeys.Control or (ModifierKeys.Control | ModifierKeys.Shift))
        {
            e.Handled = true;
            Run(() => SaveDocument(saveAs: Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)));
        }
        base.OnPreviewKeyDown(e);
    }

    private static bool PathsEqual(string? first, string? second) => first is not null && second is not null
        && string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);

    private sealed record SaveEntry(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path);
    }
}

