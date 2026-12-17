using DiscordBot_Molly.Commands;
using Molly.MagicResistance;

internal static class MagicResistanceTests
{
    private static readonly MagicPressureContent s_Content = new("시험", 6_000, 6_600);

    private static bool Near(double actual, double expected) => Math.Abs(actual - expected) < 1e-9;

    public static void Run()
    {
        var below = MagicResistanceCalculator.Evaluate(6_000, s_Content);
        Assert(below.OutgoingPercent < 0 && below.IncomingPercent > 0, "저항이 압력보다 낮으면 주는 피해 감소·받는 피해 증가");

        var equal = MagicResistanceCalculator.Evaluate(6_600, s_Content);
        Assert(Near(equal.OutgoingMultiplier, 1) && Near(equal.IncomingMultiplier, 1)
               && MagicResistanceCalculator.FormatPercent(equal.OutgoingPercent) == "0%"
               && MagicResistanceCalculator.FormatPercent(equal.IncomingPercent) == "0%", "저항이 압력과 같으면 양쪽 모두 0%");

        var above = MagicResistanceCalculator.Evaluate(7_000, s_Content);
        Assert(above.OutgoingPercent > 0 && Near(above.IncomingMultiplier, 1), "저항이 압력을 넘으면 주는 피해 증가·받는 피해 0%");

        Assert(Near(MagicResistanceCalculator.OutgoingMultiplier(10_600, 6_600), 1.25), "초과 저항 +4,000에서 주는 피해 +25%");
        Assert(Near(MagicResistanceCalculator.OutgoingMultiplier(14_600, 6_600), 1.375), "초과 저항 +8,000에서 주는 피해 +37.5%");
        Assert(MagicResistanceCalculator.OutgoingMultiplier(40_000, 0) < 1.5 && MagicResistanceCalculator.OutgoingMultiplier(int.MaxValue, 0) <= 1.5,
            "초과 저항이 아주 커도 주는 피해는 +50%를 넘지 않음");

        var shortBy1000 = MagicResistanceCalculator.Evaluate(5_600, s_Content);
        Assert(Near(shortBy1000.OutgoingMultiplier, 0.5) && Near(shortBy1000.IncomingMultiplier, 2),
            "저항이 압력보다 1,000 낮으면 주는 피해 −50%, 받는 피해 +100%");
        Assert(!Near(MagicResistanceCalculator.IncomingMultiplier(4_600, 6_600), 1 / MagicResistanceCalculator.OutgoingMultiplier(4_600, 6_600)),
            "받는 피해 배율은 주는 피해 배율의 역수가 아님(2,000 미달: 1+2^0.75 ≠ 4)");

        // 입력 7,200, 2026-11-21(카브락 매우 어려움 개방 전): 콘텐츠마다 한 줄
        var data = TestMagicResistance.Data;
        var embed = MagicResistanceCommand.BuildEmbed(7_200, data, TestMagicResistance.Now);
        Assert(embed.Title == "마도저항 확인 · 7,200" && string.IsNullOrEmpty(embed.Description)
               && embed.Footer!.Value.Text.StartsWith(MagicResistanceCommand.Legend + "\n", StringComparison.Ordinal),
            "제목에 천 단위 쉼표를 넣은 입력 마도저항, 이모지 설명은 메시지 아래 꼬리말 첫 줄");
        var fields = embed.Fields.Select(f => (f.Name, f.Value)).ToList();
        Assert(fields.SequenceEqual(new[]
        {
            ("💰 최고 난이도", string.Join('\n',
                "**시즌2 어비스 매우 어려움2** · ⚔️ +25.9%",
                "**에이렐 매우 어려움** · ⚔️ +23.7%",
                "**카브락 어려움** · ⚔️ +22.7%",
                "**적월의 스카스 매우 어려움** · ⚔️ +21.3%")),
            ("🔥 시즌2 어비스 지옥", string.Join('\n',
                "**지옥1** · ⚔️ +19.2%",
                "**지옥2** · ⚔️ +4.9%",
                "**지옥3** · ⚔️ −34.0% · 🩸 +68.2%",
                "⚠️ **지옥4** · ⚔️ −71.3% · 🩸 +155.4%")),
            ("🔥 나이트메어 드릴 21~30층", string.Join('\n',
                "**21층** · ⚔️ +13.4%",
                "**22층** · ⚔️ +9.4%",
                "**23층** · ⚔️ +4.9%",
                "**24층** · ⚔️ 0%",
                "**25층** · ⚔️ −34.0% · 🩸 +68.2%",
                "**26층** · ⚔️ −50.0% · 🩸 +100.0%",
                "⚠️ **27층** · ⚔️ −62.1% · 🩸 +128.7%",
                "⚠️ **28~30층** · ⚔️ −71.3% · 🩸 +155.4%")),
            ("🗓️ 열릴 예정", "**카브락 매우 어려움** · 11/23부터 · ⚔️ +19.2%"),
        }), "받는 피해 0%는 생략하고, 앞으로 레이드 일정에서 열릴 난이도는 여는 날짜(KST)와 함께 미리 계산하며, 파밍(어비스 매우 어려움2·마도저항을 확인하는 레이드의 열린 최고 난이도, 마도 압력 순)·어비스 지옥·드릴 21층 이상을 한 줄씩, 기준이 같은 연속 층은 묶음");
        Assert(embed.Footer!.Value.Text.Contains(MagicResistanceCommand.EstimateNotice) && embed.Footer.Value.Text.Contains(MagicResistanceCommand.PartyNotice),
            "미달 항목이 있으면 추정식 안내와 파티장 동반 입장 예외를 함께 안내");
        Assert(!fields[1].Value.Split('\n')[2].Contains("⚠️"), "지옥3 필요 마도저항 7,200과 같으면 미달이 아님");
        Assert(!embed.Fields.Any(f => f.Value.Contains("화이트 서큐버스")), "마도저항을 확인하지 않는 레이드는 보여주지 않음");

        var next = MagicResistanceCommand.BuildEmbed(7_200, data, DateTimeOffset.Parse("2026-11-23T06:00:00+09:00"));
        Assert(next.Fields[0].Value.Split('\n').Last() == "**카브락 매우 어려움** · ⚔️ +19.2%" && !next.Fields[0].Value.Contains("카브락 어려움"),
            "레이드 일정에서 매우 어려움이 열리면 그 난이도로 바꿔 보여줌");

        var hell4 = MagicPressureLineup.At(data, TestMagicResistance.Now).AbyssHell.SelectMany(x => x.Stages).Single(c => c.Name == "지옥4");
        Assert(MagicResistanceCalculator.Evaluate(8_499, hell4).BelowRequirement
               && !MagicResistanceCalculator.Evaluate(8_500, hell4).BelowRequirement
               && !MagicResistanceCalculator.Evaluate(8_501, hell4).BelowRequirement, "필요 저항 미만만 미달, 같거나 초과면 미달 아님");
        var full = MagicResistanceCommand.BuildEmbed(9_000, data, TestMagicResistance.Now);
        Assert(full.Fields.All(f => !f.Value.Contains("⚠️")) && !full.Footer!.Value.Text.Contains(MagicResistanceCommand.PartyNotice),
            "모든 기준을 충족하면 미달 표시와 파티장 예외 안내를 붙이지 않음");

        var zero = MagicResistanceCommand.BuildEmbed(0, data, TestMagicResistance.Now);
        Assert(zero.Title == "마도저항 확인 · 0" && zero.Fields.Length == 4
               && zero.Fields.Select(f => f.Value.Split('\n')).All(lines => lines.All(l => l.StartsWith("⚠️ ", StringComparison.Ordinal)))
               && zero.Fields[1].Value.Split('\n')[0] == "⚠️ **지옥1** · ⚔️ −95.3% · 🩸 +303.8%", "입력 0에서도 오류 없이 계산");

        var empty = MagicResistanceCommand.BuildEmbed(7_200, new MagicPressureLineup([], [], [], []));
        Assert(empty.Fields.Length == 0 && empty.Description == MagicResistanceCommand.NoContent, "보여줄 콘텐츠가 없으면 안내 문구");

        Assert(MagicResistanceCalculator.FormatPercent(-0.04) == "0%" && MagicResistanceCalculator.FormatPercent(0.04) == "0%"
               && MagicResistanceCalculator.FormatPercent(-0.0) == "0%", "반올림 결과가 0이면 음수 0 없이 0%");
        Assert(MagicResistanceCalculator.FormatPercent(-0.05) == "−0.1%" && MagicResistanceCalculator.FormatPercent(12.345) == "+12.3%",
            "소수점 한 자리 반올림과 증감 부호 표기");
        var calm = MagicResistanceCommand.BuildEmbed(4_400, data, TestMagicResistance.Now);
        Assert(calm.Fields[1].Value.Split('\n')[0] == "**지옥1** · ⚔️ 0%", "압력과 같은 난이도는 주는 피해 0%로 표시하고 받는 피해 0%는 생략");

        var hell5 = data with
        {
            AbyssStages = [.. data.AbyssStages, new AbyssStage(3, 2, "Hell_5", "지옥5", 204, 5, 9_500, 10_000)],
            AbyssSchedules = [.. data.AbyssSchedules.Select(x => x with { Open = [.. x.Open, new AbyssOpen(2, "Hell_5")] })],
        };
        Assert(MagicResistanceCommand.BuildEmbed(7_200, hell5, TestMagicResistance.Now).Fields[1].Value.Split('\n').Last() == "⚠️ **지옥5** · ⚔️ −85.6% · 🩸 +216.5%",
            "게임 데이터에 새 지옥 난이도가 열리면 코드 수정 없이 함께 비교");
        var unopened = data with { AbyssStages = [.. data.AbyssStages, new AbyssStage(3, 2, "Hell_5", "지옥5", 204, 5, 9_500, 10_000)] };
        Assert(!MagicResistanceCommand.BuildEmbed(7_200, unopened, TestMagicResistance.Now).Fields[1].Value.Contains("지옥5"),
            "클라이언트 데이터에 미리 들어온 난이도는 일정에서 열리기 전까지 보여주지 않음");

        // 2026-12-21~: 시즌2 어비스는 지옥이 끝나고 매우 어려움2까지, 시즌3 어비스는 입문·어려움부터. 2027-01-18~ 시즌3 어비스 지옥1.
        var newArea = data with
        {
            AbyssStages = [.. data.AbyssStages,
                new AbyssStage(3, 3, "Normal", "입문", 11, 0, 1_500, 2_500), new AbyssStage(3, 3, "Hard", "어려움", 12, 0, 2_200, 3_200),
                new AbyssStage(3, 3, "Hell_1", "지옥1", 200, 1, 6_200, 7_200)],
            AbyssSchedules = [.. data.AbyssSchedules,
                new AbyssSchedule(DateTimeOffset.Parse("2026-12-21T06:00:00+09:00"), DateTimeOffset.Parse("2027-01-18T06:00:00+09:00"), 3,
                    [.. TestMagicResistance.Open(2, "Normal", "Hard", "VeryHard", "VeryHard_2"), .. TestMagicResistance.Open(3, "Normal", "Hard")]),
                new AbyssSchedule(DateTimeOffset.Parse("2027-01-18T06:00:00+09:00"), DateTimeOffset.Parse("2027-01-25T06:00:00+09:00"), 3,
                    [.. TestMagicResistance.Open(2, "Normal", "Hard", "VeryHard", "VeryHard_2"), .. TestMagicResistance.Open(3, "Normal", "Hard", "VeryHard", "Hell_1")])],
        };
        var launch = MagicResistanceCommand.BuildEmbed(9_400, newArea, DateTimeOffset.Parse("2026-12-21T07:00:00+09:00"));
        Assert(launch.Fields[0].Name == "💰 최고 난이도" && launch.Fields.All(f => !f.Name.Contains("어비스"))
               && launch.Fields[0].Value.Split('\n').Take(2).SequenceEqual(["**시즌2 어비스 매우 어려움2** · ⚔️ +33.5%", "**시즌3 어비스 어려움** · ⚔️ +32.9%"]),
            "어비스 시즌 번호마다 지옥 밖 최고 난이도를 파밍으로 보여주고, 지옥이 끝난 구역의 지옥은 뺌");
        Assert(launch.Fields.Single(f => f.Name == "🗓️ 열릴 예정").Value == "**시즌3 어비스 지옥1** · 1/18부터 · ⚔️ +15.8%",
            "앞으로 열릴 어비스 시즌 번호 지옥은 '{묶음 이름} 지옥N'으로 여는 날짜와 함께 미리 보여줌");
        var ended = MagicResistanceCommand.BuildEmbed(9_400, data, DateTimeOffset.Parse("2026-11-30T06:00:00+09:00"));
        Assert(ended.Fields.All(f => !f.Value.Contains("어비스") && !f.Value.Contains("카브락") && !f.Name.Contains("어비스")),
            "어비스·레이드 일정이 끝나면 종료 시각 이후에는 보여주지 않음(마지막 회차로 대신하지 않음)");
        var hellOpen = MagicResistanceCommand.BuildEmbed(9_400, newArea, DateTimeOffset.Parse("2027-01-18T07:00:00+09:00"));
        Assert(hellOpen.Fields.Any(f => f.Name == "🔥 시즌3 어비스 지옥" && f.Value == "**지옥1** · ⚔️ +15.8%")
               && hellOpen.Fields.All(f => f.Name != "🔥 시즌2 어비스 지옥" && f.Name != "🗓️ 열릴 예정"),
            "어비스 시즌 번호별 지옥은 '🔥 {묶음 이름} 지옥' 필드로 따로 보여주고, 열린 뒤에는 예정에서 빠짐");
        var many = Enumerable.Range(1, 40).Select(i => $"**아주 긴 이름의 레이드 매우 어려움 {i}** · 12/21부터 · ⚔️ +21.8%").ToList();
        var fitted = MagicResistanceCommand.FitField(many);
        Assert(fitted.Length <= 1024 && fitted.EndsWith("개", StringComparison.Ordinal) && fitted.Contains("\n…외 "),
            "예정이 많아 필드 1024자를 넘으면 뒤쪽 줄을 빼고 '…외 N개'로 줄임");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
}
