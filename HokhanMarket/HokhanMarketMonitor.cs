using System.Globalization;
using System.Text;
using Discord;
using Molly.Crafting;
using Molly.Market;
using Molly.Status;

namespace Molly.HokhanMarket;

public interface IHokhanAlertSender
{
    // 실패는 예외로 알립니다. 한 채널의 실패가 다른 채널 전송을 막지 않도록 호출자가 채널별로 처리합니다.
    Task SendAsync(HokhanMonitorChannel channel, IReadOnlyList<Embed> embeds, CancellationToken ct);
}

// ErrorKind는 실패 분류(StatusErrorKinds)로 /몰리상태에 남깁니다.
public sealed record HokhanRunResult(bool Success, string Message, string? ErrorKind = null);

/// <summary>
/// 혹한 제작 아이템·재료 시세를 매 정각 수집해 저장하고, 변동·유불리 전환 시 등록된 채널에 알립니다.
/// 시세 변동은 길드별 등락률·과거시세로 판정하며, 알림을 보낸 뒤 과거시세·유불리 상태를 갱신합니다.
/// </summary>
public sealed class HokhanMarketMonitor
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<CraftingRecipe>>> m_Recipes;
    private readonly IMarketPriceSource m_Source;
    private readonly IHokhanAlertSender m_Sender;
    private readonly Func<DateTimeOffset> m_UtcNow;
    private readonly Action<string> m_Log;
    private readonly MollyStatusTracker? m_Status;
    private readonly SemaphoreSlim m_RunGate = new(1, 1);

    public HokhanMarketMonitor(
        Func<CancellationToken, Task<IReadOnlyList<CraftingRecipe>>> recipes,
        IMarketPriceSource source,
        HokhanMarketStore store,
        IHokhanAlertSender sender,
        Func<DateTimeOffset>? utcNow = null,
        Action<string>? log = null,
        MollyStatusTracker? status = null)
    {
        m_Recipes = recipes;
        m_Status = status;
        m_Source = source;
        Store = store;
        m_Sender = sender;
        m_UtcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        m_Log = log ?? (msg => Console.WriteLine($"[혹한시세] {msg}"));
    }

    public HokhanMarketStore Store { get; }
    public string Attribution => m_Source.Attribution;
    // 아이템 상세 페이지 주소(없으면 null). 조회·테스트 메시지의 아이템 링크에 씁니다.
    public string? ItemUrl(long kindId) => m_Source.ItemUrl(kindId);

    public static DateTimeOffset NextHourUtc(DateTimeOffset nowUtc) => MarketSchedule.NextHourUtc(nowUtc);

    public static bool NeedsCatchUp(DateTimeOffset? lastCollectedUtc, DateTimeOffset nowUtc) => MarketSchedule.NeedsCatchUp(lastCollectedUtc, nowUtc);

    /// <summary>
    /// 시작 시 DB에 시세가 없거나 직전 정각 수집을 놓쳤으면 즉시 수집하고, 이후 매 정각(KST·UTC 모두 정시)에 수집합니다.
    /// 회차가 실패하면 10분 간격으로 최대 3번 다시 시도합니다(MarketSchedule).
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var last = await Store.GetLatestCollectedAtAsync(ct).ConfigureAwait(false);
            if (NeedsCatchUp(last, m_UtcNow()))
            {
                m_Log(last is null
                    ? "저장된 시세가 없어 즉시 수집합니다."
                    : $"마지막 수집({TimeZoneInfo.ConvertTime(last.Value, MobiTime.timezone):yyyy-MM-dd HH:mm} KST) 이후 정각 수집을 놓쳐 즉시 수집합니다.");
                await CollectWithRetryAsync(ct).ConfigureAwait(false);
            }
            while (!ct.IsCancellationRequested)
            {
                var next = NextHourUtc(m_UtcNow());
                m_Log($"다음 수집: {TimeZoneInfo.ConvertTime(next, MobiTime.timezone):yyyy-MM-dd HH:mm} (KST)");
                // Task.Delay가 시계보다 조금 일찍 깨어날 수 있어 정각이 지날 때까지 다시 기다립니다.
                for (var remaining = next - m_UtcNow(); remaining > TimeSpan.Zero; remaining = next - m_UtcNow())
                    await Task.Delay(remaining, ct).ConfigureAwait(false);
                await CollectWithRetryAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private Task<bool> CollectWithRetryAsync(CancellationToken ct) =>
        MarketSchedule.CollectWithRetryAsync(async token => (await CollectAsync(token).ConfigureAwait(false)).Success,
            m_UtcNow, Task.Delay, m_Log, ct);

    public async Task<HokhanRunResult> CollectAsync(CancellationToken ct)
    {
        await m_RunGate.WaitAsync(ct).ConfigureAwait(false);
        var run = m_Status?.Begin(StatusJobs.Market(StatusJobs.HokhanMonitorId));
        try
        {
            var result = await CollectLockedAsync(ct).ConfigureAwait(false);
            m_Log(result.Message);
            if (run is not null) await m_Status!.CompleteAsync(run, result.Success, result.ErrorKind).ConfigureAwait(false);
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (run is not null) m_Status!.Abandon(run);
            throw;
        }
        catch (Exception ex)
        {
            m_Log($"수집 실패: {ex}");
            var result = new HokhanRunResult(false, $"수집 실패: {ex.Message}", StatusErrorKinds.ClassifyCollection(ex));
            if (run is not null) await m_Status!.CompleteAsync(run, false, result.ErrorKind).ConfigureAwait(false);
            return result;
        }
        finally { m_RunGate.Release(); }
    }

    private async Task<HokhanRunResult> CollectLockedAsync(CancellationToken ct)
    {
        var collectedAt = m_UtcNow();
        var recipes = await m_Recipes(ct).ConfigureAwait(false);
        if (recipes.Count == 0) return new HokhanRunResult(false, "게임 데이터의 혹한 제작 레시피가 없어 수집하지 않았습니다.", StatusErrorKinds.SourceData);
        var tracked = HokhanMarketEvaluator.TrackedNames(recipes);

        // 검색어 중 하나라도 실패하면 일부 시세만으로 잘못 알리지 않도록 이번 회차 전체를 건너뜁니다.
        var prices = new Dictionary<string, MarketPrice>(StringComparer.Ordinal);
        foreach (var keyword in HokhanMarketRules.SearchKeywords)
        {
            var search = await m_Source.SearchAsync(keyword, null, ct).ConfigureAwait(false);
            if (!search.IsSuccess)
                return new HokhanRunResult(false, $"'{keyword}' 시세 조회 실패로 이번 회차를 건너뜁니다: {search.FailureMessage}", search.FailureKind ?? StatusErrorKinds.Unavailable);
            foreach (var price in search.Prices!)
                if (tracked.ContainsKey(price.Name)) prices.TryAdd(price.Name, price);
        }

        // 유불리는 모든 길드가 같이 쓰고, 시세 변동은 길드별 등락률·과거시세로 따로 판정합니다.
        var crafts = HokhanMarketEvaluator.EvaluateCrafts(recipes, prices, await Store.LoadCraftStatesAsync(ct).ConfigureAwait(false), collectedAt);
        var missing = tracked.Keys.Where(x => !prices.ContainsKey(x)).ToArray();
        if (missing.Length > 0)
            m_Log($"시세 검색 결과에 없는 이름 {missing.Length}개(시트 이름 또는 검색어 확인): {string.Join(", ", missing)}");

        var lastPrices = (await Store.LoadLatestPricesAsync(ct).ConfigureAwait(false))?.Prices;
        // 상승·하락 흐름은 정각 회차마다 한 번 세어 3회 연속 확인될 때만 알리며 모든 서버가 같이 씁니다.
        // 제작 레시피에서 빠진 아이템의 상태는 버리고, 이번 응답에만 없는 아이템은 이전 상태를 둡니다(다시 나타나면 1회부터).
        var trend = MarketTrendAlertEvaluator.Evaluate(prices.Values, await Store.LoadTrendAlertStatesAsync(ct).ConfigureAwait(false),
            x => x.Name, MarketSchedule.HourOf(collectedAt));
        var trendAlerts = trend.Alerts;
        var previousByGuild = await Store.LoadAllPriceStatesAsync(ct).ConfigureAwait(false);
        var guildStates = new Dictionary<ulong, IReadOnlyDictionary<string, ItemPriceState>>();
        int sent = 0, priceAlerts = 0;
        foreach (var channel in await Store.GetChannelsAsync(ct).ConfigureAwait(false))
        {
            var previous = previousByGuild.GetValueOrDefault(channel.GuildId) ?? new Dictionary<string, ItemPriceState>(StringComparer.Ordinal);
            var priceResult = HokhanMarketEvaluator.EvaluatePrices(recipes, prices, previous, channel.Thresholds, collectedAt, lastPrices);
            guildStates[channel.GuildId] = priceResult.States;
            priceAlerts += priceResult.Alerts.Count;
            var evaluation = new HokhanEvaluation(priceResult.Alerts, crafts.Alerts, priceResult.States, crafts.States, priceResult.MissingNames, priceResult.UnreliableNames)
                { TrendAlerts = trendAlerts };
            if (!evaluation.HasAlerts) continue;
            try
            {
                await m_Sender.SendAsync(channel, HokhanMarketMessages.BuildAlertEmbeds(evaluation, collectedAt, m_Source.Attribution, itemUrl: m_Source.ItemUrl), ct).ConfigureAwait(false);
                sent++;
                if (m_Status is not null)
                    await m_Status.RecordDeliveryAsync(channel.GuildId, StatusAlerts.Market(StatusJobs.HokhanMonitorId), channel.ChannelId, true).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                m_Log($"알림 전송 실패 (guild:{channel.GuildId}, channel:{channel.ChannelId}): {ex.Message}");
                if (m_Status is not null)
                    await m_Status.RecordDeliveryAsync(channel.GuildId, StatusAlerts.Market(StatusJobs.HokhanMonitorId), channel.ChannelId, false,
                        StatusErrorKinds.ClassifyDelivery(ex)).ConfigureAwait(false);
            }
        }

        await Store.SaveRunAsync(collectedAt,
            prices.Values.Select(x => new HokhanPriceSnapshot(x, tracked[x.Name])),
            guildStates, crafts.States.Values, trend.States.Values.Where(x => tracked.ContainsKey(x.ItemKey)), ct).ConfigureAwait(false);
        return new HokhanRunResult(true,
            $"수집 완료: 시세 {prices.Count}/{tracked.Count}개, 변동 알림 {priceAlerts}건(길드 합계), 유불리 전환 {crafts.Alerts.Count}건, 상승·하락 흐름 {trendAlerts.Count}건, 전송 채널 {sent}곳");
    }
}

