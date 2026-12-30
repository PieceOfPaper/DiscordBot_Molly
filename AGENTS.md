# Codex 작업 지침

## 프로젝트와 방향
- .NET 10 콘솔 애플리케이션과 Discord.Net InteractionService 기반 Discord 봇이다.
- 기존 이벤트·랭킹·상점 조회 기능을 유지한다.
- 콘텐츠의 제품 방향과 채택 기준은 `docs/content-planning-guidelines.md`를 따른다.
- 콘텐츠는 게임에 접속하지 않은 동안 대신 관찰·기록·알림을 제공하는 편의 기능과, Discord에서 부담 없이 짧게 즐기는 놀이 기능을 중심으로 한다.
- Google Sheets의 배틀* 등 원본 데이터를 읽고 검증한다. 요청된 범위만 작업한다.
- 인게임에서 직접 수집하던 시트 데이터는 게임 데이터 저장소(언팩 데이터)로 하나씩 교체하고 있다. 룬(`Runes/`), 퀴즈용 클래스(`Classes/`), 퀴즈용 NPC·지역(`World/`), 마도저항 기준값(`MagicResistance/`), 제작 레시피(`Crafting/`), 병 속에 든 쪽지(`Messages/`), 배틀생활스킬 이름 확인용 생활스킬(`Battle/UnpackLifeSkillDataset`), 배틀의 클래스 목록·스킬 이름·클래스별 스킬 슬롯(`Battle/UnpackBattleGameDataset`, 옛 `클래스`·`스킬`·`패시브스킬` 탭), 상점 검색(`Shop/`, 옛 배포 에셋 상점 CSV)은 교체를 마쳤다. 배틀 스킬·패시브 ID는 게임 데이터 `Skill.Id`를 쓰고, 몰리 클래스 ID는 `Commons/ClassIcons`의 CombatJob 매핑을 쓴다. `가공` 시트는 쓰는 기능이 없어 교체하지 않고 Google Sheets에서 삭제했다. 배틀 동작 데이터(`배틀*` 시트: 쿨다운·효과·파생·AI·자원·상태, 파생 관계·배틀 전용 스킬, 이름 교체)는 몰리가 만든 데이터이므로 Google Sheets에 둔다. `증표규칙` 시트는 몰리 운영 데이터이므로 Google Sheets에 둔다.
- 모비라이프 OpenAPI(https://open.mabimobi.life/docs)를 쓰는 작업은 `docs/mobilife-openapi.md`의 이용약관·출처 표기·요청 한도·중단 대비 규칙을 따른다. 기능은 `MobiLife/`의 공용 클라이언트를 도메인 인터페이스 뒤에서만 사용한다.
- 배틀(자동전투) 기능의 설계는 `docs/battle/README.md`를 따른다. 새 클래스를 배틀 관련 시트에 반영할 때는 `docs/battle/new-class-workflow.md`의 절차를 따른다.


## 콘텐츠 기획과 아이디에이션
- 새 기능을 기획·제안하거나 기존 기능의 범위를 확장하기 전에 `docs/content-planning-guidelines.md`를 읽는다.
- 기획 결과에는 기능 분류(편의/놀이/결합), 해결하려는 문제, 인게임 대신 Discord에서 제공할 이점, 핵심 사용자 흐름, 재사용할 저장소·시트 데이터, 새로 필요한 데이터, API 호출량과 캐시 정책, 최소 구현 범위, 제외 범위, 성공 기준을 포함한다.
- 아이디어는 가이드의 채택 기준표로 평가한다. 점수는 보조 판단이며 사용자의 명시적인 요청보다 우선하지 않는다.
- 편의 기능은 알림·자동 관찰·기록·비교·개인화 중 적어도 하나의 명확한 Discord 이점이 있어야 한다.
- 놀이 기능은 한 명령 또는 몇 번의 버튼으로 시작하고, 중단 부담과 별도 성장 숙제를 만들지 않으며, 결과가 대화 소재가 되도록 한다.
- 외부 API 기능은 구현 전에 갱신당·일일 예상 호출량, 길드·사용자 증가 영향, 캐시, 실패·중단 시 동작을 계산한다.
- 기획과 현재 구현 또는 Google Sheets 데이터가 충돌하면 임의로 한쪽에 맞추지 말고 차이와 선택지를 보고한다.
- 개발 중 제품 방향, 콘텐츠 채택 기준, API 운영 원칙 또는 AI 역할 분담이 확정적으로 바뀌면 해당 구현·기획 문서와 함께 `docs/content-planning-guidelines.md`도 같은 작업에서 갱신한다. 실험 중인 임시 판단은 확정되기 전까지 반영하지 않는다.

## 환경과 검증
- SDK 선택은 global.json을 따른다. 프리릴리스 SDK는 사용하지 않는다.
- 준비: `bash scripts/setup.sh`
- 변경 후 필수 검증: `bash scripts/verify.sh`
- 검증은 restore, Release build, publish와 필수 에셋 포함 여부를 검사한다.
- tests/Molly.DataTests는 외부 테스트 패키지가 없는 콘솔 회귀 테스트이며 verify.sh에서 실행한다. 기능 변경 시 정답 판정·동시 제출·저장 등 실제 동작을 확인하는 테스트를 적절히 추가한다.
- 프로젝트 루트가 csproj의 기본 컴파일 범위다. 하위에 테스트 프로젝트를 추가하면 앱 csproj에서 해당 소스를 제외한다.
- CI에서는 실제 봇 실행, Discord 로그인, 사이트 수집을 하지 않는다.
- 실제 봇 실행은 시작 과정에서 웹 수집 및 알림 전송을 수행한다. 오프라인 검증 용도로 dotnet run을 사용하지 않는다.
- 네트워크/SDK 문제로 검증할 수 없으면 실패 원인과 수행하지 못한 검증을 명확히 보고한다.

## 코드 구조
- Program.cs: 설정, Discord 연결, Interaction 등록, 초기 데이터 로딩.
- Commands/: 슬래시 명령 처리.
- MobiEventParser·MobiEventService: 이벤트 목록 HTML 파싱과 HTTP 수집·캐시. MobiEventBrowserSource는 HTTP 차단 시에만 쓰는 Playwright 대체 경로.
- MobiRankBrowser: Playwright 기반 랭킹 수집. MobiEventExpireAlert: 이벤트 마감 알림.
- Shop/: 게임 데이터 저장소의 NPCShop·NPCShopTab·NPCShopProduct·NPCShopProductPreset·CurrencyInfo 등으로 NPC 상점 상품(판매처·비용·물물교환·구매 제한·판매 기간·이벤트 상점 기간)을 만드는 데이터셋(UnpackShopDataset). 검색·판매처 지역(NPC·지역 데이터)·판매 기간 판정(ShopSearch)과 아이템별 Embed(ShopMessages)는 `/상점검색`(Commands/ShopCommand)이 쓴다.
- Commons/LocalStorage.cs: 서버별 JSON 저장. MOLLY_DATA_DIR로 저장 위치 지정.
- assets/: 배포에 포함해야 하는 이미지.
- Unpack/: 게임 데이터 private 저장소(PieceOfPaper/MabinogiMobileUnpack) 읽기 클라이언트와 기능 데이터 공용 보관소(`UnpackDataCatalog<T>`·`IUnpackDataset<T>`), 여러 보관소가 커밋 확인 1회를 함께 쓰는 주기 확인(`UnpackDataCatalogs`). 새 데이터는 Program.cs의 보관소 목록에 추가한다. clone하지 않고 `version.json`을 마지막으로 바꾼 커밋 SHA로 변경을 확인하고, 그 커밋 기준으로 `version.json`·필요한 시트·파일(시트 밖 파일은 `UnpackFileFetcher`, 폴더 목록·blob SHA는 `GetTreeAsync`)만 REST API로 받는다. 다른 데이터에 기대는 보관소는 목록에서 뒤에 둔다. 시트 관계는 저장소의 `Docs/SheetRelations.md`, 토큰·갱신 절차는 `docs/unpack-repo.md`.
- Runes/: 게임 데이터 저장소의 Rune·Socketable·CombatJob·RuneOption·RuneTranscend 시트로 룬 목록을 만드는 데이터셋(UnpackRuneDataset), 효과 문장 수치 템플릿 해석과 초월 단계 수치의 `기본/1초월/2초월` 슬래시 표기와 수치·계산식을 뺀 검색용 효과 문장(RuneEffectText), `/룬` AND·OR·괄호 검색식 해석(RuneQuery), 시즌·부위·검색식 검색과 이름 일치 우선 정렬(RuneSearch).
- Classes/: 게임 데이터 저장소의 CombatJob으로 공개된 전직 클래스 목록을 만드는 데이터셋(UnpackClassDataset). `/자음퀴즈`·`/이미지퀴즈` 클래스 종목이 쓴다(배틀은 쓰지 않음). 이미지퀴즈 아이콘은 `Commons/ClassIcons`의 CombatJob.Id 매핑으로 배포 에셋을 찾는다.
- World/: 게임 데이터 저장소의 빠른 이동·채널·GameSpace·NPC 시트와 월드 NPC 배치 파일로 열린 지역(마을·사냥터)과 배치된 NPC 목록을 만드는 데이터셋(UnpackWorldDataset), NPC 프로필 이미지를 blob SHA로 비교해 바뀐 것만 받는 캐시(NpcPortraitCache). `/자음퀴즈` NPC·지역 종목과 `/이미지퀴즈` NPC 종목이 쓴다. 기획은 `docs/image-quiz.md`.
- Messages/: 게임 데이터 저장소 문자열 테이블(`Patch/StringTables/compiled.strings.json`)의 `EasterEgg` 그룹 `GlassBottleLetter_번호` 문구로 `/병속에든쪽지` 목록을 만드는 데이터셋(UnpackMessageBottleDataset).
- MobiLife/: 모비라이프 OpenAPI 클라이언트·출처 표기. Market/: 거래소 시세 도메인 인터페이스.
- Crafting/: 게임 데이터 저장소의 CraftingRecipe 등으로 만드는 공용 제작 레시피 데이터셋(UnpackCraftingDataset, 여러 기능에서 재사용). 분류·장비 부위·방어구 재질(중갑·경갑·천옷)·대성공 확률과 평균 추가 개수를 담는다. HokhanMarket/: /혹한시세알림 판정·저장·정각 수집, 대성공을 감안한 개당 제작비(HokhanCraftCost)를 조회·유불리 알림이 함께 쓴다.
- HokhanCost/: /혹한비용계산의 계산 가정·부위 매핑(HokhanCostRules)과 게임 데이터 장비 범위로 만든 성장 규칙(HokhanGrowth), 혹한 시세 캐시 평균 단가(HokhanCostPricing), 그룹 배낭 DP(HokhanCostPlanner). 부위 그룹은 제작 레시피의 장비 부위로 정한다. 모비라이프 API를 호출하지 않고 혹한 정각 수집 캐시만 읽는다. 기획은 `docs/hokhan-cost.md`.
- KeywordMarket/: 검색어로 찾은 거래소 아이템 전체를 추적하는 /상자시세알림·/패키지시세알림(시세 변동·신규·사라짐) 판정·저장·정각 수집. 정각 일정은 Market/MarketSchedule 공용.
- Currency/: 서버별 놀이 재화 `마물 퇴치 증표`의 잔액·원장 저장소(MollyTokenStore), `증표규칙` 시트(TokenRuleCatalog), 표기·이모지(MollyToken). 증표를 주고받는 기능은 이 저장소만 쓴다.
- Attendance/: 서버별 출석부(/출석부등록·/출석부해제) 저장·출석일 계산(오전 6시 KST 고정)·메시지 갱신·매일 초기화. 출석 기록과 증표 지급은 한 트랜잭션.
- MagicResistance/: 게임 데이터 저장소의 AbyssDungeon·Raid·BreakthroughDungeon(나이트메어 드릴)과 각 일정 시트, Equipment·EquipmentArcaneResistance 등으로 콘텐츠별 필요 마도저항·마도 압력·열리는 일정과 혹한 장비 부위별 마도저항 범위를 만드는 데이터셋(UnpackMagicResistanceDataset, `/마도저항확인`·`/혹한비용계산` 공유), 조회 시각에 열린 파밍(어비스 지옥 밖 최고·레이드별 최고 난이도)·도전(어비스 지옥·드릴 21층 이상) 목록(MagicPressureLineup), 피해 증감 추정식(MagicResistanceCalculator). 기준·출처는 `docs/magic-resistance.md`.
- RuneEnhance/: 게임 데이터 저장소의 Rune·RuneEnhanceCost·Consumable로 시즌 2 ★10 전설·신화 부위별 각인 강화 비용표를 만드는 데이터셋(UnpackRuneEnhanceDataset), 강화 포인트 규칙·입력 검증(RuneEnhanceRules), 정수 포인트 상태 기댓값 계산 엔진(RuneEnhanceCalculator). `/룬강화비용`이 쓰며 표시는 Commands/RuneEnhanceCostCommand. 규칙 근거·실측은 `docs/rune-enhance-cost.md`.
- Prediction/: `/배틀` 승부 예측(BattlePredictionStore) 베팅·마감·정산·재시작 무효 처리와 공동 배당 계산. 증표는 정산할 때만 차감·배당한다.
- Status/: `/몰리상태`의 수집 작업별 상태·서버별 전송 상태 저장(MollyStatusStore), 실행 시작 시각·진행 중 작업과 기록 창구(MollyStatusTracker), 수집 상태 판정(CollectionStatusJudge)·응답 문구(MollyStatusReport)·상태 수집(MollyStatusService). 각 작업은 성공·실패 지점에서 트래커에 기록하고, 조회는 외부 API를 호출하지 않는다. 기획은 `docs/molly-status.md`.
- OfficialNews/: 공식 소식(공지·업데이트·이벤트·에린 노트) 목록 파싱(OfficialNewsParser)·10분 주기 HTTP 수집과 새 글 판정(OfficialNewsCollector)·구독/글/발송 작업/수집 상태/공지 글 비교 기준 저장(OfficialNewsStore)·단일 발송 worker(OfficialNewsDeliveryWorker). `/점검알림`은 게시판이 아닌 공지 안의 알림 종류(`NewsBoards.Maintenance`, 수집 대상 아님)로, 같은 공지 목록에서 점검 글 분류·제목/말머리 변화 판정(MaintenanceRules)과 Embed(MaintenanceMessages)를 쓴다. 목록은 이벤트 수집과 같은 HTTP 경로로 읽고 브라우저를 쓰지 않는다(브라우저가 필요한 것은 Cloudflare 검사가 있는 랭킹뿐). 기획은 `docs/official-news.md`.

## 구현 원칙
- 사용자에게 보여주는 명령과 안내는 한국어로 작성한다.
- Git 커밋 메시지의 제목과 본문은 한국어로 작성한다.
- 슬래시 명령을 추가·변경·삭제할 때는 README.md의 `슬래시 커맨드` 표도 함께 갱신한다. 명령어, 설명, 옵션의 필수 여부·기본값·제한을 실제 코드와 일치시킨다. `/도움말` 분류(`Commands/HelpCatalog.cs`)에도 반영한다.
- `/도움말`은 전체 명령 목록(`HelpCatalog.Categories`)과 컨텐츠별 상세 도움말(`HelpCatalog.Topics`)로 나뉜다. 규칙·진행 순서가 있는 놀이나 옵션·알림 조건 설명이 필요한 기능을 추가하면 상세 도움말 주제를 새로 만들거나 기존 주제에 넣는다. 한 줄 요약으로 충분한 단순 명령은 목록에만 넣는다.
  - 주제는 명령 하나가 아니라 컨텐츠 단위로 묶는다(예: 배틀 = `/캐릭터등록`·`/배틀`·`/배틀종료`). `Commands`에 관련 명령을 모두 적는다.
  - 새 주제는 `HelpTopic`을 추가하고 `Commands/HelpCommand.cs`의 `주제` Choice에 같은 이름·순서로 추가한다. README `/도움말` 행의 주제 목록도 갱신한다.
  - 게임 규칙·시간·기본값·알림 조건 등 동작을 바꾸면 해당 주제의 본문도 실제 코드와 맞게 고친다. 본문은 사용자 대상 한국어로 쓰고 필드 1024자·임베드 전체 길이 제한을 지킨다(회귀 테스트가 검사).
- 게임 데이터 저장소(언팩 데이터)를 쓰는 명령은 데이터가 하나도 없으면(캐시 없음 + 저장소 접근 실패) `UnpackDataMessages.NoData`로 사용할 수 없다고 응답한다. 새 기능도 `UnpackDataCatalog<T>`를 재사용한다. Google Sheets의 수집 데이터를 언팩 데이터로 바꿀 때는 기존 기능이 동작하는 범위면 되며 시트와 100% 같을 필요는 없다.
- Discord Interaction은 응답을 지연할 작업이면 먼저 DeferAsync하고, 중복 응답을 피한다.
- 게임 상태는 서버·채널별로 분리하고 동시 제출과 시간 초과를 고려한다.
- 테이블 갱신은 새 데이터를 검증한 뒤 교체하고 실패 시 마지막 정상 데이터를 유지한다.
- 게임 진행 로직과 데이터 공급 경로(CSV/Sheets)를 분리한다.
- 외부 사이트 수집 실패가 독립적인 놀이 기능의 시작을 막지 않도록 한다.
- 패키지 버전은 명시적으로 고정하고 갱신 이유를 설명한다.

## 비밀 정보
- Discord 토큰은 user-secrets 또는 Discord__Token 환경변수로 설정한다.
- .env는 자동 로딩되지 않는다. 실제 비밀 값을 파일·로그·커밋에 넣지 않는다.
- Google 인증 파일도 저장소 밖에서 관리한다.
- 게임 데이터 저장소 토큰은 `Unpack:Token`(user-secrets) 또는 `Unpack__Token` 환경변수(서버)로 설정한다. 저장소 하나·Contents 읽기 전용 fine-grained 토큰만 쓴다.
- 모비라이프 API 키는 `MobiLife:ApiKey`(user-secrets, 개발용 키) 또는 `MobiLife__ApiKey` 환경변수(서버, 서비스용 키)로 설정한다.
- 실서버 검증은 테스트 서버 ID Discord__GuildId를 지정하고 사용자의 요청 범위 안에서 수행한다.
- **테섭·배포·올려줘 요청의 확인 원칙:** `테섭`, `테스트 서버`, `올려줘`, `배포`라는 말만으로 원격 서버·GitHub Actions·Lightsail·공유 테스트 길드 배포를 추정하지 않는다. 문서에 대상과 실행 방식이 명확히 적혀 있지 않거나 사용자가 지정하지 않았으면, 먼저 **(1) 로컬 봇 실행인지 원격 환경인지, (2) 대상 Discord 길드/채널, (3) 실행·재시작·배포가 허용되는지**를 질문한다. `Discord__GuildId`는 명령 등록 대상 길드를 제한하는 설정일 뿐, 원격 배포 권한이나 테스트 환경의 위치를 뜻하지 않는다.
- **Git 변경 원칙:** 사용자가 현재 요청에서 명시적으로 `커밋`, `푸시`, `PR 생성`, `원격 배포`를 지시하지 않는 한 커밋·푸시·태그·GitHub Actions 실행을 하지 않는다. 로컬 테스트 봇 실행 또는 빌드·publish는 이 권한을 포함하지 않는다. 원격 배포가 `main` 푸시를 통해서만 가능한 구조여도, 그 사실을 설명하고 명시 승인을 받은 뒤에만 진행한다.

## GitHub Issue 작업 규칙
- 버그, 건의·개선사항, GPT의 코드·데이터 검토 결과는 GitHub Issue를 단일 작업함으로 사용한다.
- 사람이 직접 제보할 때는 `.github/ISSUE_TEMPLATE/`의 버그 또는 건의 양식을 사용한다. 작성 기준과 공개 금지 정보는 `.github/ISSUE_TEMPLATE/README.md`를 따른다.
- GPT 검토는 제목을 `[AI 검토] 주제` 형식으로 작성하고, 본문에 상태, 기준 커밋, 시트 확인 시각, 결론, 필수 수정, 선택 개선, 유지할 부분, 완료 조건을 기록한다.
- 새 Issue를 만들기 전에 열린 Issue에서 같은 내용이 있는지 확인한다. 중복이면 새로 만들지 않고 기존 Issue에 정보를 보강한다.
- Issue가 열려 있다는 사실만으로 구현이 승인된 것은 아니다. 조사와 의견 정리는 가능하지만, 코드·시트 수정은 사용자가 현재 요청에서 Issue 번호와 반영 범위를 명시하거나 명확히 구현을 승인했을 때만 진행한다.
- `판단 필요` 또는 추가 질문이 남은 Issue를 임의로 구현하지 않는다. 서로 충돌하는 제안이나 선택지가 있으면 구현 전에 사용자에게 알린다.
- Issue 작업 전 현재 본문과 댓글, 기준 커밋 이후의 코드 변경을 확인한다. Google Sheets 데이터가 관련되면 구현 직전에 최신 시트를 다시 읽는다.
- 구현 중에는 Issue 체크리스트를 실제 진행 상태와 일치시킨다. 구현 후 원인, 변경 파일·시트, 실행한 검증, 미반영 항목을 Issue 댓글에 기록한다.
- 구현 에이전트(Codex, Claude Code)는 Issue를 닫지 않는다. 승인 범위의 구현·검증·커밋이 끝나면 커밋 해시와 재검토 요청 범위를 댓글로 남기고 `GPT 재검토 대기` 상태로 둔다. Issue는 GPT가 재검토한 뒤 닫는다.
- 일부 항목이 보류되었으면 본문이나 댓글에 남기고 필요하면 후속 Issue로 분리한다.
- 버그 수정에는 가능한 범위에서 재현 테스트 또는 회귀 테스트를 추가한다. 재현하지 못한 제보는 추측으로 수정하지 않고 필요한 정보를 요청한다.
- 공개 Issue에 Discord 토큰, Google 인증 정보, 서버 IP·SSH 정보, 개인정보, 비공개 채널 내용, 구체적인 취약점 악용 방법을 기록하지 않는다.
- Issue 반영으로 확정 설계가 달라졌다면 관련 기획서와 데이터 설명도 함께 갱신한다.
