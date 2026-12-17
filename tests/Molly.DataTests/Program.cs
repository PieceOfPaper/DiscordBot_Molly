using System.Net;
using System.Text.RegularExpressions;
using Molly.Runes;
using Molly.Quiz;
using Molly.Nunchi;
using Molly.Messages;
using Molly.LiarGame;
using Molly.Lottery;
using Molly.Battle;
using Molly.MobiLife;
using Molly.Crafting;
using Molly.HokhanMarket;
using Molly.KeywordMarket;
using Molly.Market;
using Microsoft.Extensions.Configuration;

if (args.Length == 2 && args[0] == "--event-html")
{
    // 브라우저에서 저장한 이벤트 목록 HTML을 실제 파서로 해석해 확인합니다(CI 미사용).
    var page = MobiEventParser.ParseListPage(await File.ReadAllTextAsync(args[1]));
    Console.WriteLine($"이벤트 HTML: totalCount={page.TotalCount}, 카드 {page.Cards.Count}개");
    foreach (var card in page.Cards)
        Console.WriteLine($"{card.ThreadId} | {card.Title} | {card.Range} | 기간해석={MobiEventParser.TryParseRange(card.Range, out _, out _, out _)}");
    return;
}
if (args.Length == 1 && args[0] is "--event-live" or "--event-live-browser")
{
    // 실제 사이트를 HTTP로만 수집합니다(브라우저·Discord 미사용, CI 미사용).
    var started = System.Diagnostics.Stopwatch.StartNew();
    // --event-live-browser는 HTTP 차단 시 쓰는 Playwright 대체 경로만 따로 확인합니다(Chromium 설치 필요).
    await using var browserSource = new MobiEventBrowserSource();
    IMobiEventPageSource liveSource = args[0] == "--event-live-browser" ? browserSource : new MobiEventHttpSource();
    var snapshot = await new MobiEventService(liveSource, null).CollectAsync(liveSource, default);
    Console.WriteLine($"실제 이벤트 {snapshot.SourceName} 수집: {snapshot.Events.Count}건, {started.ElapsedMilliseconds}ms");
    foreach (var e in snapshot.Events.OrderBy(x => x.end))
        Console.WriteLine($"{(e.isPerma ? "마감미정" : e.end.ToString("yyyy-MM-dd HH:mm"))} | {e.eventName}");
    return;
}
if (args.SequenceEqual(new[] { "--news-live" }))
{
    // 공식 소식 네 게시판의 첫 페이지를 실제 사이트에서 HTTP로 읽어 파서 결과만 출력합니다(요청 4회, DB 저장·Discord 전송 없음, CI 미사용).
    var newsSource = new MobiEventHttpSource();
    foreach (var board in Molly.OfficialNews.NewsBoards.All)
    {
        var page = Molly.OfficialNews.OfficialNewsParser.ParseListPage(await newsSource.FetchPageAsync(board.ListUrl, default));
        Console.WriteLine($"[{board.Name}] totalCount={page.TotalCount}, 글 {page.Cards.Count}개, 이미지 {page.Cards.Count(c => c.ThumbnailUrl is not null)}개");
        foreach (var card in page.Cards)
            Console.WriteLine($"  {card.PostId} | {(board.ShowsCategory ? card.Category ?? "-" : "-")} | {card.Title} | {(card.ThumbnailUrl is null ? "" : "이미지")}");
    }
    return;
}
if (args.SequenceEqual(new[] { "--mobilife-live" }))
{
    // 설정된 모비라이프 API 키로 분류 목록 한 번만 조회합니다(요청 1회, Discord 미사용, CI 미사용).
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(MobiLifeApiClient).Assembly).AddEnvironmentVariables().Build();
    using var mobiLife = new MobiLifeApiClient(MobiLifeOptions.FromConfiguration(config));
    Console.WriteLine($"모비라이프 상태: {mobiLife.DescribeState()}");
    var result = await mobiLife.GetAsync<MobiLifeCategoriesResponse>("market/categories");
    if (!result.IsSuccess) { Console.WriteLine($"모비라이프 조회 실패: {result.Status} {result.Detail}"); Environment.Exit(1); }
    Console.WriteLine($"모비라이프 거래소 분류 {result.Value!.Data.Count}개: {string.Join(", ", result.Value.Data.Select(x => $"{x.ParentCategory}({x.ItemCount})"))}");
    return;
}
if (args.SequenceEqual(new[] { "--unpack-live" }))
{
    // 설정된 토큰으로 게임 데이터 저장소의 최신 커밋과 version.json만 읽습니다(요청 2회, Discord 미사용, CI 미사용).
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(Molly.Unpack.UnpackRepoClient).Assembly).AddEnvironmentVariables().Build();
    using var unpack = new Molly.Unpack.UnpackRepoClient(Molly.Unpack.UnpackRepoOptions.FromConfiguration(config));
    Console.WriteLine($"게임 데이터 저장소 상태: {unpack.DescribeState()}");
    var head = await unpack.GetHeadCommitAsync();
    if (!head.IsSuccess) { Console.WriteLine($"최신 커밋 조회 실패: {head.Status} {head.Detail}"); Environment.Exit(1); }
    var version = await unpack.GetVersionAsync(head.Value);
    if (!version.IsSuccess) { Console.WriteLine($"version.json 조회 실패: {version.Status} {version.Detail}"); Environment.Exit(1); }
    Console.WriteLine($"커밋 {head.Value}, 앱 {version.Value!.AppVersion}, 빌드 {version.Value.BuildBranch}, 패치 {version.Value.PatchDisplay}, 생성 {version.Value.GeneratedAt:O}");
    return;
}
if (args.SequenceEqual(new[] { "--hokhan-live" }))
{
    // 게임 데이터 저장소의 제작 레시피(커밋 1회 + version·시트 5개)와 모비라이프 시세(검색어 5개, 요청 5회)로 혹한 판정만 출력합니다.
    // DB 저장·Discord 전송 없음, CI 미사용.
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(MobiLifeApiClient).Assembly).AddEnvironmentVariables().Build();
    using var mobiLife = new MobiLifeApiClient(MobiLifeOptions.FromConfiguration(config));
    using var unpack = new Molly.Unpack.UnpackRepoClient(Molly.Unpack.UnpackRepoOptions.FromConfiguration(config));
    var liveDir = Path.Combine(Path.GetTempPath(), "molly-hokhan-live-" + Guid.NewGuid().ToString("N"));
    CraftingTable crafting;
    try
    {
        var craftingCatalog = new Molly.Unpack.UnpackDataCatalog<CraftingTable>(unpack, new UnpackCraftingDataset(), liveDir, Console.WriteLine);
        var refreshed = await craftingCatalog.RefreshAsync();
        if (!refreshed.IsSuccess || craftingCatalog.Data is null) { Console.WriteLine($"제작 데이터 만들기 실패: {refreshed.Status} {refreshed.Detail}"); Environment.Exit(1); }
        crafting = craftingCatalog.Data;
    }
    finally { if (Directory.Exists(liveDir)) Directory.Delete(liveDir, recursive: true); }
    var recipes = HokhanMarketRules.SelectRecipes(crafting);
    var tracked = HokhanMarketEvaluator.TrackedNames(recipes);
    var source = new MobiLifeMarketPriceSource(mobiLife);
    var prices = new Dictionary<string, MarketPrice>(StringComparer.Ordinal);
    foreach (var keyword in HokhanMarketRules.SearchKeywords)
    {
        var search = await source.SearchAsync(keyword, null, default);
        if (!search.IsSuccess) { Console.WriteLine($"'{keyword}' 조회 실패: {search.FailureMessage}"); Environment.Exit(1); }
        foreach (var price in search.Prices!) if (tracked.ContainsKey(price.Name)) prices.TryAdd(price.Name, price);
    }
    var evaluation = HokhanMarketEvaluator.Evaluate(recipes, prices, new Dictionary<string, ItemPriceState>(), new Dictionary<string, CraftState>(), DateTimeOffset.UtcNow);
    Console.WriteLine($"혹한 레시피 {recipes.Count}개, 추적 {tracked.Count}개, 시세 매칭 {prices.Count}개");
    Console.WriteLine($"누락: {string.Join(", ", evaluation.MissingNames)} / 판정 제외(매물 부족·매진): {string.Join(", ", evaluation.UnreliableNames)}");
    foreach (var view in Enum.GetValues<HokhanPriceView>())
    {
        var lines = HokhanMarketReport.BuildLines(view, recipes, prices);
        Console.WriteLine($"== {HokhanMarketReport.Title(view)} ({lines.Count}개, Embed {HokhanMarketMessages.BuildEmbeds("t", lines, source.Attribution, DateTimeOffset.UtcNow).Count}개)");
        foreach (var line in lines) Console.WriteLine(line);
    }
    return;
}
if (args.SequenceEqual(new[] { "--keyword-market-live" }))
{
    // 모비라이프 시세로 상자·패키지 검색 결과만 출력합니다(모니터링당 1~5회 요청). DB 저장·Discord 전송 없음, CI 미사용.
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(MobiLifeApiClient).Assembly).AddEnvironmentVariables().Build();
    using var mobiLife = new MobiLifeApiClient(MobiLifeOptions.FromConfiguration(config));
    var source = new MobiLifeMarketPriceSource(mobiLife);
    foreach (var definition in new[] { KeywordMarketRules.Box, KeywordMarketRules.Package })
    {
        var search = await source.SearchAsync(definition.Keyword, definition.Category, default);
        if (!search.IsSuccess) { Console.WriteLine($"{definition.SearchDescription} 조회 실패: {search.FailureMessage}"); Environment.Exit(1); }
        var prices = search.Prices!;
        Console.WriteLine($"== {definition.DisplayName}: {definition.SearchDescription} {prices.Count}개{(search.IsTruncated ? " (페이지 제한으로 잘렸을 수 있음)" : "")}, " +
            $"변동 판정 대상 {prices.Count(KeywordMarketEvaluator.IsReliable)}개, 분류 {string.Join(", ", prices.GroupBy(x => x.Category).Select(x => $"{x.Key}({x.Count()})"))}");
        foreach (var price in prices.OrderBy(x => x.Name, StringComparer.Ordinal))
            Console.WriteLine($"{price.KindId} | {price.Name} · {KeywordMarketMessages.PriceText(price)}");
    }
    return;
}
if (args.Length is 1 or 2 && args[0] == "--runes-live")
{
    // 설정된 토큰으로 게임 데이터 저장소의 룬 관련 시트 7개(약 27MB)를 받아 룬 목록을 만듭니다(요청 9회, Discord 미사용, CI 미사용).
    // 두 번째 인자로 출력 파일 경로를 주면 전체 목록을 TSV로 저장합니다.
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(Molly.Unpack.UnpackRepoClient).Assembly).AddEnvironmentVariables().Build();
    using var unpack = new Molly.Unpack.UnpackRepoClient(Molly.Unpack.UnpackRepoOptions.FromConfiguration(config));
    var liveDir = Path.Combine(Path.GetTempPath(), "molly-runes-live-" + Guid.NewGuid().ToString("N"));
    try
    {
        var runeCatalog = new Molly.Unpack.UnpackDataCatalog<RuneTable>(unpack, new UnpackRuneDataset(), liveDir, Console.WriteLine);
        var refreshed = await runeCatalog.RefreshAsync();
        if (!refreshed.IsSuccess || runeCatalog.Data is null) { Console.WriteLine($"룬 데이터 만들기 실패: {refreshed.Status} {refreshed.Detail}"); Environment.Exit(1); }
        foreach (var warning in runeCatalog.Data.Warnings) Console.WriteLine("참고: " + warning);
        foreach (var group in runeCatalog.Data.Items.GroupBy(x => (x.Season, x.Grade, x.Category)))
            Console.WriteLine($"시즌 {group.Key.Season} · {group.Key.Grade.Display()} · {group.Key.Category.Display()}: {group.Count()}개");
        if (args.Length == 2)
            await File.WriteAllLinesAsync(args[1], runeCatalog.Data.Items.Select(x =>
                string.Join('\t', x.Season, x.Grade.Display(), x.Category.Display(), x.Class, x.Name, x.Effect.Replace("\n", " / "), x.Id)));
    }
    finally { if (Directory.Exists(liveDir)) Directory.Delete(liveDir, recursive: true); }
    return;
}
if (args.Length == 1 && args[0] == "--skill-quiz-live")
{
    // 실제 봇·Discord 연결 없이 최신 언팩의 스킬 슬롯과 필요한 아이콘만 검증한다.
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(Molly.Unpack.UnpackRepoClient).Assembly).AddEnvironmentVariables().Build();
    using var unpack = new Molly.Unpack.UnpackRepoClient(Molly.Unpack.UnpackRepoOptions.FromConfiguration(config));
    var liveDir = Path.Combine(Path.GetTempPath(), "molly-skill-quiz-live-" + Guid.NewGuid().ToString("N"));
    try
    {
        var catalog = new Molly.Unpack.UnpackDataCatalog<Molly.SkillQuiz.SkillQuizTable>(unpack, new Molly.SkillQuiz.UnpackSkillQuizDataset(), liveDir, Console.WriteLine);
        var icons = new Molly.SkillQuiz.SkillIconCache(unpack, catalog, liveDir, Console.WriteLine);
        var result = await catalog.RefreshAsync();
        if (!result.IsSuccess || catalog.Data is null) throw new Exception($"스킬 퀴즈 데이터 만들기 실패: {result.Status} {result.Detail}");
        var imageResult = await icons.RefreshAsync(catalog.Current!.Commit, default);
        Console.WriteLine(catalog.Data.Items.GroupBy(x => x.ClassName).OrderBy(x => x.Key).Select(g =>
            $"{g.Key}: 액티브 {g.Count(x => !x.Passive)}, 패시브 {g.Count(x => x.Passive)}, 룬 변형 {g.Count(x => x.RuneModified)}").Aggregate((a,b) => a + Environment.NewLine + b));
        Console.WriteLine($"연결 {catalog.Data.Items.Count}개, 캐시 아이콘 {icons.Count}개, 이미지 갱신 {imageResult.Status}");
    }
    finally { if (Directory.Exists(liveDir)) Directory.Delete(liveDir, recursive: true); }
    return;
}
if (args.Length is 1 or 2 && args[0] == "--unpack-data-live")
{
    // 설정된 토큰으로 클래스·마도저항·룬 각인 강화·제작·NPC·지역·병 속에 든 쪽지·생활스킬·배틀 스킬 원본·상점 데이터와 NPC 이미지를 게임 데이터 저장소에서 만들어 출력합니다(커밋 1회 + 데이터별 version·시트·파일, Discord 미사용, CI 미사용).
    // 두 번째 인자로 커밋 SHA를 주면 version.json 커밋 확인 없이 그 커밋 기준으로 만듭니다(저장소 갱신 중 확인용).
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(Molly.Unpack.UnpackRepoClient).Assembly).AddEnvironmentVariables().Build();
    using var unpack = new Molly.Unpack.UnpackRepoClient(Molly.Unpack.UnpackRepoOptions.FromConfiguration(config));
    var liveDir = Path.Combine(Path.GetTempPath(), "molly-unpack-data-live-" + Guid.NewGuid().ToString("N"));
    try
    {
        var classCatalog = new Molly.Unpack.UnpackDataCatalog<Molly.Classes.ClassTable>(unpack, new Molly.Classes.UnpackClassDataset(), liveDir, Console.WriteLine);
        var resistanceCatalog = new Molly.Unpack.UnpackDataCatalog<Molly.MagicResistance.MagicResistanceData>(unpack, new Molly.MagicResistance.UnpackMagicResistanceDataset(), liveDir, Console.WriteLine);
        var enhanceCatalog = new Molly.Unpack.UnpackDataCatalog<Molly.RuneEnhance.RuneEnhanceData>(unpack, new Molly.RuneEnhance.UnpackRuneEnhanceDataset(), liveDir, Console.WriteLine);
        var craftingCatalog = new Molly.Unpack.UnpackDataCatalog<CraftingTable>(unpack, new UnpackCraftingDataset(), liveDir, Console.WriteLine);
        var worldCatalog = new Molly.Unpack.UnpackDataCatalog<Molly.World.WorldTable>(unpack, new Molly.World.UnpackWorldDataset(), liveDir, Console.WriteLine);
        var portraits = new Molly.World.NpcPortraitCache(unpack, worldCatalog, liveDir, Console.WriteLine);
        var bottleCatalog = new Molly.Unpack.UnpackDataCatalog<MessageBottleTable>(unpack, new UnpackMessageBottleDataset(), liveDir, Console.WriteLine);
        var lifeSkillCatalog = new Molly.Unpack.UnpackDataCatalog<LifeSkillTable>(unpack, new UnpackLifeSkillDataset(), liveDir, Console.WriteLine);
        var battleGameCatalog = new Molly.Unpack.UnpackDataCatalog<BattleGameData>(unpack, new UnpackBattleGameDataset(), liveDir, Console.WriteLine);
        var shopCatalog = new Molly.Unpack.UnpackDataCatalog<Molly.Shop.ShopTable>(unpack, new Molly.Shop.UnpackShopDataset(), liveDir, Console.WriteLine);
        Molly.Unpack.IUnpackDataCatalog[] liveCatalogs = [classCatalog, resistanceCatalog, enhanceCatalog, craftingCatalog, worldCatalog, portraits, bottleCatalog, lifeSkillCatalog, battleGameCatalog, shopCatalog];
        var results = new List<Molly.Unpack.UnpackRefreshResult>();
        if (args.Length == 2)
            foreach (var catalog in liveCatalogs) results.Add(await catalog.RefreshAsync(args[1], default));
        else results.AddRange(await Molly.Unpack.UnpackDataCatalogs.RefreshAllAsync(unpack, liveCatalogs, default));
        if (results.Any(x => !x.IsSuccess) || classCatalog.Data is null || resistanceCatalog.Data is null || enhanceCatalog.Current is null || craftingCatalog.Data is null || worldCatalog.Data is null || bottleCatalog.Data is null || lifeSkillCatalog.Data is null || battleGameCatalog.Data is null || shopCatalog.Data is null)
        {
            Console.WriteLine("데이터 만들기 실패: " + string.Join(" / ", results.Select(x => $"{x.Status} {x.Detail}")));
            Environment.Exit(1);
        }
        Console.WriteLine("클래스: " + string.Join(", ", classCatalog.Data.Items.Select(x => x.Name)));
        // 지금과 시즌 3 일정이 바뀌는 시각(12/21 시즌3 어비스, 1/14 드릴 시즌, 1/18 시즌3 어비스 지옥1)을 함께 봅니다.
        foreach (var at in new[] { DateTimeOffset.UtcNow, DateTimeOffset.Parse("2026-12-21T07:00:00+09:00"), DateTimeOffset.Parse("2027-01-18T07:00:00+09:00") })
        {
            var lineup = Molly.MagicResistance.MagicPressureLineup.At(resistanceCatalog.Data, at);
            Console.WriteLine($"[{at.ToOffset(TimeSpan.FromHours(9)):yyyy-MM-dd HH:mm} KST]");
            Console.WriteLine("마도저항 파밍: " + string.Join(", ", lineup.Farming.Select(x => $"{x.Name} {x.RequiredResistance}/{x.Pressure}")));
            foreach (var section in lineup.AbyssHell)
                Console.WriteLine($"마도저항 {section.AbyssName} 지옥: " + string.Join(", ", section.Stages.Select(x => $"{x.Name} {x.RequiredResistance}/{x.Pressure}")));
            Console.WriteLine("마도저항 나이트메어 드릴: " + string.Join(", ", lineup.Drill.Select(x => $"{x.Zone}층 {x.RequiredResistance}/{x.Pressure}")));
            Console.WriteLine("마도저항 열릴 예정: " + string.Join(", ", lineup.Upcoming.Select(x => $"{x.Content.Name} {x.Content.RequiredResistance}/{x.Content.Pressure} ({x.OpensAt.ToOffset(TimeSpan.FromHours(9)):MM-dd HH:mm})")));
        }
        var growth = Molly.HokhanCost.HokhanGrowth.From(resistanceCatalog.Data);
        Console.WriteLine($"혹한 장비: " + string.Join(", ", resistanceCatalog.Data.HokhanEquipment.Select(x => $"{x.Key} {x.Value.Initial}~{x.Value.Max}")) +
                          $" → 혹한 비용 계산 범위 {growth.InitialResistance}~{growth.MaxResistance}");
        var enhance = enhanceCatalog.Current!;
        foreach (var (part, current, target, percent) in new (string, int, int, double?)[] { ("무기", 10, 15, null), ("엠블럼", 10, 12, 42.1), ("방어구", 0, 20, null) })
        {
            var table = enhance.Data.Tables[Molly.RuneEnhance.RuneEnhanceRules.ParsePart(part)!.Value];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var estimate = Molly.RuneEnhance.RuneEnhanceEstimate.Calculate(enhance.Data, Molly.RuneEnhance.RuneEnhanceRequest.Validate(table, current, target, percent).Request!);
            var embed = DiscordBot_Molly.Commands.RuneEnhanceCostCommand.BuildEmbed(enhance.Data, estimate, enhance.PatchDisplay);
            Console.WriteLine($"각인 강화 {part} +{current} {percent ?? 0}% → +{target} ({watch.ElapsedMilliseconds}ms): " +
                              string.Join(" | ", embed.Fields.Take(3).Select(f => $"{f.Name}: {f.Value.Replace("\n", " / ")}")));
        }
        foreach (var recipe in HokhanMarketRules.SelectRecipes(craftingCatalog.Data))
            Console.WriteLine($"{recipe.Name} | {recipe.Category} | {recipe.Slot} | {recipe.ArmorType} | " +
                              $"{Molly.HokhanCost.HokhanCostPricing.SlotOf(recipe)} | {string.Join(", ", recipe.Ingredients.Select(x => $"{x.Name}/{x.Quantity}"))}");
        Console.WriteLine("지역: " + string.Join(", ", worldCatalog.Data.Regions.Select(x => $"{x.Name}({x.Category})")));
        Console.WriteLine($"NPC {worldCatalog.Data.Npcs.Count}명, 받은 NPC 이미지 {portraits.Count}개");
        foreach (var npc in worldCatalog.Data.Npcs)
            Console.WriteLine($"{npc.Name} | {string.Join("/", npc.Regions)} | {npc.ProfileImage ?? "(이미지 없음)"} | {(npc.ProfileImage is { } image && portraits.GetPath(image) is not null ? "받음" : "-")}");
        var classIcons = classCatalog.Data.Items.Count(x => ClassIcons.FromCombatJob(x.Id) is { } id && ClassIcons.GetPath(id) is not null);
        Console.WriteLine($"아이콘이 연결된 클래스 {classIcons}/{classCatalog.Data.Items.Count}개");
        foreach (var bottle in bottleCatalog.Data.Items)
            Console.WriteLine($"{bottle.Id} | {bottle.Message.Replace("\n", " / ")}");
        Console.WriteLine("생활스킬: " + string.Join(", ", lifeSkillCatalog.Data.Items.Select(x => $"{x.Name}({x.Id})")));
        Console.WriteLine("배틀 스킬 원본: " + new UnpackBattleGameDataset().Describe(battleGameCatalog.Data) + " — " + string.Join(", ", battleGameCatalog.Data.Classes.Select(x => $"{x.Name}({x.CombatJobId}→{ClassIcons.FromCombatJob(x.CombatJobId) ?? "매핑 없음"})")));
        var now = DateTimeOffset.Now;
        Console.WriteLine($"상점: {new Molly.Shop.UnpackShopDataset().Describe(shopCatalog.Data)}, 지금 판매 중 {shopCatalog.Data.Items.Count(x => x.IsOnSale(now))}개");
        foreach (var keyword in new[] { "성수", "데코 제작 부품", "케이틴 특제 통밀빵" })
        {
            var found = Molly.Shop.ShopSearch.Find(shopCatalog.Data, worldCatalog.Data, keyword, now);
            Console.WriteLine(Molly.Shop.ShopMessages.Header(keyword, found));
            foreach (var embed in Molly.Shop.ShopMessages.BuildPages(found).SelectMany(x => x))
                Console.WriteLine($"[{embed.Title}]\n" + string.Join("\n", embed.Fields.Select(f => $"  {f.Name}\n    {f.Value.Replace("\n", "\n    ")}")));
        }
    }
    finally { if (Directory.Exists(liveDir)) Directory.Delete(liveDir, recursive: true); }
    return;
}
if (args.SequenceEqual(new[] { "--battle-live" }))
{
    using var client = new HttpClient();
    var source = new GoogleSheetsBattleSource(client, GoogleSheetsDocument.DefaultSpreadsheetId);
    var snapshot = BattleCatalog.Parse(await source.FetchAsync(default), DateTimeOffset.UtcNow, await LiveBattleGameAsync(), warn: Console.WriteLine);
    Console.WriteLine($"실제 배틀 시트: 클래스 {snapshot.Classes.Count}개, 스킬 {snapshot.Skills.Count}개, 배틀 가능 클래스 {string.Join(", ", snapshot.BattleReadyClassIds.Select(id => snapshot.Classes[id].Name).Order(StringComparer.Ordinal))}");
    return;
}
if (args.Length >= 3 && args[0] == "--battle-log")
{
    // 밸런스 조정용: 두 클래스의 한 판을 Discord 중계 문구 그대로 출력한다. 네 번째 인자로 CSV 폴더를 주면 그 파일로 시뮬레이션한다.
    using var client = new HttpClient();
    var tables = args.Length >= 4
        ? GoogleSheetsBattleSource.SheetNames.ToDictionary(x => x, x => File.ReadAllText(Path.Combine(args[3], x + ".csv")))
        : await new GoogleSheetsBattleSource(client, GoogleSheetsDocument.DefaultSpreadsheetId).FetchAsync(default);
    var data = BattleCatalog.Parse(tables, DateTimeOffset.UtcNow, await LiveBattleGameAsync());
    var result = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", args[1], 1000, 0, 0), new CharacterBattleSnapshot(2, "B", args[2], 1000, 0, 0), data, new SystemBattleRandom());
    foreach (var message in DiscordBot_Molly.Commands.BattleLog.Format(result.Events, "A")) Console.WriteLine(message.ToText() + "\n");
    Console.WriteLine($"결과: {result.Outcome}, A {result.FighterAHp}/{result.FighterAMaxHp}, B {result.FighterBHp}/{result.FighterBMaxHp}");
    return;
}
if (args.Length >= 1 && args[0] == "--battle-balance")
{
    // 기획 밸런스 점검 전용: 모든 배틀 준비 클래스를 동일 전투력으로 맞붙여 승률·스킬 사용 빈도·스킬 사용 전투 승률을 뽑는다.
    // 실제 봇 실행과 무관하며 CI(verify.sh)에서는 호출하지 않는다.
    // 세 번째 인자로 CSV 폴더({시트이름}.csv)를 주면 실시간 시트 대신 그 파일로 시뮬레이션한다(시트 입력 전 수치 조정용).
    var iterations = args.Length >= 2 && int.TryParse(args[1], out var parsedIterations) ? parsedIterations : 300;
    using var client = new HttpClient();
    var tables = args.Length >= 3
        ? GoogleSheetsBattleSource.SheetNames.ToDictionary(x => x, x => File.ReadAllText(Path.Combine(args[2], x + ".csv")))
        : await new GoogleSheetsBattleSource(client, GoogleSheetsDocument.DefaultSpreadsheetId).FetchAsync(default);
    var data = BattleCatalog.Parse(tables, DateTimeOffset.UtcNow, await LiveBattleGameAsync());
    var classes = data.Classes.Values.Where(x => data.IsClassBattleReady(x.Id)).OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();
    if (classes.Length < 2) { Console.WriteLine("배틀 준비된 클래스가 2개 미만이라 밸런스 시뮬레이션을 할 수 없습니다."); return; }
    const int power = 1000;
    var engine = new BattleEngine();
    var random = new SystemBattleRandom();
    var wins = classes.ToDictionary(x => x.Id, _ => 0);
    var draws = classes.ToDictionary(x => x.Id, _ => 0);
    var matches = classes.ToDictionary(x => x.Id, _ => 0);
    var skillUses = classes.ToDictionary(x => x.Id, _ => new Dictionary<string, int>(StringComparer.Ordinal));
    var skillBattles = classes.ToDictionary(x => x.Id, _ => new Dictionary<string, (int Used, int Won)>(StringComparer.Ordinal));
    // 배틀스킬AI 행별로 조건이 맞은 선택 횟수와 그때 그 스킬이 실제로 뽑힌 횟수(GitHub Issue #12 가중치 가이드라인 점검용).
    var aiMet = new Dictionary<string, (int Met, int Chosen)>(StringComparer.Ordinal);
    var aiRuleSkill = data.SkillAiRules.Values.SelectMany(x => x).ToDictionary(x => x.Id, x => x.SkillId, StringComparer.Ordinal);
    long totalActions = 0;
    var totalBattles = 0;
    for (var i = 0; i < classes.Length; i++)
        for (var j = i + 1; j < classes.Length; j++)
        {
            var (ca, cb) = (classes[i], classes[j]);
            for (var k = 0; k < iterations; k++)
            {
                var a = new CharacterBattleSnapshot(0, ca.Name, ca.Id, power, power, power);
                var b = new CharacterBattleSnapshot(0, cb.Name, cb.Id, power, power, power);
                var result = engine.Simulate(a, b, data, random);
                matches[ca.Id]++; matches[cb.Id]++; totalActions += result.MajorActions; totalBattles++;
                if (result.Outcome == BattleOutcome.FighterAWin) wins[ca.Id]++;
                else if (result.Outcome == BattleOutcome.FighterBWin) wins[cb.Id]++;
                else { draws[ca.Id]++; draws[cb.Id]++; }
                var usedInBattle = new Dictionary<string, HashSet<string>> { [ca.Id] = new(StringComparer.Ordinal), [cb.Id] = new(StringComparer.Ordinal) };
                foreach (var e in result.Events)
                {
                    if (e.Type == "SkillAiWeighted" && e.Detail?.Split('|') is [var chosenId, var ruleIds])
                        foreach (var ruleId in ruleIds.Split(','))
                        {
                            var (met, chosen) = aiMet.GetValueOrDefault(ruleId);
                            aiMet[ruleId] = (met + 1, chosen + (aiRuleSkill[ruleId] == chosenId ? 1 : 0));
                        }
                    var skillName = e.Type switch { "SkillUsed" or "DerivedSkillUsed" => e.Detail, "NormalAttackUsed" => "(일반 공격)", _ => null };
                    if (skillName is null) continue;
                    var actorId = e.Actor == ca.Name ? ca.Id : cb.Id;
                    var uses = skillUses[actorId];
                    uses[skillName] = uses.GetValueOrDefault(skillName) + 1;
                    usedInBattle[actorId].Add(skillName);
                }
                // 스킬별 승률: 한 전투에서 여러 번 써도 1전으로 센다. 무승부는 패배와 같이 승리에 포함하지 않는다.
                foreach (var (classId, used) in usedInBattle)
                {
                    var won = result.Outcome == (classId == ca.Id ? BattleOutcome.FighterAWin : BattleOutcome.FighterBWin);
                    var battles = skillBattles[classId];
                    foreach (var skillName in used)
                    {
                        var (usedCount, wonCount) = battles.GetValueOrDefault(skillName);
                        battles[skillName] = (usedCount + 1, wonCount + (won ? 1 : 0));
                    }
                }
            }
        }
    Console.WriteLine($"=== 클래스 승률 (전투력 {power} 동일, 클래스당 상대별 {iterations}회, 총 {classes.Length}개 클래스) ===");
    foreach (var c in classes.OrderByDescending(x => (double)wins[x.Id] / matches[x.Id]))
    {
        var (m, w, d) = (matches[c.Id], wins[c.Id], draws[c.Id]);
        Console.WriteLine($"{c.Name,-10} 승 {w,5}/{m,-5} ({(double)w / m:P1})  무 {d,4} ({(double)d / m:P1})");
    }
    Console.WriteLine();
    Console.WriteLine("=== 클래스별 스킬 사용 빈도와 사용 전투 승률 (상위 12개) ===");
    foreach (var c in classes)
    {
        var uses = skillUses[c.Id];
        var total = uses.Values.Sum();
        if (total == 0) { Console.WriteLine($"[{c.Name}] 사용 스킬 없음"); continue; }
        Console.WriteLine($"[{c.Name}] 총 {total}회, 클래스 승률 {(double)wins[c.Id] / matches[c.Id]:P1}");
        foreach (var (skill, count) in uses.OrderByDescending(x => x.Value).Take(12))
        {
            var (usedBattles, wonBattles) = skillBattles[c.Id][skill];
            Console.WriteLine($"  {skill,-16} {count,6}회 ({(double)count / total:P1})  사용 전투 {usedBattles,5}/{matches[c.Id],-5} 승률 {(double)wonBattles / usedBattles:P1}");
        }
    }
    if (aiRuleSkill.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("=== 배틀스킬AI 조건 충족 시 선택률 (후보일 때 조건이 맞은 선택 중 그 스킬을 고른 비율) ===");
        foreach (var rule in data.SkillAiRules.Values.SelectMany(x => x).OrderBy(x => x.SkillId, StringComparer.Ordinal))
        {
            var (met, chosen) = aiMet.GetValueOrDefault(rule.Id);
            Console.WriteLine($"  {rule.Id,-28} {data.Skills[rule.SkillId].Name,-12} 충족 {met,6}회  선택 {(met == 0 ? "-" : ((double)chosen / met).ToString("P1"))}");
        }
    }
    Console.WriteLine();
    Console.WriteLine($"평균 전투 턴수: {(double)totalActions / totalBattles:F1} (총 {totalBattles}전)");
    return;
}
void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
// 배틀 개발용 명령(--battle-live·--battle-log·--battle-balance)이 쓰는 게임 데이터(클래스·스킬 이름·슬롯). 설정된 게임 데이터 저장소 토큰으로 받는다.
static async Task<BattleGameData> LiveBattleGameAsync()
{
    var config = new ConfigurationBuilder().AddUserSecrets(typeof(Molly.Unpack.UnpackRepoClient).Assembly).AddEnvironmentVariables().Build();
    using var unpack = new Molly.Unpack.UnpackRepoClient(Molly.Unpack.UnpackRepoOptions.FromConfiguration(config));
    var liveDir = Path.Combine(Path.GetTempPath(), "molly-battle-game-" + Guid.NewGuid().ToString("N"));
    try
    {
        var catalog = new Molly.Unpack.UnpackDataCatalog<BattleGameData>(unpack, new UnpackBattleGameDataset(), liveDir, Console.WriteLine);
        var result = await catalog.RefreshAsync(default);
        return catalog.Data ?? throw new InvalidOperationException($"게임 데이터 배틀 스킬 원본을 받지 못했습니다: {result.Status} {result.Detail}");
    }
    finally { if (Directory.Exists(liveDir)) Directory.Delete(liveDir, recursive: true); }
}
var registeredCommands = typeof(DiscordBot_Molly.Commands.HelpCatalog).Assembly.GetTypes()
    .SelectMany(t => t.GetMethods())
    .SelectMany(m => m.GetCustomAttributes(typeof(Discord.Interactions.SlashCommandAttribute), false).Cast<Discord.Interactions.SlashCommandAttribute>())
    .Select(a => a.Name).Order().ToList();
