using System.Net;
using Discord;
using Molly.Crafting;
using Molly.HokhanMarket;
using Molly.Market;
using Molly.MobiLife;

internal static class HokhanMarketTests
{
    // 게임 데이터 제작 레시피(UnpackCraftingDataset 결과)에서 행만 줄인 샘플
    internal static readonly CraftingTable Crafting = new([
        new("혹한의 숏소드ZZ", [new("흑철강괴", 5), new("특급 목재", 5), new("포식의 마력석", 15), new("망령의 영혼석", 80)], "무기", "Weapon"),
        new("혹한의 페리도트 링ZZ", [new("세공된 가넷ZZ", 1), new("흑철강괴", 4), new("포식의 마력석", 8)], "장신구", "Ring"),
        new("다른 장비", [new("흑철강괴", 1)], "무기", "Weapon"),
    ]);

    public static async Task RunAsync()
    {
        CraftingTests();
        EvaluatorTests();
        ReportTests();
        GreatSuccessTests();
        LinkTests();
        await GreatSuccessStateTestsAsync();
        await MonitorTestsAsync();
        await GuildThresholdTestsAsync();
        await MobiLifeSourceTestsAsync();
    }

    private static void CraftingTests()
    {
        Assert(HokhanMarketRules.SelectRecipes(Crafting).Select(x => x.Name).SequenceEqual(["혹한의 숏소드ZZ", "혹한의 페리도트 링ZZ"]), "혹한의로 시작하는 레시피만 선택");
    }

    private static readonly DateTimeOffset s_Now = new(2026, 9, 24, 3, 0, 0, TimeSpan.Zero);

    private static MarketPrice P(string name, long price, long count = 100, bool soldOut = false) =>
        new(name.GetHashCode(), name, "아이템", price, count, soldOut, s_Now);

    private static Dictionary<string, MarketPrice> Prices(params MarketPrice[] prices) => prices.ToDictionary(x => x.Name, StringComparer.Ordinal);

    private static void EvaluatorTests()
    {
        var recipes = HokhanMarketRules.SelectRecipes(Crafting);
        var tracked = HokhanMarketEvaluator.TrackedNames(recipes);
        Assert(tracked.Count == 6 && tracked["혹한의 숏소드ZZ"] && !tracked["흑철강괴"] && !tracked.ContainsKey("세공된 가넷ZZ"),
            "추적 대상은 혹한 제작품과 재료이며 무가치 재료(세공된 가넷ZZ)는 제외");

        // 숏소드 재료 합계: 흑철강괴 5×100 + 특급 목재 5×100 + 포식 15×100 + 망령 80×10 = 3,300
        // 링 재료 합계: 페리도트 0 + 흑철강괴 4×100 + 포식 8×100 = 1,200
        var initial = Prices(P("혹한의 숏소드ZZ", 4000), P("혹한의 페리도트 링ZZ", 1000),
            P("흑철강괴", 100), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10));
        var first = HokhanMarketEvaluator.Evaluate(recipes, initial, new Dictionary<string, ItemPriceState>(), new Dictionary<string, CraftState>(), s_Now);
        Assert(!first.HasAlerts && first.PriceStates["혹한의 숏소드ZZ"] is { BaselinePrice: 4000, CurrentPrice: 4000 },
            "처음에는 현재시세를 과거시세로 두고 알리지 않음");
        Assert(first.CraftStates["혹한의 숏소드ZZ"] is { Advantage: CraftAdvantage.Craft, MaterialCost: 3300 } &&
               first.CraftStates["혹한의 페리도트 링ZZ"] is { Advantage: CraftAdvantage.Buy, MaterialCost: 1200 },
            "무가치 재료를 0으로 계산해 제작·구매 유불리 초기 상태 저장");

