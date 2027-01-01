using System.Buffers.Binary;
using System.IO;
using System.Numerics;

namespace WinxSaveEditor;

// PC SavedXX.wxs v1. Offsets below are file offsets with a zero-length name.
internal sealed class SavedV1
{
    private const int HeaderSize = 6;
    private const int BaseSize = 349;
    private const int LevelOffset = 0x00A;
    private const int StoryOffset = 0x00E;
    private const int PositionOffset = 0x012;
    private const int CurrentHpOffset = 0x01E;
    private const int MaximumHpOffset = 0x022;
    internal const int CurrentHpStateOffset = 0x01C;
    internal const int MaximumHpStateOffset = 0x020;
    internal const int PowerRankStateOffset = 0x0C4;
    internal const int ItemFlagsStateBase = 0x104;
    internal const int ItemSecondaryFlagsStateOffset = 0x118;
    private const int GemsOffset = 0x07E;
    private const int GemMaskStateBase = 0x07C;
    internal const int GemCounterStateBase = 0x0AC;
    private const int GemGroupSize = 9;
    private const int GemGroups = 6;
    private const int SpentGemsOffset = 0x0C3;
    private const int FairyStarsOffset = 0x0C7;
    private static readonly int[] GemMaskColumnsByCounter = [0, 4, 1, 2, 5, 3];
    internal static IReadOnlyList<string> GemRegions { get; } = ["Гардения", "Домино", "Болото", "Облачная Башня I",
        "Облачная Башня II", "Красный Фонтан"];

    private readonly byte[] bytes;
    private readonly int nameLength;

    private SavedV1(byte[] bytes, int nameLength)
    {
        this.bytes = bytes;
        this.nameLength = nameLength;
    }

    public uint Level => Word(LevelOffset);
    public uint Story => Word(StoryOffset);
    public uint CurrentHp => Word(CurrentHpOffset);
    public uint MaximumHp => Word(MaximumHpOffset);
    public uint SpentGems => Word(SpentGemsOffset);
    public uint FairyStars => Word(FairyStarsOffset);

    public static byte[] CreateNew()
    {
        var result = new byte[BaseSize];
        Set(0, 1);
        Set(LevelOffset, 1);
        Set(StoryOffset, 1);
        // Initial checkpoint in the PC Gardenia slot.
        Set(PositionOffset, BitConverter.SingleToUInt32Bits(-2356));
        Set(PositionOffset + 4, BitConverter.SingleToUInt32Bits(225));
        Set(PositionOffset + 8, BitConverter.SingleToUInt32Bits(1117));
        Set(CurrentHpOffset, 6);
        Set(MaximumHpOffset, 6);
        Set(0x12D, 2);
        Set(0x131, 1);
        Set(0x139, 3);
        return result;

        void Set(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(offset), value);
    }

    public static SavedV1 Parse(byte[] bytes)
    {
        if (bytes.Length < HeaderSize)
            throw new InvalidDataException("Заголовок WXS обрезан.");
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        if (version != 1)
            throw new InvalidDataException($"Версия {version}. Поддерживается PC WXS v1.");
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
        int expected = BaseSize + nameLength;
        if (bytes.Length != expected)
            throw new InvalidDataException($"Размер WXS v1: {bytes.Length} байт, ожидается {expected}.");
        return new SavedV1(bytes, nameLength);
    }

    public GemGroup[] ReadGems()
    {
        var groups = new GemGroup[GemGroups];
        for (int group = 0; group < groups.Length; group++)
        {
            int offset = nameLength + GemsOffset + GemMaskColumnsByCounter[group] * GemGroupSize;
            ReadOnlySpan<byte> mask = bytes.AsSpan(offset, GemGroupSize - 1);
            int collected = 0;
            foreach (byte value in mask)
                collected += BitOperations.PopCount((uint)value);
            int counter = nameLength + GemsOffset + (group + 1) * GemGroupSize - 1;
            groups[group] = new GemGroup(group + 1, bytes[counter], collected,
                (mask[^1] & 0xF0) != 0);
        }
        return groups;
    }

    public static int GemMaskStateOffset(GemRegion region, int number) =>
        GemMaskStateOffset(GemMaskColumnsByCounter[(int)region], (number - 1) / 8);

    private static int GemMaskStateOffset(int column, int row) => GemMaskStateBase + row * GemGroups + column;