var helpCommands = DiscordBot_Molly.Commands.HelpCatalog.Categories.SelectMany(c => c.Commands.Select(x => x.Name)).Order().ToList();
Check(registeredCommands.Count > 0 && registeredCommands.SequenceEqual(helpCommands), "도움말은 등록된 모든 슬래시 명령을 한 번씩만 분류해 보여준다");
var helpFields = DiscordBot_Molly.Commands.HelpCatalog.Categories.Select(c => (c.Title, Value: DiscordBot_Molly.Commands.HelpCatalog.FormatCommands(c))).ToList();
Check(helpFields.Count <= 25 && helpFields.All(f => f.Title.Length <= 256 && f.Value.Length <= 1024) && helpFields.Sum(f => f.Title.Length + f.Value.Length) < 5500,
    "도움말 임베드는 Discord 필드 수·길이 제한 안에 들어간다");
var helpTopics = DiscordBot_Molly.Commands.HelpCatalog.Topics;
var helpTopicChoices = typeof(DiscordBot_Molly.Commands.HelpCommand).GetMethod(nameof(DiscordBot_Molly.Commands.HelpCommand.ShowAsync))!
    .GetParameters().Single().GetCustomAttributes(typeof(Discord.Interactions.ChoiceAttribute), false)
    .Cast<Discord.Interactions.ChoiceAttribute>().Select(c => (string)c.Value).ToList();
Check(helpTopicChoices.Count is > 0 and <= 25 && helpTopicChoices.SequenceEqual(helpTopics.Select(t => t.Name)),
    "상세 도움말 주제 선택지는 카탈로그 주제와 같은 순서로 일치한다");
Check(helpTopics.All(t => t.Commands.Count > 0 && t.Commands.All(registeredCommands.Contains)),
    "상세 도움말 주제의 관련 명령은 모두 실제 등록된 슬래시 명령이다");
Check(helpTopics.All(t => t.Fields.Count is > 0 and <= 25 && t.Fields.All(f => f.Name.Length <= 256 && f.Value.Length <= 1024)),
    "상세 도움말 주제는 Discord 필드 수·길이 제한 안에 들어간다");
Check(helpTopics.All(t => DiscordBot_Molly.Commands.HelpCommand.BuildTopic(t).Length < 5500)
      && DiscordBot_Molly.Commands.HelpCommand.BuildOverview().Length < 5500,
    "도움말 전체·상세 임베드는 Discord 전체 길이 제한 안에 들어간다");
var overviewHelp = DiscordBot_Molly.Commands.HelpCommand.BuildOverview();
Check(overviewHelp.Fields.Any(f => f.Value.Contains("/도움말 주제:") && helpTopics.All(t => f.Value.Contains(t.Name))),
    "주제 없는 도움말은 상세 도움말 사용법과 모든 주제를 안내한다");
Check(DiscordBot_Molly.Commands.HelpCatalog.FindTopic(null) is null && DiscordBot_Molly.Commands.HelpCatalog.FindTopic("없는주제") is null,
    "알 수 없는 도움말 주제는 찾지 않는다");
Check((int)MobiServer.몰리 == 8, "몰리 서버 ID는 공식 랭킹 선택값 8");
// MobiRankBrowser.cs의 ExtractOverallRankFieldsAsync 안 JS 정규식과 동일한 패턴입니다.
// 브라우저 DOM을 거치는 실제 파싱은 오프라인 테스트로 실행할 수 없어, 정규식만 별도로 고정합니다.
// 이 패턴을 바꾸면 JS 쪽도 함께 바꿔야 합니다.
const string overallRankPattern = @"^[\d,]+위$";
Check(Regex.IsMatch("3,453위", overallRankPattern),
    "종합랭킹 순위 정규식은 1,000위 이상 쉼표 포함 순위를 인식");
Check(Regex.IsMatch("845위", overallRankPattern),
    "종합랭킹 순위 정규식은 쉼표 없는 순위도 인식");
Check(!Regex.IsMatch("3,453위입니다", overallRankPattern),
    "종합랭킹 순위 정규식은 순위 뒤에 다른 문자가 붙으면 거부");
var rankBrowserReservation = new MobiRankBrowser.BrowserContainer();
var reservedRankBrowsers = 0;
Parallel.For(0, 50, rankingIndex =>
{
    if (rankBrowserReservation.TryReserve((rankingIndex % 4) + 1))
        Interlocked.Increment(ref reservedRankBrowsers);
});
Check(reservedRankBrowsers == 1 && rankBrowserReservation.isRunning,
    "랭킹 브라우저 컨테이너는 동시 요청에서 한 번만 예약");
var warmUpGate = new TaskCompletionSource();
var warmedBrowsers = new System.Collections.Concurrent.ConcurrentQueue<int>();
Check(!MobiRankBrowser.IsWarmingUp, "랭킹 브라우저 예열 전에는 명령을 막지 않음");
var warmUpTask = MobiRankBrowser.WarmUpAsync(async (container, _) =>
{
    warmedBrowsers.Enqueue(container.index);
    if (container.index == 0) await warmUpGate.Task;
}, default);
Check(MobiRankBrowser.IsWarmingUp && !MobiRankBrowser.IsFullRunning(1), "랭킹 브라우저 예열 중에는 대기 안내 대상이고 첫 브라우저만 예약됨");
warmUpGate.SetResult();
await warmUpTask;
Check(!MobiRankBrowser.IsWarmingUp && !MobiRankBrowser.IsFullRunning(1) && warmedBrowsers.SequenceEqual([0]),
    "랭킹 브라우저 예열은 첫 브라우저만 하고, 끝나면 예약을 풀고 명령을 받음");
await MobiRankBrowser.WarmUpAsync((_, _) => throw new Exception("다시 실행되면 안 됨"), default);
Check(!MobiRankBrowser.IsWarmingUp, "랭킹 브라우저 예열은 한 번만 실행");
Check(NunchiTargetParser.ParseMentions("<@12345678901234567> <@!23456789012345678> <@12345678901234567>").SequenceEqual(new ulong[] { 12345678901234567, 23456789012345678 }), "눈치게임 대상자 멘션을 중복 없이 읽기");
var nunchi = new NunchiRound([1, 2, 3, 4, 5]);
Check(nunchi.Submit(1, "1", DateTimeOffset.UnixEpoch) is null && nunchi.Submit(2, "2", DateTimeOffset.UnixEpoch.AddSeconds(1)) is null &&
      nunchi.Submit(3, "3", DateTimeOffset.UnixEpoch.AddSeconds(2)) is null && nunchi.Submit(4, "4", DateTimeOffset.UnixEpoch.AddSeconds(3)) is { CaughtUserIds: var missing } && missing.SequenceEqual(new ulong[] { 5 }), "눈치게임은 마지막 숫자를 외칠 차례의 미호출자를 처리");
var nunchiLast = new NunchiRound([1, 2, 3]);
Check(nunchiLast.Submit(1, "1", DateTimeOffset.UnixEpoch) is null && nunchiLast.Submit(2, "1", DateTimeOffset.UnixEpoch.AddMilliseconds(900)) is { CaughtUserIds: var rapid } && rapid.Order().SequenceEqual(new ulong[] { 1, 2 }), "눈치게임 마지막 숫자 1초 내 중복은 모두 처리");
var nunchiWrong = new NunchiRound([1, 2, 3]);
Check(nunchiWrong.Submit(1, "2", DateTimeOffset.UnixEpoch) is { CaughtUserIds: var wrong } && wrong.SequenceEqual(new ulong[] { 1 }), "눈치게임 순서 밖 숫자는 호출자를 처리");
var cancelNunchi = new NunchiGameService();
Check(cancelNunchi.TryStart(77, 88, [1, 2], TimeSpan.FromMinutes(1), _ => Task.CompletedTask) &&
      !cancelNunchi.TryStart(77, 99, [1, 2], TimeSpan.FromMinutes(1), _ => Task.CompletedTask), "눈치게임은 길드당 하나만 시작");
cancelNunchi.CancelChannel(88);
Check(cancelNunchi.TryStart(77, 99, [1, 2], TimeSpan.FromMinutes(1), _ => Task.CompletedTask), "눈치게임 채널 삭제 시 진행 상태 정리");
var lotteryRound = new LotteryRound([1, 2, 3], 2, new Random(1));
var lotteryFirst = lotteryRound.Draw(1);
Check((lotteryFirst is LotteryDrawResult.Winner or LotteryDrawResult.NotWinner) && lotteryRound.Draw(1) == LotteryDrawResult.AlreadyDrawn &&
      lotteryRound.Draw(4) == LotteryDrawResult.NotParticipant && lotteryRound.RevealRemaining().Count == 2 && lotteryRound.AllRevealed,
    "당첨뽑기는 참가자별 한 번만 결과를 공개하고 미참가자를 거부");
var concurrentLottery = new LotteryRound([1, 2], 1, new Random(2));
var acceptedDraws = 0;
Parallel.For(0, 50, _ =>
{
    if (concurrentLottery.Draw(1) is LotteryDrawResult.Winner or LotteryDrawResult.NotWinner) Interlocked.Increment(ref acceptedDraws);
});
Check(acceptedDraws == 1, "당첨뽑기 동시 버튼 입력은 한 번만 결과를 공개");
var lotteryService = new LotteryService();
var lotteryAnnouncements = 0;
Check(lotteryService.TryStart(88, 100, [1, 2], 1, TimeSpan.FromMinutes(1), _ => { Interlocked.Increment(ref lotteryAnnouncements); return Task.CompletedTask; }) &&
      !lotteryService.TryStart(88, 101, [3], 1, TimeSpan.FromMinutes(1), _ => Task.CompletedTask), "당첨뽑기는 길드당 하나만 시작");
Check(await lotteryService.EndAsync(88, "테스트 종료") && lotteryAnnouncements == 1 && !await lotteryService.EndAsync(88, "중복 종료"), "당첨뽑기 종료는 남은 결과를 한 번만 공개");
var liarVotes = new LiarGameRound([1, 2, 3]);
Check(liarVotes.VoteAnswer(1, true) && liarVotes.VoteAnswer(2, false) && !liarVotes.VoteAnswer(1, false) &&
      liarVotes.MissingAnswers.SequenceEqual(new ulong[] { 3 }), "라이어게임 O/X 투표는 참가자 한 명당 한 번과 미투표자를 처리");
Check(liarVotes.Accuse(1, 3) && liarVotes.Accuse(2, 3) && liarVotes.Accuse(3, 1) && liarVotes.Decide(3).LiarFound,
    "라이어게임 최다 지목 라이어 판정");
var liarTie = new LiarGameRound([1, 2, 3, 4]);
Check(liarTie.Accuse(1, 2) && liarTie.Accuse(2, 1) && liarTie.Accuse(3, 2) && liarTie.Accuse(4, 1) && !liarTie.Decide(3).LiarFound,
    "라이어게임 지목 동률은 라이어 승리");
var liarNoVote = new LiarGameRound([1, 2, 3]);
Check(!liarNoVote.Decide(1).LiarFound, "라이어게임 지목자가 없으면 라이어 승리");
await RuneSearchTests.RunAsync();
var longText = new string('가', 1899) + "😀" + new string('나', 4000) + "\n마지막";
var messages = RuneSearch.SplitMessages(longText);
Check(messages.All(x => x.Length is > 0 and <= 1900 && !char.IsHighSurrogate(x[^1])) && string.Concat(messages) == longText, "긴 결과 누락 없이 분할 및 이모지 보존");
var quizPool = TestRunes.Table(
    "2,전설,무기,전사,첫 룬,효과 1\n2,전설,방어구,궁수,두 룬,효과 2\n2,신화,장신구,마법사,장신구 룬,효과 3\n2,신화,장신구,,클래스 없음,효과 4\n1,신화,장신구,마법사,이전 시즌,효과 5");
var picked = QuizQuestions.Pick(QuizTopic.Season2RuneEffect, quizPool.Items, 2);
Check(picked.Count == 2 && picked.All(x => x.Answer is "첫 룬" or "두 룬" or "장신구 룬" or "클래스 없음"), "시즌2 유효 룬만 출제");
Check(QuizQuestions.NormalizeAnswer(" 첫  룬 ") == QuizQuestions.NormalizeAnswer("첫룬"), "퀴즈 정답 띄어쓰기 무시");
Check(QuizQuestions.NormalizeAnswer("ABC") == QuizQuestions.NormalizeAnswer("abc"), "퀴즈 정답 영문 대소문자 무시");
Check(QuizQuestions.Pick(QuizTopic.Season2RuneEffect, quizPool.Items, 99).Count == 4, "출제 가능 수만큼 자동 조정");
var accessoryEffect = QuizQuestions.Pick(QuizTopic.Season2AccessoryRuneEffect, quizPool.Items, 99);
Check(accessoryEffect.Count == 2 && accessoryEffect.All(x => x.Answer is "장신구 룬" or "클래스 없음"), "시즌2 장신구 룬 효과로 이름 출제");
var nonAccessoryEffect = QuizQuestions.Pick(QuizTopic.Season2NonAccessoryRuneEffect, quizPool.Items, 99);
Check(nonAccessoryEffect.Count == 2 && nonAccessoryEffect.All(x => x.Answer is "첫 룬" or "두 룬"), "시즌2 장신구를 제외한 룬 효과로 이름 출제");
var accessoryClass = QuizQuestions.Pick(QuizTopic.Season2AccessoryRuneNameClass, quizPool.Items, 99);
Check(accessoryClass.Count == 1 && accessoryClass[0] == new QuizQuestion("장신구 룬", "마법사"), "클래스가 있는 시즌2 장신구 룬 이름으로 클래스 출제");
var plusName = TestRunes.Table("2,전설,무기,전사,폭염+,효과");
Check(QuizQuestions.Pick(QuizTopic.Season2RuneEffect, plusName.Items, 1)[0].Answer == "폭염", "정답 표시에서 플러스 제거");
var trueFalsePool = TestRunes.Table(
    "2,전설,무기,전사,무기 하나,무기 효과 하나\n2,전설,무기,전사,무기 둘,무기 효과 둘\n2,전설,방어구,궁수,방어구 하나,방어구 효과 하나\n2,전설,방어구,궁수,방어구 둘,방어구 효과 둘\n2,전설,장신구,마법사,장신구 하나,장신구 효과 하나");
var trueFalseQuestions = TrueFalseQuestions.Pick(TrueFalseTopic.Season2WeaponRune, trueFalsePool.Items, 99);
Check(trueFalseQuestions.Count == 2 && trueFalseQuestions.All(q => q.Prompt.Contains("무기") && !q.Prompt.Contains("방어구 효과")), "진혹거퀴즈는 같은 분류의 룬 효과만 출제");
var reactionRound = new TrueFalseRound(true, TimeSpan.FromSeconds(30));
reactionRound.Submit(1, true);
reactionRound.Submit(2, false);
reactionRound.Submit(3, true);
Check(reactionRound.Submit(3, false) == TrueFalseChoiceResult.AlreadySelected && reactionRound.CloseAndGetWinners().SequenceEqual(new ulong[] { 1, 3 }), "진혹거퀴즈는 첫 버튼 선택 하나만 채점");
var concurrentReactionRound = new TrueFalseRound(false, TimeSpan.FromSeconds(30));
Parallel.For(1, 51, userId => concurrentReactionRound.Submit((ulong)userId, false));
Check(concurrentReactionRound.CloseAndGetWinners().Count == 50, "진혹거퀴즈 동시 정답 버튼을 모두 채점");
var round = new QuizRound("두 룬", 100, TimeSpan.FromSeconds(30));
Check(round.Submit(1, 99, "두 룬") == false, "문제 이전 메시지 무시");
Check(round.Submit(1, 101, " 두룬 "), "정답 선착순 처리");
Check(round.Submit(2, 102, "두 룬") == false, "한 문제 한 명만 정답 처리");
round.Close();
var normalized = QuizQuestions.NormalizeAnswer("두 룬");
Check(normalized == "두룬", "퀴즈 정답 정규화");

// NPC·지역·클래스는 게임 데이터 저장소(World/UnpackWorldDataset, CombatJob)에서 받은 목록을 씁니다.
Molly.World.NpcData[] quizNpcs = [new("Glenis", "글리니스", ["던바튼"], "Sprites/NPCProfile/Glenis.png"), new("MerchantCat", "고양이 상인", ["구름 황야", "얼음 협곡"], null)];
Molly.World.RegionData[] quizRegions = [new("Dunbarton", "던바튼", "마을"), new("SenMag", "센마이 평원", "사냥터")];
Molly.Classes.ClassData[] quizClasses = [new("HighWarrior", "전사"), new("HighMage", "마법사")];
var npcQuestions = QuizQuestions.PickConsonant(ConsonantTopic.Npc, quizPool.Items, quizNpcs, quizRegions, [], 10);
Check(npcQuestions.Count == 2 && npcQuestions.Any(q => q.Prompt.Contains("종류: **NPC**") && q.Prompt.Contains("지역: 구름 황야, 얼음 협곡")) && npcQuestions.All(q => q.Prompt.Contains("자음:") && q.Image is null),
    "NPC 자음·배치 지역 힌트(여러 지역은 모두 표시)");
var regionQuestions = QuizQuestions.PickConsonant(ConsonantTopic.Region, quizPool.Items, quizNpcs, quizRegions, [], 10);
Check(regionQuestions.Count == 2 && regionQuestions.All(q => q.Prompt.Contains("종류: **지역**")) && regionQuestions.Any(q => q.Prompt.Contains("분류: 사냥터")), "지역 자음·분류 힌트");
var classQuestions = QuizQuestions.PickConsonant(ConsonantTopic.Class, quizPool.Items, [], [], quizClasses, 10);
Check(classQuestions.Count == 2 && classQuestions.All(q => q.Prompt.Contains("종류: **클래스**") && !q.Prompt.Contains("💡 힌트")), "클래스 자음과 힌트 없음");
Check(QuizQuestions.UsesClasses(ConsonantTopic.Class) && QuizQuestions.UsesClasses(ConsonantTopic.NpcClassRegion) && !QuizQuestions.UsesClasses(ConsonantTopic.Npc) && !QuizQuestions.UsesClasses(ConsonantTopic.Region),
    "클래스가 들어가는 종목만 게임 데이터 클래스가 필요");
Check(QuizQuestions.UsesWorld(ConsonantTopic.Npc) && QuizQuestions.UsesWorld(ConsonantTopic.Region) && QuizQuestions.UsesWorld(ConsonantTopic.NpcClassRegion)
    && !QuizQuestions.UsesWorld(ConsonantTopic.Class) && !QuizQuestions.UsesWorld(ConsonantTopic.Season2Rune), "NPC·지역이 들어가는 종목만 게임 데이터 NPC·지역이 필요");
var runeQuestions = QuizQuestions.PickConsonant(ConsonantTopic.Season2WeaponRune, quizPool.Items, [], [], [], 10);
Check(runeQuestions.Count == 1 && runeQuestions[0].Prompt.Contains("무기룬"), "시즌2 무기룬 자음 힌트");
var mixedQuestions = QuizQuestions.PickConsonant(ConsonantTopic.NpcClassRegion, quizPool.Items, quizNpcs, quizRegions, quizClasses, 99);
Check(mixedQuestions.Count == 6 && mixedQuestions.Select(q => q.Prompt).Any(x => x.Contains("NPC")) && mixedQuestions.Select(q => q.Prompt).Any(x => x.Contains("클래스")) && mixedQuestions.Select(q => q.Prompt).Any(x => x.Contains("지역")), "NPC·클래스·지역 혼합 출제");

byte[] fakePng = [0x89, 0x50, 0x4E, 0x47];
Molly.World.NpcData[] imageNpcs =
[
    new("Glenis", "글리니스", ["던바튼"], "Sprites/NPCProfile/Glenis.png"),
    new("NoImage", "실루엣", ["던바튼"], null),
    new("Mercenary_A", "용병", ["콜헨"], "Sprites/NPCProfile/Gang_01.png"),
    new("Mercenary_B", "여행자", ["콜헨"], "Sprites/NPCProfile/Gang_01.png"),
    new("Missing", "받지 못함", ["콜헨"], "Sprites/NPCProfile/Missing.png"),
];
var npcImageQuestions = QuizQuestions.PickImage(ImageQuizTopic.Npc, [], imageNpcs, _ => null, path => path.EndsWith("Missing.png") ? null : fakePng, 99);
Check(npcImageQuestions.Count == 1 && npcImageQuestions[0] is { Answer: "글리니스", Image: not null } q0 && q0.Prompt.Contains("종류: **NPC**") && q0.Prompt.Contains("지역: 던바튼") && !q0.Prompt.Contains("자음"),
    "NPC 이미지 문제는 이미지 없는·받지 못한·같은 그림을 나눠 쓰는 NPC를 빼고 지역 힌트만 표시");
var classImageQuestions = QuizQuestions.PickImage(ImageQuizTopic.Class, quizClasses, [], id => id == "HighWarrior" ? fakePng : null, _ => null, 99);
Check(classImageQuestions.Count == 1 && classImageQuestions[0].Answer == "전사" && classImageQuestions[0].Prompt == "종류: **클래스**", "클래스 이미지 문제는 아이콘이 있는 클래스만, 힌트 없이 출제");
Check(QuizQuestions.PickImage(ImageQuizTopic.Class, quizClasses, [], _ => fakePng, _ => null, 1).Count == 1, "이미지퀴즈 문제수 제한");
try { QuizQuestions.PickImage(ImageQuizTopic.Npc, [], imageNpcs, _ => null, _ => null, 10); throw new Exception("이미지가 하나도 없으면 출제 거부"); }
catch (ArgumentException) { Console.WriteLine("PASS 이미지가 하나도 없으면 출제 거부"); }

var skillQuizEntries = new Molly.SkillQuiz.SkillQuizEntry[]
{
    new("Warrior", "전사", "Slash", "베기", false, "slash.png", false),
    new("Warrior", "전사", "SlashRune", "강화 베기", false, "slash-rune.png", true), // 같은 PNG: 기본 대표
    new("Mage", "마법사", "Fire", "파이어볼트", false, "fire.png", false),
    new("Mage", "마법사", "MagicMastery", "전투숙련", true, "shared.png", false),
    new("Knight", "기사", "Guard", "가드", true, "shared.png", false), // 클래스 간 공유: 제외
};
var imageBySkill = new Dictionary<string, byte[]> { ["slash.png"] = fakePng, ["slash-rune.png"] = fakePng, ["fire.png"] = [1, 2, 3], ["shared.png"] = [7, 7, 7] };
var skillQuestions = QuizQuestions.PickSkillImage(skillQuizEntries, path => imageBySkill[path], 10);
Check(skillQuestions.Count == 2 && skillQuestions.Select(x => x.Answer).Order().SequenceEqual(["마법사", "전사"]) &&
      skillQuestions.Any(x => x.Prompt.Contains("종류: **액티브**") && x.TimedHint == "베기" && x.AnswerReveal == "전사 · 스킬: 베기"),
    "스킬 아이콘은 같은 클래스 중복을 합치고 공유 이미지를 빼며 힌트·정답을 고정");

