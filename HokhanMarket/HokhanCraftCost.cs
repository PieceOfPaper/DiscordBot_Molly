using System.Globalization;
using Molly.Crafting;

namespace Molly.HokhanMarket;

/// <summary>
/// 대성공(추가 제작)을 감안한 제작비 계산. 조회(/혹한시세 총혹한재료)와 유불리 알림이 같은 기준을 씁니다.
/// 여러 번 제작했을 때의 평균이며, 제작 성공률 100%(권장 생활스킬 레벨 이상)를 가정합니다.
/// </summary>
public static class HokhanCraftCost
{
    /// <summary>완제품 하나당 평균 제작비 = 재료 합계 ÷ 평균 제작 개수.</summary>
    public static decimal UnitCost(long materialCost, decimal expectedQuantity) => materialCost / expectedQuantity;

    /// <summary>재료 합계 뒤에 붙이는 보정된 개당 제작비. 대성공이 없으면 빈 문자열입니다.</summary>
    public static string UnitCostText(long materialCost, decimal expectedQuantity, decimal greatSuccessRate) => greatSuccessRate > 0
        ? $" · 대성공 반영 개당 {HokhanMarketMessages.Price((long)Math.Round(UnitCost(materialCost, expectedQuantity), MidpointRounding.AwayFromZero))}"
        : "";

    /// <summary>제작비를 비교하는 메시지 맨 아래에 붙이는 설명들(대성공 보정, 시즌 3 마력석 고정가). 해당하는 것만 담습니다.</summary>
    public static IReadOnlyList<string> Notes(IEnumerable<decimal> greatSuccessRates, bool usesFixedPrice)
    {
        var notes = new List<string>();
        if (Note(greatSuccessRates) is { } note) notes.Add(note);
        if (usesFixedPrice) notes.Add(HokhanMarketRules.FixedPriceNote);
        return notes;
    }

    /// <summary>대성공 보정 설명(Discord 작은 글씨). 대성공이 있는 레시피가 없으면 null입니다.</summary>
    public static string? Note(IEnumerable<decimal> greatSuccessRates)
    {
        var rates = greatSuccessRates.Where(x => x > 0).Distinct().Order().ToArray();
        if (rates.Length == 0) return null;
        var text = rates.Length == 1 ? Percent(rates[0]) : $"{Percent(rates[0])}~{Percent(rates[^1])}";
        return $"-# 제작비는 대성공 확률 {text}를 감안해 보정한 평균값이에요(제작 성공률 100% 기준).";
    }

    private static string Percent(decimal rate) => (rate * 100).ToString("0.##", CultureInfo.InvariantCulture) + "%";
}
