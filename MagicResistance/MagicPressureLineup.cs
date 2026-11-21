namespace Molly.MagicResistance;

/// <summary>
/// 조회 시각에 열린 콘텐츠 중 마도저항을 확인하는 단계(마도 압력이 있는 단계)만 고른 목록.
/// - 파밍: 어비스의 지옥이 아닌 가장 높은 열린 난이도, 레이드마다 열린 가장 높은 난이도. 마도 압력 오름차순.
/// - 도전: 어비스 지옥 난이도(지옥 단계 순), 나이트메어 드릴 <see cref="DrillChallengeFromZone"/>층 이상(층 순).
/// 일정은 조회 시각을 포함한 회차를 쓰고, 없으면(일정 사이·데이터가 오래됨) 조회 시각 전에 시작한 마지막 회차를 쓴다.
/// </summary>
public sealed record MagicPressureLineup(
    string AbyssName,
    IReadOnlyList<MagicPressureContent> Farming,
    IReadOnlyList<MagicPressureContent> AbyssHell,
    IReadOnlyList<DrillStage> Drill)
{
    /// <summary>도전 콘텐츠로 보여 줄 나이트메어 드릴 첫 층.</summary>
    public const int DrillChallengeFromZone = 21;

    public static MagicPressureLineup At(MagicResistanceData data, DateTimeOffset now)
    {
        var farming = new List<MagicPressureContent>();
        var hell = new List<MagicPressureContent>();
        var abyssName = "";

        if (Pick(data.AbyssSchedules, x => x.Start, x => x.End, now) is { } abyss)
        {
            abyssName = MagicResistanceData.AbyssName(abyss.Season);
            var open = data.AbyssStages.Where(x => x.Season == abyss.Season && abyss.Difficulties.Contains(x.Difficulty, StringComparer.Ordinal)).ToList();
            if (open.Where(x => x.HellStep == 0).MaxBy(x => x.Order) is { } top)
                farming.Add(new($"{abyssName} {top.Name}", top.RequiredResistance, top.Pressure));
            hell.AddRange(open.Where(x => x.HellStep > 0).OrderBy(x => x.HellStep).Select(x => new MagicPressureContent(x.Name, x.RequiredResistance, x.Pressure)));
        }

        if (Pick(data.RaidSchedules, x => x.Start, x => x.End, now) is { } raids)
            foreach (var unlock in raids.Raids)
                if (data.RaidStages.FirstOrDefault(x => x.Group == unlock.Group && x.Difficulty == unlock.Difficulty) is { } raid)
                    farming.Add(new($"{raid.GroupName} {raid.DifficultyName}", raid.RequiredResistance, raid.Pressure));

        var drill = Pick(data.DrillSeasons, x => x.Start, x => x.End, now) is { } season
            ? data.DrillStages.Where(x => x.Season == season.Season && x.Zone >= DrillChallengeFromZone).OrderBy(x => x.Zone).ToList()
            : [];

        // 같은 마도 압력이면 원래 순서(어비스 먼저, 레이드는 일정 순서)를 유지합니다.
        return new(abyssName, farming.OrderBy(x => x.Pressure).ToList(), hell, drill);
    }

    private static T? Pick<T>(IEnumerable<T> schedules, Func<T, DateTimeOffset> start, Func<T, DateTimeOffset> end, DateTimeOffset now) where T : class
    {
        var started = schedules.Where(x => start(x) <= now).ToList();
        return started.Where(x => now < end(x)).MaxBy(start) ?? started.MaxBy(start);
    }
}
