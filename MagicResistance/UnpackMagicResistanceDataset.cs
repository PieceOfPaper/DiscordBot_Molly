using System.Globalization;
using System.Text.Json;
using Molly.Unpack;

namespace Molly.MagicResistance;

/// <summary>
/// 게임 데이터 저장소의 시트로 마도저항 기준값을 만듭니다(관계는 저장소 Docs/SheetRelations.md).
/// 마도 압력(ArcanePressure)이 있는 시트는 AbyssDungeon·Raid·BreakthroughDungeon뿐입니다(2026-11-21 기준, Dungeon·Battlefield는 모두 0).
/// - 어비스: AbyssDungeon의 RequiredArcaneResistance(필요 마도저항)·ArcanePressure(마도 압력), AbyssDungeonGroup.Season으로 시즌,
///   AbyssDungeonDifficulty의 Raw·HellStep·DisplayName으로 난이도 순서·지옥 단계·이름을 정합니다. 던전 그룹은 공식 시즌 번호(AbyssDungeonGroup.SeasonNumber)로
///   묶어 '시즌N 어비스'로 담습니다. 열린 시즌·난이도는 AbyssDungeonSchedule(ActiveDungeons[].DungeonGroup·ActiveDifficulties)로 정합니다.
/// - 레이드: Raid의 기준값, RaidGroup·RaidDifficulty의 DisplayName. 열린 레이드와 가장 높은 난이도는 RaidSchedule(ActiveRaids[].UnlockedRaidDifficulty)로 정합니다.
/// - 나이트메어 드릴: BreakthroughDungeon의 층(Zone)별 기준값, 시즌 기간은 BreakthroughDungeonSeason.Schedule.
/// - 혹한 장비: Equipment에서 이름이 '혹한의 '로 시작하는 장비의 EquipmentArcaneResistance를 따라가
///   EquipmentArcaneResistance의 MinValue(최초 수치)·MaxValue(최대 수치)를 부위별로 담습니다.
/// </summary>
public sealed class UnpackMagicResistanceDataset : IUnpackDataset<MagicResistanceData>
{
    public const string HokhanPrefix = "혹한의 ";
    private const string AbyssSeasonPrefix = "Abyss_Season_";
    private static readonly TimeSpan s_Kst = TimeSpan.FromHours(9);

    public string Name => "마도저항";
    public string CacheName => "magic-resistance";

    public async Task<MagicResistanceData> BuildAsync(UnpackSheetFetcher sheets, CancellationToken ct)
    {
        var (abyssStages, abyssSchedules) = await ReadAbyssAsync(sheets, ct);
        var (raidStages, raidSchedules) = await ReadRaidAsync(sheets, ct);
        var (drillStages, drillSeasons) = await ReadDrillAsync(sheets, ct);
        var hokhan = await ReadHokhanAsync(sheets, ct);
        return new MagicResistanceData(abyssStages, abyssSchedules, raidStages, raidSchedules, drillStages, drillSeasons, hokhan);
    }

