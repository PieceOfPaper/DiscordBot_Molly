using Molly.Crafting;
using Molly.Market;

namespace Molly.HokhanMarket;

// Craft: 재료를 사서 제작하는 쪽이 저렴(완제품 구매가 > 대성공을 감안한 개당 제작비). Buy: 완제품을 바로 사는 쪽이 저렴.
public enum CraftAdvantage { Craft, Buy }

// 아이템별 과거시세(마지막 알림 기준)와 현재시세. 서버마다 기준 비율이 달라 서버별로 따로 저장합니다.
public sealed record ItemPriceState(string Name, bool IsProduct, long BaselinePrice, DateTimeOffset BaselineAtUtc, long CurrentPrice, DateTimeOffset CurrentAtUtc);

// 제작 아이템별 마지막 유불리 판정. MaterialCost는 보정하지 않은 재료 합계, ExpectedQuantity는 판정에 쓴 평균 제작 개수입니다.
public sealed record CraftState(string ProductName, CraftAdvantage Advantage, long ProductPrice, long MaterialCost, DateTimeOffset UpdatedAtUtc,
    decimal ExpectedQuantity = 1);

// KindId는 거래소 kind_id이며 아이템 링크에 씁니다(0이면 링크 없음).
public sealed record PriceChangeAlert(string Name, bool IsProduct, long BaselinePrice, long CurrentPrice, long KindId = 0)
{
    public decimal ChangeRate => (decimal)(CurrentPrice - BaselinePrice) / BaselinePrice;
}

public sealed record CraftSwitchAlert(string ProductName, CraftAdvantage Advantage, long ProductPrice, long MaterialCost, long KindId = 0,
    decimal ExpectedQuantity = 1, decimal GreatSuccessRate = 0, bool UsesFixedPrice = false)
{
    // 대성공을 감안한 개당 제작비.
    public decimal UnitCost => HokhanCraftCost.UnitCost(MaterialCost, ExpectedQuantity);

    // 완제품 구매가가 개당 제작비보다 몇 % 비싼지(음수면 저렴).
    public decimal PremiumRate => (ProductPrice - UnitCost) / UnitCost;
}

public sealed record HokhanEvaluation(
    IReadOnlyList<PriceChangeAlert> PriceAlerts,
    IReadOnlyList<CraftSwitchAlert> CraftAlerts,
    IReadOnlyDictionary<string, ItemPriceState> PriceStates,
    IReadOnlyDictionary<string, CraftState> CraftStates,
    IReadOnlyList<string> MissingNames,
    IReadOnlyList<string> UnreliableNames)
{
    // 3회 연속 확인되어 확정된 상승·하락 흐름(모든 서버 공용).
    public IReadOnlyList<MarketTrendFlowAlert> TrendAlerts { get; init; } = [];

    public bool HasAlerts => PriceAlerts.Count > 0 || CraftAlerts.Count > 0 || TrendAlerts.Count > 0;
}

public sealed record HokhanPriceEvaluation(
    IReadOnlyList<PriceChangeAlert> Alerts,
    IReadOnlyDictionary<string, ItemPriceState> States,
    IReadOnlyList<string> MissingNames,
    IReadOnlyList<string> UnreliableNames);

public sealed record HokhanCraftEvaluation(IReadOnlyList<CraftSwitchAlert> Alerts, IReadOnlyDictionary<string, CraftState> States);

/// <summary>
/// 시세 판정. Discord·DB와 분리된 순수 로직이며, 새 상태(과거시세·유불리)를 돌려주면 호출자가 알림 뒤 저장합니다.
/// </summary>
public static class HokhanMarketEvaluator
{
    // 추적 대상: 제작 아이템과, 무가치 재료를 뺀 제작 재료. 값은 제작 아이템 여부입니다.
    public static IReadOnlyDictionary<string, bool> TrackedNames(IEnumerable<CraftingRecipe> recipes)
    {
        var tracked = new Dictionary<string, bool>(StringComparer.Ordinal);
        var list = recipes.ToArray();
        foreach (var recipe in list) tracked[recipe.Name] = true;
        foreach (var ingredient in list.SelectMany(x => x.Ingredients))
            if (!HokhanMarketRules.WorthlessMaterials.Contains(ingredient.Name))
                tracked.TryAdd(ingredient.Name, false);
        return tracked;
    }

