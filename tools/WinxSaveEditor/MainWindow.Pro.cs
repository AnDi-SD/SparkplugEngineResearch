using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;

namespace WinxSaveEditor;

public partial class MainWindow
{
    private static readonly ProSection[] Sections =
    [
        new(SaveFieldGroup.DragonSeeds, "Семена дракона"),
        new(SaveFieldGroup.Fireflies, "Светлячки"),
        new(SaveFieldGroup.Gems, "Розовые гемы"),
        new(SaveFieldGroup.FairyStars, "Звёзды фей"),
        new(SaveFieldGroup.Checkpoint, "Контрольная точка"),
        new(SaveFieldGroup.Resources, "Ресурсы"),
        new(SaveFieldGroup.Collections, "Коллекции"),
        new(SaveFieldGroup.Abilities, "Здоровье и способности"),
        new(SaveFieldGroup.Story, "Сюжет и события"),
        new(SaveFieldGroup.Quests, "Квесты"),
        new(SaveFieldGroup.QuestItems, "Квестовые предметы"),
        new(SaveFieldGroup.LoomaItems, "Предметы для Лумы"),
        new(SaveFieldGroup.Items, "Маски предметов и одежда"),
        new(SaveFieldGroup.Cinematics, "Ролики"),
        new(SaveFieldGroup.Interface, "Интерфейс"),
        new(SaveFieldGroup.Header, "Заголовок файла"),
        new(SaveFieldGroup.Unknown, "Неизвестные поля"),
        new(null, "Все поля по адресу")
    ];

    private static readonly FormatOption<ByteRadix>[] ByteFormats =
    [
        new(ByteRadix.Hexadecimal, "16 · HEX"),
        new(ByteRadix.Binary, "2 · BIN"),
        new(ByteRadix.Octal, "8 · OCT"),
        new(ByteRadix.Decimal, "10 · DEC")
    ];

    private static readonly FormatOption<FieldDisplay>[] TableFormats =
    [
        new(FieldDisplay.Hexadecimal, "Байты · HEX"),
        new(FieldDisplay.Binary, "Байты · BIN"),
        new(FieldDisplay.Octal, "Байты · OCT"),
        new(FieldDisplay.Decimal, "Байты · DEC"),
        new(FieldDisplay.UnsignedLittleEndian, "Целое без знака · LE")
    ];