    private static int? AbyssSeason(string text) =>
        text.StartsWith(AbyssSeasonPrefix, StringComparison.Ordinal) &&
        int.TryParse(text.AsSpan(AbyssSeasonPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var season)
            ? season
            : null;

    private static (int Required, int Pressure) Values(JsonElement row) =>
        ((int)(UnpackSheets.Number(row, "RequiredArcaneResistance") ?? 0), (int)(UnpackSheets.Number(row, "ArcanePressure") ?? 0));

    /// <summary>일정 값 <c>{"Item1": "KST"|"UTC", "Item2": 시작, "Item3": 끝}</c>을 읽습니다.</summary>
    private static (DateTimeOffset Start, DateTimeOffset End) Period(JsonElement row, string field, string owner)
    {
        if (!row.TryGetProperty(field, out var period) || period.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"{owner}의 {field} 기간이 없습니다.");
        var offset = UnpackSheets.Text(period, "Item1") switch
        {
            "KST" => s_Kst,
            "UTC" => TimeSpan.Zero,
            var zone => throw new InvalidDataException($"{owner}의 기간 시간대 '{zone}'를 알 수 없습니다."),
        };
        DateTimeOffset Parse(string item) =>
            DateTime.TryParseExact(UnpackSheets.Text(period, item), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? new DateTimeOffset(time, offset).ToUniversalTime()
                : throw new InvalidDataException($"{owner}의 기간 '{UnpackSheets.Text(period, item)}'을 읽지 못했습니다.");
        var (start, end) = (Parse("Item2"), Parse("Item3"));
        if (end <= start) throw new InvalidDataException($"{owner}의 기간 끝이 시작보다 이릅니다.");
        return (start, end);
    }

    private static async Task<(IReadOnlyList<AbyssStage>, IReadOnlyList<AbyssSchedule>)> ReadAbyssAsync(UnpackSheetFetcher sheets, CancellationToken ct)
    {
        // 던전 그룹의 데이터 시즌(Abyss_Season_N)과 공식 시즌 번호(SeasonNumber, 없으면 -1 → 0).
        // 예: 허상의 정박지 등은 Abyss_Season_03·SeasonNumber 2, 해저에 버려진 신전 등은 Abyss_Season_03·SeasonNumber 3.
        var seasons = new Dictionary<string, int>(StringComparer.Ordinal);
        var seasonNumbers = new Dictionary<string, int>(StringComparer.Ordinal);
        using (var group = await sheets("AbyssDungeonGroup", ct))
        {
            foreach (var row in UnpackSheets.Rows(group))
                if (UnpackSheets.Reference(row, "Id") is { } id && AbyssSeason(UnpackSheets.Text(row, "Season")) is { } season)
                {
                    seasons[id] = season;
                    seasonNumbers[id] = Math.Max(0, (int)(UnpackSheets.Number(row, "SeasonNumber") ?? 0));
                }
        }

        var difficulties = new Dictionary<string, (int Order, int HellStep, string Name)>(StringComparer.Ordinal);
        using (var difficulty = await sheets("AbyssDungeonDifficulty", ct))
        {
            foreach (var row in UnpackSheets.Rows(difficulty))
            {
                if (UnpackSheets.Reference(row, "Id") is not { } id) continue;
                var step = (int)(UnpackSheets.Number(row, "HellStep") ?? 0);
                var name = UnpackSheets.Text(row, "DisplayName").Trim();
                difficulties[id] = ((int)(UnpackSheets.Number(row, "Raw") ?? 0), step, name.Length > 0 ? name : step > 0 ? $"지옥{step}" : id);
            }
        }

        // 던전 그룹별 난이도 기준값(시트 순서 유지). 같은 그룹의 파티·솔로 행은 먼저 나온 값을 씁니다.
        var profiles = new Dictionary<string, Dictionary<string, (int Required, int Pressure)>>(StringComparer.Ordinal);
        var groupOrder = new List<string>();
        using (var dungeon = await sheets("AbyssDungeon", ct))
        {
            foreach (var row in UnpackSheets.Rows(dungeon))
            {
                if (UnpackSheets.Reference(row, "Difficulty") is not { } difficultyId || !difficulties.ContainsKey(difficultyId) ||
                    UnpackSheets.Reference(row, "Group") is not { } groupId || !seasons.ContainsKey(groupId))
                    continue;
                var (required, pressure) = Values(row);
                if (required <= 0 && pressure <= 0) continue;
                if (!profiles.TryGetValue(groupId, out var profile))
                {
                    profiles[groupId] = profile = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
                    groupOrder.Add(groupId);
                }
                profile.TryAdd(difficultyId, (required, pressure));
            }
        }

        // 공식 시즌 번호(AbyssDungeonGroup.SeasonNumber)가 같은 던전 그룹끼리 한 어비스로 묶습니다. 같은 난이도의 값이 그룹마다 다르면
        // 시트에서 먼저 나온 그룹의 값을 씁니다.
        var stages = new List<AbyssStage>();
        foreach (var same in groupOrder.GroupBy(x => (Season: seasons[x], SeasonNumber: seasonNumbers[x])))
        {
            var merged = new Dictionary<string, (int Required, int Pressure)>(StringComparer.Ordinal);
            foreach (var groupId in same)
                foreach (var (difficultyId, value) in profiles[groupId]) merged.TryAdd(difficultyId, value);
            stages.AddRange(merged.Select(x => new AbyssStage(same.Key.Season, same.Key.SeasonNumber, x.Key, difficulties[x.Key].Name, difficulties[x.Key].Order,
                difficulties[x.Key].HellStep, x.Value.Required, x.Value.Pressure)));
        }
        if (!stages.Any(x => x.HellStep > 0))
            throw new InvalidDataException("AbyssDungeon 시트에 마도저항 기준이 있는 지옥 난이도가 없습니다.");
        if (stages.Any(x => x.RequiredResistance < 0 || x.Pressure <= 0))
            throw new InvalidDataException("어비스 마도 압력이 비어 있는 난이도가 있습니다.");

        var schedules = new List<AbyssSchedule>();
        using (var schedule = await sheets("AbyssDungeonSchedule", ct))
        {
            foreach (var row in UnpackSheets.Rows(schedule))
            {
                var id = UnpackSheets.Reference(row, "Id") ?? "";
                if (AbyssSeason(UnpackSheets.Text(row, "Season")) is not { } season) continue;
                var (start, end) = Period(row, "Time", id);
                var open = new SortedSet<AbyssOpen>(Comparer<AbyssOpen>.Create((a, b) =>
                    a.SeasonNumber != b.SeasonNumber ? a.SeasonNumber.CompareTo(b.SeasonNumber) : string.CompareOrdinal(a.Difficulty, b.Difficulty)));
                if (row.TryGetProperty("ActiveDungeons", out var dungeons) && dungeons.ValueKind == JsonValueKind.Array)
                    foreach (var active in dungeons.EnumerateArray())
                    {
                        // 기준값이 없는 던전 그룹(예전 시즌)은 마도저항을 확인하지 않으므로 넘어갑니다.
                        if (UnpackSheets.Reference(active, "DungeonGroup") is not { } groupId || !profiles.ContainsKey(groupId)) continue;
                        foreach (var name in UnpackSheets.Text(active, "ActiveDifficulties").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                            open.Add(new AbyssOpen(seasonNumbers[groupId], name));
                    }
                schedules.Add(new AbyssSchedule(start, end, season, open.ToArray()));
            }
        }
        if (schedules.Count == 0) throw new InvalidDataException("AbyssDungeonSchedule 시트에 어비스 일정이 없습니다.");
        return (stages.OrderBy(x => x.Season).ThenBy(x => x.SeasonNumber).ThenBy(x => x.Order).ToArray(), schedules.OrderBy(x => x.Start).ToArray());
    }

    private static async Task<(IReadOnlyList<RaidStage>, IReadOnlyList<RaidSchedule>)> ReadRaidAsync(UnpackSheetFetcher sheets, CancellationToken ct)
    {
        var groups = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var group = await sheets("RaidGroup", ct))
        {
            foreach (var row in UnpackSheets.Rows(group))
                if (UnpackSheets.Reference(row, "Id") is { } id)
                    groups[id] = UnpackSheets.Text(row, "DisplayName").Trim() is { Length: > 0 } name ? name : id;
        }
        var difficulties = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var difficulty = await sheets("RaidDifficulty", ct))
        {
            foreach (var row in UnpackSheets.Rows(difficulty))
                if (UnpackSheets.Reference(row, "Id") is { } id)
                    difficulties[id] = UnpackSheets.Text(row, "DisplayName").Trim() is { Length: > 0 } name ? name : id;
        }

        // (그룹, 난이도) → 기준값. 파티·솔로 행이 함께 있으면 파티 행을 씁니다.
        var stages = new Dictionary<(string Group, string Difficulty), (RaidStage Stage, bool Party)>();
        using (var raid = await sheets("Raid", ct))
        {
            foreach (var row in UnpackSheets.Rows(raid))
            {
                if (UnpackSheets.Reference(row, "RaidGroup") is not { } groupId || UnpackSheets.Reference(row, "RaidDifficulty") is not { } difficultyId) continue;
                var (required, pressure) = Values(row);
                if (pressure <= 0) continue;
                if (!groups.TryGetValue(groupId, out var groupName) || !difficulties.TryGetValue(difficultyId, out var difficultyName))
                    throw new InvalidDataException($"레이드 {UnpackSheets.Reference(row, "Id")}의 그룹·난이도를 찾지 못했습니다({groupId}, {difficultyId}).");
                var party = UnpackSheets.Text(row, "PlayMode") != "Solo";
                if (stages.TryGetValue((groupId, difficultyId), out var existing) && (existing.Party || !party)) continue;
                stages[(groupId, difficultyId)] = (new RaidStage(groupId, groupName, difficultyId, difficultyName, Math.Max(required, 0), pressure), party);
            }
        }

        var schedules = new List<RaidSchedule>();
        using (var schedule = await sheets("RaidSchedule", ct))
        {
            foreach (var row in UnpackSheets.Rows(schedule))
            {
                var id = UnpackSheets.Reference(row, "Id") ?? "";
                var (start, end) = Period(row, "Time", id);
                var raids = new List<RaidUnlock>();
                if (row.TryGetProperty("ActiveRaids", out var active) && active.ValueKind == JsonValueKind.Array)
                    foreach (var item in active.EnumerateArray())
                        if (UnpackSheets.Reference(item, "RaidGroup") is { } groupId && UnpackSheets.Reference(item, "UnlockedRaidDifficulty") is { } difficultyId &&
                            raids.All(x => x.Group != groupId))
                            raids.Add(new RaidUnlock(groupId, difficultyId));
                schedules.Add(new RaidSchedule(start, end, raids));
            }
        }
        if (schedules.Count == 0) throw new InvalidDataException("RaidSchedule 시트에 레이드 일정이 없습니다.");
        return (stages.Values.Select(x => x.Stage).ToArray(), schedules.OrderBy(x => x.Start).ToArray());
    }

    private static async Task<(IReadOnlyList<DrillStage>, IReadOnlyList<DrillSeason>)> ReadDrillAsync(UnpackSheetFetcher sheets, CancellationToken ct)
    {
        var seasons = new List<DrillSeason>();
        using (var season = await sheets("BreakthroughDungeonSeason", ct))
        {
            foreach (var row in UnpackSheets.Rows(season))
                if (UnpackSheets.Reference(row, "Id") is { } id)
                {
                    var (start, end) = Period(row, "Schedule", id);
                    seasons.Add(new DrillSeason(id, start, end));
                }
        }
        if (seasons.Count == 0) throw new InvalidDataException("BreakthroughDungeonSeason 시트에 나이트메어 드릴 시즌이 없습니다.");

        var stages = new Dictionary<(string Season, int Zone), DrillStage>();
        using (var dungeon = await sheets("BreakthroughDungeon", ct))
        {
            foreach (var row in UnpackSheets.Rows(dungeon))
            {
                if (UnpackSheets.Reference(row, "BreakthroughDungeonSeason") is not { } season || UnpackSheets.Number(row, "Zone") is not { } zone || zone <= 0) continue;
                var (required, pressure) = Values(row);
                if (pressure <= 0) continue;
                var stage = new DrillStage(season, (int)zone, UnpackSheets.Text(row, "DisplayName").Trim(), Math.Max(required, 0), pressure);
                if (!stages.TryAdd((season, stage.Zone), stage))
                    throw new InvalidDataException($"나이트메어 드릴 {season} {stage.Zone}층이 두 번 있습니다.");
            }
        }
        return (stages.Values.OrderBy(x => x.Season, StringComparer.Ordinal).ThenBy(x => x.Zone).ToArray(), seasons.OrderBy(x => x.Start).ToArray());
    }


    private static async Task<IReadOnlyDictionary<ArcaneEquipmentPart, EquipmentResistanceRange>> ReadHokhanAsync(UnpackSheetFetcher sheets, CancellationToken ct)
    {
        var references = new Dictionary<ArcaneEquipmentPart, (string Resistance, string Equipment)>();
        using (var equipment = await sheets("Equipment", ct))
        {
            foreach (var row in UnpackSheets.Rows(equipment))
            {
                if (!UnpackSheets.Text(row, "DisplayName").StartsWith(HokhanPrefix, StringComparison.Ordinal)) continue;
                if (PartOf(UnpackSheets.Text(row, "EquipmentType")) is not { } part) continue;
                var id = UnpackSheets.Reference(row, "Id") ?? "";
                if (UnpackSheets.Reference(row, "EquipmentArcaneResistance") is not { } resistance)
                    throw new InvalidDataException($"혹한 장비 {id}에 마도저항 정보가 없습니다.");
                if (references.TryGetValue(part, out var existing))
                {
                    if (existing.Resistance != resistance)
                        throw new InvalidDataException($"혹한 {part} 장비의 마도저항 기준이 서로 다릅니다({existing.Equipment} {existing.Resistance}, {id} {resistance}).");
                }
                else references[part] = (resistance, id);
            }
        }
        foreach (var part in Enum.GetValues<ArcaneEquipmentPart>())
            if (!references.ContainsKey(part)) throw new InvalidDataException($"혹한 {part} 장비를 Equipment 시트에서 찾지 못했습니다.");

        var ranges = new Dictionary<string, EquipmentResistanceRange>(StringComparer.Ordinal);
        var wanted = references.Values.Select(x => x.Resistance).ToHashSet(StringComparer.Ordinal);
        using (var resistance = await sheets("EquipmentArcaneResistance", ct))
        {
            foreach (var row in UnpackSheets.Rows(resistance))
                if (UnpackSheets.Reference(row, "Id") is { } id && wanted.Contains(id))
                    ranges[id] = new EquipmentResistanceRange((int)(UnpackSheets.Number(row, "MinValue") ?? 0), (int)(UnpackSheets.Number(row, "MaxValue") ?? 0));
        }

        var result = new Dictionary<ArcaneEquipmentPart, EquipmentResistanceRange>();
        foreach (var (part, reference) in references)
        {
            if (!ranges.TryGetValue(reference.Resistance, out var range))
                throw new InvalidDataException($"EquipmentArcaneResistance 시트에 {reference.Resistance}가 없습니다.");
            if (range.Initial <= 0 || range.Max < range.Initial)
                throw new InvalidDataException($"{reference.Resistance}의 마도저항 범위가 올바르지 않습니다({range.Initial}~{range.Max}).");
            result[part] = range;
        }
        return result;
    }

    // Equipment.EquipmentType → 마도저항 부위 묶음. 그 밖의 종류(엠블럼 등)는 담지 않습니다.
    private static ArcaneEquipmentPart? PartOf(string equipmentType) => equipmentType switch
    {
        "Weapon" => ArcaneEquipmentPart.Weapon,
        "Hat" or "Top" or "Bottom" or "Gloves" or "Shoes" => ArcaneEquipmentPart.Armor,
        "Accessory" => ArcaneEquipmentPart.Necklace,
        "Ring" => ArcaneEquipmentPart.Ring,
        _ => null,
    };

    public void Write(Utf8JsonWriter writer, MagicResistanceData data)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("abyssStages");
        foreach (var x in data.AbyssStages)
        {
            writer.WriteStartObject();
            writer.WriteNumber("season", x.Season);
            writer.WriteNumber("seasonNumber", x.SeasonNumber);
            writer.WriteString("difficulty", x.Difficulty);
            writer.WriteString("name", x.Name);
            writer.WriteNumber("order", x.Order);
            writer.WriteNumber("hellStep", x.HellStep);
            writer.WriteNumber("required", x.RequiredResistance);
            writer.WriteNumber("pressure", x.Pressure);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("abyssSchedules");
        foreach (var x in data.AbyssSchedules)
        {
            writer.WriteStartObject();
            WritePeriod(writer, x.Start, x.End);
            writer.WriteNumber("season", x.Season);
            writer.WriteStartArray("open");
            foreach (var d in x.Open)
            {
                writer.WriteStartObject();
                writer.WriteNumber("seasonNumber", d.SeasonNumber);
                writer.WriteString("difficulty", d.Difficulty);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("raidStages");
        foreach (var x in data.RaidStages)
        {
            writer.WriteStartObject();
            writer.WriteString("group", x.Group);
            writer.WriteString("groupName", x.GroupName);
            writer.WriteString("difficulty", x.Difficulty);
            writer.WriteString("difficultyName", x.DifficultyName);
            writer.WriteNumber("required", x.RequiredResistance);
            writer.WriteNumber("pressure", x.Pressure);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("raidSchedules");
        foreach (var x in data.RaidSchedules)
        {
            writer.WriteStartObject();
            WritePeriod(writer, x.Start, x.End);
            writer.WriteStartArray("raids");
            foreach (var r in x.Raids)
            {
                writer.WriteStartObject();
                writer.WriteString("group", r.Group);
                writer.WriteString("difficulty", r.Difficulty);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("drillStages");
        foreach (var x in data.DrillStages)
        {
            writer.WriteStartObject();
            writer.WriteString("season", x.Season);
            writer.WriteNumber("zone", x.Zone);
            writer.WriteString("name", x.Name);
            writer.WriteNumber("required", x.RequiredResistance);
            writer.WriteNumber("pressure", x.Pressure);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("drillSeasons");
        foreach (var x in data.DrillSeasons)
        {
            writer.WriteStartObject();
            writer.WriteString("season", x.Season);
            WritePeriod(writer, x.Start, x.End);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartObject("hokhan");
        foreach (var (part, range) in data.HokhanEquipment.OrderBy(x => x.Key))
        {
            writer.WriteStartObject(part.ToString());
            writer.WriteNumber("initial", range.Initial);
            writer.WriteNumber("max", range.Max);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    private static void WritePeriod(Utf8JsonWriter writer, DateTimeOffset start, DateTimeOffset end)
    {
        writer.WriteString("start", start);
        writer.WriteString("end", end);
    }

    public MagicResistanceData Read(JsonElement data)
    {
        // 예전 캐시(지옥 난이도만 담던 형식, 시즌 번호가 없던 형식, 해연 장비 형식)는 GetProperty가 실패하고, 보관소가 캐시를 버리고 새로 만듭니다.
        static string S(JsonElement x, string name) => x.GetProperty(name).GetString()!;
        static int I(JsonElement x, string name) => x.GetProperty(name).GetInt32();
        static DateTimeOffset T(JsonElement x, string name) => x.GetProperty(name).GetDateTimeOffset();
        IReadOnlyList<TItem> List<TItem>(string name, Func<JsonElement, TItem> read) => data.GetProperty(name).EnumerateArray().Select(read).ToArray();

        var abyssStages = List("abyssStages", x => new AbyssStage(I(x, "season"), I(x, "seasonNumber"), S(x, "difficulty"), S(x, "name"), I(x, "order"), I(x, "hellStep"), I(x, "required"), I(x, "pressure")));
        var abyssSchedules = List("abyssSchedules", x => new AbyssSchedule(T(x, "start"), T(x, "end"), I(x, "season"),
            x.GetProperty("open").EnumerateArray().Select(d => new AbyssOpen(I(d, "seasonNumber"), S(d, "difficulty"))).ToArray()));
        var raidStages = List("raidStages", x => new RaidStage(S(x, "group"), S(x, "groupName"), S(x, "difficulty"), S(x, "difficultyName"), I(x, "required"), I(x, "pressure")));
        var raidSchedules = List("raidSchedules", x => new RaidSchedule(T(x, "start"), T(x, "end"),
            x.GetProperty("raids").EnumerateArray().Select(r => new RaidUnlock(S(r, "group"), S(r, "difficulty"))).ToArray()));
        var drillStages = List("drillStages", x => new DrillStage(S(x, "season"), I(x, "zone"), S(x, "name"), I(x, "required"), I(x, "pressure")));
        var drillSeasons = List("drillSeasons", x => new DrillSeason(S(x, "season"), T(x, "start"), T(x, "end")));
        var hokhan = data.GetProperty("hokhan").EnumerateObject().ToDictionary(
            x => Enum.Parse<ArcaneEquipmentPart>(x.Name),
            x => new EquipmentResistanceRange(x.Value.GetProperty("initial").GetInt32(), x.Value.GetProperty("max").GetInt32()));
        if (!abyssStages.Any(x => x.HellStep > 0) || abyssSchedules.Count == 0) throw new InvalidDataException("캐시에 어비스 마도저항 기준이 없습니다.");
        if (raidSchedules.Count == 0 || drillSeasons.Count == 0) throw new InvalidDataException("캐시에 레이드·나이트메어 드릴 일정이 없습니다.");
        if (Enum.GetValues<ArcaneEquipmentPart>().Any(x => !hokhan.ContainsKey(x))) throw new InvalidDataException("캐시에 혹한 장비 마도저항이 빠져 있습니다.");
        return new MagicResistanceData(abyssStages, abyssSchedules, raidStages, raidSchedules, drillStages, drillSeasons, hokhan);
    }

    public string Describe(MagicResistanceData data)
    {
        var now = MagicPressureLineup.At(data, DateTimeOffset.UtcNow);
        return $"지금 파밍 {now.Farming.Count}개({string.Join(", ", now.Farming.Select(x => x.Name))}), " +
               string.Concat(now.AbyssHell.Select(x => $"{x.AbyssName} 지옥 {x.Stages.Count}단계, ")) +
               $"나이트메어 드릴 {now.Drill.Count}층, 혹한 장비 " +
               string.Join(" · ", data.HokhanEquipment.OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Value.Initial}~{x.Value.Max}"));
    }
}