    // 판정에 쓸 수 있는 시세인지. 매진·매물 부족이면 최저가를 믿기 어렵습니다.
    public static bool IsReliable(MarketPrice price) =>
        !price.IsSoldOut && price.MinPrice > 0 && price.TotalCount >= HokhanMarketRules.MinListingCount;

    /// <summary>시세 변동과 유불리를 함께 판정합니다. 서버별 과거시세·기준 비율로 시세 변동만 따로 보려면 EvaluatePrices를 씁니다.</summary>
    public static HokhanEvaluation Evaluate(
        IReadOnlyList<CraftingRecipe> recipes,
        IReadOnlyDictionary<string, MarketPrice> prices,
        IReadOnlyDictionary<string, ItemPriceState> previousPrices,
        IReadOnlyDictionary<string, CraftState> previousCrafts,
        DateTimeOffset nowUtc,
        HokhanThresholds? thresholds = null)
    {
        var priceResult = EvaluatePrices(recipes, prices, previousPrices, thresholds ?? HokhanThresholds.Default, nowUtc);
        var craftResult = EvaluateCrafts(recipes, prices, previousCrafts, nowUtc);
        return new HokhanEvaluation(priceResult.Alerts, craftResult.Alerts, priceResult.States, craftResult.States, priceResult.MissingNames, priceResult.UnreliableNames);
    }

    /// <summary>
    /// 한 서버의 과거시세와 기준 비율로 시세 변동을 판정합니다. 과거시세가 없는 아이템은 lastPrices(직전 수집 시세)가 믿을 만하면
    /// 그 값을, 아니면 현재시세를 과거시세로 두고 알리지 않습니다.
    /// </summary>
    public static HokhanPriceEvaluation EvaluatePrices(
        IReadOnlyList<CraftingRecipe> recipes,
        IReadOnlyDictionary<string, MarketPrice> prices,
        IReadOnlyDictionary<string, ItemPriceState> previousPrices,
        HokhanThresholds thresholds,
        DateTimeOffset nowUtc,
        IReadOnlyDictionary<string, MarketPrice>? lastPrices = null)
    {
        var tracked = TrackedNames(recipes);
        var priceStates = new Dictionary<string, ItemPriceState>(previousPrices, StringComparer.Ordinal);
        var priceAlerts = new List<PriceChangeAlert>();
        var missing = new List<string>();
        var unreliable = new List<string>();

        foreach (var (name, isProduct) in tracked)
        {
            if (!prices.TryGetValue(name, out var price)) { missing.Add(name); continue; }
            if (!IsReliable(price)) { unreliable.Add(name); continue; }

            var current = price.MinPrice;
            if (!previousPrices.TryGetValue(name, out var previous) || previous.BaselinePrice <= 0)
            {
                // 처음 보는 아이템은 직전 수집 시세(없으면 현재시세)를 과거시세로 둡니다. 새로 등록한 서버도 등록 직전 시세부터 비교합니다.
                if (lastPrices is not null && lastPrices.TryGetValue(name, out var last) && IsReliable(last))
                    previous = new ItemPriceState(name, isProduct, last.MinPrice, last.PricedAtUtc, last.MinPrice, last.PricedAtUtc);
                else
                {
                    priceStates[name] = new ItemPriceState(name, isProduct, current, nowUtc, current, nowUtc);
                    continue;
                }
            }

            var alert = new PriceChangeAlert(name, isProduct, previous.BaselinePrice, current, price.KindId);
            if (Math.Abs(alert.ChangeRate) >= thresholds.For(isProduct))
            {
                priceAlerts.Add(alert);
                priceStates[name] = new ItemPriceState(name, isProduct, current, nowUtc, current, nowUtc);
            }
            else
            {
                priceStates[name] = previous with { IsProduct = isProduct, CurrentPrice = current, CurrentAtUtc = nowUtc };
            }
        }

        return new HokhanPriceEvaluation(priceAlerts, priceStates, missing, unreliable);
    }

