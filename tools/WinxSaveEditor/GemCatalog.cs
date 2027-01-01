namespace WinxSaveEditor;

internal static class GemCatalog
{
    // Numbered nodes of gem_group in the original PC scenes. See docs/formats/wxs-save.md.
    internal static IReadOnlyList<Placement> Placements { get; } =
    [
        new(new(1, "Гардения · Gardenia01"), GemRegion.Gardenia, 1, 29),
        new(new(2, "Гардения · Gardenia02"), GemRegion.Gardenia, 30, 45),
        new(new(3, "Гардения · Gardenia03"), GemRegion.Gardenia, 46, 60),
        new(new(4, "Домино · Domino01"), GemRegion.Domino, 1, 4),
        new(new(5, "Домино · Domino02"), GemRegion.Domino, 5, 21),
        new(new(6, "Домино · Domino03"), GemRegion.Domino, 22, 35),
        new(new(7, "Домино · Domino04"), GemRegion.Domino, 36, 60),
        new(new(9, "Болото · BMS01"), GemRegion.Swamp, 1, 18),
        new(new(10, "Болото · BMS02"), GemRegion.Swamp, 19, 34),
        new(new(11, "Болото · BMS03"), GemRegion.Swamp, 35, 43),
        new(new(12, "Болото · BMS04"), GemRegion.Swamp, 44, 46),
        new(new(13, "Болото · BMS05"), GemRegion.Swamp, 47, 60),
        new(new(14, "Облачная Башня I · Cloud01_01"), GemRegion.CloudTowerOne, 1, 14),
        new(new(15, "Облачная Башня I · Cloud01_02"), GemRegion.CloudTowerOne, 15, 40),
        new(new(16, "Облачная Башня I · Cloud01_03"), GemRegion.CloudTowerOne, 41, 60),
        new(new(17, "Облачная Башня II · Cloud02_01"), GemRegion.CloudTowerTwo, 1, 17),
        new(new(18, "Облачная Башня II · Cloud02_02"), GemRegion.CloudTowerTwo, 18, 26),
        new(new(19, "Облачная Башня II · Cloud02_03"), GemRegion.CloudTowerTwo, 27, 44),
        new(new(20, "Облачная Башня II · Cloud02_04"), GemRegion.CloudTowerTwo, 45, 60),
        new(new(22, "Облачная Башня II · Cloud02_06"), GemRegion.CloudTowerTwo, 1, 9,
            SharedWith: "Cloud02_01", DoubledThrough: 5),
        new(new(23, "Красный Фонтан · RedF_01"), GemRegion.RedFountain, 1, 25),
        new(new(24, "Красный Фонтан · RedF_02"), GemRegion.RedFountain, 26, 35),
        new(new(25, "Красный Фонтан · RedF_03"), GemRegion.RedFountain, 36, 49),
        new(new(26, "Красный Фонтан · RedF_04"), GemRegion.RedFountain, 50, 60)
    ];

    internal sealed record Placement(CollectibleCatalog.Map Map, GemRegion Region, int First, int Last,
        string? SharedWith = null, int DoubledThrough = 0);
}