var storageDir = Path.Combine(Path.GetTempPath(), "molly-storage-tests-" + Guid.NewGuid().ToString("N"));
try
{
    var legacyDir = Path.Combine(storageDir, "eventexpirealertsetting");
    Directory.CreateDirectory(legacyDir);
    await File.WriteAllTextAsync(Path.Combine(legacyDir, "123.json"), "{\"enabled\":true,\"channelId\":456,\"hoursBefore\":12,\"lastAlertAtKst\":null}");
    var settingsStore = new EventExpireAlertSettingStore(storageDir);
    await settingsStore.InitializeAsync();
    var migrated = await settingsStore.LoadAsync(123);
    Check(migrated is { Enabled: true, ChannelId: 456, HoursBefore: 12 } && !File.Exists(Path.Combine(legacyDir, "123.json")), "기존 이벤트 알림 JSON을 SQLite로 이전 후 삭제");
    await settingsStore.SaveAsync(789, new EventExpireAlertSetting { Enabled = false, ChannelId = 987, HoursBefore = 24 });
    Check((await settingsStore.GetAllGuildIdsAsync()).SequenceEqual(new ulong[] { 123, 789 }) && (await settingsStore.LoadAsync(789))?.ChannelId == 987, "SQLite 이벤트 알림 설정 저장·조회");
    // 기본 서버: 고른 서버 > 디스코드 서버별 /기본서버지정 > 칼릭스. 다시 지정하면 덮어쓰고, 다른 디스코드 서버에는 영향이 없다.
    var defaultServerStore = new GuildDefaultServerStore(databasePath: Path.Combine(storageDir, "database", "molly.sqlite"));
    await defaultServerStore.InitializeAsync();
    Check(await defaultServerStore.LoadAsync(10) is null && await defaultServerStore.ResolveAsync(10, 0) == MobiServer.칼릭스
        && await defaultServerStore.ResolveAsync(null, 0) == MobiServer.칼릭스,
        "기본 서버를 지정하지 않은 디스코드 서버와 DM은 서버를 비우면 칼릭스로 조회한다");
    await defaultServerStore.SaveAsync(10, MobiServer.데이안);
    await defaultServerStore.SaveAsync(10, MobiServer.몰리);
    Check(await defaultServerStore.LoadAsync(10) == MobiServer.몰리 && await defaultServerStore.ResolveAsync(10, 0) == MobiServer.몰리
        && await defaultServerStore.ResolveAsync(10, MobiServer.라사) == MobiServer.라사 && await defaultServerStore.ResolveAsync(11, 0) == MobiServer.칼릭스,
        "기본서버지정은 디스코드 서버별로 덮어써 저장되고, 직접 고른 서버가 기본 서버보다 우선한다");
    var characterStore = new RegisteredCharacterStore(databasePath: Path.Combine(storageDir, "database", "molly.sqlite"));
    await characterStore.InitializeAsync();
    await characterStore.SaveAsync(new RegisteredCharacter(100, MobiServer.몰리, "첫캐릭터", DateTimeOffset.UnixEpoch));
    await characterStore.SaveAsync(new RegisteredCharacter(100, MobiServer.칼릭스, "바꾼캐릭터", DateTimeOffset.UnixEpoch.AddDays(1)));
    var registeredCharacter = await characterStore.LoadAsync(100);
    Check(registeredCharacter is { Server: MobiServer.칼릭스, CharacterName: "바꾼캐릭터" }, "캐릭터 등록은 길드와 무관하게 Discord 사용자별로 저장·갱신");
    await characterStore.SaveAsync(new RegisteredCharacter(200, MobiServer.몰리, "둘째", DateTimeOffset.UnixEpoch, "thief", 5000));
    var allCharacters = await characterStore.LoadAllAsync();
    Check(allCharacters.Count == 2 && allCharacters[0] is { DiscordUserId: 100, CharacterName: "바꾼캐릭터" }
        && allCharacters[1] is { DiscordUserId: 200, Server: MobiServer.몰리, ClassId: "thief", CombatPower: 5000 },
        "등록 현황용 전체 조회는 사용자마다 마지막 등록 캐릭터 하나만 돌려준다");
    var statusPages = DiscordBot_Molly.Commands.CharacterRegistrationStatusCommand.Format("몰리길드",
        [("@가", new RegisteredCharacter(1, MobiServer.칼릭스, "약한캐릭", DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), "thief", 1000)),
         ("@나", new RegisteredCharacter(2, MobiServer.몰리, "모름", DateTimeOffset.UnixEpoch)),
         ("@다", new RegisteredCharacter(3, MobiServer.칼릭스, "센캐릭", DateTimeOffset.UnixEpoch, "thief", 99999))],
        id => id == "thief" ? "도적" : id);
    var statusLines = statusPages[0].Split('\n');
    Check(statusPages.Count == 1 && statusLines[0] == "📋 **몰리길드 캐릭터 등록 현황** · 3명" && statusLines[1] == "도적 2 · 클래스 확인 전 1"
        && statusLines[3] == "1. @다 — [칼릭스] 센캐릭 · 도적 · ⚔️ 99,999 · 등록 <t:0:d>"
        && statusLines[4] == "2. @가 — [칼릭스] 약한캐릭 · 도적 · ⚔️ 1,000 · 등록 <t:1700000000:d>"
        && statusLines[5] == "3. @나 — [몰리] 모름 · 클래스 확인 전 · ⚔️ - · 등록 <t:0:d>",
        "캐릭터 등록 현황은 인원·클래스별 인원과 전투력 높은 순 목록을 보여주고, 전투력을 모르면 맨 뒤에 둔다");
    Check(DiscordBot_Molly.Commands.CharacterRegistrationStatusCommand.Format("몰리길드", [], id => id).Single().EndsWith("등록한 멤버가 없어요."),
        "등록한 멤버가 없으면 그대로 안내한다");
    var manyPages = DiscordBot_Molly.Commands.CharacterRegistrationStatusCommand.Format("몰리길드",
        Enumerable.Range(1, 100).Select(i => ("<@" + (100_000_000_000_000_000UL + (ulong)i) + ">", new RegisteredCharacter((ulong)i, MobiServer.칼릭스, "캐릭터" + i, DateTimeOffset.UnixEpoch, "thief", i))).ToList(),
        id => "<:class_thief:1234567890123456789>도적");
    Check(manyPages.Count > 1 && manyPages.All(p => p.Length <= 2000) && manyPages.Sum(p => p.Split('\n').Count(l => l.Contains(" — ["))) == 100,
        "등록 현황이 길면 2000자 이하 메시지 여러 개로 나누고 빠지는 멤버가 없다");
    var recordStore = new BattleRecordStore(databasePath: Path.Combine(storageDir, "database", "molly.sqlite"));
    await recordStore.InitializeAsync();
    await recordStore.RecordAsync(100, "thief", BattleRecordStore.Result.Win);
    await recordStore.RecordAsync(100, "thief", BattleRecordStore.Result.Win);
    await recordStore.RecordAsync(100, "thief", BattleRecordStore.Result.Loss);
    await recordStore.RecordAsync(100, "healer", BattleRecordStore.Result.Draw);
    await recordStore.RecordAsync(200, "thief", BattleRecordStore.Result.Loss);
    var records100 = await recordStore.LoadAsync(100);
    Check(records100.SequenceEqual(new[] { new BattleClassRecord("thief", 2, 1, 0), new BattleClassRecord("healer", 0, 0, 1) })
        && (await recordStore.LoadAsync(200)).SequenceEqual(new[] { new BattleClassRecord("thief", 0, 1, 0) }),
        "배틀 전적은 사용자·클래스별로 누적되고 판수가 많은 클래스부터 불러온다");
    await recordStore.InitializeAsync();
    Check((await recordStore.DeleteAllAsync(100)) == 2 && (await recordStore.LoadAsync(100)).Count == 0 && (await recordStore.LoadAsync(200)).Count == 1,
        "캐릭터를 바꿀 때 지우는 전적은 그 사용자의 모든 클래스뿐이고 다른 사용자 전적은 남는다");
    var recordText = DiscordBot_Molly.Commands.BattleRecordCommand.Format("@종잇장",
        new RegisteredCharacter(100, MobiServer.칼릭스, "종잇장", DateTimeOffset.UnixEpoch, "thief", 12345, 23456, 3456, DateTimeOffset.FromUnixTimeSeconds(1_800_000_000)),
        records100, id => id == "thief" ? "도적" : "힐러");
    var recordLines = recordText.Split('\n');
    Check(recordLines[0] == "📜 **@종잇장의 배틀 전적**" && recordLines[1] == "[칼릭스] 종잇장 · 도적"
        && recordLines[2] == "⚔️ 전투력 12,345 · 🌱 생활력 23,456 · 💕 매력 3,456 (랭킹 기준 <t:1800000000:R>)"
        && recordLines[4] == "📊 **전적**"
        && recordText.Contains("도적 2승 1패 · 승률 66.7%") && recordText.Contains("힐러 0승 0패 1무 · 승률 0.0%") && recordText.EndsWith("**합계** 2승 1패 1무 · 승률 50.0%"),
        "전적은 맨 위에 현재 클래스와 전투력·생활력·매력, 아래에 클래스별 전적과 합계를 보여준다");
    Check(DiscordBot_Molly.Commands.BattleRecordCommand.Format("@새내기", new RegisteredCharacter(300, MobiServer.몰리, "새내기", DateTimeOffset.UnixEpoch), [], id => id).EndsWith("아직 배틀 전적이 없어요.")
        && DiscordBot_Molly.Commands.BattleRecordCommand.Format("@새내기", new RegisteredCharacter(300, MobiServer.몰리, "새내기", DateTimeOffset.UnixEpoch), [], id => id).Contains("클래스 확인 전"),
        "전적이 없거나 클래스를 아직 모르면 그대로 안내한다");
    Check(DiscordBot_Molly.Commands.CharacterRegistrationCommand.ConfirmMessage(new RegisteredCharacter(100, MobiServer.몰리, "첫캐릭터", DateTimeOffset.UnixEpoch), "칼릭스", "바꾼캐릭터", records100)
        .Contains("[몰리] `첫캐릭터`") && DiscordBot_Molly.Commands.CharacterRegistrationCommand.ConfirmMessage(new RegisteredCharacter(100, MobiServer.몰리, "첫캐릭터", DateTimeOffset.UnixEpoch), "칼릭스", "바꾼캐릭터", records100).Contains("클래스 2개, 4전)이 **모두 삭제**"),
        "다른 캐릭터로 바꿀 때 이전 캐릭터와 지워질 전적 수를 알려주고 확인을 받는다");
    await File.WriteAllTextAsync(Path.Combine(legacyDir, "999.json"), "{broken");
    await settingsStore.InitializeAsync();
    Check(File.Exists(Path.Combine(legacyDir, "999.json")), "손상된 기존 JSON은 삭제하지 않고 다음 이전을 위해 유지");
}
finally { Directory.Delete(storageDir, recursive: true); }
await QuizFlowTests.RunAsync();
await MobiEventTests.RunAsync();
await MobiLifeTests.RunAsync();
await UnpackRepoTests.RunAsync();
await RuneUnpackTests.RunAsync();
await UnpackDataTests.RunAsync();
await RuneEnhanceTests.RunAsync();
await WorldDataTests.RunAsync();
await MessageBottleDataTests.RunAsync();
await LifeSkillDataTests.RunAsync();
await ShopDataTests.RunAsync();
await BattleGameDataTests.RunAsync();
await HokhanMarketTests.RunAsync();
await HokhanCostTests.RunAsync();
await KeywordMarketTests.RunAsync();
MarketTrendTests.Run();
MagicResistanceTests.Run();
CrossbowBattleTests.Run();
HealerBattleTests.Run();
ThiefBattleTests.Run();
IceMageBattleTests.Run();
FireMageBattleTests.Run();
WarriorBattleTests.Run();
ArcherBattleTests.Run();
MageBattleTests.Run();
GreatswordWarriorBattleTests.Run();
DualBladeBattleTests.Run();
BardBattleTests.Run();
LifeSkillBattleTests.Run();
SkillAiBattleTests.Run();
await ClassIconTests.RunAsync();
await CurrencyTests.RunAsync();
await AttendanceTests.RunAsync();
await PredictionTests.RunAsync();
await OfficialNewsTests.RunAsync();
await MaintenanceAlertTests.RunAsync();
await MollyStatusTests.RunAsync();
var battleRules = new Dictionary<string, BattleRule>
{
    ["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100", ""), ["base_attack"] = new("base_attack", "전투능력치", "number", "40", ""), ["base_defense"] = new("base_defense", "전투능력치", "number", "0", ""),
    ["power_scale_exponent"] = new("power_scale_exponent", "전투능력치", "number", "0.5", ""), ["power_scale_min"] = new("power_scale_min", "전투능력치", "number", "0.75", ""), ["power_scale_max"] = new("power_scale_max", "전투능력치", "number", "1.25", ""),
    ["defense_coefficient"] = new("defense_coefficient", "피해", "number", "1", ""), ["damage_variance_min"] = new("damage_variance_min", "피해", "number", "1", ""), ["damage_variance_max"] = new("damage_variance_max", "피해", "number", "1", ""), ["fixed_damage_scale"] = new("fixed_damage_scale", "피해", "number", "1", ""), ["base_critical_chance"] = new("base_critical_chance", "치명타", "number", "0", ""), ["critical_damage_multiplier"] = new("critical_damage_multiplier", "치명타", "number", "1.5", ""),
    ["max_major_actions"] = new("max_major_actions", "종료", "integer", "16", ""), ["draw_hp_ratio_threshold"] = new("draw_hp_ratio_threshold", "종료", "number", "0.05", ""), ["break_gauge_maximum"] = new("break_gauge_maximum", "브레이크", "integer", "1", ""), ["break_duration_turns"] = new("break_duration_turns", "브레이크", "integer", "2", ""), ["target_release_evasion_chance"] = new("target_release_evasion_chance", "상태효과", "number", "1", "")
    , ["normal_attack_multiplier"] = new("normal_attack_multiplier", "피해", "number", "1.3", ""), ["skill_damage_min_multiplier"] = new("skill_damage_min_multiplier", "피해", "number", "1.7", ""), ["skill_damage_max_multiplier"] = new("skill_damage_max_multiplier", "피해", "number", "2.1", ""), ["ultimate_damage_multiplier"] = new("ultimate_damage_multiplier", "피해", "number", "2.4", ""), ["minimum_skill_cooldown"] = new("minimum_skill_cooldown", "행동", "integer", "2", ""), ["skill_heal_min_multiplier"] = new("skill_heal_min_multiplier", "회복", "number", "1.5", ""), ["skill_heal_max_multiplier"] = new("skill_heal_max_multiplier", "회복", "number", "2.0", ""), ["ultimate_heal_multiplier"] = new("ultimate_heal_multiplier", "회복", "number", "2.4", ""), ["max_surprise_events_per_actor"] = new("max_surprise_events_per_actor", "돌발", "integer", "2", ""), ["surprise_event_global_cooldown"] = new("surprise_event_global_cooldown", "돌발", "integer", "2", ""), ["life_surprise_hp_ratio_threshold"] = new("life_surprise_hp_ratio_threshold", "돌발", "number", "0.5", ""), ["life_surprise_heal_ratio"] = new("life_surprise_heal_ratio", "돌발", "number", "0.08", ""), ["charm_surprise_damage_multiplier"] = new("charm_surprise_damage_multiplier", "돌발", "number", "1.3", ""), ["life_surprise_base_chance"] = new("life_surprise_base_chance", "돌발", "number", "0.2", ""), ["life_surprise_stat_reference"] = new("life_surprise_stat_reference", "돌발", "number", "100000", ""), ["life_surprise_stat_coefficient"] = new("life_surprise_stat_coefficient", "돌발", "number", "0.1", ""), ["life_surprise_max_chance"] = new("life_surprise_max_chance", "돌발", "number", "0.35", ""), ["charm_surprise_base_chance"] = new("charm_surprise_base_chance", "돌발", "number", "0.2", ""), ["charm_surprise_stat_reference"] = new("charm_surprise_stat_reference", "돌발", "number", "100000", ""), ["charm_surprise_stat_coefficient"] = new("charm_surprise_stat_coefficient", "돌발", "number", "0.1", ""), ["charm_surprise_max_chance"] = new("charm_surprise_max_chance", "돌발", "number", "0.35", ""), ["additional_hit_chance"] = new("additional_hit_chance", "추가타", "number", "0", ""), ["additional_hit_damage_ratio"] = new("additional_hit_damage_ratio", "추가타", "number", "0.35", "")
};
var battleSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", Array.Empty<string>()) }, Skills = new Dictionary<string, BattleSkill>(), LoadedAt = DateTimeOffset.UtcNow };
var fixedRandom = new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(0.5d, 200)));
var battle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), battleSnapshot, fixedRandom);
Check(battle.Outcome == BattleOutcome.FighterAWin && battle.MajorActions == 3 && battle.Events.Count(x => x.Type == "DamageDealt") == 3, "배틀 엔진은 고정 난수에서 동일한 일반 공격 결과를 생성");
var battleSessions = new BattleSessions();
Check(battleSessions.TryEnter(1, out var firstSession) && !battleSessions.TryEnter(1, out _) && battleSessions.TryStop(1) && firstSession.IsStopRequested && firstSession.CancellationToken.IsCancellationRequested,
    "배틀 세션은 길드당 하나만 진행하고 강제 종료 신호를 전달");
battleSessions.Leave(1, firstSession);
Check(battleSessions.TryEnter(1, out var nextSession), "종료된 배틀 세션은 같은 길드에서 새 배틀을 시작할 수 있다");
battleSessions.Leave(1, nextSession);
var impactRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
impactRules["base_attack"] = new("base_attack", "전투능력치", "number", "20", "");
impactRules["base_critical_chance"] = new("base_critical_chance", "치명타", "number", "1", "");
impactRules["additional_hit_chance"] = new("additional_hit_chance", "추가타", "number", "1", "");
var strikeEffect = new BattleEffect("strike_damage", 1, "피해", "상대", 0, 2, 1, 0, null, 0, null, null, null, null, null, null, null, null);
var strike = new BattleSkill("strike", "시험 일격", "일반", null, true, 2, 0, 1, 1, [strikeEffect]);
var impactSnapshot = new BattleDataSnapshot { Rules = impactRules, Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["strike"] = strike }, LoadedAt = DateTimeOffset.UtcNow };
var impactBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), impactSnapshot, new FixedBattleRandom(new[] { 0d, .9d, 0d, .5d, 0d, 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var firstTwoHits = impactBattle.Events.Where(x => x.Type == "DamageDealt" && x.Actor == "A").Take(2).ToArray();
Check(impactBattle.Events.Any(x => x.Type == "CriticalHit") && impactBattle.Events.Any(x => x.Type == "AdditionalHit") && firstTwoHits.Length == 2 && firstTwoHits.Sum(x => x.Amount ?? 0) < 80, "효과 행의 다단 피해를 타수만큼 분배하고 치명타·추가타를 처리");
var statusStrike = new BattleSkill("status_strike", "현기증 일격", "일반", null, true, 2, 0, 1, 1,
    [new BattleEffect("apply_dizziness", 1, "상태효과", "상대", 0, 1, 1, 3, "dizziness", 1, null, null, null, null, null, null, null, null), new BattleEffect("refresh_dizziness", 2, "상태효과", "상대", 0, 1, 1, 3, "dizziness", 1, null, null, null, null, null, null, null, null), new BattleEffect("dizzy_damage", 3, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var statusBaseSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["status_strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["status_strike"] = statusStrike }, LoadedAt = DateTimeOffset.UtcNow };
var statusSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = statusBaseSnapshot.Classes, Skills = statusBaseSnapshot.Skills, Statuses = new Dictionary<string, BattleStatus> { ["dizziness"] = new("dizziness", "현기증", "받는피해증가", .15, "받는 피해가 15% 증가") }, LoadedAt = DateTimeOffset.UtcNow };
var statusRandom = new[] { 0d, .5d, .5d, .5d, .5d }.Concat(Enumerable.Repeat(.5d, 100));
var baselineDamage = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), statusBaseSnapshot, new FixedBattleRandom(statusRandom)).Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
var statusBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), statusSnapshot, new FixedBattleRandom(statusRandom));
var statusDamage = statusBattle.Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
Check(statusBattle.Events.Count(x => x.Type == "StatusApplied" && x.Actor == "B" && x.Detail == "현기증" && x.Amount == 3) == 1 && statusDamage > baselineDamage, "상태효과 시트의 받는 피해 증가와 중복 적용 로그 억제를 처리");
var fixedStrike = new BattleSkill("fixed_strike", "고정 피해", "일반", null, true, 4, 0, 1, 1, [new BattleEffect("fixed", 1, "피해", "상대", 50, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var fixedSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["fixed"] = new("fixed", "고정", ["fixed_strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["fixed_strike"] = fixedStrike }, LoadedAt = DateTimeOffset.UtcNow };
var fixedBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "fixed", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "fixed", 100, 0, 0), fixedSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(fixedBattle.Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount == 50, "고정값이 있는 피해 효과는 시트의 표시 수치를 사용한다");
var feignEvade = new BattleSkill("feign_evade", "죽은 척", "일반", null, true, 5, 0, 1, 1, [new BattleEffect("release", 1, "대상해제", "자신", 0, 1, 1, 1, "feign_release", 1, null, null, null, null, null, null, null, null)]);
var evadeSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["feign"] = new("feign", "죽은 척", ["feign_evade"]), ["target"] = new("target", "대상", Array.Empty<string>()) }, Skills = new Dictionary<string, BattleSkill> { ["feign_evade"] = feignEvade }, Statuses = new Dictionary<string, BattleStatus> { ["feign_release"] = new("feign_release", "죽은 척", "대상해제", 0, "다음 공격 회피") }, LoadedAt = DateTimeOffset.UtcNow };
var evadeBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "feign", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), evadeSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(evadeBattle.Events.Any(x => x.Type == "AttackEvaded" && x.Actor == "B" && x.Target == "A"), "대상 해제 상태는 다음 상대 공격을 회피 판정한다");
var heat = new BattleResource("performance_heat", "공연의 열기", "중첩", 5, 0, 0, "가산");
var finaleStart = new BattleSkill("test_finale", "피날레", "궁극기", null, true, 0, 0, 1, 1, [new BattleEffect("heat", 1, "자원설정", "자신", 5, 1, 1, 0, "performance_heat", 0, null, null, null, null, null, null, null, null)]);
var finaleFinish = new BattleSkill("test_finale_finish", "피날레: 마무리", "파생", "test_finale", true, 0, 0, 1, 1, [new BattleEffect("heat_damage", 1, "추가피해", "상대", 250, 1, 1, 0, null, 0, null, null, null, null, null, null, "performance_heat", "소모중첩배율")], "performance_heat", "전부");
var finaleSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["finale"] = new("finale", "피날레", ["test_finale"]) }, Skills = new Dictionary<string, BattleSkill> { ["test_finale"] = finaleStart, ["test_finale_finish"] = finaleFinish }, Resources = new Dictionary<string, BattleResource> { ["performance_heat"] = heat }, Derivations = [new BattleDerivation("finish", "test_finale", "test_finale_finish", "조건", 0, 1, "자원보유", "performance_heat>0", false, "재사용 시", 100)], LoadedAt = DateTimeOffset.UtcNow };
var finaleBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "finale", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "finale", 100, 0, 0), finaleSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(finaleBattle.Events.Any(x => x.Type == "AdditionalDamage" && x.Actor == "A" && x.Amount == 1250) && finaleBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "공연의 열기 -5 (현재 0)"), "피날레 마무리는 열기 중첩으로 추가 피해를 계산한 뒤 모두 소모한다");
var breakSkill = new BattleSkill("break_skill", "브레이크 일격", "일반", null, true, 4, 0, 1, 1, [new BattleEffect("break", 1, "브레이크피해", "상대", 1, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var breakSnapshot = new BattleDataSnapshot
{
    Rules = battleRules,
    Classes = new Dictionary<string, BattleClass> { ["breaker"] = new("breaker", "브레이커", ["break_skill"]), ["target"] = new("target", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["break_skill"] = breakSkill },
    Statuses = new Dictionary<string, BattleStatus> { ["break_broken"] = new("break_broken", "브레이크", "브레이크|받는피해증가", .25, "행동 불가 및 받는 피해 증가"), ["break_immunity"] = new("break_immunity", "브레이크 면역", "브레이크면역", 0, "브레이크를 막음") },
    LoadedAt = DateTimeOffset.UtcNow
};
var breakBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "breaker", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), breakSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(breakBattle.Events.Any(x => x.Type == "BreakActivated" && x.Target == "B") && breakBattle.Events.Any(x => x.Type == "BreakActionLost" && x.Target == "B"), "브레이크 게이지 완성 시 상대 행동을 취소한다");
var multiHitBreakRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
multiHitBreakRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
multiHitBreakRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "60", "");
multiHitBreakRules["break_gauge_maximum"] = new("break_gauge_maximum", "브레이크", "integer", "3", "");
multiHitBreakRules["break_duration_turns"] = new("break_duration_turns", "브레이크", "integer", "1", "");
var multiHitBreakSnapshot = new BattleDataSnapshot { Rules = multiHitBreakRules, Classes = breakSnapshot.Classes, Skills = breakSnapshot.Skills, Statuses = breakSnapshot.Statuses, LoadedAt = DateTimeOffset.UtcNow };
var multiHitBreakBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "breaker", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), multiHitBreakSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 200))));
var gaugeHits = multiHitBreakBattle.Events.Where(x => x.Type == "BreakGaugeChanged" && x.Target == "B").ToArray();
Check(gaugeHits.Length >= 3 && gaugeHits[0].Amount == 1 && gaugeHits[1].Amount == 2 && gaugeHits[2].Amount == 3
    && multiHitBreakBattle.Events.Any(x => x.Type == "BreakActivated" && x.Target == "B"), "브레이크 게이지 3칸은 세 번째 피해에서만 채워진다");
var multiHitBreakActivatedCount = multiHitBreakBattle.Events.Count(x => x.Type == "BreakActivated" && x.Target == "B");
var multiHitBreakActionLostCount = multiHitBreakBattle.Events.Count(x => x.Type == "BreakActionLost" && x.Target == "B");
Check(multiHitBreakActivatedCount >= 1 && multiHitBreakActionLostCount == multiHitBreakActivatedCount, "브레이크 지속 1턴은 발동마다 상대의 행동을 정확히 한 번만 취소한다");
// GitHub Issue #11: 브레이크로 행동을 한 번 잃은 뒤에도 브레이크가 공격자의 다음 행동까지 남고, 상대의 다음 행동 시작에 풀린다.
// 브레이크 중에는 게이지가 오르지 않고 다시 걸어도 행동을 더 잃지 않는다.
// 창 공격: 1) 상대가 브레이크 상태일 때만 주는 피해 50 → 2) 브레이크 대미지 1칸(게이지 1칸이면 바로 브레이크).
var windowSkill = new BattleSkill("window_strike", "틈새 공격", "일반", null, true, 1, 0, 1, 1, [
    new BattleEffect("window_hit", 1, "피해", "상대", 50, 1, 1, 0, null, 0, null, "상대", "상태효과보유", "break_broken", null, null, null, null),
    new BattleEffect("window_break", 2, "브레이크피해", "상대", 1, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null),
    new BattleEffect("window_rebreak", 3, "상태효과", "상대", 0, 1, 1, 1, "break_broken", 1, null, null, null, null, null, null, null, null)]);
var windowRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
windowRules["break_gauge_maximum"] = new("break_gauge_maximum", "브레이크", "integer", "1", "");
windowRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "6", "");
windowRules["break_duration_turns"] = new("break_duration_turns", "브레이크", "integer", "1", "");
windowRules["minimum_skill_cooldown"] = new("minimum_skill_cooldown", "종료", "integer", "1", "");
windowRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
var windowSnapshot = new BattleDataSnapshot { Rules = windowRules, Classes = new Dictionary<string, BattleClass> { ["window"] = new("window", "틈새", ["window_strike"]), ["target"] = new("target", "대상", Array.Empty<string>()) }, Skills = new Dictionary<string, BattleSkill> { ["window_strike"] = windowSkill }, Statuses = breakSnapshot.Statuses, LoadedAt = DateTimeOffset.UtcNow };
var windowEvents = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "window", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), windowSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events;
var windowTurns = new List<List<BattleEvent>>();
foreach (var e in windowEvents) { if (e.Type == "TurnStarted") windowTurns.Add([e]); else if (windowTurns.Count > 0) windowTurns[^1].Add(e); }
// 턴 순서: A(브레이크) → B(행동 상실) → A(브레이크 구간) → B(회복 후 행동) → A(다시 브레이크) → B(행동 상실)
Check(windowTurns[0].Count(x => x.Type == "DamageDealt" && x.Actor == "A") == 0 && windowTurns[0].Any(x => x.Type == "BreakActivated")
    && windowTurns[1].Any(x => x.Type == "BreakActionLost" && x.Target == "B") && !windowTurns[1].Any(x => x.Type == "StatusExpired" && x.Detail == "브레이크")
    && windowTurns[2].Count(x => x.Type == "DamageDealt" && x.Actor == "A") == 1,
    "브레이크로 행동을 잃은 뒤에도 브레이크가 공격자의 다음 행동까지 남아 '상대가 브레이크 상태일 때' 효과가 발동한다");
