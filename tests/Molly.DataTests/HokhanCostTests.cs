using DiscordBot_Molly.Commands;
using Molly.Crafting;
using Molly.HokhanCost;
using Molly.HokhanMarket;
using Molly.Market;

internal static class HokhanCostTests
{
    // 게임 데이터와 같은 혹한 장비 범위(무기 1,100~1,820, 그 외 550~910)로 만든 성장 규칙
    private static HokhanGrowth G => TestMagicResistance.Growth;

    private static readonly DateTimeOffset s_Now = new(2026, 10, 19, 13, 20, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_Collected = new(2026, 10, 19, 13, 0, 30, TimeSpan.Zero);

    // 검증용 단가: 무기 12,000, 방어구 각 부위·목걸이·반지 7,000
    private static readonly IReadOnlyDictionary<HokhanSlot, decimal> s_TestPrices =
        Enum.GetValues<HokhanSlot>().ToDictionary(x => x, x => x == HokhanSlot.Weapon ? 12_000m : 7_000m);

    private static IReadOnlyDictionary<HokhanSlot, decimal> With(HokhanSlot slot, decimal price) =>
        s_TestPrices.ToDictionary(x => x.Key, x => x.Key == slot ? price : x.Value);

    private static readonly string[] s_Weapons = ["혹한의 숏소드ZZ", "혹한의 그레이트 소드ZZ"];

    // 게임 데이터와 같은 혹한 방어구 15종(재질 3 × 부위 5)·목걸이·반지와 장비 부위(Equipment.EquipmentType)
    private static readonly (string Name, string Category, string Slot)[] s_Gear =
    [
        .. from material in new[] { "비늘 갑옷", "가죽 갑옷", "전투복" }
           from part in new[] { ("투구", "Hat"), ("상의", "Top"), ("하의", "Bottom"), ("장갑", "Gloves"), ("신발", "Shoes") }
           select ($"혹한의 {material} {part.Item1}ZZ", "방어구", part.Item2),
        ("혹한의 페리도트 네크리스ZZ", "장신구", "Accessory"),
        ("혹한의 페리도트 링ZZ", "장신구", "Ring"),
    ];

    private static CraftingTable Crafting(params (string Name, string Category, string Slot)[] extra) =>
        new(s_Weapons.Select(x => (x, "무기", "Weapon")).Concat(s_Gear).Concat(extra)
            .Select(x => new CraftingRecipe(x.Item1, [new("백금강괴", 1)], x.Item2, x.Item3)));

    private static MarketPrice P(string name, long price, long count = 10, bool soldOut = false) =>
        new(name.GetHashCode(), name, "장비", price, count, soldOut, s_Collected);

    private static HokhanLatestPrices TestLatest() => new(s_Collected,
        s_Weapons.Select(x => P(x, 12_000)).Concat(s_Gear.Select(x => P(x.Name, 7_000)))
            .ToDictionary(x => x.Name, StringComparer.Ordinal));

    public static async Task RunAsync()
    {
        GrowthTests();
        PlanTests();
        PricingTests();
        ResponseTests();
        await CacheTestsAsync();
    }

    private static void GrowthTests()
    {
        var slots = Enum.GetValues<HokhanSlot>();
        Assert(HokhanCostRules.RuneResistance + slots.Sum(G.InitialEquipment) == 9_400
               && HokhanCostRules.RuneResistance + slots.Sum(x => G.InitialEquipment(x) + G.Gain(x, G.MaxCount(x))) == 13_000,
            "초기 총 저항 9,400(룬 3,900 + 장비 5,500), 최대 13,000(룬 3,900 + 장비 9,100)");
        Assert(G.Gain(HokhanSlot.Weapon, 1) == 36 && 1_100 + G.Gain(HokhanSlot.Weapon, 20) == 1_820,
            "무기는 감정마다 +36, 최대 1,820");
        Assert(new[] { HokhanSlot.Helmet, HokhanSlot.Top, HokhanSlot.Bottom, HokhanSlot.Gloves, HokhanSlot.Shoes, HokhanSlot.Necklace }
                .All(x => G.Gain(x, 1) == 18 && 550 + G.Gain(x, 20) == 910),
            "방어구 각 부위·목걸이는 감정마다 +18, 최대 910");
        Assert(new[] { 0, 1, 2, 3, 19, 20, 21 }.Select(q => G.Gain(HokhanSlot.Ring, q)).SequenceEqual(new[] { 0, 18, 54, 90, 666, 702, 720 }),
            "반지 추가 0/1/2/3/19/20/21개 상승량 0/18/54/90/666/702/720(첫·마지막 +18, 중간 +36)");
        Assert(slots.All(x => Throws(() => G.Gain(x, G.MaxCount(x) + 1))),
            "최대치 이후 추가 감정은 없음(무기·부위 20개, 반지 21개)");
        var full = HokhanCostPlanner.Plan(G, 9_400, 13_000, s_TestPrices);
        Assert(full.ReachedResistance == 13_000 && slots.All(x => full.Purchases[x] == G.MaxCount(x)),
            "목표 13,000은 모든 슬롯을 최대까지 올리고 그 이상은 사지 않음");
    }

    private static void PlanTests()
    {
        var plan = HokhanCostPlanner.Plan(G, 9_400, 10_172, s_TestPrices);
        Assert(plan.Cost == 164_000 && plan.ReachedResistance == 10_174
               && plan.Purchases.OrderBy(x => x.Key).SequenceEqual(new Dictionary<HokhanSlot, int> { [HokhanSlot.Weapon] = 2, [HokhanSlot.Ring] = 20 }),
            "검증용 단가 9,400 → 10,172: 반지 20개 + 무기 2개, 164,000데카, 도달 10,174(반지 21개 먼저 고정 시 171,000)");

        var expensiveRing = HokhanCostPlanner.Plan(G, 9_400, 10_172, With(HokhanSlot.Ring, 20_000m));
        Assert(!expensiveRing.Purchases.ContainsKey(HokhanSlot.Ring) && expensiveRing.Purchases[HokhanSlot.Weapon] == 20
               && expensiveRing.Cost == 20 * 12_000 + 3 * 7_000 && expensiveRing.ReachedResistance == 10_174,
            "반지가 비싸지면 반지 대신 무기 20개 + 방어구·목걸이 3개로 바뀜");
        var cheapWeapon = HokhanCostPlanner.Plan(G, 9_400, 9_472, With(HokhanSlot.Weapon, 1_000m));
        Assert(cheapWeapon.Purchases.Keys.SequenceEqual([HokhanSlot.Weapon]) && cheapWeapon.Cost == 2_000, "무기가 싸면 무기만 사서 해결");

        // 현재 9,436: 대표 상태는 무기 1개(12,000). 목표 9,454는 처음부터면 반지 2개(14,000)지만, 무기를 되돌리지 않으므로 +18 한 번(7,000)이 필요
        var kept = HokhanCostPlanner.Plan(G, 9_436, 9_454, s_TestPrices);
        var fromScratch = HokhanCostPlanner.Plan(G, 9_400, 9_454, s_TestPrices).Cost - HokhanCostPlanner.Plan(G, 9_400, 9_436, s_TestPrices).Cost;
        Assert(kept.EstimatedCurrent[HokhanSlot.Weapon] == 1 && kept.EstimatedCurrent.Where(x => x.Key != HokhanSlot.Weapon).All(x => x.Value == 0)
               && kept.Cost == 7_000 && kept.ReachedResistance == 9_454 && fromScratch == 2_000,
            "추정한 현재 상태(무기 1개)를 유지한 채 추가 비용 계산(처음부터 목표 − 처음부터 현재 = 2,000을 쓰지 않음)");
        var mid = HokhanCostPlanner.Plan(G, 9_454, 10_172, s_TestPrices);
        Assert(mid.EstimatedCurrent[HokhanSlot.Ring] == 2 && mid.Purchases.All(x => x.Value > 0 && mid.EstimatedCurrent[x.Key] + x.Value <= G.MaxCount(x.Key))
               && mid.Cost == 18 * 7_000 + 2 * 12_000 && mid.ReachedResistance == 10_174,
            "현재 9,454(반지 2개로 추정)에서 반지 18개 + 무기 2개만 추가 구매");

        var again = HokhanCostPlanner.Plan(G, 9_400, 10_172, s_TestPrices);
        Assert(again.Cost == plan.Cost && again.ReachedResistance == plan.ReachedResistance && again.Purchases.OrderBy(x => x.Key).SequenceEqual(plan.Purchases.OrderBy(x => x.Key))
               && HokhanCostPlanner.Plan(G, 9_418, 9_660, s_TestPrices).EstimatedCurrent.SequenceEqual(HokhanCostPlanner.Plan(G, 9_418, 9_660, s_TestPrices).EstimatedCurrent),
            "같은 입력·시세면 같은 결과");

        var between = HokhanCostPlanner.Plan(G, 9_400, 10_173, s_TestPrices);
        var tiny = HokhanCostPlanner.Plan(G, 9_400, 9_410, s_TestPrices);
        Assert(between.ReachedResistance == 10_174 && between.Cost == 164_000 && tiny.ReachedResistance == 9_418 && tiny.Cost == 7_000,
            "목표가 18 간격 사이여도 목표 이상(10,173 → 10,174, 9,410 → 9,418)에 도달");

        Assert(HokhanCostPlanner.Validate(G, 9_399, 10_172) == HokhanCostInputError.OutOfRange && HokhanCostPlanner.Validate(G, 9_400, 13_001) == HokhanCostInputError.OutOfRange
               && HokhanCostPlanner.Validate(G, 13_018, 13_000) == HokhanCostInputError.OutOfRange && HokhanCostPlanner.Validate(G, 9_401, 10_172) == HokhanCostInputError.OffGrid
               && HokhanCostPlanner.Validate(G, 9_418, 10_173) == HokhanCostInputError.None && HokhanCostPlanner.Validate(G, 13_000, 13_000) == HokhanCostInputError.None,
            "지원 범위(9,400~13,000) 밖과 18 간격이 아닌 현재 입력 판정(목표는 간격 무관)");

        var fractional = new HokhanCostPlan(9_400, 9_436, 9_436, s_TestPrices.ToDictionary(x => x.Key, _ => 0), new Dictionary<HokhanSlot, int>(), 10_000.0001m);
        var thirds = HokhanCostPlanner.Plan(G, 9_400, 9_472, With(HokhanSlot.Weapon, 30_001m / 3));
        Assert(fractional.Cost == 10_001 && thirds.ExactCost == 2 * (30_001m / 3) && thirds.Cost == 20_001,
            "평균 단가는 반올림하지 않고 합산한 뒤 최종 비용만 올림(10,000.33… × 2 = 20,000.67 → 20,001)");
    }

    private static void PricingTests()
    {
        var latest = TestLatest();
        var complete = HokhanCostPricing.Average(HokhanMarketRules.SelectRecipes(Crafting()), latest);
        Assert(complete.IsComplete && complete.Prices[HokhanSlot.Weapon] is { Average: 12_000m, ItemCount: 2 }
               && complete.Prices[HokhanSlot.Helmet] is { Average: 7_000m, ItemCount: 3 } && complete.Prices[HokhanSlot.Ring].ItemCount == 1
               && complete.CollectedAtUtc == s_Collected, "무기 종류별·방어구 부위별 재질 평균과 품목 수·수집 시각 보존");

        var prices = latest.Prices.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        prices["혹한의 숏소드ZZ"] = P("혹한의 숏소드ZZ", 10_000, count: 1_000);
        prices["혹한의 그레이트 소드ZZ"] = P("혹한의 그레이트 소드ZZ", 10_001, count: 3);
        prices["혹한의 비늘 갑옷 투구ZZ"] = P("혹한의 비늘 갑옷 투구ZZ", 1, soldOut: true);
        prices["혹한의 가죽 갑옷 투구ZZ"] = P("혹한의 가죽 갑옷 투구ZZ", 0);
        prices["혹한의 전투복 투구ZZ"] = P("혹한의 전투복 투구ZZ", 9_000);
        prices["혹한의 비늘 갑옷 상의ZZ"] = P("혹한의 비늘 갑옷 상의ZZ", 1, count: 2);
        prices.Remove("혹한의 가죽 갑옷 상의ZZ");
        prices.Remove("혹한의 페리도트 링ZZ");
        // 같은 레시피가 두 번 들어와도 한 번만 셉니다.
        var recipes = HokhanMarketRules.SelectRecipes(Crafting()).Concat([new CraftingRecipe("혹한의 숏소드ZZ", [new("백금강괴", 1)], "무기")]);
        var mixed = HokhanCostPricing.Average(recipes, latest with { Prices = prices });
        Assert(mixed.Prices[HokhanSlot.Weapon] is { Average: 10_000.5m, ItemCount: 2 }, "같은 품목은 한 번만, 거래 수량 가중 없이 산술평균");
        Assert(mixed.Prices[HokhanSlot.Helmet] is { Average: 9_000m, ItemCount: 1 }, "매진·0원 시세는 평균에서 제외");
        Assert(mixed.Prices[HokhanSlot.Top] is { Average: 7_000m, ItemCount: 1 }, "매물 3개 미만과 시세 누락은 0데카로 치지 않고 제외");
        Assert(!mixed.IsComplete && mixed.Missing.SequenceEqual([HokhanSlot.Ring]) && !mixed.Prices.ContainsKey(HokhanSlot.Ring),
            "유효 시세가 하나도 없는 그룹은 추정 불가로 표시");

        var added = Crafting(("혹한의 신규 갑옷 투구ZZ", "방어구", "Hat"), ("혹한의 엠블럼ZZ", "장비", "Emblem"), ("혹한의 비약", "아이템", ""), ("백금강괴 묶음", "무기", "Weapon"));
        var addedPrices = latest.Prices.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        addedPrices["혹한의 신규 갑옷 투구ZZ"] = P("혹한의 신규 갑옷 투구ZZ", 11_000);
        var unmapped = HokhanCostPricing.Average(HokhanMarketRules.SelectRecipes(added), latest with { Prices = addedPrices });
        Assert(unmapped.Unmapped.SequenceEqual(["혹한의 엠블럼ZZ", "혹한의 비약"]) && unmapped.Prices[HokhanSlot.Helmet] is { Average: 8_000m, ItemCount: 4 }
               && unmapped.Prices[HokhanSlot.Weapon].ItemCount == 2,
            "게임 데이터에 새 혹한 방어구가 생기면 이름 매핑 없이 장비 부위로 평균에 들어가고, 부위가 없는 혹한 품목·혹한이 아닌 품목은 제외");
        Assert(HokhanCostPricing.SlotOf(new CraftingRecipe("혹한의 페리도트 네크리스ZZ", [new("백금강괴", 1)], "장신구", "Accessory")) == HokhanSlot.Necklace
               && HokhanCostPricing.SlotOf(new CraftingRecipe("잔영의 페리도트 네크리스ZZ", [new("백금강괴", 1)], "장신구", "Accessory")) is null,
            "장비 부위(Accessory→목걸이)로 슬롯을 정하고 혹한이 아닌 장비는 슬롯 없음");
    }

    private static void ResponseTests()
    {
        var response = HokhanCostCommand.Build(9_400, 10_172, G, Crafting(), TestLatest(), "모비라이프 제공", s_Now);
        var embed = response.Embed!;
        var text = embed.Description + string.Join("\n", embed.Fields.Select(f => f.Name + "\n" + f.Value)) + embed.Footer!.Value.Text;
        Assert(embed.Title == "혹한 비용 계산" && embed.Description.Contains("현재 9,400 → 목표 10,172") && embed.Description.Contains("예상 도달 저항: 10,174")
               && embed.Description.Contains("예상 추가 비용: **약 164,000데카**"), "현재·목표·도달 저항과 예상 비용을 쉼표로 표시");
        Assert(embed.Fields[0].Value == "• 무기 2개\n• 반지 20개" && embed.Fields[1].Value == "• 무기 12,000데카\n• 반지 7,000데카",
            "추가 구매 수량과 적용 평균 단가를 줄 목록으로 표시(표 미사용)");
        Assert(text.Contains(HokhanCostCommand.OrderNotice) && text.Contains(HokhanCostCommand.EstimateNotice) && text.Contains(HokhanCostCommand.PremiseNotice)
               && text.Contains("시세 수집: 2026-10-19 22:00 KST") && embed.Footer.Value.Text.Contains("모비라이프 제공") && !text.Contains("⚠️"),
            "응답에 맞추는 순서 기준·추정 전제·시세 수집 시각(KST)·모비라이프 출처 포함");
        var stale = HokhanCostCommand.Build(9_400, 10_172, G, Crafting(), TestLatest(), "모비라이프 제공", s_Now.AddHours(2)).Embed!;
        Assert(stale.Fields.Any(f => f.Value.Contains("시세 수집: 2026-10-19 22:00 KST · ⚠️ 최근 수집에 실패해 이전 시세를 사용했어요")),
            "최근 정각 수집을 놓친 이전 시세면 수집 시각과 오래된 시세임을 표시");

        var done = HokhanCostCommand.Build(10_174, 9_800, G, Crafting(), null, "모비라이프 제공", s_Now).Embed!;
        Assert(done.Description.Contains("추가 비용은 0데카") && done.Description.Contains(HokhanCostCommand.OrderNotice), "목표가 현재 이하면 시세 없이도 0데카");
        Assert(HokhanCostCommand.Build(9_300, 10_172, G, Crafting(), TestLatest(), "모비라이프 제공", s_Now).Message is { } range
               && range.Contains("9,400~13,000") && range.Contains("10성 원형·고대 룬"), "범위 밖이면 지원 범위와 계산 전제를 안내");
        Assert(HokhanCostCommand.Build(9_410, 10_172, G, Crafting(), TestLatest(), "모비라이프 제공", s_Now).Message is { } grid
               && grid.Contains("계산 전제와 맞지 않아요") && grid.Contains("18 단위"), "현재 입력이 18 간격이 아니면 반올림하지 않고 전제 불일치를 안내");
        Assert(HokhanCostCommand.Build(9_400, 10_172, G, Crafting(), null, "모비라이프 제공", s_Now).Message == "아직 혹한 시세를 준비하지 못했어요. 정각 시세 수집 이후에 다시 시도해 주세요.",
            "시세 캐시가 없으면 준비 전 안내");
        var noRing = TestLatest();
        noRing = noRing with { Prices = noRing.Prices.Where(x => x.Key != "혹한의 페리도트 링ZZ").ToDictionary(x => x.Key, x => x.Value) };
        Assert(HokhanCostCommand.Build(9_400, 10_172, G, Crafting(), noRing, "모비라이프 제공", s_Now).Message is { } missing
               && missing.Contains("반지의 유효한 혹한 시세가 없어") && missing.Contains("모비라이프 제공"), "필요 그룹 시세가 없으면 0데카로 대체하지 않고 추정 불가 안내");
    }

    private static async Task CacheTestsAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "molly-haeyeon-cost-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HokhanMarketStore(Path.Combine(directory, "database", "molly.sqlite"));
            await store.InitializeAsync();
            await store.SaveRunAsync(s_Collected, TestLatest().Prices.Values.Select(x => new HokhanPriceSnapshot(x, true)),
                new Dictionary<ulong, IReadOnlyDictionary<string, ItemPriceState>>(), [], []);
            // 명령은 시세 공급자(IMarketPriceSource)를 받지 않고 저장소의 마지막 정각 시세만 읽습니다.
            var latest = await store.LoadLatestPricesAsync();
            var embed = HokhanCostCommand.Build(9_400, 10_172, G, Crafting(), latest, "모비라이프 제공", s_Now).Embed!;
            Assert(embed.Description.Contains("약 164,000데카") && embed.Timestamp == s_Collected,
                "저장소 캐시(정각 수집 결과)만으로 응답하고 API를 추가로 호출하지 않음");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch (ArgumentOutOfRangeException) { return true; }
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
}
