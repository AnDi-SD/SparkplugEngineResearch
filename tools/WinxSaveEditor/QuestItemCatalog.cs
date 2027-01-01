using Map = WinxSaveEditor.CollectibleCatalog.Map;

namespace WinxSaveEditor;

internal static class QuestItemCatalog
{
    private static readonly Map Gardenia01 = new(1, "Гардения · Gardenia01");
    private static readonly Map Gardenia03 = new(3, "Гардения · Gardenia03");
    private static readonly Map Domino02 = new(5, "Домино · Domino02");
    private static readonly Map Domino03 = new(6, "Домино · Domino03");
    private static readonly Map Bms01 = new(9, "Болото · BMS01");
    private static readonly Map Bms02 = new(10, "Болото · BMS02");
    private static readonly Map Bms03 = new(11, "Болото · BMS03");
    private static readonly Map Bms04 = new(12, "Болото · BMS04");
    private static readonly Map Cloud01_01 = new(14, "Облачная Башня I · Cloud01_01");
    private static readonly Map Cloud01_02 = new(15, "Облачная Башня I · Cloud01_02");
    private static readonly Map Cloud02_02 = new(18, "Облачная Башня II · Cloud02_02");
    private static readonly Map Cloud02_03 = new(19, "Облачная Башня II · Cloud02_03");
    private static readonly Map RedF01 = new(23, "Красный Фонтан · RedF_01");
    private static readonly Map RedF02 = new(24, "Красный Фонтан · RedF_02");
    private static readonly Map Alfea01 = new(27, "Алфея · Alfea01_01");
    private static readonly Map Alfea02 = new(28, "Алфея · Alfea01_02");
    private static readonly Map Alfea03 = new(29, "Алфея · Alfea01_03");
    private static readonly Map AlfeaBroken01 = new(33, "Разрушенная Алфея · AlfeaBroken_01");
    private static readonly Map AlfeaBroken02 = new(34, "Разрушенная Алфея · AlfeaBroken_02");
    private static readonly Map AlfeaBroken03 = new(35, "Разрушенная Алфея · AlfeaBroken_03");

    private static readonly Map[] AlfeaGivenObjects = [Alfea01, Alfea02, Alfea03, AlfeaBroken01, AlfeaBroken02, AlfeaBroken03];
    private static readonly Map[] FaragondaBooks = [Alfea03, AlfeaBroken03];
    private static readonly Map[] Marcus = [AlfeaBroken01, AlfeaBroken03];
    private static readonly Map[] Cersei = [AlfeaBroken02];

    // Maps identify PC scene objects or the placement of the speaker for a dialogue flag.
    public static IReadOnlyList<Item> Looma { get; } =
    [
        new(0, "Ножницы", "OutfitScissors", "Подбор · scissors", [Alfea01], 1),
        new(1, "Шелкопряды", "OutfitSilkWorms", "Подбор · silkworms", [Bms02], 2),
        new(2, "Большой фиолетовый цветок", "OutfitGiantPurpleflower", "Подбор · h_flower", [Bms03], 3),
        new(3, "Снежинка цвета слоновой кости", "OutfitIvorySnowflake", "Подбор · snowflake", [Cloud01_02], 4),
        new(4, "Чешуя дракона", "OutfitDragonScale", "Подбор · d_scale", [RedF02], 6),
        new(5, "Зелёный кристалл", "OutfitGreenCrystal", "Подбор · crystal", [Domino02], 5),
        new(6, "Паучье зеркало", "OutfitSpiderWeb", "Подбор · mirror", [Cloud02_03], 7),
        new(7, "Кулон в виде ноты", "OutfitMusicNoteNecklace", "Квестовая выдача · MusicNote", AlfeaGivenObjects, 8),
    ];