    public byte[] PrepareSimple(bool restoreHealth)
    {
        ReadOnlySpan<byte> name = bytes.AsSpan(HeaderSize, nameLength);
        if (!name.IsEmpty && (name[^1] != 0 || name[..^1].Contains((byte)0)))
            throw new InvalidDataException("Строка заголовка отличается от формата штатной записи игры.");
        for (int axis = 0; axis < 3; axis++)
            if (!float.IsFinite(BitConverter.UInt32BitsToSingle(Word(PositionOffset + axis * 4))))
                throw new InvalidDataException("В сохранении недопустимые координаты персонажа.");
        if (Level == 0 || MaximumHp == 0)
            throw new InvalidDataException("В сохранении отсутствует уровень или максимум HP.");
        if (!restoreHealth && CurrentHp > MaximumHp)
            throw new InvalidDataException("Записанное HP больше максимума. Выберите восстановление HP.");

        GemGroup[] groups = ReadGems();
        if (groups.Any(group => group.HasOutsideBits))
            throw new InvalidDataException("В маске Gems есть биты за пределами 60 позиций группы.");
        if (SpentGems > groups.Sum(group => group.FromMask))
            throw new InvalidDataException("Потрачено больше Gems, чем отмечено в масках. Проверьте исходную точку.");

        byte[] result = (byte[])bytes.Clone();
        foreach (GemGroup group in groups)
            result[nameLength + GemsOffset + group.Number * GemGroupSize - 1] = (byte)group.FromMask;
        if (restoreHealth)
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(nameLength + CurrentHpOffset), MaximumHp);
        return result;
    }

    public IEnumerable<SaveField> Fields()
    {
        yield return Field(SaveFieldGroup.Header, "Версия WXS", 0, 4);
        yield return Field(SaveFieldGroup.Header, "Длина строки в байтах", 4, 2);
        if (nameLength != 0)
            yield return Field(SaveFieldGroup.Header, "Строка заголовка", HeaderSize, nameLength);

        foreach (var (offset, state, width, count) in PayloadBeforeGems)
            for (int i = 0; i < count; i++)
                yield return PayloadField(offset + i * width, state + i * width, width);

        for (int column = 0; column < GemGroups; column++)
        {
            int offset = GemsOffset + column * GemGroupSize;
            string maskRegion = GemRegions[Array.IndexOf(GemMaskColumnsByCounter, column)];
            for (int row = 0; row < GemGroupSize - 1; row++)
                yield return Field(SaveFieldGroup.Collections, $"Gems · {maskRegion} · байт {row + 1}",
                    nameLength + offset + row, 1, GemMaskStateOffset(column, row));
            yield return Field(SaveFieldGroup.Resources, $"Собрано Gems · {GemRegions[column]}",
                nameLength + offset + GemGroupSize - 1, 1, GemCounterStateBase + column);
        }

        foreach (var (offset, state, width, count) in PayloadAfterGems)
            for (int i = 0; i < count; i++)
                yield return PayloadField(offset + i * width, state + i * width, width);
    }

    private uint Word(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(nameLength + offset));

    private SaveField Field(SaveFieldGroup group, string label, int offset, int width, int? state = null) =>
        new(group, label, offset, width, bytes.AsMemory(offset, width), state);

    private SaveField PayloadField(int offset, int state, int width)
    {
        var (group, label) = DescribePayloadField(state);
        return Field(group, label, nameLength + offset, width, state);
    }

    // See the semantic audit in docs/formats/wxs-save.md for the scope of each label.
    private static (SaveFieldGroup Group, string Label) DescribePayloadField(int state) => state switch
    {
        0x008 => (SaveFieldGroup.Checkpoint, "ID уровня"),
        0x00C => (SaveFieldGroup.Checkpoint, "Стадия сюжета"),
        0x010 => (SaveFieldGroup.Checkpoint, "Позиция Блум XYZ"),
        CurrentHpStateOffset => (SaveFieldGroup.Abilities, "Текущее HP при записи"),
        MaximumHpStateOffset => (SaveFieldGroup.Abilities, "Максимальное HP"),
        0x024 => (SaveFieldGroup.Fireflies, "Светлячки · маска сбора"),
        0x028 => (SaveFieldGroup.DragonSeeds, "Семена дракона · маска сбора"),
        0x02C or 0x030 => (SaveFieldGroup.Collections, $"Галерея · маска сбора {(state - 0x02C) / 4 + 1}"),
        >= 0x034 and <= 0x064 => (SaveFieldGroup.Story, $"Сюжетные флаги · маска {(state - 0x034) / 4 + 1}"),
        >= 0x068 and <= 0x070 => (SaveFieldGroup.Abilities, $"Обучение · маска {(state - 0x068) / 4 + 1}"),
        0x074 or 0x078 => (SaveFieldGroup.Collections, $"Коллекции · маска {(state - 0x074) / 4 + 1}"),
        0x0B4 or 0x0B8 => (SaveFieldGroup.Story, $"Флаги продвижения · маска {(state - 0x0B4) / 4 + 1}"),
        0x0BD => (SaveFieldGroup.Abilities, "Разрешение атак"),
        0x0BE => (SaveFieldGroup.Abilities, "Ограничение атак"),
        0x0BF => (SaveFieldGroup.Story, "Триггер кольца Стеллы"),
        PowerRankStateOffset => (SaveFieldGroup.Abilities, "Ступень силы от светлячков"),
        0x0CC => (SaveFieldGroup.Resources, "Потрачено Gems"),
        0x0D0 => (SaveFieldGroup.FairyStars, "Баланс Fairy Stars"),
        >= ItemFlagsStateBase and <= 0x114 => (SaveFieldGroup.Items, $"Предметы и покупки · маска {(state - ItemFlagsStateBase) / 4 + 1}"),
        ItemSecondaryFlagsStateOffset => (SaveFieldGroup.Items, "Доступность и удержание предметов"),
        0x11C => (SaveFieldGroup.Quests, "Доступность побочных квестов"),
        0x120 => (SaveFieldGroup.Quests, "Завершение побочных квестов"),
        0x124 => (SaveFieldGroup.Items, "Доступность в Fashion · селектор 8"),
        >= 0x126 and <= 0x12D => (SaveFieldGroup.Items, $"Доступность в Fashion · селектор {state - 0x126}"),
        >= 0x130 and <= 0x13C => (SaveFieldGroup.Interface, $"Слово менеджера +0x{0x218 + state - 0x130:X3}"),
        0x140 => (SaveFieldGroup.Cinematics, "Запуск роликов 0–31"),
        0x144 => (SaveFieldGroup.Cinematics, "Запуск роликов 32–63"),
        0x148 => (SaveFieldGroup.Cinematics, "Запуск роликов 64–81"),
        0x0C0 => (SaveFieldGroup.Unknown, "Profile +0x6EC"),
        0x0C8 => (SaveFieldGroup.Unknown, "Profile +0x6E8"),
        >= 0x0D4 and <= 0x100 => (SaveFieldGroup.Unknown, $"Profile +0x{0x2C7C + state - 0x0D4:X4}"),
        0x125 => (SaveFieldGroup.Unknown, "Менеджер квестов +0x155"),
        >= 0x14C and <= 0x151 => (SaveFieldGroup.Unknown, $"Profile +0x{0x2CAE + state - 0x14C:X4}"),
        0x152 => (SaveFieldGroup.Unknown, "Profile +0x2CAC"),
        0x153 => (SaveFieldGroup.Unknown, "Profile +0x2CAD"),
        0x154 => (SaveFieldGroup.Unknown, "Profile +0x2CB4"),
        >= 0x160 and <= 0x162 => (SaveFieldGroup.Unknown, $"Profile +0x{0x440 + state - 0x160:X3}"),
        _ => (SaveFieldGroup.Unknown, "Назначение неизвестно")
    };

    private static readonly (int Offset, int State, int Width, int Count)[] PayloadBeforeGems =
    [
        (0x006, 0x004, 4, 3), (0x012, 0x010, 12, 1), (0x01E, 0x01C, 4, 6),
        (0x036, 0x034, 4, 13), (0x06A, 0x068, 4, 3), (0x076, 0x074, 4, 2)
    ];

    private static readonly (int Offset, int State, int Width, int Count)[] PayloadAfterGems =
    [
        (0x0B4, 0x0BD, 1, 3), (0x0B7, 0x0C0, 4, 17), (0x0FB, 0x104, 4, 5),
        (0x10F, 0x0B4, 4, 2), (0x117, 0x118, 4, 3), (0x123, 0x124, 1, 2),
        (0x125, 0x126, 1, 8), (0x12D, 0x130, 4, 4), (0x13D, 0x140, 4, 3),
        (0x149, 0x14C, 1, 6), (0x14F, 0x152, 1, 3), (0x152, 0x158, 4, 2),
        (0x15A, 0x160, 1, 3)
    ];
}

