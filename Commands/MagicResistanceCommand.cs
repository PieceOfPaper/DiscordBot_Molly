using System.Globalization;
using Discord;
using Discord.Interactions;
using Molly.MagicResistance;
using Molly.Unpack;

namespace DiscordBot_Molly.Commands;

public sealed class MagicResistanceCommand : InteractionModuleBase<SocketInteractionContext>
{
    public const string BelowRequirementMark = "⚠️";
    public const string OutgoingMark = "⚔️";
    public const string IncomingMark = "🩸";
    public const string FarmingMark = "💰";
    public const string ChallengeMark = "🔥";
    public const string UpcomingMark = "🗓️";
    private const int FieldValueLimit = 1024;
    private static readonly TimeSpan s_Kst = TimeSpan.FromHours(9);
    public const string Legend = "⚔️ 주는 피해 · 🩸 받는 피해 · ⚠️ 입장 기준(필요 마도저항) 미달";
    public const string EstimateNotice = "커뮤니티 추정식 기준 · 마도저항 효과만 계산하며 다른 장비 효과·버프는 제외합니다.";
    public const string PartyNotice = "입장 기준 미달이어도 파티 콘텐츠는 파티장이 조건을 충족하면 함께 입장할 수 있어요.";
    public const string NoContent = "지금 열린 콘텐츠 중 마도저항을 확인하는 곳이 없어요.";

    [SlashCommand("마도저항확인", "입력한 마도저항으로 어비스·레이드·나이트메어 드릴의 주는·받는 피해 증감을 계산합니다.")]
    public async Task CheckAsync([Summary("마도저항", "내 마도저항 수치 (0 이상, 예: 7200)"), MinValue(0)] int resistance)
    {
        // 기준값과 일정은 게임 데이터 저장소에서 받고, 지금 열린 난이도는 실행 시각으로 정합니다.
        var catalog = Program.instance.MagicResistance;
        if (catalog.Data is not { } data)
        {
            await RespondAsync(UnpackDataMessages.NoData(catalog.Name), ephemeral: true);
            return;
        }
        await RespondAsync(embed: BuildEmbed(resistance, data, DateTimeOffset.UtcNow));
    }

    public static Embed BuildEmbed(int resistance, MagicResistanceData data, DateTimeOffset now) =>
        BuildEmbed(resistance, MagicPressureLineup.At(data, now));

    public static Embed BuildEmbed(int resistance, MagicPressureLineup lineup)
    {
        var embed = new EmbedBuilder()
            .WithTitle($"마도저항 확인 · {resistance.ToString("N0", CultureInfo.InvariantCulture)}")
            .WithColor(Color.Blue);
        var below = false;

        void AddSection(string title, IEnumerable<MagicPressureContent> contents, Func<MagicPressureContent, string?>? note = null)
        {
            var lines = new List<string>();
            foreach (var content in contents)
            {
                var result = MagicResistanceCalculator.Evaluate(resistance, content);
                below |= result.BelowRequirement;
                lines.Add(Line(result, note?.Invoke(content)));
            }
            if (lines.Count > 0) embed.AddField(title, FitField(lines));
        }

        AddSection($"{FarmingMark} 최고 난이도", lineup.Farming);
        foreach (var section in lineup.AbyssHell)
            AddSection($"{ChallengeMark} {section.AbyssName} 지옥", section.Stages);
        if (lineup.Drill.Count > 0)
            AddSection($"{ChallengeMark} 나이트메어 드릴 {lineup.Drill[0].Zone}~{lineup.Drill[^1].Zone}층", DrillContents(lineup.Drill));
        // 앞으로 열릴 어비스·레이드 난이도는 여는 날짜(KST)와 함께 미리 계산합니다.
        var opens = lineup.Upcoming.ToDictionary(x => x.Content, x => x.OpensAt);
        AddSection($"{UpcomingMark} 열릴 예정", lineup.Upcoming.Select(x => x.Content), x => opens[x].ToOffset(s_Kst).ToString("M'/'d", CultureInfo.InvariantCulture) + "부터");

        // 이모지 설명은 메시지 아래(꼬리말)에 둡니다.
        if (embed.Fields.Count == 0) embed.WithDescription(NoContent);
        var footer = Legend + "\n" + EstimateNotice;
        if (below) footer += "\n" + PartyNotice;
        return embed.WithFooter(footer).Build();
    }

    /// <summary>
    /// 한 줄 표기: `⚠️ **지옥4** · ⚔️ −71.3% · 🩸 +155.4%` (미달일 때만 앞에 ⚠️).
    /// 받는 피해가 0%(반올림 기준)면 `**지옥1** · ⚔️ +19.2%`처럼 받는 피해를 생략합니다.
    /// </summary>
    public static string Line(MagicResistanceResult result, string? note = null)
    {
        var incoming = MagicResistanceCalculator.FormatPercent(result.IncomingPercent);
        return (result.BelowRequirement ? BelowRequirementMark + " " : "") +
               $"**{result.Content.Name}**" + (note is null ? "" : $" · {note}") +
               $" · {OutgoingMark} {MagicResistanceCalculator.FormatPercent(result.OutgoingPercent)}" +
               (incoming == "0%" ? "" : $" · {IncomingMark} {incoming}");
    }

    /// <summary>필드 값 제한(1024자)을 넘으면 넘는 줄을 빼고 `…외 N개`로 줄입니다.</summary>
    public static string FitField(IReadOnlyList<string> lines)
    {
        var text = string.Join('\n', lines);
        if (text.Length <= FieldValueLimit) return text;
        for (var count = lines.Count - 1; count > 0; count--)
        {
            var cut = string.Join('\n', lines.Take(count)) + $"\n…외 {lines.Count - count}개";
            if (cut.Length <= FieldValueLimit) return cut;
        }
        return $"…{lines.Count}개";
    }

    /// <summary>기준값이 같은 연속된 층은 `28~30층`처럼 한 줄로 묶습니다.</summary>
    public static IEnumerable<MagicPressureContent> DrillContents(IReadOnlyList<DrillStage> stages)
    {
        for (var i = 0; i < stages.Count;)
        {
            var j = i;
            while (j + 1 < stages.Count && stages[j + 1].Zone == stages[j].Zone + 1 &&
                   stages[j + 1].RequiredResistance == stages[i].RequiredResistance && stages[j + 1].Pressure == stages[i].Pressure)
                j++;
            var name = i == j ? $"{stages[i].Zone}층" : $"{stages[i].Zone}~{stages[j].Zone}층";
            yield return new MagicPressureContent(name, stages[i].RequiredResistance, stages[i].Pressure);
            i = j + 1;
        }
    }
}