    private readonly DispatcherTimer parseTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(220)
    };

    private SaveField[] proFields = [];
    private GemGroup[] gemCounters = [];
    private ByteRadix byteRadix = ByteRadix.Hexadecimal;
    private bool settingByteText;
    private bool rebuildingFields;
    private SaveFieldGroup? SelectedCollection
    {
        get
        {
            var group = (ProSections.SelectedItem as ProSection)?.Group;
            return group is SaveFieldGroup.DragonSeeds or SaveFieldGroup.Fireflies or SaveFieldGroup.Gems
                or SaveFieldGroup.QuestItems or SaveFieldGroup.LoomaItems ? group : null;
        }
    }

    private DataGrid? CollectionSummary => SelectedCollection switch
    {
        SaveFieldGroup.Gems => GemCountersGrid,
        SaveFieldGroup.DragonSeeds or SaveFieldGroup.Fireflies or SaveFieldGroup.LoomaItems => CollectionProgressGrid,
        _ => null
    };

    private DataGrid ActiveFields => CollectionSummary is { SelectedItem: not null } summary
        ? summary
        : SelectedCollection is null ? FieldsGrid : CollectiblesGrid;

    private void InitializePro()
    {
        ByteRepresentation.ItemsSource = ByteFormats;
        ByteRepresentation.SelectedIndex = 0;
        TableRepresentation.ItemsSource = TableFormats;
        TableRepresentation.SelectedIndex = 0;
        ProSections.ItemsSource = Sections;
        ProSections.SelectedIndex = 0;
        parseTimer.Tick += (_, _) => RefreshProFields();
    }

    private byte[] ReadByteText() => HexBytes.Parse(HexBox.Text, byteRadix);

    private void SetByteText(byte[] bytes)
    {
        parseTimer.Stop();
        settingByteText = true;
        HexBox.Text = HexBytes.Format(bytes, byteRadix);
        settingByteText = false;
    }

    private void ByteRepresentation_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ByteRepresentation.SelectedItem is not FormatOption<ByteRadix> option || option.Value == byteRadix)
            return;
        byte[]? bytes;
        try
        {
            bytes = hasDocument ? ReadByteText() : null;
        }
        catch (FormatException error)
        {
            ByteRepresentation.SelectedItem = ByteFormats.First(format => format.Value == byteRadix);
            Status.Text = $"Исправьте ввод перед сменой системы счисления. {error.Message}";
            return;
        }

        byteRadix = option.Value;
        if (bytes is null)
            return;
        SetByteText(bytes);
        ShowProFields(bytes);
        HighlightField(focusEditor: false);
        Status.Text = $"Основание редактора · {(int)byteRadix}";
    }

    private void HexBox_Changed(object sender, TextChangedEventArgs e)
    {
        if (!hasDocument || settingByteText)
            return;
        parseTimer.Stop();
        parseTimer.Start();
    }

    private void RefreshPro_Click(object sender, RoutedEventArgs e) => RefreshProFields();

    private void RefreshProFields()
    {
        parseTimer.Stop();
        try
        {
            ShowProFields(ReadByteText());
        }
        catch (FormatException error)
        {
            SetProFields(null);
            ProStatus.Text = error.Message;
        }
    }

    private SavedV1? ShowProFields(byte[] bytes)
    {
        try
        {
            SavedV1 parsed = SavedV1.Parse(bytes);
            SetProFields(parsed);
            ProStatus.Text = $"WXS v1 · {bytes.Length} байт";
            return parsed;
        }
        catch (InvalidDataException error)
        {
            SetProFields(null);
            ProStatus.Text = $"{error.Message} Байты доступны для правки.";
            return null;
        }
    }

    private void SetProFields(SavedV1? parsed)
    {
        proFields = parsed?.Fields().ToArray() ?? [];
        gemCounters = parsed?.ReadGems() ?? [];
        ShowSelectedSection();
    }

    private void TableRepresentation_Changed(object sender, SelectionChangedEventArgs e) => ShowSelectedSection();

    private void ProSections_Changed(object sender, SelectionChangedEventArgs e)
    {
        ShowSelectedSection();
        if (ActiveFields.SelectedItem is null && ActiveFields.Items.Count != 0)
            ActiveFields.SelectedIndex = 0;
        else
            HighlightField(focusEditor: false);
    }

    private void ShowSelectedSection()
    {
        if (FieldsGrid is null || CollectiblesGrid is null || GemCountersGrid is null || CollectionProgressGrid is null)
            return;

        SaveFieldGroup? collection = SelectedCollection;
        FieldsTitle.Text = collection switch
        {
            SaveFieldGroup.DragonSeeds => "Семена по картам",
            SaveFieldGroup.Fireflies => "Светлячки по картам",
            SaveFieldGroup.Gems => "Розовые гемы",
            SaveFieldGroup.QuestItems or SaveFieldGroup.LoomaItems => "Предметы по картам",
            _ => "Поля"
        };
        TableRepresentation.Visibility = collection is null ? Visibility.Visible : Visibility.Collapsed;
        CollectiblesGrid.Visibility = collection is null ? Visibility.Collapsed : Visibility.Visible;
        FieldsGrid.Visibility = collection is null ? Visibility.Visible : Visibility.Collapsed;
        GemCountersGrid.Visibility = collection == SaveFieldGroup.Gems ? Visibility.Visible : Visibility.Collapsed;
        CollectionProgressGrid.Visibility = CollectionSummary == CollectionProgressGrid ? Visibility.Visible : Visibility.Collapsed;
        if (collection is SaveFieldGroup group)
        {
            if (group == SaveFieldGroup.Gems)
                ShowGemCounters();
            else if (CollectionProgressGrid.Visibility == Visibility.Visible)
                ShowCollectionProgress(group);
            ShowCollectibles(group);
            return;
        }

        SaveField? selected = (FieldsGrid.SelectedItem as ProRow)?.Field;
        var section = (ProSection?)ProSections.SelectedItem;
        FieldDisplay display = (TableRepresentation.SelectedItem as FormatOption<FieldDisplay>)?.Value
            ?? FieldDisplay.Hexadecimal;
        ProRow[] rows = proFields
            .Where(field => section?.Group is not SaveFieldGroup selectedGroup || InSection(field, selectedGroup))
            .Select(field => new ProRow(field, field.FormatValue(display)))
            .ToArray();
        if (section?.Group == SaveFieldGroup.FairyStars)
        {
            string balance = rows.FirstOrDefault() is ProRow stars
                ? BinaryPrimitives.ReadInt32LittleEndian(stars.Field.Bytes.Span).ToString()
                : "—";
            FieldsTitle.Text = $"Баланс · {balance}";
        }
        rebuildingFields = true;
        FieldsGrid.ItemsSource = rows;
        if (selected is not null)
            FieldsGrid.SelectedItem = rows.FirstOrDefault(row => row.Field.StateOffset == selected.StateOffset
                && (selected.StateOffset is not null || row.Field.Offset == selected.Offset));
        rebuildingFields = false;
    }

    private void ShowGemCounters()
    {
        int? selected = (GemCountersGrid.SelectedItem as GemCounterRow)?.Number;
        GemCounterRow[] rows = SavedV1.GemRegions.Select((region, index) =>
        {
            GemGroup? counter = gemCounters.ElementAtOrDefault(index);
            SaveField? field = proFields.FirstOrDefault(field => field.StateOffset == SavedV1.GemCounterStateBase + index);
            return new GemCounterRow(index + 1, region, field, counter?.Stored, counter?.FromMask);
        }).ToArray();
        rebuildingFields = true;
        GemCountersGrid.ItemsSource = rows;
        GemCountersGrid.SelectedItem = rows.FirstOrDefault(row => row.Number == selected && row.Field is not null);
        rebuildingFields = false;
    }

    private void ShowCollectionProgress(SaveFieldGroup collection)
    {
        bool fireflies = collection == SaveFieldGroup.Fireflies;
        bool looma = collection == SaveFieldGroup.LoomaItems;
        int total = looma ? QuestItemCatalog.Looma.Count : fireflies ? 25 : 24;
        SaveField? mask = looma
            ? proFields.FirstOrDefault(field => field.StateOffset == SavedV1.ItemFlagsStateBase)
            : proFields.FirstOrDefault(field => field.Group == collection);
        string collected = "—";
        if (mask is not null)
        {
            uint itemBits = BinaryPrimitives.ReadUInt32LittleEndian(mask.Bytes.Span) & ((1u << total) - 1);
            collected = $"{BitOperations.PopCount(itemBits)} / {total}";
        }

        var count = new CollectionProgressRow("Собрано по маске", collected, mask, looma
            ? "Постоянные флаги получения материалов, включая уже переданные Луме."
            : "Число собранных предметов в дневнике.");
        CollectionProgressRow[] rows = collection switch
        {
            SaveFieldGroup.LoomaItems => [count],
            SaveFieldGroup.Fireflies => [count, ProgressField(SavedV1.PowerRankStateOffset, "Ступень силы",
                "Ролик открывает ступень 1. Пороги 5, 10, 15, 20 и 25 светлячков дают ступени 2–6.")],
            _ => [count, ProgressField(SavedV1.CurrentHpStateOffset, "Текущее HP при записи",
                "Здоровье Блум в момент сохранения."),
                ProgressField(SavedV1.MaximumHpStateOffset, "Максимальное HP",
                    "Семя повышает максимум на 1. При загрузке игра восстанавливает здоровье до этого значения.")]
        };

        int? selected = (CollectionProgressGrid.SelectedItem as CollectionProgressRow)?.Field?.StateOffset;
        rebuildingFields = true;
        CollectionProgressGrid.ItemsSource = rows;
        CollectionProgressGrid.SelectedItem = rows.FirstOrDefault(row => row.Field is not null && row.Field.StateOffset == selected);
        rebuildingFields = false;
    }

    private CollectionProgressRow ProgressField(int stateOffset, string label, string description)
    {
        SaveField? field = proFields.FirstOrDefault(field => field.StateOffset == stateOffset);
        string value = field?.FormatValue(FieldDisplay.UnsignedLittleEndian) ?? "—";
        return new CollectionProgressRow(label, value, field, description);
    }

    private void ShowCollectibles(SaveFieldGroup collection)
    {
        var selected = CollectiblesGrid.SelectedItem as CollectibleRow;
        bool inventory = collection is SaveFieldGroup.LoomaItems or SaveFieldGroup.QuestItems;
        CollectibleNumberColumn.Header = inventory ? "ID" : "№";
        CollectiblePlaceColumn.Header = inventory ? "Предмет и источник" : "Место получения";
        CollectibleStatusColumn.Header = collection == SaveFieldGroup.QuestItems ? "Флаг" : "Собрано";
        var catalogRows = collection switch
        {
            SaveFieldGroup.Gems => ReadGemRows(),
            SaveFieldGroup.QuestItems or SaveFieldGroup.LoomaItems => ReadQuestItemRows(collection),
            _ => ReadItemRows(collection)
        };
        CollectibleRow[] rows = catalogRows.OrderBy(row => row.MapId).ThenBy(row => row.Number).ToArray();
        var grouped = new ListCollectionView(rows);
        grouped.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CollectibleRow.MapTitle)));
        rebuildingFields = true;
        CollectiblesGrid.ItemsSource = grouped;
        if (selected?.Group == collection)
            CollectiblesGrid.SelectedItem = rows.FirstOrDefault(row => row.MapId == selected.MapId && row.Number == selected.Number);
        rebuildingFields = false;
    }

    private IEnumerable<CollectibleRow> ReadItemRows(SaveFieldGroup collection)
    {
        SaveField? mask = proFields.FirstOrDefault(field => field.Group == collection);
        var sources = collection == SaveFieldGroup.Fireflies ? CollectibleCatalog.Fireflies : CollectibleCatalog.DragonSeeds;
        return sources.SelectMany(source => source.Maps.Select(map => new CollectibleRow(collection, source.Number, map,
            source.Location, source.Dialogue, mask, source.Number - 1)));
    }

    private IEnumerable<CollectibleRow> ReadQuestItemRows(SaveFieldGroup collection)
    {
        var items = collection == SaveFieldGroup.LoomaItems ? QuestItemCatalog.Looma : QuestItemCatalog.Quest;
        SaveField? secondary = proFields.FirstOrDefault(field => field.StateOffset == SavedV1.ItemSecondaryFlagsStateOffset);
        foreach (var item in items)
        {
            int stateOffset = SavedV1.ItemFlagsStateBase + 4 * (item.Selector / 32);
            SaveField? primary = proFields.FirstOrDefault(field => field.StateOffset == stateOffset);
            string detail = item.NativeName;
            if (item.SecondaryBit is int bit && secondary is not null)
            {
                int byteIndex = bit / 8;
                bool set = (secondary.Bytes.Span[byteIndex] & (1 << (bit % 8))) != 0;
                detail += $"\nВторичный флаг · {(set ? "Да" : "Нет")} · байт 0x{secondary.Offset + byteIndex:X4} · бит {bit % 8}";
            }
            foreach (var map in item.Maps)
                yield return new CollectibleRow(collection, item.Selector, map, item.Location, null, primary,
                    item.Selector % 32, detail, item.Name);
        }
    }

    private IEnumerable<CollectibleRow> ReadGemRows()
    {
        var fieldsByOffset = proFields.Where(field => field.StateOffset.HasValue)
            .ToDictionary(field => field.StateOffset!.Value);
        foreach (var placement in GemCatalog.Placements)
        {
            for (int number = placement.First; number <= placement.Last; number++)
            {
                int offset = SavedV1.GemMaskStateOffset(placement.Region, number);
                fieldsByOffset.TryGetValue(offset, out SaveField? maskByte);
                string place = $"gem_{number:D2}";
                if (number <= placement.DoubledThrough)
                    place += " · 2 размещения";
                string? detail = placement.SharedWith is string map ? $"Общая отметка с {map}" : null;
                yield return new CollectibleRow(SaveFieldGroup.Gems, number, placement.Map, place, null,
                    maskByte, (number - 1) % 8, detail);
            }
        }
    }

    private static bool InSection(SaveField field, SaveFieldGroup group) => field.Group == group
        || group == SaveFieldGroup.Resources && field.Group == SaveFieldGroup.FairyStars
        || group == SaveFieldGroup.Collections && field.Group is (SaveFieldGroup.DragonSeeds or SaveFieldGroup.Fireflies);

    private void Field_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (rebuildingFields || e.AddedItems.Count == 0)
            return;
        if (CollectionSummary is DataGrid summary)
        {
            if (sender == summary)
                CollectiblesGrid.SelectedItem = null;
            else if (sender == CollectiblesGrid)
                summary.SelectedItem = null;
        }
        HighlightField(focusEditor: false);
    }

    private void Field_DoubleClick(object sender, MouseButtonEventArgs e) => HighlightField(focusEditor: true);

    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            HighlightField(focusEditor: true);
        }
    }

    private void HighlightField(bool focusEditor)
    {
        switch (ActiveFields.SelectedItem)
        {
            case GemCounterRow { Field: SaveField counter }:
                HighlightBytes(counter.Offset, counter.Size, focusEditor);
                break;
            case CollectionProgressRow { Field: SaveField progress }:
                HighlightBytes(progress.Offset, progress.Size, focusEditor);
                break;
            case CollectibleRow { ByteOffset: int offset }:
                HighlightBytes(offset, 1, focusEditor);
                break;
            case ProRow row:
                HighlightBytes(row.Field.Offset, row.Field.Size, focusEditor);
                break;
        }
    }

    private void HighlightBytes(int offset, int size, bool focusEditor)
    {
        try
        {
            HexBytes.Parse(HexBox.Text, offset, out int start, out int length, size, byteRadix);
            if (length == 0)
                return;
            if (focusEditor)
                HexBox.Focus();
            HexBox.Select(start, length);
            int line = HexBox.GetLineIndexFromCharacterIndex(start);
            if (line >= 0)
                HexBox.ScrollToLine(line);
        }
        catch (FormatException error)
        {
            Status.Text = error.Message;
        }
    }

    private sealed record ProSection(SaveFieldGroup? Group, string Title);
    private sealed record FormatOption<T>(T Value, string Title);
    private sealed record GemCounterRow(int Number, string Region, SaveField? Field, int? Stored, int? FromMask);
    private sealed record CollectionProgressRow(string Label, string Value, SaveField? Field, string Description)
    {
        public string Hint => Field is null ? Description : $"{Description}\n{Field.Location}";
    }
    private sealed record ProRow(SaveField Field, string Preview)
    {
        public string Address => Field.Address;
        public string Label => Field.Label;
        public string Location => Field.Location;
    }

    private sealed record CollectibleRow(SaveFieldGroup Group, int Number, CollectibleCatalog.Map Map, string Place,
        string? Dialogue, SaveField? Mask, int MaskBit, string? Detail = null, string? ItemName = null)
    {
        public int MapId => Map.Id;
        public string MapTitle => $"{Map.Id:D2} · {Map.Name}";
        public bool Conditional => Dialogue is not null;
        public int? ByteOffset => Mask?.Offset + MaskBit / 8;
        public string Collected => Mask is null ? "—" :
            (Mask.Bytes.Span[MaskBit / 8] & (1 << (MaskBit % 8))) != 0 ? "Да" : "Нет";
        public string Hint => $"{Place}{(Dialogue is null ? "" : $" · {Dialogue}")}" +
            (Detail is null ? "" : $"\n{Detail}") +
            (ByteOffset is int offset ? $"\nБайт 0x{offset:X4} · бит {MaskBit % 8}" : "");
    }
}
