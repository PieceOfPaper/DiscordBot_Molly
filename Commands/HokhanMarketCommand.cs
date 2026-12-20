using Discord;
using Discord.Interactions;
using Molly.HokhanMarket;
using Molly.Unpack;

namespace DiscordBot_Molly.Commands;

public class HokhanMarketCommand : InteractionModuleBase<SocketInteractionContext>
{
    private const string ActionSummary = "등록: 이 채널로 받기 · 확인: 현재 설정 · 해제: 끄기 · 테스트: 알림 예시 보내기 (기본 확인)";

    [DefaultMemberPermissions(GuildPermission.ManageGuild)]
    [SlashCommand("혹한시세알림", "혹한 제작 아이템·재료 시세 알림을 등록·확인·해제·테스트합니다. (길드당 1채널)")]
    public async Task Command_Alert(
        [Summary("작업", ActionSummary)]
        [Choice(OfficialNewsCommand.Register, OfficialNewsCommand.Register)]
        [Choice(OfficialNewsCommand.Check, OfficialNewsCommand.Check)]
        [Choice(OfficialNewsCommand.Unregister, OfficialNewsCommand.Unregister)]
        [Choice(OfficialNewsCommand.Test, OfficialNewsCommand.Test)]
        string action = OfficialNewsCommand.Check,
        [Summary("장비등락률", "등록할 때: 혹한 장비 시세가 과거시세보다 몇 % 이상 오르내리면 알릴지 (기본 10, 1~100)")]
        [MinValue(HokhanMarketRules.MinChangePercent), MaxValue(HokhanMarketRules.MaxChangePercent)] int? productPercent = null,
        [Summary("재료등락률", "등록할 때: 재료 시세가 과거시세보다 몇 % 이상 오르내리면 알릴지 (기본 20, 1~100)")]
        [MinValue(HokhanMarketRules.MinChangePercent), MaxValue(HokhanMarketRules.MaxChangePercent)] int? materialPercent = null)
    {
        if (Context.Guild is null)
        {
            await RespondAsync("서버 채널에서만 사용할 수 있어요.", ephemeral: true);
            return;
        }
        if (!AlertCommandAccess.IsManager(Context.User))
        {
            await RespondAsync(AlertCommandAccess.DeniedMessage, ephemeral: true);
            return;
        }
        switch (action)
        {
            case OfficialNewsCommand.Register: await RegisterAsync(productPercent, materialPercent); break;
            case OfficialNewsCommand.Unregister: await UnregisterAsync(); break;
            case OfficialNewsCommand.Test: await TestAsync(); break;
            default: await CheckAsync(); break;
        }
    }

    private async Task RegisterAsync(int? productPercent, int? materialPercent)
    {
        if (Context.Interaction.GuildId is not { } guildId || Context.Interaction.ChannelId is not { } channelId)
        {
            await RespondAsync("서버 채널에서만 사용할 수 있어요.", ephemeral: true);
            return;
        }
        if (Context.Channel is not IMessageChannel)
        {
            await RespondAsync("메시지를 보낼 수 있는 채널에서 등록해 주세요.", ephemeral: true);
            return;
        }

        await DeferAsync();
        var monitor = Program.instance.HokhanMarket;
        var previous = await monitor.Store.SetChannelAsync(guildId, channelId, DateTimeOffset.UtcNow, productPercent, materialPercent);
        var thresholds = new HokhanMonitorChannel(guildId, channelId, DateTimeOffset.UtcNow, productPercent, materialPercent).Thresholds;
        var latest = await monitor.Store.GetLatestCollectedAtAsync();
        var crafts = await monitor.Store.LoadCraftStatesAsync();

        var description = new System.Text.StringBuilder();
        description.AppendLine(previous is null || previous.ChannelId == channelId
            ? $"이 채널(<#{channelId}>)에 혹한 시세 알림을 등록했어요."
            : $"알림 채널을 <#{previous.ChannelId}>에서 이 채널(<#{channelId}>)로 옮겼어요. 서버당 한 채널만 받을 수 있어요.");
        description.AppendLine();
        description.AppendLine("매 정각 게임 데이터의 혹한 제작 아이템과 재료 시세를 저장하고, 다음 경우 알려드려요.");
        description.AppendLine($"- 제작 아이템 시세가 과거시세보다 {Percent(thresholds.Product, productPercent)} 이상, 재료 시세가 {Percent(thresholds.Material, materialPercent)} 이상 변동");
        description.AppendLine("- 완제품 구매가와 재료 구매 합계 중 더 저렴한 쪽이 바뀜");
        description.AppendLine("- 상승·하락 표시(📈📉)나 가능성(⏫🔼⏬🔽)이 바뀜");
        if (latest is { } collectedAt)
        {
            var craftCount = crafts.Values.Count(x => x.Advantage == CraftAdvantage.Craft);
            description.AppendLine();
            description.AppendLine($"마지막 갱신 {TimeZoneInfo.ConvertTime(collectedAt, MobiTime.timezone):yyyy-MM-dd HH:mm} 기준, 재료를 사서 제작하는 쪽이 저렴한 아이템은 {crafts.Count}개 중 {craftCount}개예요.");
        }
        else
        {
            description.AppendLine();
            description.AppendLine("아직 저장된 시세가 없어요. 첫 수집 이후부터 변동을 비교해요.");
        }
        if (!Program.instance.MobiLife.IsConfigured)
            description.AppendLine("\n⚠️ 모비라이프 데이터 연동이 꺼져 있어 지금은 시세를 수집하지 못해요. 관리자에게 알려 주세요.");

        var embed = new EmbedBuilder()
            .WithTitle("💹 혹한 시세 알림 등록")
            .WithDescription(description.ToString().TrimEnd())
            .WithColor(Color.Gold)
            .WithFooter($"몰리 • 혹한 시세 모니터링 • 데이터: {monitor.Attribution}")
            .Build();
        await FollowupAsync(embed: embed);
    }