Check(windowTurns[2].Any(x => x.Type == "BreakGaugeBlocked" && x.Target == "B") && !windowTurns[2].Any(x => x.Type is "BreakGaugeChanged" or "BreakActivated"),
    "브레이크 중에는 브레이크 게이지가 오르지 않는다");
var recoveryTurn = windowTurns[3];
Check(recoveryTurn.FindIndex(x => x.Type == "StatusExpired" && x.Actor == "B" && x.Detail == "브레이크") is >= 0 and var recovered && recoveryTurn.FindIndex(x => x.Type == "NormalAttackUsed" && x.Actor == "B") > recovered
    && windowEvents.Count(x => x.Type == "BreakActionLost") == windowEvents.Count(x => x.Type == "BreakActivated"),
    "브레이크 중 다시 걸어도 행동을 더 잃지 않고, 상대의 다음 행동 시작에 브레이크가 풀린 뒤 행동한다");
// 브레이크 익스텐드(빙결술사 아이시클 섀터): 상대가 익스텐드 전 브레이크 상태이면 커터를 다시 눌러 섀터로 바뀌고,
// 브레이크를 익스텐드 상태(무방비 130%)로 바꿔 행동 상실을 브레이크 지속만큼 한 번 더 준다. 브레이크 한 번에 한 번만 적용된다.
var extendCutter = new BattleSkill("ext_cutter", "커터", "일반", null, true, 1, 0, 1, 1, [
    new BattleEffect("ext_cutter_hit", 1, "피해", "상대", 50, 1, 1, 0, null, 0, null, "상대", "상태효과유형보유", "브레이크", null, null, null, null),
    new BattleEffect("ext_cutter_break", 2, "브레이크피해", "상대", 1, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var extendShatter = new BattleSkill("ext_shatter", "섀터", "파생", "ext_cutter", true, 1, 0, 1, 1, [
    new BattleEffect("ext_shatter_extend", 1, "브레이크익스텐드", "상대", 0, 1, 1, 0, "break_extended", 0, null, null, null, null, null, null, null, null)]);
var extendStatuses = new Dictionary<string, BattleStatus>
{
    ["break_broken"] = new("break_broken", "브레이크", "브레이크|받는피해증가", .2, "행동 불가 및 무방비 대미지 120%"),
    ["break_extended"] = new("break_extended", "브레이크 익스텐드", "브레이크|받는피해증가", .3, "행동 불가 연장 및 무방비 대미지 130%")
};
var extendSnapshot = new BattleDataSnapshot
{
    Rules = windowRules, Statuses = extendStatuses, LoadedAt = DateTimeOffset.UtcNow,
    Classes = new Dictionary<string, BattleClass> { ["ice"] = new("ice", "빙결", ["ext_cutter"]), ["target"] = new("target", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["ext_cutter"] = extendCutter, ["ext_shatter"] = extendShatter },
    Derivations = [new BattleDerivation("ext_to_shatter", "ext_cutter", "ext_shatter", "조건", 0, 1, "상대상태효과보유", "break_broken", false, "재사용 시", 100)]
};
var extendEvents = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "ice", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), extendSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events;
var extendTurns = new List<List<BattleEvent>>();
foreach (var e in extendEvents) { if (e.Type == "TurnStarted") extendTurns.Add([e]); else if (extendTurns.Count > 0) extendTurns[^1].Add(e); }
// 턴 순서: A(커터 브레이크) → B(행동 상실) → A(섀터 익스텐드) → B(행동 상실) → A(익스텐드 구간 커터) → B(회복 후 행동)
Check(extendTurns[0].Any(x => x.Type == "BreakActivated" && x.Detail == "무방비 대미지 120%") && extendTurns[1].Any(x => x.Type == "BreakActionLost" && x.Target == "B")
    && extendTurns[2].Any(x => x.Type == "SkillUsed" && x.Detail == "섀터") && extendTurns[2].Any(x => x.Type == "BreakExtended" && x.Target == "B" && x.Amount == 1 && x.Detail == "무방비 대미지 130%")
    && extendTurns[3].Any(x => x.Type == "BreakActionLost" && x.Target == "B"),
    "브레이크 익스텐드는 상대 브레이크 중 커터를 섀터로 바꾸고 상대가 행동을 한 번 더 잃게 한다");
Check(extendTurns[4].Any(x => x.Type == "SkillUsed" && x.Detail == "커터") && extendTurns[4].Count(x => x.Type == "DamageDealt" && x.Actor == "A") == 1 && extendTurns[4].Any(x => x.Type == "BreakGaugeBlocked")
    && extendEvents.Count(x => x.Type == "BreakExtended") == 1,
    "익스텐드된 브레이크에는 섀터가 다시 나오지 않고, 상태효과유형보유 브레이크 조건은 익스텐드 중에도 참이다");
Check(extendTurns[5].FindIndex(x => x.Type == "StatusExpired" && x.Actor == "B" && x.Detail == "브레이크 익스텐드") is >= 0 and var extendRecovered && extendTurns[5].FindIndex(x => x.Type == "NormalAttackUsed" && x.Actor == "B") > extendRecovered
    && extendEvents.Count(x => x.Type == "BreakActionLost") == 2 * extendEvents.Count(x => x.Type == "BreakActivated"),
    "브레이크 익스텐드는 브레이크 한 번에 행동 상실을 두 배로 만들고 상대의 다음 행동 시작에 풀린다");
var extendLog = string.Join("\n", DiscordBot_Molly.Commands.BattleLog.Format(extendEvents).Select(x => x.ToText()));
Check(extendLog.Contains("💢 **브레이크!!**\nB이(가) **브레이크** 상태에 빠졌습니다!", StringComparison.Ordinal) && extendLog.Contains("🧊 **브레이크 익스텐드!!**\nB의 브레이크가 연장되어 1턴 더 행동하지 못합니다!", StringComparison.Ordinal)
    && !extendLog.Contains("## ", StringComparison.Ordinal) && !extendLog.Contains("무방비 대미지", StringComparison.Ordinal) && !extendLog.Contains("**브레이크** 상태가 적용", StringComparison.Ordinal),
    "브레이크와 브레이크 익스텐드는 스킬 사용 본문에 굵은 글씨로 강조하고 효과 목록은 생략한다");
var lostBlock = DiscordBot_Molly.Commands.BattleLog.Format(extendEvents).SelectMany(x => x.Blocks).First(x => x.Title?.Contains("브레이크로 행동하지 못했습니다", StringComparison.Ordinal) == true);
Check(lostBlock.Title == "💢 B은(는) 브레이크로 행동하지 못했습니다!" && lostBlock.Tone == DiscordBot_Molly.Commands.BattleLogTone.FighterB,
    "브레이크로 잃은 행동은 행동하지 못한 쪽 색의 임베드 제목으로 쓴다");
// 랭킹 클래스 옵션: 비우거나 "전체 클래스"면 전체, 알려진 이름은 앞뒤 공백을 지워 받고, 모르는 이름은 거부한다. 자동완성은 25개 이하로 입력 글자를 포함한 것만 준다.
Check(MobiRankBrowser.NormalizeClassName(null, out var rankAllValid) is null && rankAllValid
    && MobiRankBrowser.NormalizeClassName("전체 클래스", out var rankAll2Valid) is null && rankAll2Valid
    && MobiRankBrowser.NormalizeClassName(" 도적 ", out var rankThiefValid) == "도적" && rankThiefValid
    && MobiRankBrowser.NormalizeClassName("없는클래스", out var rankUnknownValid) is null && !rankUnknownValid
    && !MobiRankBrowser.ClassNames.Contains("전체 클래스"),
    "랭킹 클래스 옵션은 공식 랭킹 클래스 이름만 받고 비우면 전체로 조회한다");
Check(MobiRankBrowser.NormalizeGuildName("Tempest") == "Tempest"
    && MobiRankBrowser.NormalizeGuildName("  노는게 제일좋아\n ") == "노는게 제일좋아"
    && MobiRankBrowser.NormalizeGuildName("-") is null
    && MobiRankBrowser.NormalizeGuildName(" - ") is null
    && MobiRankBrowser.NormalizeGuildName("") is null
    && MobiRankBrowser.NormalizeGuildName(null) is null,
    "랭킹 길드명은 공백을 정리하고, 길드 없음(\"-\")과 빈 값은 null로 본다");
Check(DiscordBot_Molly.Commands.RankingCommand.GuildSuffix("Tempest") == " · 🏰 Tempest"
    && DiscordBot_Molly.Commands.RankingCommand.GuildSuffix("-") == ""
    && DiscordBot_Molly.Commands.RankingCommand.GuildSuffix(null) == "",
    "랭킹 결과는 길드가 있을 때만 캐릭터 줄 끝에 길드명을 붙인다");
Check(DiscordBot_Molly.Commands.RankClassAutocomplete.Suggest("").Count() == 25
    && DiscordBot_Molly.Commands.RankClassAutocomplete.Suggest("견습").Count() == 6
    && DiscordBot_Molly.Commands.RankClassAutocomplete.Suggest("술사").All(x => x.Contains("술사")),
    "랭킹 클래스 자동완성은 25개 제한 안에서 입력 글자를 포함한 클래스를 보여준다");
// 모의배틀: 허수아비는 신청자와 전투력·생활력·매력이 같고 클래스만 고른 클래스다. 클래스 옵션은 ID·이름을 받고 배틀 미지원 클래스는 거부한다.
var practiceData = BattleCatalog.Parse(ThiefBattleTests.Sheets, DateTimeOffset.UtcNow, BattleTestGame.Data);
var challenger = new CharacterBattleSnapshot(42, "종잇장", "thief", 12345, 23456, 34567);
var dummy = DiscordBot_Molly.Commands.BattleCommand.CreateDummy(challenger, "thief");
Check(dummy is { DiscordUserId: 0, CharacterName: "허수아비", ClassId: "thief", CombatPower: 12345, LifePower: 23456, CharmPower: 34567 }
    && DiscordBot_Molly.Commands.BattleCommand.PracticeClassId(practiceData, "thief") == "thief" && DiscordBot_Molly.Commands.BattleCommand.PracticeClassId(practiceData, " 도적 ") == "thief"
    && DiscordBot_Molly.Commands.BattleCommand.PracticeClassId(practiceData, "없는클래스") is null,
    "모의배틀 허수아비는 신청자 능력치를 그대로 쓰고 클래스만 바꾸며, 클래스 옵션은 배틀 가능 클래스의 ID·이름만 받는다");
var practiceEvents = new BattleEngine().Simulate(challenger, dummy, practiceData, new SystemBattleRandom()).Events;
Check(practiceEvents.Any(x => x.Actor == "허수아비") && practiceEvents.Any(x => x.Actor == "종잇장"), "같은 클래스 허수아비와도 이름이 구분되어 전투한다");
// 궁극기는 큰 글씨 제목(이모지)과 작은 글씨 대사를 사용 문구 위에 출력하고, 게이지 소모는 사용 문구 아래에 둔다.
var ultimateGauge = new BattleResource("ultimate_gauge", "궁극기 게이지", "궁극기 게이지", 300, 300, 0, "가산");
var ultimateSkill = new BattleSkill("test_ultimate", "혹한의 일격", "궁극기", null, true, 0, 0, 1, 1, [new BattleEffect("ult_hit", 1, "피해", "상대", 100, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)], "ultimate_gauge", "300") { UltimateQuote = "『여기 다시 한번』" };
var ultimateSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["ult"] = new("ult", "궁극", ["test_ultimate"]), ["target"] = new("target", "대상", Array.Empty<string>()) }, Skills = new Dictionary<string, BattleSkill> { ["test_ultimate"] = ultimateSkill }, Resources = new Dictionary<string, BattleResource> { ["ultimate_gauge"] = ultimateGauge }, LoadedAt = DateTimeOffset.UtcNow };
var ultimateBlock = DiscordBot_Molly.Commands.BattleLog.Format(new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "ult", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), ultimateSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events).First().Blocks[0];
Check(ultimateBlock.Title == "A이(가) 혹한의 일격을(를) 사용합니다!" && ultimateBlock.Body.StartsWith("## 🌟 혹한의 일격!!\n-# 『여기 다시 한번』\n", StringComparison.Ordinal)
    && ultimateBlock.Body.EndsWith("\n-# 📊 A · 궁극기 게이지 0 (-300)", StringComparison.Ordinal),
    "궁극기는 사용 문구 임베드 본문 맨 위에 큰 글씨 제목과 대사를 출력하고 게이지 소모는 본문 끝 자원 요약에 둔다");
var wardSkill = new BattleSkill("ward", "브레이크 방어", "일반", null, true, 5, 0, 1, 1, [new BattleEffect("ward", 1, "브레이크면역", "자신", 0, 1, 1, 2, "break_immunity", 1, null, null, null, null, null, null, null, null)]);
var immunitySnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["breaker"] = new("breaker", "브레이커", ["break_skill"]), ["ward"] = new("ward", "방어", ["ward"]) }, Skills = new Dictionary<string, BattleSkill> { ["break_skill"] = breakSkill, ["ward"] = wardSkill }, Statuses = breakSnapshot.Statuses, LoadedAt = DateTimeOffset.UtcNow };
var immunityBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "breaker", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "ward", 100, 0, 0), immunitySnapshot, new FixedBattleRandom(new[] { .9d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(immunityBattle.Events.Any(x => x.Type == "BreakImmune" && x.Target == "B") && !immunityBattle.Events.Any(x => x.Type == "BreakActivated" && x.Target == "B"), "브레이크 면역은 게이지 피해를 막는다");
var dotSkill = new BattleSkill("dot_skill", "두려움의 선율", "일반", null, true, 4, 0, 1, 1, [new BattleEffect("fear", 1, "지속피해", "상대", 0, 2, 1, 2, "fear", 1, "두려움", null, null, null, null, null, null, null)]);
var dotSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["dot"] = new("dot", "지속", ["dot_skill"]), ["target"] = new("target", "대상", Array.Empty<string>()) }, Skills = new Dictionary<string, BattleSkill> { ["dot_skill"] = dotSkill }, Statuses = new Dictionary<string, BattleStatus> { ["fear"] = new("fear", "두려움", "없음", 0, "턴마다 피해") }, LoadedAt = DateTimeOffset.UtcNow };
var dotBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dot", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), dotSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(dotBattle.Events.Any(x => x.Type == "StatusDamage" && x.Actor == "A" && x.Target == "B" && x.Detail == "두려움"), "지속피해 상태는 대상 턴 시작에 피해를 준다");
var melodyResourcesForStatus = new Dictionary<string, BattleResource> { ["bard_valor"] = new("bard_valor", "용맹 악상", "악상", 1, 0, 0, "상호배타") };
var tunedStrike = new BattleSkill("tuned_strike", "정밀 연주", "일반", null, true, 6, 0, 1, 1,
    [new BattleEffect("tuned", 1, "악상피해증가", "자신", 0, 1, 1, 2, "fine_tuned", 1, null, null, null, null, null, null, null, null), new BattleEffect("melody", 2, "자원설정", "자신", 1, 1, 1, 0, "bard_valor", 1, null, null, null, null, null, null, null, null), new BattleEffect("tuned_damage", 3, "피해", "상대", 0, 1, 1, 0, null, 0, null, "자신", "자원보유", "bard_valor", ">=", "1", null, null)]);
var tunedBase = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["tuned"] = new("tuned", "정밀", ["tuned_strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["tuned_strike"] = tunedStrike }, Resources = melodyResourcesForStatus, LoadedAt = DateTimeOffset.UtcNow };
var tunedSnapshot = new BattleDataSnapshot { Rules = battleRules, Classes = tunedBase.Classes, Skills = tunedBase.Skills, Resources = melodyResourcesForStatus, Statuses = new Dictionary<string, BattleStatus> { ["fine_tuned"] = new("fine_tuned", "정밀 조율", "악상피해증가", .1, "악상 스킬 피해 증가") }, LoadedAt = DateTimeOffset.UtcNow };
var tunedBaseline = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "tuned", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "tuned", 100, 0, 0), tunedBase, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
var tunedDamage = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "tuned", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "tuned", 100, 0, 0), tunedSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
Check(tunedDamage > tunedBaseline, "정밀 조율은 활성 악상이 적용된 스킬 피해만 높인다");
var rangePrep = new BattleSkill("range_prep", "원거리 전환", "일반", null, true, 6, 0, 1, 1, [new BattleEffect("range", 1, "기본공격변경", "자신", 0, 1, 1, 2, "basic_attack_ranged", 1, null, null, null, null, null, null, null, null)]);
var rangeBase = new BattleDataSnapshot { Rules = battleRules, Classes = new Dictionary<string, BattleClass> { ["range"] = new("range", "원거리", ["range_prep"]) }, Skills = new Dictionary<string, BattleSkill> { ["range_prep"] = rangePrep }, LoadedAt = DateTimeOffset.UtcNow };
var rangeStatus = new BattleDataSnapshot { Rules = battleRules, Classes = rangeBase.Classes, Skills = rangeBase.Skills, Statuses = new Dictionary<string, BattleStatus> { ["basic_attack_ranged"] = new("basic_attack_ranged", "원거리 기본 공격", "기본공격피해증가", .2, "원거리 기본 공격 피해 증가") }, LoadedAt = DateTimeOffset.UtcNow };
var rangeBaseline = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "range", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "range", 100, 0, 0), rangeBase, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
var rangeDamage = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "range", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "range", 100, 0, 0), rangeStatus, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100)))).Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
Check(rangeDamage > rangeBaseline, "원거리 기본 공격 상태는 다음 일반 공격을 강화한다");
var parentSkill = new BattleSkill("parent", "부모 스킬", "일반", null, true, 1, 0, 1, 1, Array.Empty<BattleEffect>());
var childSkill = new BattleSkill("child", "파생 스킬", "파생", "parent", true, 1, 0, 1, 1, [new BattleEffect("child_damage", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var derivationSnapshot = new BattleDataSnapshot
{
    Rules = impactRules,
    Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["parent"]) },
    Skills = new Dictionary<string, BattleSkill> { ["parent"] = parentSkill, ["child"] = childSkill },
    Derivations = [new BattleDerivation("parent_child", "parent", "child", "무작위", 1, 1, null, null, false, "즉시", 1)],
    LoadedAt = DateTimeOffset.UtcNow
};
var derivationBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), derivationSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 100)));
var derivedHeaderIndex = derivationBattle.Events.ToList().FindIndex(x => x.Type == "SkillUsed" && x.Detail == "파생 스킬");
var derivedCriticalIndex = derivationBattle.Events.ToList().FindIndex(x => x.Type == "CriticalHit");
Check(derivedHeaderIndex >= 0 && derivedCriticalIndex > derivedHeaderIndex, "무작위 파생 스킬의 제목은 치명타·피해 효과보다 먼저 기록");
var resourceDefinitions = new Dictionary<string, BattleResource>
{
    ["focus"] = new("focus", "집중", "자원", 3, 0, 0, "가산"),
    ["grace"] = new("grace", "우아", "태세", 1, 0, 0, "상호배타"),
    ["passion"] = new("passion", "정열", "태세", 1, 0, 0, "상호배타")
};
var resourceParent = new BattleSkill("resource_parent", "집중 준비", "일반", null, true, 3, 0, 1, 1,
    [new BattleEffect("focus_gain", 1, "자원증가", "자신", 1, 1, 1, 0, "focus", 0, null, null, null, null, null, null, null, null)]);
var resourceChild = new BattleSkill("resource_child", "집중 일격", "파생", "resource_parent", true, 0, 0, 1, 1,
    [new BattleEffect("focus_damage", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var stanceSkill = new BattleSkill("stance", "태세 전환", "일반", null, true, 4, 0, 1, 1,
    [new BattleEffect("grace_set", 1, "자원설정", "자신", 1, 1, 1, 0, "grace", 0, null, null, null, null, null, null, null, null), new BattleEffect("passion_set", 2, "자원설정", "자신", 1, 1, 1, 0, "passion", 0, null, null, null, null, null, null, null, null)]);
var resourceSnapshot = new BattleDataSnapshot
{
    Rules = impactRules,
    Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["resource_parent", "stance"]) },
    Skills = new Dictionary<string, BattleSkill> { ["resource_parent"] = resourceParent, ["resource_child"] = resourceChild, ["stance"] = stanceSkill },
    Resources = resourceDefinitions,
    Derivations = [new BattleDerivation("focus_child", "resource_parent", "resource_child", "조건", 0, 1, "자원보유", "focus>=1", false, "즉시", 100)],
    LoadedAt = DateTimeOffset.UtcNow
};
var resourceBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), resourceSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 100)));
var resourceEvents = resourceBattle.Events.ToList();
Check(resourceEvents.Any(x => x.Type == "ResourceChanged" && x.Detail == "집중 +1 (현재 1)") && resourceEvents.Any(x => x.Type == "DerivedSkillUsed" && x.Detail == "집중 일격"), "자원 증감과 자원 조건 즉시 파생을 처리");
var feign = new BattleSkill("feign", "죽은 척 하기", "일반", null, true, 6, 0, 1, 1,
    [new BattleEffect("feign_state", 1, "받는피해감소", "자신", 0, 1, 1, 1, "feign_state", 1, null, null, null, null, null, null, null, null)]);
var rising = new BattleSkill("rising", "라이징 윈드밀", "파생", "feign", true, 0, 0, 1, 1,
    [new BattleEffect("rising_damage", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var feignSnapshot = new BattleDataSnapshot
{
    Rules = impactRules,
    Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["feign"]) },
    Skills = new Dictionary<string, BattleSkill> { ["feign"] = feign, ["rising"] = rising },
    Derivations = [new BattleDerivation("feign_expire", "feign", "rising", "조건", 0, 1, "상태효과보유", "feign_state", false, "상태만료 시", 100)],
    LoadedAt = DateTimeOffset.UtcNow
};
var feignBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), feignSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 100)));
var feignEvents = feignBattle.Events.ToList();
var stateExpiredIndex = feignEvents.FindIndex(x => x.Type == "StatusExpired" && x.Actor == "A" && x.Detail == "feign_state");
var risingIndex = feignEvents.FindIndex(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "라이징 윈드밀");
Check(stateExpiredIndex >= 0 && risingIndex > stateExpiredIndex, "상태 만료 파생은 다음 행동을 라이징 윈드밀로 교체");
var heldFeign = feign with { Id = "held_feign", Effects = [new BattleEffect("held_feign_state", 1, "받는피해감소", "자신", 0, 1, 1, 2, "held_feign_state", 1, null, null, null, null, null, null, null, null)] };
var reuseRising = rising with { ParentSkillId = "held_feign" };
var reuseSnapshot = new BattleDataSnapshot
{
    Rules = impactRules,
    Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["held_feign"]) },
    Skills = new Dictionary<string, BattleSkill> { ["held_feign"] = heldFeign, ["rising"] = reuseRising },
    Derivations = [new BattleDerivation("held_feign_reuse", "held_feign", "rising", "조건", 0, 1, "상태효과보유", "held_feign_state", false, "재사용 시", 100)],
    LoadedAt = DateTimeOffset.UtcNow
};
var reuseBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), reuseSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 100)));
Check(reuseBattle.Events.Any(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "라이징 윈드밀"), "유지 중인 상태의 재사용 파생은 쿨다운과 관계없이 실행");
var melodyResources = new Dictionary<string, BattleResource>
{
    ["bard_valor"] = new("bard_valor", "용맹 악상", "악상", 1, 0, 0, "상호배타"),
    ["bard_hope"] = new("bard_hope", "희망 악상", "악상", 1, 0, 0, "상호배타")
};
var melody = new BattleSkill("melody", "멜로디 쇼크", "일반", null, true, 4, 0, 1, 1,
    [new BattleEffect("valor", 1, "자원설정", "자신", 1, 1, 1, 0, "bard_valor", 1, null, "자신", "분류자원미보유", "악상", "미보유", "0", null, null), new BattleEffect("hope_blocked", 2, "자원설정", "자신", 1, 1, 1, 0, "bard_hope", 1, null, "자신", "분류자원미보유", "악상", "미보유", "0", null, null)]);
var bardTale = new BattleSkill("bard_tale", "바즈 테일", "일반", null, true, 2, 0, 1, 1,
    [new BattleEffect("hope", 1, "자원설정", "자신", 1, 1, 1, 0, "bard_hope", 1, null, "자신", "분류자원미보유", "악상", "미보유", "0", null, null),
     new BattleEffect("tale_damage", 2, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null),
     new BattleEffect("tale_heal", 3, "회복", "자신", 0, 2, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var valorSong = new BattleSkill("valor_song", "용맹의 찬가", "파생", "bard_tale", true, 0, 0, 1, 1, Array.Empty<BattleEffect>());
var hopeSong = new BattleSkill("hope_song", "희망의 송가", "파생", "bard_tale", true, 0, 0, 1, 1, Array.Empty<BattleEffect>());
var melodySnapshot = new BattleDataSnapshot
{
    Rules = impactRules,
    Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["melody", "bard_tale"]) },
    Skills = new Dictionary<string, BattleSkill> { ["melody"] = melody, ["bard_tale"] = bardTale, ["valor_song"] = valorSong, ["hope_song"] = hopeSong },
    Resources = melodyResources,
    Derivations = [new BattleDerivation("valor_path", "bard_tale", "valor_song", "대체", 0, 1, "자원보유", "bard_valor", false, "즉시", 100), new BattleDerivation("hope_path", "bard_tale", "hope_song", "대체", 0, 1, "자원보유", "bard_hope", false, "즉시", 100)],
    LoadedAt = DateTimeOffset.UtcNow
};
var melodyBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), melodySnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 100)));
Check(melodyBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Detail == "용맹 악상 +1 (현재 1)") && !melodyBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Detail?.Contains("희망 악상 +1") == true) && melodyBattle.Events.Any(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "용맹의 찬가") && !melodyBattle.Events.Any(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "바즈 테일") && melodyBattle.Events.Any(x => x.Type == "DamageDealt" && x.Actor == "A"), "악상 생성은 비어 있을 때만 실행되고 바즈 테일을 실제 연주곡으로 대체");
var swordResources = new Dictionary<string, BattleResource>
{
    ["sw_secret_ready"] = new("sw_secret_ready", "비검 준비", "자원", 1, 0, 0, "교체"),
    ["sw_last_steel"] = new("sw_last_steel", "최근 기술: 강철", "최근기술", 1, 0, 0, "상호배타"),
    ["sw_last_gale"] = new("sw_last_gale", "최근 기술: 질풍", "최근기술", 1, 0, 0, "상호배타")
};
var steelSkill = new BattleSkill("steel", "강철 쐐기", "일반", null, true, 2, 0, 1, 1,
    [new BattleEffect("ready", 1, "자원설정", "자신", 1, 1, 1, 0, "sw_secret_ready", 1, null, null, null, null, null, null, null, null),
     new BattleEffect("marker", 2, "자원설정", "자신", 1, 1, 1, 0, "sw_last_steel", 1, null, null, null, null, null, null, null, null)]);
var secretSkill = new BattleSkill("secret", "비검", "일반", null, true, 2, 0, 1, 1, Array.Empty<BattleEffect>(), "sw_secret_ready", "1");
var secretSteel = new BattleSkill("secret_steel", "비검: 강철", "파생", "secret", true, 0, 0, 1, 1,
    [new BattleEffect("dmg", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var secretGale = new BattleSkill("secret_gale", "비검: 질풍", "파생", "secret", true, 0, 0, 1, 1,
    [new BattleEffect("dmg", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var swordRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
swordRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "3", "");
var swordSnapshot = new BattleDataSnapshot
{
    Rules = swordRules,
    Classes = new Dictionary<string, BattleClass> { ["sword"] = new("sword", "검술사테스트", ["steel", "secret"]) },
    Skills = new Dictionary<string, BattleSkill> { ["steel"] = steelSkill, ["secret"] = secretSkill, ["secret_steel"] = secretSteel, ["secret_gale"] = secretGale },
    Resources = swordResources,
    Derivations =
    [
        new BattleDerivation("to_steel", "secret", "secret_steel", "대체", 0, 1, "자원보유", "sw_last_steel", false, "즉시", 100),
        new BattleDerivation("to_gale", "secret", "secret_gale", "대체", 0, 1, "자원보유", "sw_last_gale", false, "즉시", 100)
    ],
    LoadedAt = DateTimeOffset.UtcNow
};
var swordBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "sword", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "sword", 100, 0, 0), swordSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 200)));
Check(swordBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "강철 쐐기") == 1
    && swordBattle.Events.Any(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "비검: 강철")
    && !swordBattle.Events.Any(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "비검"),
    "검술사 비검은 준비 자원 없이는 사용되지 않고, 준비되면 마지막으로 사용한 기술에 따라 대체된다");
var singleActionRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
singleActionRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "1", "");
var markedStatus = new BattleStatus("marked", "표식", "없음", 0, "표식 상태");
var conditionSkillWith = new BattleSkill("condition_with", "조건 스킬(마크)", "일반", null, true, 2, 0, 1, 1,
    [new BattleEffect("mark", 1, "상태효과", "상대", 0, 1, 1, 3, "marked", 1, null, null, null, null, null, null, null, null),
     new BattleEffect("bonus", 2, "피해", "상대", 0, 1, 1, 0, null, 0, null, "상대", "상태효과보유", "marked", null, null, null, null)]);