        var later = s_Now.AddHours(1);
        // 제작품 +9%는 알리지 않고 현재시세만 갱신, 재료 +19%는 알리지 않음
        var small = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 4360), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 119), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)),
            first.PriceStates, first.CraftStates, later);
        Assert(small.PriceAlerts.Count == 0 && small.PriceStates["혹한의 숏소드ZZ"] is { BaselinePrice: 4000, CurrentPrice: 4360 } &&
               small.PriceStates["흑철강괴"] is { BaselinePrice: 100, CurrentPrice: 119 }, "기준 미만 변동은 과거시세를 유지하고 현재시세만 갱신");

        // 제작품 -10%, 재료 +20%는 알리고 과거시세를 현재시세로 갱신
        var big = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 3600), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 120), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)),
            small.PriceStates, small.CraftStates, later);
        Assert(big.PriceAlerts.Count == 2 &&
               big.PriceAlerts.Single(x => x.IsProduct) is { Name: "혹한의 숏소드ZZ", BaselinePrice: 4000, CurrentPrice: 3600 } &&
               big.PriceAlerts.Single(x => !x.IsProduct) is { Name: "흑철강괴", BaselinePrice: 100, CurrentPrice: 120 } &&
               big.PriceStates["혹한의 숏소드ZZ"].BaselinePrice == 3600 && big.PriceStates["흑철강괴"].BaselinePrice == 120,
            "제작품 10%·재료 20% 이상 변동 시 알리고 과거시세 갱신");

        var custom = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 3600), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 110), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)),
            small.PriceStates, small.CraftStates, later, new HokhanThresholds(0.15m, 0.05m));
        Assert(custom.PriceAlerts.Single() is { Name: "흑철강괴", IsProduct: false } && custom.PriceStates["혹한의 숏소드ZZ"].BaselinePrice == 4000,
            "등락률을 장비 15%·재료 5%로 정하면 장비 -10%는 알리지 않고 재료 +10%는 알림");

        var joined = HokhanMarketEvaluator.EvaluatePrices(recipes,
            Prices(P("혹한의 숏소드ZZ", 3600), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 100)),
            new Dictionary<string, ItemPriceState>(), HokhanThresholds.Default, later,
            Prices(P("혹한의 숏소드ZZ", 4000), P("혹한의 페리도트 링ZZ", 1000, count: 2)));
        Assert(joined.Alerts.Single() is { Name: "혹한의 숏소드ZZ", BaselinePrice: 4000, CurrentPrice: 3600 } &&
               joined.States["혹한의 페리도트 링ZZ"].BaselinePrice == 1000 && joined.States["흑철강괴"].BaselinePrice == 100,
            "과거시세가 없는 길드는 직전 수집 시세(믿을 만할 때)를 과거시세로 삼아 비교하고, 없으면 현재시세로 시작");

        // 숏소드 재료 합계 3,400 대비 완제품 3,350(-1.5%)은 여유 폭 안이라 유불리를 바꾸지 않음
        var band = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 3350), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 120), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)),
            big.PriceStates, big.CraftStates, later);
        Assert(band.CraftAlerts.Count == 0 && band.CraftStates["혹한의 숏소드ZZ"] is { Advantage: CraftAdvantage.Craft, ProductPrice: 3350 },
            "제작비와 구매가 차이가 여유 폭(3%) 안이면 유불리 알림 없음");

        // 완제품 3,290(재료 3,400 대비 -3.2%)이면 완제품 구매가 더 저렴해진 것으로 알림
        var switched = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 3290), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 120), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)),
            band.PriceStates, band.CraftStates, later);
        Assert(switched.CraftAlerts.Single() is { ProductName: "혹한의 숏소드ZZ", Advantage: CraftAdvantage.Buy, ProductPrice: 3290, MaterialCost: 3400 } &&
               switched.CraftStates["혹한의 숏소드ZZ"].Advantage == CraftAdvantage.Buy, "완제품 구매가가 재료 합계보다 싸지면 알리고 상태 갱신");

        // 링 재료 합계 1,280 대비 완제품 1,400(+9.4%)이면 제작이 더 저렴해진 것으로 알림
        var craftSwitch = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 3290), P("혹한의 페리도트 링ZZ", 1400), P("흑철강괴", 120), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)),
            switched.PriceStates, switched.CraftStates, later);
        Assert(craftSwitch.CraftAlerts.Single() is { ProductName: "혹한의 페리도트 링ZZ", Advantage: CraftAdvantage.Craft, MaterialCost: 1280 },
            "완제품 구매가가 재료 합계보다 비싸지면 제작 유리로 알림");

        // 매물 부족·매진·누락 시세는 판정에서 빼고 이전 상태 유지
        var unreliable = HokhanMarketEvaluator.Evaluate(recipes,
            Prices(P("혹한의 숏소드ZZ", 1000, count: 2), P("혹한의 페리도트 링ZZ", 100), P("흑철강괴", 120, soldOut: true), P("특급 목재", 100), P("포식의 마력석", 100)),
            craftSwitch.PriceStates, craftSwitch.CraftStates, later);
        Assert(unreliable.PriceAlerts.All(x => x.Name == "혹한의 페리도트 링ZZ") &&
               unreliable.UnreliableNames.Order().SequenceEqual(new[] { "흑철강괴", "혹한의 숏소드ZZ" }.Order()) &&
               unreliable.MissingNames.SequenceEqual(["망령의 영혼석"]) &&
               unreliable.PriceStates["혹한의 숏소드ZZ"].CurrentPrice == 3290 &&
               unreliable.CraftAlerts.Count == 0 && unreliable.CraftStates["혹한의 페리도트 링ZZ"].Advantage == CraftAdvantage.Craft,
            "매물 부족·매진·누락 시세는 변동·유불리 판정에서 제외하고 이전 상태 유지");
    }

    private static void ReportTests()
    {
        var recipes = HokhanMarketRules.SelectRecipes(Crafting);
        // 숏소드 재료 합계 3,300 / 링 재료 합계 1,200(페리도트 0)
        var prices = Prices(P("혹한의 숏소드ZZ", 3960), P("혹한의 페리도트 링ZZ", 1000, count: 2),
            P("흑철강괴", 100), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10));

        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.Weapons, recipes, prices).SequenceEqual(["혹한의 숏소드ZZ · **3,960** (매물 100개)"]) &&
               HokhanMarketReport.BuildLines(HokhanPriceView.Accessories, recipes, prices).SequenceEqual(["혹한의 페리도트 링ZZ · **1,000** (매물 2개, 적음)"]) &&
               HokhanMarketReport.ItemCount(HokhanPriceView.Weapons, recipes) == 1,
            "/혹한시세 혹한무기·혹한장신구: 제작 분류가 같은 혹한 아이템만 표시");
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.HeavyArmors, recipes, prices).Count == 0 && HokhanMarketReport.ItemCount(HokhanPriceView.HeavyArmors, recipes) == 0,
            "/혹한시세 혹한중갑: 해당 재질의 방어구가 없으면 빈 목록");
        var armors = new CraftingRecipe[]
        {
            new("혹한의 비늘 갑옷 투구ZZ", [new("흑철강괴", 4)], "방어구", "Hat", "중갑"),
            new("혹한의 가죽 갑옷 투구ZZ", [new("특급 가죽", 4)], "방어구", "Hat", "경갑"),
            new("혹한의 전투복 투구ZZ", [new("특급 옷감", 4)], "방어구", "Hat", "천옷"),
            new("혹한의 전투복 상의ZZ", [new("특급 옷감", 5)], "방어구", "Top", "천옷"),
        };
        var armorPrices = Prices(armors.Select(x => P(x.Name, 500)).ToArray());
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.HeavyArmors, armors, armorPrices).SequenceEqual(["혹한의 비늘 갑옷 투구ZZ · **500** (매물 100개)"]) &&
               HokhanMarketReport.BuildLines(HokhanPriceView.LightArmors, armors, armorPrices).SequenceEqual(["혹한의 가죽 갑옷 투구ZZ · **500** (매물 100개)"]) &&
               HokhanMarketReport.ItemCount(HokhanPriceView.ClothArmors, armors) == 2 && HokhanMarketReport.Title(HokhanPriceView.ClothArmors) == "💹 혹한 천옷 시세" &&
               HokhanMarketReport.ProductLabel(HokhanPriceView.LightArmors) == "경갑 방어구" && HokhanMarketReport.ProductLabel(HokhanPriceView.Weapons) == "무기",
            "/혹한시세 혹한중갑·혹한경갑·혹한천옷: 방어구를 재질(중갑·경갑·천옷)별로 나눠 표시");

        var materials = HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, prices);
        Assert(HokhanMarketReport.ItemCount(HokhanPriceView.Materials, recipes) == 5 && materials.Count(x => x.StartsWith("흑철강괴 · ")) == 1 &&
               materials.Contains("세공된 가넷ZZ · 0 (무가치 재료, 조회하지 않음)"),
            "/혹한시세 혹한재료: 여러 아이템에 쓰이는 재료도 한 번만 표시하고 무가치 재료는 0으로 표시");
        Assert(materials.SequenceEqual([
                "**[마력석]**", "포식의 마력석 · **100** (매물 100개)", "",
                "**[영혼석]**", "망령의 영혼석 · **10** (매물 100개)", "",
                "**[기타]**", "흑철강괴 · **100** (매물 100개)", "특급 목재 · **100** (매물 100개)", "세공된 가넷ZZ · 0 (무가치 재료, 조회하지 않음)"]),
            "/혹한시세 혹한재료: 마력석·영혼석·기타 순으로 분류하고 분류 안은 시트 순서 유지");
        Assert(HokhanMarketReport.MaterialCategory("마력석 조각") == "마력석" && HokhanMarketReport.MaterialCategory("영혼석") == "영혼석" &&
               HokhanMarketReport.MaterialCategory("흑철강괴") == "기타", "재료 분류는 이름 포함 여부로 판정");

        var totals = HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, prices);
        Assert(totals[0] == "⚒️ **혹한의 숏소드ZZ** 완제품 3,960 / 재료 합계 3,300 · 완제품이 20.0% 높음 → 재료 구매 후 제작이 저렴" &&
               totals[1] == "🛒 **혹한의 페리도트 링ZZ** 완제품 1,000 (매물 2개) / 재료 합계 1,200 · 완제품이 16.7% 낮음 → 완제품 구매가 저렴",
            "/혹한시세 총혹한재료: 아이템별 완제품 시세·재료 합계와 높고 낮은 비율 표시");

        var missing = Prices(P("혹한의 숏소드ZZ", 3960), P("흑철강괴", 100, soldOut: true), P("특급 목재", 100), P("포식의 마력석", 100));
        var partial = HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, missing);
        Assert(partial[0] == "❔ **혹한의 숏소드ZZ** 완제품 3,960 / 재료 합계 계산 불가(흑철강괴, 망령의 영혼석 시세 없음)" &&
               partial[1].StartsWith("❔ **혹한의 페리도트 링ZZ** 완제품 시세 없음") &&
               HokhanMarketReport.BuildLines(HokhanPriceView.Accessories, recipes, missing)[0] == "혹한의 페리도트 링ZZ · 시세 없음",
            "시세 없음·매진 재료가 있으면 재료 합계를 계산하지 않고 이유 표시");
        EstimateTests();

        var kinds = new HashSet<string>();
        for (var seed = 0; seed < 200; seed++)
        {
            var test = HokhanMarketReport.BuildTestEvaluation(recipes, prices, new Random(seed))!;
            var alertCount = test.PriceAlerts.Count + test.CraftAlerts.Count;
            if (alertCount is < 1 or > 3 || test.PriceAlerts.Count > 0 && test.CraftAlerts.Count > 0)
                throw new Exception($"테스트 알림 개수·종류 오류 seed={seed}");
            if (test.PriceAlerts.Any(x => x.CurrentPrice != prices[x.Name].MinPrice ||
                    Math.Abs(x.ChangeRate) < HokhanMarketRules.ChangeThreshold(x.IsProduct) - 0.001m))
                throw new Exception($"테스트 시세 변동이 기준 미만 seed={seed}");
            if (test.CraftAlerts.Any(x => x.Advantage != (x.ProductPrice >= x.MaterialCost ? CraftAdvantage.Craft : CraftAdvantage.Buy)))
                throw new Exception($"테스트 유불리가 실제 시세와 다름 seed={seed}");
            kinds.Add(test.PriceAlerts.Count > 0 ? "price" : "craft");
        }
        Assert(kinds.SetEquals(["price", "craft"]), "알림 테스트는 저장 시세로 두 알림 중 하나를 무작위로 1~3개 만들고, 가상 변동은 기준 이상");
        var strict = new HokhanThresholds(0.40m, 0.50m);
        Assert(Enumerable.Range(0, 100).All(seed => HokhanMarketReport.BuildTestEvaluation(recipes, prices, new Random(seed), strict)!
                .PriceAlerts.All(x => Math.Abs(x.ChangeRate) >= strict.For(x.IsProduct) - 0.001m)),
            "알림 테스트의 가상 변동은 길드 등락률 이상");
        Assert(HokhanMarketReport.BuildTestEvaluation(recipes, new Dictionary<string, MarketPrice>(), new Random(1)) is null,
            "저장 시세가 없으면 테스트 알림을 만들지 않음");
        var testEmbeds = HokhanMarketMessages.BuildAlertEmbeds(HokhanMarketReport.BuildTestEvaluation(recipes, prices, new Random(3))!, s_Now, "모비라이프 제공", "[테스트] ");
        Assert(testEmbeds[0].Title.StartsWith("[테스트] 💹 혹한 시세 알림") && testEmbeds[0].Footer!.Value.Text.Contains("모비라이프 제공") &&
               testEmbeds[0].Description.Contains("**🔀 상승·하락 흐름**"),
            "테스트 알림은 제목에 [테스트]를 붙이고 출처 표기, 확정 흐름 예시 한 줄 포함");
    }

    // 대성공 12%·평균 추가 1.1개 → 평균 1.132개
    private static readonly CraftingRecipe s_GreatRecipe = new("혹한의 G", [new("흑철강괴", 10), new("M 마력석", 10)], "무기", "Weapon",
        GreatSuccessRate: 0.12m, GreatSuccessBonus: 1.1m);

    private const string GreatNote = "-# 제작비는 대성공 확률 12%를 감안해 보정한 평균값이에요(제작 성공률 100% 기준).";

    private static void GreatSuccessTests()
    {
        CraftingRecipe[] recipes = [s_GreatRecipe];
        Assert(s_GreatRecipe.ExpectedQuantity == 1.132m && new CraftingRecipe("X", []).ExpectedQuantity == 1, "평균 제작 개수 = 기본 개수 + 대성공 확률 × 평균 추가 개수");

        // 재료 합계 11,320 → 개당 10,000. 완제품 11,000은 재료 합계보다 싸지만 보정하면 제작이 저렴합니다.
        var prices = Prices(P("혹한의 G", 11000), P("흑철강괴", 1000), P("M 마력석", 132));
        var lines = HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, prices);
        Assert(lines.SequenceEqual(["⚒️ **혹한의 G** 완제품 11,000 / 재료 합계 11,320 · 대성공 반영 개당 10,000 · 완제품이 10.0% 높음 → 재료 구매 후 제작이 저렴", "", GreatNote]),
            "/혹한시세 총혹한재료: 대성공을 감안한 개당 제작비로 비교하고 맨 아래에 보정 안내 표시");
        // (11,000 × 1.132 − 10,000) ÷ 10 = 245.2
        var noMaterial = Prices(P("혹한의 G", 11000), P("흑철강괴", 1000));
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, noMaterial)[0].Contains("개당 245 이하로 구하면 제작이 저렴"),
            "시세 없는 재료의 손익 한도에도 대성공 반영");
        Assert(HokhanMaterialEstimator.Estimate(recipes, noMaterial)["M 마력석"].Low == 100 &&
               !HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, prices).Contains(GreatNote),
            "재료 추정치에는 대성공을 반영하지 않고 재료 목록에는 안내를 붙이지 않음");

        // 대성공 반영 전 상태(평균 1개, 구매 유리)에서 기준만 바뀌면 알리지 않고 상태를 새로 둠
        var old = new Dictionary<string, CraftState> { ["혹한의 G"] = new("혹한의 G", CraftAdvantage.Buy, 11000, 11320, s_Now) };
        var reset = HokhanMarketEvaluator.EvaluateCrafts(recipes, prices, old, s_Now);
        Assert(reset.Alerts.Count == 0 && reset.States["혹한의 G"] is { Advantage: CraftAdvantage.Craft, MaterialCost: 11320, ExpectedQuantity: 1.132m },
            "대성공 계산 기준이 바뀐 첫 회차는 유불리가 달라져도 알리지 않음");
        // 개당 10,000 대비 9,800(-2%)은 여유 폭 안, 9,600(-4%)은 구매 유리로 전환
        var band = HokhanMarketEvaluator.EvaluateCrafts(recipes, Prices(P("혹한의 G", 9800), P("흑철강괴", 1000), P("M 마력석", 132)), reset.States, s_Now);
        var switched = HokhanMarketEvaluator.EvaluateCrafts(recipes, Prices(P("혹한의 G", 9600), P("흑철강괴", 1000), P("M 마력석", 132)), band.States, s_Now);
        Assert(band.Alerts.Count == 0 && switched.Alerts.Single() is { Advantage: CraftAdvantage.Buy, MaterialCost: 11320, UnitCost: 10000, PremiumRate: -0.04m },
            "유불리 전환과 3% 여유는 대성공을 감안한 개당 제작비로 판정");

        HokhanEvaluation Alerts(IReadOnlyList<PriceChangeAlert> price, IReadOnlyList<CraftSwitchAlert> craft) =>
            new(price, craft, new Dictionary<string, ItemPriceState>(), switched.States, [], []);
        var text = HokhanMarketMessages.BuildAlertEmbeds(Alerts([], switched.Alerts), s_Now, "모비라이프 제공").Single().Description;
        Assert(text.Contains("완제품 9,600 / 재료 합계 11,320 · 대성공 반영 개당 10,000 (완제품이 -4.0%)") && text.EndsWith(GreatNote, StringComparison.Ordinal),
            "유불리 알림에 보정한 제작비를 적고 맨 아래에 안내 표시");
        var priceOnly = HokhanMarketMessages.BuildAlertEmbeds(Alerts([new("혹한의 G", true, 100, 200)], []), s_Now, "모비라이프 제공").Single().Description;
        Assert(!priceOnly.Contains("대성공"), "유불리 변동이 없는 알림에는 안내를 붙이지 않음");
    }

    private static async Task GreatSuccessStateTestsAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), "molly-great-success-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "test.db");
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path};Pooling=False"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE haeyeon_craft_state (product_name TEXT PRIMARY KEY, advantage TEXT NOT NULL, product_price INTEGER NOT NULL,
                        material_cost INTEGER NOT NULL, updated_at_utc TEXT NOT NULL);
                    INSERT INTO haeyeon_craft_state VALUES ('혹한의 G', 'Buy', 11000, 11320, '2026-09-24T03:00:00.0000000+00:00');
                    """;
                await command.ExecuteNonQueryAsync();
            }
            var store = new HokhanMarketStore(path);
            await store.InitializeAsync();
            Assert((await store.LoadCraftStatesAsync())["혹한의 G"] is { Advantage: CraftAdvantage.Buy, ExpectedQuantity: 1 }, "이전 DB의 유불리 상태는 대성공 미반영(1개)으로 읽음");
            await store.SaveRunAsync(s_Now, [], new Dictionary<ulong, IReadOnlyDictionary<string, ItemPriceState>>(),
                [new CraftState("혹한의 G", CraftAdvantage.Craft, 11000, 11320, s_Now, 1.132m)], []);
            Assert((await store.LoadCraftStatesAsync())["혹한의 G"] is { Advantage: CraftAdvantage.Craft, ExpectedQuantity: 1.132m }, "판정에 쓴 평균 제작 개수 저장·복원");
        }
        finally { Directory.Delete(dir, true); }
    }

    private static void EstimateTests()
    {
        // 추정 재료 M: A (1000-400)/2=300, B (1300-400)/2=450, C (900-400)/2=250 → 최소 250, 중앙 300
        CraftingRecipe Recipe(string name, params CraftingIngredient[] extra) => new(name, [new("강괴", 4), new("세공된 가넷ZZ", 1), .. extra], "무기");
        var recipes = new[] { Recipe("혹한의 A", new CraftingIngredient("M 마력석", 2)), Recipe("혹한의 B", new CraftingIngredient("M 마력석", 2)), Recipe("혹한의 C", new CraftingIngredient("M 마력석", 2)) };
        MarketPrice[] products = [P("혹한의 A", 1000), P("혹한의 B", 1300), P("혹한의 C", 900), P("강괴", 100)];
        var prices = Prices(products);
        Assert(HokhanMaterialEstimator.Estimate(recipes, prices).Single() is { Key: "M 마력석", Value: { Low: 250, High: 300, SampleCount: 3 } },
            "시세 없는 재료 추정: 완제품 역산값의 최솟값~중앙값");
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, prices).SequenceEqual([
                "**[마력석]**", "M 마력석 · 시세 없음 · 추정치 약 250~300", "",
                "**[기타]**", "강괴 · **100** (매물 100개)", "세공된 가넷ZZ · 0 (무가치 재료, 조회하지 않음)", "", HokhanMaterialEstimator.Note]),
            "/혹한시세 혹한재료: 시세 없는 재료에 추정치임을 표기하고 설명을 붙임");
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, prices)[0] ==
                "🧮 **혹한의 A** 완제품 1,000 / M 마력석(시세 없음) 외 재료 400 · M 마력석 2개를 개당 300 이하로 구하면 제작이 저렴(추정치)",
            "/혹한시세 총혹한재료: 재료 하나만 시세가 없으면 손익분기 단가 표시");

        var soldOut = Prices([.. products, P("M 마력석", 0, count: 0, soldOut: true)]);
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, soldOut)[1] == "M 마력석 · 매진 · 추정치 약 250~300", "매진 재료도 추정치 표시");
        var listed = Prices([.. products, P("M 마력석", 280, count: 1)]);
        Assert(HokhanMaterialEstimator.Estimate(recipes, listed).Count == 0 &&
               HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, listed).All(x => !x.Contains("추정치")), "매물이 하나라도 있으면 추정치 대신 실제 시세 표시");

        // 믿을 수 없는 완제품(매물 2개)과 나머지 재료보다 싼 완제품은 표본에서 제외
        var filtered = Prices(P("혹한의 A", 1000), P("혹한의 B", 1300, count: 2), P("혹한의 C", 300), P("강괴", 100));
        Assert(HokhanMaterialEstimator.Estimate(recipes, filtered).Single().Value is { Low: 300, High: 300, SampleCount: 1 } &&
               HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, filtered)[1] == "M 마력석 · 시세 없음 · 추정치 약 300" &&
               HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, filtered)[2] == "🛒 **혹한의 C** 완제품 300 / M 마력석(시세 없음) 외 재료 400 → 완제품 구매가 저렴",
            "추정에서 매물 부족·역산값 0 이하 완제품 제외");
        Assert(HokhanMaterialEstimator.Estimate(recipes, Prices(P("혹한의 A", 1000), P("강괴", 100, count: 2))).Count == 0 &&
               HokhanMaterialEstimator.Estimate(recipes, Prices(P("혹한의 A", 1000))).Count == 0 &&
               HokhanMaterialEstimator.Estimate([Recipe("혹한의 A", new CraftingIngredient("M 마력석", 2), new CraftingIngredient("N 마력석", 2))], prices).Count == 0,
            "나머지 재료 시세가 없거나 부족하고, 시세 없는 재료가 둘 이상이면 추정하지 않음");
        var evaluation = HokhanMarketEvaluator.Evaluate(recipes, prices, new Dictionary<string, ItemPriceState>(), new Dictionary<string, CraftState>(), s_Now);
        Assert(evaluation.CraftStates.Count == 0 && !evaluation.PriceStates.ContainsKey("M 마력석"), "추정치는 알림 판정에 쓰지 않음");
    }

    private static void LinkTests()
    {
        static string? Url(long kindId) => $"https://example.test/item/{kindId}";
        var recipes = HokhanMarketRules.SelectRecipes(Crafting);
        var prices = Prices(P("혹한의 숏소드ZZ", 3960) with { KindId = 11 }, P("혹한의 페리도트 링ZZ", 1000) with { KindId = 12 },
            P("흑철강괴", 100) with { KindId = 21 }, P("특급 목재", 100) with { KindId = 22 }, P("포식의 마력석", 100) with { KindId = 23 }, P("망령의 영혼석", 10) with { KindId = 24 });

        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.Weapons, recipes, prices, Url).SequenceEqual(["[혹한의 숏소드ZZ](https://example.test/item/11) · **3,960** (매물 100개)"]),
            "/혹한시세 아이템: 이름을 상세 페이지 링크로 표시");
        var materials = HokhanMarketReport.BuildLines(HokhanPriceView.Materials, recipes, prices, Url);
        Assert(materials.Contains("[흑철강괴](https://example.test/item/21) · **100** (매물 100개)") && materials.Contains("**[기타]**") &&
               materials.Contains("세공된 가넷ZZ · 0 (무가치 재료, 조회하지 않음)"),
            "/혹한시세 혹한재료: 재료 이름은 링크, 분류 머리글과 시세가 없는 무가치 재료는 링크 없이 표시");
        var totals = HokhanMarketReport.BuildLines(HokhanPriceView.ProductTotals, recipes, prices, Url);
        Assert(totals[0].StartsWith("⚒️ **[혹한의 숏소드ZZ](https://example.test/item/11)** 완제품 3,960"),
            "/혹한시세 총혹한재료: 아이템 이름을 굵은 링크로 표시");
        Assert(HokhanMarketReport.BuildLines(HokhanPriceView.Weapons, recipes, Prices(), Url).SequenceEqual(["혹한의 숏소드ZZ · 시세 없음"]),
            "저장된 시세가 없는 아이템은 kind_id를 몰라 링크 없이 표시");

        var later = s_Now.AddHours(1);
        var first = HokhanMarketEvaluator.Evaluate(recipes, Prices(P("혹한의 숏소드ZZ", 4000), P("혹한의 페리도트 링ZZ", 1000), P("흑철강괴", 100), P("특급 목재", 100),
            P("포식의 마력석", 100), P("망령의 영혼석", 10)), new Dictionary<string, ItemPriceState>(), new Dictionary<string, CraftState>(), s_Now);
        var moved = HokhanMarketEvaluator.Evaluate(recipes, Prices(P("혹한의 숏소드ZZ", 3000) with { KindId = 11 }, P("혹한의 페리도트 링ZZ", 1000) with { KindId = 12 },
            P("흑철강괴", 100), P("특급 목재", 100), P("포식의 마력석", 100), P("망령의 영혼석", 10)), first.PriceStates, first.CraftStates, later);
        Assert(moved.PriceAlerts.Single() is { Name: "혹한의 숏소드ZZ", KindId: 11 } && moved.CraftAlerts.Single() is { ProductName: "혹한의 숏소드ZZ", KindId: 11 },
            "혹한 시세 변동·유불리 알림은 아이템 링크용 kind_id를 함께 담음");
        var text = HokhanMarketMessages.BuildAlertEmbeds(moved, later, "모비라이프 제공", itemUrl: Url)[0].Description;
        Assert(text.Contains("📉 [제작품] [혹한의 숏소드ZZ](https://example.test/item/11) 4,000 → 3,000") &&
               text.Contains("🛒 [혹한의 숏소드ZZ](https://example.test/item/11): 이제 **완제품을 사는** 쪽이 저렴해요"),
            "혹한 알림: 시세 변동·유불리 전환의 아이템 이름을 상세 페이지 링크로 표시");
        Assert(!HokhanMarketMessages.BuildAlertEmbeds(moved, later, "모비라이프 제공")[0].Description.Contains("](", StringComparison.Ordinal),
            "주소를 주지 않으면 링크 없이 이름만 표시");
    }

    private static async Task MonitorTestsAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "molly-haeyeon-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HokhanMarketStore(Path.Combine(directory, "database", "molly.sqlite"));
            await store.InitializeAsync();
            Assert(await store.SetChannelAsync(1, 10, s_Now) is null && (await store.SetChannelAsync(1, 11, s_Now))?.ChannelId == 10 &&
                   await store.SetChannelAsync(2, 20, s_Now) is null, "길드당 알림 채널 하나만 유지하고 다시 등록하면 채널을 옮김");
            var channels = await store.GetChannelsAsync();
            Assert(channels.Count == 2 && channels[0] is { GuildId: 1, ChannelId: 11 }, "등록된 채널 목록 조회");
            Assert((await store.RemoveChannelAsync(2))?.ChannelId == 20 && await store.RemoveChannelAsync(2) is null &&
                   (await store.GetChannelsAsync()).Count == 1, "해제하면 해당 길드 등록만 삭제");

            var now = s_Now;
            var recipes = HokhanMarketRules.SelectRecipes(Crafting);
            var source = new FakeSource();
            var sender = new FakeSender();
            var monitor = new HokhanMarketMonitor(_ => Task.FromResult(recipes), source, store, sender, () => now, _ => { });
            source.Set(("혹한의 숏소드ZZ", 4000), ("혹한의 페리도트 링ZZ", 1000), ("흑철강괴", 100), ("특급 목재", 100), ("포식의 마력석", 100), ("망령의 영혼석", 10), ("혹한의 다른 장비", 5));

            Assert(await store.GetLatestCollectedAtAsync() is null, "시세가 없으면 시작 시 즉시 수집 대상");
            var first = await monitor.CollectAsync(default);
            Assert(first.Success && sender.Sent.Count == 0 && await store.GetLatestCollectedAtAsync() == now &&
                   await store.CountLatestPricesAsync() == 6 && source.Keywords.SequenceEqual(HokhanMarketRules.SearchKeywords),
                "첫 수집은 검색어 5개로 조회해 추적 대상 시세만 저장하고 알리지 않음");

            now = now.AddHours(1);
            source.Set(("혹한의 숏소드ZZ", 3000), ("혹한의 페리도트 링ZZ", 1000), ("흑철강괴", 100), ("특급 목재", 100), ("포식의 마력석", 100), ("망령의 영혼석", 10));
            sender.FailChannel = 99;
            await store.SetChannelAsync(3, 99, now);
            var second = await monitor.CollectAsync(default);
            var states = await store.LoadPriceStatesAsync(1);
            var crafts = await store.LoadCraftStatesAsync();
            Assert(second.Success && sender.Sent.Count == 1 && sender.Sent[0].Channel.ChannelId == 11 &&
                   sender.Sent[0].Embeds[0].Description.Contains("혹한의 숏소드ZZ 4,000 → 3,000 (-25.0%)") &&
                   sender.Sent[0].Embeds[0].Description.Contains("완제품을 사는") &&
                   sender.Sent[0].Embeds[0].Footer!.Value.Text.Contains("모비라이프 제공") &&
                   !sender.Sent[0].Embeds[0].Description.Contains("상승·하락 흐름"),
                "변동·유불리 전환을 등록 채널에 출처와 함께 알리고, 한 채널 전송 실패가 다른 채널을 막지 않음");
            var latest = await store.LoadLatestPricesAsync();
            Assert(latest is { Prices.Count: 6 } && latest.CollectedAtUtc == now && latest.Prices["혹한의 숏소드ZZ"].MinPrice == 3000 &&
                   latest.Prices["혹한의 숏소드ZZ"].Category == "아이템" && !latest.Prices.ContainsKey("혹한의 다른 장비"),
                "/혹한시세는 마지막 정각 수집의 시세 전체를 대분류와 함께 읽음");
            Assert(states["혹한의 숏소드ZZ"].BaselinePrice == 3000 && crafts["혹한의 숏소드ZZ"].Advantage == CraftAdvantage.Buy &&
                   await store.CountLatestPricesAsync() == 6, "알림 뒤 과거시세·유불리 상태를 DB에 갱신하고, 시세는 마지막 회차만 남김(이력 누적 없음)");

            now = now.AddHours(1);
            source.FailKeyword = "영혼석";
            source.Set(("혹한의 숏소드ZZ", 9000));
            var failed = await monitor.CollectAsync(default);
            Assert(!failed.Success && sender.Sent.Count == 1 && (await store.LoadPriceStatesAsync(1))["혹한의 숏소드ZZ"].BaselinePrice == 3000 &&
                   await store.GetLatestCollectedAtAsync() == now.AddHours(-1), "검색어 하나라도 실패하면 알림·저장 없이 이번 회차를 건너뜀");

            var restarted = new HokhanMarketStore(Path.Combine(directory, "database", "molly.sqlite"));
            await restarted.InitializeAsync();
            Assert(await restarted.GetLatestCollectedAtAsync() is not null && (await restarted.LoadCraftStatesAsync()).Count == 2 &&
                   (await restarted.LoadLatestPricesAsync())?.Prices["혹한의 숏소드ZZ"].MinPrice == 3000,
                "재시작 후에도 DB의 마지막 정상 시세·상태가 남아 있음(실패한 회차는 덮어쓰지 않음)");

            source.FailKeyword = null;
            now = now.AddHours(2);
            source.Set(("혹한의 숏소드ZZ", 3000), ("혹한의 페리도트 링ZZ", 1000), ("흑철강괴", 100), ("특급 목재", 100), ("포식의 마력석", 100));
            await monitor.CollectAsync(default);
            var shrunk = await store.LoadLatestPricesAsync();
            Assert(await store.CountLatestPricesAsync() == 5 && !shrunk!.Prices.ContainsKey("망령의 영혼석"),
                "검색에서 빠진 재료의 옛 시세는 마지막 시세에 남기지 않음");

            // 재시작: 같은 정각 구간 안이면 수집하지 않고, 마지막 수집 이후 정각이 지났으면 즉시 수집
            var last = (await store.GetLatestCollectedAtAsync())!.Value;
            source.Keywords.Clear();
            await RunUntilScheduledAsync(recipes, source, store, sender, last);
            Assert(source.Keywords.Count == 0 && await store.GetLatestCollectedAtAsync() == last, "재시작 시 직전 정각 이후 수집 기록이 있으면 즉시 수집하지 않음");
            var missedAt = HokhanMarketMonitor.NextHourUtc(last).AddMinutes(3);
            await RunUntilScheduledAsync(recipes, source, store, sender, missedAt);
            Assert(source.Keywords.Count == HokhanMarketRules.SearchKeywords.Count && await store.GetLatestCollectedAtAsync() == missedAt,
                "재시작 시 마지막 수집 이후 정각을 놓쳤으면 즉시 수집");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }

        Assert(HokhanMarketMonitor.NextHourUtc(new DateTimeOffset(2026, 9, 24, 10, 59, 59, 900, TimeSpan.Zero)) == new DateTimeOffset(2026, 9, 24, 11, 0, 0, TimeSpan.Zero) &&
               HokhanMarketMonitor.NextHourUtc(new DateTimeOffset(2026, 9, 24, 11, 0, 0, TimeSpan.Zero)) == new DateTimeOffset(2026, 9, 24, 12, 0, 0, TimeSpan.Zero) &&
               HokhanMarketMonitor.NextHourUtc(new DateTimeOffset(2026, 9, 24, 23, 30, 0, TimeSpan.FromHours(9))) == new DateTimeOffset(2026, 9, 25, 0, 0, 0, TimeSpan.FromHours(9)),
            "다음 수집 시각은 항상 다음 정각(KST 기준으로도 정각)");
        var noon = new DateTimeOffset(2026, 9, 25, 13, 0, 0, TimeSpan.FromHours(9));
        Assert(HokhanMarketMonitor.NeedsCatchUp(null, noon) &&
               HokhanMarketMonitor.NeedsCatchUp(noon.AddMinutes(-3), noon.AddMinutes(3)) &&
               HokhanMarketMonitor.NeedsCatchUp(noon.AddMinutes(-3), noon) &&
               !HokhanMarketMonitor.NeedsCatchUp(noon, noon.AddMinutes(3)) &&
               !HokhanMarketMonitor.NeedsCatchUp(noon.AddMinutes(-3), noon.AddMinutes(-1)),
            "시세가 없거나 마지막 수집이 가장 최근 정각보다 이전이면 시작 시 즉시 수집(12:57 수집 후 13:03 시작 → 수집)");

        var many = new HokhanEvaluation(
            Enumerable.Range(0, 80).Select(i => new PriceChangeAlert($"혹한의 아주 긴 이름을 가진 테스트 장비 {i}ZZ", true, 10000, 12000)).ToArray(),
            [], new Dictionary<string, ItemPriceState>(), new Dictionary<string, CraftState>(), [], []);
        var embeds = HokhanMarketMessages.BuildAlertEmbeds(many, s_Now, "모비라이프 제공");
        Assert(embeds.Count > 1 && embeds.All(x => x.Description.Length <= HokhanMarketMessages.MaxDescriptionLength && x.Title.Contains("12:00 기준")),
            "알림이 많으면 Discord 글자 수 제한 안으로 Embed를 나누고 KST 기준 시각 표시");
    }

    private static async Task GuildThresholdTestsAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "molly-haeyeon-threshold-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new HokhanMarketStore(Path.Combine(directory, "database", "molly.sqlite"));
            await store.InitializeAsync();
            await store.SetChannelAsync(1, 10, s_Now);
            await store.SetChannelAsync(2, 20, s_Now, productChangePercent: 30, materialChangePercent: 5);
            Assert(await store.GetChannelAsync(1) is { ProductChangePercent: null, MaterialChangePercent: null } first &&
                   first.Thresholds == HokhanThresholds.Default &&
                   (await store.GetChannelAsync(2))!.Thresholds == new HokhanThresholds(0.30m, 0.05m),
                "등록 시 장비·재료 등락률을 길드별로 저장하고, 정하지 않으면 기본값(10%·20%) 사용");

            var now = s_Now;
            var recipes = HokhanMarketRules.SelectRecipes(Crafting);
            var source = new FakeSource();
            var sender = new FakeSender();
            var monitor = new HokhanMarketMonitor(_ => Task.FromResult(recipes), source, store, sender, () => now, _ => { });
            source.Set(("혹한의 숏소드ZZ", 4000), ("혹한의 페리도트 링ZZ", 1000), ("흑철강괴", 100), ("특급 목재", 100), ("포식의 마력석", 100), ("망령의 영혼석", 10));
            await monitor.CollectAsync(default);

            // 숏소드 -15%(재료 합계 3,330 대비 +2.1%라 유불리 유지), 흑철강괴 +6%
            now = now.AddHours(1);
            await store.SetChannelAsync(3, 30, now, productChangePercent: 50);
            source.Set(("혹한의 숏소드ZZ", 3400), ("혹한의 페리도트 링ZZ", 1000), ("흑철강괴", 106), ("특급 목재", 100), ("포식의 마력석", 100), ("망령의 영혼석", 10));
            await monitor.CollectAsync(default);
            var byGuild = sender.Sent.ToDictionary(x => x.Channel.GuildId, x => x.Embeds[0].Description);
            Assert(byGuild.Count == 2 && byGuild[1].Contains("혹한의 숏소드ZZ 4,000 → 3,400") && !byGuild[1].Contains("흑철강괴") &&
                   byGuild[2].Contains("흑철강괴 100 → 106") && !byGuild[2].Contains("숏소드") &&
                   (await store.LoadPriceStatesAsync(1))["혹한의 숏소드ZZ"].BaselinePrice == 3400 &&
                   (await store.LoadPriceStatesAsync(2))["혹한의 숏소드ZZ"].BaselinePrice == 4000 &&
                   (await store.LoadPriceStatesAsync(3))["혹한의 숏소드ZZ"].BaselinePrice == 4000,
                "길드마다 자기 등락률·과거시세로 판정하고, 새로 등록한 길드는 직전 수집 시세부터 비교");

            await store.RemoveChannelAsync(2);
            Assert((await store.LoadPriceStatesAsync(2)).Count == 0 && (await store.LoadPriceStatesAsync(1)).Count > 0, "해제하면 해당 길드의 과거시세만 삭제");

            // 등락률 열·길드별 과거시세 표가 없던 이전 DB: 공용 과거시세를 등록 길드마다 이어받고 등락률은 기본값
            var legacyPath = Path.Combine(directory, "legacy", "molly.sqlite");
            Directory.CreateDirectory(Path.GetDirectoryName(legacyPath)!);
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={legacyPath}"))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE haeyeon_monitor_channels (guild_id INTEGER PRIMARY KEY, channel_id INTEGER NOT NULL, registered_at_utc TEXT NOT NULL);
                    CREATE TABLE haeyeon_price_state (item_name TEXT PRIMARY KEY, is_product INTEGER NOT NULL, baseline_price INTEGER NOT NULL,
                        baseline_at_utc TEXT NOT NULL, current_price INTEGER NOT NULL, current_at_utc TEXT NOT NULL);
                    INSERT INTO haeyeon_monitor_channels VALUES (5, 50, '2026-09-24T03:00:00.0000000Z'), (6, 60, '2026-09-24T03:00:00.0000000Z');
                    INSERT INTO haeyeon_price_state VALUES ('혹한의 숏소드ZZ', 1, 4321, '2026-09-24T03:00:00.0000000Z', 4400, '2026-09-24T04:00:00.0000000Z');
                    CREATE TABLE haeyeon_price_history (collected_at_utc TEXT NOT NULL, item_name TEXT NOT NULL, kind_id INTEGER NOT NULL, is_product INTEGER NOT NULL,
                        min_price INTEGER NOT NULL, total_count INTEGER NOT NULL, is_sold_out INTEGER NOT NULL, priced_at_utc TEXT NOT NULL, PRIMARY KEY (collected_at_utc, item_name));
                    INSERT INTO haeyeon_price_history VALUES
                        ('2026-09-24T03:00:00.0000000Z', '혹한의 숏소드ZZ', 1, 1, 4321, 5, 0, '2026-09-24T03:00:00.0000000Z'),
                        ('2026-09-24T03:00:00.0000000Z', '흑철강괴', 2, 0, 100, 5, 0, '2026-09-24T03:00:00.0000000Z'),
                        ('2026-09-24T04:00:00.0000000Z', '혹한의 숏소드ZZ', 1, 1, 4400, 5, 0, '2026-09-24T04:00:00.0000000Z');
                    """;
                await command.ExecuteNonQueryAsync();
            }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var legacy = new HokhanMarketStore(legacyPath);
            await legacy.InitializeAsync();
            await legacy.InitializeAsync();
            Assert((await legacy.LoadPriceStatesAsync(5))["혹한의 숏소드ZZ"] is { BaselinePrice: 4321, CurrentPrice: 4400, IsProduct: true } &&
                   (await legacy.LoadPriceStatesAsync(6)).Count == 1 &&
                   (await legacy.GetChannelsAsync()).All(x => x.ProductChangePercent is null && x.Thresholds == HokhanThresholds.Default),
                "이전 DB의 공용 과거시세를 등록 길드마다 옮기고, 저장된 등락률이 없으면 기본값 사용(재시작해도 다시 옮기지 않음)");
            var legacyLatest = await legacy.LoadLatestPricesAsync();
            Assert(legacyLatest is { Prices.Count: 1 } && legacyLatest.Prices["혹한의 숏소드ZZ"].MinPrice == 4400 &&
                   legacyLatest.CollectedAtUtc == new DateTimeOffset(2026, 9, 24, 4, 0, 0, TimeSpan.Zero) && await legacy.CountLatestPricesAsync() == 1,
                "이전 DB의 시간별 이력에서 마지막 회차만 마지막 시세로 옮기고 이력 표는 지움(재시작해도 안전)");
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task MobiLifeSourceTestsAsync()
    {
        var requests = new List<Uri>();
        string Page(int offset, int count) => "{\"data\":[" + string.Join(",", Enumerable.Range(offset, count).Select(i =>
            $$"""{"kind_id":{{i}},"name":"특급 {{i}}","parent_category":"아이템","min_price":{{100 + i}},"total_count":5,"is_sold_out":false,"last_version":"2026-09-24T10:38:00Z"}""")) +
            $$$"""],"pagination":{"limit":100,"offset":{{{offset}}},"count":{{{count}}}}}""";
        var handler = new StubHandler(request =>
        {
            requests.Add(request.RequestUri!);
            var offset = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["offset"]!);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Page(offset, offset == 0 ? 100 : 7)) };
        });
        using var client = new MobiLifeApiClient(new MobiLifeOptions { ApiKey = "k" }, handler, log: _ => { });
        var source = new MobiLifeMarketPriceSource(client);
        var result = await source.SearchAsync("특급", null, default);
        Assert(result.IsSuccess && result.Prices!.Count == 107 && requests.Count == 2 &&
               requests[0].Query.Contains("search=%ED%8A%B9%EA%B8%89") && requests[1].Query.Contains("offset=100") &&
               result.Prices[0] == new MarketPrice(0, "특급 0", "아이템", 100, 5, false, new DateTimeOffset(2026, 9, 24, 10, 38, 0, TimeSpan.Zero)) &&
               source.Attribution == "모비라이프 제공",
            "모비라이프 시세를 페이지 단위로 모두 받아 도메인 모델로 변환");

        using var noKey = new MobiLifeApiClient(new MobiLifeOptions(), handler, log: _ => { });
        var disabled = await new MobiLifeMarketPriceSource(noKey).SearchAsync("특급", null, default);
        Assert(!disabled.IsSuccess && disabled.FailureMessage!.Contains("꺼져") && requests.Count == 2, "키가 없으면 요청 없이 실패 안내");
    }

    // RunAsync의 시작 시 수집 판단까지만 실행하고, 다음 정각 대기에 들어가면 중단합니다.
    private static async Task RunUntilScheduledAsync(IReadOnlyList<CraftingRecipe> recipes, IMarketPriceSource source,
        HokhanMarketStore store, IHokhanAlertSender sender, DateTimeOffset now)
    {
        using var cts = new CancellationTokenSource();
        var monitor = new HokhanMarketMonitor(_ => Task.FromResult(recipes), source, store, sender, () => now,
            msg => { if (msg.StartsWith("다음 수집", StringComparison.Ordinal)) cts.Cancel(); });
        await monitor.RunAsync(cts.Token);
    }

    private sealed class FakeSource : IMarketPriceSource
    {
        private Dictionary<string, long> m_Prices = new(StringComparer.Ordinal);
        public List<string> Keywords { get; } = [];
        public string? FailKeyword { get; set; }
        public string Attribution => "모비라이프 제공";

        public void Set(params (string Name, long Price)[] prices) => m_Prices = prices.ToDictionary(x => x.Name, x => x.Price, StringComparer.Ordinal);

        public Task<MarketPriceSearchResult> SearchAsync(string keyword, string? category, CancellationToken ct)
        {
            Keywords.Add(keyword);
            if (keyword == FailKeyword) return Task.FromResult(MarketPriceSearchResult.Fail("실패"));
            var matched = m_Prices.Where(x => x.Key.Contains(keyword, StringComparison.Ordinal))
                .Select(x => new MarketPrice(x.Key.GetHashCode(), x.Key, "아이템", x.Value, 100, false, s_Now)).ToArray();
            return Task.FromResult(new MarketPriceSearchResult(matched));
        }
    }

    private sealed class FakeSender : IHokhanAlertSender
    {
        public List<(HokhanMonitorChannel Channel, IReadOnlyList<Embed> Embeds)> Sent { get; } = [];
        public ulong FailChannel { get; set; }

        public Task SendAsync(HokhanMonitorChannel channel, IReadOnlyList<Embed> embeds, CancellationToken ct)
        {
            if (channel.ChannelId == FailChannel) throw new InvalidOperationException("권한 없음");
            Sent.Add((channel, embeds));
            return Task.CompletedTask;
        }
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(respond(request));
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
}
