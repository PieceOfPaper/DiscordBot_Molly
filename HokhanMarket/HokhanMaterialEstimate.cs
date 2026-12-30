using Molly.Crafting;
using Molly.Market;

namespace Molly.HokhanMarket;

/// <summary>거래소 시세가 없는 재료의 개당 추정 범위. Low는 역산값의 최솟값, High는 중앙값이고 SampleCount는 계산에 쓴 완제품 수입니다.</summary>
public sealed record HokhanMaterialEstimate(long Low, long High, int SampleCount);

/// <summary>
/// 시세가 없는 재료 하나의 가격을 완제품 시세에서 역산하는 순수 로직입니다: (완제품 최저가 − 나머지 재료비) ÷ 필요 수량.
/// 완제품 가격에는 제작 마진이 섞여 실제보다 높게 나오는 편이라 조회 화면에 '추정치'로만 보여주고,
/// 재료 합계·알림 판정·저장에는 쓰지 않습니다(근거: docs/market-price-monitoring.md 3.2절).
/// </summary>
public static class HokhanMaterialEstimator
{
    public const string Label = "추정치";

    // 추정치가 하나라도 있는 재료 목록 맨 아래에 붙이는 설명(Discord 작은 글씨).
    public const string Note = "-# 추정치: 거래소 시세가 없는 재료를 완제품 시세에서 나머지 재료비를 빼서 계산한 값이에요. 실제 거래가보다 높을 수 있어요.";

    // 화면에 가격을 보여줄 수 있는 시세인지(매물이 적어도 가격은 있음).
    public static bool HasPrice(IReadOnlyDictionary<string, MarketPrice> prices, string name) =>
        prices.TryGetValue(name, out var price) && !price.IsSoldOut && price.MinPrice > 0;

    /// <summary>
    /// 시세가 없는 재료별 추정 범위. 그 재료 하나만 시세가 없고, 완제품과 나머지 재료가 모두 믿을 만한 시세(IsReliable)인 레시피만 씁니다.
    /// 쓸 수 있는 레시피가 없는 재료는 결과에 넣지 않습니다.
    /// </summary>
    public static IReadOnlyDictionary<string, HokhanMaterialEstimate> Estimate(IReadOnlyList<CraftingRecipe> recipes, IReadOnlyDictionary<string, MarketPrice> prices)
    {
        var samples = new Dictionary<string, List<decimal>>(StringComparer.Ordinal);
        foreach (var recipe in recipes)
        {
            if (!IsReliable(prices, recipe.Name) || SingleMissing(recipe, prices) is not { } missing) continue;
            var others = Others(recipe, missing).ToArray();
            if (!others.All(x => IsReliable(prices, x.Name))) continue;
            var unit = (decimal)(prices[recipe.Name].MinPrice - Cost(others, prices)) / missing.Quantity;
            if (unit < 1) continue;
            if (!samples.TryGetValue(missing.Name, out var list)) samples[missing.Name] = list = [];
            list.Add(unit);
        }
        return samples.ToDictionary(x => x.Key, x =>
        {
            x.Value.Sort();
            return new HokhanMaterialEstimate(Round(x.Value[0]), Round(Median(x.Value)), x.Value.Count);
        }, StringComparer.Ordinal);
    }

    /// <summary>
    /// 재료 하나만 시세가 없을 때 그 재료와 나머지 재료비를 돌려줍니다. 시세가 없는 재료가 둘 이상이거나 나머지 재료가 없으면 null입니다.
    /// </summary>
    public static (CraftingIngredient Missing, long OtherCost)? SplitMissing(CraftingRecipe recipe, IReadOnlyDictionary<string, MarketPrice> prices) =>
        SingleMissing(recipe, prices) is { } missing ? (missing, Cost(Others(recipe, missing), prices)) : null;

    private static CraftingIngredient? SingleMissing(CraftingRecipe recipe, IReadOnlyDictionary<string, MarketPrice> prices)
    {
        var priced = recipe.Ingredients.Where(x => !HokhanMarketRules.WorthlessMaterials.Contains(x.Name)).ToArray();
        var missing = priced.Where(x => !HasPrice(prices, x.Name)).ToArray();
        return missing.Length == 1 && missing[0].Quantity > 0 && priced.Length > 1 ? missing[0] : null;
    }

    private static IEnumerable<CraftingIngredient> Others(CraftingRecipe recipe, CraftingIngredient missing) =>
        recipe.Ingredients.Where(x => x.Name != missing.Name && !HokhanMarketRules.WorthlessMaterials.Contains(x.Name));

    private static long Cost(IEnumerable<CraftingIngredient> ingredients, IReadOnlyDictionary<string, MarketPrice> prices) =>
        ingredients.Sum(x => prices[x.Name].MinPrice * x.Quantity);

    private static bool IsReliable(IReadOnlyDictionary<string, MarketPrice> prices, string name) =>
        prices.TryGetValue(name, out var price) && HokhanMarketEvaluator.IsReliable(price);

    private static decimal Median(IReadOnlyList<decimal> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;

    private static long Round(decimal value) => (long)Math.Round(value, MidpointRounding.AwayFromZero);
}
