using Molly.Crafting;
using Molly.HokhanMarket;
using Molly.Market;

namespace Molly.HokhanCost;

/// <summary>한 그룹의 평균 단가. Average는 반올림하지 않은 산술평균이고 ItemCount는 평균에 쓴 품목 수입니다.</summary>
public sealed record HokhanUnitPrice(HokhanSlot Slot, decimal Average, int ItemCount);

/// <summary>
/// 평균 단가 계산 결과. Missing이 비어 있지 않으면 해당 그룹의 유효 시세가 없어 추정할 수 없습니다.
/// Unmapped는 혹한 완제품이지만 게임 데이터에서 부위를 알 수 없어 평균에서 뺀 품목입니다.
/// </summary>
public sealed record HokhanUnitPrices(
    IReadOnlyDictionary<HokhanSlot, HokhanUnitPrice> Prices,
    IReadOnlyList<HokhanSlot> Missing,
    IReadOnlyList<string> Unmapped,
    DateTimeOffset CollectedAtUtc)
{
    public bool IsComplete => Missing.Count == 0;
}

public static class HokhanCostPricing
{
    /// <summary>혹한 완제품의 슬롯을 게임 데이터 장비 부위로 정합니다. 혹한 완제품이 아니거나 부위를 알 수 없으면 null입니다.</summary>
    public static HokhanSlot? SlotOf(CraftingRecipe recipe) =>
        recipe.Name.StartsWith(HokhanMarketRules.ProductPrefix, StringComparison.Ordinal) ? HokhanCostRules.SlotOf(recipe.Slot) : null;

    /// <summary>
    /// 마지막 저장 시세로 그룹별 평균 단가를 구합니다. 같은 품목은 한 번만 세고, 거래 수량으로 가중하지 않으며,
    /// 시세가 없거나 IsReliable(매진·0원 이하·매물 부족)을 통과하지 못한 품목은 빼고 0으로 치지 않습니다.
    /// </summary>
    public static HokhanUnitPrices Average(IEnumerable<CraftingRecipe> recipes, HokhanLatestPrices latest)
    {
        var names = new Dictionary<HokhanSlot, HashSet<string>>();
        var unmapped = new List<string>();
        foreach (var recipe in recipes)
        {
            if (!recipe.Name.StartsWith(HokhanMarketRules.ProductPrefix, StringComparison.Ordinal)) continue;
            if (SlotOf(recipe) is not { } slot) { unmapped.Add(recipe.Name); continue; }
            if (!names.TryGetValue(slot, out var set)) names[slot] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(recipe.Name);
        }

        var prices = new Dictionary<HokhanSlot, HokhanUnitPrice>();
        var missing = new List<HokhanSlot>();
        foreach (var slot in Enum.GetValues<HokhanSlot>())
        {
            var valid = names.GetValueOrDefault(slot)?
                .Select(name => latest.Prices.GetValueOrDefault(name))
                .Where(price => price is not null && HokhanMarketEvaluator.IsReliable(price))
                .Select(price => (decimal)price!.MinPrice).ToArray() ?? [];
            if (valid.Length == 0) missing.Add(slot);
            else prices[slot] = new HokhanUnitPrice(slot, valid.Sum() / valid.Length, valid.Length);
        }
        return new HokhanUnitPrices(prices, missing, unmapped, latest.CollectedAtUtc);
    }

    /// <summary>가장 최근 정각보다 한 회차 이상 이전에 수집한 시세면 오래된 시세로 봅니다.</summary>
    public static bool IsStale(DateTimeOffset collectedAtUtc, DateTimeOffset nowUtc) =>
        MarketSchedule.HourOf(collectedAtUtc) < MarketSchedule.HourOf(nowUtc).AddHours(-1);
}