var conditionSnapshotWith = new BattleDataSnapshot { Rules = singleActionRules, Classes = new Dictionary<string, BattleClass> { ["cond"] = new("cond", "조건", ["condition_with"]) }, Skills = new Dictionary<string, BattleSkill> { ["condition_with"] = conditionSkillWith }, Statuses = new Dictionary<string, BattleStatus> { ["marked"] = markedStatus }, LoadedAt = DateTimeOffset.UtcNow };
var conditionBattleWith = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "cond", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "cond", 100, 0, 0), conditionSnapshotWith, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(conditionBattleWith.Events.Count(x => x.Type == "DamageDealt" && x.Actor == "A") >= 1, "배틀스킬효과의 상태효과보유 조건은 같은 스킬 안에서 먼저 적용된 상대 상태를 인식한다");
var conditionSkillWithout = new BattleSkill("condition_without", "조건 스킬(마크 없음)", "일반", null, true, 2, 0, 1, 1,
    [new BattleEffect("bonus", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, "상대", "상태효과보유", "marked", null, null, null, null)]);
var conditionSnapshotWithout = new BattleDataSnapshot { Rules = singleActionRules, Classes = new Dictionary<string, BattleClass> { ["cond"] = new("cond", "조건", ["condition_without"]) }, Skills = new Dictionary<string, BattleSkill> { ["condition_without"] = conditionSkillWithout }, Statuses = new Dictionary<string, BattleStatus> { ["marked"] = markedStatus }, LoadedAt = DateTimeOffset.UtcNow };
var conditionBattleWithout = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "cond", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "cond", 100, 0, 0), conditionSnapshotWithout, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(!conditionBattleWithout.Events.Any(x => x.Type == "DamageDealt" && x.Actor == "A"), "상태효과보유 조건은 대상이 해당 상태를 보유하지 않으면 발동하지 않는다");

var twoActionRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
twoActionRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "6", "");
twoActionRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
var gaugeResource = new BattleResource("gauge", "게이지", "자원", 100, 0, 0, "가산");
var focusedStatus = new BattleStatus("focused", "집중", "치명타확률증가", 0.2, "치명타 확률 증가");
var chargeSkill = new BattleSkill("charge", "충전", "일반", null, true, 2, 0, 1, 1,
    [new BattleEffect("add", 1, "자원증가", "자신", 60, 1, 1, 0, "gauge", 1, null, null, null, null, null, null, null, null),
     new BattleEffect("apply", 2, "상태효과", "자신", 0, 1, 1, 5, "focused", 1, null, "자신", "자원보유", "gauge", ">=", "100", null, null),
     new BattleEffect("reset", 3, "자원소모", "자신", 0, 1, 1, 0, "gauge", 0, null, "자신", "자원보유", "gauge", ">=", "100", null, "전부")]);
var gaugeSnapshot = new BattleDataSnapshot
{
    Rules = twoActionRules,
    Classes = new Dictionary<string, BattleClass> { ["charger"] = new("charger", "충전자", ["charge"]), ["target"] = new("target", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["charge"] = chargeSkill },
    Resources = new Dictionary<string, BattleResource> { ["gauge"] = gaugeResource },
    Statuses = new Dictionary<string, BattleStatus> { ["focused"] = focusedStatus },
    LoadedAt = DateTimeOffset.UtcNow
};
var gaugeBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "charger", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), gaugeSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 200))));
Check(gaugeBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "충전") == 2
    && gaugeBattle.Events.Any(x => x.Type == "StatusApplied" && x.Actor == "A" && x.Detail == "집중")
    && gaugeBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail != null && x.Detail.Contains("게이지") && x.Detail.Contains("(현재 0)")),
    "게이지 자원이 임계값에 도달하면 조건부 효과로 상태를 부여하고 자원을 초기화한다");

var ultSkill = new BattleSkill("ult", "궁극기 스킬", "궁극기", null, true, 0, 0, 1, 1,
    [new BattleEffect("dmg", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)],
    "궁극기", "100");
var ultClasses = new Dictionary<string, BattleClass> { ["ult"] = new("ult", "궁극기", ["ult"]) };
var ultSkills = new Dictionary<string, BattleSkill> { ["ult"] = ultSkill };
var ultSnapshotEmpty = new BattleDataSnapshot { Rules = battleRules, Classes = ultClasses, Skills = ultSkills, Resources = new Dictionary<string, BattleResource> { ["ult_gauge"] = new("ult_gauge", "궁극기 자원", "궁극기", 100, 0, 0, "가산") }, LoadedAt = DateTimeOffset.UtcNow };
var ultBattleEmpty = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "ult", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "ult", 100, 0, 0), ultSnapshotEmpty, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(!ultBattleEmpty.Events.Any(x => x.Type == "SkillUsed" && x.Detail == "궁극기 스킬") && ultBattleEmpty.Events.Any(x => x.Type == "NormalAttackUsed"),
    "분류로만 일치하는 궁극기 자원도 비용을 만족하지 못하면 후보에서 제외된다");
var ultSnapshotFull = new BattleDataSnapshot { Rules = battleRules, Classes = ultClasses, Skills = ultSkills, Resources = new Dictionary<string, BattleResource> { ["ult_gauge"] = new("ult_gauge", "궁극기 자원", "궁극기", 100, 100, 0, "가산") }, LoadedAt = DateTimeOffset.UtcNow };
var ultBattleFull = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "ult", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "ult", 100, 0, 0), ultSnapshotFull, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(ultBattleFull.Events.Any(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "궁극기 스킬"), "궁극기 자원이 비용을 만족하면 분류 일치만으로도 해당 스킬을 사용할 수 있다");

// GitHub Issue #1(검술사 배틀 검토) 필수 수정 회귀 테스트: sw_focus류 자원의 지속턴 만료와 대상스킬ID 쿨다운감소 분리.
var focusRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
focusRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
var tempFocusResource = new BattleResource("temp_focus", "임시 집중", "임시", 1, 0, 3, "가산");
var sparkSkill = new BattleSkill("spark", "반짝임", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("set", 1, "자원설정", "자신", 1, 1, 1, 0, "temp_focus", 1, null, null, null, null, null, null, null, null)]);
var focusDurationSnapshot = new BattleDataSnapshot
{
    Rules = focusRules,
    Classes = new Dictionary<string, BattleClass> { ["charger"] = new("charger", "충전자", ["spark"]), ["target"] = new("target", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["spark"] = sparkSkill },
    Resources = new Dictionary<string, BattleResource> { ["temp_focus"] = tempFocusResource },
    LoadedAt = DateTimeOffset.UtcNow
};
var focusDurationBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "charger", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), focusDurationSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 200))));
var focusDurationEvents = focusDurationBattle.Events.ToList();
var focusGrantedIndex = focusDurationEvents.FindIndex(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "임시 집중 +1 (현재 1)");
var focusExpiredIndex = focusDurationEvents.FindIndex(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "임시 집중이(가) 사라졌습니다.");
Check(focusGrantedIndex >= 0 && focusExpiredIndex > focusGrantedIndex, "지속턴이 있는 자원(sw_focus류)은 상태 효과처럼 정해진 턴 뒤 자동으로 사라진다");

var scopedCooldownRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
scopedCooldownRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
scopedCooldownRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "40", "");
var galeTargetClasses = new Dictionary<string, BattleClass> { ["gale_class"] = new("gale_class", "질풍 테스트", ["gale_test"]), ["target"] = new("target", "대상", Array.Empty<string>()) };
var galeSkillBaseline = new BattleSkill("gale_test", "질풍 베기 테스트", "일반", null, true, 6, 0, 1, 1,
    [new BattleEffect("dmg", 1, "피해", "상대", 1, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var scopedBaselineSnapshot = new BattleDataSnapshot { Rules = scopedCooldownRules, Classes = galeTargetClasses, Skills = new Dictionary<string, BattleSkill> { ["gale_test"] = galeSkillBaseline }, LoadedAt = DateTimeOffset.UtcNow };
var scopedBaselineBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "gale_class", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), scopedBaselineSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 2000)));
var scopedBaselineUses = scopedBaselineBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "질풍 베기 테스트");
var galeHasteStatus = new BattleStatus("gale_haste", "질풍 가속", "쿨다운감소", 1, "질풍 베기 전용 쿨다운 추가 감소", "gale_test");
var galeSkillHaste = galeSkillBaseline with { Effects = [.. galeSkillBaseline.Effects, new BattleEffect("haste", 2, "상태효과", "자신", 0, 1, 1, 20, "gale_haste", 1, null, null, null, null, null, null, null, null)] };
var scopedHasteSnapshot = new BattleDataSnapshot { Rules = scopedCooldownRules, Classes = galeTargetClasses, Skills = new Dictionary<string, BattleSkill> { ["gale_test"] = galeSkillHaste }, Statuses = new Dictionary<string, BattleStatus> { ["gale_haste"] = galeHasteStatus }, LoadedAt = DateTimeOffset.UtcNow };
var scopedHasteBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "gale_class", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), scopedHasteSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 2000)));
var scopedHasteUses = scopedHasteBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "질풍 베기 테스트");
Check(scopedHasteUses > scopedBaselineUses, "대상스킬ID로 지정한 쿨다운감소 상태(sw_focus_haste)는 해당 스킬의 재사용 간격을 줄인다");

var guardTargetClasses = new Dictionary<string, BattleClass> { ["guard_class"] = new("guard_class", "간파 테스트", ["guard_test"]), ["target"] = new("target", "대상", Array.Empty<string>()) };
var guardSkillBaseline = new BattleSkill("guard_test", "간파 테스트", "일반", null, true, 6, 0, 1, 1,
    [new BattleEffect("dmg", 1, "피해", "상대", 1, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var scopedControlBaselineSnapshot = new BattleDataSnapshot { Rules = scopedCooldownRules, Classes = guardTargetClasses, Skills = new Dictionary<string, BattleSkill> { ["guard_test"] = guardSkillBaseline }, LoadedAt = DateTimeOffset.UtcNow };
var scopedControlBaselineBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "guard_class", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), scopedControlBaselineSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 2000)));
var scopedControlBaselineUses = scopedControlBaselineBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "간파 테스트");
var guardSkillWithUnrelatedHaste = guardSkillBaseline with { Effects = [.. guardSkillBaseline.Effects, new BattleEffect("haste", 2, "상태효과", "자신", 0, 1, 1, 20, "gale_haste", 1, null, null, null, null, null, null, null, null)] };
var scopedControlHasteSnapshot = new BattleDataSnapshot { Rules = scopedCooldownRules, Classes = guardTargetClasses, Skills = new Dictionary<string, BattleSkill> { ["guard_test"] = guardSkillWithUnrelatedHaste }, Statuses = new Dictionary<string, BattleStatus> { ["gale_haste"] = galeHasteStatus }, LoadedAt = DateTimeOffset.UtcNow };
var scopedControlHasteBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "guard_class", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), scopedControlHasteSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 2000)));
var scopedControlHasteUses = scopedControlHasteBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "간파 테스트");
Check(scopedControlHasteUses == scopedControlBaselineUses, "대상스킬ID가 다른 스킬을 가리키는 쿨다운감소 상태는 관련 없는 스킬의 쿨다운에 영향을 주지 않는다");

var globalHasteStatus = new BattleStatus("global_haste", "전체 가속", "쿨다운감소", 1, "대상스킬ID 없는 기존 전체형 쿨다운감소(하위 호환)");
var guardSkillWithGlobalHaste = guardSkillBaseline with { Effects = [.. guardSkillBaseline.Effects, new BattleEffect("haste", 2, "상태효과", "자신", 0, 1, 1, 20, "global_haste", 1, null, null, null, null, null, null, null, null)] };
var globalHasteSnapshot = new BattleDataSnapshot { Rules = scopedCooldownRules, Classes = guardTargetClasses, Skills = new Dictionary<string, BattleSkill> { ["guard_test"] = guardSkillWithGlobalHaste }, Statuses = new Dictionary<string, BattleStatus> { ["global_haste"] = globalHasteStatus }, LoadedAt = DateTimeOffset.UtcNow };
var globalHasteBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "guard_class", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), globalHasteSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 2000)));
var globalHasteUses = globalHasteBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "간파 테스트");
Check(globalHasteUses > scopedControlBaselineUses, "대상스킬ID가 없는 쿨다운감소 상태는 기존처럼 보유자의 모든 스킬에 적용된다(하위 호환)");

// 석궁사수 슬라이딩 스텝 회귀 테스트: 쿨다운증가 상태(상대 이동 속도 감소의 단순화)는
// 쿨다운감소와 대칭으로 동작하며, 값이 기본 감소분(1)과 같으면 보유 중 해당 쿨다운이 전혀 줄지 않는다.
var slowStatus = new BattleStatus("gale_slow", "질풍 둔화", "쿨다운증가", 1, "테스트용 쿨다운증가(석궁사수 슬라이딩 스텝의 상대 이동 속도 감소 단순화)");
var galeSkillSlowed = galeSkillBaseline with { Effects = [.. galeSkillBaseline.Effects, new BattleEffect("slow", 2, "상태효과", "자신", 0, 1, 1, 20, "gale_slow", 1, null, null, null, null, null, null, null, null)] };
var scopedSlowSnapshot = new BattleDataSnapshot { Rules = scopedCooldownRules, Classes = galeTargetClasses, Skills = new Dictionary<string, BattleSkill> { ["gale_test"] = galeSkillSlowed }, Statuses = new Dictionary<string, BattleStatus> { ["gale_slow"] = slowStatus }, LoadedAt = DateTimeOffset.UtcNow };
var scopedSlowBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "gale_class", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), scopedSlowSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 2000)));
var scopedSlowUses = scopedSlowBattle.Events.Count(x => x.Type == "SkillUsed" && x.Actor == "A" && x.Detail == "질풍 베기 테스트");
Check(scopedSlowUses == 1, "쿨다운증가 상태는 쿨다운감소와 대칭으로 동작하며, 값이 기본 감소분과 같으면 쿨다운이 더는 줄지 않아 스킬을 다시 쓸 수 없다");

// 석궁사수 거스팅 볼트 회귀 테스트: 다단 피해 효과의 연속치명타배율은 두 번째 타격부터
// 누적 제곱으로 치명타 확률을 줄인다. 0으로 두면 첫 타격만 치명타가 가능하다.
var critDecayRules = singleActionRules.ToDictionary(x => x.Key, x => x.Value);
critDecayRules["base_critical_chance"] = new("base_critical_chance", "치명타", "number", "1", "");
var critDecaySkill = new BattleSkill("crit_decay", "연사", "일반", null, true, 4, 0, 1, 1,
    [new BattleEffect("burst", 1, "피해", "상대", 0, 3, 1, 0, null, 0, null, null, null, null, null, null, null, null, 0d)]);
var critDecaySnapshot = new BattleDataSnapshot { Rules = critDecayRules, Classes = new Dictionary<string, BattleClass> { ["test"] = new("test", "테스트", ["crit_decay"]) }, Skills = new Dictionary<string, BattleSkill> { ["crit_decay"] = critDecaySkill }, LoadedAt = DateTimeOffset.UtcNow };
var critDecayBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "test", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "test", 100, 0, 0), critDecaySnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(critDecayBattle.Events.Count(x => x.Type == "DamageDealt" && x.Actor == "A") == 3 && critDecayBattle.Events.Count(x => x.Type == "CriticalHit" && x.Actor == "A") == 1,
    "연속치명타배율 0은 다단 피해의 첫 타격만 치명타를 허용하고 이후 타격은 치명타 확률을 0으로 만든다");

// 석궁사수 강화 볼트 탄창 회귀 테스트: 최대값 3 이상인 일반 "자원"(분류=자원)이
// 배틀스킬.자원유형/자원소모로 소모 스킬(gusting_bolt류)의 후보 게이팅에 쓰이고,
// 다른 스킬의 효과 행 자원증가(buster_shot류)로 다시 채워지는 조합을 검증한다.
var bulletRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
bulletRules["minimum_skill_cooldown"] = new("minimum_skill_cooldown", "행동", "integer", "0", "");
bulletRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "8", "");
bulletRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
var bulletResource = new BattleResource("bolt", "탄창", "자원", 3, 0, 0, "가산");
var loadSkill = new BattleSkill("load", "장전", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("load_gain", 1, "자원증가", "자신", 1, 1, 1, 0, "bolt", 0, null, null, null, null, null, null, null, null)]);
var consumeSkill = new BattleSkill("consume", "소모", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("consume_dmg", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)],
    "bolt", "1");
var bulletSnapshot = new BattleDataSnapshot
{
    Rules = bulletRules,
    Classes = new Dictionary<string, BattleClass> { ["gunner"] = new("gunner", "총잡이", ["consume", "load"]), ["target"] = new("target", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["consume"] = consumeSkill, ["load"] = loadSkill },
    Resources = new Dictionary<string, BattleResource> { ["bolt"] = bulletResource },
    LoadedAt = DateTimeOffset.UtcNow
};
var bulletBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "gunner", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), bulletSnapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 200)));
var bulletSkillOrder = bulletBattle.Events.Where(x => x.Type == "SkillUsed" && x.Actor == "A").Select(x => x.Detail).ToArray();
Check(bulletSkillOrder.SequenceEqual(new[] { "장전", "소모", "장전", "소모" }), "소모형 자원은 바닥나면 소모 스킬을 후보에서 제외하고, 다른 스킬이 채워주면 다시 소모할 수 있게 한다");

