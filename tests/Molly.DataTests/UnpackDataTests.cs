using System.Net;
using System.Text.Json;
using Molly.Classes;
using Molly.Crafting;
using Molly.HokhanCost;
using Molly.MagicResistance;
using Molly.Unpack;

// 게임 데이터(2026-11-21 저장소 기준)와 같은 마도저항 기준값·일정과 2026-12-17 혹한 장비 범위. 마도저항·혹한 비용 테스트가 함께 씁니다.
internal static class TestMagicResistance
{
    private static DateTimeOffset Kst(string time) => DateTimeOffset.Parse(time + "+09:00", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>카브락 매우 어려움이 열리기 전(어려움까지 열림)인 2026-11-21 정오.</summary>
    public static DateTimeOffset Now { get; } = Kst("2026-11-21 12:00:00");

    public static MagicResistanceData Data { get; } = new(
    [
        new(3, 2, "Hard", "어려움", 12, 0, 1_000, 1_600), new(3, 2, "VeryHard_2", "매우 어려움2", 101, 0, 2_500, 3_000),
        new(3, 2, "Hell_1", "지옥1", 200, 1, 3_500, 4_400), new(3, 2, "Hell_2", "지옥2", 201, 2, 6_000, 6_600),
        new(3, 2, "Hell_3", "지옥3", 202, 3, 7_200, 7_800), new(3, 2, "Hell_4", "지옥4", 203, 4, 8_500, 9_000),
    ],
    [
        new(Kst("2026-11-16 06:00:00"), Kst("2026-11-23 06:00:00"), 3, Open(2, "Hard", "Hell_1", "Hell_2", "Hell_3", "Hell_4", "Normal", "VeryHard", "VeryHard_2")),
        new(Kst("2026-11-23 06:00:00"), Kst("2026-11-30 06:00:00"), 3, Open(2, "Hard", "Hell_1", "Hell_2", "Hell_3", "Hell_4", "Normal", "VeryHard", "VeryHard_2")),
    ],
    [
        new("WindElemental", "에이렐", "VeryHard", "매우 어려움", 3_000, 3_500),
        new("GairechDragon", "카브락", "Hard", "어려움", 3_100, 3_700),
        new("GairechDragon", "카브락", "VeryHard", "매우 어려움", 3_900, 4_400),
        new("Lich_Relics", "적월의 스카스", "VeryHard", "매우 어려움", 3_400, 4_000),
    ],
    [
        new(Kst("2026-11-16 06:00:00"), Kst("2026-11-23 06:00:00"),
            [new("Lich_Relics", "VeryHard"), new("GairechDragon", "Hard"), new("WindElemental", "VeryHard"), new("WhiteSuccubus", "VeryHard")]),
        new(Kst("2026-11-23 06:00:00"), Kst("2026-11-30 06:00:00"),
            [new("Lich_Relics", "VeryHard"), new("GairechDragon", "VeryHard"), new("WindElemental", "VeryHard"), new("WhiteSuccubus", "VeryHard")]),
    ],
    [
        new("Breakthrough_Season_03", 20, "관문의 서큐버스", 3_400, 4_400),
        new("Breakthrough_Season_03", 21, "관문의 쌍둥이 오거", 4_400, 5_400), new("Breakthrough_Season_03", 22, "관문의 에더르 결투자", 5_000, 6_000),
        new("Breakthrough_Season_03", 23, "관문의 망령 주술사", 5_600, 6_600), new("Breakthrough_Season_03", 24, "관문의 스카드블랙", 6_200, 7_200),
        new("Breakthrough_Season_03", 25, "관문의 코볼트 채굴단", 6_800, 7_800), new("Breakthrough_Season_03", 26, "관문의 망령 검사", 7_200, 8_200),
        new("Breakthrough_Season_03", 27, "관문의 드로흐에넴", 7_600, 8_600), new("Breakthrough_Season_03", 28, "관문의 에더르 모래 지배자", 8_000, 9_000),
        new("Breakthrough_Season_03", 29, "관문의 천둥걸음 골렘", 8_000, 9_000), new("Breakthrough_Season_03", 30, "관문의 트리울", 8_000, 9_000),
    ],
    [new("Breakthrough_Season_03", Kst("2026-11-05 06:00:00"), Kst("2026-12-17 06:00:00"))],
    new Dictionary<ArcaneEquipmentPart, EquipmentResistanceRange>
    {
        [ArcaneEquipmentPart.Weapon] = new(1_100, 1_820),
        [ArcaneEquipmentPart.Armor] = new(550, 910),
        [ArcaneEquipmentPart.Necklace] = new(550, 910),
        [ArcaneEquipmentPart.Ring] = new(550, 910),
    });

    public static AbyssOpen[] Open(int part, params string[] difficulties) => difficulties.Select(x => new AbyssOpen(part, x)).ToArray();

    public static HokhanGrowth Growth { get; } = HokhanGrowth.From(Data);
}

/// <summary>클래스·마도저항 데이터셋과 여러 데이터의 커밋 확인 공유.</summary>
internal static class UnpackDataTests
{
    private const string Commit = "3333333333333333333333333333333333333333";

