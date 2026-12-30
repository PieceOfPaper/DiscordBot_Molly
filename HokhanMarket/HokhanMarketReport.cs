using Molly.Crafting;
using Molly.Market;

namespace Molly.HokhanMarket;

public enum HokhanPriceView
{
    // 혹한 제작 아이템 시세(무기, 재질별 방어구, 장신구)
    Weapons,
    HeavyArmors,
    LightArmors,
    ClothArmors,
    Accessories,
    // 혹한 재료 시세(중복 없이, 마력석·영혼석·기타 분류)
    Materials,
    // 혹한 아이템별 완제품 시세와 재료 합계 비교
    ProductTotals,
}

/// <summary>/혹한시세와 /혹한시세알림 테스트에서 마지막 저장 시세를 보여주는 순수 로직입니다.</summary>
public static class HokhanMarketReport
{
    public static string Title(HokhanPriceView view) => view switch
    {
        HokhanPriceView.Weapons => "💹 혹한 무기 시세",
        HokhanPriceView.HeavyArmors => "💹 혹한 중갑 시세",
        HokhanPriceView.LightArmors => "💹 혹한 경갑 시세",
        HokhanPriceView.ClothArmors => "💹 혹한 천옷 시세",
        HokhanPriceView.Accessories => "💹 혹한 장신구 시세",
        HokhanPriceView.Materials => "💹 혹한 재료 시세",
        _ => "💹 혹한 아이템 · 재료 합계 비교",
    };

    // 아이템 시세 종류가 보여줄 제작 분류와 방어구 재질(무기·장신구는 빈 문자열). 아이템 시세 종류가 아니면 null입니다.
    public static (string Category, string ArmorType)? ProductFilter(HokhanPriceView view) => view switch
    {
        HokhanPriceView.Weapons => (UnpackCraftingDataset.WeaponCategory, ""),
        HokhanPriceView.HeavyArmors => (UnpackCraftingDataset.ArmorCategory, "중갑"),
        HokhanPriceView.LightArmors => (UnpackCraftingDataset.ArmorCategory, "경갑"),
        HokhanPriceView.ClothArmors => (UnpackCraftingDataset.ArmorCategory, "천옷"),
        HokhanPriceView.Accessories => (UnpackCraftingDataset.AccessoryCategory, ""),
        _ => null,
    };

    // 아이템을 찾지 못했을 때 안내에 쓰는 이름(예: 중갑 방어구).
    public static string ProductLabel(HokhanPriceView view) =>
        ProductFilter(view) is { } filter ? (filter.ArmorType.Length > 0 ? $"{filter.ArmorType} {filter.Category}" : filter.Category) : "";

    // 아이템·재료 목록에 변화 이모지가 하나라도 붙으면 목록 아래에 범례를 붙입니다.
    // itemUrl이 있으면 시세가 저장된 아이템·재료 이름을 상세 페이지 링크로 만듭니다(IMarketPriceSource.ItemUrl).
    public static IReadOnlyList<string> BuildLines(HokhanPriceView view, IReadOnlyList<CraftingRecipe> recipes, IReadOnlyDictionary<string, MarketPrice> prices,
        Func<long, string?>? itemUrl = null) => view switch
    {
        HokhanPriceView.Materials => MaterialReport(recipes, prices, itemUrl),
        HokhanPriceView.ProductTotals => TotalReport(recipes, prices, itemUrl),
        _ => MarketTrendEvaluator.AppendLegend(
            ProductsOf(view, recipes).Select(x => $"{Link(x.Name, prices, itemUrl)} · {PriceText(prices, x.Name)}").ToArray(),
            Shown(ProductsOf(view, recipes).Select(x => x.Name), prices)),
    };

    // 저장된 시세가 없는 이름(무가치 재료 등)은 kind_id를 몰라 링크 없이 둡니다.
    private static string Link(string name, IReadOnlyDictionary<string, MarketPrice> prices, Func<long, string?>? itemUrl) =>
        prices.TryGetValue(name, out var price) ? MarketItemLink.Name(name, price.KindId, itemUrl) : name;

    private static IEnumerable<MarketPrice> Shown(IEnumerable<string> names, IReadOnlyDictionary<string, MarketPrice> prices) =>
        names.Where(x => !HokhanMarketRules.WorthlessMaterials.Contains(x)).Select(x => prices.GetValueOrDefault(x)).OfType<MarketPrice>();

