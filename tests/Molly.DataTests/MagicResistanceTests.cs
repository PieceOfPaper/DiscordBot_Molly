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
                "**룬다 어비스 매우 어려움2** · ⚔️ +25.9%",
                "**에이렐 매우 어려움** · ⚔️ +23.7%",
                "**카브락 어려움** · ⚔️ +22.7%",
                "**적월의 스카스 매우 어려움** · ⚔️ +21.3%")),
            ("🔥 룬다 어비스 지옥", string.Join('\n',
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
        }), "받는 피해 0%는 생략하고, 파밍(어비스 매우 어려움2·마도저항을 확인하는 레이드의 열린 최고 난이도, 마도 압력 순)·어비스 지옥·드릴 21층 이상을 한 줄씩, 기준이 같은 연속 층은 묶음");
        Assert(embed.Footer!.Value.Text.Contains(MagicResistanceCommand.EstimateNotice) && embed.Footer.Value.Text.Contains(MagicResistanceCommand.PartyNotice),
            "미달 항목이 있으면 추정식 안내와 파티장 동반 입장 예외를 함께 안내");
        Assert(!fields[1].Value.Split('\n')[2].Contains("⚠️"), "지옥3 필요 마도저항 7,200과 같으면 미달이 아님");
        Assert(!embed.Fields.Any(f => f.Value.Contains("화이트 서큐버스")), "마도저항을 확인하지 않는 레이드는 보여주지 않음");

        var next = MagicResistanceCommand.BuildEmbed(7_200, data, DateTimeOffset.Parse("2026-11-23T06:00:00+09:00"));
        Assert(next.Fields[0].Value.Split('\n').Last() == "**카브락 매우 어려움** · ⚔️ +19.2%" && !next.Fields[0].Value.Contains("카브락 어려움"),
            "레이드 일정에서 매우 어려움이 열리면 그 난이도로 바꿔 보여줌");

        var hell4 = MagicPressureLineup.At(data, TestMagicResistance.Now).AbyssHell.Single(c => c.Name == "지옥4");
        Assert(MagicResistanceCalculator.Evaluate(8_499, hell4).BelowRequirement
               && !MagicResistanceCalculator.Evaluate(8_500, hell4).BelowRequirement
               && !MagicResistanceCalculator.Evaluate(8_501, hell4).BelowRequirement, "필요 저항 미만만 미달, 같거나 초과면 미달 아님");
        var full = MagicResistanceCommand.BuildEmbed(9_000, data, TestMagicResistance.Now);
        Assert(full.Fields.All(f => !f.Value.Contains("⚠️")) && !full.Footer!.Value.Text.Contains(MagicResistanceCommand.PartyNotice),
            "모든 기준을 충족하면 미달 표시와 파티장 예외 안내를 붙이지 않음");

        var zero = MagicResistanceCommand.BuildEmbed(0, data, TestMagicResistance.Now);
        Assert(zero.Title == "마도저항 확인 · 0" && zero.Fields.Length == 3
               && zero.Fields.Select(f => f.Value.Split('\n')).All(lines => lines.All(l => l.StartsWith("⚠️ ", StringComparison.Ordinal)))
               && zero.Fields[1].Value.Split('\n')[0] == "⚠️ **지옥1** · ⚔️ −95.3% · 🩸 +303.8%", "입력 0에서도 오류 없이 계산");

        var empty = MagicResistanceCommand.BuildEmbed(7_200, new MagicPressureLineup("", [], [], []));
        Assert(empty.Fields.Length == 0 && empty.Description == MagicResistanceCommand.NoContent, "보여줄 콘텐츠가 없으면 안내 문구");

        Assert(MagicResistanceCalculator.FormatPercent(-0.04) == "0%" && MagicResistanceCalculator.FormatPercent(0.04) == "0%"
               && MagicResistanceCalculator.FormatPercent(-0.0) == "0%", "반올림 결과가 0이면 음수 0 없이 0%");
        Assert(MagicResistanceCalculator.FormatPercent(-0.05) == "−0.1%" && MagicResistanceCalculator.FormatPercent(12.345) == "+12.3%",
            "소수점 한 자리 반올림과 증감 부호 표기");
        var calm = MagicResistanceCommand.BuildEmbed(4_400, data, TestMagicResistance.Now);
        Assert(calm.Fields[1].Value.Split('\n')[0] == "**지옥1** · ⚔️ 0%", "압력과 같은 난이도는 주는 피해 0%로 표시하고 받는 피해 0%는 생략");

        var hell5 = data with
        {
            AbyssStages = [.. data.AbyssStages, new AbyssStage(3, "Hell_5", "지옥5", 204, 5, 9_500, 10_000)],
            AbyssSchedules = [.. data.AbyssSchedules.Select(x => x with { Difficulties = [.. x.Difficulties, "Hell_5"] })],
        };
        Assert(MagicResistanceCommand.BuildEmbed(7_200, hell5, TestMagicResistance.Now).Fields[1].Value.Split('\n').Last() == "⚠️ **지옥5** · ⚔️ −85.6% · 🩸 +216.5%",
            "게임 데이터에 새 지옥 난이도가 열리면 코드 수정 없이 함께 비교");
        var unopened = data with { AbyssStages = [.. data.AbyssStages, new AbyssStage(3, "Hell_5", "지옥5", 204, 5, 9_500, 10_000)] };
        Assert(!MagicResistanceCommand.BuildEmbed(7_200, unopened, TestMagicResistance.Now).Fields[1].Value.Contains("지옥5"),
            "클라이언트 데이터에 미리 들어온 난이도는 일정에서 열리기 전까지 보여주지 않음");
    }

    private static void Assert(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
}
