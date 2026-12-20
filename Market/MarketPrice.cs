namespace Molly.Market;

// 거래소 시세 도메인 모델. 기능은 이 인터페이스만 사용하고, 실제 공급 경로(현재 모비라이프 OpenAPI)는 구현체에서 교체합니다.
// 변화량은 공급 경로가 계산해 준 값이며 없을 수 있습니다. 모두 퍼센트입니다(5.2 = +5.2%).
public sealed record MarketPrice(long KindId, string Name, string Category, long MinPrice, long TotalCount, bool IsSoldOut, DateTimeOffset PricedAtUtc,
    decimal? PriceChange1hPercent = null, decimal? PriceChange24hPercent = null, decimal? PriceChange7dPercent = null, decimal? CountChange24hPercent = null);

// Prices가 null이면 실패이며, FailureMessage는 사용자에게 보여줄 수 있는 한국어 안내입니다.
public sealed record MarketPriceSearchResult(IReadOnlyList<MarketPrice>? Prices, string? FailureMessage = null)
{
    public bool IsSuccess => Prices is not null;
    // 페이지 수 제한에 걸려 결과가 잘렸을 수 있음. 목록에서 빠진 아이템을 '사라짐'으로 판단하면 안 됩니다.
    public bool IsTruncated { get; init; }
    // 실패 분류(Molly.Status.StatusErrorKinds). /몰리상태에 원인을 짧게 보여줄 때 씁니다.
    public string? FailureKind { get; init; }
    public static MarketPriceSearchResult Fail(string message, string? kind = null) => new(null, message) { FailureKind = kind };
}

public interface IMarketPriceSource
{
    // 공급 경로의 출처 표기 문구(예: "모비라이프 제공"). 시세를 보여주는 응답에 반드시 붙입니다.
    string Attribution { get; }

    // 아이템 상세 페이지 주소(예: 모비라이프 거래소 페이지). 시세 응답의 KindId로 만들며, 제공하지 않으면 null입니다.
    string? ItemUrl(long kindId) => null;

    // 이름에 검색어가 포함된 아이템의 최신 시세 전체를 돌려줍니다. category가 있으면 그 대분류(예: "아이템")만 조회합니다.
    Task<MarketPriceSearchResult> SearchAsync(string keyword, string? category, CancellationToken ct);
}