    // 분류 머리글을 뺀 실제 아이템·재료 개수
    public static int ItemCount(HokhanPriceView view, IReadOnlyList<CraftingRecipe> recipes) => view switch
    {
        HokhanPriceView.Materials => MaterialNames(recipes).Count,
        HokhanPriceView.ProductTotals => recipes.Count,
        _ => ProductsOf(view, recipes).Count(),
    };

    private static IEnumerable<CraftingRecipe> ProductsOf(HokhanPriceView view, IReadOnlyList<CraftingRecipe> recipes) =>
        ProductFilter(view) is { } filter
            ? recipes.Where(x => x.Category == filter.Category && (filter.ArmorType.Length == 0 || x.ArmorType == filter.ArmorType))
            : [];

    // 재료 분류: 이름에 "마력석"이 들어가면 마력석, "영혼석"이 들어가면 영혼석, 나머지는 기타
    public static string MaterialCategory(string name) =>
        name.Contains("마력석", StringComparison.Ordinal) ? "마력석" :
        name.Contains("영혼석", StringComparison.Ordinal) ? "영혼석" : "기타";

    private static readonly string[] s_MaterialCategories = ["마력석", "영혼석", "기타"];

    private static IReadOnlyList<string> MaterialNames(IReadOnlyList<CraftingRecipe> recipes) =>
        recipes.SelectMany(x => x.Ingredients).Select(x => x.Name).Distinct(StringComparer.Ordinal).ToArray();

    private static IReadOnlyList<string> MaterialReport(IReadOnlyList<CraftingRecipe> recipes, IReadOnlyDictionary<string, MarketPrice> prices, Func<long, string?>? itemUrl)
    {
        var estimates = HokhanMaterialEstimator.Estimate(recipes, prices);
        var lines = MarketTrendEvaluator.AppendLegend(MaterialLines(recipes, prices, estimates, itemUrl), Shown(MaterialNames(recipes), prices));
        return estimates.Count > 0 ? [.. lines, "", HokhanMaterialEstimator.Note] : lines;
    }

    // 시세가 없는 재료 뒤에 붙이는 추정 범위. 실제 시세와 헷갈리지 않게 굵게 쓰지 않고 '추정치'를 적습니다.
    private static string EstimateText(IReadOnlyDictionary<string, HokhanMaterialEstimate> estimates, string name)
    {
        if (!estimates.TryGetValue(name, out var estimate)) return "";
        var range = estimate.Low == estimate.High
            ? HokhanMarketMessages.Price(estimate.Low)
            : $"{HokhanMarketMessages.Price(estimate.Low)}~{HokhanMarketMessages.Price(estimate.High)}";
        return $" · {HokhanMaterialEstimator.Label} 약 {range}";
    }

    // 분류별 머리글 아래에 시트 순서대로 재료를 나열하고, 재료가 없는 분류는 생략합니다.
    private static IReadOnlyList<string> MaterialLines(IReadOnlyList<CraftingRecipe> recipes, IReadOnlyDictionary<string, MarketPrice> prices,
        IReadOnlyDictionary<string, HokhanMaterialEstimate> estimates, Func<long, string?>? itemUrl)
    {
        var lines = new List<string>();
        var names = MaterialNames(recipes);
        foreach (var category in s_MaterialCategories)
        {
            var group = names.Where(x => MaterialCategory(x) == category).ToArray();
            if (group.Length == 0) continue;
            if (lines.Count > 0) lines.Add("");
            lines.Add($"**[{category}]**");
            lines.AddRange(group.Select(name => HokhanMarketRules.WorthlessMaterials.Contains(name)
                ? $"{name} · 0 (무가치 재료, 조회하지 않음)"
                : $"{Link(name, prices, itemUrl)} · {PriceText(prices, name)}{EstimateText(estimates, name)}"));
        }
        return lines;
    }