internal sealed record GemGroup(int Number, int Stored, int FromMask, bool HasOutsideBits);

// Matches the counter column in WXS. The mask columns use a different order.
internal enum GemRegion { Gardenia, Domino, Swamp, CloudTowerOne, CloudTowerTwo, RedFountain }

internal enum SaveFieldGroup
{
    Checkpoint,
    DragonSeeds,
    Fireflies,
    Gems,
    FairyStars,
    Resources,
    Collections,
    Abilities,
    Story,
    Quests,
    QuestItems,
    LoomaItems,
    Items,
    Cinematics,
    Interface,
    Header,
    Unknown
}

internal sealed record SaveField(SaveFieldGroup Group, string Label, int Offset, int Size, ReadOnlyMemory<byte> Bytes, int? StateOffset)
{
    public string Address => $"0x{Offset:X4}";
    public string Location => StateOffset is int state ? $"Файл {Address} · SavedState +0x{state:X3}" : $"Файл {Address}";

    public string Preview => HexBytes.Preview(Bytes.Span);
    public string FormatValue(FieldDisplay display) => display switch
    {
        FieldDisplay.Binary => HexBytes.Preview(Bytes.Span, ByteRadix.Binary),
        FieldDisplay.Octal => HexBytes.Preview(Bytes.Span, ByteRadix.Octal),
        FieldDisplay.Decimal => HexBytes.Preview(Bytes.Span, ByteRadix.Decimal),
        FieldDisplay.UnsignedLittleEndian => Size switch
        {
            1 => Bytes.Span[0].ToString(),
            2 => BinaryPrimitives.ReadUInt16LittleEndian(Bytes.Span).ToString(),
            4 => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.Span).ToString(),
            _ => Preview
        },
        _ => Preview
    };
}

internal enum FieldDisplay { Hexadecimal, Binary, Octal, Decimal, UnsignedLittleEndian }
