namespace WinxSaveEditor;

internal static class CollectibleCatalog
{
    private static readonly Map Alfea01 = new(27, "Алфея · Alfea01_01");
    private static readonly Map Alfea02 = new(28, "Алфея · Alfea01_02");
    private static readonly Map Alfea03 = new(29, "Алфея · Alfea01_03");
    private static readonly Map AlfeaNight01 = new(30, "Ночная Алфея · AlfeaNight_01");
    private static readonly Map AlfeaNight02 = new(31, "Ночная Алфея · AlfeaNight_02");
    private static readonly Map AlfeaNight03 = new(32, "Ночная Алфея · AlfeaNight_03");
    private static readonly Map AlfeaBroken01 = new(33, "Разрушенная Алфея · AlfeaBroken_01");
    private static readonly Map AlfeaBroken02 = new(34, "Разрушенная Алфея · AlfeaBroken_02");
    private static readonly Map AlfeaBroken03 = new(35, "Разрушенная Алфея · AlfeaBroken_03");

    private static readonly Map[] WizgizMaps = [Alfea03, AlfeaNight03, AlfeaBroken03];
    private static readonly Map[] FloraMaps = [Alfea02, Alfea03, AlfeaNight02, AlfeaNight03, AlfeaBroken01, AlfeaBroken03];
    private static readonly Map[] PalladiumMaps = [Alfea01, Alfea03, AlfeaBroken03];

    // See docs/formats/wxs-save.md under «Семена дракона».
    public static IReadOnlyList<Source> DragonSeeds { get; } =
    [
        new(1, "Сундук chest03", [new(1, "Гардения · Gardenia01")]),
        new(2, "Квестовый объект dseed", [new(9, "Болото · BMS01")]),
        new(3, "Сундук chest02", [new(1, "Гардения · Gardenia01")]),
        new(4, "Сундук chest01", [new(2, "Гардения · Gardenia02")]),
        new(5, "Сундук chest03", [new(3, "Гардения · Gardenia03")]),
        new(6, "Сундук chest02", [new(3, "Гардения · Gardenia03")]),
        new(7, "Сундук chest01", [new(9, "Болото · BMS01")]),
        new(8, "Сундук CHEST01", [new(14, "Облачная Башня I · Cloud01_01")]),
        new(9, "Сундук chest03", [new(15, "Облачная Башня I · Cloud01_02")]),
        new(10, "Сундук chest01", [new(16, "Облачная Башня I · Cloud01_03")]),
        new(11, "Сундук chest11", [new(7, "Домино · Domino04")]),
        new(12, "Сундук chest02", [new(7, "Домино · Domino04")]),
        new(13, "Сундук chest03", [new(23, "Красный Фонтан · RedF_01")]),
        new(14, "Сундук chest02", [new(17, "Облачная Башня II · Cloud02_01")]),
        new(15, "Сундук chest01", [new(12, "Болото · BMS04")]),
        new(15, "Визгис · первая награда галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(16, "Визгис · 8 предметов галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(17, "Визгис · 24 предмета галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(18, "Визгис · 40 предметов галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(19, "Кнут · награда за квест", [AlfeaBroken01, AlfeaBroken03], "eolSq_02c"),
        new(20, "Флора · награда за квест", FloraMaps, "eolSq_03c"),
        new(21, "Палладиум · награда за квест", PalladiumMaps, "eolSq_05c"),
        new(22, "Саладин · награда за квест", [AlfeaBroken01, AlfeaBroken03], "eolSq_10d"),
        new(23, "Маркус · награда за квест", [AlfeaBroken01, AlfeaBroken03], "eolSq_11j"),
        new(23, "Черси · награда за квест", [AlfeaBroken02], "eolSq_11k"),
        new(24, "Фарагонда · награда за квест", [Alfea03, AlfeaNight01, AlfeaNight03, AlfeaBroken03], "eolSq_12i"),
    ];

    // FireFly1..FireFly25, item selectors 59..83 in the original PC executable.
    public static IReadOnlyList<Source> Fireflies { get; } =
    [
        new(1, "Сундук chest02", [new(2, "Гардения · Gardenia02")]),
        new(2, "Сундук chest04", [new(1, "Гардения · Gardenia01")]),
        new(3, "Сундук chest04", [new(3, "Гардения · Gardenia03")]),
        new(4, "Сундук chest02", [new(9, "Болото · BMS01")]),
        new(5, "Сундук chest04", [new(23, "Красный Фонтан · RedF_01")]),
        new(6, "Сундук chest02", [new(26, "Красный Фонтан · RedF_04")]),
        new(7, "Сундук chest01", [new(11, "Болото · BMS03")]),
        new(8, "Сундук CHEST02", [new(14, "Облачная Башня I · Cloud01_01")]),
        new(9, "Сундук CHEST04", [new(14, "Облачная Башня I · Cloud01_01")]),
        new(10, "Сундук chest01", [new(4, "Домино · Domino01")]),
        new(11, "Сундук chest01", [new(6, "Домино · Domino03")]),
        new(12, "Сундук chest01", [new(23, "Красный Фонтан · RedF_01")]),
        new(13, "Сундук chest", [new(25, "Красный Фонтан · RedF_03")]),
        new(14, "Сундук chest01", [new(19, "Облачная Башня II · Cloud02_03")]),
        new(15, "Сундук chest", [new(21, "Облачная Башня II · Cloud02_05")]),
        new(16, "Визгис · 16 предметов галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(17, "Визгис · 32 предмета галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(18, "Визгис · 48 предметов галереи", WizgizMaps, "eolAf_04 / eolAf_05"),
        new(19, "Стелла · награда за квест",
            [Alfea01, Alfea02, Alfea03, AlfeaNight01, AlfeaNight02, AlfeaNight03, AlfeaBroken01, AlfeaBroken03], "eolSq_01d"),
        new(20, "Визгис · награда за квест", WizgizMaps, "eolSq_04i"),
        new(21, "Текна · награда за квест",
            [Alfea02, Alfea03, AlfeaNight02, AlfeaNight03, AlfeaBroken01, AlfeaBroken03], "eolSq_06c"),
        new(22, "Флора · награда за квест", FloraMaps, "eolSq_07c"),
        new(23, "Гризельда · награда за квест",
            [Alfea01, Alfea02, AlfeaNight01, AlfeaNight02, AlfeaBroken02, AlfeaBroken03], "eolSq_09b"),
        new(24, "Маркус · развилка квеста с Черси", [AlfeaBroken01, AlfeaBroken03], "eolSq_11j · сюжетный бит 241 установлен"),
        new(24, "Черси · развилка квеста с Маркусом", [AlfeaBroken02], "eolSq_11k · сюжетный бит 241 установлен"),
        new(25, "Палладиум · награда за квест", [Alfea01, Alfea03, AlfeaNight03, AlfeaBroken03], "eolZZSq_13c"),
    ];

    internal sealed record Map(int Id, string Name);
    internal sealed record Source(int Number, string Location, Map[] Maps, string? Dialogue = null);
}
