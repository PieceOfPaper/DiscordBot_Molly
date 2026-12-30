using Molly.Crafting;
using Molly.Market;

namespace Molly.HokhanMarket;

/// <summary>/혹한시세알림의 조절 가능한 기준값. 값을 바꾸면 다음 정각 갱신부터 적용됩니다.</summary>
public static class HokhanMarketRules
{
    // 제작 레시피(게임 데이터)에서 이 이름으로 시작하는 아이템만 추적합니다.
    public const string ProductPrefix = "혹한의";

    // 모비라이프 시세 검색어. 추적 대상 이름은 제작 레시피에서 뽑고, 검색 결과에서 이름이 정확히 같은 항목만 씁니다.
    public static readonly IReadOnlyList<string> SearchKeywords = ["혹한의", "마력석", "영혼석", "특급", "흑철강괴"];

    // 시세를 조회하지 않고 0으로 계산하는 무가치한 재료.
    public static readonly IReadOnlySet<string> WorthlessMaterials = new HashSet<string>(StringComparer.Ordinal) { "세공된 가넷ZZ" };

    // TODO(다음 시즌): 혹한이 다음 시즌 장비로 바뀌면 아래 고정가(SeasonFixedPrices·FixedPrice·FixedPriceNote)와 쓰는 곳을 제거합니다.
    // 시즌 3 마력석은 올라오자마자 예약 구매로 팔려 거래소 시세가 거의 잡히지 않습니다. 시세를 확인할 수 없을 때만 이 값(데카)으로 계산합니다.
    public static readonly IReadOnlyDictionary<string, long> SeasonFixedPrices = new Dictionary<string, long>(StringComparer.Ordinal)
    {
        ["복종의 마력석"] = 300,
        ["망집의 마력석"] = 300,
        ["탐닉의 마력석"] = 300,
    };

    // 고정가로 계산한 메시지 맨 아래에 붙이는 설명(Discord 작은 글씨).
    public const string FixedPriceNote = "-# 거래소 시세를 확인할 수 없는 시즌 3 마력석은 개당 300데카로 계산했어요.";

    /// <summary>시세가 없거나 매진인 시즌 3 마력석의 고정가. 다른 재료이거나 거래소 가격이 있으면 null입니다.</summary>
    public static long? FixedPrice(IReadOnlyDictionary<string, MarketPrice> prices, string name) =>
        SeasonFixedPrices.TryGetValue(name, out var value) && !(prices.TryGetValue(name, out var price) && !price.IsSoldOut && price.MinPrice > 0)
            ? value : null;

    // 과거시세 대비 이 비율 이상 변동하면 알립니다(0.10 = 10%). 서버가 /혹한시세알림에서 등락률을 정하지 않으면 이 기본값을 씁니다.
    public const decimal ProductChangeThreshold = 0.10m;
    public const decimal MaterialChangeThreshold = 0.20m;

    // /혹한시세알림 등락률 옵션 범위(%).
    public const int MinChangePercent = 1;
    public const int MaxChangePercent = 100;

    // 제작비와 완제품 구매가가 거의 같을 때 알림이 반복되지 않도록, 이 비율 이상 벌어져야 유불리가 바뀐 것으로 봅니다(0.03 = 3%, 0이면 여유 없음).
    public const decimal CraftSwitchMargin = 0.03m;

    // 매물이 이 수보다 적으면 최저가를 믿기 어려워 해당 회차의 판정에서 뺍니다(마지막 시세로는 저장합니다).
    public const long MinListingCount = 3;

    public static IReadOnlyList<CraftingRecipe> SelectRecipes(CraftingTable table) =>
        table.Items.Where(x => x.Name.StartsWith(ProductPrefix, StringComparison.Ordinal)).ToArray();

    public static decimal ChangeThreshold(bool isProduct) => HokhanThresholds.Default.For(isProduct);
}

/// <summary>서버별 시세 변동 알림 기준 비율(0.10 = 10%).</summary>
public sealed record HokhanThresholds(decimal Product, decimal Material)
{
    public static readonly HokhanThresholds Default = new(HokhanMarketRules.ProductChangeThreshold, HokhanMarketRules.MaterialChangeThreshold);

    public decimal For(bool isProduct) => isProduct ? Product : Material;
}