public static class HokhanMarketMessages
{
    // 한 Embed 설명은 4096자, 한 메시지의 Embed 합계는 6000자 제한이라 여유 있게 나눕니다.
    public const int MaxDescriptionLength = 3500;

    // itemUrl이 있으면 아이템 이름을 상세 페이지 링크로 만듭니다(IMarketPriceSource.ItemUrl).
    public static IReadOnlyList<Embed> BuildAlertEmbeds(HokhanEvaluation evaluation, DateTimeOffset collectedAtUtc, string attribution, string titlePrefix = "",
        Func<long, string?>? itemUrl = null)
    {
        var lines = new List<string>();
        if (evaluation.PriceAlerts.Count > 0)
        {
            lines.Add("**📊 시세 변동**");
            foreach (var alert in evaluation.PriceAlerts.OrderByDescending(x => x.IsProduct).ThenByDescending(x => Math.Abs(x.ChangeRate)))
            {
                var icon = alert.ChangeRate > 0 ? "📈" : "📉";
                var kind = alert.IsProduct ? "제작품" : "재료";
                lines.Add($"{icon} [{kind}] {MarketItemLink.Name(alert.Name, alert.KindId, itemUrl)} {Price(alert.BaselinePrice)} → {Price(alert.CurrentPrice)} ({Percent(alert.ChangeRate)})");
            }
        }
        if (evaluation.CraftAlerts.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add("**⚒️ 제작·구매 유불리 변동**");
            foreach (var alert in evaluation.CraftAlerts.OrderBy(x => x.Advantage).ThenBy(x => x.ProductName, StringComparer.Ordinal))
            {
                var name = MarketItemLink.Name(alert.ProductName, alert.KindId, itemUrl);
                var text = alert.Advantage == CraftAdvantage.Craft
                    ? $"⚒️ {name}: 이제 **재료를 사서 제작**하는 쪽이 저렴해요"
                    : $"🛒 {name}: 이제 **완제품을 사는** 쪽이 저렴해요";
                lines.Add($"{text} · 완제품 {Price(alert.ProductPrice)} / 재료 합계 {Price(alert.MaterialCost)}{HokhanCraftCost.UnitCostText(alert.MaterialCost, alert.ExpectedQuantity, alert.GreatSuccessRate)} (완제품이 {Percent(alert.PremiumRate)})");
            }
        }

        if (evaluation.TrendAlerts.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add(MarketTrendAlertEvaluator.SectionTitle);
            foreach (var alert in evaluation.TrendAlerts.OrderBy(x => x.Name, StringComparer.Ordinal))
                lines.Add(MarketTrendAlertEvaluator.Line(alert, Price, itemUrl));
            lines.Add(MarketTrendAlertEvaluator.SectionNote);
        }
        var notes = HokhanCraftCost.Notes(evaluation.CraftAlerts.Select(x => x.GreatSuccessRate), evaluation.CraftAlerts.Any(x => x.UsesFixedPrice));
        if (notes.Count > 0) lines.AddRange(["", .. notes]);

        var title = $"{titlePrefix}💹 혹한 시세 알림 · {Kst(collectedAtUtc)} 기준";
        return BuildEmbeds(title, lines, attribution, collectedAtUtc);
    }

