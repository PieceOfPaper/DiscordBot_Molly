using System.Globalization;
using System.Text;
using Discord;
using Molly.Market;
using Molly.Status;

namespace Molly.KeywordMarket;

public interface IKeywordAlertSender
{
    // 실패는 예외로 알립니다. 한 채널의 실패가 다른 채널 전송을 막지 않도록 호출자가 채널별로 처리합니다.
    Task SendAsync(KeywordMonitorChannel channel, IReadOnlyList<Embed> embeds, CancellationToken ct);
}

// ErrorKind는 실패 분류(StatusErrorKinds)로 /몰리상태에 남깁니다.
public sealed record KeywordRunResult(bool Success, string Message, string? ErrorKind = null);

/// <summary>
/// 검색어로 찾은 거래소 아이템 전체의 시세를 매 정각 수집해 저장하고, 시세 변동·신규 아이템·사라진 아이템을 등록된 채널에 알립니다.
/// 시세 변동은 길드별 등락률·과거시세로 판정하며, 알림을 보낸 뒤 과거시세 상태를 갱신합니다. 일정은 /혹한시세알림과 같습니다(MarketSchedule).
/// </summary>
public sealed class KeywordMarketMonitor
{
    private readonly IMarketPriceSource m_Source;
    private readonly IKeywordAlertSender m_Sender;
    private readonly Func<DateTimeOffset> m_UtcNow;
    private readonly Action<string> m_Log;
    private readonly MollyStatusTracker? m_Status;
    private readonly SemaphoreSlim m_RunGate = new(1, 1);

    public KeywordMarketMonitor(
        KeywordMarketDefinition definition,
        IMarketPriceSource source,
        KeywordMarketStore store,
        IKeywordAlertSender sender,
        Func<DateTimeOffset>? utcNow = null,
        Action<string>? log = null,
        MollyStatusTracker? status = null)
    {
        Definition = definition;
        m_Status = status;
        m_Source = source;
        Store = store;
        m_Sender = sender;
        m_UtcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        m_Log = log ?? (msg => Console.WriteLine($"[{definition.DisplayName}시세] {msg}"));
    }

    public KeywordMarketDefinition Definition { get; }
    public KeywordMarketStore Store { get; }
    public string Attribution => m_Source.Attribution;
    // 아이템 상세 페이지 주소(없으면 null). 조회·테스트 메시지의 아이템 링크에 씁니다.
    public string? ItemUrl(long kindId) => m_Source.ItemUrl(kindId);

    // 추세 알림 상태 표의 아이템 키. 상자·패키지는 거래소 kind_id로 구분합니다.
    public static string TrendKey(MarketPrice price) => price.KindId.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// 시작 시 DB에 시세가 없거나 직전 정각 수집을 놓쳤으면 즉시 수집하고, 이후 매 정각(KST·UTC 모두 정시)에 수집합니다.
    /// 회차가 실패하면 10분 간격으로 최대 3번 다시 시도합니다(MarketSchedule).
    /// </summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            var last = await Store.GetLatestCollectedAtAsync(ct).ConfigureAwait(false);
            if (MarketSchedule.NeedsCatchUp(last, m_UtcNow()))
            {
                m_Log(last is null
                    ? "저장된 시세가 없어 즉시 수집합니다."
                    : $"마지막 수집({KeywordMarketMessages.Kst(last.Value)} KST) 이후 정각 수집을 놓쳐 즉시 수집합니다.");
                await CollectWithRetryAsync(ct).ConfigureAwait(false);
            }
            while (!ct.IsCancellationRequested)
            {
                var next = MarketSchedule.NextHourUtc(m_UtcNow());
                m_Log($"다음 수집: {KeywordMarketMessages.Kst(next)} (KST)");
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

    public async Task<KeywordRunResult> CollectAsync(CancellationToken ct)
    {
        await m_RunGate.WaitAsync(ct).ConfigureAwait(false);
        var run = m_Status?.Begin(StatusJobs.Market(Definition.Id));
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
            var result = new KeywordRunResult(false, $"수집 실패: {ex.Message}", StatusErrorKinds.ClassifyCollection(ex));
            if (run is not null) await m_Status!.CompleteAsync(run, false, result.ErrorKind).ConfigureAwait(false);
            return result;
        }
        finally { m_RunGate.Release(); }
    }