    public static IReadOnlyList<Item> Quest { get; } =
    [
        new(8, "Серьга Стеллы 1", "Earrings1", "Подбор · earring_01", [Gardenia03], 0),
        new(9, "Серьга Стеллы 2", "Earrings2", "Подбор · earring_02", [Gardenia03], 0),
        new(10, "Очки Кнута", "KnutGlasses", "Подбор · k_glasses", [AlfeaBroken01], 25),
        new(11, "Растения для Флоры", "FloraPlants", "Подбор · carrot", [Gardenia01], 9),
        new(12, "Книга Амарил", "AmarylBook", "Квестовая выдача · AmarylBook", AlfeaGivenObjects, 10),
        new(13, "Книга Пии", "PiaBook", "Квестовая выдача · PiaBook", AlfeaGivenObjects, 11),
        new(14, "Книга Нессы", "NessaBook", "Квестовая выдача · NessaBook", AlfeaGivenObjects, 12),
        new(15, "Образец льда 1", "IceSample1", "Ледяной объект · KT_ice", [Domino02], 13),
        new(16, "Образец льда 2", "IceSample2", "Ледяной объект · KT_ice", [Domino03], 13),
        new(17, "Запчасти дроида", "SpareParts", "Квестовая выдача · DroidsParts", [RedF01], 14),
        new(18, "Дроид пойман", "DroidCaught", "Событие квеста Текны · размещение дроида", [RedF01]),
        new(19, "Хищное растение", "QuietusCarnivorous", "Подбор · mini_carni", [Bms03], 15),
        new(20, "Волос минотавра", "MinotaurHair", "Подбор · m_hair", [Cloud01_01], 16),
        new(21, "Книга Гризельды", "GriseldaBook", "Подбор · d_book", [Cloud01_01], 17),
        new(22, "Спасение Чечере", "RescuedCecere", "Событие · дверь cecere_door", [Cloud02_02]),
        new(23, "Черси · записка 1", "TalkCerseiNote1", "Диалог с Черси", Cersei, 18),
        new(24, "Маркус · записка 1", "TalkMarcusNote1", "Диалог с Маркусом", Marcus),
        new(25, "Черси · записка 2", "TalkCerseiNote2", "Диалог с Черси", Cersei, 19),
        new(26, "Маркус · записка 2", "TalkMarcusNote2", "Диалог с Маркусом", Marcus),
        new(27, "Черси · записка 3", "TalkCerseiNote3", "Диалог с Черси", Cersei, 20),
        new(28, "Маркус · записка 3", "TalkMarcusNote3", "Диалог с Маркусом", Marcus, 21),
        new(29, "Черси · записка 4", "TalkCerseiNote4", "Диалог с Черси", Cersei),
        new(30, "Маркус · записка 4", "TalkMarcusNote4", "Диалог с Маркусом", Marcus),
        new(31, "Черси · конец переписки", "FinalTalkCersei", "Диалог с Черси", Cersei),
        new(32, "Книга Фарагонды о драконах", "FaragondaDragonBook", "Подбор · f_book_01", FaragondaBooks, 22),
        new(33, "Книга Фарагонды о магии", "FaragondaMagicBook", "Подбор · f_book_02", FaragondaBooks, 23),
        new(34, "Книга Фарагонды о флоре", "FaragondaFloraBook", "Подбор · f_book_03", FaragondaBooks, 24),
        new(132, "Трофей Красного Фонтана", "RedFountain", "Загадка шкафа", [Alfea02], 27),
        new(133, "Трофей Облачной Башни", "CloudTower", "Загадка шкафа", [Alfea02], 28),
        new(134, "Трофей Красного Фонтана установлен", "RedFountainOnPedestal", "Событие · постамент portal_RedF", [Alfea01]),
        new(135, "Трофей Облачной Башни установлен", "CloudTowerOnPedestal", "Событие · постамент portal_CloudT", [Alfea01]),
        new(136, "Хрустальный шар Гриффин", "CrystalBall", "Подбор · Griffins_cristal_ball", [Cloud02_03]),
        new(143, "Спасение Килору", "BMSFairy1", "Событие · освобождение феи", [Bms01]),
        new(144, "Спасение Ралана", "BMSFairy2", "Событие · освобождение феи", [Bms03]),
        new(145, "Спасение Сирузы", "BMSFairy3", "Событие · освобождение феи", [Bms04]),
        new(147, "Записка Фарагонды", "FaragondaNote · группа 146", "Прочитать записку · note", [Alfea03], 26),
    ];

    internal sealed record Item(int Selector, string Name, string NativeName, string Location, Map[] Maps, int? SecondaryBit = null);
}
