namespace Molly.Market;

/// <summary>
/// 시세 응답의 아이템 이름을 공급 경로의 아이템 상세 페이지 링크(Discord 마스크 링크)로 만듭니다.
/// 주소 형식은 공급 경로(IMarketPriceSource.ItemUrl)가 정하고, 기능은 이 도우미로만 링크를 붙입니다.
/// kind_id를 모르거나(0) 주소를 만들 수 없으면 이름만 돌려줍니다.
/// </summary>
public static class MarketItemLink
{
    public static string Name(string name, long kindId, Func<long, string?>? itemUrl) =>
        kindId > 0 && itemUrl?.Invoke(kindId) is { Length: > 0 } url ? $"[{EscapeText(name)}]({url})" : name;

    public static string Name(MarketPrice price, Func<long, string?>? itemUrl) => Name(price.Name, price.KindId, itemUrl);

    // 이름에 대괄호가 있으면 링크 글자가 끝나 버리므로 이스케이프합니다.
    private static string EscapeText(string name) => name.Replace("\\", "\\\\").Replace("[", "\\[").Replace("]", "\\]");
}