    private async Task<KeywordRunResult> CollectLockedAsync(CancellationToken ct)
    {
        var collectedAt = m_UtcNow();
        var search = await m_Source.SearchAsync(Definition.Keyword, Definition.Category, ct).ConfigureAwait(false);
        if (!search.IsSuccess)
            return new KeywordRunResult(false, $"{Definition.SearchDescription} 시세 조회 실패로 이번 회차를 건너뜁니다: {search.FailureMessage}", search.FailureKind ?? StatusErrorKinds.Unavailable);

        var prices = search.Prices!;
        var previous = await Store.LoadStatesAsync(ct).ConfigureAwait(false);
        // 추적하던 아이템이 있는데 결과가 통째로 비면 검색어·분류 이름 변경이나 API 이상일 가능성이 커서 모두 사라짐으로 알리지 않습니다.
        if (prices.Count == 0 && previous.Count > 0)
            return new KeywordRunResult(false, $"{Definition.SearchDescription} 검색 결과가 0건이라 이번 회차를 건너뜁니다(분류·검색어 이름 변경 가능성 확인).", StatusErrorKinds.EmptyResult);
        if (search.IsTruncated)
            m_Log($"검색 결과가 페이지 제한에 걸려 잘렸을 수 있어 이번 회차는 사라진 아이템을 판단하지 않습니다({prices.Count}건).");

        var lastPrices = await Store.LoadLatestPricesAsync(ct).ConfigureAwait(false);
        var isFirstRun = lastPrices is null;
        var items = KeywordMarketEvaluator.EvaluateItems(prices, previous, isFirstRun, canDetectRemoval: !search.IsTruncated, collectedAt);
        // 상승·하락 흐름은 정각 회차마다 한 번 세어 3회 연속 확인될 때만 알리며 모든 길드가 같이 씁니다.
        // 사라짐으로 추적에서 빠진 아이템의 상태는 버리고, 이번 응답에만 없는 아이템은 이전 상태를 둡니다(다시 나타나면 1회부터).
        var trend = MarketTrendAlertEvaluator.Evaluate(prices.DistinctBy(x => x.KindId), await Store.LoadTrendAlertStatesAsync(ct).ConfigureAwait(false),
            TrendKey, MarketSchedule.HourOf(collectedAt));
        var trendAlerts = trend.Alerts;
        var trackedKeys = items.States.Keys.Select(x => x.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);

        var previousByGuild = await Store.LoadAllBaselinesAsync(ct).ConfigureAwait(false);
        var guildBaselines = new Dictionary<ulong, IReadOnlyDictionary<long, KeywordBaseline>>();
        int sent = 0, priceAlerts = 0;
        foreach (var channel in await Store.GetChannelsAsync(ct).ConfigureAwait(false))
        {
            var baselines = previousByGuild.GetValueOrDefault(channel.GuildId) ?? new Dictionary<long, KeywordBaseline>();
            var priceResult = KeywordMarketEvaluator.EvaluatePrices(prices, baselines, previous, items.States, channel.Threshold, collectedAt);
            guildBaselines[channel.GuildId] = priceResult.Baselines;
            priceAlerts += priceResult.Alerts.Count;
            var evaluation = new KeywordEvaluation(priceResult.Alerts, items.NewItems, items.RemovedItems) { TrendAlerts = trendAlerts };
            if (!evaluation.HasAlerts) continue;
            try
            {
                await m_Sender.SendAsync(channel, KeywordMarketMessages.BuildAlertEmbeds(Definition, evaluation, collectedAt, m_Source.Attribution, itemUrl: m_Source.ItemUrl), ct).ConfigureAwait(false);
                sent++;
                if (m_Status is not null)
                    await m_Status.RecordDeliveryAsync(channel.GuildId, StatusAlerts.Market(Definition.Id), channel.ChannelId, true).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                m_Log($"알림 전송 실패 (guild:{channel.GuildId}, channel:{channel.ChannelId}): {ex.Message}");
                if (m_Status is not null)
                    await m_Status.RecordDeliveryAsync(channel.GuildId, StatusAlerts.Market(Definition.Id), channel.ChannelId, false,
                        StatusErrorKinds.ClassifyDelivery(ex)).ConfigureAwait(false);
            }
        }

        await Store.SaveRunAsync(collectedAt, prices, items.States.Values, guildBaselines,
            trend.States.Values.Where(x => trackedKeys.Contains(x.ItemKey)), ct).ConfigureAwait(false);
        return new KeywordRunResult(true,
            $"수집 완료: 시세 {prices.Count}개{(isFirstRun ? "(첫 수집, 기준으로 저장)" : "")}, 변동 알림 {priceAlerts}건(길드 합계), " +
            $"신규 {items.NewItems.Count}건, 사라짐 {items.RemovedItems.Count}건, 상승·하락 흐름 {trendAlerts.Count}건, 전송 채널 {sent}곳");
    }
}

