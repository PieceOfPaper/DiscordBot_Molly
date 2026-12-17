namespace Molly.MagicResistance;

/// <summary>마도저항을 확인할 콘텐츠 한 단계. 필요 마도저항은 입장 조건, 마도 압력은 피해 증감 계산 기준이다.</summary>
public sealed record MagicPressureContent(string Name, int RequiredResistance, int Pressure);

/// <summary>게임 데이터 EquipmentArcaneResistance의 부위 묶음(무기·방어구·목걸이·반지).</summary>
public enum ArcaneEquipmentPart { Weapon, Armor, Necklace, Ring }

/// <summary>장비 하나의 마도저항 범위. Initial은 최초 수치, Max는 감정·성능주입으로 오를 수 있는 최대 수치다.</summary>
public sealed record EquipmentResistanceRange(int Initial, int Max);

/// <summary>
/// 어비스 하나의 난이도 기준값(AbyssDungeon). Season은 데이터 시즌(Abyss_Season_N), SeasonNumber는 던전 그룹의 공식 시즌 번호
/// (AbyssDungeonGroup.SeasonNumber, 없으면 0)다. Order는 AbyssDungeonDifficulty.Raw, HellStep이 0이면 지옥이 아닌 난이도다.
/// </summary>
public sealed record AbyssStage(int Season, int SeasonNumber, string Difficulty, string Name, int Order, int HellStep, int RequiredResistance, int Pressure);

/// <summary>어비스 일정 한 회차에 열린 시즌 번호별 난이도 하나.</summary>
public sealed record AbyssOpen(int SeasonNumber, string Difficulty);

/// <summary>어비스 일정 한 회차(AbyssDungeonSchedule). Open은 그 회차에 열린 시즌 번호별 난이도(던전 그룹 합집합)다.</summary>
public sealed record AbyssSchedule(DateTimeOffset Start, DateTimeOffset End, int Season, IReadOnlyList<AbyssOpen> Open);

/// <summary>레이드 한 난이도의 기준값(Raid). 파티·솔로 행은 하나로 합친다(값이 다르면 파티 행).</summary>
public sealed record RaidStage(string Group, string GroupName, string Difficulty, string DifficultyName, int RequiredResistance, int Pressure);

/// <summary>레이드 일정에서 열린 레이드 하나. Difficulty는 그 레이드에서 열린 가장 높은 난이도(RaidSchedule.UnlockedRaidDifficulty)다.</summary>
public sealed record RaidUnlock(string Group, string Difficulty);

/// <summary>레이드 일정 한 회차(RaidSchedule).</summary>
public sealed record RaidSchedule(DateTimeOffset Start, DateTimeOffset End, IReadOnlyList<RaidUnlock> Raids);

/// <summary>나이트메어 드릴(BreakthroughDungeon) 한 층의 기준값.</summary>
public sealed record DrillStage(string Season, int Zone, string Name, int RequiredResistance, int Pressure);

/// <summary>나이트메어 드릴 시즌 기간(BreakthroughDungeonSeason.Schedule).</summary>
public sealed record DrillSeason(string Season, DateTimeOffset Start, DateTimeOffset End);

/// <summary>
/// 게임 데이터 저장소에서 만든 마도저항 기준값(<see cref="UnpackMagicResistanceDataset"/>).
/// 어떤 난이도가 열려 있는지는 일정 시트로 조회 시각에 정한다(<see cref="MagicPressureLineup"/>).
/// </summary>
/// <param name="AbyssStages">마도 압력이 있는 어비스 난이도 기준값(시즌별).</param>
/// <param name="AbyssSchedules">어비스 일정.</param>
/// <param name="RaidStages">마도 압력이 있는 레이드 난이도 기준값.</param>
/// <param name="RaidSchedules">레이드 일정.</param>
/// <param name="DrillStages">마도 압력이 있는 나이트메어 드릴 층 기준값(시즌별).</param>
/// <param name="DrillSeasons">나이트메어 드릴 시즌 기간.</param>
/// <param name="HokhanEquipment">혹한 장비 부위별 마도저항 범위.</param>
public sealed record MagicResistanceData(
    IReadOnlyList<AbyssStage> AbyssStages,
    IReadOnlyList<AbyssSchedule> AbyssSchedules,
    IReadOnlyList<RaidStage> RaidStages,
    IReadOnlyList<RaidSchedule> RaidSchedules,
    IReadOnlyList<DrillStage> DrillStages,
    IReadOnlyList<DrillSeason> DrillSeasons,
    IReadOnlyDictionary<ArcaneEquipmentPart, EquipmentResistanceRange> HokhanEquipment)
{
    /// <summary>어비스의 표시 이름. 공식 시즌 번호(AbyssDungeonGroup.SeasonNumber)로 '시즌2 어비스'처럼 부르고, 번호가 없으면 '어비스'다.</summary>
    public static string AbyssName(int seasonNumber) => seasonNumber > 0 ? $"시즌{seasonNumber} 어비스" : "어비스";
}