    public static string Kst(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, MobiTime.timezone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    // 줄 목록을 Discord 글자 수 제한 안의 Embed 여러 개로 나눕니다. 모든 Embed에 출처를 표기합니다.
    public static IReadOnlyList<Embed> BuildEmbeds(string title, IReadOnlyList<string> lines, string attribution, DateTimeOffset timestampUtc)
    {
        var footer = $"몰리 • 혹한 시세 모니터링 • 데이터: {attribution}";
        var chunks = new List<string>();
        var builder = new StringBuilder();
        foreach (var line in lines)
        {
            if (builder.Length > 0 && builder.Length + line.Length + 1 > MaxDescriptionLength)
            {
                chunks.Add(builder.ToString().TrimEnd());
                builder.Clear();
            }
            builder.AppendLine(line);
        }
        if (builder.Length > 0) chunks.Add(builder.ToString().TrimEnd());

        return chunks.Select((description, index) => new EmbedBuilder()
            .WithTitle(chunks.Count == 1 ? title : $"{title} ({index + 1}/{chunks.Count})")
            .WithDescription(description)
            .WithColor(Color.Gold)
            .WithFooter(footer)
            .WithTimestamp(timestampUtc)
            .Build()).ToArray();
    }

    public static string Price(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    public static string Percent(decimal rate) => (rate >= 0 ? "+" : "") + (rate * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}