// 음유시인 회복 공식 회귀 테스트(Issue 검토 후 수정): 회복은 최대 HP 비율이 아니라
// 피해와 동일하게 공격력 × 회복배율(고정값이 있으면 고정값 경로)로 계산하고, 다단(횟수>1)이어도 총량은 유지된다.
var healRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
healRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "1000000", "");
healRules["base_attack"] = new("base_attack", "전투능력치", "number", "1000", "");
healRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "3", "");
healRules["minimum_skill_cooldown"] = new("minimum_skill_cooldown", "행동", "integer", "0", "");
var healStrikerSkill = new BattleSkill("strike", "타격", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("dmg", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var healSingleSkill = new BattleSkill("heal_single", "회복 단일", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("h", 1, "회복", "자신", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var healMultiSkill = new BattleSkill("heal_multi", "회복 다단", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("h", 1, "회복", "자신", 0, 5, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var healSingleSnapshot = new BattleDataSnapshot { Rules = healRules, Classes = new Dictionary<string, BattleClass> { ["healer"] = new("healer", "힐러", ["heal_single"]), ["striker"] = new("striker", "타격자", ["strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["heal_single"] = healSingleSkill, ["strike"] = healStrikerSkill }, LoadedAt = DateTimeOffset.UtcNow };
var healMultiSnapshot = new BattleDataSnapshot { Rules = healRules, Classes = new Dictionary<string, BattleClass> { ["healer"] = new("healer", "힐러", ["heal_multi"]), ["striker"] = new("striker", "타격자", ["strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["heal_multi"] = healMultiSkill, ["strike"] = healStrikerSkill }, LoadedAt = DateTimeOffset.UtcNow };
// 진행 순서: A(힐러, 만피라 회복 무효) → B(공격, A 체력 깎음) → A(힐러, 이번엔 실제로 회복).
var healSingleBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "healer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "striker", 100, 0, 0), healSingleSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var healMultiBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "healer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "striker", 100, 0, 0), healMultiSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var healSingleEvents = healSingleBattle.Events.Where(x => x.Type == "HealApplied" && x.Actor == "A").ToArray();
var healMultiEvents = healMultiBattle.Events.Where(x => x.Type == "HealApplied" && x.Actor == "A").ToArray();
var healSingleTotal = healSingleEvents.Sum(x => x.Amount ?? 0);
var healMultiTotal = healMultiEvents.Sum(x => x.Amount ?? 0);
Check(healSingleEvents.Length == 1 && healSingleTotal is >= 1500 and <= 2000,
    "회복은 공격력 × 회복배율로 계산되어 최대 HP(100만)와 무관한 범위(공격력 1000 기준 1,500~2,000)에 들어온다");
Check(healMultiEvents.Length == 5 && healMultiTotal is >= 1500 and <= 2000 && healMultiEvents.All(x => (x.Amount ?? 0) < healSingleTotal),
    "다단 회복(횟수 5)도 총 회복량은 유지되고 각 틱으로만 분배된다(횟수를 늘려도 총량이 커지지 않는다)");
var healFixedSkill = new BattleSkill("heal_fixed", "고정 회복", "일반", null, true, 0, 0, 1, 1,
    [new BattleEffect("h", 1, "회복", "자신", 40, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var healFixedSnapshot = new BattleDataSnapshot { Rules = healRules, Classes = new Dictionary<string, BattleClass> { ["healer"] = new("healer", "힐러", ["heal_fixed"]), ["striker"] = new("striker", "타격자", ["strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["heal_fixed"] = healFixedSkill, ["strike"] = healStrikerSkill }, LoadedAt = DateTimeOffset.UtcNow };
var healFixedBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "healer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "striker", 100, 0, 0), healFixedSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var healFixedAmount = healFixedBattle.Events.First(x => x.Type == "HealApplied" && x.Actor == "A").Amount ?? 0;
Check(healFixedAmount == 40 * battleRules["fixed_damage_scale"].Number,
    "고정값이 있는 회복 효과는 피해와 동일하게 시트 표시 수치 × fixed_damage_scale을 그대로 사용한다");

// 패시브 스킬 회귀 테스트: 전투시작 상시 효과, 자원획득시·브레이크발생시·자원소진시(자연 만료 포함) 트리거를 각각 검증한다.
var permBuffEffect = new BattleEffect("perm_dmg", 1, "주는피해증가", "자신", 0, 1, 1, 0, "perm_dmg_status", 0, null, null, null, null, null, null, null, null, Trigger: "전투시작");
var permBuffPassive = new BattlePassive("perm_test", true, [permBuffEffect]);
var passiveStrike = new BattleSkill("p_strike", "타격", "일반", null, true, 0, 0, 1, 1, [new BattleEffect("dmg", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var passiveBuffedClass = new BattleClass("buffed", "버프", ["p_strike"], true, ["perm_test"]);
var passivePlainClass = new BattleClass("plain", "일반", ["p_strike"]);
var permBuffStatuses = new Dictionary<string, BattleStatus> { ["perm_dmg_status"] = new("perm_dmg_status", "상시 피해 증가", "주는피해증가", .5, "상시 주는 피해 +50%") };
var permBuffRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
permBuffRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
permBuffRules["base_attack"] = new("base_attack", "전투능력치", "number", "1000", "");
permBuffRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "6", "");
var permBaselineSnapshot = new BattleDataSnapshot { Rules = permBuffRules, Classes = new Dictionary<string, BattleClass> { ["plain"] = passivePlainClass, ["plain2"] = new("plain2", "일반2", ["p_strike"]) }, Skills = new Dictionary<string, BattleSkill> { ["p_strike"] = passiveStrike }, Statuses = permBuffStatuses, LoadedAt = DateTimeOffset.UtcNow };
var permBuffedSnapshot = new BattleDataSnapshot { Rules = permBuffRules, Classes = new Dictionary<string, BattleClass> { ["buffed"] = passiveBuffedClass, ["plain"] = passivePlainClass }, Skills = new Dictionary<string, BattleSkill> { ["p_strike"] = passiveStrike }, Passives = new Dictionary<string, BattlePassive> { ["perm_test"] = permBuffPassive }, Statuses = permBuffStatuses, LoadedAt = DateTimeOffset.UtcNow };
var permBaselineBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "plain", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "plain2", 100, 0, 0), permBaselineSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var permBuffedBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "buffed", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "plain", 100, 0, 0), permBuffedSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var permBaselineDamages = permBaselineBattle.Events.Where(x => x.Type == "DamageDealt" && x.Actor == "A").Select(x => x.Amount ?? 0).ToArray();
var permBuffedDamages = permBuffedBattle.Events.Where(x => x.Type == "DamageDealt" && x.Actor == "A").Select(x => x.Amount ?? 0).ToArray();
Check(permBuffedBattle.Events.Count(x => x.Type == "PassiveApplied" && x.Actor == "A") == 1 && permBuffedDamages.Length >= 2 && permBaselineDamages.Length >= 2
    && permBuffedDamages[0] > permBaselineDamages[0] && permBuffedDamages[^1] > permBaselineDamages[^1],
    "패시브의 전투시작 트리거는 상시 상태를 한 번만 부여하고, 일반 상태와 달리 턴이 지나도 사라지지 않는다");

var gainReactEffect = new BattleEffect("gain_bonus", 1, "자원증가", "자신", 1, 1, 1, 0, "bonus_counter", 0, null, null, null, null, null, null, null, null, Trigger: "자원획득시", TriggerResourceId: "focus_mark");
var gainPassive = new BattlePassive("gain_test", true, [gainReactEffect]);
var markSkill = new BattleSkill("mark_up", "표식 획득", "일반", null, true, 0, 0, 1, 1, [new BattleEffect("set_mark", 1, "자원설정", "자신", 1, 1, 1, 0, "focus_mark", 0, null, null, null, null, null, null, null, null)]);
var gainClass = new BattleClass("gainer", "표식러", ["mark_up"], true, ["gain_test"]);
var gainSnapshot = new BattleDataSnapshot
{
    Rules = battleRules,
    Classes = new Dictionary<string, BattleClass> { ["gainer"] = gainClass, ["target"] = new("target", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["mark_up"] = markSkill },
    Resources = new Dictionary<string, BattleResource> { ["focus_mark"] = new("focus_mark", "표식", "표식", 1, 0, 0, "교체"), ["bonus_counter"] = new("bonus_counter", "보너스 카운터", "카운터", 0, 0, 0, "가산") },
    Passives = new Dictionary<string, BattlePassive> { ["gain_test"] = gainPassive },
    LoadedAt = DateTimeOffset.UtcNow
};
var gainBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "gainer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "target", 100, 0, 0), gainSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(gainBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "보너스 카운터 +1 (현재 1)"), "패시브는 자원획득시 트리거로 특정 자원(대상자원ID)의 변화에만 반응한다");

var breakReactEffect = new BattleEffect("break_react", 1, "자원증가", "자신", 1, 1, 1, 0, "break_counter", 0, null, null, null, null, null, null, null, null, Trigger: "브레이크발생시");
var breakReactPassive = new BattlePassive("break_test", true, [breakReactEffect]);
var breakerSkill2 = new BattleSkill("breaker_hit", "브레이크 유발", "일반", null, true, 0, 0, 1, 1, [new BattleEffect("break_dmg", 1, "브레이크피해", "상대", 1, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var breakReactClass = new BattleClass("reactor", "반응자", ["breaker_hit"], true, ["break_test"]);
var breakReactRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
breakReactRules["break_gauge_maximum"] = new("break_gauge_maximum", "브레이크", "integer", "1", "");
var breakReactSnapshot = new BattleDataSnapshot
{
    Rules = breakReactRules,
    Classes = new Dictionary<string, BattleClass> { ["reactor"] = breakReactClass, ["breaktarget"] = new("breaktarget", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["breaker_hit"] = breakerSkill2 },
    Resources = new Dictionary<string, BattleResource> { ["break_counter"] = new("break_counter", "브레이크 카운터", "카운터", 0, 0, 0, "가산") },
    Passives = new Dictionary<string, BattlePassive> { ["break_test"] = breakReactPassive },
    LoadedAt = DateTimeOffset.UtcNow
};
var breakReactBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "reactor", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "breaktarget", 100, 0, 0), breakReactSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(breakReactBattle.Events.Any(x => x.Type == "BreakActivated") && breakReactBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "브레이크 카운터 +1 (현재 1)"), "패시브는 자신 또는 상대의 브레이크 발생 시(브레이크발생시) 반응한다");

var exhaustReactEffect = new BattleEffect("exhaust_react", 1, "자원증가", "자신", 1, 1, 1, 0, "exhaust_counter", 0, null, null, null, null, null, null, null, null, Trigger: "자원소진시", TriggerResourceId: "timed_resource");
var exhaustPassive = new BattlePassive("exhaust_test", true, [exhaustReactEffect]);
var grantSkill = new BattleSkill("grant", "부여", "일반", null, true, 0, 0, 1, 1, [new BattleEffect("grant_eff", 1, "자원설정", "자신", 1, 1, 1, 0, "timed_resource", 0, null, null, null, null, null, null, null, null)]);
var exhaustClass = new BattleClass("exhauster", "소진러", ["grant"], true, ["exhaust_test"]);
var exhaustRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
exhaustRules["minimum_skill_cooldown"] = new("minimum_skill_cooldown", "행동", "integer", "0", "");
var exhaustSnapshot = new BattleDataSnapshot
{
    Rules = exhaustRules,
    Classes = new Dictionary<string, BattleClass> { ["exhauster"] = exhaustClass, ["exhausttarget"] = new("exhausttarget", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["grant"] = grantSkill },
    Resources = new Dictionary<string, BattleResource> { ["timed_resource"] = new("timed_resource", "타이머 자원", "자원", 1, 0, 1, "가산"), ["exhaust_counter"] = new("exhaust_counter", "소진 카운터", "카운터", 0, 0, 0, "가산") },
    Passives = new Dictionary<string, BattlePassive> { ["exhaust_test"] = exhaustPassive },
    LoadedAt = DateTimeOffset.UtcNow
};
var exhaustBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "exhauster", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "exhausttarget", 100, 0, 0), exhaustSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(exhaustBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "소진 카운터 +1 (현재 1)"), "패시브는 지속턴 만료로 자원이 자연 소진될 때도(TickResources 경로) 자원소진시 트리거로 반응한다");

// 발동확률은 피해 계열뿐 아니라 자원·상태 효과에도 적용되어야 한다(과거에는 무시되어 댄서 영감의 우아/정열 50%가 항상 우아였다).
var oneActionRules = battleRules.ToDictionary(x => x.Key, x => x.Value);
oneActionRules["max_major_actions"] = new("max_major_actions", "종료", "integer", "1", "");
var chanceMarkSkill = new BattleSkill("maybe_mark", "확률 표식", "일반", null, true, 0, 0, 1, 1, [new BattleEffect("maybe_mark_eff", 1, "자원설정", "자신", 1, 1, .5, 0, "chance_mark", 0, null, null, null, null, null, null, null, null)]);
BattleDataSnapshot ChanceSnapshot() => new()
{
    Rules = oneActionRules,
    Classes = new Dictionary<string, BattleClass> { ["chancer"] = new("chancer", "확률", ["maybe_mark"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["maybe_mark"] = chanceMarkSkill },
    Resources = new Dictionary<string, BattleResource> { ["chance_mark"] = new("chance_mark", "확률 표식", "표식", 1, 0, 0, "교체") },
    LoadedAt = DateTimeOffset.UtcNow
};
// 난수 순서: 선공 판정, 매력 돌발 판정, 스킬 추첨, 효과 발동확률 판정
var chanceMissBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "chancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), ChanceSnapshot(), new FixedBattleRandom([0d, .9d, .5d, .9d]));
var chanceHitBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "chancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), ChanceSnapshot(), new FixedBattleRandom([0d, .9d, .5d, .1d]));
Check(!chanceMissBattle.Events.Any(x => x.Type == "ResourceChanged") && chanceHitBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Detail == "확률 표식 +1 (현재 1)"),
    "자원설정 같은 비피해 효과도 발동확률을 판정한다");

// 댄서 영감·앵콜·숙련된 댄스·피날레·애드리브 (GitHub Issue #6). 효과 행은 실제 배틀 시트의 행을 그대로 옮겼다.
BattleEffect DancerEffect(string id, int order, string type, int fixedValue, double chance, int duration, string? statusId, string? trigger, string? triggerResourceId = null, string? conditionType = null, string? conditionId = null, string? numericReferenceId = null, string? numericReferenceMode = null)
    => new(id, order, type, "자신", fixedValue, 1, chance, duration, statusId, 0, null, conditionType is null ? null : "자신", conditionType, conditionId, null, null, numericReferenceId, numericReferenceMode, Trigger: trigger, TriggerResourceId: triggerResourceId);
var dancerPassives = new Dictionary<string, BattlePassive>
{
    ["inspiration"] = new("inspiration", true, [
        DancerEffect("insp_01", 1, "자원설정", 1, .5, 0, "dance_grace", "전투시작"),
        DancerEffect("insp_02", 2, "자원설정", 1, 1, 0, "dance_passion", "전투시작", conditionType: "분류자원미보유", conditionId: "태세"),
        DancerEffect("insp_04", 4, "상태효과", 0, 1, 3, "dance_tempo_haste", "자원획득시", "tempo"),
        DancerEffect("insp_05", 5, "주는피해증가", 0, 1, 3, "dance_tempo_power", "자원획득시", "tempo"),
        DancerEffect("insp_07", 7, "자원설정", 1, .5, 0, "dance_grace", "자원획득시", "tempo"),
        DancerEffect("insp_08", 8, "자원설정", 1, 1, 0, "dance_passion", "자원획득시", "tempo", "효과미발동", "insp_07"),
        DancerEffect("insp_09", 9, "회복", 3676, 1, 0, null, "자원획득시", "tempo"),
        DancerEffect("insp_10", 10, "자원설정", 1, 1, 0, "dance_new_inspiration", "자원획득시", "tempo")]),
    ["encore"] = new("encore", true, [DancerEffect("enc_01", 1, "자원증가", 1, 1, 0, "dance_encore_ready", "자원최대치도달시", "tempo")]),
    ["skilled_dance"] = new("skilled_dance", true, [DancerEffect("sd_01", 1, "자원설정", 1, 1, 0, "dance_harmony_ready", "자원최대치도달시", "tempo")])
};
Dictionary<string, BattleResource> DancerResources(int grace = 0, int newInspiration = 0, int harmonyReady = 0) => new()
{
    ["dance_grace"] = new("dance_grace", "우아", "태세", 1, grace, 0, "상호배타"),
    ["dance_passion"] = new("dance_passion", "정열", "태세", 1, 0, 0, "상호배타"),
    ["tempo"] = new("tempo", "템포", "중첩", 2, 0, 3, "가산"),
    ["performance_heat"] = new("performance_heat", "공연의 열기", "중첩", 5, 0, 0, "가산"),
    ["dance_encore_ready"] = new("dance_encore_ready", "앙콜 준비", "자원", 1, 0, 0, "교체"),
    ["dance_harmony_ready"] = new("dance_harmony_ready", "화합 준비", "자원", 1, harmonyReady, 0, "교체"),
    ["dance_new_inspiration"] = new("dance_new_inspiration", "새로운 영감", "자원", 1, newInspiration, 0, "교체")
};
var dancerStatuses = new Dictionary<string, BattleStatus> { ["dance_tempo_haste"] = new("dance_tempo_haste", "템포: 가속", "쿨다운감소", 1, ""), ["dance_tempo_power"] = new("dance_tempo_power", "템포: 위력", "주는피해증가", .2, "") };
var tempoUpSkill = new BattleSkill("tempo_up", "템포 획득", "일반", null, true, 0, 0, 1, 1, [DancerEffect("tempo_up_eff", 1, "자원증가", 1, 1, 0, "tempo", null)]);
var dancerFinale = new BattleSkill("finale", "피날레", "궁극기", null, true, 0, 0, 1, 1, [
    DancerEffect("finale_01", 1, "자원설정", 5, 1, 0, "performance_heat", null),
    DancerEffect("finale_02", 2, "자원설정", 2, 1, 0, "tempo", null, numericReferenceId: "tempo", numericReferenceMode: "최대값")]);
BattleDataSnapshot DancerSnapshot(IReadOnlyList<string> skillIds, int maxActions, Dictionary<string, BattleResource>? resources = null)
{
    var rules = battleRules.ToDictionary(x => x.Key, x => x.Value);
    rules["max_major_actions"] = new("max_major_actions", "종료", "integer", maxActions.ToString(), "");
    return new()
    {
        Rules = rules,
        Classes = new Dictionary<string, BattleClass> { ["dancer"] = new("dancer", "댄서", skillIds, true, ["inspiration", "encore", "skilled_dance"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
        Skills = new Dictionary<string, BattleSkill> { ["tempo_up"] = tempoUpSkill, ["finale"] = dancerFinale },
        Passives = dancerPassives,
        Resources = resources ?? DancerResources(),
        Statuses = dancerStatuses,
        LoadedAt = DateTimeOffset.UtcNow
    };
}
IReadOnlyList<string> DancerResourceLog(BattleResult result) => result.Events.Where(x => x.Type == "ResourceChanged" && x.Actor == "A").Select(x => x.Detail ?? "").ToArray();

// 1. 전투 시작 태세: 우아 50% 판정의 양끝에서 우아·정열에 각각 도달하고 둘이 동시에 생기지 않는다.
var startGraceLog = DancerResourceLog(new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), DancerSnapshot(Array.Empty<string>(), 0), new FixedBattleRandom([0d])));
var startPassionLog = DancerResourceLog(new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), DancerSnapshot(Array.Empty<string>(), 0), new FixedBattleRandom([.99d])));
Check(startGraceLog.SequenceEqual(["우아 +1 (현재 1)"]) && startPassionLog.SequenceEqual(["정열 +1 (현재 1)"]),
    "댄서 영감은 전투 시작에 우아 50% 판정 결과에 따라 우아 또는 정열 하나만 얻는다");

// 템포 획득 때의 새로운 영감은 현재 태세와 무관하게 다시 50:50으로 정한다(이전에는 한 번 우아가 되면 정열로 돌아가지 못했다).
// 난수 순서: 시작 우아 판정, 선공, 매력 돌발, 스킬 추첨, 새로운 영감 우아 판정
var graceToPassionLog = DancerResourceLog(new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), DancerSnapshot(["tempo_up"], 1), new FixedBattleRandom([0d, 0d, .9d, .5d, .9d])));
var passionToGraceLog = DancerResourceLog(new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), DancerSnapshot(["tempo_up"], 1), new FixedBattleRandom([.9d, 0d, .9d, .5d, 0d])));
Check(graceToPassionLog.SequenceEqual(["우아 +1 (현재 1)", "템포 +1 (현재 1)", "우아 -1 (현재 0)", "정열 +1 (현재 1)", "새로운 영감 +1 (현재 1)"])
    && passionToGraceLog.SequenceEqual(["정열 +1 (현재 1)", "템포 +1 (현재 1)", "정열 -1 (현재 0)", "우아 +1 (현재 1)", "새로운 영감 +1 (현재 1)"]),
    "템포를 얻으면 새로운 영감으로 우아·정열을 50:50으로 다시 정하고 새로운 영감 표식을 남긴다");

// 2. 피날레는 템포를 최대 중첩으로 만들어 템포 강화·새로운 영감·앵콜 준비·화합 준비를 모두 연결한다.
var finaleTempoBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), DancerSnapshot(["finale"], 1), new FixedBattleRandom([.9d, 0d, .9d, .5d, .9d]));
var finaleTempoLog = DancerResourceLog(finaleTempoBattle);
Check(finaleTempoLog.Contains("공연의 열기 +5 (현재 5)") && finaleTempoLog.Contains("템포 +2 (현재 2)") && finaleTempoLog.Contains("앙콜 준비 +1 (현재 1)") && finaleTempoLog.Contains("화합 준비 +1 (현재 1)") && finaleTempoLog.Contains("새로운 영감 +1 (현재 1)")
    && finaleTempoBattle.Events.Any(x => x.Type == "StatusApplied" && x.Actor == "A" && x.Detail == "템포: 위력"),
    "피날레는 템포를 최대 중첩으로 얻어 템포 강화·새로운 영감·앵콜 준비·화합 준비로 이어진다");

// 3. 애드리브 화합 20%는 새로운 영감 표식이 있을 때만 판정하고, 숙련된 댄스의 확정 화합이 먼저 판정된다.
BattleSkill AdLibChild(string id, string name, params BattleEffect[] effects) => new(id, name, "파생", "ad_lib", true, 0, 0, 0, 1, effects);
BattleEffect ConsumeNewInspiration(string id, int order) => DancerEffect(id, order, "자원소모", 0, 1, 0, "dance_new_inspiration", null, numericReferenceMode: "전부");
var adLibSkills = new Dictionary<string, BattleSkill>
{
    ["ad_lib"] = new("ad_lib", "애드리브", "일반", null, true, 0, 0, 1, 1, []),
    ["ad_lib_grace"] = AdLibChild("ad_lib_grace", "애드리브: 우아", ConsumeNewInspiration("ad_lib_grace_03", 3)),
    ["ad_lib_passion"] = AdLibChild("ad_lib_passion", "애드리브: 정열", ConsumeNewInspiration("ad_lib_passion_03", 3)),
    ["ad_lib_harmony"] = AdLibChild("ad_lib_harmony", "애드리브: 화합", DancerEffect("ad_lib_harmony_03", 3, "자원소모", 0, 1, 0, "dance_harmony_ready", null, numericReferenceMode: "전부"), ConsumeNewInspiration("ad_lib_harmony_04", 4))
};
BattleDerivation[] adLibDerivations =
[
    new("ad_lib_harmony", "ad_lib", "ad_lib_harmony", "확률", 0, .2, "자원보유", "dance_new_inspiration=1", false, "즉시", 200),
    new("ad_lib_grace", "ad_lib", "ad_lib_grace", "조건", 0, 1, "자원보유", "dance_grace=1", false, "즉시", 100),
    new("ad_lib_passion", "ad_lib", "ad_lib_passion", "조건", 0, 1, "자원보유", "dance_passion=1", false, "즉시", 100),
    new("ad_lib_harmony_guaranteed", "ad_lib", "ad_lib_harmony", "조건", 0, 1, "자원보유", "dance_harmony_ready=1", false, "즉시", 300)
];
// 난수 순서: 선공, 매력 돌발, 스킬 추첨, (표식이 있을 때만) 화합 20% 판정
BattleResult AdLibBattle(int newInspiration, int harmonyReady, double harmonyRoll) => new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "adlib", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), new BattleDataSnapshot
{
    Rules = oneActionRules,
    Classes = new Dictionary<string, BattleClass> { ["adlib"] = new("adlib", "애드리브", ["ad_lib"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
    Skills = adLibSkills,
    Resources = DancerResources(grace: 1, newInspiration: newInspiration, harmonyReady: harmonyReady),
    Derivations = adLibDerivations,
    LoadedAt = DateTimeOffset.UtcNow
}, new FixedBattleRandom([0d, .9d, .5d, harmonyRoll]));
string? AdLibChosen(BattleResult result) => result.Events.FirstOrDefault(x => x.Type == "DerivedSkillUsed" && x.Actor == "A")?.Detail;
var adLibNoInspiration = AdLibBattle(0, 0, 0d);
var adLibInspirationHit = AdLibBattle(1, 0, .1d);
var adLibInspirationMiss = AdLibBattle(1, 0, .5d);
var adLibGuaranteed = AdLibBattle(1, 1, .9d);
Check(AdLibChosen(adLibNoInspiration) == "애드리브: 우아" && AdLibChosen(adLibInspirationHit) == "애드리브: 화합" && AdLibChosen(adLibInspirationMiss) == "애드리브: 우아" && AdLibChosen(adLibGuaranteed) == "애드리브: 화합",
    "애드리브 화합 20%는 새로운 영감 표식이 있을 때만 판정하고, 화합 준비 표식은 확정 화합으로 먼저 판정한다");
Check(DancerResourceLog(adLibInspirationHit).Contains("새로운 영감 -1 (현재 0)") && DancerResourceLog(adLibInspirationMiss).Contains("새로운 영감 -1 (현재 0)") && DancerResourceLog(adLibGuaranteed).SequenceEqual(["화합 준비 -1 (현재 0)", "새로운 영감 -1 (현재 0)"]),
    "새로운 영감 표식은 화합 여부와 관계없이 다음 애드리브 한 번에 소모된다");

// /배틀은 스레드를 만들기 전에 스냅샷의 배틀 가능 클래스로 판정한다. 스킬 칸이 비었거나 배틀스킬이 없는 클래스는 제외된다.
var readinessSnapshot = new BattleDataSnapshot
{
    Rules = battleRules,
    Classes = new Dictionary<string, BattleClass> { ["ready"] = new("ready", "준비", ["tempo_up"]), ["unlisted"] = new("unlisted", "스킬 미입력", Array.Empty<string>(), false), ["missing"] = new("missing", "배틀스킬 없음", ["tempo_up", "no_battle_row"]) },
    Skills = new Dictionary<string, BattleSkill> { ["tempo_up"] = tempoUpSkill },
    LoadedAt = DateTimeOffset.UtcNow
};
var readinessRejected = false;
try { new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "ready", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "missing", 100, 0, 0), readinessSnapshot, new FixedBattleRandom([0d])); }
catch (InvalidDataException) { readinessRejected = true; }
Check(readinessSnapshot.BattleReadyClassIds.SetEquals(["ready"]) && readinessSnapshot.IsClassBattleReady("ready") && !readinessSnapshot.IsClassBattleReady("unlisted") && !readinessSnapshot.IsClassBattleReady("missing") && !readinessSnapshot.IsClassBattleReady("unknown") && readinessRejected,
    "배틀 가능 클래스는 스킬 칸과 배틀스킬이 모두 갖춰진 클래스뿐이며, 엔진도 같은 기준으로 거부한다");

// 중첩자원ID가 있는 상태는 그 자원의 보유량만큼 값이 곱해진다(날카로운 눈·드라이빙 포스·퀵 어택).
var stackStatus = new Dictionary<string, BattleStatus> { ["stack_power"] = new("stack_power", "중첩 위력", "주는피해증가", .5, "중첩당 +50%", StackResourceId: "power_stack") };
var stackSkill = new BattleSkill("stack_strike", "중첩 타격", "일반", null, true, 0, 0, 1, 1, [
    new BattleEffect("stack_hit_1", 1, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null),
    new BattleEffect("stack_gain", 2, "자원증가", "자신", 2, 1, 1, 0, "power_stack", 0, null, null, null, null, null, null, null, null),
    new BattleEffect("stack_hit_2", 3, "피해", "상대", 0, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null)]);
var stackRules = oneActionRules.ToDictionary(x => x.Key, x => x.Value);
stackRules["base_max_hp"] = new("base_max_hp", "전투능력치", "number", "100000", "");
var stackSnapshot = new BattleDataSnapshot
{
    Rules = stackRules,
    Classes = new Dictionary<string, BattleClass> { ["stacker"] = new("stacker", "중첩", ["stack_strike"], true, ["stack_passive"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill> { ["stack_strike"] = stackSkill },
    Passives = new Dictionary<string, BattlePassive> { ["stack_passive"] = new("stack_passive", true, [new BattleEffect("stack_perm", 1, "주는피해증가", "자신", 0, 1, 1, 0, "stack_power", 0, null, null, null, null, null, null, null, null, Trigger: "전투시작")]) },
    Resources = new Dictionary<string, BattleResource> { ["power_stack"] = new("power_stack", "위력 중첩", "중첩", 3, 0, 0, "가산") },
    Statuses = stackStatus,
    LoadedAt = DateTimeOffset.UtcNow
};
var stackDamages = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "stacker", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), stackSnapshot, new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))))
    .Events.Where(x => x.Type == "DamageDealt" && x.Actor == "A").Select(x => x.Amount ?? 0).ToArray();
Check(stackDamages.Length == 2 && Math.Abs(stackDamages[1] - stackDamages[0] * 2) <= 1,
    "중첩자원ID 상태는 자원이 0이면 효과가 없고, 2중첩이면 값×2(+100%)가 적용된다");

// GitHub Issue #1 후속: 검술사 집중은 sw_focus 하나로 판정한다. 집중 효과 상태는 중첩자원ID=sw_focus 영구 상태라
// sw_focus가 사라지면 함께 꺼지고, 일섬·집중력 100 어느 경로로 얻든 같은 지속턴을 쓴다. 교체 자원은 보유 중 다시 얻으면 지속턴을 새로 채운다.
// probe는 실제 강철 쐐기처럼 집중 보유/미보유 조건 두 행으로 갈리고(확률은 1로 고정해 경로만 센다), 집중 중에는 치명타가 확정된다.
BattleEffect SwordEffect(string id, int order, string type, int fixedValue, string? statusId, string? conditionType = null, string? conditionId = null, string? op = null, string? value = null, string? trigger = null, string? triggerResourceId = null, string? numericReferenceMode = null)
    => new(id, order, type, type == "피해" ? "상대" : "자신", fixedValue, 1, 1, 0, statusId, 0, null, conditionType is null ? null : "자신", conditionType, conditionId, op, value, null, numericReferenceMode, Trigger: trigger, TriggerResourceId: triggerResourceId);
BattleResult SwordFocusBattle(bool viaGauge, int entryCooldown)
{
    var entry = new BattleSkill("entry", "집중 진입", "일반", null, true, entryCooldown, 0, 1, 1,
        [viaGauge ? SwordEffect("entry_gauge", 1, "자원증가", 100, "sw_focus_gauge") : SwordEffect("entry_focus", 1, "자원설정", 1, "sw_focus")]);
    var probe = new BattleSkill("probe", "강철 쐐기", "일반", null, true, 1, 2, 1, 1, [
        SwordEffect("probe_hit", 1, "피해", 1000, null),
        SwordEffect("probe_focus", 2, "자원증가", 1, "focus_path", "자원보유", "sw_focus", ">=", "1"),
        SwordEffect("probe_plain", 3, "자원증가", 1, "plain_path", "분류자원미보유", "태세")]);
    var concentration = new BattlePassive("concentration", true, [
        SwordEffect("con_02", 2, "자원설정", 1, "sw_focus", trigger: "자원최대치도달시", triggerResourceId: "sw_focus_gauge"),
        SwordEffect("con_03", 3, "자원소모", 0, "sw_focus_gauge", trigger: "자원최대치도달시", triggerResourceId: "sw_focus_gauge", numericReferenceMode: "전부"),
        SwordEffect("con_04", 4, "상태효과", 0, "sw_focus_precision", trigger: "전투시작")]);
    return new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "sword", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), new BattleDataSnapshot
    {
        Rules = RulesWith(("base_max_hp", "1000000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "20"), ("minimum_skill_cooldown", "1")),
        Classes = new Dictionary<string, BattleClass> { ["sword"] = new("sword", "검술사", ["entry", "probe"], true, ["concentration"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
        Skills = new Dictionary<string, BattleSkill> { ["entry"] = entry, ["probe"] = probe },
        Passives = new Dictionary<string, BattlePassive> { ["concentration"] = concentration },
        Resources = new Dictionary<string, BattleResource>
        {
            ["sw_focus"] = new("sw_focus", "집중", "태세", 1, 0, 4, "교체"),
            ["sw_focus_gauge"] = new("sw_focus_gauge", "집중력", "자원", 100, 0, 0, "가산"),
            ["focus_path"] = new("focus_path", "집중 경로", "기록", 0, 0, 0, "가산"),
            ["plain_path"] = new("plain_path", "기본 경로", "기록", 0, 0, 0, "가산")
        },
        Statuses = new Dictionary<string, BattleStatus> { ["sw_focus_precision"] = new("sw_focus_precision", "집중", "치명타확률증가", 1, "", StackResourceId: "sw_focus") },
        LoadedAt = DateTimeOffset.UtcNow
    }, new FixedBattleRandom([0d]));
}
(int Focus, int Plain, int Critical) SwordFocusCounts(BattleResult result)
    => (result.Events.Count(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail?.StartsWith("집중 경로 +1") == true),
        result.Events.Count(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail?.StartsWith("기본 경로 +1") == true),
        result.Events.Count(x => x.Type == "CriticalHit" && x.Actor == "A"));
// A의 턴: 1 진입, 2~10 probe. 집중(지속턴 4)은 2~5턴 probe에 적용되고 5턴 행동 뒤 사라진다.
var focusOnceFlash = SwordFocusCounts(SwordFocusBattle(false, 100));
var focusOnceGauge = SwordFocusCounts(SwordFocusBattle(true, 100));
Check(focusOnceFlash == (4, 5, 4) && focusOnceGauge == focusOnceFlash,
    "집중은 일섬·집중력 100 어느 경로든 4턴 뒤 sw_focus와 집중 효과(치명타)가 함께 끝나고, 강철 쐐기는 다시 기본(25%) 경로로 돌아간다");
// A의 턴: 진입(1·3·5·7·9)과 probe(2·4·6·8·10)가 번갈아 나온다. 집중 중 재진입이 지속턴을 새로 채우므로 기본 경로가 한 번도 나오지 않는다.
var focusRefreshFlash = SwordFocusCounts(SwordFocusBattle(false, 2));
var focusRefreshGauge = SwordFocusCounts(SwordFocusBattle(true, 2));
Check(focusRefreshFlash == (5, 0, 5) && focusRefreshGauge == focusRefreshFlash,
    "집중 중 일섬·집중력 100으로 다시 집중에 들어가면 sw_focus 지속턴이 갱신되어 집중 효과와 비검 준비 확률이 함께 유지된다");

// 교체 자원 지속턴 갱신: 판정 창(교체, 1턴)이 연속 소모 스킬마다 갱신되어 거스팅→스프레딩→거스팅 연속 사용 시 2중첩에 도달한다.
// 이전에는 두 번째 볼트에서 창을 다시 설정해도 값이 같아 지속턴이 갱신되지 않았고, 창이 닫혀 1중첩을 넘지 못했다.
// (GitHub Issue #1 당시 석궁사수 드라이빙 포스 구성. #7에서 실제 시트는 판정 창 없이 볼트 전용 중첩으로 바뀌었고, 그 흐름은 CrossbowBattleTests에서 검사한다.)
BattleEffect DrivingEffect(string id, int order, string type, string statusId, string skillId, string? conditionId = null)
    => new(id, order, type, "자신", 1, 1, 1, 0, statusId, 0, null, conditionId is null ? null : "자신", conditionId is null ? null : "자원보유", conditionId, conditionId is null ? null : ">=", conditionId is null ? null : "1", null, null, Trigger: "스킬사용완료시", TriggerSkillId: skillId);
var drivingLog = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "crossbow", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), new BattleDataSnapshot
{
    Rules = RulesWith(("base_max_hp", "1000000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "6"), ("minimum_skill_cooldown", "1")),
    Classes = new Dictionary<string, BattleClass> { ["crossbow"] = new("crossbow", "석궁사수", ["gusting_bolt", "spreading_bolt"], true, ["driving_force"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
    Skills = new Dictionary<string, BattleSkill>
    {
        ["gusting_bolt"] = new("gusting_bolt", "거스팅 볼트", "일반", null, true, 1, 0, 1, 1, [SwordEffect("gust_hit", 1, "피해", 1000, null)]),
        ["spreading_bolt"] = new("spreading_bolt", "스프레딩 볼트", "일반", null, true, 1, 0, 1, 1, [SwordEffect("spread_hit", 1, "피해", 1000, null)])
    },
    Passives = new Dictionary<string, BattlePassive>
    {
        ["driving_force"] = new("driving_force", true, [
            DrivingEffect("df_01", 1, "자원증가", "cb_driving_force", "gusting_bolt", "cb_driving_window"),
            DrivingEffect("df_02", 2, "자원증가", "cb_driving_force", "spreading_bolt", "cb_driving_window"),
            DrivingEffect("df_03", 3, "자원설정", "cb_driving_window", "gusting_bolt"),
            DrivingEffect("df_04", 4, "자원설정", "cb_driving_window", "spreading_bolt")])
    },
    Resources = new Dictionary<string, BattleResource>
    {
        ["cb_driving_window"] = new("cb_driving_window", "드라이빙 포스 연속 판정", "자원", 1, 0, 1, "교체"),
        ["cb_driving_force"] = new("cb_driving_force", "드라이빙 포스", "중첩", 2, 0, 1, "가산")
    },
    LoadedAt = DateTimeOffset.UtcNow
}, new FixedBattleRandom([0d])).Events.Where(x => x.Type == "ResourceChanged" && x.Actor == "A").Select(x => x.Detail).ToArray();
Check(drivingLog.Contains("드라이빙 포스 +1 (현재 2)") && !drivingLog.Contains("드라이빙 포스 연속 판정이(가) 사라졌습니다."),
    "교체 자원 판정 창은 보유 중 다시 설정할 때마다 지속턴이 갱신되어 3연속 사용에서 2중첩에 도달한다");

// 가산 자원(댄서 템포)은 최대 중첩에서 다시 얻어도 지속턴을 갱신하지 않고 자원획득시(템포 강화·회복·새로운 영감)를 다시 발동하지 않는다.
// 템포 가속으로 tempo_up을 매 턴 쓴다. A의 3턴부터는 이미 2중첩이라 변화가 없고, 2턴에 채운 지속턴 3이 끝나 5턴 뒤 사라진다.
var tempoCapSnapshot = DancerSnapshot(["tempo_up"], 12);
tempoCapSnapshot = new BattleDataSnapshot { Rules = RulesWith(("base_max_hp", "1000000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "12")), Classes = tempoCapSnapshot.Classes, Skills = tempoCapSnapshot.Skills, Passives = tempoCapSnapshot.Passives, Resources = tempoCapSnapshot.Resources, Statuses = tempoCapSnapshot.Statuses, LoadedAt = tempoCapSnapshot.LoadedAt };
var tempoCapEvents = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "dancer", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), tempoCapSnapshot, new FixedBattleRandom([0d, 0d])).Events;
Check(tempoCapEvents.Count(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail?.StartsWith("템포 +1") == true) == 2
    && tempoCapEvents.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "템포이(가) 사라졌습니다.")
    && tempoCapEvents.Count(x => x.Type == "StatusApplied" && x.Actor == "A" && x.Detail == "템포: 위력") == 2,
    "댄서 템포(가산)는 최대 중첩에서 다시 얻어도 지속턴 갱신이나 템포 획득 효과 재발동이 일어나지 않는다");

// 연계 검술: 스킬피해증가 상태는 대상스킬ID가 스킬 자신 또는 부모 스킬일 때만 적용되고, 중첩자원ID로 중첩 수만큼 곱한다.
int LinkedFirstDamage(string? parentSkillId)
{
    var strike = new BattleSkill("strike", "비검 파생", "일반", parentSkillId, true, 1, 0, 1, 1, [SwordEffect("strike_hit", 1, "피해", 1000, null)]);
    return new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "linked", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), new BattleDataSnapshot
    {
        Rules = RulesWith(("base_max_hp", "1000000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "1")),
        Classes = new Dictionary<string, BattleClass> { ["linked"] = new("linked", "연계", ["strike"], true, ["linked_swordsmanship"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
        Skills = new Dictionary<string, BattleSkill> { ["strike"] = strike },
        Passives = new Dictionary<string, BattlePassive> { ["linked_swordsmanship"] = new("linked_swordsmanship", true, [SwordEffect("ls_power", 1, "스킬피해증가", 0, "sw_linked_power", trigger: "전투시작")]) },
        Resources = new Dictionary<string, BattleResource> { ["sw_linked_stack"] = new("sw_linked_stack", "연계 검술", "중첩", 5, 2, 4, "가산") },
        Statuses = new Dictionary<string, BattleStatus> { ["sw_linked_power"] = new("sw_linked_power", "연계 검술", "스킬피해증가", .5, "", "secret_sword", "sw_linked_stack") },
        LoadedAt = DateTimeOffset.UtcNow
    }, new FixedBattleRandom([0d])).Events.First(x => x.Type == "DamageDealt" && x.Actor == "A").Amount ?? 0;
}
var linkedPlainDamage = LinkedFirstDamage(null);
var linkedSecretDamage = LinkedFirstDamage("secret_sword");
Check(Math.Abs(linkedSecretDamage - linkedPlainDamage * 2) <= 1,
    "연계 검술의 스킬피해증가는 부모가 비검인 파생 스킬에만 중첩당 비율로 적용된다(2중첩×50% = 2배)");
// 질풍태세: 준비 자세는 상대에게 피해를 준 스킬(스킬적중완료시)에서만 돌진하고 소모된다. 간파처럼 같은 스킬이
// 스킬사용완료시에 준비 자세를 다시 얻으면, 그 스킬 자신은 방금 얻은 준비 자세를 소모하지 않는다.
IReadOnlyList<string?> StanceLog(IReadOnlyList<string> skillIds, params BattleSkill[] skills)
{
    var passive = new BattlePassive("sword_stance", true, [
        SwordEffect("sst_01", 1, "자원설정", 1, "sw_stance_ready", trigger: "전투시작"),
        SwordEffect("sst_02", 2, "자원증가", 1, "dash", "자원보유", "sw_stance_ready", ">=", "1", trigger: "스킬적중완료시"),
        SwordEffect("sst_04", 4, "자원소모", 0, "sw_stance_ready", "자원보유", "sw_stance_ready", ">=", "1", trigger: "스킬적중완료시", numericReferenceMode: "전부"),
        new BattleEffect("sst_05", 5, "자원설정", "자신", 1, 1, 1, 0, "sw_stance_ready", 0, null, null, null, null, null, null, null, null, Trigger: "스킬사용완료시", TriggerSkillId: "insight")]);
    return new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "stance", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "idle", 100, 0, 0), new BattleDataSnapshot
    {
        Rules = RulesWith(("base_max_hp", "1000000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "3"), ("minimum_skill_cooldown", "1")),
        Classes = new Dictionary<string, BattleClass> { ["stance"] = new("stance", "질풍태세", skillIds, true, ["sword_stance"]), ["idle"] = new("idle", "대상", Array.Empty<string>()) },
        Skills = skills.ToDictionary(x => x.Id),
        Passives = new Dictionary<string, BattlePassive> { ["sword_stance"] = passive },
        Resources = new Dictionary<string, BattleResource> { ["sw_stance_ready"] = new("sw_stance_ready", "질풍태세 준비", "자원", 1, 0, 0, "교체"), ["dash"] = new("dash", "돌진", "기록", 0, 0, 0, "가산"), ["buffed"] = new("buffed", "강화", "기록", 0, 0, 0, "가산") },
        LoadedAt = DateTimeOffset.UtcNow
    }, new FixedBattleRandom([0d])).Events.Where(x => x.Type is "ResourceChanged" or "SkillUsed" && x.Actor == "A").Select(x => x.Detail).ToArray();
}
// A의 턴: 1 강화(피해 없음), 2 공격. 피해 없는 스킬은 준비 자세를 쓰지 않고, 다음 공격 스킬이 돌진한다.
var stanceBuffLog = StanceLog(["buff", "hit"],
    new BattleSkill("buff", "자기 강화", "일반", null, true, 100, 0, 1, 1, [SwordEffect("buff_self", 1, "자원증가", 1, "buffed")]),
    new BattleSkill("hit", "공격", "일반", null, true, 1, 2, 1, 1, [SwordEffect("hit_dmg", 1, "피해", 1000, null)]));
Check(stanceBuffLog.SequenceEqual(["질풍태세 준비 +1 (현재 1)", "자기 강화", "강화 +1 (현재 1)", "공격", "돌진 +1 (현재 1)", "질풍태세 준비 -1 (현재 0)"]),
    "질풍태세는 피해를 주지 않은 스킬에서는 발동하지 않고, 다음으로 피해를 준 스킬에서 돌진한다");
var stanceInsightLog = StanceLog(["insight"],
    new BattleSkill("insight", "간파", "일반", null, true, 100, 0, 1, 1, [SwordEffect("insight_dmg", 1, "피해", 1000, null)]));
Check(stanceInsightLog.SequenceEqual(["질풍태세 준비 +1 (현재 1)", "간파", "돌진 +1 (현재 1)", "질풍태세 준비 -1 (현재 0)", "질풍태세 준비 +1 (현재 1)"]),
    "간파는 가진 준비 자세로 먼저 돌진한 뒤 준비 자세를 다시 얻고, 방금 얻은 준비 자세는 소모하지 않는다");

// 치명타미적중시(날카로운 눈 초기화)와 피격시(선수필승 상실) 트리거, 그리고 패시브 피해는 일반 공격이 아니므로
// 받는기본공격피해감소를 적용하지 않는다.
var missPassive = new BattlePassive("miss_test", true, [
    new BattleEffect("miss_react", 1, "자원증가", "자신", 1, 1, 1, 0, "miss_counter", 0, null, null, null, null, null, null, null, null, Trigger: "치명타미적중시"),
    new BattleEffect("passive_hit", 2, "피해", "상대", 40, 1, 1, 0, null, 0, null, null, null, null, null, null, null, null, Trigger: "스킬사용완료시")]);
var hurtPassive = new BattlePassive("hurt_test", true, [new BattleEffect("hurt_react", 1, "자원증가", "자신", 1, 1, 1, 0, "hurt_counter", 0, null, null, null, null, null, null, null, null, Trigger: "피격시")]);
var guardPassive = new BattlePassive("guard_test", true, [new BattleEffect("guard_perm", 1, "받는기본공격피해감소", "자신", 0, 1, 1, 0, "basic_guard", 0, null, null, null, null, null, null, null, null, Trigger: "전투시작")]);
BattleDataSnapshot TriggerSnapshot(bool guarded) => new()
{
    Rules = stackRules,
    Classes = new Dictionary<string, BattleClass> { ["missing"] = new("missing", "비치명", ["p_strike"], true, ["miss_test"]), ["hurt"] = new("hurt", "피격", Array.Empty<string>(), true, guarded ? ["hurt_test", "guard_test"] : ["hurt_test"]) },
    Skills = new Dictionary<string, BattleSkill> { ["p_strike"] = passiveStrike },
    Passives = new Dictionary<string, BattlePassive> { ["miss_test"] = missPassive, ["hurt_test"] = hurtPassive, ["guard_test"] = guardPassive },
    Resources = new Dictionary<string, BattleResource> { ["miss_counter"] = new("miss_counter", "비치명 카운터", "카운터", 0, 0, 0, "가산"), ["hurt_counter"] = new("hurt_counter", "피격 카운터", "카운터", 0, 0, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus> { ["basic_guard"] = new("basic_guard", "기본 공격 방어", "받는기본공격피해감소", .5, "") },
    LoadedAt = DateTimeOffset.UtcNow
};
var triggerBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "missing", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "hurt", 100, 0, 0), TriggerSnapshot(false), new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
var guardedBattle = new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", "missing", 100, 0, 0), new CharacterBattleSnapshot(2, "B", "hurt", 100, 0, 0), TriggerSnapshot(true), new FixedBattleRandom(new[] { 0d }.Concat(Enumerable.Repeat(.5d, 100))));
Check(triggerBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "비치명 카운터 +1 (현재 1)")
    && triggerBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "B" && x.Detail == "피격 카운터 +1 (현재 1)"),
    "패시브는 치명타가 아닌 적중(치명타미적중시)과 상대에게 공격받았을 때(피격시)에 반응한다");
var unguardedPassiveHit = triggerBattle.Events.Where(x => x.Type == "DamageDealt" && x.Actor == "A").Select(x => x.Amount).Last();
var guardedPassiveHit = guardedBattle.Events.Where(x => x.Type == "DamageDealt" && x.Actor == "A").Select(x => x.Amount).Last();
Check(unguardedPassiveHit == guardedPassiveHit, "패시브가 주는 피해는 일반 공격이 아니므로 받는기본공격피해감소가 적용되지 않는다");

// ── Issue #5: 상태 지속턴·시너지·지속회복·조건부 피해·약점 노출·활력 ──
Dictionary<string, BattleRule> RulesWith(params (string Id, string Value)[] overrides)
{
    var rules = battleRules.ToDictionary(x => x.Key, x => x.Value);
    foreach (var (id, value) in overrides) rules[id] = rules[id] with { Value = value };
    return rules;
}
BattleEffect Fx(string id, int order, string type, string target, int fixedValue = 0, int count = 1, int duration = 0, string? status = null, string? conditionTarget = null, string? conditionType = null, string? conditionId = null)
    => new(id, order, type, target, fixedValue, count, 1, duration, status, 1, null, conditionTarget, conditionType, conditionId, null, null, null, null);
BattleResult Duel(BattleDataSnapshot snapshot, string classA = "a", string classB = "idle")
    => new BattleEngine().Simulate(new CharacterBattleSnapshot(1, "A", classA, 100, 0, 0), new CharacterBattleSnapshot(2, "B", classB, 100, 0, 0), snapshot, new FixedBattleRandom(Enumerable.Repeat(0d, 400)));
int?[] DamageBy(BattleResult result, string actor) => result.Events.Where(x => x.Type == "DamageDealt" && x.Actor == actor).Select(x => x.Amount).ToArray();
var quietRules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "5"));
var idleClass = new BattleClass("idle", "대기", Array.Empty<string>());

// 지속턴 1인 자기 강화는 다음 내 행동까지 적용되고 그 행동이 끝난 뒤 사라진다(예전에는 다음 행동 직전에 사라져 한 번도 적용되지 않았다).
var selfBuff = new BattleSkill("self_buff", "강화", "일반", null, true, 99, 0, 1, 1, [Fx("self_buff_1", 1, "상태효과", "자신", duration: 1, status: "power_up")]);
var selfBuffSnapshot = new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "강화", ["self_buff"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["self_buff"] = selfBuff }, Statuses = new Dictionary<string, BattleStatus> { ["power_up"] = new("power_up", "강화", "주는피해증가", .5, "") }, LoadedAt = DateTimeOffset.UtcNow };
Check(DamageBy(Duel(selfBuffSnapshot), "A").SequenceEqual(new int?[] { 78, 52 }), "지속턴 1 자기 강화는 다음 내 행동(일반 공격 52→78)까지 적용되고 그다음 행동에는 사라진다");

// 상대에게 건 디버프는 상대의 턴으로 센다. 지속 2면 상대 턴 두 번이 지나기 전까지 내 다음 공격 한 번에 적용된다.
var debuffMarkSkill = new BattleSkill("mark", "표식", "일반", null, true, 99, 0, 1, 1, [Fx("mark_1", 1, "상태효과", "상대", duration: 2, status: "exposed")]);
var debuffMarkSnapshot = new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "표식", ["mark"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["mark"] = debuffMarkSkill }, Statuses = new Dictionary<string, BattleStatus> { ["exposed"] = new("exposed", "노출", "받는피해증가", 1, "") }, LoadedAt = DateTimeOffset.UtcNow };
Check(DamageBy(Duel(debuffMarkSnapshot), "A").SequenceEqual(new int?[] { 104, 52 }), "상대에게 건 지속 2 디버프는 상대 턴 기준으로 차감되어 내 다음 공격 한 번에만 적용된다");

// 지속방식=누적(고양)은 다시 받을 때 남은 턴에 더하고, 기본(갱신)은 큰 값으로만 갱신한다.
var accumulateSkill = new BattleSkill("stack", "누적", "일반", null, true, 99, 0, 1, 1,
    [Fx("stack_1", 1, "상태효과", "자신", duration: 3, status: "uplift_acc"), Fx("stack_2", 2, "상태효과", "자신", duration: 3, status: "uplift_acc"), Fx("stack_3", 3, "상태효과", "자신", duration: 3, status: "plain_buff"), Fx("stack_4", 4, "상태효과", "자신", duration: 3, status: "plain_buff")]);
var accumulateSnapshot = new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "누적", ["stack"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["stack"] = accumulateSkill },
    Statuses = new Dictionary<string, BattleStatus> { ["uplift_acc"] = new("uplift_acc", "고양", "없음", 0, "") { AccumulatesDuration = true }, ["plain_buff"] = new("plain_buff", "일반", "없음", 0, "") }, LoadedAt = DateTimeOffset.UtcNow };
var accumulateEvents = Duel(accumulateSnapshot).Events;
Check(accumulateEvents.Where(x => x.Type == "StatusApplied" && x.Detail == "고양").Select(x => x.Amount).SequenceEqual(new int?[] { 3, 6 })
    && accumulateEvents.Where(x => x.Type == "StatusApplied" && x.Detail == "일반").Select(x => x.Amount).SequenceEqual(new int?[] { 3 }),
    "지속방식=누적 상태는 다시 받으면 남은 턴에 3턴을 더하고, 기본 상태는 같은 지속턴으로 다시 받아도 늘지 않는다");

// [시너지] 옵션은 같은 효과유형끼리 가장 높은 값 하나만 적용되고, 일반 옵션은 그대로 합산된다.
var synergyTypes = new HashSet<string>(StringComparer.Ordinal) { "주는피해증가" };
var synergySkill = new BattleSkill("synergy", "시너지", "일반", null, true, 99, 0, 1, 1,
    [Fx("syn_1", 1, "상태효과", "자신", duration: 5, status: "syn_high"), Fx("syn_2", 2, "상태효과", "자신", duration: 5, status: "syn_low"), Fx("syn_3", 3, "상태효과", "자신", duration: 5, status: "plain_power")]);
var synergySnapshot = new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "시너지", ["synergy"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["synergy"] = synergySkill },
    Statuses = new Dictionary<string, BattleStatus> { ["syn_high"] = new("syn_high", "심포니", "주는피해증가|브레이크면역", .3, "") { SynergyTypes = synergyTypes }, ["syn_low"] = new("syn_low", "고양(희망)", "주는피해증가", .1, "") { SynergyTypes = synergyTypes }, ["plain_power"] = new("plain_power", "일반", "주는피해증가", .2, "") }, LoadedAt = DateTimeOffset.UtcNow };
Check(DamageBy(Duel(synergySnapshot), "A").First() == 78, "시너지 주는 피해 30%와 10%는 30%만, 일반 옵션 20%는 합산되어 일반 공격 52가 78(+50%)이 된다");
var mixedStatus = new BattleStatus("mixed", "고양(용맹)", "쿨다운감소|악상피해증가", 1, "") { Values = [1, .1] };
Check(mixedStatus.ValueOf("쿨다운감소") == 1 && mixedStatus.ValueOf("악상피해증가") == .1 && new BattleStatus("single", "단일", "받는치명타확률증가|받는방어무시", .5, "").ValueOf("받는방어무시") == .5,
    "복합 상태는 값을 효과유형 순서대로 따로 가질 수 있고, 값이 하나면 모든 효과유형이 공유한다");

// 조건부피해증가는 스킬 실행 전 상태로 판정한다. 같은 스킬이 먼저 건 표식으로는 첫 사용이 강화되지 않는다.
var twoUseRules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "3"), ("minimum_skill_cooldown", "1"));
var shockSkill = new BattleSkill("shock", "충격", "일반", null, true, 1, 0, 1, 1,
    [Fx("shock_mark", 1, "상태효과", "상대", duration: 5, status: "dazed"), Fx("shock_hit", 2, "피해", "상대", fixedValue: 100), Fx("shock_bonus", 3, "조건부피해증가", "상대", fixedValue: 50, conditionTarget: "상대", conditionType: "상태효과보유", conditionId: "dazed")]);
var shockSnapshot = new BattleDataSnapshot { Rules = twoUseRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "충격", ["shock"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["shock"] = shockSkill }, Statuses = new Dictionary<string, BattleStatus> { ["dazed"] = new("dazed", "현기증", "없음", 0, "") }, LoadedAt = DateTimeOffset.UtcNow };
Check(DamageBy(Duel(shockSnapshot), "A").SequenceEqual(new int?[] { 100, 150 }), "조건부피해증가(고정값 50)는 시전 전 현기증 보유 시에만 피해를 ×1.5 곱연산한다");

// 두려움처럼 "이미 현기증인 대상"에게만 주는 효과는 현기증 부여 행보다 앞 순서에 조건을 걸어 시전 전 상태로 판정한다.
var strokeSkill = new BattleSkill("stroke", "연타", "일반", null, true, 1, 0, 1, 1,
    [Fx("stroke_fear", 1, "지속피해", "상대", fixedValue: 10, count: 2, duration: 2, status: "fear", conditionTarget: "상대", conditionType: "상태효과보유", conditionId: "dazed"), Fx("stroke_daze", 2, "상태효과", "상대", duration: 5, status: "dazed")]);
var strokeSnapshot = new BattleDataSnapshot { Rules = twoUseRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "연타", ["stroke"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["stroke"] = strokeSkill }, Statuses = new Dictionary<string, BattleStatus> { ["dazed"] = new("dazed", "현기증", "없음", 0, ""), ["fear"] = new("fear", "두려움", "없음", 0, "") }, LoadedAt = DateTimeOffset.UtcNow };
var fearApplied = Duel(strokeSnapshot).Events.Where(x => x.Type == "StatusApplied" && x.Detail == "두려움").ToArray();
Check(fearApplied.Length == 1, "두려움은 첫 사용(현기증 없음)에는 붙지 않고 현기증이 남은 두 번째 사용에만 붙는다");

// 고정값 지속피해는 보유자 턴마다 고정값 × fixed_damage_scale을 준다(방어력 0, 받는 피해 보정 없음).
var fixedDotSkill = new BattleSkill("fixed_dot", "현기증", "일반", null, true, 99, 0, 1, 1, [Fx("fixed_dot_1", 1, "지속피해", "상대", fixedValue: 30, count: 2, duration: 2, status: "dazed")]);
var fixedDotSnapshot = new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "현기증", ["fixed_dot"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["fixed_dot"] = fixedDotSkill }, Statuses = new Dictionary<string, BattleStatus> { ["dazed"] = new("dazed", "현기증", "없음", 0, "") }, LoadedAt = DateTimeOffset.UtcNow };
Check(Duel(fixedDotSnapshot).Events.Where(x => x.Type == "StatusDamage" && x.Target == "B").Select(x => x.Amount).SequenceEqual(new int?[] { 30, 30 }), "고정값 지속피해 2턴은 상대 턴마다 고정값만큼 두 번 들어간다");

// 약점 노출: 스킬 공격의 첫 타격에만 치명타 +50%·방어도 무시 50%를 적용하고 소모한다. 일반 공격은 소모하지 않는다.
var weakRules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "3"), ("base_defense", "20"));
var weakStatus = new BattleStatus("weak_point_exposure", "약점 노출", "받는치명타확률증가|받는방어무시|첫스킬타격소모", .5, "");
var weakMulti = new BattleSkill("weak_multi", "연속 사격", "일반", null, true, 99, 0, 1, 1, [Fx("weak_multi_1", 1, "상태효과", "상대", duration: 3, status: "weak_point_exposure"), Fx("weak_multi_2", 2, "피해", "상대", fixedValue: 100, count: 3)]);
var weakMultiSnapshot = new BattleDataSnapshot { Rules = weakRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "약점", ["weak_multi"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["weak_multi"] = weakMulti }, Statuses = new Dictionary<string, BattleStatus> { ["weak_point_exposure"] = weakStatus }, LoadedAt = DateTimeOffset.UtcNow };
var weakMultiBattle = Duel(weakMultiSnapshot);
Check(DamageBy(weakMultiBattle, "A").Take(3).SequenceEqual(new int?[] { 135, 80, 80 }) && weakMultiBattle.Events.Count(x => x.Type == "StatusConsumed") == 1,
    "약점 노출은 다단 스킬의 첫 타격만 방어도 절반 무시((100-10)×치명타 1.5=135)하고 소모되어 나머지 타격은 80이다");
var weakSingle = new BattleSkill("weak_single", "스트링 샷", "일반", null, true, 99, 0, 1, 1, [Fx("weak_single_1", 1, "피해", "상대", fixedValue: 100), Fx("weak_single_2", 2, "상태효과", "상대", duration: 3, status: "weak_point_exposure")]);
var weakSingleSnapshot = new BattleDataSnapshot { Rules = weakRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "약점", ["weak_single"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["weak_single"] = weakSingle }, Statuses = new Dictionary<string, BattleStatus> { ["weak_point_exposure"] = weakStatus }, LoadedAt = DateTimeOffset.UtcNow };
var weakSingleBattle = Duel(weakSingleSnapshot);
Check(!weakSingleBattle.Events.Any(x => x.Type == "StatusConsumed") && weakSingleBattle.Events.Count(x => x.Type == "CriticalHit" && x.Actor == "A") == 1,
    "약점 노출을 남긴 스킬 자신은 혜택을 받지 않고, 이어지는 일반 공격은 치명타 보너스만 받고 약점 노출을 소모하지 않는다");

// 활력: 회복 전 체력이 40% 미만이면 지속회복을 시작하고, 재발동 대기 동안에는 같은 행동의 다른 회복으로도 다시 발동하지 않는다.
var vitalityRules = RulesWith(("base_max_hp", "100"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "3"), ("normal_attack_multiplier", "0.01"));
var vitalitySkill = new BattleSkill("vital_heal", "회복", "일반", null, true, 99, 0, 1, 1,
    [Fx("vital_hurt", 1, "피해", "자신", fixedValue: 70), Fx("vital_heal_1", 2, "회복", "자신", fixedValue: 5), Fx("vital_heal_2", 3, "회복", "자신", fixedValue: 5)]);
var vitalityPassive = new BattlePassive("vitality_test", true, [new BattleEffect("vit_regen", 1, "지속회복", "자신", 10, 2, 1, 2, "vitality_regen", 0, null, "자신", "HP비율", null, "<", "0.4", null, null, 1d, "회복적용시", null, null, 8)]);
var vitalitySnapshot = new BattleDataSnapshot { Rules = vitalityRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "활력", ["vital_heal"], PassiveIds: ["vitality_test"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["vital_heal"] = vitalitySkill },
    Passives = new Dictionary<string, BattlePassive> { ["vitality_test"] = vitalityPassive }, Statuses = new Dictionary<string, BattleStatus> { ["vitality_regen"] = new("vitality_regen", "활력", "없음", 0, "") { AccumulatesDuration = true } }, LoadedAt = DateTimeOffset.UtcNow };
var vitalityEvents = Duel(vitalitySnapshot).Events;
Check(vitalityEvents.Count(x => x.Type == "StatusApplied" && x.Detail == "활력") == 1 && vitalityEvents.Any(x => x.Type == "StatusHeal" && x.Target == "A" && x.Amount == 10),
    "활력은 회복 전 체력 30%에서 발동하고, 같은 행동의 두 번째 회복(회복 전 35%)에는 재발동 대기로 다시 발동하지 않으며, 다음 내 턴에 지속 회복한다");

// 재사용으로 상태를 끝낸 경우, 행동 뒤 같은 상태의 "상태만료 시" 파생이 한 번 더 발동하지 않는다(라이징 윈드밀 중복 방지).
var feignBoth = new BattleSkill("feign_both", "죽은 척 하기", "일반", null, true, 6, 0, 1, 1, [Fx("feign_both_1", 1, "받는피해감소", "자신", duration: 1, status: "feign_both_state")]);
var risingBoth = new BattleSkill("rising_both", "라이징 윈드밀", "파생", "feign_both", true, 0, 0, 1, 1, [Fx("rising_both_1", 1, "피해", "상대")]);
var feignBothSnapshot = new BattleDataSnapshot { Rules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "7")), Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "죽은 척", ["feign_both"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["feign_both"] = feignBoth, ["rising_both"] = risingBoth }, Statuses = new Dictionary<string, BattleStatus> { ["feign_both_state"] = new("feign_both_state", "죽은 척", "받는피해감소", .4, "") },
    Derivations = [new BattleDerivation("both_expire", "feign_both", "rising_both", "조건", 0, 1, "상태효과보유", "feign_both_state", false, "상태만료 시", 100), new BattleDerivation("both_reuse", "feign_both", "rising_both", "조건", 0, 1, "상태효과보유", "feign_both_state", false, "재사용 시", 100)], LoadedAt = DateTimeOffset.UtcNow };
Check(Duel(feignBothSnapshot).Events.Count(x => x.Type == "SkillUsed" && x.Detail == "라이징 윈드밀") == 1, "죽은 척을 재사용으로 끝내면 라이징 윈드밀은 한 번만 발동한다");

// 힐러 보호막: 분류=보호막 자원은 화면 흡수량 × fixed_damage_scale만큼 지속 피해·일반 공격을 먼저 흡수하고, 모두 깎이면 자원소진시가 발동한다.
var shieldRules = RulesWith(("base_max_hp", "1000"), ("base_attack", "100"), ("base_defense", "0"), ("fixed_damage_scale", "0.5"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "4"));
var shieldResources = new Dictionary<string, BattleResource> { ["test_shield"] = new("test_shield", "보호막", "보호막", 0, 0, 0, "가산"), ["test_shield_broken"] = new("test_shield_broken", "보호막 파괴", "자원", 1, 0, 0, "교체") };
var shieldBrokenPassive = new BattlePassive("test_shield_passive", true, [new BattleEffect("tsp_01", 1, "자원설정", "자신", 1, 1, 1, 0, "test_shield_broken", 0, null, null, null, null, null, null, null, null, 1d, "자원소진시", null, "test_shield")]);
var shieldSnapshot = new BattleDataSnapshot
{
    Rules = shieldRules,
    Classes = new Dictionary<string, BattleClass> { ["guard"] = new("guard", "보호막", ["test_guard"], PassiveIds: ["test_shield_passive"]), ["curse"] = new("curse", "저주", ["test_curse"]) },
    Skills = new Dictionary<string, BattleSkill> { ["test_guard"] = new("test_guard", "보호", "일반", null, true, 99, 0, 1, 1, [Fx("test_guard_1", 1, "자원증가", "자신", fixedValue: 100, status: "test_shield")]), ["test_curse"] = new("test_curse", "저주", "일반", null, true, 99, 0, 1, 1, [Fx("test_curse_1", 1, "지속피해", "상대", fixedValue: 40, duration: 2, status: "test_curse_dot")]) },
    Passives = new Dictionary<string, BattlePassive> { ["test_shield_passive"] = shieldBrokenPassive }, Resources = shieldResources,
    Statuses = new Dictionary<string, BattleStatus> { ["test_curse_dot"] = new("test_curse_dot", "저주", "없음", 0, "") }, LoadedAt = DateTimeOffset.UtcNow
};
var shieldBattle = Duel(shieldSnapshot, "guard", "curse");
Check(shieldBattle.Events.Where(x => x.Type == "ShieldAbsorbed" && x.Target == "A").Select(x => x.Amount).SequenceEqual(new int?[] { 20, 30 })
    && shieldBattle.FighterAHp == 900 && shieldBattle.Events.Any(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "보호막 파괴 +1 (현재 1)"),
    "보호막 100(×0.5=50)은 지속 피해 20을 흡수한 뒤 남은 30으로 일반 공격 130 중 30만 막고, 모두 깎이면 자원소진시 패시브를 발동한다");

// 보호막이 둘이면 지속시간이 있는 보호막(프로텍션)부터 흡수한다. 유지자원ID 상태(프로텍션 지속 회복)는 그 보호막이 깨지면 함께 해제되고, 남아 있으면 계속 회복한다(GitHub Issue #13).
BattleDataSnapshot FortifySnapshot(double normalAttackMultiplier, int selfHit = 0) => new()
{
    Rules = RulesWith(("base_max_hp", "1000"), ("base_attack", "100"), ("base_defense", "0"), ("fixed_damage_scale", "0.5"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "3"), ("normal_attack_multiplier", normalAttackMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture))),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "보루", ["fortify"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["fortify"] = new("fortify", "보루", "일반", null, true, 99, 0, 1, 1, (selfHit > 0 ? [Fx("fortify_0", 1, "피해", "자신", fixedValue: selfHit)] : Array.Empty<BattleEffect>()).Concat([Fx("fortify_1", 2, "자원설정", "자신", fixedValue: 40, status: "timed_shield"), Fx("fortify_2", 3, "지속회복", "자신", fixedValue: 10, duration: 3, status: "fort_regen")]).ToArray()) },
    Resources = new Dictionary<string, BattleResource> { ["timed_shield"] = new("timed_shield", "시한 보호막", "보호막", 0, 0, 3, "교체"), ["perm_shield"] = new("perm_shield", "영구 보호막", "보호막", 0, 100, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus> { ["fort_regen"] = new("fort_regen", "보루 회복", "없음", 0, "") { SustainResourceId = "timed_shield" } }, LoadedAt = DateTimeOffset.UtcNow
};
var brokenFort = Duel(FortifySnapshot(1.3)).Events;
Check(brokenFort.Where(x => x.Type == "ShieldAbsorbed" && x.Target == "A").Select(x => (x.Detail, x.Amount)).SequenceEqual(new (string?, int?)[] { ("시한 보호막", 20), ("영구 보호막", 50) })
    && brokenFort.Any(x => x.Type == "StatusExpired" && x.Actor == "A" && x.Detail == "보루 회복") && !brokenFort.Any(x => x.Type == "StatusHeal"),
    "일반 공격 130은 시한 보호막 20을 먼저 깎고 영구 보호막에서 50을 막으며, 시한 보호막이 깨지면 유지자원 상태의 지속 회복도 끝난다");
var heldFort = Duel(FortifySnapshot(0.1, selfHit: 300)).Events;
Check(heldFort.Count(x => x.Type == "ShieldAbsorbed" && x.Detail == "시한 보호막") == 1 && !heldFort.Any(x => x.Type == "StatusExpired" && x.Detail == "보루 회복")
    && heldFort.Any(x => x.Type == "StatusHeal" && x.Target == "A" && x.Detail == "보루 회복" && x.Amount == 5),
    "시한 보호막이 남아 있으면 유지자원 상태의 지속 회복(10×0.5=5)이 다음 턴에 들어간다(체력을 먼저 깎아 둠)");

// 기본공격적중시는 일반 공격이 피해를 줬을 때만, 추가타적중시는 스킬·일반 공격의 추가타마다 발동한다.
var hitTriggerRules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "3"), ("additional_hit_chance", "1"));
var hitTriggerResources = new Dictionary<string, BattleResource> { ["basic_hits"] = new("basic_hits", "기본 공격 적중", "중첩", 0, 0, 0, "가산"), ["extra_hits"] = new("extra_hits", "추가타 적중", "중첩", 0, 0, 0, "가산") };
var hitTriggerPassive = new BattlePassive("test_hit_trigger", true,
[
    new BattleEffect("tht_01", 1, "자원증가", "자신", 1, 1, 1, 0, "basic_hits", 0, null, null, null, null, null, null, null, null, 1d, "기본공격적중시"),
    new BattleEffect("tht_02", 2, "자원증가", "자신", 1, 1, 1, 0, "extra_hits", 0, null, null, null, null, null, null, null, null, 1d, "추가타적중시")
]);
var hitTriggerSnapshot = new BattleDataSnapshot
{
    Rules = hitTriggerRules,
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "적중", ["test_strike"], PassiveIds: ["test_hit_trigger"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["test_strike"] = new("test_strike", "일격", "일반", null, true, 99, 0, 1, 1, [Fx("test_strike_1", 1, "피해", "상대", fixedValue: 10)]) },
    Passives = new Dictionary<string, BattlePassive> { ["test_hit_trigger"] = hitTriggerPassive }, Resources = hitTriggerResources, LoadedAt = DateTimeOffset.UtcNow
};
var hitTriggerEvents = Duel(hitTriggerSnapshot).Events.Where(x => x.Type == "ResourceChanged" && x.Actor == "A").Select(x => x.Detail).ToArray();
Check(hitTriggerEvents.SequenceEqual(new[] { "추가타 적중 +1 (현재 1)", "추가타 적중 +1 (현재 2)", "기본 공격 적중 +1 (현재 1)" }),
    "스킬 추가타와 일반 공격 추가타는 추가타적중시를 두 번, 일반 공격 적중은 기본공격적중시를 한 번만 발동한다");

// 가드(전사 방패 치기): 타격마다 가드 확률로 막아 가드피해감소만큼 덜 받고, 막은 쪽의 가드시 패시브를 막은 타격마다 발동한다. 추가타는 따로 가드하지 않는다.
BattleDataSnapshot GuardSnapshot(double chance) => new()
{
    Rules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "2")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "가드", ["test_guard"], PassiveIds: ["test_guard_count"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["test_guard"] = new("test_guard", "방패 들기", "일반", null, true, 99, 0, 1, 1, [Fx("test_guard_1", 1, "상태효과", "자신", duration: 2, status: "test_guard")]) },
    Passives = new Dictionary<string, BattlePassive> { ["test_guard_count"] = new("test_guard_count", true, [new BattleEffect("tgc_01", 1, "자원증가", "자신", 1, 1, 1, 0, "guards", 0, null, null, null, null, null, null, null, null, 1d, "가드시")]) },
    Resources = new Dictionary<string, BattleResource> { ["guards"] = new("guards", "가드 횟수", "중첩", 0, 0, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus> { ["test_guard"] = new("test_guard", "가드", "가드|가드피해감소", 0, "") { Values = [chance, .5] } },
    LoadedAt = DateTimeOffset.UtcNow
};
var unguarded = Duel(GuardSnapshot(0));
var guarded = Duel(GuardSnapshot(1));
Check(!unguarded.Events.Any(x => x.Type == "AttackGuarded") && guarded.Events.Count(x => x.Type == "AttackGuarded" && x.Actor == "B" && x.Target == "A") == 1
    && Math.Abs((DamageBy(guarded, "B")[0] ?? 0) * 2 - (DamageBy(unguarded, "B")[0] ?? 0)) <= 1
    && guarded.Events.Count(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail!.StartsWith("가드 횟수", StringComparison.Ordinal)) == 1,
    "가드에 성공하면 그 타격의 피해가 가드피해감소만큼 줄고 가드시 패시브가 한 번 발동하며, 가드 확률이 없으면 판정하지 않는다");

// 치명타피격시(궁수 순풍): 치명타를 맞은 쪽 관점에서 치명타 타격마다 발동한다. 자기가 치명타를 낸 때는 발동하지 않는다.
var critReceivedSnapshot = new BattleDataSnapshot
{
    Rules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "2"), ("base_critical_chance", "1")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "순풍", Array.Empty<string>(), PassiveIds: ["test_crit_received"]), ["idle"] = idleClass },
    Passives = new Dictionary<string, BattlePassive> { ["test_crit_received"] = new("test_crit_received", true, [new BattleEffect("tcr_01", 1, "자원증가", "자신", 1, 1, 1, 0, "crits_taken", 0, null, null, null, null, null, null, null, null, 1d, "치명타피격시")]) },
    Resources = new Dictionary<string, BattleResource> { ["crits_taken"] = new("crits_taken", "받은 치명타", "중첩", 0, 0, 0, "가산") },
    LoadedAt = DateTimeOffset.UtcNow
};
var critReceived = Duel(critReceivedSnapshot);
Check(critReceived.Events.Count(x => x.Type == "CriticalHit") == 2 && critReceived.Events.Count(x => x.Type == "ResourceChanged" && x.Actor == "A" && x.Detail == "받은 치명타 +1 (현재 1)") == 1
    && !critReceived.Events.Any(x => x.Type == "ResourceChanged" && x.Detail == "받은 치명타 +1 (현재 2)"),
    "치명타피격시는 상대의 치명타에 맞았을 때만 발동하고, 자기가 낸 치명타에는 발동하지 않는다");

// 브레이크피격시(마법사 마나 실드): 브레이크 피해를 받아 게이지가 오를 때 맞은 쪽 관점에서 발동한다. 이미 브레이크 상태라 게이지가 막히면 발동하지 않는다.
var breakReceivedSnapshot = new BattleDataSnapshot
{
    Rules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "4"), ("break_gauge_maximum", "1"), ("minimum_skill_cooldown", "1")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "블링크", Array.Empty<string>(), PassiveIds: ["test_break_received"]), ["b"] = new("b", "브레이커", ["breaker"]) },
    Skills = new Dictionary<string, BattleSkill> { ["breaker"] = new("breaker", "넘어뜨리기", "일반", null, true, 1, 0, 1, 1, [Fx("brk_1", 1, "브레이크피해", "상대", 1)]) },
    Passives = new Dictionary<string, BattlePassive> { ["test_break_received"] = new("test_break_received", true, [new BattleEffect("tbr_01", 1, "자원증가", "자신", 1, 1, 1, 0, "breaks_taken", 0, null, null, null, null, null, null, null, null, 1d, "브레이크피격시")]) },
    Resources = new Dictionary<string, BattleResource> { ["breaks_taken"] = new("breaks_taken", "받은 브레이크 피해", "중첩", 0, 0, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus> { ["break_broken"] = new("break_broken", "브레이크", "브레이크", 0, "") },
    LoadedAt = DateTimeOffset.UtcNow
};
var breakReceived = Duel(breakReceivedSnapshot, classB: "b");
Check(breakReceived.Events.Count(x => x.Type == "BreakActivated") == 1 && breakReceived.Events.Any(x => x.Type == "BreakGaugeBlocked")
    && breakReceived.Events.Count(x => x.Type == "ResourceChanged" && x.Actor == "A") == 1 && breakReceived.Events.Any(x => x.Type == "ResourceChanged" && x.Detail == "받은 브레이크 피해 +1 (현재 1)"),
    "브레이크피격시는 브레이크 피해로 게이지가 오를 때 맞은 쪽에서 발동하고, 이미 브레이크라 막힌 피해에는 발동하지 않는다");

// 체력소모시(대검전사 보복): 피해로 잃은 체력을 누적해 최대 체력의 10%마다 한 번씩 발동한다. 한 번에 35%를 잃으면 세 번 발동하고 남은 5%는 다음 피해에 이어 센다.
var hpLossSnapshot = new BattleDataSnapshot
{
    Rules = RulesWith(("base_max_hp", "100"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "4"), ("normal_attack_multiplier", "0.1"), ("minimum_skill_cooldown", "1")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "보복", Array.Empty<string>(), PassiveIds: ["test_hp_loss"]), ["b"] = new("b", "강타", ["smash"]) },
    Skills = new Dictionary<string, BattleSkill> { ["smash"] = new("smash", "강타", "일반", null, true, 1, 0, 1, 1, [Fx("smash_1", 1, "피해", "상대", 35)]) },
    Passives = new Dictionary<string, BattlePassive> { ["test_hp_loss"] = new("test_hp_loss", true, [new BattleEffect("thl_01", 1, "자원증가", "자신", 1, 1, 1, 0, "hp_lost_steps", 0, null, null, null, null, null, null, null, null, 1d, "체력소모시")]) },
    Resources = new Dictionary<string, BattleResource> { ["hp_lost_steps"] = new("hp_lost_steps", "체력 소모", "중첩", 0, 0, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus>(),
    LoadedAt = DateTimeOffset.UtcNow
};
var hpLoss = Duel(hpLossSnapshot, classB: "b");
Check(hpLoss.FighterAHp == 30 && hpLoss.Events.Count(x => x.Type == "ResourceChanged" && x.Actor == "A") == 7 && hpLoss.Events.Any(x => x.Type == "ResourceChanged" && x.Detail == "체력 소모 +1 (현재 7)"),
    "체력소모시는 잃은 체력 10%마다 발동하고(35 → 3회), 남은 양을 다음 피해에 이어 센다(70 → 7회)");

// 방어력증가(대검전사 불굴): 보유자의 방어력에 1 + 값을 곱해 받는 피해에서 더 많이 뺀다.
Dictionary<string, BattleStatus> defenseStatuses = new() { ["test_defense"] = new("test_defense", "불굴", "방어력증가", 1.5, "") };
BattleDataSnapshot DefenseSnapshot(bool withStatus) => new()
{
    Rules = RulesWith(("base_max_hp", "1000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "2"), ("base_defense", "20")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "불굴", Array.Empty<string>(), PassiveIds: withStatus ? ["test_defense_up"] : []), ["idle"] = idleClass },
    Passives = new Dictionary<string, BattlePassive> { ["test_defense_up"] = new("test_defense_up", true, [new BattleEffect("tdu_01", 1, "방어력증가", "자신", 0, 1, 1, 0, "test_defense", 0, null, null, null, null, null, null, null, null, 1d, "전투시작")]) },
    Statuses = defenseStatuses,
    LoadedAt = DateTimeOffset.UtcNow
};
Check(DamageBy(Duel(DefenseSnapshot(false)), "B").SequenceEqual(new int?[] { 32 }) && DamageBy(Duel(DefenseSnapshot(true)), "B").SequenceEqual(new int?[] { 2 }),
    "방어력증가 1.5는 방어력 20을 50으로 늘려 일반 공격 52의 피해를 32에서 2로 줄인다");

// 방어무시(듀얼블레이드 스플릿 슬래시): 공격하는 쪽이 가진 값만큼 상대 방어력을 무시한다. 중첩자원ID로 중첩당 값을 곱한다.
BattleDataSnapshot PierceSnapshot(int stacks) => new()
{
    Rules = RulesWith(("base_max_hp", "1000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "2"), ("base_defense", "20")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "방어 무시", Array.Empty<string>(), PassiveIds: ["test_pierce"]), ["idle"] = idleClass },
    Passives = new Dictionary<string, BattlePassive> { ["test_pierce"] = new("test_pierce", true, [new BattleEffect("tpi_01", 1, "방어무시", "자신", 0, 1, 1, 0, "test_pierce_power", 0, null, null, null, null, null, null, null, null, 1d, "전투시작")]) },
    Resources = new Dictionary<string, BattleResource> { ["test_pierce_stack"] = new("test_pierce_stack", "방어력 무시", "자원", 4, stacks, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus> { ["test_pierce_power"] = new("test_pierce_power", "방어력 무시", "방어무시", 0.25, "", StackResourceId: "test_pierce_stack") },
    LoadedAt = DateTimeOffset.UtcNow
};
Check(DamageBy(Duel(PierceSnapshot(0)), "A").SequenceEqual(new int?[] { 32 }) && DamageBy(Duel(PierceSnapshot(2)), "A").SequenceEqual(new int?[] { 42 })
    && DamageBy(Duel(PierceSnapshot(4)), "A").SequenceEqual(new int?[] { 52 }) && DamageBy(Duel(PierceSnapshot(4)), "B").SequenceEqual(new int?[] { 32 }),
    "방어무시는 공격하는 쪽의 피해에만 상대 방어력 20을 중첩당 25%씩 무시한다(32 → 42 → 52)");

// 중첩방식=선점(음유시인 악상): 같은 분류의 선점 자원을 이미 가지고 있으면 새 자원을 얻지 못하고, 먼저 얻은 자원이 소모되면 다시 얻을 수 있다.
var firstComeResources = new Dictionary<string, BattleResource>
{
    ["first_a"] = new("first_a", "선점 A", "선점분류", 1, 0, 0, "선점"),
    ["first_b"] = new("first_b", "선점 B", "선점분류", 1, 0, 0, "선점")
};
var firstComeSkill = new BattleSkill("first_come", "선점", "일반", null, true, 99, 0, 1, 1,
    [Fx("fc_1", 1, "자원설정", "자신", 1, status: "first_a"), Fx("fc_2", 2, "자원설정", "자신", 1, status: "first_b"),
     new BattleEffect("fc_3", 3, "자원소모", "자신", 0, 1, 1, 0, "first_a", 0, null, null, null, null, null, null, null, "전부"), Fx("fc_4", 4, "자원설정", "자신", 1, status: "first_b")]);
var firstComeEvents = Duel(new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "선점", ["first_come"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["first_come"] = firstComeSkill }, Resources = firstComeResources, LoadedAt = DateTimeOffset.UtcNow })
    .Events.Where(x => x.Type == "ResourceChanged" && x.Actor == "A").Select(x => x.Detail).ToArray();
Check(firstComeEvents.SequenceEqual(new[] { "선점 A +1 (현재 1)", "선점 A -1 (현재 0)", "선점 B +1 (현재 1)" }),
    "중첩방식=선점은 같은 분류의 자원을 이미 가지고 있으면 새 자원을 얻지 못하고, 먼저 얻은 자원이 소모되면 얻는다");

// 체력비례지속피해증폭(힐러 쇠약): 틱 직전 HP 비율만큼 그 지속 피해를 키운다(값 1 → 가득 찬 체력에서 ×2).
var weakenRules = RulesWith(("base_max_hp", "1000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "5"));
var weakenSkill = new BattleSkill("weaken", "쇠약", "일반", null, true, 99, 0, 1, 1, [Fx("weaken_1", 1, "지속피해", "상대", fixedValue: 100, duration: 2, status: "weaken_dot")]);
var weakenSnapshot = new BattleDataSnapshot { Rules = weakenRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "쇠약", ["weaken"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["weaken"] = weakenSkill },
    Statuses = new Dictionary<string, BattleStatus> { ["weaken_dot"] = new("weaken_dot", "쇠약", "주는피해감소|체력비례지속피해증폭", 0, "") { Values = [0, 1] } }, LoadedAt = DateTimeOffset.UtcNow };
Check(Duel(weakenSnapshot).Events.Where(x => x.Type == "StatusDamage" && x.Target == "B").Select(x => x.Amount).SequenceEqual(new int?[] { 200, 175 }),
    "쇠약 100은 체력이 가득할 때 200, 일반 공격 52까지 받아 74.8%일 때 175가 된다");

// 턴 시작 상태 효과 묶음의 제목은 그 턴의 주인이다. A가 건 지속 피해가 B의 턴에 들어가도 "B의 상태 효과"로 보여야 한다(힐러 공포 로그 오해 사례).
var dotLog = DiscordBot_Molly.Commands.BattleLog.Format(Duel(weakenSnapshot).Events).SelectMany(x => x.Blocks).ToArray();
Check(dotLog.Any(x => x.Title == "⏳ B의 상태 효과" && x.Tone == DiscordBot_Molly.Commands.BattleLogTone.TurnStatus && x.Body.Contains("쇠약!")) && !dotLog.Any(x => x.Title == "⏳ A의 상태 효과" && x.Body.Contains("쇠약!")),
    "A가 건 지속 피해는 B의 턴에 '⏳ B의 상태 효과' 제목 아래 표시된다");

// 전투 로그 임베드: 행동마다 블록 하나, 같은 대상의 연속된 상태 적용·해제는 한 줄, 자원 증감은 본문 끝 작은 글씨 한 줄로 모은다.
var groupedLog = DiscordBot_Molly.Commands.BattleLog.Format(
[
    new("TurnStarted", "A", "B"), new("SkillUsed", "A", "B", Detail: "프로즌 오브"), new("DamageDealt", "A", "B", 100),
    new("ResourceChanged", "A", Detail: "서리 +38 (현재 38)"), new("ResourceChanged", "A", Detail: "궁극기 게이지 +150 (현재 150)"),
    new("StatusApplied", "B", Detail: "마크 오브 아이시클", Amount: 2), new("ResourceChanged", "A", Detail: "동결 +5 (현재 5)"), new("StatusApplied", "B", Detail: "빙결", Amount: 2),
    new("ResourceChanged", "A", Detail: "오버 차지 단계 +1 (현재 1)"), new("ResourceChanged", "A", Detail: "오버 차지 단계 -1 (현재 0)"), new("ResourceChanged", "A", Detail: "임시 집중이(가) 사라졌습니다."),
    new("StatusApplied", "A", Detail: "아드레날린", Amount: 1), new("StatusApplied", "A", Detail: "스닉 어택", Amount: 2),
    new("DerivedSkillUsed", "A", "B", Detail: "섀터"), new("DamageDealt", "A", "B", 50),
    new("TurnStarted", "B", "A"), new("StatusDamage", "A", "B", 30, "빙결"), new("StatusExpired", "B", Detail: "마크 오브 아이시클"), new("StatusExpired", "B", Detail: "빙결"),
    new("NormalAttackUsed", "B", "A"), new("DamageDealt", "B", "A", 10)
], "A").ToArray();
var skillBlock = groupedLog[0].Blocks.Single();
var skillLines = skillBlock.Body.Split('\n');
Check(groupedLog.Length == 2 && skillBlock.Title == "A이(가) 프로즌 오브을(를) 사용합니다!" && skillBlock.Tone == DiscordBot_Molly.Commands.BattleLogTone.FighterA
    && skillLines.SequenceEqual(new[]
    {
        "B에게 100의 피해를 입혔습니다!", "B에게 **마크 오브 아이시클**·**빙결** 상태가 적용되었습니다! (2턴)", "A에게 **아드레날린**(1턴)·**스닉 어택**(2턴) 상태가 적용되었습니다!",
        "**↳ A이(가) 섀터을(를) 사용합니다!**", "B에게 50의 피해를 입혔습니다!", "-# 📊 A · 서리 38 (+38) · 궁극기 게이지 150 (+150) · 동결 5 (+5) · 오버 차지 단계 0 · 임시 집중 사라짐"
    }),
    "스킬 사용은 임베드 제목, 파생은 본문 소제목이 되고 상태 적용은 대상별로 묶으며 자원 증감은 순변화량으로 본문 끝에 모은다");
var turnBlocks = groupedLog[1].Blocks;
Check(turnBlocks.Count == 2 && turnBlocks[0] is { Title: "⏳ B의 상태 효과", Tone: DiscordBot_Molly.Commands.BattleLogTone.TurnStatus } && turnBlocks[0].Body.EndsWith("B의 **마크 오브 아이시클**·**빙결** 상태가 풀렸습니다.", StringComparison.Ordinal)
    && turnBlocks[1] is { Title: "B의 일반 공격!", Tone: DiscordBot_Molly.Commands.BattleLogTone.FighterB },
    "턴 시작 상태 효과는 회색 블록으로 행동 블록과 나누고 연속된 상태 해제를 한 줄로 묶는다");
var manyBlocks = new DiscordBot_Molly.Commands.BattleLogMessage(Enumerable.Range(0, 12).Select(i => new DiscordBot_Molly.Commands.BattleLogBlock("t" + i, new string('x', 1500), DiscordBot_Molly.Commands.BattleLogTone.FighterA)).ToArray());
var split = DiscordBot_Molly.Commands.BattleLog.SplitForDiscord(manyBlocks).ToArray();
Check(split.Sum(x => x.Count) == 12 && split.All(x => x.Count <= DiscordBot_Molly.Commands.BattleLog.MaxEmbedsPerMessage && x.Sum(b => b.Body.Length + (b.Title?.Length ?? 0)) <= DiscordBot_Molly.Commands.BattleLog.MaxMessageLength),
    "한 턴의 임베드가 Discord 제한(메시지당 10개·6000자)을 넘으면 여러 메시지로 나눈다");

// 회복의 수치참조(루미너스 샤드): 소모중첩배율이면 고정값 × 참조 자원을 1회 회복량으로 쓰고, 참조가 0이면 회복하지 않는다.
var shardHealResources = new Dictionary<string, BattleResource> { ["shards"] = new("shards", "결정", "중첩", 0, 0, 0, "가산"), ["no_shards"] = new("no_shards", "빈 결정", "중첩", 0, 0, 0, "가산") };
var shardHealSkill = new BattleSkill("shard_heal", "결정 치유", "일반", null, true, 99, 0, 1, 1,
[
    Fx("shard_heal_1", 1, "피해", "자신", fixedValue: 500), Fx("shard_heal_2", 2, "자원증가", "자신", fixedValue: 3, status: "shards"),
    new BattleEffect("shard_heal_3", 3, "회복", "자신", 20, 1, 1, 0, null, 0, null, null, null, null, null, null, "shards", "소모중첩배율"),
    new BattleEffect("shard_heal_4", 4, "회복", "자신", 20, 1, 1, 0, null, 0, null, null, null, null, null, null, "no_shards", "소모중첩배율")
]);
var shardHealSnapshot = new BattleDataSnapshot { Rules = quietRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "결정", ["shard_heal"]), ["idle"] = idleClass }, Skills = new Dictionary<string, BattleSkill> { ["shard_heal"] = shardHealSkill }, Resources = shardHealResources, LoadedAt = DateTimeOffset.UtcNow };
Check(Duel(shardHealSnapshot).Events.Where(x => x.Type == "HealApplied" && x.Target == "A").Select(x => x.Amount).SequenceEqual(new int?[] { 60 }),
    "결정 3개 × 20 = 60을 회복하고, 참조 자원이 0인 회복 행은 공격력 배율 회복으로 넘어가지 않고 건너뛴다");

// 중첩방식=개별(힐러 소생): 중첩마다 따로 만료되어 한 개씩 빠진다(가산이면 두 번째 획득이 전체 지속턴을 새로 채워 한꺼번에 사라진다).
var eachStackRules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "8"));
var eachStackResources = new Dictionary<string, BattleResource> { ["each_stack"] = new("each_stack", "개별 중첩", "중첩", 5, 0, 2, "개별") };
var eachStackSnapshot = new BattleDataSnapshot
{
    Rules = eachStackRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "중첩", ["stack_first", "stack_second"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["stack_first"] = new("stack_first", "첫 중첩", "일반", null, true, 99, 0, 1, 1, [Fx("stack_first_1", 1, "자원증가", "자신", fixedValue: 1, status: "each_stack")]), ["stack_second"] = new("stack_second", "둘째 중첩", "일반", null, true, 99, 0, 1, 1, [Fx("stack_second_1", 1, "자원증가", "자신", fixedValue: 1, status: "each_stack")]) },
    Resources = eachStackResources, LoadedAt = DateTimeOffset.UtcNow
};
Check(Duel(eachStackSnapshot).Events.Where(x => x.Type == "ResourceChanged" && x.Actor == "A").Select(x => x.Detail).SequenceEqual(new[] { "개별 중첩 +1 (현재 1)", "개별 중첩 +1 (현재 2)", "개별 중첩 -1 (현재 1)", "개별 중첩 -1 (현재 0)" }),
    "개별 중첩은 먼저 얻은 중첩부터 2턴이 지나면 하나씩 빠진다");

// 턴당자원증가(힐러 라이프 링크): 보유자의 턴 시작마다 대상자원ID를 값만큼 채운다. 부여한 행동에는 채우지 않고, 마지막 지속턴까지 채운다.
var turnGainRules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "10"));
var turnGainSnapshot = new BattleDataSnapshot
{
    Rules = turnGainRules, Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "연결", ["bind"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["bind"] = new("bind", "연결", "일반", null, true, 99, 0, 1, 1, [Fx("bind_1", 1, "상태효과", "자신", duration: 3, status: "bound")]) },
    Resources = new Dictionary<string, BattleResource> { ["orbs"] = new("orbs", "결정", "자원", 0, 0, 0, "가산") },
    Statuses = new Dictionary<string, BattleStatus> { ["bound"] = new("bound", "연결 중", "턴당자원증가", 2, "") { TargetResourceId = "orbs" } }, LoadedAt = DateTimeOffset.UtcNow
};
Check(Duel(turnGainSnapshot).Events.Where(x => x.Type == "ResourceChanged" && x.Actor == "A").Select(x => x.Detail).SequenceEqual(new[] { "결정 +2 (현재 2)", "결정 +2 (현재 4)", "결정 +2 (현재 6)" }),
    "턴당자원증가 2(지속 3턴)는 부여 뒤 내 턴 시작마다 세 번 결정을 2개씩 채운다");

// 상태해제(서먼 스프라이트의 연결 해제): 대상이 가진 상태를 즉시 지우고, 다시 만료되지 않는다.
var releaseSnapshot = new BattleDataSnapshot
{
    Rules = RulesWith(("base_max_hp", "100000"), ("max_surprise_events_per_actor", "0"), ("max_major_actions", "12")),
    Classes = new Dictionary<string, BattleClass> { ["a"] = new("a", "해제", ["bond_on", "bond_off"]), ["idle"] = idleClass },
    Skills = new Dictionary<string, BattleSkill> { ["bond_on"] = new("bond_on", "유대", "일반", null, true, 99, 0, 1, 1, [Fx("bond_on_1", 1, "상태효과", "상대", duration: 5, status: "bond")]), ["bond_off"] = new("bond_off", "해제", "일반", null, true, 99, 0, 1, 1, [Fx("bond_off_1", 1, "상태해제", "상대", status: "bond")]) },
    Statuses = new Dictionary<string, BattleStatus> { ["bond"] = new("bond", "유대", "없음", 0, "") }, LoadedAt = DateTimeOffset.UtcNow
};
var releaseEvents = Duel(releaseSnapshot).Events.ToList();
Check(releaseEvents.Count(x => x.Type == "StatusExpired" && x.Actor == "B" && x.Detail == "유대") == 1
    && releaseEvents.FindIndex(x => x.Type == "StatusExpired" && x.Detail == "유대") > releaseEvents.FindIndex(x => x.Type == "SkillUsed" && x.Detail == "해제"),
    "상태해제는 5턴 남은 상태를 해제 스킬 사용 시 지우고, 이후 다시 만료 로그를 남기지 않는다");

Console.WriteLine("모든 오프라인 데이터·퀴즈 테스트 통과");

sealed class FixedBattleRandom(IEnumerable<double> values) : IBattleRandom
{
    private readonly Queue<double> values = new(values);
    public double NextDouble() => values.Count == 0 ? 0.5 : values.Dequeue();
}