public static class KeywordMarketMessages
{
    // 한 Embed 설명은 4096자, 한 메시지의 Embed 합계는 6000자 제한이라 여유 있게 나눕니다.
    public const int MaxDescriptionLength = 3500;

    // itemUrl이 있으면 아이템 이름을 상세 페이지 링크로 만듭니다(IMarketPriceSource.ItemUrl).
    public static IReadOnlyList<Embed> BuildAlertEmbeds(KeywordMarketDefinition definition, KeywordEvaluation evaluation, DateTimeOffset collectedAtUtc, string attribution,
        string titlePrefix = "", Func<long, string?>? itemUrl = null)
    {
        var lines = new List<string>();
        if (evaluation.NewItems.Count > 0)
        {
            lines.Add("**🆕 새로 올라온 아이템**");
            foreach (var item in evaluation.NewItems.OrderBy(x => x.Price.Name, StringComparer.Ordinal))
                lines.Add($"🆕 {MarketItemLink.Name(item.Price, itemUrl)} · {PriceText(item.Price)}");
        }
        if (evaluation.RemovedItems.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add("**👋 사라진 아이템**");
            foreach (var item in evaluation.RemovedItems.OrderBy(x => x.Name, StringComparer.Ordinal))
                lines.Add($"👋 {MarketItemLink.Name(item.Name, item.KindId, itemUrl)} · {(item.LastPrice > 0 ? $"마지막 시세 {Price(item.LastPrice)}" : "확인된 시세 없음")}");
        }
        if (evaluation.PriceAlerts.Count > 0)
        {
            if (lines.Count > 0) lines.Add("");
            lines.Add("**📊 시세 변동**");
            foreach (var alert in evaluation.PriceAlerts.OrderByDescending(x => Math.Abs(x.ChangeRate)))
            {
                var icon = alert.ChangeRate > 0 ? "📈" : "📉";
                lines.Add($"{icon} {MarketItemLink.Name(alert.Name, alert.KindId, itemUrl)} {Price(alert.BaselinePrice)} → {Price(alert.CurrentPrice)} ({Percent(alert.ChangeRate)})");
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

        var title = $"{titlePrefix}{definition.Emoji} {definition.DisplayName} 시세 알림 · {Kst(collectedAtUtc)} 기준";
        return BuildEmbeds(definition, title, lines, attribution, collectedAtUtc);
    }

    public static string Footer(KeywordMarketDefinition definition, string attribution) => $"몰리 • {definition.DisplayName} 시세 모니터링 • 데이터: {attribution}";

    // 줄 목록을 Discord 글자 수 제한 안의 Embed 여러 개로 나눕니다. 모든 Embed에 출처를 표기합니다.
    public static IReadOnlyList<Embed> BuildEmbeds(KeywordMarketDefinition definition, string title, IReadOnlyList<string> lines, string attribution, DateTimeOffset timestampUtc)
    {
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
            .WithFooter(Footer(definition, attribution))
            .WithTimestamp(timestampUtc)
            .Build()).ToArray();
    }

    // /상자시세·/패키지시세: 마지막 저장 시세를 이름순으로 한 줄씩 보여주고, 판정할 수 있으면 변화 이모지와 목록 아래 범례를 붙입니다.
    // 알림의 신규 아이템 줄은 PriceText만 써서 변화 이모지를 붙이지 않습니다.
    public static IReadOnlyList<string> BuildPriceLines(IReadOnlyList<MarketPrice> prices, Func<long, string?>? itemUrl = null) =>
        MarketTrendEvaluator.AppendLegend(
            prices.OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => $"{MarketItemLink.Name(x, itemUrl)} · {PriceText(x)}{MarketTrendEvaluator.Suffix(x)}").ToArray(), prices);