    private static readonly IReadOnlyDictionary<string, string> s_Sheets = new Dictionary<string, string>
    {
        ["CombatJob"] = Sheet("CombatJob",
            """{"Id":"Warrior","ShowClass":true,"Order":1,"DisplayName":"견습 전사","CombatJobType":"BasicCombatJob"}""",
            """{"Id":"HighWarrior","ShowClass":true,"Order":4,"DisplayName":"전사","CombatJobType":"FirstAdvanceCombatJob"}""",
            """{"Id":"SwordMaster","ShowClass":true,"Order":3,"DisplayName":"검술사 ","CombatJobType":"FirstAdvanceCombatJob"}""",
            """{"Id":"Barbarian","ShowClass":false,"Order":2,"DisplayName":"바바리안","CombatJobType":"FirstAdvanceCombatJob"}"""),
        ["AbyssDungeonGroup"] = Sheet("AbyssDungeonGroup",
            """{"Id":"SunkenRuin","Season":"Abyss_Season_01","SeasonNumber":-1}""",
            """{"Id":"IllusionAnchorage","Season":"Abyss_Season_03","SeasonNumber":2}""",
            """{"Id":"CaveofMadness","Season":"Abyss_Season_03","SeasonNumber":2}"""),
        ["AbyssDungeonDifficulty"] = Sheet("AbyssDungeonDifficulty",
            """{"Id":"Hard","Raw":12,"HellStep":0,"DisplayName":"어려움"}""",
            """{"Id":"VeryHard_2","Raw":101,"HellStep":0,"DisplayName":"매우 어려움2"}""",
            """{"Id":"Hell_1","Raw":200,"HellStep":1,"DisplayName":"지옥1"}""",
            """{"Id":"Hell_2","Raw":201,"HellStep":2,"DisplayName":"지옥2"}""",
            """{"Id":"Hell_5","Raw":204,"HellStep":5,"DisplayName":"지옥5"}"""),
        ["AbyssDungeon"] = Sheet("AbyssDungeon",
            // 기준이 없는 지옥5는 담지 않습니다. 어느 난이도가 열렸는지는 일정으로 정합니다.
            """{"Id":"Abyss_SunkenRuin_Hell_Lv1","Group":"SunkenRuin","Difficulty":"Hell_1","RequiredArcaneResistance":100,"ArcanePressure":200}""",
            """{"Id":"Abyss_IllusionAnchorage_S3_Lv2","Group":"IllusionAnchorage","Difficulty":"Hard","RequiredArcaneResistance":1000,"ArcanePressure":1600}""",
            """{"Id":"Abyss_IllusionAnchorage_S3_Lv4","Group":"IllusionAnchorage","Difficulty":"VeryHard_2","RequiredArcaneResistance":2500,"ArcanePressure":3000}""",
            """{"Id":"Abyss_IllusionAnchorage_S3_Hell_Lv2","Group":"IllusionAnchorage","Difficulty":"Hell_2","RequiredArcaneResistance":6000,"ArcanePressure":6600}""",
            """{"Id":"Abyss_IllusionAnchorage_S3_Hell_Lv1","Group":"IllusionAnchorage","Difficulty":"Hell_1","RequiredArcaneResistance":3500,"ArcanePressure":4400}""",
            """{"Id":"Abyss_CaveofMadness_S3_Hell_Lv1","Group":"CaveofMadness","Difficulty":"Hell_1","RequiredArcaneResistance":3500,"ArcanePressure":4400}""",
            """{"Id":"Abyss_CaveofMadness_S3_Hell_Lv5","Group":"CaveofMadness","Difficulty":"Hell_5","RequiredArcaneResistance":0,"ArcanePressure":0}"""),
        ["AbyssDungeonSchedule"] = Sheet("AbyssDungeonSchedule",
            // 10/19 전에는 매우 어려움2·지옥2가 열리지 않았습니다.
            """{"Id":"Abyss_S1_Week1","Season":"Abyss_Season_01","Time":{"Item1":"KST","Item2":"2026-01-05 06:00:00","Item3":"2026-01-12 06:00:00"},"ActiveDungeons":[{"DungeonGroup":"SunkenRuin","ActiveDifficulties":"Hell_1"}]}""",
            """{"Id":"Abyss_S3_Week15","Season":"Abyss_Season_03","Time":{"Item1":"KST","Item2":"2026-10-12 06:00:00","Item3":"2026-10-19 06:00:00"},"ActiveDungeons":[{"DungeonGroup":"IllusionAnchorage","ActiveDifficulties":"Normal, Hard, Hell_1"}]}""",
            """{"Id":"Abyss_S3_Week16","Season":"Abyss_Season_03","Time":{"Item1":"KST","Item2":"2026-10-19 06:00:00","Item3":"2026-10-26 06:00:00"},"ActiveDungeons":[{"DungeonGroup":"IllusionAnchorage","ActiveDifficulties":"Normal, Hard, VeryHard_2, Hell_1"},{"DungeonGroup":"CaveofMadness","ActiveDifficulties":"Hard, VeryHard_2, Hell_1, Hell_2, Hell_5"}]}"""),
        ["RaidGroup"] = Sheet("RaidGroup",
            """{"Id":"Lich_Relics","DisplayName":"적월의 스카스"}""",
            """{"Id":"GairechDragon","DisplayName":"카브락"}""",
            """{"Id":"WhiteSuccubus","DisplayName":"화이트 서큐버스"}"""),
        ["RaidDifficulty"] = Sheet("RaidDifficulty",
            """{"Id":"Hard","Raw":10,"DisplayName":"어려움"}""",
            """{"Id":"VeryHard","Raw":100,"DisplayName":"매우 어려움"}"""),
        ["Raid"] = Sheet("Raid",
            // 솔로 행이 먼저 나와도 파티 행 값을 씁니다. 마도 압력이 없는 화이트 서큐버스는 담지 않습니다.
            """{"Id":"WhiteSuccubus_VeryHard","RaidGroup":"WhiteSuccubus","RaidDifficulty":"VeryHard","PlayMode":"Party","RequiredArcaneResistance":0,"ArcanePressure":0}""",
            """{"Id":"Gairech_Hard_Single","RaidGroup":"GairechDragon","RaidDifficulty":"Hard","PlayMode":"Solo","RequiredArcaneResistance":1,"ArcanePressure":2}""",
            """{"Id":"Gairech_Hard","RaidGroup":"GairechDragon","RaidDifficulty":"Hard","PlayMode":"Party","RequiredArcaneResistance":3100,"ArcanePressure":3700}""",
            """{"Id":"Gairech_VeryHard","RaidGroup":"GairechDragon","RaidDifficulty":"VeryHard","PlayMode":"Party","RequiredArcaneResistance":3900,"ArcanePressure":4400}""",
            """{"Id":"Lich_Relics_Hard","RaidGroup":"Lich_Relics","RaidDifficulty":"VeryHard","PlayMode":"Party","RequiredArcaneResistance":3400,"ArcanePressure":4000}"""),
        ["RaidSchedule"] = Sheet("RaidSchedule",
            """{"Id":"Raid_S2_Week21","Time":{"Item1":"UTC","Item2":"2026-11-15 21:00:00","Item3":"2026-11-22 21:00:00"},"ActiveRaids":[{"RaidGroup":"Lich_Relics","UnlockedRaidDifficulty":"VeryHard"},{"RaidGroup":"GairechDragon","UnlockedRaidDifficulty":"Hard"},{"RaidGroup":"WhiteSuccubus","UnlockedRaidDifficulty":"VeryHard"}]}""",
            """{"Id":"Raid_S2_Week22","Time":{"Item1":"UTC","Item2":"2026-11-22 21:00:00","Item3":"2026-11-29 21:00:00"},"ActiveRaids":[{"RaidGroup":"Lich_Relics","UnlockedRaidDifficulty":"VeryHard"},{"RaidGroup":"GairechDragon","UnlockedRaidDifficulty":"VeryHard"},{"RaidGroup":"WhiteSuccubus","UnlockedRaidDifficulty":"VeryHard"}]}"""),
        ["BreakthroughDungeonSeason"] = Sheet("BreakthroughDungeonSeason",
            """{"Id":"Breakthrough_Season_02","Schedule":{"Item1":"KST","Item2":"2026-10-15 06:00:00","Item3":"2026-11-05 06:00:00"}}""",
            """{"Id":"Breakthrough_Season_03","Schedule":{"Item1":"KST","Item2":"2026-11-05 06:00:00","Item3":"2026-12-17 06:00:00"}}"""),
        ["BreakthroughDungeon"] = Sheet("BreakthroughDungeon",
            """{"Id":"Breakthrough_2_21","DisplayName":"관문의 칼날 걸음","BreakthroughDungeonSeason":"Breakthrough_Season_02","Zone":21,"RequiredArcaneResistance":4400,"ArcanePressure":5400}""",
            """{"Id":"Breakthrough_3_1","DisplayName":"관문의 사막 생물 무리","BreakthroughDungeonSeason":"Breakthrough_Season_03","Zone":1,"RequiredArcaneResistance":0,"ArcanePressure":300}""",
            """{"Id":"Breakthrough_3_20","DisplayName":"관문의 서큐버스","BreakthroughDungeonSeason":"Breakthrough_Season_03","Zone":20,"RequiredArcaneResistance":3400,"ArcanePressure":4400}""",
            """{"Id":"Breakthrough_3_21","DisplayName":"관문의 쌍둥이 오거","BreakthroughDungeonSeason":"Breakthrough_Season_03","Zone":21,"RequiredArcaneResistance":4400,"ArcanePressure":5400}""",
            """{"Id":"Breakthrough_3_28","DisplayName":"관문의 에더르 모래 지배자","BreakthroughDungeonSeason":"Breakthrough_Season_03","Zone":28,"RequiredArcaneResistance":8000,"ArcanePressure":9000}""",
            """{"Id":"Breakthrough_3_29","DisplayName":"관문의 천둥걸음 골렘","BreakthroughDungeonSeason":"Breakthrough_Season_03","Zone":29,"RequiredArcaneResistance":8000,"ArcanePressure":9000}""",
            """{"Id":"Breakthrough_3_30","DisplayName":"관문의 트리울","BreakthroughDungeonSeason":"Breakthrough_Season_03","Zone":30,"RequiredArcaneResistance":8000,"ArcanePressure":9000}"""),
        ["Equipment"] = Sheet("Equipment",
            """{"Id":"SwordAndShield_20_1","DisplayName":"잔영의 숏소드ZZ","EquipmentType":"Weapon","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Weapon_1"}""",
            """{"Id":"SwordAndShield_20_2","DisplayName":"혹한의 숏소드ZZ","EquipmentType":"Weapon","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Weapon_2"}""",
            """{"Id":"Bow_20_2","DisplayName":"혹한의 숏보우ZZ","EquipmentType":"Weapon","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Weapon_2"}""",
            """{"Id":"HeavyArmor_Head_20_2","DisplayName":"혹한의 비늘 갑옷 투구ZZ","EquipmentType":"Hat","MaterialTypeSheetData":"HeavyArmor","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Armor_2"}""",
            """{"Id":"HeavyArmor_Foot_20_2","DisplayName":"혹한의 비늘 갑옷 신발ZZ","EquipmentType":"Shoes","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Armor_2"}""",
            """{"Id":"Accessory_20_2","DisplayName":"혹한의 페리도트 네크리스ZZ","EquipmentType":"Accessory","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Necklace_2"}""",
            """{"Id":"Ring_20_2","DisplayName":"혹한의 페리도트 링ZZ","EquipmentType":"Ring","MaterialTypeSheetData":"Ring","EquipmentArcaneResistance":"ArcaneResistance_Tier21_Ring_2"}""",
            // 시즌 2의 해연 장비는 더 보지 않습니다(EquipmentArcaneResistance 행이 없어도 실패하지 않음).
            """{"Id":"SwordAndShield_19_2","DisplayName":"해연의 숏소드ZZ","EquipmentType":"Weapon","EquipmentArcaneResistance":"ArcaneResistance_Tier20_Weapon_2"}"""),
        ["EquipmentArcaneResistance"] = Sheet("EquipmentArcaneResistance",
            """{"Id":"ArcaneResistance_Tier21_Weapon_1","MinValue":560,"MaxValue":1100}""",
            """{"Id":"ArcaneResistance_Tier21_Weapon_2","MinValue":1100,"MaxValue":1820}""",
            """{"Id":"ArcaneResistance_Tier21_Armor_2","MinValue":550,"MaxValue":910}""",
            """{"Id":"ArcaneResistance_Tier21_Necklace_2","MinValue":550,"MaxValue":910}""",
            """{"Id":"ArcaneResistance_Tier21_Ring_2","MinValue":550,"MaxValue":910}"""),
        ["CraftingRecipe"] = Sheet("CraftingRecipe",
            """{"Id":"SwordAndShield_20_2","DisplayType":"Show","FacilityType":"Crafting_Metalwork","FacilityLevel":7,"CriticalSuccessProb":0.07,"CriticalSuccessType":"BigSuccess_Crafring_Equipment","EquipmentResultId":"SwordAndShield_20_2","EquipmentToolResultId":0,"ConsumableResults":[],"FakeItemIngredients":[],"FakeItemResults":[],"ConsumableIngredients":[{"Id":"BarPlatinum","Amount":5},{"Id":"Material_Abyss_Runda_02","Amount":15}]}""",
            // 레시피 아이템이 있어야 보이는 절반 재료 레시피, 같은 결과물의 다른 조합, 숨김·퀘스트 레시피는 담지 않습니다.
            """{"Id":"SwordAndShield_20_2_Recipe","DisplayType":"Consumable","FacilityType":"Crafting_Metalwork","EquipmentResultId":"SwordAndShield_20_2","ConsumableResults":[],"ConsumableIngredients":[{"Id":"Recipe_SwordAndShield_20_1","Amount":1},{"Id":"BarPlatinum","Amount":5}]}""",
            """{"Id":"SwordAndShield_20_2_1","DisplayType":"Show","FacilityType":"Crafting_Metalwork","EquipmentResultId":"SwordAndShield_20_2","ConsumableResults":[],"ConsumableIngredients":[{"Id":"BarPlatinum","Amount":1}]}""",
            """{"Id":"Hidden_1","DisplayType":"Hide","FacilityType":"Crafting_Metalwork","EquipmentResultId":"Bow_20_2","ConsumableResults":[],"ConsumableIngredients":[{"Id":"BarPlatinum","Amount":1}]}""",
            """{"Id":"Quest_1","DisplayType":"Show","FacilityType":"Crafting_FoodCooking","EquipmentResultId":"None","ConsumableResults":[{"Id":"Steak","Amount":1}],"FakeItemIngredients":[{"SheetId":"Q_Meat","Amount":1}],"ConsumableIngredients":[]}""",
            """{"Id":"HeavyArmor_Head_20_2","DisplayType":"Show","FacilityType":"Crafting_Clothwork","EquipmentResultId":"HeavyArmor_Head_20_2","ConsumableResults":[],"ConsumableIngredients":[{"Id":"BarPlatinum","Amount":4}]}""",
            """{"Id":"Ring_20_2","DisplayType":"Show","FacilityType":"Crafting_Handiwork","EquipmentResultId":"Ring_20_2","ConsumableResults":[],"ConsumableIngredients":[{"Id":"Peridot_ZZ","Amount":1},{"Id":"BarPlatinum","Amount":4}]}""",
            """{"Id":"FishingRod_Tier1","DisplayType":"Show","FacilityType":"Crafting_Handiwork","EquipmentResultId":0,"EquipmentToolResultId":"FishingRod_Tier1","ConsumableResults":[],"ConsumableIngredients":[{"Id":"BarPlatinum","Amount":2}]}""",
            """{"Id":"Potion_1","DisplayType":"Show","FacilityType":"Crafting_HerbPotion","EquipmentResultId":0,"ConsumableResults":[{"Id":"Potion","Amount":5}],"ConsumableIngredients":[{"Id":"Herb","Amount":3}]}""",
            """{"Id":"Steak_1","DisplayType":"Show","FacilityType":"Crafting_FoodCooking","EquipmentResultId":0,"ConsumableResults":[{"Id":"Steak","Amount":1}],"ConsumableIngredients":[{"Id":"Herb","Amount":1}]}"""),
        ["FacilityType"] = Sheet("FacilityType",
            """{"FacilityType":"Crafting_Metalwork","Properties":[{"Level":1,"CriticalSuccessProb":0},{"Level":7,"CriticalSuccessProb":0.05}]}"""),
        ["LivingAdditionalBonusRate"] = Sheet("LivingAdditionalBonusRate",
            """{"Id":"BigSuccess_Crafring_Equipment","ProbUpperLimit":0.30000000000000004,"BonusData":[{"Amount":1,"Weight":90},{"Amount":2,"Weight":10}]}"""),
        ["EquipmentMaterialType"] = Sheet("EquipmentMaterialType",
            """{"Id":"None","DisplayName":"."}""", """{"Id":"HeavyArmor","DisplayName":"중갑"}""", """{"Id":"Cloth","DisplayName":"천옷"}""", """{"Id":"Ring","DisplayName":"반지"}"""),
        ["EquipmentTool"] = Sheet("EquipmentTool", """{"Id":"FishingRod_Tier1","DisplayName":"낚싯대"}"""),
        ["Consumable"] = Sheet("Consumable",
            """{"Id":"BarPlatinum","DisplayName":"백금강괴"}""", """{"Id":"Material_Abyss_Runda_02","DisplayName":"포식의 마력석"}""",
            """{"Id":"Recipe_SwordAndShield_20_1","DisplayName":"레시피: 혹한의 숏소드ZZ"}""", """{"Id":"Peridot_ZZ","DisplayName":"세공된 페리도트ZZ"}""",
            """{"Id":"Herb","DisplayName":"약초"}""", """{"Id":"Potion","DisplayName":"생명력 포션"}""", """{"Id":"Steak","DisplayName":"스테이크"}"""),
    };