    // 재료 합계 = Σ(재료 최저가 × 수량). 무가치 재료는 0, 시세가 없거나 매진인 재료가 있으면 계산하지 않습니다.
    public static long? MaterialCost(CraftingRecipe recipe, IReadOnlyDictionary<string, MarketPrice> prices, out IReadOnlyList<string> unavailable)
    {
        var missing = new List<string>();
        long total = 0;
        foreach (var ingredient in recipe.Ingredients)
        {
            if (HokhanMarketRules.WorthlessMaterials.Contains(ingredient.Name)) continue;
            if (!prices.TryGetValue(ingredient.Name, out var price) || price.IsSoldOut || price.MinPrice <= 0) { missing.Add(ingredient.Name); continue; }
            total += price.MinPrice * ingredient.Quantity;
        }
        unavailable = missing;
        return missing.Count == 0 ? total : null;
    }

    private static IReadOnlyList<string> TotalReport(IReadOnlyList<CraftingRecipe> recipes, IReadOnlyDictionary<string, MarketPrice> prices, Func<long, string?>? itemUrl)
    {
        var lines = recipes.Select(x => TotalLine(x, prices, itemUrl)).ToArray();
        return HokhanCraftCost.Note(recipes.Select(x => x.GreatSuccessRate)) is { } note ? [.. lines, "", note] : lines;
    }

    private static string TotalLine(CraftingRecipe recipe, IReadOnlyDictionary<string, MarketPrice> prices, Func<long, string?>? itemUrl)
    {
        var name = Link(recipe.Name, prices, itemUrl);
        var cost = MaterialCost(recipe, prices, out var unavailable);
        var hasProduct = prices.TryGetValue(recipe.Name, out var product) && !product.IsSoldOut && product.MinPrice > 0;
        var productText = hasProduct ? HokhanMarketMessages.Price(product!.MinPrice) : PriceText(prices, recipe.Name);
        if (cost is null && hasProduct && HokhanMaterialEstimator.SplitMissing(recipe, prices) is { } split)
            return BreakEvenLine(name, product!, split.Missing, split.OtherCost, recipe.ExpectedQuantity);
        if (cost is null)
            return $"❔ **{name}** 완제품 {productText} / 재료 합계 계산 불가({string.Join(", ", unavailable)} 시세 없음)";
        var unitCostText = HokhanCraftCost.UnitCostText(cost.Value, recipe.ExpectedQuantity, recipe.GreatSuccessRate);
        if (!hasProduct)
            return $"❔ **{name}** 완제품 {productText} / 재료 합계 {HokhanMarketMessages.Price(cost.Value)}{unitCostText}";

        var unitCost = HokhanCraftCost.UnitCost(cost.Value, recipe.ExpectedQuantity);
        var rate = (product!.MinPrice - unitCost) / unitCost;
        var comparison = rate switch
        {
            > 0 => $"완제품이 {Math.Abs(rate) * 100:0.0}% 높음 → 재료 구매 후 제작이 저렴",
            < 0 => $"완제품이 {Math.Abs(rate) * 100:0.0}% 낮음 → 완제품 구매가 저렴",
            _ => "같음",
        };
        var icon = rate > 0 ? "⚒️" : rate < 0 ? "🛒" : "⚖️";
        var fewListings = FewListings(product);
        return $"{icon} **{name}** 완제품 {HokhanMarketMessages.Price(product.MinPrice)}{fewListings} / 재료 합계 {HokhanMarketMessages.Price(cost.Value)}{unitCostText} · {comparison}";
    }

    private static string FewListings(MarketPrice product) =>
        product.TotalCount < HokhanMarketRules.MinListingCount ? $" (매물 {product.TotalCount}개)" : "";

    // 재료 하나만 시세가 없으면 합계 대신, 그 재료를 얼마 이하로 구해야 제작이 저렴한지 보여줍니다.
    // 추정치로 합계를 만들면 완제품 시세를 다시 완제품과 비교하게 되어 유불리를 알 수 없기 때문입니다.
    private static string BreakEvenLine(string name, MarketPrice product, CraftingIngredient missing, long otherCost, decimal expectedQuantity)
    {
        var head = $"**{name}** 완제품 {HokhanMarketMessages.Price(product.MinPrice)}{FewListings(product)} / {missing.Name}(시세 없음) 외 재료 {HokhanMarketMessages.Price(otherCost)}";
        // 한 번 제작하면 평균 expectedQuantity개가 나오므로 그만큼의 완제품 값과 재료비를 비교합니다.
        var limit = (long)decimal.Floor((product.MinPrice * expectedQuantity - otherCost) / missing.Quantity);
        return limit < 1
            ? $"🛒 {head} → 완제품 구매가 저렴"
            : $"🧮 {head} · {missing.Name} {missing.Quantity}개를 개당 {HokhanMarketMessages.Price(limit)} 이하로 구하면 제작이 저렴({HokhanMaterialEstimator.Label})";
    }