    public static string PriceText(MarketPrice price)
    {
        if (price.IsSoldOut || price.MinPrice <= 0) return "매진";
        var few = price.TotalCount < KeywordMarketRules.MinListingCount ? ", 적음" : "";
        return $"**{Price(price.MinPrice)}** (매물 {Price(price.TotalCount)}개{few})";
    }

    public static string Kst(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, MobiTime.timezone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public static string Price(long value) => value.ToString("N0", CultureInfo.InvariantCulture);
    public static string Percent(decimal rate) => (rate >= 0 ? "+" : "") + (rate * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// 알림 테스트용 가상 판정. 마지막 저장 시세에서 아이템을 골라 신규 1개, 사라짐 1개, 시세 변동 1~2개를 서로 겹치지 않게 만듭니다.
    /// 신규·사라짐은 실제로 일어난 일이 아니라 형식 예시이며, 시세 변동의 현재시세는 실제 값·과거시세는 기준(threshold, 없으면 기본값)을 넘도록 만든 가상 값입니다.
    /// </summary>
    public static KeywordEvaluation? BuildTestEvaluation(IReadOnlyList<MarketPrice> prices, Random random, decimal? threshold = null)
    {
        if (prices.Count == 0) return null;
        var shuffled = prices.DistinctBy(x => x.KindId).OrderBy(_ => random.Next()).ToList();
        var newItem = shuffled[0];
        shuffled.RemoveAt(0);
        var removedItem = shuffled.FirstOrDefault();
        if (removedItem is not null) shuffled.RemoveAt(0);

        var priceAlerts = new List<KeywordPriceChangeAlert>();
        foreach (var price in shuffled.Where(x => !x.IsSoldOut && x.MinPrice > 0).Take(random.Next(1, 3)))
        {
            // 기준값보다 0~10%p 더 큰 가상 변동률로 과거시세를 역산합니다.
            priceAlerts.Add(new KeywordPriceChangeAlert(price.Name, TestBaseline.Create(price.MinPrice, threshold ?? KeywordMarketRules.ChangeThreshold, random), price.MinPrice, price.KindId));
        }
        return new KeywordEvaluation(priceAlerts, [new KeywordNewItemAlert(newItem)],
            removedItem is null ? [] : [new KeywordRemovedItemAlert(removedItem.Name, removedItem.IsSoldOut ? 0 : removedItem.MinPrice, removedItem.KindId)])
            { TrendAlerts = MarketTrendAlertEvaluator.BuildTestAlerts(prices, random) };
    }
}
