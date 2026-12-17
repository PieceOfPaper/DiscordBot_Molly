namespace Molly.MagicResistance;

/// <summary>어비스(공식 시즌 번호) 하나의 열린 지옥 난이도(지옥 단계 순).</summary>
public sealed record AbyssHellSection(string AbyssName, IReadOnlyList<MagicPressureContent> Stages);

/// <summary>앞으로 일정에서 처음 열리는 어비스·레이드 난이도. OpensAt은 그 난이도가 처음 보이는 회차의 시작 시각이다.</summary>
public sealed record UpcomingContent(MagicPressureContent Content, DateTimeOffset OpensAt);

/// <summary>
/// 조회 시각에 열린 콘텐츠 중 마도저항을 확인하는 단계(마도 압력이 있는 단계)만 고른 목록.
/// - 파밍: 어비스(시즌2 어비스·시즌3 어비스)마다 지옥이 아닌 가장 높은 열린 난이도, 레이드마다 열린 가장 높은 난이도. 마도 압력 오름차순.
/// - 도전: 어비스(시즌2 어비스·시즌3 어비스)마다 지옥 난이도(지옥 단계 순), 나이트메어 드릴 <see cref="DrillChallengeFromZone"/>층 이상(층 순).
/// - 열릴 예정: 앞으로의 어비스·레이드 일정에서 처음 파밍·도전 목록에 들어오는 난이도(여는 시각 순).
/// 일정은 조회 시각을 포함한 회차만 쓴다. 끝난 회차는 종료 시각 이후 보여주지 않고, 열린 회차가 없으면(시즌 사이 휴식·데이터가 오래됨) 그 콘텐츠를 뺀다.
/// </summary>
public sealed record MagicPressureLineup(
    IReadOnlyList<MagicPressureContent> Farming,
    IReadOnlyList<AbyssHellSection> AbyssHell,
    IReadOnlyList<DrillStage> Drill,
    IReadOnlyList<UpcomingContent> Upcoming)
{
    /// <summary>도전 콘텐츠로 보여 줄 나이트메어 드릴 첫 층.</summary>
    public const int DrillChallengeFromZone = 21;

    public static MagicPressureLineup At(MagicResistanceData data, DateTimeOffset now)
    {
        var (farming, hell) = AbyssAndRaid(data, now);
        var drill = Current(data.DrillSeasons, x => x.Start, x => x.End, now) is { } season
            ? data.DrillStages.Where(x => x.Season == season.Season && x.Zone >= DrillChallengeFromZone).OrderBy(x => x.Zone).ToList()
            : [];

        // 앞으로 어비스·레이드 일정이 바뀌는 시각마다 목록을 만들어 지금 없는 난이도를 처음 보이는 시각과 함께 모읍니다.
        var seen = new HashSet<string>(Names(farming, hell), StringComparer.Ordinal);
        var upcoming = new List<UpcomingContent>();
        var starts = data.AbyssSchedules.Select(x => x.Start).Concat(data.RaidSchedules.Select(x => x.Start)).Where(x => x > now).Distinct().Order();
        foreach (var start in starts)
        {
            var (futureFarming, futureHell) = AbyssAndRaid(data, start);
            var contents = futureFarming.Concat(futureHell.SelectMany(s => s.Stages.Select(x => x with { Name = $"{s.AbyssName} {x.Name}" })));
            foreach (var content in contents.Where(x => seen.Add(x.Name)))
                upcoming.Add(new UpcomingContent(content, start));
        }

        return new(farming, hell, drill, upcoming);
    }

    private static IEnumerable<string> Names(IEnumerable<MagicPressureContent> farming, IEnumerable<AbyssHellSection> hell) =>
        farming.Select(x => x.Name).Concat(hell.SelectMany(s => s.Stages.Select(x => $"{s.AbyssName} {x.Name}")));

    private static (List<MagicPressureContent> Farming, List<AbyssHellSection> Hell) AbyssAndRaid(MagicResistanceData data, DateTimeOffset now)
    {
        var farming = new List<MagicPressureContent>();
        var hell = new List<AbyssHellSection>();

        if (Current(data.AbyssSchedules, x => x.Start, x => x.End, now) is { } abyss)
        {
            foreach (var number in abyss.Open.Select(x => x.SeasonNumber).Distinct().Order())
            {
                var name = MagicResistanceData.AbyssName(number);
                var open = data.AbyssStages.Where(x => x.Season == abyss.Season && x.SeasonNumber == number && abyss.Open.Contains(new AbyssOpen(number, x.Difficulty))).ToList();
                if (open.Where(x => x.HellStep == 0).MaxBy(x => x.Order) is { } top)
                    farming.Add(new($"{name} {top.Name}", top.RequiredResistance, top.Pressure));
                var stages = open.Where(x => x.HellStep > 0).OrderBy(x => x.HellStep).Select(x => new MagicPressureContent(x.Name, x.RequiredResistance, x.Pressure)).ToList();
                if (stages.Count > 0) hell.Add(new AbyssHellSection(name, stages));
            }
        }

        if (Current(data.RaidSchedules, x => x.Start, x => x.End, now) is { } raids)
            foreach (var unlock in raids.Raids)
                if (data.RaidStages.FirstOrDefault(x => x.Group == unlock.Group && x.Difficulty == unlock.Difficulty) is { } raid)
                    farming.Add(new($"{raid.GroupName} {raid.DifficultyName}", raid.RequiredResistance, raid.Pressure));

        // 같은 마도 압력이면 원래 순서(어비스 먼저, 레이드는 일정 순서)를 유지합니다.
        return (farming.OrderBy(x => x.Pressure).ToList(), hell);
    }

    /// <summary>조회 시각을 포함한 회차. 없으면(끝남·휴식·데이터가 오래됨) null입니다.</summary>
    private static T? Current<T>(IEnumerable<T> schedules, Func<T, DateTimeOffset> start, Func<T, DateTimeOffset> end, DateTimeOffset now) where T : class =>
        schedules.Where(x => start(x) <= now && now < end(x)).MaxBy(start);
}