    // 가격·매물 수 뒤에 변화 이모지(예: "📉⏬")를 붙입니다. 판정하기 어려우면 붙이지 않습니다.
    private static string PriceText(IReadOnlyDictionary<string, MarketPrice> prices, string name)
    {
        if (!prices.TryGetValue(name, out var price)) return "시세 없음";
        if (price.IsSoldOut || price.MinPrice <= 0) return "매진";
        var few = price.TotalCount < HokhanMarketRules.MinListingCount ? ", 적음" : "";
        return $"**{HokhanMarketMessages.Price(price.MinPrice)}** (매물 {HokhanMarketMessages.Price(price.TotalCount)}개{few}){MarketTrendEvaluator.Suffix(price)}";
    }

    /// <summary>
    /// 알림 테스트용 가상 판정. 두 알림 중 하나를 무작위로 고르고(데이터가 없으면 다른 쪽), 저장된 시세에서 아이템을 1~3개 뽑습니다.
    /// 시세 변동은 현재시세는 실제 값, 과거시세는 기준(thresholds, 없으면 기본값)을 넘도록 만든 가상 값이며, 유불리는 실제 시세로 계산한 현재 상태입니다.
    /// </summary>
    public static HokhanEvaluation? BuildTestEvaluation(IReadOnlyList<CraftingRecipe> recipes, IReadOnlyDictionary<string, MarketPrice> prices, Random random,
        HokhanThresholds? thresholds = null)
    {
        thresholds ??= HokhanThresholds.Default;
        var tracked = HokhanMarketEvaluator.TrackedNames(recipes);
        var priceCandidates = tracked
            .Where(x => prices.TryGetValue(x.Key, out var price) && !price.IsSoldOut && price.MinPrice > 0)
            .Select(x => (Name: x.Key, IsProduct: x.Value, Current: prices[x.Key].MinPrice, KindId: prices[x.Key].KindId)).ToArray();
        var craftCandidates = recipes
            .Select(x => (Recipe: x, Cost: MaterialCost(x, prices, out _)))
            .Where(x => x.Cost > 0 && prices.TryGetValue(x.Recipe.Name, out var product) && !product.IsSoldOut && product.MinPrice > 0)
            .Select(x => new CraftSwitchAlert(x.Recipe.Name,
                prices[x.Recipe.Name].MinPrice >= HokhanCraftCost.UnitCost(x.Cost!.Value, x.Recipe.ExpectedQuantity) ? CraftAdvantage.Craft : CraftAdvantage.Buy,
                prices[x.Recipe.Name].MinPrice, x.Cost.Value, prices[x.Recipe.Name].KindId,
                x.Recipe.ExpectedQuantity, x.Recipe.GreatSuccessRate)).ToArray();
        if (priceCandidates.Length == 0 && craftCandidates.Length == 0) return null;

        var usePriceAlert = craftCandidates.Length == 0 || priceCandidates.Length > 0 && random.Next(2) == 0;
        var priceAlerts = new List<PriceChangeAlert>();
        var craftAlerts = new List<CraftSwitchAlert>();
        if (usePriceAlert)
        {
            foreach (var (name, isProduct, current, kindId) in Pick(priceCandidates, random))
            {
                // 기준값보다 0~10%p 더 큰 가상 변동률로 과거시세를 역산합니다.
                priceAlerts.Add(new PriceChangeAlert(name, isProduct, TestBaseline.Create(current, thresholds.For(isProduct), random), current, kindId));
            }
        }
        else
        {
            craftAlerts.AddRange(Pick(craftCandidates, random));
        }
        return new HokhanEvaluation(priceAlerts, craftAlerts,
            new Dictionary<string, ItemPriceState>(), new Dictionary<string, CraftState>(), [], [])
            { TrendAlerts = MarketTrendAlertEvaluator.BuildTestAlerts(prices.Values, random) };
    }

    private static IEnumerable<T> Pick<T>(IReadOnlyList<T> items, Random random) =>
        items.OrderBy(_ => random.Next()).Take(random.Next(1, Math.Min(3, items.Count) + 1));
}