    private static string Sheet(string name, params string[] rows) => $$"""{"sheet":"{{name}}","rows":[{{string.Join(",", rows)}}]}""";

    public static async Task RunAsync()
    {
        await ClassTests();
        await MagicResistanceDatasetTests();
        await CraftingDatasetTests();
        await SharedCommitTests();
    }

    private static UnpackSheetFetcher Fetcher(IReadOnlyDictionary<string, string> sheets, List<string>? requested = null) => (sheet, _) =>
    {
        requested?.Add(sheet);
        return Task.FromResult(UnpackSheets.Parse(sheet, System.Text.Encoding.UTF8.GetBytes(sheets[sheet])));
    };

    private static async Task ClassTests()
    {
        var dataset = new UnpackClassDataset();
        var table = await dataset.BuildAsync(Fetcher(s_Sheets), default);
        Assert(table.Items.Select(x => x.Name).SequenceEqual(["검술사", "전사"]) && table.Items[0].Id == "SwordMaster",
            "클래스는 공개된 전직 클래스만 Order 순으로(견습·미공개 제외, 이름 앞뒤 공백 제거)");

        var duplicated = new Dictionary<string, string>(s_Sheets) { ["CombatJob"] = s_Sheets["CombatJob"].Replace("\"검술사 \"", "\"전사\"") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(duplicated), default), "클래스 이름이 겹치면 검증 실패");
        var hidden = new Dictionary<string, string>(s_Sheets) { ["CombatJob"] = s_Sheets["CombatJob"].Replace("\"ShowClass\":true", "\"ShowClass\":false") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(hidden), default), "공개된 전직 클래스가 하나도 없으면 검증 실패");