    /// <summary>제작·구매 유불리 판정. 기준 비율과 무관해 모든 서버가 같은 상태를 씁니다.</summary>
    public static HokhanCraftEvaluation EvaluateCrafts(
        IReadOnlyList<CraftingRecipe> recipes,
        IReadOnlyDictionary<string, MarketPrice> prices,
        IReadOnlyDictionary<string, CraftState> previousCrafts,
        DateTimeOffset nowUtc)
    {
        var craftStates = new Dictionary<string, CraftState>(previousCrafts, StringComparer.Ordinal);
        var craftAlerts = new List<CraftSwitchAlert>();

        foreach (var recipe in recipes)
        {
            if (!TryGetReliablePrice(prices, recipe.Name, out var productPrice)) continue;
            long materialCost = 0;
            var complete = true;
            var usesFixedPrice = false;
            foreach (var ingredient in recipe.Ingredients)
            {
                if (HokhanMarketRules.WorthlessMaterials.Contains(ingredient.Name)) continue;
                if (!TryGetReliablePrice(prices, ingredient.Name, out var ingredientPrice))
                {
                    if (HokhanMarketRules.FixedPrice(prices, ingredient.Name) is not { } fixedPrice) { complete = false; break; }
                    ingredientPrice = fixedPrice;
                    usesFixedPrice = true;
                }
                materialCost += ingredientPrice * ingredient.Quantity;
            }
            // 재료 시세가 하나라도 없으면 이번 회차는 유불리를 판단하지 않고 이전 상태를 유지합니다.
            if (!complete || materialCost <= 0) continue;

            var unitCost = HokhanCraftCost.UnitCost(materialCost, recipe.ExpectedQuantity);
            var decided = Decide(productPrice, unitCost);
            // 평균 제작 개수(대성공 확률)가 달라졌으면 시세가 아니라 계산 기준이 바뀐 것이므로, 처음 보는 아이템처럼 알리지 않고 상태만 새로 둡니다.
            if (!previousCrafts.TryGetValue(recipe.Name, out var previousCraft) || previousCraft.ExpectedQuantity != recipe.ExpectedQuantity)
            {
                var initial = decided ?? (productPrice >= unitCost ? CraftAdvantage.Craft : CraftAdvantage.Buy);
                craftStates[recipe.Name] = new CraftState(recipe.Name, initial, productPrice, materialCost, nowUtc, recipe.ExpectedQuantity);
                continue;
            }
            if (decided is { } advantage && advantage != previousCraft.Advantage)
            {
                craftAlerts.Add(new CraftSwitchAlert(recipe.Name, advantage, productPrice, materialCost, prices[recipe.Name].KindId,
                    recipe.ExpectedQuantity, recipe.GreatSuccessRate, usesFixedPrice));
                craftStates[recipe.Name] = new CraftState(recipe.Name, advantage, productPrice, materialCost, nowUtc, recipe.ExpectedQuantity);
            }
            else
            {
                craftStates[recipe.Name] = previousCraft with { ProductPrice = productPrice, MaterialCost = materialCost, UpdatedAtUtc = nowUtc };
            }
        }

        return new HokhanCraftEvaluation(craftAlerts, craftStates);
    }

    // 여유 폭 안이면 null(판정 보류, 이전 상태 유지).
    public static CraftAdvantage? Decide(long productPrice, decimal unitCost)
    {
        var ratio = productPrice / unitCost;
        if (ratio >= 1 + HokhanMarketRules.CraftSwitchMargin) return CraftAdvantage.Craft;
        if (ratio <= 1 - HokhanMarketRules.CraftSwitchMargin) return CraftAdvantage.Buy;
        return null;
    }

    private static bool TryGetReliablePrice(IReadOnlyDictionary<string, MarketPrice> prices, string name, out long price)
    {
        price = 0;
        if (!prices.TryGetValue(name, out var found) || !IsReliable(found)) return false;
        price = found.MinPrice;
        return true;
    }
}