    private static string Percent(decimal rate, int? chosen) => $"{rate * 100:0.#}%" + (chosen is null ? "(기본값)" : "");

    private async Task CheckAsync()
    {
        if (Context.Interaction.GuildId is not { } guildId)
        {
            await RespondAsync("서버 채널에서만 사용할 수 있어요.", ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        var monitor = Program.instance.HokhanMarket;
        var registered = await monitor.Store.GetChannelAsync(guildId);
        if (registered is null)
        {
            await FollowupAsync("이 서버에는 등록된 혹한 시세 알림이 없어요. 받을 채널에서 `/혹한시세알림 작업:등록`을 실행해 주세요.", ephemeral: true);
            return;
        }
        var text = new System.Text.StringBuilder();
        text.AppendLine($"<#{registered.ChannelId}> 채널로 혹한 시세 알림을 보내고 있어요.");
        text.AppendLine($"- 장비 등락률 {Percent(registered.Thresholds.Product, registered.ProductChangePercent)} · 재료 등락률 {Percent(registered.Thresholds.Material, registered.MaterialChangePercent)}");
        var latest = await monitor.Store.GetLatestCollectedAtAsync();
        text.AppendLine(latest is { } collectedAt
            ? $"- 마지막 시세 수집: {TimeZoneInfo.ConvertTime(collectedAt, MobiTime.timezone):yyyy-MM-dd HH:mm}"
            : "- 아직 저장된 시세가 없어요.");
        if (!Program.instance.MobiLife.IsConfigured)
            text.AppendLine("-# ⚠️ 모비라이프 데이터 연동이 꺼져 있어 지금은 시세를 수집하지 못해요.");
        await FollowupAsync(text.ToString().TrimEnd(), ephemeral: true);
    }

    private async Task UnregisterAsync()
    {
        if (Context.Interaction.GuildId is not { } guildId)
        {
            await RespondAsync("서버 채널에서만 사용할 수 있어요.", ephemeral: true);
            return;
        }

        await DeferAsync();
        var removed = await Program.instance.HokhanMarket.Store.RemoveChannelAsync(guildId);
        await FollowupAsync(removed is null
            ? "등록된 혹한 시세 알림이 없어요."
            : $"<#{removed.ChannelId}> 채널의 혹한 시세 알림을 해제했어요.");
    }

    // 저장된 시세로 혹한 시세 알림 예시(시세 변동 또는 유불리 변동 중 무작위)를 이 채널에 보냅니다.
    private async Task TestAsync()
    {
        await DeferAsync();
        var monitor = Program.instance.HokhanMarket;
        var latest = await monitor.Store.LoadLatestPricesAsync();
        var recipes = Program.instance.Crafting.Data is { } table ? HokhanMarketRules.SelectRecipes(table) : [];
        // 등록된 서버면 그 서버의 등락률, 아니면 기본값으로 가상 과거시세를 만듭니다.
        var registered = Context.Interaction.GuildId is { } guildId ? await monitor.Store.GetChannelAsync(guildId) : null;
        var thresholds = registered?.Thresholds ?? HokhanThresholds.Default;
        var evaluation = latest is null ? null : HokhanMarketReport.BuildTestEvaluation(recipes, latest.Prices, Random.Shared, thresholds);
        if (latest is null || evaluation is null)
        {
            await FollowupAsync("아직 저장된 혹한 시세가 없어 테스트 알림을 만들 수 없어요. 첫 수집 이후에 다시 시도해 주세요.");
            return;
        }

        var note = evaluation.PriceAlerts.Count > 0
            ? "🧪 알림 테스트예요. 현재시세는 마지막 저장 값이고, 과거시세는 알림 기준을 넘도록 만든 가상 값이에요."
            : "🧪 알림 테스트예요. 마지막 저장 시세로 계산한 현재 유불리를 전환 알림 형식으로 보여드려요.";
        var embeds = HokhanMarketMessages.BuildAlertEmbeds(evaluation, latest.CollectedAtUtc, monitor.Attribution, "[테스트] ", monitor.ItemUrl);
        await FollowupAsync(note, embed: embeds[0]);
        foreach (var embed in embeds.Skip(1))
            await FollowupAsync(embed: embed);
    }

    [SlashCommand("혹한시세", "마지막으로 저장한 혹한 제작 아이템·재료 시세를 보여줍니다.")]
    public async Task Command_Prices(
        [Summary("종류", "혹한무기·혹한중갑·혹한경갑·혹한천옷·혹한장신구: 분류별 아이템, 혹한재료: 재료, 총혹한재료: 아이템별 재료 합계 비교")]
        [Choice("혹한무기", "혹한무기")]
        [Choice("혹한중갑", "혹한중갑")]
        [Choice("혹한경갑", "혹한경갑")]
        [Choice("혹한천옷", "혹한천옷")]
        [Choice("혹한장신구", "혹한장신구")]
        [Choice("혹한재료", "혹한재료")]
        [Choice("총혹한재료", "총혹한재료")] string kind)
    {
        var view = kind switch
        {
            "혹한무기" => HokhanPriceView.Weapons,
            "혹한중갑" => HokhanPriceView.HeavyArmors,
            "혹한경갑" => HokhanPriceView.LightArmors,
            "혹한천옷" => HokhanPriceView.ClothArmors,
            "혹한장신구" => HokhanPriceView.Accessories,
            "혹한재료" => HokhanPriceView.Materials,
            "총혹한재료" => HokhanPriceView.ProductTotals,
            _ => (HokhanPriceView?)null,
        };
        if (view is null)
        {
            await RespondAsync("종류는 혹한무기, 혹한중갑, 혹한경갑, 혹한천옷, 혹한장신구, 혹한재료, 총혹한재료 중에서 골라 주세요.", ephemeral: true);
            return;
        }

        var crafting = Program.instance.Crafting;
        if (crafting.Data is not { } table)
        {
            await RespondAsync(UnpackDataMessages.NoData(crafting.Name), ephemeral: true);
            return;
        }

        await DeferAsync();
        var monitor = Program.instance.HokhanMarket;
        var latest = await monitor.Store.LoadLatestPricesAsync();
        var recipes = HokhanMarketRules.SelectRecipes(table);
        if (latest is null || recipes.Count == 0)
        {
            await FollowupAsync(latest is null ? "아직 저장된 혹한 시세가 없어요. 첫 수집 이후에 다시 시도해 주세요." : "게임 데이터에서 혹한 제작 레시피를 찾지 못했어요.");
            return;
        }

        var count = HokhanMarketReport.ItemCount(view.Value, recipes);
        if (count == 0)
        {
            await FollowupAsync($"게임 데이터에서 혹한 {HokhanMarketReport.ProductLabel(view.Value)} 제작 레시피를 찾지 못했어요.");
            return;
        }

        var lines = HokhanMarketReport.BuildLines(view.Value, recipes, latest.Prices, monitor.ItemUrl);
        var title = $"{HokhanMarketReport.Title(view.Value)} · {HokhanMarketMessages.Kst(latest.CollectedAtUtc)} 기준 {count}개";
        var embeds = HokhanMarketMessages.BuildEmbeds(title, lines, monitor.Attribution, latest.CollectedAtUtc);
        foreach (var embed in embeds)
            await FollowupAsync(embed: embed);
    }
}