        Assert(Restore(dataset, table).Items.SequenceEqual(table.Items), "클래스 캐시 저장·복원");
    }

    private static async Task MagicResistanceDatasetTests()
    {
        var dataset = new UnpackMagicResistanceDataset();
        var requested = new List<string>();
        var data = await dataset.BuildAsync(Fetcher(s_Sheets, requested), default);
        Assert(data.AbyssStages.Select(x => (x.Season, x.Name, x.RequiredResistance, x.Pressure)).SequenceEqual(
                   [(1, "지옥1", 100, 200), (3, "어려움", 1_000, 1_600), (3, "매우 어려움2", 2_500, 3_000), (3, "지옥1", 3_500, 4_400), (3, "지옥2", 6_000, 6_600)]),
            "마도 압력이 있는 어비스 난이도를 시즌·난이도 순서(Raw)로 담고 기준이 없는 지옥5는 뺌");
        Assert(data.RaidStages.Select(x => (x.GroupName, x.DifficultyName, x.RequiredResistance, x.Pressure)).OrderBy(x => x.Pressure).SequenceEqual(
                   [("카브락", "어려움", 3_100, 3_700), ("적월의 스카스", "매우 어려움", 3_400, 4_000), ("카브락", "매우 어려움", 3_900, 4_400)]),
            "레이드는 마도 압력이 있는 난이도만 담고(화이트 서큐버스 제외), 솔로 행보다 파티 행 값을 씀");
        Assert(data.DrillStages.Count == 7 && data.DrillSeasons.Count == 2 && data.RaidSchedules.Count == 2 && data.AbyssSchedules.Count == 3,
            "나이트메어 드릴 층·시즌, 레이드·어비스 일정을 담음");
        Assert(requested.SequenceEqual(["AbyssDungeonGroup", "AbyssDungeonDifficulty", "AbyssDungeon", "AbyssDungeonSchedule", "RaidGroup", "RaidDifficulty", "Raid", "RaidSchedule",
                "BreakthroughDungeonSeason", "BreakthroughDungeon", "Equipment", "EquipmentArcaneResistance"]), "필요한 시트만 받음");
        Assert(MagicResistanceData.AbyssName(2) == "시즌2 어비스" && MagicResistanceData.AbyssName(3) == "시즌3 어비스" && MagicResistanceData.AbyssName(0) == "어비스",
            "어비스 이름은 공식 시즌 번호(AbyssDungeonGroup.SeasonNumber)로 '시즌N 어비스', 번호가 없으면(-1) '어비스'");
        Assert(data.AbyssStages.Select(x => x.SeasonNumber).SequenceEqual([0, 2, 2, 2, 2]),
            "던전 그룹을 SeasonNumber로 묶음(허상의 정박지·광기의 동굴 = 2, 시즌 번호 -1 = 0)");

        static DateTimeOffset Kst(string time) => DateTimeOffset.Parse(time + "+09:00", System.Globalization.CultureInfo.InvariantCulture);
        var before = MagicPressureLineup.At(data, Kst("2026-10-19 05:59:59"));
        Assert(before.Farming.Select(x => x.Name).SequenceEqual(["시즌2 어비스 어려움"]) && before.AbyssHell.SelectMany(x => x.Stages).Select(x => x.Name).SequenceEqual(["지옥1"]),
            "일정(KST)에서 아직 열리지 않은 어비스 난이도는 빼고, 열린 가장 높은 지옥 밖 난이도를 파밍으로 보여줌");
        var lineup = MagicPressureLineup.At(data, Kst("2026-10-19 06:00:00"));
        Assert(lineup.AbyssHell.Single().AbyssName == "시즌2 어비스" && lineup.Farming.Select(x => x.Name).SequenceEqual(["시즌2 어비스 매우 어려움2"])
               && lineup.AbyssHell.Single().Stages.Select(x => x.Name).SequenceEqual(["지옥1", "지옥2"]),
            "던전 그룹마다 열린 난이도를 합치고, 열린 지옥 난이도 중 기준이 있는 것만 지옥 단계 순으로");
        var raid = MagicPressureLineup.At(data, DateTimeOffset.Parse("2026-11-20T00:00:00Z"));
        Assert(raid.Farming.Select(x => x.Name).SequenceEqual(["카브락 어려움", "적월의 스카스 매우 어려움"])
               && raid.AbyssHell.Count == 0 && raid.Drill.Select(x => x.Zone).SequenceEqual([21, 28, 29, 30]),
            "어비스 일정이 끝난 뒤에는 어비스를 보여주지 않고, 레이드는 열린 가장 높은 난이도(UTC 일정)·나이트메어 드릴은 지금 시즌의 21층 이상");
        Assert(before.Upcoming.Select(x => (x.Content.Name, x.OpensAt)).SequenceEqual([
                   ("시즌2 어비스 매우 어려움2", Kst("2026-10-19 06:00:00")), ("시즌2 어비스 지옥2", Kst("2026-10-19 06:00:00")),
                   ("카브락 어려움", Kst("2026-11-16 06:00:00")), ("적월의 스카스 매우 어려움", Kst("2026-11-16 06:00:00")), ("카브락 매우 어려움", Kst("2026-11-23 06:00:00"))]),
            "앞으로 어비스·레이드 일정에서 처음 열리는 난이도를 여는 시각 순으로 미리 모음(이미 열린 지옥1·어려움은 빼고, 끝나는 어려움은 다시 넣지 않음)");
        Assert(MagicPressureLineup.At(data, DateTimeOffset.Parse("2026-11-22T21:00:00Z")).Farming.Any(x => x.Name == "카브락 매우 어려움"),
            "레이드 일정이 바뀌면 새로 열린 난이도로 바뀜");

        var conflict = new Dictionary<string, string>(s_Sheets)
        {
            ["AbyssDungeon"] = s_Sheets["AbyssDungeon"].Replace("""CaveofMadness","Difficulty":"Hell_1","RequiredArcaneResistance":3500""", """CaveofMadness","Difficulty":"Hell_1","RequiredArcaneResistance":3600"""),
        };
        var conflicted = await dataset.BuildAsync(Fetcher(conflict), default);
        Assert(conflicted.AbyssStages.Where(x => x.Season == 3 && x.Name == "지옥1").Select(x => (x.SeasonNumber, x.RequiredResistance)).SequenceEqual([(2, 3_500)]),
            "같은 시즌 번호에서 같은 난이도 값이 던전마다 다르면 실패하지 않고 시트에서 먼저 나온 던전의 값을 씀");
        var newSeason = new Dictionary<string, string>(conflict)
        {
            ["AbyssDungeonGroup"] = s_Sheets["AbyssDungeonGroup"].Replace("""{"Id":"CaveofMadness","Season":"Abyss_Season_03","SeasonNumber":2}""", """{"Id":"CaveofMadness","Season":"Abyss_Season_03","SeasonNumber":3}"""),
        };
        var splitData = await dataset.BuildAsync(Fetcher(newSeason), default);
        Assert(splitData.AbyssStages.Where(x => x.Season == 3 && x.Name == "지옥1").Select(x => (x.SeasonNumber, x.RequiredResistance)).SequenceEqual([(2, 3_500), (3, 3_600)]),
            "같은 데이터 시즌이어도 SeasonNumber가 다른 던전 그룹은 다른 어비스(시즌2·시즌3)로 나눔");
        var split = MagicPressureLineup.At(splitData, Kst("2026-10-19 06:00:00"));
        Assert(split.AbyssHell.Select(x => (x.AbyssName, string.Join(",", x.Stages.Select(s => $"{s.Name} {s.RequiredResistance}"))))
                   .SequenceEqual([("시즌2 어비스", "지옥1 3500"), ("시즌3 어비스", "지옥1 3600")])
               && split.Farming.Select(x => x.Name).SequenceEqual(["시즌2 어비스 매우 어려움2"]),
            "시즌 번호마다 그 시즌 던전 그룹에 열린 난이도만 따로 보여줌(광기의 동굴에만 열린 지옥2는 시즌2 어비스에 넣지 않고, 시즌3 어비스는 지옥 밖 기준이 없어 파밍 없음)");
        var drillBreak = new Dictionary<string, string>(s_Sheets)
        {
            ["BreakthroughDungeonSeason"] = s_Sheets["BreakthroughDungeonSeason"].Replace("""{"Id":"Breakthrough_Season_03",""",
                """{"Id":"Breakthrough_Season_04","Schedule":{"Item1":"KST","Item2":"2027-01-14 06:00:00","Item3":"2027-02-18 06:00:00"}}""" + "\n," + """{"Id":"Breakthrough_Season_03","""),
        };
        var resting = await dataset.BuildAsync(Fetcher(drillBreak), default);
        Assert(MagicPressureLineup.At(resting, Kst("2026-12-20 12:00:00")).Drill.Count == 0
               && MagicPressureLineup.At(data, Kst("2026-12-20 12:00:00")).Drill.Count == 0
               && MagicPressureLineup.At(resting, Kst("2027-01-14 06:00:00")).Drill.Count == 0,
            "나이트메어 드릴 시즌이 끝나면 다음 시즌 데이터가 있든 없든 종료 시각 이후 보여주지 않음(다음 시즌은 기준값이 있어야 보임)");
        var badZone = new Dictionary<string, string>(s_Sheets) { ["RaidSchedule"] = s_Sheets["RaidSchedule"].Replace("\"Item1\":\"UTC\"", "\"Item1\":\"PST\"") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(badZone), default), "모르는 일정 시간대는 검증 실패");
        var noRing = new Dictionary<string, string>(s_Sheets) { ["Equipment"] = s_Sheets["Equipment"].Replace("혹한의 페리도트 링", "잔영의 페리도트 링") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(noRing), default), "혹한 장비 부위가 하나라도 없으면 검증 실패");
        var mixed = new Dictionary<string, string>(s_Sheets) { ["Equipment"] = s_Sheets["Equipment"].Replace("\"Bow_20_2\",\"DisplayName\":\"혹한의 숏보우ZZ\",\"EquipmentType\":\"Weapon\",\"EquipmentArcaneResistance\":\"ArcaneResistance_Tier21_Weapon_2\"", "\"Bow_20_2\",\"DisplayName\":\"혹한의 숏보우ZZ\",\"EquipmentType\":\"Weapon\",\"EquipmentArcaneResistance\":\"ArcaneResistance_Tier21_Weapon_1\"") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(mixed), default), "같은 부위 혹한 장비의 마도저항 기준이 다르면 검증 실패");

        var restored = Restore(dataset, data);
        Assert(restored.AbyssStages.SequenceEqual(data.AbyssStages) && restored.RaidStages.SequenceEqual(data.RaidStages) && restored.DrillStages.SequenceEqual(data.DrillStages)
               && restored.DrillSeasons.SequenceEqual(data.DrillSeasons)
               && restored.AbyssSchedules.Zip(data.AbyssSchedules).All(x => x.First.Start == x.Second.Start && x.First.End == x.Second.End && x.First.Season == x.Second.Season && x.First.Open.SequenceEqual(x.Second.Open))
               && restored.RaidSchedules.Zip(data.RaidSchedules).All(x => x.First.Start == x.Second.Start && x.First.End == x.Second.End && x.First.Raids.SequenceEqual(x.Second.Raids))
               && restored.HokhanEquipment.OrderBy(x => x.Key).SequenceEqual(data.HokhanEquipment.OrderBy(x => x.Key)), "마도저항 캐시 저장·복원");
        using (var old = JsonDocument.Parse("""{"abyssSeason":3,"abyssHell":[{"name":"지옥1","required":3500,"pressure":4400}],"haeyeon":{}}"""))
            Assert(Throws(() => dataset.Read(old.RootElement)), "예전 형식 캐시는 읽지 않고 저장소에서 다시 만듦");

        var growth = HokhanGrowth.From(data);
        Assert(growth.InitialResistance == 9_400 && growth.MaxResistance == 13_000 && growth.MaxUnits == 200,
            "게임 데이터의 혹한 장비 범위(해연 장비는 무시)로 혹한 비용 계산 범위 9,400~13,000을 만듦");
        var offStep = new Dictionary<ArcaneEquipmentPart, EquipmentResistanceRange>(data.HokhanEquipment) { [ArcaneEquipmentPart.Weapon] = new(1_100, 1_838) };
        Assert(ThrowsInvalid(() => new HokhanGrowth(offStep)), "범위가 감정 단위(무기 36)와 맞지 않으면 계산하지 않음");
    }

    private static async Task CraftingDatasetTests()
    {
        var dataset = new UnpackCraftingDataset();
        var requested = new List<string>();
        var table = await dataset.BuildAsync(Fetcher(s_Sheets, requested), default);
        Assert(table.Items.Select(x => x.Name).SequenceEqual(["혹한의 숏소드ZZ", "혹한의 비늘 갑옷 투구ZZ", "혹한의 페리도트 링ZZ", "낚싯대", "생명력 포션", "스테이크"]),
            "제작 화면에 항상 보이는 레시피만 담고(레시피 아이템 필요·숨김·퀘스트 제외), 같은 결과물은 시트 순서상 첫 레시피만");
        Assert(table.ByName["혹한의 숏소드ZZ"] is { Category: "무기", Slot: "Weapon", ArmorType: "", Quantity: 1, Id: "SwordAndShield_20_2" } r
               && r.Ingredients.SequenceEqual([new CraftingIngredient("백금강괴", 5), new CraftingIngredient("포식의 마력석", 15)]),
            "결과물·재료 이름은 각 시트의 DisplayName, 무기는 장비 부위 Weapon");
        Assert(table.ByName["혹한의 비늘 갑옷 투구ZZ"] is { Category: "방어구", Slot: "Hat", ArmorType: "중갑" }
               && table.ByName["혹한의 페리도트 링ZZ"] is { Category: "장신구", Slot: "Ring", ArmorType: "" },
            "방어구는 재질(EquipmentMaterialType.DisplayName)을 담고, 장신구는 재질을 담지 않음");
        Assert(table.ByName["낚싯대"].Category == "도구" && table.ByName["생명력 포션"] is { Category: "아이템", Quantity: 5, Slot: "" } && table.ByName["스테이크"].Category == "음식",
            "도구·음식·아이템 분류와 결과물 수량");
        Assert(requested.SequenceEqual(["CraftingRecipe", "FacilityType", "LivingAdditionalBonusRate", "Equipment", "EquipmentMaterialType", "EquipmentTool", "Consumable"]), "필요한 시트만 받음");
        Assert(table.ByName["혹한의 숏소드ZZ"] is { GreatSuccessRate: 0.12m, GreatSuccessBonus: 1.1m, ExpectedQuantity: 1.132m } && table.ByName["낚싯대"].GreatSuccessRate == 0,
            "대성공 확률은 레시피 값 + 필요 시설 레벨 보너스, 추가 개수는 가중 평균");
        var capped = new Dictionary<string, string>(s_Sheets) { ["LivingAdditionalBonusRate"] = s_Sheets["LivingAdditionalBonusRate"].Replace("0.30000000000000004", "0.1") };
        Assert((await dataset.BuildAsync(Fetcher(capped), default)).ByName["혹한의 숏소드ZZ"].GreatSuccessRate == 0.1m, "대성공 확률은 상한을 넘지 않음");
        var missingFacility = new Dictionary<string, string>(s_Sheets) { ["FacilityType"] = s_Sheets["FacilityType"].Replace("\"Level\":7", "\"Level\":6") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(missingFacility), default), "대성공이 있는 레시피의 시설 레벨을 찾지 못하면 검증 실패");
        using (var oldCache = System.Text.Json.JsonDocument.Parse("""[{"id":"A","name":"혹한의 A","category":"무기","ingredients":[["백금강괴",1]]}]"""))
            Assert(dataset.Read(oldCache.RootElement).Items[0].ExpectedQuantity == 1, "대성공 값이 없는 이전 캐시는 대성공 없음으로 읽음");

        var missingName = new Dictionary<string, string>(s_Sheets) { ["Consumable"] = s_Sheets["Consumable"].Replace("\"Herb\"", "\"Herb2\"") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(missingName), default), "재료가 Consumable 시트에 없으면 검증 실패");
        var missingMaterial = new Dictionary<string, string>(s_Sheets) { ["EquipmentMaterialType"] = s_Sheets["EquipmentMaterialType"].Replace("\"HeavyArmor\"", "\"LightArmor\"") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(missingMaterial), default), "방어구 재질을 찾지 못하면 검증 실패");
        var zero = new Dictionary<string, string>(s_Sheets) { ["CraftingRecipe"] = s_Sheets["CraftingRecipe"].Replace("{\"Id\":\"Herb\",\"Amount\":3}", "{\"Id\":\"Herb\",\"Amount\":0}") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(zero), default), "재료 수량이 0이면 검증 실패");
        var hidden = new Dictionary<string, string>(s_Sheets) { ["CraftingRecipe"] = s_Sheets["CraftingRecipe"].Replace("\"DisplayType\":\"Show\"", "\"DisplayType\":\"Hide\"") };
        await AssertThrowsAsync<InvalidDataException>(() => dataset.BuildAsync(Fetcher(hidden), default), "보이는 레시피가 하나도 없으면 검증 실패");

        var restored = Restore(dataset, table);
        Assert(restored.Items.Count == table.Items.Count && restored.Items.Zip(table.Items).All(x =>
                (x.First.Name, x.First.Category, x.First.Slot, x.First.ArmorType, x.First.Quantity, x.First.Id, x.First.GreatSuccessRate, x.First.GreatSuccessBonus) ==
                (x.Second.Name, x.Second.Category, x.Second.Slot, x.Second.ArmorType, x.Second.Quantity, x.Second.Id, x.Second.GreatSuccessRate, x.Second.GreatSuccessBonus) && x.First.Ingredients.SequenceEqual(x.Second.Ingredients)),
            "제작 캐시 저장·복원");
    }

    private static async Task SharedCommitTests()
    {
        var dir = Path.Combine(Path.GetTempPath(), "molly-unpack-data-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var commitRequests = 0;
            var unauthorized = false;
            var handler = new StubHandler(request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (unauthorized) return new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent("""{"message":"Bad credentials"}""") };
                if (path.EndsWith("/commits", StringComparison.Ordinal)) { commitRequests++; return Json($"[{{\"sha\":\"{Commit}\"}}]"); }
                if (path.EndsWith("/contents/version.json", StringComparison.Ordinal)) return Json("""{"patch":{"display":"P"},"app":{"version":"1"}}""");
                const string prefix = "/contents/Patch/Sheetdata/client/";
                var index = path.IndexOf(prefix, StringComparison.Ordinal);
                if (index >= 0 && s_Sheets.TryGetValue(Path.GetFileNameWithoutExtension(path[(index + prefix.Length)..]), out var body)) return Json(body);
                return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("""{"message":"Not Found"}""") };
            });
            var client = new UnpackRepoClient(new UnpackRepoOptions { Token = "github_pat_test" }, handler);
            var classes = new UnpackDataCatalog<ClassTable>(client, new UnpackClassDataset(), dir, _ => { });
            var resistance = new UnpackDataCatalog<MagicResistanceData>(client, new UnpackMagicResistanceDataset(), dir, _ => { });

            var first = await UnpackDataCatalogs.RefreshAllAsync(client, [classes, resistance], default);
            Assert(first.All(x => x is { IsSuccess: true, Changed: true }) && commitRequests == 1 && classes.Data!.Items.Count == 2 && resistance.Data!.AbyssStages.Count == 5
                   && File.Exists(Path.Combine(dir, "unpack", "classes.json")) && File.Exists(Path.Combine(dir, "unpack", "magic-resistance.json")),
                "여러 데이터가 데이터 버전 커밋 확인 1회를 함께 쓰고 각자 캐시에 저장");
            var before = handler.Requests;
            var second = await UnpackDataCatalogs.RefreshAllAsync(client, [classes, resistance], default);
            Assert(second.All(x => x is { IsSuccess: true, Changed: false }) && handler.Requests == before + 1, "커밋이 같으면 데이터 수와 상관없이 요청 1회");

            unauthorized = true;
            var original = resistance.Current;
            var denied = new UnpackDataCatalog<MagicResistanceData>(client, new UnpackMagicResistanceDataset(), dir, _ => { });
            await denied.InitializeAsync();
            var run = UnpackDataCatalogs.RunAsync(client, [classes, resistance, denied], default);
            Assert(await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10))) == run && ReferenceEquals(original, resistance.Current) && denied.Data is not null,
                "토큰이 거부되면 주기 확인을 멈추고 마지막 데이터·캐시를 계속 씀");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    private static T Restore<T>(IUnpackDataset<T> dataset, T data) where T : class
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) dataset.Write(writer, data);
        using var document = JsonDocument.Parse(buffer.ToArray());
        return dataset.Read(document.RootElement);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Requests++;
            return Task.FromResult(respond(request));
        }
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (Exception) { return true; }
    }

    private static bool ThrowsInvalid(Action action)
    {
        try { action(); return false; }
        catch (InvalidDataException) { return true; }
    }

    private static async Task AssertThrowsAsync<T>(Func<Task> action, string name) where T : Exception
    {
        try { await action(); }
        catch (T) { Console.WriteLine("PASS " + name); return; }
        throw new Exception(name);
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
}
