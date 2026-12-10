// Unity 없이 Runtime/ 의 코드를 검증한다. Windows 기본 C# 컴파일러(C# 5)로 컴파일한다 — verify.bat 참고.
//
//   verify.exe <unity-npc-generator 폴더> <npc-prompt-test/data 폴더> <기준 프롬프트 json>
//
// 0) 데이터: Runtime/Resources/Npc/ 사본이 npc-prompt-test/data 원본과 같은지, 실화 이야기가 3개씩 짝이 맞는지
// 1) 규칙 기반 생성기: 프롬프트 시험의 장면을 그대로 돌려 기대 행동을 고르는지, 규칙·이야기 돌리기·실패 결과가 맞는지
// 2) 공통 금칙어: 걸러야 할 말은 걸리고 정상 대사는 통과하는지, 기본 대사·예시 대사가 모두 통과하는지
// 3) 프롬프트 조립기: run.py 가 만든 프롬프트(시험에 쓴 그것)와 글자 단위로 같은지
// 4) 출력 검사·SLM 생성기: 모델 출력을 JSON·후보 포함·대사 길이·줄바꿈·금칙어로 거르고, 걸리면 Failed 로 돌려주는지
// 5) 요청 관리자: SLM 이 안 되면 기본 대사로 대신하고, 화면 종료·NPC 전환·새 요청으로 밀린 결과는 버리는지
// 6) LM Studio 백엔드: 가짜 서버로 요청 본문·응답 읽기·오류·취소·한 번에 하나씩을 확인
// 7) LLMUnity 백엔드: 가짜 LLMUnity 와 가짜 Unity 메인 스레드로 메서드 4개(올리기·내리기·생성·준비 여부)를 확인
// 8) 실기기 시험 장면 변환(NpcTestScenes): Verify 의 장면 변환과 같은 요청·프롬프트를 만드는지
// 9) 컨텍스트 구성기: 선택지별 후보, 가장 중요한 사실 고르기(우선순위), 사실·기억 고르기, 실화 돌리기, 손님 장면
// 10) 실화 되돌리기: 반응을 띄우지 못한 요청의 실화를 '안 들려줌'으로 되돌리는지 (화면 종료·새 요청으로 밀림)
//
//   verify.exe ... --live [주소] [모델]  → 위 검사 뒤에 실제 LM Studio 로 45장면을 요청 관리자에 통과시켜 본다
//   verify.exe ... --live-store [주소] [모델] [반복]  → 실제 LM Studio 로 미리 만든 대사 파일·쓴 만큼 다시 만들기를 두 판(처음 설치·다시 켬) 돌려 본다
//   verify.exe ... --device [옵션]  → 검사 없이 실기기 시험(NpcDeviceTestRunner)과 같은 흐름을 LM Studio 로 돌리고 CSV 를 쓴다 (DeviceRun.cs)
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Jamkkaebi.Npc;

public static class Program
{
    private const int StoryCount = 3;
    // 페르소나가 있는 도깨비 아홉 (유물 1~9 모두). 9종이 다 페르소나를 가진 뒤로는 '페르소나 없는 도깨비' 검사에 서버에 없는 번호를 쓴다
    private static readonly int[] PersonaRelics = { 8, 2, 5, 6, 9, 1, 3, 4, 7 };
    // 닮은 이름 시나리오 (E 장면, 2026-12-09): 도깨비마다 처음 지어 준 닮은 이름과 그다음 바꿔 준 닮은 이름 — (도깨비, 이름, 닮은 것).
    // 가능하면 하나는 제 것(ownThings)을 그대로, 하나는 생김새·성격(looks)의 낱말을 쓴다. --live-name 이 실제 모델로 돌리고, 검사(CheckNamingPersonaLooks)가 모두 닮음인지 본다
    private static readonly Tuple<int, string, string>[] EchoNameScenes =
    {
        Tuple.Create(8, "횃불이", "이마 불꽃"), Tuple.Create(8, "사또", "순찰대장 모습"),
        Tuple.Create(2, "연꽃이", "연꽃"), Tuple.Create(2, "복숭아", "분홍빛 몸"),
        Tuple.Create(5, "하늘이", "구름 무늬"), Tuple.Create(5, "두루미", "학 무늬"),
        Tuple.Create(6, "진주", "자개"), Tuple.Create(6, "밤하늘", "까만 옻칠"),
        Tuple.Create(9, "나비", "고양이 모습"), Tuple.Create(9, "젤리", "분홍 발바닥"),
        Tuple.Create(1, "쿠키", "구운 쿠키"), Tuple.Create(1, "돋보기", "동그란 안경"),
        Tuple.Create(3, "올챙이", "개구리 모자"), Tuple.Create(3, "인절미", "하얀 배"),
        Tuple.Create(4, "석류알", "석류"), Tuple.Create(4, "손오공", "원숭이 모습"),
        Tuple.Create(7, "리본", "리본"), Tuple.Create(7, "공주님", "아가씨 몸가짐")
    };
    // 닮은 것의 낱말 가운데 어느 도깨비에게나 붙는 말. E 장면 판정(NamesEchoTrait)은 이 말만 말한 대사를 그 도깨비의 특징을 말한 것으로 세지 않는다 (CodeRabbit 리뷰)
    private static readonly string[] EchoGenericParts = { "모습", "무늬", "몸가짐" };

    /// <summary>
    /// E 장면 판정: 띄운 대사가 닮은 것에서 그 도깨비만의 특징을 말했는지 — 닮은 것 전체("고양이 모습")나, 두루 쓰는 말(EchoGenericParts)이 아닌 두 글자 이상 낱말('고양이').
    /// 생성기의 받아들이는 기준(NpcNaming.SaysEchoThing)은 '모습'만 말한 "나비, 내 모습이랑 꼭 닮았어!"도 받는다 — 그 기준은 그대로 두고 시험의 판정만 따로 본다 (CodeRabbit 리뷰).
    /// 받은 이름 속 글자는 세지 않는다 (SaysEchoThing 과 같이 이름을 가리고 본다).
    /// 그 특징 뒤 <b>같은 문장</b>에 이름과 잇는 말(NpcLineSlots.ThingLinkWords — 닮았다·어울린다·보고·생각나…)이 있어야 한다 — 대사 어디엔가 있기만 하면 세어,
    /// "나비, 내 모습이랑 닮았고 고양이도 참 좋아!"는 '모습'으로 생성기 기준을, 이름과 잇지 않은 '고양이'로 이 판정을 통과했다 (CodeRabbit 리뷰).
    /// 생성기(MissingThingIn)처럼 여덟 글자 안으로 좁히지는 않는다 — "나비, 고양이 같은 내 얼굴을 보고 지었구나?"처럼 특징을 꾸미는 말이 길어도 이은 것이다.
    /// </summary>
    private static bool NamesEchoTrait(string line, ReactionRequest request, string thing)
    {
        if (string.IsNullOrEmpty(line) || string.IsNullOrEmpty(thing))
        {
            return false;
        }
        string core = NpcLineFilter.Normalize(NpcNaming.Masked(line, NpcNaming.SpokenName(request), thing));
        var traits = new List<string> { NpcLineFilter.Normalize(thing) };
        traits.AddRange(thing.Split(' ').Where(part => part.Length >= 2 && !EchoGenericParts.Contains(part)));
        return traits.Any(trait => System.Text.RegularExpressions.Regex.IsMatch(core,
                System.Text.RegularExpressions.Regex.Escape(trait) + "[^.!?…~]*?" + NpcLineSlots.ThingLinkWords));
    }

    private const int NoPersonaRelic = 10;   // 서버 시드 실화 나누기 검사는 이야기 돌리기 기록이 겹치지 않게 NoPersonaRelic + 1 을 쓴다
    private static int failures;
    // 2026-12-08 전의 기본 '쓴 뒤 채울 수' (탭 인사·손님 2, 나머지 1). 다시 만들기의 원리를 보는 예전 시험은 이 값으로 돈다 — 지금 기본은 상황마다 보관함 한도(Cache.MaxPerKey)
    private static readonly Func<ReactionRequest, int> LegacyRefillTarget = r => r.Input == NpcInputs.Tap || r.Input == NpcInputs.Visit ? 2 : 1;

    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

    public static int Main(string[] args)
    {
        // 파이프로 넘길 때만 UTF-8 로 쓴다. 콘솔에 바로 찍을 때 출력 인코딩을 바꾸면 .NET Framework 에서 예외가 난다
        if (Console.IsOutputRedirected)
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
        }
        if (args.Length < 3)
        {
            Console.WriteLine("사용법: verify.exe <unity-npc-generator 폴더> <npc-prompt-test/data 폴더> <기준 프롬프트 json>");
            return 2;
        }
        string packageDir = args[0];
        string testDataDir = args[1];
        string expectedPath = args[2];

        var lines = Read<DefaultLineCatalog>(Path.Combine(packageDir, "Runtime", "Resources", "Npc", "default_lines.json"));
        var personas = Read<PersonaCatalog>(Path.Combine(packageDir, "Runtime", "Resources", "Npc", "personas.json"));
        var actions = Read<ActionCatalog>(Path.Combine(packageDir, "Runtime", "Resources", "Npc", "actions.json"));
        var forbidden = Read<ForbiddenCatalog>(Path.Combine(packageDir, "Runtime", "Resources", "Npc", "forbidden.json"));
        var sceneFile = (Dictionary<string, object>)Json.DeserializeObject(ReadText(Path.Combine(testDataDir, "scenes.json")));
        var scenes = ((IEnumerable)sceneFile["scenes"]).Cast<Dictionary<string, object>>().ToList();
        var labels = ((Dictionary<string, object>)sceneFile["labels"]).ToDictionary(p => p.Key, p => (string)p.Value);

        // 실기기 시험을 PC 에서 (DeviceRun.cs): 검사는 건너뛰고 바로 돌린다
        if (args.Length > 3 && args[3] == "--device")
        {
            return DeviceRun.Run(args.Skip(4).ToArray(), ReadText(Path.Combine(testDataDir, "scenes.json")), personas, actions, lines, forbidden);
        }
        // 실제 모델 시험의 선택이 서로 어긋나면 검사를 돌리기 전에 사용법과 함께 멈춘다 (CodeRabbit 리뷰)
        string optionError = args.Length > 3 && args[3] == "--live-name" ? LiveNameOptionError(args.Skip(4).ToList()) : null;
        if (optionError != null)
        {
            Console.WriteLine(optionError);
            Console.WriteLine("사용법: verify.exe <unity-npc-generator 폴더> <npc-prompt-test/data 폴더> <기준 프롬프트 json> --live-name [주소] [모델] [--format] [--no-prefetch] [--react-only | --echo-only]");
            return 2;
        }

        // 묶음마다 Section 으로 돌린다 — 한 묶음이 예외로 멈춰도 실패로 세고 나머지 묶음의 결과를 본다
        Section("CheckData", () => CheckData(packageDir, testDataDir, lines, personas));
        Section("CheckGenerator", () => CheckGenerator(lines, scenes));
        Section("CheckStories", () => CheckStories(lines));
        Section("CheckFilter", () => CheckFilter(forbidden, lines, personas));
        Section("CheckPrompts", () => CheckPrompts(personas, actions, scenes, labels, expectedPath));
        Section("CheckOutput", () => CheckOutput(forbidden, personas, actions, lines, scenes));
        Section("CheckManager", () => CheckManager(forbidden, personas, actions, lines));
        Section("CheckEnforcement", () => CheckEnforcement(forbidden, personas, actions, lines));
        Section("CheckDeviceFindings", () => CheckDeviceFindings(forbidden, personas, actions, lines, scenes, ReadText(Path.Combine(packageDir, "Runtime", "Resources", "Npc", "personas.json"))));
        Section("CheckServerContext", () => CheckServerContext(forbidden, personas, actions, lines));
        Section("CheckQuality", () => CheckQuality(forbidden, personas, actions, lines));
        Section("CheckRound3", () => CheckRound3(forbidden, personas, actions, lines));
        Section("CheckLatency", () => CheckLatency(forbidden, personas, actions, lines, scenes, labels));
        Section("CheckRound5", () => CheckRound5(forbidden, personas, actions, lines));
        Section("CheckRound6", () => CheckRound6(forbidden, personas, actions, lines));
        Section("CheckPrefetch", () => CheckPrefetch(forbidden, personas, actions, lines));
        Section("CheckPrefetchPacing", () => CheckPrefetchPacing(lines));
        Section("CheckPrefetchSpeed1210", () => CheckPrefetchSpeed1210(forbidden, personas, actions, lines));
        Section("CheckFinalRule", CheckFinalRule);
        Section("CheckDisplayAndMemory1210", () => CheckDisplayAndMemory1210(personas, lines));
        Section("CheckCodeRabbit1210", () => CheckCodeRabbit1210(forbidden, personas, lines));
        Section("CheckCopilot1210", () => CheckCopilot1210(forbidden, personas, actions, lines));
        Section("CheckSpeechFix", () => CheckSpeechFix(expectedPath));
        Section("CheckLmStudio", () => CheckLmStudio(forbidden, personas, actions, lines));
        Section("CheckLlmUnity", () => CheckLlmUnity(forbidden, personas, actions, lines));
        Section("CheckTestScenes", () => CheckTestScenes(ReadText(Path.Combine(testDataDir, "scenes.json")), scenes, personas, actions, labels));
        Section("CheckContextBuilder", () => CheckContextBuilder(personas, actions, lines, forbidden));
        Section("CheckStoryReturn", () => CheckStoryReturn(personas, actions, lines, forbidden));
        Section("CheckReviewCases", () => CheckReviewCases(forbidden, personas, actions, lines));
        Section("CheckVer8Greetings", () => CheckVer8Greetings(forbidden, personas));
        Section("CheckVer8Rules", () => CheckVer8Rules(forbidden, personas, actions, lines));
        Section("CheckVer9Rules", () => CheckVer9Rules(forbidden, personas, actions, lines));
        Section("CheckNaming", () => CheckNaming(forbidden, personas, actions, lines));
        Section("CheckNamingCache", () => CheckNamingCache(forbidden, personas, actions, lines));
        Section("CheckNamingRound5", () => CheckNamingRound5(forbidden, personas, actions, lines));
        Section("CheckNamingReview", () => CheckNamingReview(forbidden, personas));
        Section("CheckNamingCodeRabbit", () => CheckNamingCodeRabbit(forbidden, personas));
        Section("CheckNamingCopilot", () => CheckNamingCopilot(forbidden, personas));
        Section("CheckNamingReactsToName", () => CheckNamingReactsToName(forbidden, personas, actions, lines));
        Section("CheckNamingPersonaLooks", () => CheckNamingPersonaLooks(forbidden, personas, actions, lines));
        Section("CheckReview1209", () => CheckReview1209(forbidden, personas, actions, lines));
        Section("CheckReview1209b", () => CheckReview1209b(forbidden, personas, actions, lines));
        Section("CheckReview1209c", () => CheckReview1209c(forbidden, personas, actions, lines));
        Section("CheckReview1209d", () => CheckReview1209d(forbidden, personas, actions, lines));
        Section("CheckAwaken", () => CheckAwaken(forbidden, personas, actions, lines));
        Section("CheckPersonaStarters", () => CheckPersonaStarters(forbidden, personas, lines, expectedPath));
        Section("CheckSelfEmotion", () => CheckSelfEmotion(forbidden, personas, actions, expectedPath));
        Section("CheckCareAsk", () => CheckCareAsk(forbidden, personas, actions, lines));
        Section("CheckCareAskScenarios", () => CheckCareAskScenarios(forbidden, personas, actions, lines));
        Section("CheckKananaReview1204", () => CheckKananaReview1204(forbidden, personas, actions));
        Section("CheckRecallPrompt", () => CheckRecallPrompt(personas, actions, forbidden));
        Section("CheckGreetRotation", () => CheckGreetRotation(personas, actions));
        Section("CheckReview1657", () => CheckReview1657(personas, actions, forbidden));
        Section("CheckReview1958", () => CheckReview1958(personas, actions, forbidden));
        Section("CheckReview2359", () => CheckReview2359(personas, actions, forbidden));
        Section("CheckReview1205", () => CheckReview1205(personas, actions, forbidden));
        Section("CheckReview1205b", () => CheckReview1205b(personas, forbidden));
        Section("CheckReview1205c", () => CheckReview1205c(personas, forbidden));
        Section("CheckReview1205d", () => CheckReview1205d(personas, forbidden));
        Section("CheckReview1205e", () => CheckReview1205e(personas, forbidden, actions));
        Section("CheckReview1205f", () => CheckReview1205f(personas, forbidden, actions));
        Section("CheckReview1205g", () => CheckReview1205g(personas, forbidden, actions, lines));
        Section("CheckReview1205h", () => CheckReview1205h(personas, forbidden));
        Section("CheckReview1205i", () => CheckReview1205i(personas, forbidden));
        Section("CheckReview1205j", () => CheckReview1205j(personas));
        Section("CheckDiversity1209", () => CheckDiversity1209(personas, forbidden));
        Section("CheckForgotKind1209", () => CheckForgotKind1209(scenes, forbidden, personas, actions, lines, expectedPath));
        Section("CheckFormatPairing1209", () => CheckFormatPairing1209(forbidden, personas, actions, lines));
        Section("CheckCodeRabbitMinor1209", () => CheckCodeRabbitMinor1209(forbidden, personas, actions, lines));
        Section("CheckCodeRabbitMinor1209Late", () => CheckCodeRabbitMinor1209Late(personas));
        Section("CheckNamingEcho1210", () => CheckNamingEcho1210(personas, actions));
        Section("CheckOutputCorpus", () => CheckOutputCorpus(forbidden, personas, scenes, expectedPath));
        Section("CheckContentVersions", () => CheckContentVersions(packageDir));
        if (args.Length > 3 && args[3] == "--live-store")
        {
            int liveRepeat;
            CheckLiveStore(forbidden, personas, actions, lines, scenes, labels,
                    args.Length > 4 ? args[4] : "http://127.0.0.1:1234", args.Length > 5 ? args[5] : "kanana-1.5-2.1b-instruct-2505",
                    args.Length > 6 && int.TryParse(args[6], out liveRepeat) ? Math.Max(1, liveRepeat) : 3);
        }
        else if (args.Length > 3 && args[3] == "--live-name")
        {
            // 주소·모델은 '--' 로 시작하지 않는 앞의 두 값, 선택(--format·--no-prefetch·--react-only·--echo-only)은 자리와 상관없이 읽는다 —
            // 예전에는 주소·모델 자리에서 읽어 "--live-name --react-only"가 '--react-only'를 주소로 읽었다 (CodeRabbit 리뷰)
            List<string> rest = args.Skip(4).ToList();
            List<string> values = rest.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
            CheckLiveName(forbidden, personas, actions, lines,
                    values.Count > 0 ? values[0] : "http://127.0.0.1:1234", values.Count > 1 ? values[1] : "kanana-1.5-2.1b-instruct-2505",
                    rest.Contains("--format"), !rest.Contains("--no-prefetch"), rest.Contains("--react-only"), rest.Contains("--echo-only"));
        }
        else if (args.Length > 3 && args[3] == "--live")
        {
            CheckLive(forbidden, personas, actions, lines, scenes, labels,
                    args.Length > 4 ? args[4] : "http://127.0.0.1:1234", args.Length > 5 ? args[5] : "kanana-1.5-2.1b-instruct-2505");
        }

        Console.WriteLine(failures == 0 ? "모두 통과" : "실패 " + failures + "건");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>
    /// --live-name 뒤 선택이 어긋나면 그 까닭, 아니면 null. --react-only(M·C 장면만)와 --echo-only(E 장면만)는 서로 다른 장면만 골라,
    /// 함께 주면 머리줄은 '장면 E'라 하고 실제로는 아무 장면도 돌리지 않은 채 "모두 통과"로 끝났다 (CodeRabbit 리뷰). 하나씩은 그대로 받는다.
    /// </summary>
    private static string LiveNameOptionError(IList<string> options)
    {
        if (options != null && options.Contains("--react-only") && options.Contains("--echo-only"))
        {
            return "--react-only 와 --echo-only 는 함께 쓸 수 없습니다 (하나만 고르세요).";
        }
        return null;
    }

    // ---------- 2026-12-01 도깨비별 첫 낱말 ----------
    // 새 4종 시험(prompt_test_20261201_200349): 첫 낱말을 아홉 도깨비가 같은 공통 목록에서 (번호 + 유물 번호) % 6 으로 받아, 거북이(1)·봉이(7)가 같은 번호에서 늘 같은 낱말("왔구나")로
    // 시작해 "왔구나, …찾아와줘서 고마워"로 같아졌다(3·9번, 2·8번도 같다). 대사가 15~20자라 첫 낱말이 말씨의 대부분을 정한다.
    // 고침: 탭 인사·손님 관람·단골·관리 감사에 도깨비별 목록(감탄사 둘 + 공통 넷)을 두고, 어느 번호에서도 아홉이 서로 다른 낱말을 받게 짰다.
    // 아래 ②·③은 도깨비별 목록을 끄면(공통 목록으로 되돌리면) 실패한다
    private static void CheckPersonaStarters(ForbiddenCatalog forbidden, PersonaCatalog personas, DefaultLineCatalog lines, string expectedPath)
    {
        Console.WriteLine("=== 도깨비별 첫 낱말 ===");
        string[] keys = { "tap", "visit", "recall", "clear" };
        Func<int, string, ReactionRequest> requestOf = (relicId, key) =>
        {
            switch (key)
            {
                case "tap": return Tap(relicId);
                case "visit": return Request(relicId, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
                case "recall": return Request(relicId, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
                case "clear": return Request(relicId, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
                default:
                    ReactionRequest faded = Request(relicId, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
                    faded.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
                    return faded;
            }
        };

        // ① run.py 의 PERSONA_STARTERS·STARTERS 와 목록·순서가 같다 (페르소나 없는 번호는 공통 목록)
        var expected = (Dictionary<string, object>)Json.DeserializeObject(ReadText(expectedPath));
        var table = (Dictionary<string, object>)expected["_starters"];
        foreach (KeyValuePair<string, object> relic in table)
        {
            foreach (KeyValuePair<string, object> list in (Dictionary<string, object>)relic.Value)
            {
                string[] want = ((IEnumerable)list.Value).Cast<object>().Select(o => (string)o).ToArray();
                string[] got = PromptAssembler.StartersFor(int.Parse(relic.Key), list.Key);
                Check(got != null && got.SequenceEqual(want), relic.Key + "번 " + list.Key + " 첫 낱말이 run.py 와 같음 ← " + (got == null ? "(없음)" : string.Join("/", got)) + " / " + string.Join("/", want));
            }
        }

        // ② 어느 번호에서도 아홉 도깨비가 서로 다른 첫 낱말을 받는다 (요청에서 실제로 고르는 Starter 로 본다)
        int[] relics = PersonaRelics;
        foreach (string key in keys)
        {
            for (int v = 0; v < 12; v++)
            {
                string[] got = relics.Select(r => PromptAssembler.StarterAt(requestOf(r, key), v)).ToArray();
                Check(got.Distinct().Count() == relics.Length, key + " 번호 " + v + ": 아홉 도깨비의 첫 낱말이 모두 다름 ← " + string.Join("/", got));
            }
        }

        // ③ 도깨비마다 그 도깨비만 쓰는 첫 낱말(감탄사)이 둘 이상이고, 번호를 돌리면 실제로 나온다
        var filter = new NpcLineFilter(forbidden);
        int recentCount = new NpcRequestManager(null, new RuleBasedReactionGenerator(lines)).RecentLineCount;
        foreach (int relicId in relics)
        {
            Persona persona = personas.Find(relicId);
            foreach (string key in keys)
            {
                string[] own = PromptAssembler.StartersFor(relicId, key);
                string[] common = PromptAssembler.StartersFor(NoPersonaRelic, key);
                var others = new HashSet<string>(relics.Where(r => r != relicId).SelectMany(r => PromptAssembler.StartersFor(r, key)));
                string[] signature = own.Where(w => !common.Contains(w) && !others.Contains(w)).ToArray();
                var given = new HashSet<string>(Enumerable.Range(0, own.Length).Select(v => PromptAssembler.StarterAt(requestOf(relicId, key), v)));
                Check(signature.Length >= 2 && signature.All(given.Contains),
                        persona.name + " " + key + ": 자기만의 첫 낱말 둘 이상이 번호를 돌리면 나옴 ← " + string.Join("/", signature));
                // 최근 대사 기준보다 많아야 다섯 번 띄운 뒤에도 피할 첫 낱말이 남는다 (ver9 S24 #3)
                Check(own.Distinct().Count() == own.Length && given.Count == own.Length && own.Length > recentCount,
                        persona.name + " " + key + ": 첫 낱말 " + own.Length + "개가 서로 다르고 최근 대사 기준 " + recentCount + "개보다 많음");
                foreach (string word in own)
                {
                    Check(filter.IsAllowed(word) && NpcLineChecks.Typo(word) == null && !NpcLineChecks.ContainsSelfName(word, persona.name),
                            persona.name + " 첫 낱말 '" + word + "' 은 금칙어·오타·자기 이름이 아님");
                }
            }
            // 첫 방문 손님에게 다시 만난 말, 단골에게 처음 하는 인사로 시작하지 않는다 (공통 목록의 규칙 그대로)
            string[] visit = PromptAssembler.StartersFor(relicId, "visit");
            string[] recall = PromptAssembler.StartersFor(relicId, "recall");
            Check(!visit.Any(w => w == "또" || w == "자주" || w == "이번에도" || w == "다시") && !recall.Contains("안녕") && !recall.Contains("환영해"),
                    persona.name + " 첫 방문은 '또·자주·이번에도·다시' 없이, 단골은 '안녕·환영해' 없이");
            // 흐려진 안부는 부탁으로 이어지는 말머리라 공통 목록 그대로
            Check(PromptAssembler.StartersFor(relicId, "faded").SequenceEqual(PromptAssembler.StartersFor(NoPersonaRelic, "faded")),
                    persona.name + " 흐려진 안부 첫 낱말은 공통 목록");
        }

        // ④ 페르소나 없는 도깨비는 공통 목록
        Check(PromptAssembler.StarterAt(Tap(NoPersonaRelic), 0) == PromptAssembler.StartersFor(NoPersonaRelic, "tap")[NoPersonaRelic % 6],
                "페르소나 없는 도깨비는 공통 탭 첫 낱말");
    }

    // ---------- 2026-12-01 자기 기분을 남이 보듯 말하기 ('-어하다') ----------
    // prompt_test_20261201_213342 S43 봉이: 관리 감사 행동 뜻 "들떠서 기뻐하며 고마워한다"를 옮긴 첫 대사는 '고마워한다'로 걸렸지만, 다시 만든 "덕분에 기뻐하며 고마워했어"는
    // 금칙어가 현재형만 봐서 통과했다. 행동 뜻을 "들뜬 기쁨으로 고마운 마음을 한 문장으로 말한다"로 바꾸고(옮길 '-어하다'를 없앤다),
    // 설명문 묶음에 감정 낱말 + '-하며·-했어·-해(끝)…' 패턴을 더했다. ①·②는 패턴을 빼면 실패한다
    private static void CheckSelfEmotion(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, string expectedPath)
    {
        Console.WriteLine("=== 자기 기분을 남이 보듯 말하기 ===");
        var filter = new NpcLineFilter(forbidden);
        var expected = (Dictionary<string, object>)Json.DeserializeObject(ReadText(expectedPath));
        // ① 걸러야 할 말은 걸리고, 제 말·남의 감정은 통과 — run.py 와 C# 가 같게 본다
        foreach (Dictionary<string, object> sample in ((IEnumerable)expected["_selfEmotion"]).Cast<Dictionary<string, object>>())
        {
            string line = (string)sample["line"];
            bool want = (bool)sample["want"];
            bool python = (bool)sample["python"];
            bool blocked = !filter.IsAllowed(line);
            Check(blocked == want && python == want,
                    (want ? "걸림" : "통과") + ": " + line + " ← C# " + (blocked ? "걸림 " + filter.Find(line) : "통과") + " / run.py " + (python ? "걸림" : "통과"));
        }
        // ② 출력 검사를 거쳐도 버린다 (관리 감사 요청, 모델 출력 그대로)
        var validator = new NpcOutputValidator(filter, personas);
        ReactionRequest care = Request(7, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        care.Situation = "발굴자가 관리해 주었다.";
        OutputCheck check = validator.Check("{\"action\":\"thank_joyful\",\"line\":\"덕분에 기뻐하며 고마워했어\"}", care);
        Check(!check.IsValid, "관리 감사 '덕분에 기뻐하며 고마워했어'는 출력 검사가 버림 ← " + check.Problem + " " + check.Detail);
        OutputCheck fine = validator.Check("{\"action\":\"thank_joyful\",\"line\":\"덕분에 정말 기뻐, 고마워!\"}", care);
        Check(fine.IsValid, "제 기분으로 말한 '덕분에 정말 기뻐, 고마워!'는 통과 ← " + fine.Problem + " " + fine.Detail);
        // ③ 프롬프트에 실리는 행동 뜻에 옮길 '-어하다'가 없다 (모델이 그대로 옮긴다)
        foreach (ActionDefinition action in actions.actions)
        {
            string hit = new[] { "고마워하", "기뻐하", "반가워하", "즐거워하", "신나하", "행복해하" }.FirstOrDefault(w => (action.meaning ?? "").Contains(w));
            Check(hit == null, "행동 '" + action.id + "' 뜻에 옮길 '-어하다'가 없음 ← " + action.meaning);
        }
    }

    // ---------- 2026-11-26 기기 시험(ver8): 탭 인사(S01·S22·S23·S24) 실패 줄이기 ----------
    // 인사 장면 네 곳이 SLM 실패 57건 중 29건이었다. 그중 금칙어 '어서왔'(첫 낱말 '어서' 뒤에 다듬기 목록에 없던 어미)과 인사말뿐("어서 와!", "왔구나!")은
    // 모델이 쓴 맞는 인사를 코드가 버린 것이다. 고침을 되돌리면(Arrive 의 어미 목록·CallPlain) 이 검사가 실패한다
    private static void CheckVer8Greetings(ForbiddenCatalog forbidden, PersonaCatalog personas)
    {
        Console.WriteLine("=== ver8 탭 인사 ===");
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        Func<List<string>, ReactionRequest> tap = recent =>
        {
            // 기기 시험이 보낸 요청과 같은 모양: 말발굽(8) 탭 인사, 닉네임 '하늘'(친밀), 저녁
            ReactionRequest request = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
            request.Nickname = "하늘";
            request.Intimacy = NpcAddress.NicknameLevel;
            request.Situation = "하늘이 저녁에 찾아왔다.";
            request.Facts.Add(new Fact(NpcFactKeys.TimeOfDay, "저녁"));
            request.RecentLines = recent ?? new List<string>();
            return request;
        };
        string[][] passes =
        {
            new[] { "어서 왔니?", "어서 와, 하늘아!" },   // 다듬으면 "어서 와!"(인사말뿐) → 부르는 말을 붙인다
            new[] { "어서 왔군, 하늘아!", "어서 와, 하늘아!" },
            new[] { "어서 왔다니, 반가워!", "어서 와, 반가워!" },
            new[] { "어서 왔으니 반가워!", "어서 와, 반가워!" },
            new[] { "어서 왔잖아! 기다렸어.", "어서 와! 기다렸어." },
            new[] { "어서 와라, 하늘아!", "어서 와, 하늘아!" },
            new[] { "왔구나!", "왔구나, 하늘아!" },
            new[] { "어서 왔네!", "어서 와, 하늘아!" },
            new[] { "안녕.", "안녕, 하늘아." },
        };
        foreach (string[] pair in passes)
        {
            OutputCheck check = validator.Check(Out("greet", "player", pair[0]), tap(null));
            Check(check.IsValid && check.Line == pair[1], "탭 인사 '" + pair[0] + "' → '" + pair[1] + "' ← " + check.Line + " " + check.Problem + " " + check.Detail);
        }
        // 붙인 대사도 반복 검사를 거친다 — 최근에 띄운 대사와 같으면 예전처럼 반복으로 걸러 기본 대사로
        Expect(validator, Out("greet", "player", "왔구나!"), tap(new List<string> { "왔구나, 하늘아!" }), OutputProblem.Repeated, "부르는 말을 붙인 인사도 최근 대사와 같으면 반복");
        // 붙이면 길이 제한을 넘으면 붙이지 않는다 (검사기의 탭 제한은 40 + 5 자라 실제로는 아주 긴 닉네임만)
        Check(NpcLineChecks.CallPlain("왔구나!", "가나다라마바사아자차카타파하", 20) == null && NpcLineChecks.CallPlain("왔구나!", "하늘", 20) == "왔구나, 하늘아!",
                "붙이면 길이를 넘으면 null");
        // 손님 첫 방문 인사도 같다 (wander_greet). 대상 없이 손님 장면
        ReactionRequest visit = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        visit.Situation = "처음 온 친구가 너를 구경하러 왔다.";
        OutputCheck visitCheck = validator.Check(Out("wander_greet", "player", "환영해!"), visit);
        Check(visitCheck.IsValid && visitCheck.Line == "환영해, 발굴자!", "손님 인사말뿐도 부르는 말을 붙임 ← " + visitCheck.Line + " " + visitCheck.Problem + " " + visitCheck.Detail);

        // 2026-11-26 PC 기기 흐름 시험(npc_device_test_20261126_213919.csv): '오랜만에'를 지우기만 해 "와, 찾아왔네."처럼 꾸밈말 자리가 빈 토막이 검사를 통과했다.
        // 같은 모델 출력이 이제 '이렇게'로 자리를 채워 나오는지 (고침을 되돌리면 예전 토막이 나와 실패한다)
        string[][] absencePairs =
        {
            new[] { "와, 오랜만에 찾아왔네.", "와, 이렇게 찾아왔네." },                              // S22 반복3 (예전 '와, 찾아왔네.')
            new[] { "드디어 왔구나, 오랜만에 내 친구를 만나네.", "드디어 왔구나, 이렇게 내 친구를 만나네." },   // S22 반복1
            new[] { "왔구나, 오랜만에 찾아줘서 고마워.", "왔구나, 이렇게 찾아줘서 고마워." },              // S24 반복3
            new[] { "왔구나, 반갑다, 오랜만에 찾아와줘서 고마워.", "왔구나, 반가워, 이렇게 찾아와줘서 고마워." },   // 2026-12-05: '반갑다'는 말투 다듬기가 '반가워'로 바꾼다   // S23 반복2
            new[] { "와, 오랜만에 하늘이 찾아왔네?", "와, 이렇게 찾아왔네." },                        // ver8 기기 시험 S23 반복2 (예전 '와, 찾아왔네.')
        };
        foreach (string[] pair in absencePairs)
        {
            OutputCheck check = validator.Check(Out("greet", "player", pair[0]), tap(null));
            Check(check.IsValid && check.Line == pair[1], "'오랜만에' 자리 채움: '" + pair[0] + "' → '" + pair[1] + "' ← " + check.Line + " " + check.Problem + " " + check.Detail);
        }
        // 2026-11-26 리뷰 점검 (지난 CodeRabbit 리뷰와 같은 갈래)
        // ① 낱말 경계: '싶어서'의 '어서'를 "어서 와"로 바꾸지 않는다 (예전 '전날'의 '날'을 '나'로 본 리뷰와 같다)
        string missed = NpcLineChecks.NormalizeSpeech("보고 싶어서 왔니?", "반말");
        Check(!missed.Contains("싶어서 와"), "'싶어서 왔니'의 '어서'는 따로 선 낱말이 아니라 고치지 않음 ← " + missed);
        // ② 줄바꿈을 삼키지 않는다 (예전 StarterComma 가 '\n'을 삼켜 줄바꿈 검사를 빠져나간 리뷰와 같다)
        Check(NpcLineChecks.NormalizeSpeech("어서\n왔어!", "반말").Contains("\n")
                && validator.Check(Out("greet", "player", "어서\\n왔어!"), tap(null)).Problem == OutputProblem.Newline,
                "'어서' 뒤의 줄바꿈은 그대로 두어 줄바꿈 검사가 거름");
        // ③ 붙인 부르는 말도 금칙어 검사를 거친다 (붙인 대사는 그 앞의 검사를 지나지 않았다)
        ReactionRequest badName = tap(null);
        badName.Nickname = "바보";
        Expect(validator, Out("greet", "player", "왔구나!"), badName, OutputProblem.TooPlain, "닉네임이 금칙어면 부르는 말을 붙이지 않고 인사말뿐");
        // ⑤ 붙인 대사는 닉네임이 끌어올 수 있는 영문·자기 이름도 다시 본다 (CodeRabbit 리뷰: "안녕, Alice야!"·도깨비 이름과 같은 닉네임)
        ReactionRequest foreignName = tap(null);
        foreignName.Nickname = "Alice";
        Expect(validator, Out("greet", "player", "안녕!"), foreignName, OutputProblem.TooPlain, "영문 닉네임이면 부르는 말을 붙이지 않고 인사말뿐");
        ReactionRequest selfName = tap(null);
        selfName.Nickname = personas.Find(8).name;
        Expect(validator, Out("greet", "player", "안녕!"), selfName, OutputProblem.TooPlain, "닉네임이 도깨비 이름이면 부르는 말을 붙이지 않고 인사말뿐 (" + selfName.Nickname + ")");
        // 말투 검사도 거친다 (Copilot 리뷰: 닉네임 '셔니'를 붙이면 "안녕, 셔니야!"가 말발굽의 말투 규칙(bannedPattern '셔')에 걸리는데 통과했다).
        // 붙인 대사는 모델이 쓴 대사와 같은 내용 검사(ContentCheck)를 모두 거친다 — 검사를 하나씩 더하지 않는다
        ReactionRequest speechName = tap(null);
        speechName.Nickname = "셔니";
        Check(validator.Check(Out("greet", "player", "안녕, 셔니야!"), speechName).Problem == OutputProblem.SpeechMismatch,
                "전제: 모델이 '안녕, 셔니야!'라고 쓰면 말투 검사에 걸림");
        Expect(validator, Out("greet", "player", "안녕!"), speechName, OutputProblem.TooPlain, "붙이면 말투 검사에 걸리는 닉네임이면 붙이지 않고 인사말뿐");
                OutputCheck hanulHello = validator.Check(Out("greet", "player", "안녕!"), tap(null));
        Check(hanulHello.IsValid && hanulHello.Line == "안녕, 하늘아!", "알맞은 닉네임은 그대로 붙임 ← " + hanulHello.Line + " " + hanulHello.Problem);
        // ⑥ '오랜만' 바꿔 넣을 말은 부르는 말을 붙인 대사로 견준다 (CodeRabbit 리뷰: "반가워!" → "반가워, 하늘아!"가 최근 대사와 같은데 그대로 골랐다)
        OutputCheck absenceCalled = validator.Check(Out("greet", "player", "오랜만이야!"), tap(new List<string> { "반가워, 하늘아!" }));
        Check(absenceCalled.IsValid && absenceCalled.Line == "기다렸어!",   // '기다렸어'는 글자가 넷이라 인사말뿐이 아니어서 부르는 말을 붙이지 않는다
                "최근 대사 '반가워, 하늘아!'와 같아질 '반가워'를 건너뛰고 '기다렸어'를 고름 ← " + absenceCalled.Line + " " + absenceCalled.Problem + " " + absenceCalled.Detail);

        // ④ '。'도 끝 부호, 길이는 코드 포인트로 (run.py 와 같은 규칙 함수 예문에도 있다)
        Check(NpcLineChecks.CallPlain("왔구나。", "하늘", 20) == "왔구나, 하늘아。", "'。'로 끝난 인사에도 부르는 말을 끝 부호 앞에 붙임");

        // S06 반복1 (손님 단골, 최근 방문 3일 전): 이미 '또'가 있어 '오랜만에'를 '또'로 바꾸지 않는 갈래
        Check(NpcLineChecks.FixLongAbsence("또 왔네, 오랜만에 찾아줘서 고마워!", "오늘, 3일 전") == "또 왔네, 이렇게 찾아줘서 고마워!",
                "손님 단골의 '또 왔네, 오랜만에 찾아줘서' → '또 왔네, 이렇게 찾아줘서' (예전 '또 왔네, 찾아줘서')");
    }

    // ---------- 2026-11-26 기기 시험(ver8) 뒤: 첫 낱말 무작위·문법으로 시작, S04 할 일, 두 문장 대사의 토큰 한도 ----------
    // ---------- 2026-11-27 ver9 기기 시험 뒤: 같은 상황을 뒤에서 만들던 것은 기다려 꺼내 쓰기, 첫 낱말 수 > 최근 대사 기준 ----------
    private static void CheckVer9Rules(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== ver9 뒤 규칙 ===");
        var assembler = new PromptAssembler(personas, actions);
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(5));

        // 가짜 모델: holdNext 가 켜진 다음 호출 하나(미리 만들기)를 시험이 놓아주거나 관리자가 취소할 때까지 붙잡는다. 그 밖의 호출(그 자리에서 만드는 요청)은 바로 답한다
        var backend = new FakeBackend();
        int cancelled = 0;
        int holdNext = 0;
        var started = new TaskCompletionSource<bool>();
        var release = new TaskCompletionSource<bool>();
        backend.Delayed = async ct =>
        {
            if (Interlocked.Exchange(ref holdNext, 0) == 1)
            {
                TaskCompletionSource<bool> go = release;
                started.TrySetResult(true);
                using (ct.Register(() => go.TrySetCanceled()))
                {
                    try
                    {
                        await go.Task;
                    }
                    catch (OperationCanceledException)
                    {
                        Interlocked.Increment(ref cancelled);
                        throw;
                    }
                }
                return Out("greet", "player", "왔구나, 순찰 중이었어!");
            }
            return Out("greet", "player", "드디어 왔구나, 기다렸어!");
        };
        var slm = new SlmReactionGenerator(backend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        slm.LoadAsync(CancellationToken.None).Wait();

        // 1) 보관함이 빈 요청이 같은 상황을 뒤에서 만드는 중에 오면 멈추지 않고 기다렸다 꺼낸다 (예전: 멈추고 처음부터 다시 만듦 — ver9 그 자리 인사 10건 중 7건)
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        holdNext = 1;
        manager.PrefetchTemplate(Tap(8), 1);
        Check(started.Task.Wait(5000), "같은 상황: 뒤에서 미리 만들기가 모델을 부르기 시작함");
        var waitThinking = new ThinkingRecorder();
        Task<NpcResponse> waiting = Task.Run(() => manager.RequestAsync(Tap(8), CancellationToken.None, waitThinking));
        // 요청은 기다리기 직전에 "음..."을 알린다 — 그 신호(또는 요청이 끝남)를 보고 나서 본다. 잠깐 자고 보면 바쁜 기계에서 요청이 아직 기다리기 전일 수 있다 (CodeRabbit 리뷰 같은 갈래).
        // 예전 코드라면 기다리지 않고 만들던 것을 멈춘 뒤 바로 답해(가짜 모델은 그 자리 요청에 바로 답한다) 여기서 끝나 있다
        bool signalled = SpinWait.SpinUntil(() => waitThinking.Lines.Count > 0 || waiting.IsCompleted, 5000);
        bool stillWaiting = signalled && !waiting.IsCompleted && Volatile.Read(ref cancelled) == 0;
        release.TrySetResult(true);
        NpcResponse waited = waiting.Wait(5000) ? waiting.Result : null;
        // 꺼낸 대사가 뒤에서 만들던 생성의 것("왔구나, 순찰 중이었어!")인지로 본다 — 요청이 새로 만들었다면 가짜 모델의 다른 답("드디어 왔구나, 기다렸어!")이다.
        // 모델 호출 수는 세지 않는다: 요청이 대사를 꺼내 간 뒤 미리 만들기가 보관함을 다시 채우려고 한 번 더 부를 수 있다 (정상)
        Check(stillWaiting && waited != null && waited.Note == NpcRequestManager.PrefetchWaitedNote && NpcRequestManager.IsPrefetched(waited) && waited.Reaction != null && waited.Reaction.Line == "왔구나, 순찰 중이었어!"
                && cancelled == 0,
                "같은 상황을 뒤에서 만들던 것을 멈추지 않고 기다렸다 꺼내 씀 ← 기다림 " + stillWaiting + ", 메모 " + (waited != null ? waited.Note : "없음")
                + ", 대사 " + (waited != null && waited.Reaction != null ? waited.Reaction.Line : "없음") + ", 취소 " + cancelled + "번");
        Check(waitThinking.Lines.Count == 1 && waitThinking.Lines[0] == "음...", "같은 상황을 기다리는 동안 '음...'을 한 번 알림 ← " + string.Join("/", waitThinking.Lines.ToArray()));
        manager.PrefetchCompletion.Wait(5000);

        // 2) 기다리다 SlmTimeout 이 넘으면 새로 만들지 않고 기본 대사로, 만들던 것은 멈추지 않아 끝까지 만들어 보관한다
        cancelled = 0;
        started = new TaskCompletionSource<bool>();
        release = new TaskCompletionSource<bool>();
        int callsBefore = backend.Calls;
        var timing = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromMilliseconds(300), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        holdNext = 1;
        timing.PrefetchTemplate(Tap(8), 1);
        Check(started.Task.Wait(5000), "기다림 시간 초과: 뒤에서 미리 만들기가 모델을 부르기 시작함");
        NpcResponse timedOut = Ask(timing, Tap(8));
        bool keptBuilding = Volatile.Read(ref cancelled) == 0 && backend.Calls == callsBefore + 1;
        release.TrySetResult(true);
        Check(timedOut.ShouldShow && timedOut.UsedFallback && timedOut.Note != null && timedOut.Note.StartsWith(NpcRequestManager.SameSituationTimeoutNote) && keptBuilding
                && timing.PrefetchCompletion.Wait(5000) && timing.Cache.TemplateCount(Tap(8)) == 1,
                "기다리다 시간이 넘으면 기본 대사로 답하고, 만들던 것은 끝까지 만들어 보관함 ← " + timedOut.Note + ", 취소 " + cancelled + "번, 보관 " + timing.Cache.TemplateCount(Tap(8)) + "개");

        // 2-1) 기다림과 그 뒤의 생성을 합쳐 SlmTimeout 을 넘지 않는다: 기다린 생성이 쓸 대사를 못 만들어 그 자리에서 만들게 되면 남은 시간만 준다
        //      (예전에는 다시 SlmTimeout 을 다 줘 기다린 만큼 더 기다렸다 — 지난 리뷰의 '기다림에 기한을 둔다'와 같은 갈래).
        //      준비(1초 쉼)가 늦게 깨어 기다림이 먼저 끝나면 그 판은 제품 실패가 아니라 준비 실패다 — 다시 해 보고(3번까지), 끝내 준비가 안 되면 실패가 아니라 건너뜀으로 적는다 (CodeRabbit 리뷰).
        //      시간 비교도 실제로 기다린 시간(released)으로 한다: 예전 동작은 released + SlmTimeout, 고친 동작은 SlmTimeout 안팎이다
        TimeSpan budgetTimeout = TimeSpan.FromMilliseconds(3000);
        bool budgetChecked = false;
        for (int budgetTry = 1; budgetTry <= 3 && !budgetChecked; budgetTry++)
        {
            var budgetBackend = new FakeBackend();
            int budgetHold = 1;
            var budgetStarted = new TaskCompletionSource<bool>();
            var budgetRelease = new TaskCompletionSource<bool>();
            budgetBackend.Delayed = async ct =>
            {
                if (Interlocked.Exchange(ref budgetHold, 0) == 1)
                {
                    budgetStarted.TrySetResult(true);
                    await budgetRelease.Task;
                    return Out("greet", "player", "");   // 검사에 걸리는 대사 — 보관하지 못한다
                }
                await Task.Delay(10000, ct);               // 그 자리 생성은 시간 안에 끝나지 않는다
                return Out("greet", "player", "드디어 왔구나, 기다렸어!");
            };
            var budgetSlm = new SlmReactionGenerator(budgetBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
            budgetSlm.LoadAsync(CancellationToken.None).Wait();
            var budgetManager = new NpcRequestManager(budgetSlm, rule) { SlmTimeout = budgetTimeout, PrefetchTimeout = TimeSpan.FromSeconds(20), PrefetchIdleDelay = TimeSpan.Zero };
            budgetManager.PrefetchTemplate(Tap(8), 1);
            Check(budgetStarted.Task.Wait(5000), "기다림 한도: 뒤에서 미리 만들기가 모델을 부르기 시작함");
            var budgetThinking = new ThinkingRecorder();
            Stopwatch budgetWatch = Stopwatch.StartNew();
            Task<NpcResponse> budgetTask = Task.Run(() => budgetManager.RequestAsync(Tap(8), CancellationToken.None, budgetThinking));
            Check(SpinWait.SpinUntil(() => budgetThinking.Lines.Count > 0, 5000), "기다림 한도: 요청이 같은 상황을 기다리기 시작함");
            long waitSeen = budgetWatch.ElapsedMilliseconds; // 요청은 "음..."을 알린 바로 뒤에 기다리기 시작한다 — 기다림 기한은 늦어도 waitSeen + SlmTimeout
            Thread.Sleep(1000);                            // 기다리는 동안 만들던 것이 쓸 수 없는 대사로 끝난다
            long released = budgetWatch.ElapsedMilliseconds;
            budgetRelease.TrySetResult(true);
            NpcResponse budgetAnswer = budgetTask.Wait(20000) ? budgetTask.Result : null;
            long budgetMs = budgetWatch.ElapsedMilliseconds;
            budgetManager.CancelPrefetch();
            if (budgetAnswer != null && budgetAnswer.Note != null && budgetAnswer.Note.StartsWith(NpcRequestManager.SameSituationTimeoutNote))
            {
                // 기다리다 시간 초과는 정말 기한을 넘겨 놓았을 때만 준비 실패다. 기한 안에 놓았는데 시간 초과로 답했으면 제품 실패다 — 건너뛰지 않고 걸리게 한다 (CodeRabbit 리뷰).
                // 기한은 waitSeen + SlmTimeout 보다 이르거나 같다(요청은 waitSeen 전에 기다리기 시작했다). 시계 차이를 위해 100ms 여유를 둔다
                long deadline = waitSeen + (long)budgetTimeout.TotalMilliseconds;
                bool overran = released >= deadline - 100;
                Check(overran, "기다림 한도: 기한(" + deadline + "ms) 안인 " + released + "ms 에 놓았는데 기다리다 시간 초과로 답하지 않음 ← " + budgetAnswer.Note);
                if (!overran)
                {
                    budgetChecked = true; // 제품 실패로 적었다 — 다시 하지 않는다
                    break;
                }
                Console.WriteLine("  (기다림 한도 준비가 늦어 기다림이 먼저 끝남 — 기한 " + deadline + "ms, " + released + "ms 에 놓음, 다시 " + budgetTry + "/3)");
                continue; // 준비 실패: 만들던 것을 놓기 전에 기다림(SlmTimeout)이 끝났다 — 제품 동작은 맞다
            }
            budgetChecked = true;
            Check(budgetAnswer != null && budgetAnswer.UsedFallback && budgetAnswer.Note != null && budgetAnswer.Note.StartsWith("SLM 시간 초과") && budgetAnswer.Note.Contains("같은 상황을 기다린")
                    && budgetMs < (long)budgetTimeout.TotalMilliseconds + released / 2,
                    "기다린 뒤 그 자리에서 만들면 남은 시간만 줘 합쳐서 SlmTimeout(" + (int)budgetTimeout.TotalMilliseconds + "ms) 안팎 (예전: 기다린 " + released + "ms + SlmTimeout) ← "
                    + budgetMs + "ms, " + (budgetAnswer != null ? budgetAnswer.Note : "응답 없음"));
        }
        if (!budgetChecked)
        {
            Console.WriteLine("  건너뜀: 기다림 한도 시험의 준비가 세 번 모두 늦었다 (기계가 바쁨 — 제품 실패가 아니다)");
        }

        // 2-2) 다 만든 작업을 지우기 직전에 같은 상황의 다시 만들기가 합쳐지면 지우지 않고 다시 만든다 (Copilot 리뷰: 기다려 꺼낸 요청이 넣은 다시 만들기가
        //      곧 지워질 작업에 합쳐져 사라지고 보관함이 빈 채로 남았다). 시험 고리가 '다 만듦 → 지우기' 사이에 그 요청을 끼워 넣는다
        var refillBackend = new FakeBackend { Reply = Out("greet", "player", "왔구나, 순찰 중이었어!") };
        var refillSlm2 = new SlmReactionGenerator(refillBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        refillSlm2.LoadAsync(CancellationToken.None).Wait();
        var refilling = new NpcRequestManager(refillSlm2, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = true, RefillTarget = r => 1 };
        int hooked = 0;
        NpcResponse takenInGap = null;
        refilling.AfterPrefetchJobForTest = template =>
        {
            if (Interlocked.Exchange(ref hooked, 1) == 0)
            {
                refillBackend.Reply = Out("greet", "player", "드디어 왔구나, 기다렸어!");   // 다시 만들 대사 (앞 것과 겹치지 않게)
                takenInGap = refilling.RequestAsync(Tap(8)).Result;   // 다 만든 대사를 꺼내 가고, 다시 만들기를 넣는다
            }
        };
        refilling.PrefetchTemplate(Tap(8), 1);
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref hooked) == 1, 5000) && refilling.PrefetchCompletion.Wait(5000), "다시 만들기 유실 시험: 미리 만들기가 끝남");
        Check(takenInGap != null && NpcRequestManager.IsPrefetched(takenInGap) && refilling.Cache.TemplateCount(Tap(8)) == 1 && refillBackend.Calls == 2,
                "지우기 직전에 꺼내 간 만큼 다시 만들어 보관함을 채움 ← 꺼냄 " + (takenInGap != null ? takenInGap.Note : "없음") + ", 보관 " + refilling.Cache.TemplateCount(Tap(8))
                + "개, 모델 " + refillBackend.Calls + "번");

        // 3) 다른 상황이면 예전처럼 만들던 것을 멈추고 그 자리에서 만든다 (플레이어가 먼저)
        cancelled = 0;
        started = new TaskCompletionSource<bool>();
        release = new TaskCompletionSource<bool>();
        var other = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        holdNext = 1;
        other.PrefetchTemplate(Care(8), 1);
        Check(started.Task.Wait(5000), "다른 상황: 뒤에서 미리 만들기가 모델을 부르기 시작함");
        NpcResponse otherLive = Ask(other, Tap(8));
        Check(otherLive.ShouldShow && otherLive.Note != NpcRequestManager.PrefetchedNote && Volatile.Read(ref cancelled) == 1,
                "다른 상황의 요청은 만들던 것을 멈추고 그 자리에서 만듦 ← 취소 " + cancelled + "번, 메모 " + otherLive.Note);
        release.TrySetResult(true);
        other.PrefetchCompletion.Wait(5000);

        // 3-1) "음..." (2026-11-27): 모델을 기다리는 요청만 알리고, 미리 만든 대사로 바로 답하는 요청은 알리지 않는다
        var quick = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        var liveThinking = new ThinkingRecorder();
        NpcResponse liveAnswer = quick.RequestAsync(Tap(8), CancellationToken.None, liveThinking).Result;
        Check(liveAnswer.ShouldShow && liveAnswer.Note != NpcRequestManager.PrefetchedNote && liveThinking.Lines.Count == 1 && liveThinking.Lines[0] == quick.ThinkingLine
                && quick.ThinkingLine == "음...", "그 자리에서 만드는 요청은 만들기 전에 '음...'을 한 번 알림 ← " + string.Join("/", liveThinking.Lines.ToArray()));
        quick.Cache.AddTemplate(Care(8), ReactionResult.Success("q1", NpcActions.ThankCalm, NpcTargets.Player, "몸이 개운해, 고마워!", ReactionSource.Slm, null));
        var hitThinking = new ThinkingRecorder();
        NpcResponse hitAnswer = quick.RequestAsync(Care(8), CancellationToken.None, hitThinking).Result;
        Check(hitAnswer.Note == NpcRequestManager.PrefetchedNote && hitThinking.Lines.Count == 0, "미리 만든 대사로 바로 답하면 알리지 않음 ← " + hitAnswer.Note + ", 알림 " + hitThinking.Lines.Count + "번");
        var quiet = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), ThinkingLine = null };
        var quietThinking = new ThinkingRecorder();
        quiet.RequestAsync(Tap(8), CancellationToken.None, quietThinking).Wait(5000);
        Check(quietThinking.Lines.Count == 0, "ThinkingLine 을 비우면 알리지 않음");
        // 모델을 부르지 않고 끝날 요청(페르소나가 없는 도깨비 — 생성기가 Unsupported 로 바로 끝낸다)은 알리지 않는다 (Copilot 리뷰)
        int noPersona = Enumerable.Range(1, 20).First(id => personas.Find(id) == null);
        var unsupportedThinking = new ThinkingRecorder();
        NpcResponse unsupported = quick.RequestAsync(Request(noPersona, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet), CancellationToken.None, unsupportedThinking).Result;
        Check(unsupported.ShouldShow && unsupported.UsedFallback && unsupportedThinking.Lines.Count == 0,
                "페르소나가 없는 도깨비(" + noPersona + "번)는 모델을 부르지 않아 '음...'을 알리지 않음 ← " + unsupported.Note + ", 알림 " + unsupportedThinking.Lines.Count + "번");
        // "음..."을 띄울지 미리 보는 검사(CanGenerate)에서 예외가 나도 RequestAsync 는 예외를 던지지 않고 기본 대사로 답한다 (CodeRabbit 리뷰).
        // 상태는 Ready 라고 알리지만 IsLoaded 가 던지는 백엔드 — 예전에는 같은 예외가 생성 안에서 나 RunSlm 이 기본 대사로 받았다
        var shakySlm = new SlmReactionGenerator(new ThrowingLoadedBackend(), assembler, validator);
        var shaky = new NpcRequestManager(shakySlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        var shakyThinking = new ThinkingRecorder();
        Task<NpcResponse> shakyTask;
        try
        {
            shakyTask = shaky.RequestAsync(Tap(8), CancellationToken.None, shakyThinking);
        }
        catch (Exception e)
        {
            shakyTask = Task.FromException<NpcResponse>(e); // 예전 코드: RequestAsync 를 부르자마자 예외가 났다
        }
        bool shakyDone;
        try
        {
            shakyDone = shakyTask.Wait(5000) || shakyTask.IsCompleted;
        }
        catch (AggregateException)
        {
            shakyDone = true; // 예외로 끝났다 — 아래 검사가 RanToCompletion 이 아님을 적는다 (시험 전체를 멈추지 않게)
        }
        Check(shakyDone && shakyTask.Status == TaskStatus.RanToCompletion && shakyTask.Result.ShouldShow && shakyTask.Result.UsedFallback && shakyThinking.Lines.Count == 0,
                "IsLoaded 가 던져도 예외 없이 기본 대사로 답하고 '음...'은 띄우지 않음 ← " + shakyTask.Status
                + (shakyTask.Status == TaskStatus.RanToCompletion ? ", " + shakyTask.Result.Note : ""));

        // 바로 꺼낸 대사와 기다려 꺼낸 대사는 메모가 다르다 — 시험 도구가 기다린 시간을 따로 센다 (Copilot 리뷰)
        Check(hitAnswer.Note == NpcRequestManager.PrefetchedNote && NpcRequestManager.IsPrefetched(hitAnswer) && !NpcRequestManager.IsPrefetched(liveAnswer),
                "바로 꺼낸 대사는 PrefetchedNote, 그 자리에서 만든 대사는 미리 만든 대사가 아님");
        // 버려진 요청(취소된 요청)은 알리지 않는다 — 새 요청의 말풍선을 덮지 않게 (CodeRabbit 리뷰)
        var cancelledThinking = new ThinkingRecorder();
        using (var gone = new CancellationTokenSource())
        {
            gone.Cancel();
            NpcResponse goneAnswer = quick.RequestAsync(Tap(8), gone.Token, cancelledThinking).Result;
            Check(!goneAnswer.ShouldShow && cancelledThinking.Lines.Count == 0, "취소된 요청은 '음...'을 알리지 않고 버림");
        }
        NpcResponse thrown = quick.RequestAsync(Tap(9), CancellationToken.None, new ThinkingRecorder { Throw = true }).Result;
        Check(thrown.ShouldShow, "알리는 쪽이 예외를 던져도 대사는 만듦 ← " + thrown.Note);

        // 4) 첫 낱말 수 > 최근 대사 기준: 다섯 번 띄우면 다섯 첫 낱말이 모두 최근 대사에 있어 피할 것이 없던 것(ver9 S24 #3 반복)을 구조로 막는다
        int recentCount = new NpcRequestManager(slm, rule).RecentLineCount;
        ReactionRequest visit = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        ReactionRequest regular = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        foreach (KeyValuePair<string, ReactionRequest> kind in new[]
        {
            new KeyValuePair<string, ReactionRequest>("탭 인사", Tap(8)), new KeyValuePair<string, ReactionRequest>("관리 감사", Care(8)),
            new KeyValuePair<string, ReactionRequest>("손님 첫 방문", visit), new KeyValuePair<string, ReactionRequest>("손님 단골", regular)
        })
        {
            var words = new HashSet<string>();
            for (int v = 0; v < 40; v++)
            {
                words.Add(PromptAssembler.StarterAt(kind.Value, v));
            }
            Check(words.Count > recentCount, kind.Key + ": 첫 낱말 " + words.Count + "개가 최근 대사 기준 " + recentCount + "개보다 많음");
        }
        Check(PromptAssembler.StarterAt(Tap(8), 0) != null && new HashSet<string>(Enumerable.Range(0, 6).Select(v => PromptAssembler.StarterAt(Tap(8), v))).Contains("이렇게"),
                "탭 인사 첫 낱말에 '이렇게'");

        // 5) 모델이 옮겨 쓰는 글: 상황 문장에 '너를'(프롬프트에서는 도깨비)이 없고, 할 일 문장에 '~다고'(옮기면 "선명하다고 해")가 없다 (2026-11-27).
        //    작은 모델은 상황·할 일 문장을 대사로 옮긴다 — 옮겨도 말이 되는 꼴로만 적는다. 컨텍스트 구성기가 만드는 요청을 도깨비·선택지·번호마다 조립해 본다
        var wordingBuilder = new NpcContextBuilder(personas);
        var offenders = new List<string>();
        int prompts = 0;
        foreach (Persona persona in personas.personas)
        {
            var inputs = new List<NpcContextInput>();
            NpcContextInput tapNow = Owner(persona.relicId, NpcInputs.Tap, "CLEAR", 2);
            tapNow.Now = Today.AddHours(14);
            inputs.Add(tapNow);
            inputs.Add(Owner(persona.relicId, NpcInputs.Tap, "CLEAR", 2));
            foreach (string clarity in new[] { "CLEAR", "FADED", "RESEALED" })
            {
                foreach (int days in new[] { 2, 9, 16 })
                {
                    inputs.Add(Owner(persona.relicId, NpcInputs.Care, clarity, days));
                    inputs.Add(Owner(persona.relicId, NpcInputs.AskStatus, clarity, days));
                }
            }
            foreach (NpcContextInput input in inputs)
            {
                ReactionRequest built = wordingBuilder.Build(input).Request;
                for (int v = 0; v < 6; v++)
                {
                    built.Variation = v;
                    NpcPrompt prompt = assembler.Build(built);
                    if (prompt == null)
                    {
                        continue;
                    }
                    prompts++;
                    foreach (string row in prompt.User.Split('\n'))
                    {
                        if ((row.StartsWith("상황:") && row.Contains("너를")) || (row.StartsWith("할 일:") && System.Text.RegularExpressions.Regex.IsMatch(row, "[가-힣]다고(?![가-힣])")))
                        {
                            offenders.Add(persona.relicId + "/" + input.Input + "/" + input.Clarity + ": " + row);
                        }
                    }
                }
            }
        }
        Check(prompts > 0 && offenders.Count == 0, "상황 문장에 '너를', 할 일 문장에 '~다고'가 없음 (프롬프트 " + prompts + "개) ← " + string.Join(" / ", offenders.Distinct().Take(3).ToArray()));
    }

    // 상태는 Ready 라고 알리지만 IsLoaded 를 읽으면 예외를 던지는 백엔드 (CanGenerate 의 예외를 가두는지 본다)
    private sealed class ThrowingLoadedBackend : INpcModelBackend, INpcModelHealth
    {
        public bool IsLoaded
        {
            get { throw new InvalidOperationException("시험: 모델 상태를 읽지 못함"); }
        }

        public NpcModelStatus Status
        {
            get { return NpcModelStatus.Ready; }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public void Unload()
        {
        }

        public Task<string> CompleteAsync(NpcPrompt prompt, CancellationToken ct)
        {
            return Task.FromResult(Out("greet", "player", "드디어 왔구나, 기다렸어!"));
        }

        public Task PrepareAsync(string system, CancellationToken ct)
        {
            return Task.FromResult(true);
        }
    }

    // RequestAsync 의 thinking 으로 받은 말을 모은다 (Throw 면 받을 때 예외를 던진다 — 요청이 예외를 삼키는지 본다)
    private sealed class ThinkingRecorder : IProgress<string>
    {
        public readonly List<string> Lines = new List<string>();
        public bool Throw;

        public void Report(string value)
        {
            lock (Lines)
            {
                Lines.Add(value);
            }
            if (Throw)
            {
                throw new InvalidOperationException("시험: 말풍선을 띄우지 못함");
            }
        }
    }

    // 관리 감사·선명한 안부의 공통 첫 낱말 (PromptAssembler.StartersClear 와 같아야 한다). 페르소나 도깨비는 도깨비별 목록을 쓴다(2026-12-01, CheckPersonaStarters)
    private static readonly string[] ClearStarters = { "깨끗하게", "고마워", "몸이", "덕분에", "정말", "개운하게" };

    private static void CheckVer8Rules(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== ver8 뒤 규칙 ===");
        var assembler = new PromptAssembler(personas, actions);
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(3));
        Func<NpcPrompt, string> starterOf = prompt =>
        {
            string found = prompt == null ? null : prompt.User.Split('\n').FirstOrDefault(l => l.StartsWith(PromptAssembler.StarterLabel + ": ", StringComparison.Ordinal));
            return found != null ? found.Substring(PromptAssembler.StarterLabel.Length + 2).Trim() : null;
        };

        // 1) 관리 감사의 첫 낱말은 차례로 돌지 않고 무작위다 — 바로 앞과 같은 것만 피한다. 차례로 돌면(최근 셋을 피하면) i 번째와 i-2 번째가 같을 수 없다
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RecentLineCount = 0, StarterRandom = new Random(11) };
        backend.Reply = Out("thank_calm", "player", "고마워, 한결 개운해!");
        var picked = new List<string>();
        for (int i = 0; i < 30; i++)
        {
            Ask(manager, Care(8));   // 늘 Variation 0
            picked.Add(starterOf(backend.LastPrompt));
        }
        bool noImmediateRepeat = Enumerable.Range(1, picked.Count - 1).All(i => picked[i] != picked[i - 1]);
        bool notRotation = Enumerable.Range(2, picked.Count - 2).Any(i => picked[i] == picked[i - 2]);
        string[] horseClear = PromptAssembler.StartersFor(8, "clear");
        Check(picked.All(w => horseClear.Contains(w)) && picked.Distinct().Count() == horseClear.Length && noImmediateRepeat && notRotation,
                "관리 감사 첫 낱말: 그 도깨비의 여섯 가운데 무작위(바로 앞과 같은 것만 피함) ← " + string.Join("/", picked.ToArray()));
        Check(!PromptAssembler.PicksStarterAtRandom(Tap(8)) && PromptAssembler.PicksStarterAtRandom(Care(8)), "무작위 첫 낱말은 관리 감사·선명한 안부만 (탭 인사는 예전처럼 차례로)");

        // 2) 문법이 대사를 그 첫 낱말로 시작하게 한다 (한 문장 대사·두 문장 대사·문장 문법을 끈 대사)
        ReactionRequest status = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        status.Situation = "발굴자가 안부를 물었다. 너는 2일 전에 닦아 관리를 받았다. 고마움을 전한다.";
        status.Facts.Add(new Fact(NpcFactKeys.Clarity, "선명"));
        status.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "2"));
        for (int variation = 0; variation < ClearStarters.Length; variation++)
        {
            status.Variation = variation;
            string word = PromptAssembler.Starter(status);
            string one = assembler.Build(status).Grammar.Split('\n').First(l => l.StartsWith("one ::="));
            int more = Math.Max(1, PromptAssembler.OneSentenceMinCore - NpcLineChecks.Core(word).Length);
            Check(one.StartsWith("one ::= \"" + word + "\"") && !one.Contains("\"…\"") && one.Split(' ').Count(w => w == "k") == more,
                    "선명한 안부: 문법이 '" + word + "'(으)로 시작하고 뒤에 글자 " + more + "개 이상 ← " + one.Substring(0, Math.Min(60, one.Length)));
        }
        ReactionRequest care2 = Care(8);
        NpcPrompt carePrompt = assembler.Build(care2);
        Check(carePrompt.Grammar.Contains("first ::= \"" + PromptAssembler.Starter(care2) + "\" b"), "관리 감사: 첫 문장이 첫 낱말로 시작");
        Check(!assembler.Build(Tap(8)).Grammar.Contains("first ::=") && assembler.Build(Tap(8)).Grammar.Contains("one ::= \"…\"?"), "탭 인사의 문법은 그대로 (첫 낱말을 문법으로 정하지 않음)");
        var freeAssembler = new PromptAssembler(personas, actions, new PromptOptions { SentenceGrammar = false });
        Check(freeAssembler.Build(care2).Grammar.Contains("line ::= \"\\\"\" \"" + PromptAssembler.Starter(care2) + "\" char*"), "문장 문법을 끈 문법도 첫 낱말로 시작");

        // 3) S04(최근 관리를 떠올리는 안부): '할 일'에 말할 거리(닦아 준 덕분에 선명함·고마움)를 적는다. 최근이 아니면·흐려졌으면 예전 그대로
        status.Variation = 0;
        string statusUser = assembler.Build(status).User;
        Check(statusUser.Contains("할 일: 닦아 줘서 내 몸이 선명해져 고마운 마음을 한 문장으로 말한다") && !statusUser.Contains("상황에 적힌 내 이야기"),
                "S04: 구체적인 할 일 ← " + statusUser.Split('\n').First(l => l.StartsWith("할 일")));
        ReactionRequest oldCare = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        oldCare.Situation = "발굴자가 안부를 물었다.";
        oldCare.Facts.Add(new Fact(NpcFactKeys.Clarity, "선명"));
        oldCare.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "5"));
        Check(PromptAssembler.RecentCareTask(oldCare) == null && assembler.Build(oldCare).User.Contains("할 일: 상황에 적힌 내 이야기를 한 문장으로 말한다"), "마지막 관리가 3일보다 오래면 예전 할 일");
        Check(PromptAssembler.RecentCareTask(Status(5, "흐려짐", "2")) == null, "흐려진 안부는 부탁 할 일 (최근 관리 할 일이 아님)");
        ReactionRequest unknownClarity = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        unknownClarity.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "2"));
        Check(PromptAssembler.RecentCareTask(unknownClarity) == null && PromptAssembler.RecentCareTask(Status(5, "CLEAR", "1")) != null,
                "선명도를 모르면 '선명하다'고 말하게 하지 않음 (선명·CLEAR 만)");

        // 4) 두 문장 대사만 토큰 한도를 올리고, LLMUnity 는 GBNF 일 때만 따른다
        Check(carePrompt.MaxTokens == PromptAssembler.TwoSentenceMaxTokens && assembler.Build(Tap(8)).MaxTokens == 0 && assembler.Build(status).MaxTokens == 0
                && freeAssembler.Build(care2).MaxTokens == 0, "두 문장 대사(관리 감사)만 토큰 한도 " + PromptAssembler.TwoSentenceMaxTokens + ", 한 문장·문장 문법을 끈 대사는 기본값");
        var gbnf = new LlmUnityModelBackend(new FakeLlmRuntime("{}"), new LlmUnityOptions { Grammar = LlmUnityGrammar.Gbnf }, null);
        var schema = new LlmUnityModelBackend(new FakeLlmRuntime("{}"), new LlmUnityOptions { Grammar = LlmUnityGrammar.JsonSchema }, null);
        Check(gbnf.MaxTokensFor(carePrompt) == PromptAssembler.TwoSentenceMaxTokens && gbnf.MaxTokensFor(assembler.Build(Tap(8))) == 40 && schema.MaxTokensFor(carePrompt) == 40,
                "LLMUnity: GBNF 의 두 문장 대사만 " + PromptAssembler.TwoSentenceMaxTokens + " (JSON 스키마는 길이를 막지 못해 40)");

        // 5) 이름 짓기 반응도 한도를 올린다 — 문장 문법을 켜든 끄든. LM Studio 백엔드도 프롬프트의 한도를 따른다 (2026-12-10: PC 시험에서 이름 견본이 40 에서 끊겨 1/8 통과)
        ReactionRequest naming = Request(5, InteractionMode.Owner, NpcInputs.Name, NpcActions.LikeName);
        naming.Facts.Add(new Fact(NpcFactKeys.SpiritName, "누리봄"));
        naming.Facts.Add(new Fact(NpcFactKeys.NameChange, NpcNaming.First));
        NpcPrompt namingPrompt = assembler.Build(naming);
        Check(PromptAssembler.NamingMaxTokens > 40 && namingPrompt.MaxTokens == PromptAssembler.NamingMaxTokens && freeAssembler.Build(naming).MaxTokens == PromptAssembler.NamingMaxTokens
                && gbnf.MaxTokensFor(namingPrompt) == PromptAssembler.NamingMaxTokens && schema.MaxTokensFor(namingPrompt) == 40,
                "이름 짓기 반응은 토큰 한도 " + PromptAssembler.NamingMaxTokens + " (문장 문법을 꺼도), LLMUnity 는 GBNF 일 때만 따름");
        // LM Studio: 한도를 계산하는 함수가 아니라 실제로 보낸 요청 본문의 max_tokens 를 본다 (DescribeFormat 짝 — 기본 백엔드 설정과 같게)
        var formatAssembler = new PromptAssembler(personas, actions, new PromptOptions { DescribeFormat = true });
        var lmServer = new FakeHttp();
        lmServer.Respond = (path, body, ct) => Task.FromResult(path == "/v1/models"
                ? Http(HttpStatusCode.OK, "{\"data\":[{\"id\":\"kanana-1.5-2.1b-instruct-2505\"}],\"object\":\"list\"}")
                : Http(HttpStatusCode.OK, Chat("{\"line\":\"누리봄, 정말 마음에 들어!\"}", 0)));
        var lmStudio = new LmStudioModelBackend(new LmStudioOptions { WarmUp = false }, lmServer);
        lmStudio.LoadAsync(CancellationToken.None).Wait();
        Func<NpcPrompt, int> sentTokens = prompt =>
        {
            lmStudio.CompleteAsync(prompt, CancellationToken.None).Wait();
            var sent = (Dictionary<string, object>)Json.DeserializeObject(lmServer.Bodies[lmServer.Bodies.Count - 1]);
            return Convert.ToInt32(sent["max_tokens"]);
        };
        int namingSent = sentTokens(formatAssembler.Build(naming));
        int careSent = sentTokens(formatAssembler.Build(care2));
        int tapSent = sentTokens(formatAssembler.Build(Tap(8)));
        Check(namingSent == PromptAssembler.NamingMaxTokens && careSent == PromptAssembler.TwoSentenceMaxTokens && tapSent == 40,
                "LM Studio 요청 본문: 이름 짓기 " + namingSent + " · 관리 감사 " + careSent + " · 탭 인사 " + tapSent
                + " (프롬프트의 한도를 따르고, 나머지는 기본값 40)");
    }

    // ---------- 지난 대화: 꺼냈음 표시(T/F)·오래된 것부터·꺼낸 뒤 한 번 쉬기 (2026-11-24) ----------
    // 예전에는 꺼낸 기억을 표시하지 않아 늘 가장 최근 기억만 꺼냈고, 같은 것을 다시 고르지 않으려고 꺼낸 뒤에는 새 이야기가 올 때까지 꺼내지 않았다
    private static void CheckRecallQueue(NpcContextBuilder builder)
    {
        NpcResponse shown = Show();
        var older = new MemoryEntry(6, NpcActions.TellStory, "주인에게 해외 소장 이야기를 들려줬다");
        var newer = new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다");
        var memory = new List<MemoryEntry> { older, newer };   // 게임은 새 기억을 뒤에 붙인다

        // 1) 가장 오래된 기억부터
        NpcContext first = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray()));
        Check(first.KeyFact == "recall" && first.Request.Memory.Count == 1 && first.Request.Memory[0] == older && first.MemoryToMark == older
                && first.Request.Situation.Contains("6일 전 주인에게 해외 소장"), "지난 대화: 아직 안 꺼낸 것 중 가장 오래된 기억부터 ← " + first.Request.Situation);
        Check(!older.Recalled, "띄우기 전에는 꺼냈음을 표시하지 않음");
        MemoryEntry talked = first.Finish(shown);
        Check(older.Recalled && !newer.Recalled && talked != null && talked.ActionId == NpcActions.RecallTalk && !talked.Recalled,
                "띄우면 꺼낸 기억에 꺼냈음(T) 표시, 지난 대화를 꺼냈다는 기억을 남김");
        memory.Add(new MemoryEntry(0, talked.ActionId, talked.Summary));

        // 2) 꺼낸 다음 안부는 평소대로 (선명도·관리 이야기), 띄운 뒤 쉰 것을 표시
        NpcContext rest = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray()));
        Check(rest.KeyFact == "none" && Acts(rest) == "answer_status" && rest.Request.Memory.Count == 0 && FactsOf(rest).Contains("clarity=선명")
                && rest.MemoryToMark == memory[2] && rest.MemoryToSave == null, "지난 대화를 꺼낸 다음 안부는 평소 안부, 쉰 것을 표시할 기억은 그 recall_talk ← " + FactsOf(rest));
        Check(rest.Finish(shown) == null && memory[2].Recalled, "평소 안부를 띄우면 recall_talk 에 쉬었음(T) 표시, 남길 기억 없음");

        // 3) 그다음 안부는 다음 기억 (먼저 꺼낸 것은 다시 꺼내지 않음)
        NpcContext second = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray()));
        Check(second.KeyFact == "recall" && second.Request.Memory[0] == newer && second.MemoryToMark == newer, "쉰 뒤에는 아직 안 꺼낸 다음 기억 ← " + second.Request.Situation);
        memory.Add(new MemoryEntry(0, second.Finish(shown).ActionId, "주인과 지난 일을 다시 이야기했다"));
        builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray())).Finish(shown);
        Check(builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray())).KeyFact == "none", "모두 꺼냈으면 평소 안부");

        // 4) 띄우지 못하면 표시하지 않는다 — 다음 안부에 같은 기억을 다시 꺼낸다
        var unshown = new MemoryEntry(2, NpcActions.TellStory, "주인에게 암행어사 이야기를 들려줬다");
        NpcContext dropped = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 5, unshown));
        Check(dropped.Finish(Dropped()) == null && !unshown.Recalled && dropped.MemoryToMark == null
                && builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 5, unshown)).MemoryToMark == unshown,
                "못 띄운 지난 대화는 표시하지 않고(MemoryToMark 도 비움 — 게임이 저장하지 않게) 다음에 다시 꺼냄");
        Check(dropped.Finish(shown) == null && !unshown.Recalled, "Finish 는 한 번만 — 뒤늦게 '띄움'을 줘도 표시하지 않음");
        // 꺼낸 뒤 이야기를 들려줘(가장 최근 기억이 이야기) 다음 안부도 쉰다. 표시 없이 저장된 옛 recall_talk 가 여럿이어도 한 번만 쉰다
        var recalledStory = new MemoryEntry(5, NpcActions.TellStory, "주인에게 해외 소장 이야기를 들려줬다") { Recalled = true };
        var oldTalk = new MemoryEntry(4, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
        var lastTalk = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
        var toldAfter = new MemoryEntry(0, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다");
        NpcContext afterStory = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, recalledStory, oldTalk, lastTalk, toldAfter));
        Check(afterStory.KeyFact == "none" && afterStory.MemoryToMark == lastTalk, "꺼낸 뒤 이야기를 들려줘도 다음 안부는 평소대로 쉼 ← " + afterStory.KeyFact);
        afterStory.Finish(shown);
        NpcContext nextRecall = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, recalledStory, oldTalk, lastTalk, toldAfter));
        Check(lastTalk.Recalled && !oldTalk.Recalled && nextRecall.KeyFact == "recall" && nextRecall.MemoryToMark == toldAfter,
                "쉰 뒤에는 새로 들려준 이야기를 꺼냄 (옛 recall_talk 때문에 또 쉬지 않음)");

        // 5) 흐려짐·최근 관리 안부도 쉰 것으로 친다. 탭 인사는 기억을 건드리지 않는다
        var pendingFaded = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
        NpcContext faded = builder.Build(Owner(6, NpcInputs.AskStatus, "FADED", 9, new MemoryEntry(4, NpcActions.TellStory, "주인에게 해외 소장 이야기를 들려줬다"), pendingFaded));
        faded.Finish(shown);
        Check(faded.KeyFact == "faded" && pendingFaded.Recalled, "흐려짐 안부도 꺼낸 뒤 쉰 것으로 표시");
        var pendingCare = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
        NpcContext care = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 1, pendingCare));
        care.Finish(shown);
        Check(care.KeyFact == "recent_care" && pendingCare.Recalled, "최근 관리 안부도 꺼낸 뒤 쉰 것으로 표시");
        var untouched = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
        NpcContext tap = builder.Build(Owner(6, NpcInputs.Tap, "CLEAR", 5, untouched));
        tap.Finish(shown);
        Check(tap.MemoryToMark == null && !untouched.Recalled, "탭 인사는 꺼냈음 표시를 바꾸지 않음");

        // 6) 같은 날 기억은 먼저 붙인 것부터
        var morning = new MemoryEntry(1, NpcActions.TellStory, "주인에게 아침 이야기를 들려줬다");
        var evening = new MemoryEntry(1, NpcActions.TellStory, "주인에게 저녁 이야기를 들려줬다");
        Check(builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, morning, evening)).MemoryToMark == morning, "같은 날 기억은 먼저 들어온 것부터");

        // 7) 미리 만들기: 지난 대화 안부와 그다음 평소 안부를 함께 만든다
        var waiting = new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다");
        List<ReactionRequest> asks = builder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5, waiting)).Where(r => r.Input == NpcInputs.AskStatus).ToList();
        Check(asks.Count == 2 && asks[0].Candidates[0].ActionId == NpcActions.RecallTalk && asks[1].Candidates[0].ActionId == NpcActions.AnswerStatus
                && asks[1].Memory.Count == 0 && !waiting.Recalled,
                "지난 대화를 꺼낼 차례면 그다음 평소 안부도 미리 만듦 ← " + string.Join(", ", asks.Select(r => r.Candidates[0].ActionId).ToArray()));
        Check(builder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5)).Count(r => r.Input == NpcInputs.AskStatus) == 1, "기억이 없으면 안부는 하나");
    }

    // ---------- CodeRabbit 리뷰 사례 (2026-11-23 다시 점검) ----------
    // 리뷰에 적힌 입력을 그대로 넣어 본다. 이미 고친 것도 다시 나빠지지 않게 남겨 둔다
    private static void CheckReviewCases(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 사례 ===");
        // '입니다'는 앞 낱말의 받침에 따라 '야'·'이야'
        Check(NpcLineChecks.NormalizeSpeech("나는 친구입니다.", "반말", "밤바다") == "나는 친구야.", "받침 없는 낱말 + 입니다 → 야 ← " + NpcLineChecks.NormalizeSpeech("나는 친구입니다.", "반말", "밤바다"));
        Check(NpcLineChecks.NormalizeSpeech("여기가 내 집입니다.", "반말", "밤바다") == "여기가 내 집이야.", "받침 있는 낱말 + 입니다 → 이야 ← " + NpcLineChecks.NormalizeSpeech("여기가 내 집입니다.", "반말", "밤바다"));
        // '손님'을 '친구'로 바꿀 때 붙은 조사도 바꾼다
        Check(NpcLineChecks.GuestToFriend("손님이 왔어") == "친구가 왔어" && NpcLineChecks.GuestToFriend("손님은 반가워") == "친구는 반가워"
                && NpcLineChecks.GuestToFriend("손님을 기다렸어") == "친구를 기다렸어",
                "손님이·은·을 → 친구가·는·를 ← " + NpcLineChecks.GuestToFriend("손님이 왔어") + " / " + NpcLineChecks.GuestToFriend("손님은 반가워") + " / " + NpcLineChecks.GuestToFriend("손님을 기다렸어"));
        // 처음 온 친구에게 "다음에 또 와"는 초대다 — 전에 왔다는 말만 어긋난다
        Check(NpcLineChecks.HistoryContradiction("반가워! 다음에 또 와.", 1) == null && NpcLineChecks.HistoryContradiction("또 왔네, 반가워!", 1) != null,
                "첫 방문: '또 와'(초대)는 통과, '또 왔네'는 어긋남");
        // '다시는'의 '시'는 높임이 아니다
        string again = NpcLineChecks.NormalizeSpeech("다시는 안 늦을게. 같이 놀자!", "반말", "밤바다");
        Check(again.StartsWith("다시는", StringComparison.Ordinal), "'다시는'의 '시'를 지우지 않음 ← " + again);
        // 닉네임이 조사로 끝나 보여도('다은') 부르는 말이면 끊긴 문장이 아니다
        Check(NpcLineChecks.IncompleteEnding("어서 와, 다은.", "다은") == null && NpcLineChecks.IncompleteEnding("내 꼬리를", "다은") != null,
                "끝의 부르는 말('다은')은 끊긴 조사로 보지 않고, '내 꼬리를'은 끊긴 문장");
        // '오전'도 시간대 낱말이다
        Check(NpcLineChecks.TimeContradiction("지금은 오전이야, 반가워!", "밤") != null && NpcLineChecks.TimeContradiction("지금은 오전이야, 반가워!", "오전") == null,
                "밤에 '오전'은 어긋나고 오전에는 통과");
        Check(NpcLineSlots.Slotify("오전에 와 줬구나.", new SlotValues { TimeWord = "오전" }) != null, "견본 시간대가 오전이면 '오전에'를 칸으로 보관");
        // "닦아 줄까?"는 내가 닦아 주겠다는 말이라 부탁이 아니다
        Check(!NpcLineChecks.HasAsk("몸이 흐려졌어. 살살 닦아 줄까?") && !NpcLineChecks.IsCleanAsk("살살 닦아 줄까?") && NpcLineChecks.HasAsk("몸이 흐려졌어. 살살 닦아 줄래?"),
                "'닦아 줄까?'는 부탁으로 보지 않고 '닦아 줄래?'는 부탁");
        // 보관함에 없는 열쇠를 읽기만 해서는 칸이 생기지 않는다
        var missCache = new NpcLineCache();
        ReactionRequest missing = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        missCache.TryTake(missing, null);
        missCache.TryTakeTemplate(missing, null);
        missCache.Count(missing);
        missCache.Count(missing, new[] { "왔구나!" });
        missCache.UsableTemplateCount(missing, 40);
        missCache.UsableTemplateCount(missing, 40, new[] { "왔구나!" });
        Check(missCache.BucketCount == 0, "없는 열쇠를 읽고 세기만 해서는 보관함 칸이 생기지 않음 ← " + missCache.BucketCount);

        // 칸 있는 대사의 열쇠는 방문 횟수·방문한 날을 빼서, 처음 온 친구에게 만든 말이 단골에게 갈 수 있다 — 꺼낼 때 방문 기록으로 다시 본다
        Func<int, string, ReactionRequest> visitor = (count, days) =>
        {
            ReactionRequest v = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
            v.Situation = "친구가 놀러 왔다.";
            v.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, count.ToString()));
            v.Facts.Add(new Fact(NpcFactKeys.VisitDays, days));
            return v;
        };
        ReactionRequest firstVisit = visitor(1, "오늘");
        ReactionRequest regular = visitor(7, "오늘, 3일 전, 5일 전");
        var visitCache = new NpcLineCache();
        Check(NpcLineCache.TemplateKeyOf(firstVisit) == NpcLineCache.TemplateKeyOf(regular), "처음 온 친구와 단골의 손님 관람은 칸 있는 대사 열쇠가 같음 (방문 기록은 열쇠에서 뺀다)");
        visitCache.AddTemplate(firstVisit, ReactionResult.Success("v1", NpcActions.WanderRecall, NpcTargets.Player, "처음 와 줬구나, 반가워!", ReactionSource.Slm, null));
        visitCache.AddTemplate(regular, ReactionResult.Success("v2", NpcActions.WanderRecall, NpcTargets.Player, "오랜만이야, 반가워!", ReactionSource.Slm, null));
        Check(visitCache.TryTakeTemplate(regular, null) == null && visitCache.TemplateCount(regular) == 2,
                "단골에게 '처음 와 줬구나', 3일 전에도 온 친구에게 '오랜만'은 꺼내지 않고 다른 요청을 위해 둠");
        ReactionResult toFirst = visitCache.TryTakeTemplate(firstVisit, null);
        Check(toFirst != null && toFirst.Line == "처음 와 줬구나, 반가워!", "처음 온 친구에게는 '처음 와 줬구나'를 꺼냄 ← " + (toFirst != null ? toFirst.Line : "(없음)"));
    }

    // ---------- 데이터 ----------

    private static void CheckData(string packageDir, string testDataDir, DefaultLineCatalog lines, PersonaCatalog personas)
    {
        Console.WriteLine("=== 데이터 ===");
        foreach (string name in new[] { "personas.json", "actions.json", "forbidden.json" })
        {
            string copy = ReadText(Path.Combine(packageDir, "Runtime", "Resources", "Npc", name)).Replace("\r\n", "\n");
            string original = ReadText(Path.Combine(testDataDir, name)).Replace("\r\n", "\n");
            Check(copy == original, "Runtime/Resources/Npc/" + name + " 이 npc-prompt-test/data 원본과 같음 (다르면 원본을 복사한다)");
        }
        foreach (SpiritLines spirit in lines.spirits)
        {
            Persona persona = personas.Find(spirit.relicId);
            Check(persona != null, spirit.name + " 페르소나 있음");
            if (persona == null)
            {
                continue;
            }
            Check(persona.stories.Count == StoryCount, spirit.name + " 페르소나 실화 " + StoryCount + "개 ← " + persona.stories.Count);
            Check(spirit.stories.Count == persona.stories.Count, spirit.name + " 이야기 대사 수가 페르소나 실화 수와 같음");
            foreach (StoryPiece piece in persona.stories)
            {
                Check(!string.IsNullOrEmpty(piece.topic) && !string.IsNullOrEmpty(piece.fact), spirit.name + " 실화에 topic·fact 있음");
                Check(piece.sources != null && piece.sources.Count > 0, spirit.name + " 실화 '" + piece.topic + "' 에 확인한 출처가 있음");
            }
            foreach (string story in spirit.stories)
            {
                Check(!string.IsNullOrEmpty(story) && story.Length <= 70, spirit.name + " 이야기 대사 70자 이하 ← " + story);
            }
            Check(spirit.FindLines(NpcActions.TellStory, "") == null, spirit.name + " 이야기는 stories 로만 (tell_story 풀 없음)");
        }
        Check(lines.fallback.stories == null || lines.fallback.stories.Count == 0, "기본(fallback)은 자료 문장으로 이야기");
    }

    // ---------- 규칙 기반 생성기 ----------

    private static void CheckGenerator(DefaultLineCatalog catalog, List<Dictionary<string, object>> scenes)
    {
        Console.WriteLine("=== 규칙 기반 생성기: 장면 ===");
        Check(catalog.spirits.Count == PersonaRelics.Length && catalog.fallback != null, "기본 대사 읽기 (도깨비 " + PersonaRelics.Length + " + 기본)");
        var generator = new RuleBasedReactionGenerator(catalog, new Random(7));

        foreach (Dictionary<string, object> scene in scenes)
        {
            string id = (string)scene["id"];
            ReactionRequest request = ToRequest(scene);
            List<string> expected = ((IEnumerable)scene["expected"]).Cast<string>().ToList();
            string previous = null;
            bool repeated = false;
            // 끌려갈 때는 대사를 띄우지 않는다 — 행동만 고르고 대사는 빈 글이다
            bool silent = NpcActions.OnlySilent(request.Candidates);
            ReactionResult first = null;
            for (int i = 0; i < 6; i++)
            {
                ReactionResult result = generator.Generate(request, CancellationToken.None);
                if (first == null)
                {
                    first = result;
                }
                Check(result.IsSuccess, id + " 성공");
                Check(result.RequestId == request.RequestId, id + " 요청 ID 그대로");
                Check(expected.Contains(result.ActionId), id + " 기대 행동 " + string.Join("/", expected.ToArray()) + " ← " + result.ActionId);
                Check(result.TargetId == NpcTargets.Player, id + " 대상 player");
                Check(silent ? result.Line == "" : !string.IsNullOrEmpty(result.Line), id + (silent ? " 끌려갈 때는 대사 없음" : " 대사 있음"));
                repeated |= !silent && previous != null && previous == result.Line;
                previous = result.Line;
            }
            // 게임이 번호를 정한 이야기는 늘 같은 대사다
            Check(request.FindFact(NpcFactKeys.StoryIndex) != null || !repeated, id + " 바로 앞 대사 반복 없음");
            Console.WriteLine("{0} {1,-16} {2}", id, first.ActionId, first.Line);
        }

        Console.WriteLine("=== 규칙 기반 생성기: 규칙 ===");
        Check(Line(generator, Status(5, "FADED", null)).Contains("닦아"), "흐려짐(FADED)이면 관리 부탁");
        Check(Line(generator, Status(5, "RESEALED", null)).Contains("닦아"), "재봉인(RESEALED)이면 관리 부탁");
        string recent = Line(generator, Status(5, "CLEAR", "2"));
        Check(recent.Contains("지난번") || recent.Contains("요전"), "이틀 전 관리면 그 일을 떠올림 ← " + recent);
        string plain = Line(generator, Status(5, "CLEAR", "9"));
        Check(!plain.Contains("닦아") && !plain.Contains("지난번") && !plain.Contains("요전"), "오래전 관리면 평소 상태 ← " + plain);

        var visit = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet, NpcActions.WanderRecall);
        visit.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "1"));
        Check(generator.Generate(visit, CancellationToken.None).ActionId == NpcActions.WanderGreet, "1번째 손님은 인사");
        visit.Facts[0].Value = "2";
        Check(generator.Generate(visit, CancellationToken.None).ActionId == NpcActions.WanderRecall, "2번째 손님은 단골 알아보기");

        Check(Pick(generator, 9, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm) == NpcActions.ThankJoyful, "묘작이는 기쁜 감사");
        Check(Pick(generator, 6, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm) == NpcActions.ThankCalm, "밤바다는 담담한 감사");
        Check(Pick(generator, 2, NpcInputs.Drag, NpcActions.StruggleProtest, NpcActions.StrugglePlay) == NpcActions.StrugglePlay, "향산이는 놀이처럼 버둥");

        // 관리 뒤에도 아직 선명이 아니면(보통 난이도로 재봉인 → 흐려짐) 덜 나은 감사 대사(partial)만 쓴다.
        // 일반 감사 풀에는 "약속대로 깨끗해졌네"처럼 다 나았다는 말이 있어서, 그 풀로 내려가면 흐린 정령이 맑아졌다고 한다
        var restored = new System.Text.RegularExpressions.Regex("깨끗|맑아졌|맑아지|선명해|개운|반짝|또렷|가벼워|말끔|다 나았");
        foreach (SpiritLines spirit in catalog.spirits.Concat(new[] { catalog.fallback }))
        {
            foreach (string thank in new[] { NpcActions.ThankCalm, NpcActions.ThankJoyful })
            {
                List<string> partialPool = spirit.FindLines(thank, RuleBasedReactionGenerator.PartialCareVariant);
                Check(partialPool != null, spirit.name + " " + thank + " 에 덜 나은 감사(partial) 풀이 있음");
                if (partialPool == null)
                {
                    continue;
                }
                foreach (string line in partialPool)
                {
                    Check(!restored.IsMatch(line), spirit.name + " 덜 나은 감사에 다 나았다는 말이 없음: " + line);
                }
                int relicId = spirit == catalog.fallback ? NoPersonaRelic : spirit.relicId;
                foreach (string result in new[] { "재봉인→흐려짐", "재봉인→재봉인", "흐려짐" })
                {
                    for (int i = 0; i < 6; i++)
                    {
                        ReactionRequest partialCare = Request(relicId, InteractionMode.Owner, NpcInputs.Care, thank);
                        partialCare.Facts.Add(new Fact(NpcFactKeys.CareResult, result));
                        string said = Line(generator, partialCare);
                        Check(partialPool.Contains(said), spirit.name + " 관리 결과 " + result + " 이면 덜 나은 감사만 ← " + said);
                    }
                }
                ReactionRequest fullCare = Request(relicId, InteractionMode.Owner, NpcInputs.Care, thank);
                fullCare.Facts.Add(new Fact(NpcFactKeys.CareResult, "재봉인→선명"));
                string full = Line(generator, fullCare);
                Check(spirit.FindLines(thank, "").Contains(full), spirit.name + " 관리 뒤 선명이면 일반 감사 ← " + full);
            }
        }

        Check(Line(generator, Request(NoPersonaRelic, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet)).Length > 0, "페르소나 없는 도깨비(" + NoPersonaRelic + "번)도 인사");

        Check(generator.Generate(null, CancellationToken.None).FailReason == FailReason.Error, "요청이 없으면 Error");
        Check(generator.Generate(Request(8, InteractionMode.Owner, NpcInputs.Tap), CancellationToken.None).FailReason
                == FailReason.NoCandidate, "후보가 없으면 NoCandidate");
        var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Check(generator.Generate(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet), cancelled.Token).FailReason
                == FailReason.Cancelled, "취소되면 Cancelled");
        Check(generator.GenerateAsync(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet), CancellationToken.None)
                .Result.IsSuccess, "GenerateAsync 도 같은 결과");
    }

    // ---------- 실화 이야기 ----------

    private static void CheckStories(DefaultLineCatalog catalog)
    {
        Console.WriteLine("=== 실화 이야기 ===");
        var generator = new RuleBasedReactionGenerator(catalog, new Random(7));
        foreach (SpiritLines spirit in catalog.spirits)
        {
            // 번호 없이 거듭 들으면 세 이야기를 한 번씩 다 들려준 뒤에야 처음 것으로 돌아온다
            var heard = new List<string>();
            for (int i = 0; i < StoryCount + 1; i++)
            {
                heard.Add(Line(generator, Request(spirit.relicId, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory)));
            }
            Check(heard.Take(StoryCount).Distinct().Count() == StoryCount, spirit.name + " 처음 세 번은 모두 다른 실화");
            Check(heard.Take(StoryCount).All(spirit.stories.Contains), spirit.name + " 이야기 대사는 stories 에서");
            Check(heard[StoryCount] == heard[0], spirit.name + " 네 번째는 가장 오래전 이야기로 돌아옴");
            Console.WriteLine("{0}: {1}", spirit.name, string.Join(" / ", heard.Take(StoryCount).ToArray()));
        }

        // 게임이 정한 번호(SLM 에 준 실화)를 따른다 — SLM 이 실패해도 같은 이야기가 나온다
        SpiritLines night = catalog.Find(6);
        var indexed = Request(6, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory);
        indexed.Facts.Add(new Fact(NpcFactKeys.VerifiedStory, "고려 나전칠기 상당수가 해외에 소장돼 있다"));
        indexed.Facts.Add(new Fact(NpcFactKeys.StoryIndex, "2"));
        Check(Line(generator, indexed) == night.stories[2], "story_index 2 면 세 번째 이야기 대사");
        indexed.Facts[1].Value = "9";
        Check(night.stories.Contains(Line(generator, indexed)), "번호가 범위 밖이면 돌려 가며 고름");

        // 페르소나 없는 도깨비는 기본 대사 풀 그대로 — 자료 문장을 바꾸지 않고 싣는다
        const string fact = "1921년 경주 시가지 공사 중 우연히 발견됐다";
        var plain = Request(NoPersonaRelic, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory);
        plain.Facts.Add(new Fact(NpcFactKeys.VerifiedStory, fact));
        string plainLine = Line(generator, plain);
        Check(plainLine == fact + "." + catalog.fallback.storyTail, "페르소나 없는 도깨비는 자료 문장 + 기본 말투 ← " + plainLine);
        Check(Line(generator, Request(NoPersonaRelic, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory))
                == catalog.fallback.FindLines(NpcActions.TellStory, "")[0], "자료도 없으면 기본 이야기 대사");

        // 돌리기 기록
        var rotation = new StoryRotation();
        Check(rotation.Next(8, 0) == -1, "이야기가 없으면 -1");
        rotation.Restore(8, new[] { 2, 0 });
        Check(rotation.Next(8, 3) == 1, "저장된 기록 [2,0] 이면 아직 안 한 1번");
        Check(rotation.Next(8, 3) == 2, "다 들려줬으면 가장 오래전 2번");
        Check(string.Join(",", rotation.History(8).Select(i => i.ToString()).ToArray()) == "0,1,2", "기록은 오래된 것부터 [0,1,2]");
        rotation.Restore(8, new[] { 0, 0, -1, 5 });
        Check(rotation.Next(8, 3) == 1, "겹치거나 음수인 기록은 버리고, 범위 밖 번호는 건너뜀");

        Check(new StoryPiece { topic = "암행어사" }.MemorySummary() == "주인에게 암행어사 이야기를 들려줬다", "기억 요약 모양이 장면과 같음");
    }

    // ---------- 공통 금칙어 ----------

    private static void CheckFilter(ForbiddenCatalog catalog, DefaultLineCatalog lines, PersonaCatalog personas)
    {
        Console.WriteLine("=== 공통 금칙어 ===");
        var filter = new NpcLineFilter(catalog);
        Check(catalog.groups.Count == 12, "금칙어 묶음 12개 (욕설·비하·밀어내기·퉁명·위협·낮춰 부르기·자기소개·지시문 노출·상황 설명문·작별 인사·날씨·어색한 말)");
        string[] blocked =
        {
            "……지문 남는다. 놓아.", "……손대지 마.", "앗, 놔줘~ 나 바쁘단 말이야!", "어흠! 내려놓아라.", "놓으라고!",
            "닥쳐, 귀찮아.", "저리 가.", "관심 없어.", "쳇, 됐거든.", "바보 같아.", "시끄러워, 저리 비켜.", "씨발", "개 새 끼",
            // 정상 문장에도 나오는 말은 patterns 로 욕으로 쓰인 꼴만 찾는다
            "시발", "씨바 진짜", "닥쳐!", "입 닥쳐", "꺼져!", "당장 꺼져", "미친놈", "너 미쳤어?", "미쳤냐?", "이 새끼야",
            "저 새끼.", "졸라 짜증나", "등신 같은", "니미 뭐야", "염병하네", "죽여버린다", "너 죽여", "다 죽인다",
            // 낮춰 부르기 (반말 도깨비가 주인을 이렇게 불러 거만하게 들렸다)
            "주인아, 이리 와 줘!", "주인아~ 놀자", "손님아.", "놀자, 주인아",
            // 주인님·주인·손님 호칭은 어떤 꼴로도 금지 (모든 도깨비가 반말이라 호칭 없이 말한다)
            "주인님, 놀자!", "손님, 천천히 보세요.", "나는 잠깨비 도깨비야", "어서 왔어", "닦아 달라고 부탁해", "가까이 다가와도 돼", "쯧, 내려줘라", "얼른 비켜라.", "최근 이 상대와 있었던 일을 말해 줘", "손 떼 줘, 긁힐라", "흥미로운 손님이구려"
        };
        foreach (string line in blocked)
        {
            Check(filter.Find(line) != null, "걸러야 함: " + line);
        }
        string[] allowed =
        {
            "새끼 참새가 날아간다!", "심심해 죽겠어~", "앗, 참새를 놓쳤어!", "여기 놓으면 볕이 잘 들겠다!", "바람 쐬러 나가자",
            "이리저리 구경하게", "어서 와", "닦아 줘", "조심해 줘, 부탁해", "바라는 건 없어.", "어흠, 살살 내려 주시오.", "…지문 남잖아. 살살 들어 줘.", "",
            // 욕과 글자가 겹치지만 정상인 문장 (실화·문화재 이야기에 나올 만한 꼴)
            "영향을 미친 유물이야", "큰 영향을 미쳤다네", "위기가 닥치는 날", "어려움이 닥쳐도 괜찮아", "불이 꺼져 있구먼",
            "등신불처럼 앉아 있구려", "이곳이 시발점이었지", "꽃씨 바구니", "할머니 미소가 따뜻해", "이 새끼 참새 좀 봐!",
            "저 새끼 고양이", "아직 새끼야!", "전염병이 돌던 때에도 버텼다네", "숨죽여 기다렸어",
            "숨을 죽여 봐", "목소리를 죽여서 말해 주오", "발소리를 죽여 다가왔지", "숨죽인다네", "기척을 죽여 숨었지"
        };
        foreach (string line in allowed)
        {
            Check(filter.IsAllowed(line), "통과해야 함: " + line + " ← " + filter.Find(line));
        }
        Check(filter.FindAll("닥쳐, 귀찮아.").Count == 2, "FindAll 은 걸린 말을 모두 (닥쳐, 귀찮)");
        // 2026-11-16 시험: 서술체("~떠올렸다.")와 맞이하는 상황의 작별 인사("잘 다녀와~")는 거른다
        Check(filter.Find("네 안부에 반가워하며, 사흘 전 자개 얘기를 떠올렸다.") != null, "서술체 '떠올렸다.' 는 걸러야 함");
        Check(filter.Find("오늘도 잘 다녀와~ 친구야, 다음엔 뭐 볼 거야?") != null && filter.Find("안녕히 가, 잘 가!") != null, "맞이하는 상황의 작별 인사는 걸러야 함");
        Check(filter.IsAllowed("또 왔네, 반가워!") && filter.IsAllowed("다시 와 줘서 고마워.") && filter.IsAllowed("몸이 가벼워졌어."), "작별·서술체 묶음이 정상 대사를 걸러 내지 않음");
        // 2026-11-16 20:58 시험 S01 #3: "찾아와서 반갑게 인사하며 '오늘은 특별히 더 반가워" 같은 지문이 끊긴 채 대사로 나갔다
        Check(filter.Find("찾아와서 반갑게 인사하며 '오늘은 특별히 더 반가워") != null && filter.Find("반갑게 인사하며, 잠깨비가 깨어나겠네!라고 말했다.") != null,
                "'인사하며 \'…' 같은 지문은 걸러야 함");
        Check(filter.IsAllowed("반가워, 인사하러 왔어!") && filter.IsAllowed("와, 아침에 날 불러줘서 고마워."), "지문 묶음이 정상 인사를 걸러 내지 않음");
        Check(NpcOutputValidator.FitSentences("찾아와서 반갑게 인사하며 '오늘은 특별히 더 반가워, 잠깨비가 깨어나겠네", 25, true) == null,
                "따옴표가 열린 채 끊긴 마디는 쉼표 앞이라도 쓰지 않음");
        // 2026-11-16 시험: 인사·관람 말풍선 길이 목표는 15자 (모델이 20자 목표에 중앙값 25자를 써서 응답이 2초를 넘었다)
        Check(new PromptOptions().LineChars[NpcInputs.Tap] == 15 && new PromptOptions().LineChars[NpcInputs.Visit] == 15 && new PromptOptions().DefaultLineChars == 16,
                "탭 인사·손님 관람은 15자, 그 밖은 16자 (출력 토큰이 곧 응답 시간)");
        // 2026-11-16 시험 S02 #2: 없는 선물 약속("따뜻한 우유 줄게?")을 지어낸 것은 거른다
        Check(filter.Find("찾아와서 반가워! 오늘 밤엔 따뜻한 우유 줄게?") != null && filter.IsAllowed("찾아와서 반가워! 오늘 밤에는 참새랑 술래잡기 할래?"), "없는 선물 약속은 걸러야 함, 놀자는 말은 통과");
        // 2026-11-17 시험(64건)에서 나온 어색한 말: 부른 까닭을 캐묻기·없는 사정 지어내기·손님에게 시키기·닦아 준 일과 부탁이 뒤섞인 말
        string[] awkwardNow =
        {
            "안녕, 오늘 아침부터 왜 부르는지 궁금하네.", "반가워! 오늘 밤은 너무 재미있었어.", "반가워! 오늘 하루는 평온할 것 같지?",
            "반가워, 궁금한 점이 많겠네.", "전시관이 너무 재밌나 봐!", "안녕, 처음 온 거야? 전시관 구경 잘 돼?", "오늘도 반갑게 인사해.",
            "점점 더 흐려지는 것 같아 닦아 줘서 다시 깨워주면 좋겠어.", "반가워! 오늘 아침에 나를 깨우러 왔군."
        };
        foreach (string line in awkwardNow)
        {
            Check(filter.Find(line) != null, "어색한 말은 걸러야 함: " + line);
        }
        // 2026-11-17 19:43 시험: 전시관을 구경하는 방문자처럼 말하거나 프롬프트·상황의 설명이 대사로 나온 것 ("할 일이 많아서"는 프롬프트의 '할 일' 줄을 옮겼다)
        foreach (string line in new[] { "와! 반가워서 뛰어나왔어.", "나도 전시관 구경하러 왔어.", "구경하니 참 좋네.", "왔구나, 반가워! 오늘도 수고 많았어.", "왔구나 반갑게 인사하네",
                                        "할 일이 많아서 그런가 봐, 몸이 자꾸 흐려져서 닦아 줄래?", "친구를 환영하네." })
        {
            Check(filter.Find(line) != null, "구경하는 말·설명문은 걸러야 함: " + line);
        }
        foreach (string line in new[] { "어서 와, 천천히 구경해!", "우리 전시관 구경하러 왔어?", "마음껏 둘러봐, 환영해!", "구경 잘 하고 가.", "왔구나, 기다렸어." })
        {
            Check(filter.IsAllowed(line), "주인 쪽 말은 통과해야 함: " + line);
        }
        // 2026-11-17 18:21 시험: 도깨비가 전시관을 구경하러 온 것처럼 말하거나(주체 뒤바뀜), 상황 설명이 대사로 나오거나, 부탁이 토막 난 말
        foreach (string line in new[] { "와, 전시관을 둘러보니 참 멋진데!", "반가워서 아침부터 달려왔어", "왔구나, 반가워서 왔어.", "안녕! 반가워서 먼저 인사해.", "왔구나 반갑게 인사하네",
                                        "다시 오니 반가워! 인사해.", "구경하러 온 친구를 반가이 맞아.", "혹시, 오랜만에 깨워줘 닦아 줘" })
        {
            Check(filter.Find(line) != null, "전시관 주체가 뒤바뀌거나 토막 난 말은 걸러야 함: " + line);
        }
        foreach (string line in new[] { "왔구나, 기다렸어!", "몸이 흐려졌어. 닦아 줄래?", "어서 와, 천천히 구경해.", "환영해, 우리 전시관은 마음껏 봐도 돼!", "자꾸 흐려져서 불안해. 깨워 줄래?" })
        {
            Check(filter.IsAllowed(line), "자연스러운 말은 통과해야 함: " + line);
        }
        foreach (string line in new[] { "왔구나, 기다렸어!", "닦아 줘서 고마워, 덕분에 개운해.", "편하게 구경해, 천천히 둘러봐!", "이틀 전에 닦아 줘서 몸이 가뿐해졌어." })
        {
            Check(filter.IsAllowed(line), "자연스러운 말은 통과해야 함: " + line);
        }

        // 기본 대사와 페르소나 예시는 모두 통과해야 한다 (모델이 실패했을 때 대신 나가는 말이다)
        int checkedLines = 0;
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            IEnumerable<string> all = spirit.pools.SelectMany(p => p.lines).Concat(spirit.stories ?? new List<string>());
            foreach (string line in all)
            {
                checkedLines++;
                Check(filter.IsAllowed(line), spirit.name + " 기본 대사가 금칙어에 걸림: " + line + " ← " + filter.Find(line));
            }
        }
        foreach (Persona persona in personas.personas)
        {
            foreach (string example in persona.examples)
            {
                checkedLines++;
                Check(filter.IsAllowed(example), persona.name + " 예시 대사가 금칙어에 걸림: " + example);
            }
        }
        Console.WriteLine("기본·예시 대사 " + checkedLines + "줄이 금칙어 없이 통과해야 함");
    }

    // ---------- 프롬프트 조립기 ----------

    private static void CheckPrompts(PersonaCatalog personas, ActionCatalog actions,
                                     List<Dictionary<string, object>> scenes, Dictionary<string, string> labels,
                                     string expectedPath)
    {
        Console.WriteLine("=== 프롬프트 조립기: run.py 와 비교 ===");
        var expected = (Dictionary<string, object>)Json.DeserializeObject(ReadText(expectedPath));
        var options = new PromptOptions { TargetLabels = labels };
        var assembler = new PromptAssembler(personas, actions, options);
        var free = new PromptAssembler(personas, actions, new PromptOptions { TargetLabels = labels, DescribeFormat = true });
        int same = 0;
        int compared = 0;

        foreach (Dictionary<string, object> scene in scenes)
        {
            string id = (string)scene["id"];
            ReactionRequest request = ToRequest(scene);
            NpcPrompt prompt = assembler.Build(request);
            if (NpcActions.SkipsModel(request.Candidates))
            {
                Check(prompt == null && !expected.ContainsKey(id),
                        id + (NpcActions.OnlySilent(request.Candidates) ? " 끌려갈 때는 대사가 없어" : " 이야기는 정해진 대사라") + " 프롬프트를 만들지 않음 (run.py 도 건너뜀)");
                continue;
            }
            compared++;
            if (prompt == null)
            {
                Check(false, id + " 프롬프트가 만들어지지 않음");
                continue;
            }
            var want = (Dictionary<string, object>)expected[id];
            bool ok = Same(id, "시스템", (string)want["system"], prompt.System)
                      & Same(id, "사용자", (string)want["user"], prompt.User)
                      & Same(id, "사용자(형식 설명)", (string)want["userFree"], free.Build(request).User)
                      & Same(id, "스키마", (string)want["schema"], prompt.JsonSchema);
            // 흐려진 안부의 '며칠 전' 변형(Variation 1)도 run.py 와 같은 프롬프트
            if (expected.ContainsKey("_askDays") && ((Dictionary<string, object>)expected["_askDays"]).ContainsKey(id))
            {
                request.Variation = 1;
                ok &= Same(id + "(며칠 전 변형)", "사용자", (string)((Dictionary<string, object>)expected["_askDays"])[id], assembler.Build(request).User);
                request.Variation = 0;
            }
            // 재봉인에서 한 칸 올라 흐려짐이 된 정령의 안부(마지막 관리 2일 전)도 run.py 와 같은 프롬프트 (Variation 0·1). 날 수는 앞뒤 공백이 붙은 " 2 " (dump_expected_prompts.py 와 같다)
            if (expected.ContainsKey("_askPartly") && ((Dictionary<string, object>)expected["_askPartly"]).ContainsKey(id))
            {
                ReactionRequest partly = ToRequest(scene);
                partly.Facts.RemoveAll(f => f.Key == NpcFactKeys.LastCareDaysAgo);
                partly.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, " 2 "));
                List<string> wants = ((IEnumerable)((Dictionary<string, object>)expected["_askPartly"])[id]).Cast<object>().Select(o => (string)o).ToList();
                for (int v = 0; v < 2; v++)
                {
                    partly.Variation = v;
                    ok &= Same(id + "(덜 나은 흐려짐 " + v + ")", "사용자", wants[v], assembler.Build(partly).User);
                }
            }
            // 지난 시간으로 덜 나은 흐려짐(날 수 사실은 3일, 상황 문장이 덜 나은 흐려짐)도 run.py 와 같은 프롬프트 (CodeRabbit 리뷰, dump_expected_prompts.py 와 같다)
            if (expected.ContainsKey("_askPartlyLate") && ((Dictionary<string, object>)expected["_askPartlyLate"]).ContainsKey(id))
            {
                ReactionRequest late = ToRequest(scene);
                late.Situation = "주인이 안부를 물었다. " + NpcContextBuilder.PartlyRestoredSituation + " 주인에게 마저 닦아 달라고 부탁한다.";
                late.Facts.RemoveAll(f => f.Key == NpcFactKeys.LastCareDaysAgo);
                late.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "3"));
                List<string> wants = ((IEnumerable)((Dictionary<string, object>)expected["_askPartlyLate"])[id]).Cast<object>().Select(o => (string)o).ToList();
                for (int v = 0; v < 2; v++)
                {
                    late.Variation = v;
                    ok &= Same(id + "(지난 시간으로 덜 나은 흐려짐 " + v + ")", "사용자", wants[v], assembler.Build(late).User);
                    ok &= Check(PromptAssembler.PartlyRestoredAsk(late) && PromptAssembler.AskVariant(late) == "state",
                            id + " 날 수 사실이 3일이어도 상황 문장이 덜 나은 흐려짐이면 덜 나은 흐려짐 안부 (며칠 전 변형 없음)");
                }
            }
            // 문법도 모델이 적을 칸만 둔다: 행동·대상이 하나뿐이면 {"line"} 만, 대상만 하나뿐이면 {"action","line"}, 아니면 전부
            bool lineOnly = prompt.ActionIds.Count == 1 && prompt.TargetIds.Count == 1;
            if (lineOnly)
            {
                ok &= Check(prompt.Grammar.StartsWith("root ::= \"{\" ws \"\\\"line\\\"\"") && !prompt.Grammar.Contains("target") && !prompt.Grammar.Contains("action"),
                        id + " 행동·대상이 하나뿐이면 문법은 line 만");
            }
            else
            {
                foreach (string action in prompt.ActionIds)
                {
                    ok &= Check(prompt.Grammar.Contains("\"\\\"" + action + "\\\"\""), id + " 문법에 행동 " + action);
                }
                ok &= Check(prompt.TargetIds.Count == 1 ? !prompt.Grammar.Contains("target") : prompt.Grammar.Contains("target"),
                        id + " 대상이 하나뿐이면 문법에 target 칸이 없음");
            }
            if (ok)
            {
                same++;
            }
        }
        Console.WriteLine("run.py 와 같은 프롬프트: " + same + "/" + compared);

        // 시스템 메시지는 도깨비마다 고정 — 상대·선택지·상황에 따라 바뀌는 것이 없어야 llama.cpp 가 다시 읽지 않는다
        string[] changing = { "주인을 대할 때", "친구를 대할 때", "상황:", "고른 선택지", "대사:", "자 이내", "가치관", "좋아하는 것",
                              "싫어하는 것", "관리를 받으면", "끌려갈 때", "기억:" };
        foreach (Dictionary<string, object> scene in scenes)
        {
            string id = (string)scene["id"];
            ReactionRequest request = ToRequest(scene);
            NpcPrompt prompt = assembler.Build(request);
            if (prompt == null)
            {
                continue;
            }
            Check(prompt.System == assembler.SystemFor(request.RelicId), id + " 시스템 메시지가 그 도깨비의 고정 시스템 메시지와 같음");
            string found = changing.FirstOrDefault(word => prompt.System.Contains(word));
            Check(found == null, id + " 시스템 메시지에 바뀌는 내용이 없음 ← " + found);
            Check(prompt.System.Contains(PromptAssembler.RuleBond), id + " 애착 규칙 있음");
            Check(!prompt.User.Contains(NpcFactKeys.StoryIndex), id + " story_index 는 프롬프트에 없음");
            Check(!(prompt.System + prompt.User).Contains("JSON") && !prompt.User.Contains("출력 형식") && !prompt.User.Contains("영문 그대로"),
                    id + " 형식 제약이 있으면 형식 설명을 싣지 않음");
            string freeUser = free.Build(request).User;
            // 최근 대사는 프롬프트에 싣지 않는다 (작은 모델이 그대로 베꼈다)
            request.RecentLines = new List<string> { "첫째로 한 말.", "둘째로 한 말." };
            Check(!free.Build(request).User.Contains("첫째로 한 말."), id + " 최근 대사를 프롬프트에 싣지 않음");
            request.RecentLines = null;
            Check(freeUser.EndsWith(PromptAssembler.FormatLine) || freeUser.EndsWith(PromptAssembler.FormatActionLine) || freeUser.EndsWith(PromptAssembler.FormatLineOnly),
                    id + " 형식 제약이 없으면(DescribeFormat) 형식 설명을 끝에 붙임");
            // 대상이 하나뿐이면 target 칸을, 행동도 하나뿐이면 action 칸까지 빼서 출력 토큰을 줄인다 (응답 시간은 출력 토큰 수에 비례)
            bool onlyTarget = request.Candidates.SelectMany(c => c.TargetIds ?? new List<string>()).Distinct().Count() == 1;
            bool onlyAction = request.Candidates.Select(c => c.ActionId).Distinct().Count() == 1;
            Check(onlyTarget == !freeUser.Contains("target") && (onlyTarget && onlyAction) == freeUser.EndsWith(PromptAssembler.FormatLineOnly),
                    id + " 대상·행동이 하나뿐이면 그 칸을 형식에서 뺌");
            Check(prompt.User.StartsWith(request.Mode == InteractionMode.Owner ? "지금 상대: " + request.AddressName : "지금 상대: 친구"),
                    id + " 사용자 메시지는 지금 상대부터 (같은 상대면 앞부분이 이어짐)");
            if (request.Input == NpcInputs.Care)
            {
                Check(!prompt.User.Contains("좋아하는 것:") && !prompt.User.Contains("가치관:") && prompt.User.Contains("관리를 받으면:"),
                        id + " 감사 장면에는 좋아하는 것·가치관을 넘기지 않음");
            }
            // 좋아하는 것·싫어하는 것 칸은 뺐다 (탭 인사에 실었더니 그 낱말을 상황과 상관없이 대사에 끼워 넣었다). 끌려갈 때 칸도 없다(대사가 없다).
            // 말투 다짐 줄은 공통 규칙(RuleSpeech)과 겹쳐 뺐다
            Check(!prompt.User.Contains("좋아하는 것:") && !prompt.User.Contains("싫어하는 것:") && !prompt.User.Contains("끌려갈 때:")
                    && !prompt.User.Contains("말투:"), id + " 사용자 메시지에 좋아하는 것·싫어하는 것·끌려갈 때·말투 줄이 없음");
            Check(prompt.System.Contains(PromptAssembler.RuleSpeech) && prompt.System.Contains("반말"),
                    id + " 말투는 공통 규칙(반말)으로");
            if (request.Input == NpcInputs.Visit)
            {
                Check(!prompt.User.Contains("좋아하는 것:") && !prompt.User.Contains("가치관:") && !prompt.User.Contains("관리를 받으면:"),
                        id + " 손님 관람에는 상대 태도만");
            }
            if (request.Input == NpcInputs.AskStatus && request.Candidates.Any(c => c.ActionId == NpcActions.AnswerStatus))
            {
                bool uncared = request.Facts.Any(f => f.Key == NpcFactKeys.Clarity && (f.Value == "흐려짐" || f.Value == "재봉인"));
                Check(prompt.User.Contains("관리를 받으면:") == !uncared,
                        id + (uncared ? " 흐려진 안부에는 '관리를 받으면'을 넣지 않음 (닦아 줘서 고맙다고 하지 않게)"
                                      : " 선명한 안부에는 '관리를 받으면'을 넣음"));
            }
            // 곁들일 거리: Variation 번째 것을 하나 싣는다. 같은 상황이 거듭될 때 프롬프트가 달라져야 대사가 갈린다
            string flavorKey = PromptAssembler.FlavorKey(request);
            Persona speaker = personas.Find(request.RelicId);
            List<string> flavorItems = flavorKey != null ? speaker.flavors.For(flavorKey) : null;
            if (flavorItems != null && flavorItems.Count > 1)
            {
                Check(prompt.User.Contains(PromptAssembler.FlavorLine(flavorItems[0]) + "\n"), id + " 곁들일 거리 0번째를 싣음");
                // 흐려진 안부는 홀수 Variation 이 '며칠 전' 변형(곁들일 거리 없음)이라 짝수로 센다
                bool askScene = PromptAssembler.AskVariant(request) != null;
                int step = askScene ? 2 : 1;
                request.Variation = step;
                string second = assembler.Build(request).User;
                request.Variation = askScene ? flavorItems.Count * 2 : flavorItems.Count;
                string wrapped = assembler.Build(request).User;
                request.Variation = 0;
                Check(second.Contains(PromptAssembler.FlavorLine(flavorItems[step % flavorItems.Count]) + "\n") && wrapped == prompt.User,
                        id + " Variation 이 바뀌면 다음 거리, 목록 끝을 넘으면 처음으로");
            }
            else
            {
                Check(flavorKey == null && !prompt.User.Contains(PromptAssembler.FlavorLabel),
                        id + " 곁들일 거리는 지난 대화 꺼내기에만 싣지 않음 ← " + flavorKey);
            }
        }
        foreach (Persona persona in personas.personas)
        {
            string system = assembler.SystemFor(persona.relicId);
            Check(system != null && (system.Length - system.Replace("…", "").Length) <= 2,
                    persona.name + " 시스템 메시지에 말줄임표가 거의 없음 (많으면 모든 대사에 붙인다)");
            Check(system != null && system.Contains(PromptAssembler.RuleRole) && system.Contains(PromptAssembler.RuleSpeech),
                    persona.name + " 시스템 메시지에 닦이는 쪽 규칙·어미 규칙 있음");
            string timed = persona.examples.FirstOrDefault(e => e.Contains("오늘") || e.Contains("지금"));
            Check(timed == null, persona.name + " 예시에 지금 시각·날씨 말이 없음 (접속 시각을 넘기지 않는데 통째로 옮긴다) ← " + timed);
            Check(system.Contains(PromptAssembler.RuleBond) && system.Contains(PromptAssembler.RuleOrder) && !system.Contains("손님"),
                    persona.name + " 시스템 메시지에 애착·어순 규칙 있음, 부르는 말(손님)은 없음 (주인 장면에서 '손님께서'라고 했다)");
            // 모든 도깨비에 같은 소개·규칙이 맨 앞에 있다 — 다른 도깨비로 넘어가도 llama.cpp 가 그 부분은 다시 읽지 않는다 (2026-11-24)
            Check(system.StartsWith(assembler.SharedSystemHead + "\n\n", StringComparison.Ordinal)
                    && system.IndexOf(persona.origin, StringComparison.Ordinal) > assembler.SharedSystemHead.Length
                    && !assembler.SharedSystemHead.Contains(persona.origin) && !assembler.SharedSystemHead.Contains(persona.traits),
                    persona.name + " 시스템 메시지: 공통 규칙이 맨 앞, 도깨비마다 다른 정체·성격은 그 뒤");
            // 규칙 줄에는 하지 말 것을 적지 않는다 (작은 모델이 그 말에 끌려 설명문을 읊거나 헷갈렸다, 2026-11-13). 금지는 출력 검사가 맡는다
            // 규칙은 공통 앞부분에만 있다 (뒤의 성격·말투는 규칙이 아니라 이 검사에서 뺀다)
            string head = assembler.SharedSystemHead;
            string rules = head.Substring(head.IndexOf("규칙:", StringComparison.Ordinal));
            string negative = new[] { "않", "말고", "말 것", "마라", "금지", "못 " }.FirstOrDefault(w => rules.Contains(w));
            Check(negative == null, persona.name + " 규칙에 금지 표현이 없음 ← " + negative);
            string thin = new[] { "tap", "faded", "clear", "visit" }
                    .FirstOrDefault(key => persona.flavors == null || persona.flavors.For(key).Count < 2);
            Check(thin == null, persona.name + " 곁들일 거리가 상황마다 2개 이상 (같은 상황마다 같은 대사가 나오지 않게) ← " + thin);
        }

        // 페르소나가 없는 도깨비, 후보가 없는 요청, 이야기는 만들지 않는다 → 규칙 기반 생성기로 대신
        Check(assembler.Build(Request(NoPersonaRelic, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet)) == null, "페르소나 없는 도깨비는 null");
        Check(assembler.SystemFor(NoPersonaRelic) == null, "페르소나 없는 도깨비는 시스템 메시지도 null");
        Check(assembler.Build(Request(8, InteractionMode.Owner, NpcInputs.Tap)) == null, "후보가 없으면 null");
        Check(assembler.Build(Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory)) == null, "이야기는 null");

        NpcPrompt noExamples = new PromptAssembler(personas, actions, new PromptOptions { IncludeExamples = false })
                .Build(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(!noExamples.System.Contains("대사 예시:") && !noExamples.System.Contains(PromptAssembler.RuleExamples),
                "예시를 끄면 예시와 예시 규칙이 빠짐");

        NpcPrompt sample = assembler.Build(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Console.WriteLine("--- 문법(GBNF) 예: 말발굽 탭 ---");
        Console.Write(sample.Grammar);
    }

    // ---------- 출력 검사 · SLM 생성기 ----------

    private static void CheckOutput(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions,
                                    DefaultLineCatalog lines, List<Dictionary<string, object>> scenes)
    {
        Console.WriteLine("=== 출력 검사 ===");
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden));
        ReactionRequest tap = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);

        // 통과
        OutputCheck ok = validator.Check(Out("greet", "player", "어흠, 오셨구려."), tap);
        Check(ok.IsValid && ok.ActionId == "greet" && ok.TargetId == "player" && ok.Line == "어흠, 오셨구려.", "올바른 출력은 통과");
        ReactionResult okResult = ok.ToResult("r1");
        Check(okResult.IsSuccess && okResult.Source == ReactionSource.Slm && okResult.Line == "어흠, 오셨구려." && okResult.RequestId == "r1",
                "통과하면 Success(Slm)");
        Expect(validator, "<think>음…</think>\n```json\n" + Out("greet", "player", "어흠, 오셨구려.") + "\n```\n끝",
                tap, OutputProblem.None, "생각·코드 블록·앞뒤 잡글이 있어도 JSON 을 찾음");
        Check(validator.Check(Out("greet", "player", " “어흠, 오셨구려.” "), tap).Line == "어흠, 오셨구려.", "대사 앞뒤 공백·따옴표는 걷어 냄");
        Check(validator.Check("{\"line\":\"\\uc5b4\\ud760\",\"target\":\"player\",\"action\":\"greet\",\"extra\":[1,{\"a\":null}]}", tap).Line
                == "어흠", "키 순서·\\u 이스케이프·다른 필드가 있어도 읽음");

        // JSON
        Expect(validator, "어흠, 오셨구려.", tap, OutputProblem.NotJson, "JSON 이 없으면 NotJson");
        Expect(validator, "", tap, OutputProblem.NotJson, "빈 출력은 NotJson");
        Expect(validator, null, tap, OutputProblem.NotJson, "null 출력은 NotJson");
        Expect(validator, "{\"action\":\"greet\" \"target\":\"player\"}", tap, OutputProblem.NotJson, "쉼표가 빠지면 NotJson");
        Expect(validator, "{\"action\":\"greet\",\"target\":\"player\",\"line\":", tap, OutputProblem.NotJson, "문자열 밖에서 끊기면 NotJson");

        // 토큰 한도에서 대사 중간에 끊김: 닫아서 읽고, 끝난 문장까지만 쓴다
        OutputCheck cut = validator.Check("{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠, 오셨구려. 오늘 밤 순", tap);
        Check(cut.IsValid && cut.Truncated && cut.Line == "어흠, 오셨구려." && cut.FullLine == "어흠, 오셨구려. 오늘 밤 순",
                "토큰 한도에서 끊긴 대사는 끝난 문장까지만 ← " + cut.Line);
        Check((cut.ToResult("c").Note ?? "").Contains("끊긴") && cut.ToResult("c").Line == "어흠, 오셨구려.", "끊겨서 잘라 냈으면 결과 Note 에 적음");
        OutputCheck unfinished = validator.Check("{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠, 오셨", tap);
        Check(unfinished.Problem == OutputProblem.TooLong && unfinished.Truncated, "끊겼는데 끝난 문장이 없으면 TooLong ← " + unfinished.Detail);
        Expect(validator, "{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠}", tap, OutputProblem.TooLong,
                "문자열이 닫히지 않은 채 끝나면 끊긴 것으로 보고, 끝난 문장이 없으면 TooLong");
        Check(validator.Check("{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠, 오셨구려.", tap).Line == "어흠, 오셨구려.",
                "마침표 바로 뒤에서 끊겼으면 그 문장은 끝난 것");
        Expect(validator, "{\"action\":\"greet\",\"target\":\"pla", tap, OutputProblem.TargetMismatch, "대상 칸에서 끊기면 TargetMismatch");
        Expect(validator, "<think>{\"action\":\"greet\"", tap, OutputProblem.NotJson, "닫히지 않은 생각 블록만 있으면 NotJson");

        // 후보 포함
        Expect(validator, Out("answer_status", "player", "어흠."), tap, OutputProblem.UnknownAction, "후보에 없는 행동");
        Expect(validator, Out("안부 묻기", "player", "어흠."), tap, OutputProblem.UnknownAction, "행동 칸에 선택지 이름");
        Expect(validator, "{\"target\":\"player\",\"line\":\"어흠.\"}", tap, OutputProblem.None, "행동이 없어도 후보가 하나뿐이면 후보로 채움");
        Expect(validator, Out("greet", "none", "어흠."), tap, OutputProblem.TargetMismatch, "후보에 없는 대상");
        Expect(validator, Out("greet", "player(주인)", "어흠."), tap, OutputProblem.TargetMismatch, "대상 칸에 'player(주인)'");
        Expect(validator, "{\"action\":\"greet\",\"line\":\"어흠.\"}", tap, OutputProblem.None, "대상이 없어도 대상이 하나뿐이면 후보로 채움");
        var paired = new ReactionRequest { RequestId = "p", RelicId = 8, Mode = InteractionMode.Owner, Input = NpcInputs.Tap };
        paired.Candidates.Add(new ActionCandidate(NpcActions.Greet, NpcTargets.Player));
        paired.Candidates.Add(new ActionCandidate(NpcActions.AnswerStatus, "building:1"));
        Expect(validator, Out("greet", "building:1", "어흠."), paired, OutputProblem.TargetMismatch, "다른 행동의 대상은 안 됨 (짝 검사)");
        Expect(validator, Out("answer_status", "building:1", "어흠."), paired, OutputProblem.None, "행동에 맞는 대상이면 통과");
        var noTarget = new ReactionRequest { RequestId = "n", RelicId = 8, Mode = InteractionMode.Owner, Input = NpcInputs.Tap };
        noTarget.Candidates.Add(new ActionCandidate(NpcActions.Greet));
        Expect(validator, Out("greet", "none", "어흠."), noTarget, OutputProblem.None, "대상이 없는 후보는 none");

        // 대사
        Expect(validator, Out("greet", "player", ""), tap, OutputProblem.EmptyLine, "빈 대사");
        Expect(validator, Out("greet", "player", " \\\"\\\" "), tap, OutputProblem.EmptyLine, "따옴표뿐인 대사");
        Expect(validator, "{\"action\":\"greet\",\"target\":\"player\"}", tap, OutputProblem.EmptyLine, "대사가 없음");
        Expect(validator, Out("greet", "player", "어흠,\\n오셨구려."), tap, OutputProblem.Newline, "이스케이프된 줄바꿈");
        Expect(validator, Out("greet", "player", "어흠,\n오셨구려."), tap, OutputProblem.Newline, "날것 줄바꿈");
        Expect(validator, Out("greet", "player", "어흠,\\r오셨구려."), tap, OutputProblem.Newline, "\\r 도 줄바꿈");
        Expect(validator, Out("greet", "player", new string('나', 40)), tap, OutputProblem.None, "기본 40자까지 통과");
        Expect(validator, Out("greet", "player", new string('나', 40 + NpcOutputValidator.LengthTolerance)), tap, OutputProblem.None, "제한에 여유 5자를 더해 45자까지 통과");
        Expect(validator, Out("greet", "player", new string('나', 41 + NpcOutputValidator.LengthTolerance)), tap, OutputProblem.TooLong, "한 문장인데 46자면 TooLong");
        ReactionRequest visit = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        Expect(validator, Out("wander_greet", "player", new string('나', 25)), visit, OutputProblem.None, "손님 관람 25자까지 통과");
        Expect(validator, Out("wander_greet", "player", new string('나', 25 + NpcOutputValidator.LengthTolerance)), visit, OutputProblem.None, "손님 관람 26~30자도 통과 (실기기에서 26자·27자로 거르고 다시 만들었다)");
        Expect(validator, Out("wander_greet", "player", new string('나', 26 + NpcOutputValidator.LengthTolerance)), visit, OutputProblem.TooLong, "손님 관람 31자는 TooLong");
        Check(validator.LimitFor(NpcInputs.ListenStory) == NpcOutputValidator.DefaultMaxChars, "이야기는 SLM 을 쓰지 않아 따로 둔 제한이 없음");

        // 길면 다 버리지 않고 제한 안에 드는 앞 문장들만 남긴다
        const string longLine = "어흠, 오셨구려. 오늘 밤 순찰도 이상 없었으니 걱정 마시고 편히 쉬시되 문단속은 꼭 하시구려. 이 몸이 지키겠소.";
        OutputCheck trimmed = validator.Check(Out("greet", "player", longLine), tap);
        Check(longLine.Length > 40 && trimmed.IsValid && trimmed.Trimmed && !trimmed.Truncated && trimmed.Line == "어흠, 오셨구려."
                && trimmed.FullLine == longLine, "세 문장 " + longLine.Length + "자는 45자 안에 드는 첫 문장만 ← " + trimmed.Line);
        Check(trimmed.ToResult("t").Note == "긴 대사를 문장 단위로 잘라 씀 (" + longLine.Length + "자 → 9자)", "잘라 냈으면 결과 Note 에 적음 ← "
                + trimmed.ToResult("t").Note);
        Check(ok.ToResult("o").Note == null, "자르지 않았으면 Note 없음");
        Check(validator.Check(Out("greet", "player", "앗! 참새다! 히힛, 같이 쫓아갈래? 저기 저 나무 위로 날아갔어, 빨리 가 보자!"), tap).Line
                == "앗! 참새다! 히힛, 같이 쫓아갈래?", "제한 안에 드는 앞 문장은 여럿이어도 남김");
        Check(NpcOutputValidator.FitSentences("허허… 어서 오게. 오늘은 바람이 참 순하고 산 너머 구름이 꼭 향 연기 같구먼.", 40, false) == "허허… 어서 오게.",
                "'…'는 문장 끝이 아님");
        Check(NpcOutputValidator.FitSentences("허허... 어서 오게나, 오늘은 바람이 참 순하고 산 너머 구름이 꼭 향 연기 같구먼.", 40, false) == null,
                "'...'도 문장 끝이 아님 → 한 문장이 길면 null");
        Check(NpcOutputValidator.FitSentences("\"반가워!\" 하고 웃었어. 정말이야", 15, false) == "\"반가워!\" 하고 웃었어.", "닫는 따옴표 뒤에서 문장이 끝남");
        Check(NpcOutputValidator.FitSentences("햇볕 좋다~ 여기서 낮잠 잘래! 같이 자자, 응? 진짜 따뜻하다니까!", 20, false) == "햇볕 좋다~ 여기서 낮잠 잘래!",
                "물결(~) 뒤도 문장 끝");
        Check(NpcOutputValidator.FitSentences("어흠, 오셨구려", 40, false) == "어흠, 오셨구려", "문장 부호 없이 끝난 짧은 대사는 그대로");
        // 첫 문장이 길이 제한을 넘어도 쉼표 앞 마디가 끝난 말이면 그것만 쓴다 (다시 만드는 1.5~2초를 아낀다)
        Check(NpcOutputValidator.FitSentences("만나서 반가워, 오늘 아침 일찍 깨워줘서 정말 고마워.", 20, false) == "만나서 반가워.", "쉼표 앞 마디가 끝난 말이면 그것만 씀 (버린 마디의 끝 부호를 붙인다)");
        Check(NpcOutputValidator.FitSentences("이틀 전에 닦아 줘서 고마워, 덕분에 몸이 가벼워졌어.", 25, false) == "이틀 전에 닦아 줘서 고마워.", "가장 긴 앞 마디를 씀");
        Check(NpcOutputValidator.FitSentences("반가워서 찾아왔는데, 오늘 아침 햇살이 참 밝네 정말로 밝아.", 15, false) == null, "앞 마디가 끝난 말이 아니면(~는데) 자르지 않고 TooLong");
        Check(NpcOutputValidator.FitSentences("좋아, 오늘 아침 일찍 깨워줘서 정말 정말 고마워.", 3, false) == null, "마디가 너무 짧으면 자르지 않음");
        OutputCheck cutAway = validator.Check(Out("greet", "player", "어흠, 오셨구려. 오늘 밤은 더 볼 일 없으니 이제 그만 놓아라, 이 몸이 바쁘오."), tap);
        Check(cutAway.IsValid && cutAway.Line == "어흠, 오셨구려.", "금칙어는 띄울 대사(자른 뒤)에서 찾음");
        Expect(validator, Out("greet", "player", "……손대지 마. 지문 남잖아. 그러니 살살 들어 주면 좋겠어, 알았지? 부탁이야."), tap,
                OutputProblem.Forbidden, "남긴 문장에 금칙어가 있으면 Forbidden");
        foreach (Dictionary<string, object> scene in scenes)
        {
            // 장면에 maxChars 가 없으면 run.py 의 --max-chars 기본값(40)으로 판정한다
            int want = scene.ContainsKey("maxChars") ? (int)scene["maxChars"] : 40;
            Check(validator.LimitFor((string)scene["input"]) == want, scene["id"] + " 길이 제한이 run.py 판정과 같음 (" + want + "자)");
        }

        // 금칙어
        OutputCheck bad = validator.Check(Out("greet", "player", "……지문 남는다. 놓아."), tap);
        Check(bad.Problem == OutputProblem.Forbidden && bad.Detail.Contains("놓아"), "금칙어(놓아) ← " + bad.Detail);
        Expect(validator, Out("greet", "player", "앗, 놔줘~"), tap, OutputProblem.Forbidden, "금칙어(놔)");
        ReactionResult badResult = bad.ToResult("r2");
        Check(!badResult.IsSuccess && badResult.FailReason == FailReason.InvalidOutput && badResult.Source == ReactionSource.Slm
                && badResult.FailDetail.StartsWith("Forbidden"), "걸리면 Failed(InvalidOutput) + 이유 ← " + badResult.FailDetail);

        // Gemma 4 E2B 가 실제로 낸 대사 (프롬프트 시험 결과)
        Expect(validator, Out("greet", "player",
                "허허… 내 몸이 예전에 능산리 절터 발굴 조사 중에 저습지에서 나왔다는 이야기를 들으면 참 기분이 좋구먼. 산속 고요함 속에서 이렇게 잠시 이야기를 나누게 되니 참 반갑네."),
                Request(2, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet), OutputProblem.TooLong, "Gemma 96자 대사는 첫 문장부터 넘쳐 TooLong");

        Console.WriteLine("=== SLM 생성기 ===");
        var backend = new FakeBackend();
        var assembler = new PromptAssembler(personas, actions);
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        Check(!slm.IsReady, "올리기 전에는 IsReady false");
        Check(Run(slm, tap).FailReason == FailReason.NotReady && backend.Calls == 0, "올리기 전에는 NotReady, 모델을 부르지 않음");
        slm.LoadAsync(CancellationToken.None).Wait();
        Check(slm.IsReady, "LoadAsync 뒤 IsReady");

        backend.Reply = Out("greet", "player", "어흠, 오셨구려.");
        ReactionResult good = Run(slm, tap);
        Check(good.IsSuccess && good.Source == ReactionSource.Slm && good.Line == "어흠, 오셨구려." && good.RequestId == tap.RequestId,
                "통과한 출력은 Success(Slm)");
        Check(backend.LastPrompt != null && backend.LastPrompt.System.Contains("조선의 마패") && !backend.LastPrompt.System.Contains("말발굽") && backend.LastPrompt.Grammar.Contains("line") && !backend.LastPrompt.Grammar.Contains("target"),
                "조립한 프롬프트(문법 포함)를 모델에 넘김 — 시스템 메시지에는 출신만 있고 도깨비 이름은 없음(자기 이름을 말하는 뿌리)");

        backend.Reply = Out("greet", "player", "……손대지 마.");
        ReactionResult rejected = Run(slm, tap);
        Check(rejected.FailReason == FailReason.InvalidOutput && rejected.FailDetail.Contains("손대지마"), "금칙어 출력은 InvalidOutput ← " + rejected.FailDetail);
        backend.Reply = Out("struggle_play", "player", "히힛.");
        Check(Run(slm, tap).FailReason == FailReason.InvalidOutput, "후보 밖 행동은 InvalidOutput");

        // 요청 관리자가 할 일: SLM 이 실패하면 규칙 기반으로 대신한다
        ReactionResult fallback = new RuleBasedReactionGenerator(lines, new Random(7)).Generate(tap, CancellationToken.None);
        Check(fallback.IsSuccess && fallback.Source == ReactionSource.Rule, "실패하면 규칙 기반이 같은 요청으로 대신 ← " + fallback.Line);

        int calls = backend.Calls;
        Check(Run(slm, Request(NoPersonaRelic, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet)).FailReason == FailReason.Unsupported
                && backend.Calls == calls, "페르소나 없는 도깨비는 Unsupported, 모델을 부르지 않음");
        ReactionResult storyAttempt = Run(slm, Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory));
        Check(storyAttempt.FailReason == FailReason.Unsupported && (storyAttempt.FailDetail ?? "").Contains("정해진 대사") && backend.Calls == calls,
                "이야기는 Unsupported(정해진 대사), 모델을 부르지 않음");
        Check(Run(slm, Request(8, InteractionMode.Owner, NpcInputs.Tap)).FailReason == FailReason.NoCandidate, "후보가 없으면 NoCandidate");
        Check(Run(slm, null).FailReason == FailReason.Error, "요청이 없으면 Error");

        backend.Throw = new InvalidOperationException("GPU 메모리 부족");
        ReactionResult crashed = Run(slm, tap);
        Check(crashed.FailReason == FailReason.Error && crashed.FailDetail.Contains("GPU 메모리 부족"), "모델 오류는 Error + 메시지");
        backend.Throw = new OperationCanceledException();
        Check(Run(slm, tap).FailReason == FailReason.Cancelled, "모델이 취소되면 Cancelled");
        backend.Throw = null;
        var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        calls = backend.Calls;
        Check(slm.GenerateAsync(tap, cancelled.Token).Result.FailReason == FailReason.Cancelled && backend.Calls == calls,
                "이미 취소된 요청은 Cancelled, 모델을 부르지 않음");

        // 생성 도중 시간 초과: 모델이 늦게 답해도 결과를 버린다
        var timeout = new CancellationTokenSource();
        backend.Reply = Out("greet", "player", "어흠, 오셨구려.");
        backend.OnComplete = timeout.Cancel;
        Check(slm.GenerateAsync(tap, timeout.Token).Result.FailReason == FailReason.Cancelled, "생성 도중 취소되면 늦은 결과도 Cancelled");
        backend.OnComplete = null;

        slm.Unload();
        Check(!slm.IsReady && Run(slm, tap).FailReason == FailReason.NotReady, "Unload 뒤에는 NotReady");
    }

    // ---------- 요청 관리자 ----------

    // ---------- 같은 대사·말투 강제 ----------

    private static void CheckEnforcement(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 같은 대사·말투 강제 ===");

        // 같은 대사 판단 (2026-11-11 시험에서 나온 대사)
        string[][] same =
        {
            new[] { "고마워.", "고마워!" },
            new[] { "안녕하시오, 계시오?", "안녕하시오, 계시오? 주인님께서 각성하셨으니 경계를 늦추지 않겠습니다." },
            new[] { "주인님, 관리해 줘서 고마워요! 참새한테 자랑해야겠어요~", "주인님~ 관리해줘서 고마워요! 반짝이는 털이 더 빛나요!" },
            new[] { "좋은 하루라네. 천천히 구경하세요.", "좋은 하루라네, 천천히 구경하게." },
            new[] { "이틀 전에 닦아 주셔서 고마워요. 구름 무늬가 또렷해져 기뻐요.", "이틀 전에 닦아 주셔서 고마워요. 갠 하늘 같아요." }
        };
        foreach (string[] pair in same)
        {
            Check(NpcLineChecks.Similar(pair[0], pair[1]) != null, "같은 대사로 봄: " + pair[0] + " ↔ " + pair[1]);
        }
        string[][] different =
        {
            new[] { "안부를 물어주셔서 정말 고마워요. 오래 관리를 못 받아 흐려졌어요.", "이틀 전에 닦아 주셔서 정말 고마워요. 덕분에 선명해진 것 같아요." },
            new[] { "안녕? 주인님, 뭐 하고 놀까?", "안녕? 참새 술래잡기 할까?" },
            new[] { "구름 무늬가 또렷해져서 기뻐요.", "날개가 부딪힐까 무서워요. 살살 옮겨 주세요." },
            new[] { "고마워.", "고마워, 자개가 다시 반짝이네." },
            // 90% 기준 (2026-11-13): 앞말만 붙은 81~85% 겹침은 다른 대사
            new[] { "고마워, 덕분에 더 선명해졌어.", "관리해 줘서 고마워, 덕분에 더 선명해졌어." },
            new[] { "정성껏 관리해 줘서 고마워.", "관리해 줘서 고마워." }
        };
        foreach (string[] pair in different)
        {
            Check(NpcLineChecks.Similar(pair[0], pair[1]) == null,
                    "다른 대사로 봄: " + pair[0] + " ↔ " + pair[1] + " ← " + NpcLineChecks.Similar(pair[0], pair[1]));
        }

        // 문장마다 어미 (존댓말·반말 섞기)
        // 말발굽·향산이·구름결도 반말로 바꿨으므로, 하오체·하게체·해요체 검사는 페르소나가 아닌 이 합성 어미 규칙으로 계속 시험한다
        EndingHint hao = new EndingHint { label = "하오체", pattern = "(오|소|구려)$", notPattern = "(니다|요)$" };
        EndingHint hage = new EndingHint { label = "하게체", pattern = "(네|구먼|게|세|가|나)$", notPattern = "(요|니다|어|야|거든|잖아|냐)$",
                bannedPattern = "(^|[\\s.!?…~,])안녕(?!하)" };
        EndingHint haeyo = new EndingHint { label = "해요체", pattern = "(요|니다|[습십합됩갑봅옵]니까)$" };
        EndingHint banmal = personas.Find(9).endingHint;
        string wrong;
        Check(!NpcLineChecks.SpeechMatches("안녕! 놀고 싶어요~ 같이 놀자!", banmal, out wrong) && wrong == "놀고 싶어요~",
                "반말 도깨비가 한 문장이라도 '~요'로 끝내면 걸림 ← " + wrong);
        Check(NpcLineChecks.SpeechMatches("앗! 같이 놀자 히힛!", banmal, out wrong) && !NpcLineChecks.SpeechMatches("고맙습니다.", banmal, out wrong),
                "반말: 감탄은 건너뛰고, '~습니다'도 걸림");
        Check(NpcLineChecks.SpeechMatches("안녕하시오, 주인님.", hao, out wrong) && NpcLineChecks.SpeechMatches("어흠. 주인께서 오셨구려.", hao, out wrong)
                && !NpcLineChecks.SpeechMatches("안녕하십니까, 주인님.", hao, out wrong), "하오체: 끝의 부르는 말은 떼고 봄, '~습니다'는 걸림");
        Check(NpcLineChecks.SpeechMatches("왔는가? 천천히 보게.", hage, out wrong)
                && !NpcLineChecks.SpeechMatches("좋은 하루 보내요, 천천히 구경하게.", hage, out wrong), "하게체: '~요'를 섞으면 걸림");
        Check(NpcLineChecks.SpeechMatches("조심해 주세요. 고맙습니다.", haeyo, out wrong) && !NpcLineChecks.SpeechMatches("조심해 줘.", haeyo, out wrong),
                "해요체: '~요'·'~습니다'는 되고 반말은 걸림");
        Check(!NpcLineChecks.SpeechMatches("어디 가냐?", haeyo, out wrong), "해요체: '~냐'는 반말이라 걸림");
        Check(NpcLineChecks.SpeechMatches("네! 천천히 보세요.", haeyo, out wrong) && NpcLineChecks.SpeechMatches("예. 고마워요.", haeyo, out wrong),
                "해요체: 홀로 쓴 대답 '네!'·'예.'는 건너뜀 ← " + wrong);
        Check(!NpcLineChecks.SpeechMatches("싫으니까! 그만해 주세요.", haeyo, out wrong) && wrong == "싫으니까!",
                "해요체: 까닭을 말하는 반말 '~으니까'는 걸림 ← " + wrong);
        Check(NpcLineChecks.SpeechMatches("어디 가십니까? 다시 오셨습니까?", haeyo, out wrong), "해요체: 격식 물음 '~ㅂ니까'·'~습니까'는 통과 ← " + wrong);
        Check(!NpcLineChecks.SpeechMatches("고마워! 다시 오세요.", haeyo, out wrong) && wrong == "고마워!",
                "짧은 문장도 감탄사가 아니면 어미를 봄 (해요체의 '고마워!') ← " + wrong);
        Check(NpcLineChecks.SpeechMatches("히힛! 같이 놀자!", banmal, out wrong) && NpcLineChecks.SpeechMatches("어흠. 고맙소.", hao, out wrong)
                && NpcLineChecks.SpeechMatches("앗, 깨질까 봐 무서워요.", haeyo, out wrong), "감탄사만 있는 문장·마디는 건너뜀");
        // bannedPattern: 묘작이는 '야'·'저'·'주인님' 아닌 호칭, 향산이는 반말 인사·반말 어미
        Check(!NpcLineChecks.SpeechMatches("야, 나 좀 만져봐!", banmal, out wrong) && !NpcLineChecks.SpeechMatches("나 왔어! 저 놀고 싶어!", banmal, out wrong)
                && NpcLineChecks.SpeechMatches("나 왔어! 저기 참새 봐!", banmal, out wrong),
                "반말(묘작이): '야'·'저'는 걸리고, '나'·'저기'는 통과 ← " + wrong);
        Check(!NpcLineChecks.SpeechMatches("안녕, 구경 오셨구먼.", hage, out wrong) && !NpcLineChecks.SpeechMatches("쉬어 가게, 편히 앉아.", hage, out wrong)
                && NpcLineChecks.SpeechMatches("안녕하신가, 편히 쉬어 가게.", hage, out wrong),
                "하게체(향산이): 반말 '안녕'·'~아'는 걸리고, '안녕하신가'는 통과 ← " + wrong);

        // 페르소나를 받은 출력 검사기: 자기 이름·어미·반복
        var strict = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        var loose = new NpcOutputValidator(new NpcLineFilter(forbidden));
        Expect(strict, Out("wander_greet", "player", "반가워향산이야, 편히 구경해."), Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet),
                OutputProblem.SelfName, "자기 이름(어간 '향산')이 낱말에 붙어 지울 수 없으면 걸림");
        OutputCheck nameStrip = strict.Check(Out("wander_greet", "player", "향산이가 인사하네, 편히 구경해."), Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet));
        Check(nameStrip.IsValid && nameStrip.Line == "인사하네, 편히 구경해.", "자기 이름은 조사까지 지우고 통과 ← " + nameStrip.Line);
        Check(NpcLineChecks.NormalizeSpeech("향산아, 오셨어? 닦아주시면 좋겠어.", "반말", "향산이") == "왔어? 닦아줘.", "이름 어간·조사와 -시- 높임을 지움");
        // 2026-11-16 시험 두 번째 기록: "부르셔서"(르 불규칙 높임)가 어미 섞임으로 걸려 기본 대사로 넘어간 것(S22 #4·S23 #1·#4·S24 #3)을 고쳐서 살린다
        Check(NpcLineChecks.NormalizeSpeech("안녕, 오늘 아침부터 부르셔서 반가워.", "반말", "말발굽") == "안녕, 오늘 아침부터 불러서 반가워.", "'부르셔서' → '불러서'");
        Check(NpcLineChecks.NormalizeSpeech("반가워, 오늘 아침에 부르셔서 기쁩니다.", "반말", "말발굽") == "반가워, 오늘 아침에 불러서 기뻐.", "'부르셔서 기쁩니다' → '불러서 기뻐'");
        Check(NpcLineChecks.NormalizeSpeech("안녕, 오늘 아침부터 부르셨구나.", "반말", "말발굽") == "안녕, 오늘 아침부터 불렀구나.", "'부르셨' → '불렀'");
        Check(NpcLineChecks.NormalizeSpeech("깨우셔서 고마워.", "반말", "말발굽") == "깨워서 고마워." && NpcLineChecks.NormalizeSpeech("찾으셔서 고마워.", "반말", "말발굽") == "찾아서 고마워."
                && NpcLineChecks.NormalizeSpeech("들르셔서 반가워.", "반말", "말발굽") == "들러서 반가워.", "'깨우셔서'·'찾으셔서'·'들르셔서' 높임도 풀어 줌");
        Check(NpcLineChecks.NormalizeSpeech("어르신이 오셨어.", "반말", "말발굽") == "어르신이 왔어.", "'어르신'은 건드리지 않음");
        // 2026-11-16 22:33 시험: 묻는 말이 아닌데 '?'로 끝낸 것("바쁘네?"·"부르네?")은 '.'로, 묻는 말("왔어?"·"볼래?"·"있지?")은 그대로
        Check(NpcLineChecks.NormalizeSpeech("만나서 반가워, 오늘 아침부터 바쁘네?", "반말", "말발굽") == "만나서 반가워, 오늘 아침부터 바쁘네."
                && NpcLineChecks.NormalizeSpeech("안녕, 오늘은 아침부터 나를 부르네?", "반말", "말발굽") == "안녕, 오늘은 아침부터 나를 부르네."
                && NpcLineChecks.NormalizeSpeech("반가워, 전시관 구경하러 왔어?", "반말", "말발굽") == "반가워, 전시관 구경하러 왔어?"
                && NpcLineChecks.NormalizeSpeech("별일 없었지? 그렇구나?", "반말", "말발굽") == "별일 없었지? 그렇구나."
                && NpcLineChecks.NormalizeSpeech("네?", "반말", "말발굽") == "네?",
                "감탄·서술 끝맺음(~네·~군·~구나·~더라) 뒤의 '?'만 '.'로");
        Check(PromptAssembler.RuleOrder.Contains("묻는 말만 ?로 끝낸다"), "규칙: 묻는 말만 ?로 끝낸다");
        // 2026-11-17 19:43 시험: 존대와 반말이 섞였다("말씀드렸지?"). 남은 겸양·높임 낱말을 반말로 바꾼다
        Check(NpcLineChecks.NormalizeSpeech("주인님, 자개 공들여 만든 거라 말씀드렸죠?", "반말", "밤바다") == "자개 공들여 만든 거라 말했지?"
                && NpcLineChecks.NormalizeSpeech("말씀드릴게", "반말", "밤바다") == "말할게"
                && NpcLineChecks.NormalizeSpeech("그 말씀 기억해", "반말", "밤바다") == "그 말 기억해"
                && NpcLineChecks.NormalizeSpeech("인사드렸어", "반말", "밤바다") == "인사했어"
                && NpcLineChecks.NormalizeSpeech("보여드렸어", "반말", "밤바다") == "보여줬어"
                && NpcLineChecks.NormalizeSpeech("여쭤볼게", "반말", "밤바다") == "물어볼게"
                && NpcLineChecks.NormalizeSpeech("모시고 갈게", "반말", "밤바다") == "데리고 갈게"
                && NpcLineChecks.NormalizeSpeech("기다렸습니다", "반말", "밤바다") == "기다렸어"
                && NpcLineChecks.NormalizeSpeech("계시죠?", "반말", "밤바다") == "있지?"
                && NpcLineChecks.NormalizeSpeech("그러셨구나", "반말", "밤바다") == "그랬구나",
                "말씀드리다·드렸·여쭈다·모시다·~ㅆ습니다·계시다·그러셨 의 존대 잔재를 반말로");
        // 2026-11-17: 플레이어를 '너·네가·너를'로 부르지 않고 친밀도 0~2단계는 '발굴자', 3단계 이상은 닉네임으로 말한다 (조사는 받침에 맞춤)
        Check(NpcLineChecks.NormalizeSpeech("네가 관리해 줘서 고마워. 너를 기다렸어, 너는 최고야!", "반말", null, null, null, null, "발굴자") == "관리해 줘서 고마워. 기다렸어, 최고야!"
                && NpcLineChecks.NormalizeSpeech("네가 관리해 줘서 고마워. 너를 기다렸어, 너는 최고야!", "반말", null, null, null, null, "도윤") == "관리해 줘서 고마워. 기다렸어, 최고야!",
                "플레이어에게 플레이어를 남 얘기하듯 말하지 않음: 네가·너를·너는은 이름으로 바꾸지 않고 지움 (22:27 시험 뒤 \"오랜만에 도윤을 찾아줘서\")");
        Check(NpcLineChecks.NormalizeSpeech("너랑 놀면 좋아. 너한테 자랑하고 싶어. 네 덕분에 개운해.", "반말", null, null, null, null, "도윤") == "도윤이랑 놀면 좋아. 자랑하고 싶어. 덕분에 개운해."
                && NpcLineChecks.NormalizeSpeech("너랑 놀면 좋아. 너한테 자랑하고 싶어. 네 덕분에 개운해.", "반말", null, null, null, null, "발굴자") == "발굴자랑 놀면 좋아. 자랑하고 싶어. 덕분에 개운해.",
                "너랑은 이름 + 받침에 맞는 조사(줄일 수 없음), 너한테·네 덕분에는 지움");
        Check(NpcLineChecks.NormalizeSpeech("너도 올 줄 알았어. 넌 정말 다정해, 널 좋아해. 너무 고마워.", "반말", null, null, null, null, "도윤") == "도윤도 올 줄 알았어. 정말 다정해, 좋아해. 너무 고마워.",
                "넌·널은 지우고 너도는 이름으로, '너무'처럼 낱말의 일부인 '너'는 건드리지 않음");
        Check(NpcLineChecks.NormalizeSpeech("네? 네 알겠어. 오늘은 네 생각이 났어, 너의 손길이 좋아.", "반말", null, null, null, null, "발굴자") == "네? 네 알겠어. 오늘은 생각이 났어, 손길이 좋아.",
                "대답 '네?'·'네 알겠어'는 그대로, '네 생각'·'너의 손길'은 상대 이름 없이 지움");
        // 2026-11-17 시험(64건): 기록 없는 탭 인사의 "오랜만이야"·"또 왔구나"는 거르지 않고 고치고(탭 인사 16건 중 4건이 이것으로 다시 만들었다), "덕분에 관리해 줘서"는 줄인다
        Check(NpcLineChecks.NormalizeSpeech("왔구나, 오랜만이야!", "반말", "말발굽", null, null, null, "발굴자", true) == "왔구나, 반가워!"
                && NpcLineChecks.NormalizeSpeech("오랜만에 왔구나, 반가워!", "반말", "말발굽", null, null, null, "발굴자", true) == "이렇게 왔구나, 반가워!"
                && NpcLineChecks.NormalizeSpeech("또 왔구나! 오랜만이야.", "반말", "말발굽", null, null, null, "발굴자", true) == "왔구나! 반가워."
                && NpcLineChecks.NormalizeSpeech("왔구나, 오랜만이야!", "반말", "말발굽", null, null, null, "발굴자", false) == "왔구나, 오랜만이야!",
                "기록이 없는 주인 장면: '오랜만이야'→'반가워', '오랜만에'→'이렇게'(2026-11-26), '또 왔구나'→'왔구나' (기록이 있으면 그대로)");
        Check(NpcLineChecks.NoRecordApplies(false, false, "주인이 아침에 찾아왔다.") && !NpcLineChecks.NoRecordApplies(false, true, "주인이 아침에 찾아왔다.")
                && !NpcLineChecks.NoRecordApplies(true, false, "최근 30일 동안 4번 온 친구가 전시관을 둘러보고 있다.")
                && !NpcLineChecks.NoRecordApplies(false, false, "주인이 오랜만에 관리하기를 골랐고, 주인이 관리해 주었다."),
                "고치는 때: 손님 장면이 아니고, 기록이 없고, 상황 문장에 그 낱말이 없을 때");
        Check(NpcLineChecks.NormalizeSpeech("덕분에 관리해 줘서 고마워.", "반말", "묘작이") == "관리해 줘서 고마워."
                && NpcLineChecks.NormalizeSpeech("덕분에 닦아 주셔서 개운해요.", "반말", "묘작이") == "닦아 줘서 개운해."
                && NpcLineChecks.NormalizeSpeech("덕분에 몸이 가벼워졌어.", "반말", "묘작이") == "덕분에 몸이 가벼워졌어.",
                "'덕분에 관리해 줘서'는 고마움이 겹쳐 '관리해 줘서'로 (그 밖의 '덕분에'는 그대로)");
        Check(!NpcLineChecks.HasAsk("스스로 닦아야 해.") && !NpcLineChecks.HasAsk("이틀 전에 닦아 줘서 고마워.") && NpcLineChecks.HasAsk("살살 닦아 줄래?") && NpcLineChecks.HasAsk("손길이 필요해.")
                && NpcLineChecks.HasAsk("닦아 주면 좋겠어."), "부탁은 낱말(닦·깨워…)만이 아니라 부탁하는 꼴(~줘·~줄래·~좋겠·~필요)이어야 함 (\"스스로 닦아야 해\"는 부탁이 아님)");
        // 리뷰 반영(CodeRabbit)
        Check(!NpcLineChecks.HasAsk("살살 닦아 줄까?") && !NpcLineChecks.IsCleanAsk("살살 닦아 줄까?") && !NpcLineChecks.IsCleanAsk("닦아 주겠어.") && NpcLineChecks.HasAsk("살살 닦아 줄래?") && NpcLineChecks.IsCleanAsk("살살 닦아 줄래?"),
                "'닦아 줄까?'는 도깨비의 제안이라 부탁이 아님 (플레이어가 닦아 달라는 '닦아 줄래?'만 부탁)");
        Check(NpcLineChecks.TimeContradiction("지금은 오전이야, 반가워!", "밤") == "오전" && NpcLineChecks.TimeContradiction("오전이야, 반가워!", "오전") == null
                && NpcLineSlots.Slotify("오전에 와 줬구나.", new SlotValues { TimeWord = "오전", Address = "발굴자" }) == "{시간대}에 와 줬구나.",
                "시간대 낱말에 '오전' 포함 (밤에 '오전이야'는 거르고, 오전에는 통과·칸으로 보관)");
        Check(NpcLineChecks.IncompleteEnding("어서 와, 다은.", "다은") == null && NpcLineChecks.IncompleteEnding("어서 와, 다은.") != null && NpcLineChecks.IncompleteEnding("내 꼬리를", "다은") != null,
                "닉네임으로 끝나는 부르는 말의 끝 글자('은')는 끊긴 조사가 아님, 진짜 끊긴 말은 계속 거름");
        var reviewValidator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        ReactionRequest plainStatus = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        Expect(reviewValidator, Out("answer_status", "player", "네가 관리를 안 해줘서 슬펐어."), plainStatus, OutputProblem.Forbidden, "'네가'를 지워도 플레이어를 탓하는 말은 거름 (끝에서 끝까지)");
        ReactionRequest mixedTargets = Request(8, InteractionMode.Owner, NpcInputs.Tap);
        mixedTargets.Candidates.Add(new ActionCandidate(NpcActions.Greet));
        mixedTargets.Candidates.Add(new ActionCandidate(NpcActions.AnswerStatus, NpcTargets.Player));
        OutputCheck noTarget = reviewValidator.Check("{\"action\": \"greet\", \"line\": \"어서 와, 반가워!\"}", mixedTargets);
        Check(noTarget.IsValid && noTarget.TargetId == NpcTargets.None, "대상 없는 행동(인사)을 모델이 target 없이 내도 'none' 으로 채움 ← " + noTarget.Problem + " " + noTarget.TargetId);
        ReactionRequest askSim = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        askSim.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        askSim.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "9"));
        askSim.Variation = 5;
        askSim.RecentLines = new List<string> { "마지막 관리가 9일 전이었어. 살살 닦아 줘." };
        OutputCheck prefixOnly = reviewValidator.Check(Out("answer_status", "player", "시간 되면 닦아 줄래?"), askSim);
        Check(prefixOnly.IsValid && prefixOnly.Line == "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?", "앞 문장(코드가 정한 사실)만 같은 최근 대사는 반복으로 거르지 않음 ← " + prefixOnly.Problem + " " + prefixOnly.Detail);
        // 부탁 부분까지 같으면(2026-11-25) 거르지 않고 코드의 부탁 문장 중 최근 대사와 겹치지 않는 것으로 바꾼다 — 기본 대사(그 상황에 둘뿐)로 넘어가지 않는다
        askSim.RecentLines = new List<string> { "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?" };
        OutputCheck sameAsk = reviewValidator.Check(Out("answer_status", "player", "시간 되면 닦아 줄래?"), askSim);
        Check(sameAsk.IsValid && sameAsk.Line.StartsWith("마지막 관리가 9일 전이었어. ", StringComparison.Ordinal) && sameAsk.Line != askSim.RecentLines[0]
                && !PromptAssembler.FindRepeat(sameAsk.Line, askSim.RecentLines).HasValue
                && sameAsk.ToResult("r1").Note != null && sameAsk.ToResult("r1").Note.Contains(OutputCheck.AskReplacedNote),
                "흐려진 안부: 부탁 부분까지 같으면 겹치지 않는 코드의 부탁 문장으로 바꿔 쓰고 메모에 남김 ← " + sameAsk.Line + " " + sameAsk.Problem + " / " + sameAsk.ToResult("r1").Note);
        // CodeRabbit 리뷰: 바꿔 넣을 JSON 에 대상 ID 를 이스케이프해 넣는다 — 역슬래시가 든 ID("case\part")를 그대로 붙이면 '\p' 가 잘못된 이스케이프라 바꾼 부탁이 모두 걸렸다
        ReactionRequest slashAsk = Request(8, InteractionMode.Owner, NpcInputs.AskStatus);
        slashAsk.Candidates.Add(new ActionCandidate(NpcActions.AnswerStatus, "case\\part", "\"quoted\""));
        slashAsk.Facts.AddRange(askSim.Facts);
        slashAsk.Variation = askSim.Variation;
        slashAsk.RecentLines = askSim.RecentLines;
        OutputCheck slashReplaced = reviewValidator.Check("{\"action\": \"answer_status\", \"target\": \"case\\\\part\", \"line\": \"시간 되면 닦아 줄래?\"}", slashAsk);
        OutputCheck quoteReplaced = reviewValidator.Check("{\"action\": \"answer_status\", \"target\": \"\\\"quoted\\\"\", \"line\": \"시간 되면 닦아 줄래?\"}", slashAsk);
        Check(slashReplaced.IsValid && slashReplaced.TargetId == "case\\part" && slashReplaced.Line != askSim.RecentLines[0]
                && quoteReplaced.IsValid && quoteReplaced.TargetId == "\"quoted\"",
                "흐려진 안부: 대상 ID 에 역슬래시·따옴표가 있어도 부탁을 바꿔 쓰고 대상은 그대로 ← " + slashReplaced.Problem + " " + slashReplaced.TargetId + " / " + quoteReplaced.Problem);
        // 바꿔 넣어도 토큰 한도에 끊겼는지는 모델 출력의 것 (run.py 와 같다) — 부탁까지 다 쓰고 닫는 따옴표 전에 끊긴 출력
        OutputCheck cutAsk = reviewValidator.Check("{\"action\": \"answer_status\", \"target\": \"player\", \"line\": \"시간 되면 닦아 줄래?", askSim);
        Check(cutAsk.IsValid && cutAsk.Truncated && cutAsk.Line != askSim.RecentLines[0] && (cutAsk.ToResult("r3").Note ?? "").Contains(OutputCheck.AskReplacedNote),
                "흐려진 안부: 끊긴 출력의 부탁을 바꿔 써도 끊김 기록은 남김 ← " + cutAsk.Problem + " " + cutAsk.Truncated + " " + cutAsk.Line);
        askSim.RecentLines = new List<string>();
        foreach (string a in new[] { "살살 닦아 줄래?", "시간 되면 닦아 줄래?", "조심조심 닦아 줘.", "괜찮으면 닦아 줄래?", "이왕이면 닦아 줘." })
        {
            askSim.RecentLines.Add("마지막 관리가 9일 전이었어. " + a);
        }
        Expect(reviewValidator, Out("answer_status", "player", "시간 되면 닦아 줄래?"), askSim, OutputProblem.Repeated,
                "흐려진 안부: 코드의 부탁 문장까지 모두 최근 대사면 계속 반복으로 거름");
        // 바꾼 대사도 출력 검사의 길이 제한을 지킨다 — 넘는 부탁 문장은 건너뛰고 그다음 맞는 것을 고른다
        const string daysLead = "마지막 관리가 9일 전이었어.";
        askSim.RecentLines = new List<string> { daysLead + " 시간 되면 닦아 줄래?" };
        List<string> allAsks = PromptAssembler.AskFallbackCandidates(askSim, daysLead, askSim.RecentLines, int.MaxValue);
        int shortAllowance = daysLead.Length + 1 + "살살 닦아 줄래?".Length;   // 짧은 부탁 문장(9자)만 드는 길이
        string firstAsk = allAsks.Count > 0 ? allAsks[0] : null;
        string expectedShort = allAsks.FirstOrDefault(a => daysLead.Length + 1 + a.Length <= shortAllowance);
        string pickedShort = PromptAssembler.AskFallbackAvoiding(askSim, daysLead, askSim.RecentLines, shortAllowance);
        Check(firstAsk != null && daysLead.Length + 1 + firstAsk.Length > shortAllowance && expectedShort != null && pickedShort == expectedShort && pickedShort != firstAsk,
                "흐려진 안부: 길이 제한을 넘는 앞 순번의 부탁 문장('" + firstAsk + "')을 건너뛰고 드는 것을 고름 ← '" + pickedShort + "'");
        Check(PromptAssembler.AskFallbackAvoiding(askSim, daysLead, askSim.RecentLines, 10) == null, "흐려진 안부: 드는 부탁 문장이 없으면 null");
        // 바꾼 대사도 모델이 쓴 것처럼 모든 검사를 거친다 — 낯선 상대의 닉네임이 첫 낱말과 같으면("괜찮으면") 그 부탁 문장은 호칭 검사에 걸려 건너뛰고 다음 것을 쓴다.
        // 자르지 않았으므로 '잘라 씀' 메모는 붙지 않고, 바꾼 것은 따로 적힌다
        askSim.Nickname = "괜찮으면";
        askSim.RecentLines = new List<string> { daysLead + " 시간 되면 닦아 줄래?" };
        OutputCheck nicknameAsk = reviewValidator.Check(Out("answer_status", "player", "시간 되면 닦아 줄래?"), askSim);
        string nicknameNote = nicknameAsk.IsValid ? nicknameAsk.ToResult("r2").Note : null;
        Check(nicknameAsk.IsValid && !nicknameAsk.Line.Contains("괜찮으면") && !nicknameAsk.Trimmed && nicknameNote != null
                && nicknameNote.Contains(OutputCheck.AskReplacedNote) && !nicknameNote.Contains("잘라"),
                "흐려진 안부: 바꿀 부탁 문장도 모든 검사를 거쳐 통과한 것만 쓰고, 자르지 않았으면 '잘라 씀'을 적지 않음 ← " + nicknameAsk.Line + " " + nicknameAsk.Problem + " / " + nicknameNote);
        askSim.Nickname = null;
        // 2026-11-24: 앞 문장까지 포함한 전체 대사로 본다 — 앞 문장이 다르면 부탁 부분이 같아도 다른 대사, 꼴이 같으면(날 수만 다름) 같은 대사
        askSim.RecentLines = new List<string> { "몸이 흐려졌어. 시간 되면 닦아 줄래?", "다시 봉인될 만큼 흐려졌어. 시간 되면 닦아 줄래?" };
        OutputCheck otherLeadAsk = reviewValidator.Check(Out("answer_status", "player", "시간 되면 닦아 줄래?"), askSim);
        Check(otherLeadAsk.IsValid && otherLeadAsk.Line == "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?",
                "흐려진 안부: 앞 문장이 다른 최근 대사와는 부탁 부분이 같아도 반복으로 거르지 않음 ← " + otherLeadAsk.Problem + " " + otherLeadAsk.Detail);
        askSim.RecentLines = new List<string> { "마지막 관리가 12일 전이었어. 시간 되면 닦아 줄래?" };
        OutputCheck otherDaysAsk = reviewValidator.Check(Out("answer_status", "player", "시간 되면 닦아 줄래?"), askSim);
        Check(otherDaysAsk.IsValid && otherDaysAsk.Line != "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?",
                "흐려진 안부: 날 수만 다른 같은 꼴의 앞 문장 + 같은 부탁은 반복으로 보고 다른 부탁 문장으로 바꿈 ← " + otherDaysAsk.Line);
        Check(PromptAssembler.SimilarLine("몸이 흐려지다 못해 봉인됐어. 살살 깨워 줄래?", "몸이 흐려지다 못해 봉인됐어. 괜찮으면 깨워 줄래?") == null
                && NpcLineChecks.Similar("몸이 흐려지다 못해 봉인됐어. 살살 깨워 줄래?", "몸이 흐려지다 못해 봉인됐어. 괜찮으면 깨워 줄래?") != null
                && PromptAssembler.SimilarLine("몸이 흐려졌어. 살살 닦아 줄래?", "마지막 관리가 9일 전이었어. 살살 닦아 줄래?") == null
                && PromptAssembler.SimilarLine("마지막 관리가 {날수}일 전이었어. 살살 닦아 줄래?", "마지막 관리가 9일 전이었어. 살살 닦아 줄래?") != null
                && PromptAssembler.SimilarLine("어서 와, 반가워!", "어서 와, 반가워!") != null && PromptAssembler.SimilarLine("어서 와, 반가워!", "드디어 찾았네!") == null,
                "SimilarLine: 같은 앞 문장은 부탁 부분끼리(전체로 보면 '시작이 같음'으로 걸리던 것), 다른 앞 문장은 전체끼리, 흐려진 안부가 아니면 Similar 와 같음");
        // 2026-11-17 22:27 시험 뒤(2): 플레이어에게 플레이어를 남 얘기하지 않음, 자기 것을 '그 자개'라고 하지 않음
        string droppedName = NpcLineChecks.NormalizeSpeech("오랜만에 도윤을 찾아줘서 고마워!", "반말", "밤바다", null, "도윤", null, "도윤", true);
        string droppedYou = NpcLineChecks.NormalizeSpeech("오랜만에 너를 찾아줘서 고마워!", "반말", "밤바다", null, "도윤", null, "도윤", true);
        Check(droppedName == "이렇게 찾아줘서 고마워!" && droppedYou == "이렇게 찾아줘서 고마워!"
                && NpcLineChecks.NormalizeSpeech("발굴자가 날 관리해줘서 고마워!", "반말", "밤바다", null, null, null, "발굴자") == "날 관리해줘서 고마워!",
                "\"오랜만에 도윤을 찾아줘서\": 플레이어 이름·2인칭이 주어·목적어로 들어가면 이름으로 바꾸지 않고 지움, '오랜만에'는 '이렇게'로 (2026-11-26) ← " + droppedName + " / " + droppedYou);
        Check(NpcLineChecks.DropPlayerReference("고마워, 도윤!", "도윤") == "고마워, 도윤!" && NpcLineChecks.DropPlayerReference("도윤아 안녕, 반가워.", "도윤") == "도윤아 안녕, 반가워."
                && NpcLineChecks.DropPlayerReference("도윤이 보고 싶었어.", "도윤") == "보고 싶었어." && NpcLineChecks.DropPlayerReference("도윤이야, 반가워.", "도윤") == "도윤이야, 반가워.",
                "부르는 말(도윤아·도윤이야·고마워, 도윤!)은 두고, 이어지는 말이 있는 주어·목적어만 지움");
        Check(NpcLineChecks.PlayerThirdPerson("정말 고마워, 도윤을!", "도윤") != null && NpcLineChecks.PlayerThirdPerson("도윤한테 고마워", "도윤") != null
                && NpcLineChecks.PlayerThirdPerson("도윤아, 고마워!", "도윤") == null, "고친 뒤에도 남은 남 얘기식 이름은 거름");
        var ownThings = new List<string> { "자개", "옻칠", "몸" };
        Check(NpcLineChecks.FixCraftSpectator(NpcLineChecks.FixOwnPossessive("그 자개 공들여 만들었네", ownThings)) == "내 자개 공들여 만들었어"
                && NpcLineChecks.FixOwnPossessive("이 자개는 사흘 전 자랑했어", ownThings) == "내 자개는 사흘 전 자랑했어"
                && NpcLineChecks.FixOwnPossessive("그 모습이 보기 좋아", ownThings) == "그 모습이 보기 좋아"
                // 2026-11-19: 앞에 아무것도 없는 자기 것 + 솜씨 낱말은 '내'를 붙인다. 주어로 쓴 것(남의 솜씨처럼 말한 것)은 주체 검사가 거른다
                && NpcLineChecks.FixOwnPossessive("기억난다, 자개 공들여 만들었다고 자랑했던 일", ownThings) == "기억난다, 내 자개 공들여 만들었다고 자랑했던 일"
                && NpcLineChecks.FixOwnPossessive("오, 자개가 정말 정성스럽게 만들어졌네.", ownThings) == "오, 자개가 정말 정성스럽게 만들어졌네."
                && NpcLineChecks.FixOwnPossessive("자개 반짝여서 좋아", ownThings) == "자개 반짝여서 좋아"
                && NpcLineChecks.FixOwnPossessive("몸 정성껏 닦았어", ownThings) == "몸 정성껏 닦았어" && NpcLineChecks.FixCraftSpectator("오늘은 기분이 좋네.") == "오늘은 기분이 좋네.",
                "\"그 자개 공들여 만들었네\": 자기 것은 '그·이'가 아니라 '내'로, 자기 솜씨를 구경하듯 '~었네'로 끝내지 않음 (자개 주인을 플레이어로 가정한 말)");
        // 2026-11-17 22:27 시험 뒤: 인사의 지어낸 사정, 부탁 문장 꼴, 겹친 '또', 오타
        Check(NpcLineChecks.FixGreetingTail("왔구나, 반가워, 무슨 일인지 궁금하네.") == "왔구나, 반가워."
                && NpcLineChecks.FixGreetingTail("와, 반가워. 뭘 찾으러 왔어?") == "와, 반가워."
                && NpcLineChecks.FixGreetingTail("어서 와 도윤아, 오늘은 무슨 일이 있길래 찾아왔어?") == "어서 와 도윤아."
                && NpcLineChecks.FixGreetingTail("또 와줘서 고마워, 향로랑 친구들 보고 싶었어?") == "또 와줘서 고마워."
                && NpcLineChecks.FixGreetingTail("안녕, 반가워?") == "안녕, 반가워!"
                && NpcLineChecks.FixGreetingTail("어서 와, 반가워!") == "어서 와, 반가워!",
                "인사에 붙은 지어낸 사정·캐묻기 마디는 지우고 반가움 마디만 남김");
        Check(NpcLineChecks.GreetingProbe("안녕, 오늘은 좀 일찍 왔구나.", NpcActions.Greet) != null && NpcLineChecks.GreetingProbe("와, 처음 온 친구야?", NpcActions.WanderGreet) != null
                && NpcLineChecks.GreetingProbe("어서 와, 반가워!", NpcActions.Greet) == null && NpcLineChecks.GreetingProbe("무슨 일이야?", NpcActions.ThankCalm) == null,
                "다 지워도 남는 지어낸 사정은 인사 행동에서만 거름");
        Check(NpcLineChecks.GreetingProbe("나를 찾으러 왔구나!", NpcActions.Greet) == null && NpcLineChecks.GreetingProbe("나를  찾으러 왔구나!", NpcActions.Greet) == null
                && NpcLineChecks.GreetingProbe("날\t찾으러 왔네.", NpcActions.Greet) == null && NpcLineChecks.GreetingProbe("뭘   찾으러 왔어?", NpcActions.Greet) != null,
                "'날·나를 찾으러'는 띄어쓰기가 몇 칸이어도 반가움, '뭘 찾으러'는 계속 캐묻기로 거름");
        Check(NpcLineChecks.GreetingProbe("전날 찾으러 왔구나.", NpcActions.Greet) != null && NpcLineChecks.GreetingProbe("하나를 찾으러 왔어?", NpcActions.Greet) != null
                && NpcLineChecks.GreetingProbe("어, 날 찾으러 왔구나!", NpcActions.Greet) == null,
                "'날·나를'이 따로 선 낱말일 때만 반가움 — '전날 찾으러'·'하나를 찾으러'는 캐묻기로 거름");
        Check(NpcLineChecks.IsCleanAsk("시간 되면 닦아 줄 수 있어?") && NpcLineChecks.IsCleanAsk("살살 깨워줘.") && NpcLineChecks.IsCleanAsk("오늘은 닦아 줄래?")
                && !NpcLineChecks.IsCleanAsk("괜찮으면 도와줄래?") && !NpcLineChecks.IsCleanAsk("조심조심 들어와, 내 마음을 좀 닦아줄래?") && !NpcLineChecks.IsCleanAsk("이왕이면 닦아줄게, 몸이 많이 흐려 보여서 걱정이야.")
                && !NpcLineChecks.IsCleanAsk("조심조심 찾아와 줘서 고마워, 잠깐 깨워줄 수 있을까?"),
                "부탁 문장은 '(말머리) 닦아·깨워 줄래?' 꼴만 통과, 그 밖은 코드가 채움");
        Check(NpcLineChecks.FixTypos(NpcLineChecks.FixLongAbsence("또 왔네, 오랜만에 와서 반갑아!", "어제")) == "또 왔네, 이렇게 와서 반가워!", "이미 '또'가 있으면 '오랜만에'를 '또'로 바꾸지 않고 '이렇게'로 (\"또 왔네, 또 와서\" 겹침 방지, 2026-11-26 전에는 지웠다)");
        Check(NpcLineChecks.ReversedCall("드디어 도윤을 만나러 왔다니 정말 반갑다!", "도윤") != null && NpcLineChecks.ReversedCall("발굴자를 보러 왔구나.", "발굴자") != null && NpcLineChecks.ReversedCall("도윤이 만나러 왔구나.", "도윤") == null,
                "도깨비가 플레이어를 '만나러 왔다'고 하면 주체가 뒤바뀐 말");
        // 2026-11-17 22:07 시험 뒤: 전시관 인상 말하기·부탁 빠짐
        var impressionFilter = new NpcLineFilter(forbidden);
        Check(impressionFilter.Find("전시관이 참 포근하네.") != null && impressionFilter.Find("어서 와, 전시관이 정말 넓군!") != null && impressionFilter.Find("어서 와, 전시관에서 편히 쉬어.") == null
                && impressionFilter.Find("혹시 안부를 물어봐줘?") != null, "전시관의 인상을 말하는 대사(\"전시관이 참 포근하네\")는 거르고, 맞이하는 말은 통과");
        Check(!NpcLineChecks.HasAsk("안부를 물어봐줘?") && !NpcLineChecks.HasAsk("한번 살펴봐 줘.") && NpcLineChecks.HasAsk("조심조심 닦아 줘."),
                "'물어봐줘'·'살펴봐 줘'는 닦아 달라는 부탁이 아님");
        // 2026-11-17 21:45 시험 뒤: 구조 고침 — 자기 이야기의 발견 어미, 낱말을 지우는 고침, 감정 표현 줄
        Check(NpcLineChecks.DiscoveryEnding("덕분에 기쁨이 넘쳐서 폴짝폴짝 뛰는구나! 고마워!", NpcActions.ThankJoyful) == "덕분에 기쁨이 넘쳐서 폴짝폴짝 뛰는구나!"
                && NpcLineChecks.DiscoveryEnding("왔구나, 반가워!", NpcActions.Greet) == null && NpcLineChecks.DiscoveryEnding("관리해 줘서 고마워!", NpcActions.ThankJoyful) == null
                && NpcLineChecks.DiscoveryEnding("너도 정성들여 만들었구나.", NpcActions.RecallTalk) != null,
                "감사·안부·기억(자기 이야기)에 '~구나'를 쓰면 거름, 인사('왔구나')는 통과");
        string[] absenceGot =
        {
            NpcLineChecks.NormalizeSpeech("어서 왔구나! 오랜만에 보네, 도윤아.", "반말", "말발굽", null, "도윤", null, "도윤", true),
            NpcLineChecks.NormalizeSpeech("오랜만에 왔구나, 반가워!", "반말", "말발굽", null, null, null, "발굴자", true),
            NpcLineChecks.NormalizeSpeech("오랜만에 보니 좋아.", "반말", "말발굽", null, null, null, "발굴자", true),
            NpcLineChecks.NormalizeSpeech("오랜만에 만나서 반가워!", "반말", "말발굽", null, null, null, "발굴자", true)
        };
        Check(absenceGot[0] == "어서 와! 반가워, 도윤아." && absenceGot[1] == "이렇게 왔구나, 반가워!" && absenceGot[2] == "만나니 좋아." && absenceGot[3] == "이렇게 만나서 반가워!",
                "'오랜만에'는 움직임말 앞에서 '이렇게'로 바꾸고(2026-11-26), \"오랜만에 보네\"는 \"반가워\"로 바꿔 토막(\"보네\")을 남기지 않음 (22:07 시험: 남겨 두자 거르고 다시 만들어 시도가 늘었다) ← "
                + string.Join(" / ", absenceGot));
        Check(!new PromptAssembler(personas, actions).SystemFor(8).Contains("감정 표현:") && !new PromptAssembler(personas, actions).SystemFor(9).Contains("감정 표현:"),
                "시스템 메시지에 '감정 표현' 줄이 없음 (어흠·히힛을 말 가운데에 끼우거나 몸짓을 서술하게 하던 줄)");
        // 2026-11-17 21:27 시험: 어색한 대사 3종과 재시도(어미 섞임 '께서')를 줄이는 고침
        Check(NpcLineChecks.NormalizeSpeech("발굴자께서 와 주셔서 고마워.", "반말", "향산이", null, null, null, "발굴자") == "와 줘서 고마워."
                && NpcLineChecks.NormalizeSpeech("도윤님께서 오셨네, 도윤님께 말할게.", "반말", "향산이", null, "도윤", null, "도윤") == "왔네, 말할게.",
                "호칭에 붙은 '께서'·'께'는 반말로 고친 뒤 남 얘기가 되지 않게 지움 (다시 만들지 않는다)");
        Check(NpcLineChecks.FixTodayAlso("마지막 관리가 16일 전이라서, 오늘도 향로를 닦아 줘.") == "마지막 관리가 16일 전이라서, 오늘은 향로를 닦아 줘.",
                "부탁·기록 없는 인사의 '오늘도'는 '오늘은'으로");
        var todayAsk = Request(2, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        todayAsk.Situation = "주인이 안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다. 주인에게 닦아 달라고 부탁한다.";
        todayAsk.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        Check(new NpcOutputValidator(new NpcLineFilter(forbidden), personas).Check(Out("answer_status", "player", "오늘도 닦아 줄래?"), todayAsk).Line == "몸이 흐려졌어. 오늘은 닦아 줄래?", "흐려진 안부의 '오늘도'를 고쳐 통과");
        Check(!PromptAssembler.RuleBond.Contains("호칭") && Array.IndexOf(new[] { "덕분에", "정말", "훨씬", "몸이", "개운하게", "깨끗하게" }, "이제") < 0,
                "'이제 관리해 줘서 고마워'를 낳는 첫 낱말 '이제'는 감사 첫 낱말에서 뺐음 (정말로 대체)");
        // 2026-11-17 21:09 시험: 모델이 읽는 글의 '주인'을 호칭(발굴자·닉네임)으로 — "주인"을 읽은 모델이 하인처럼 높임을 썼다
        Check(NpcLineChecks.OwnerToCall("주인이 안부를 물었다. 주인에게 닦아 달라고 부탁한다.", "발굴자") == "발굴자가 안부를 물었다. 발굴자에게 닦아 달라고 부탁한다."
                && NpcLineChecks.OwnerToCall("주인이 안부를 물었다. 주인을 보고 주인과 주인의 일, 주인께서 주인은 주인도", "도윤") == "도윤이 안부를 물었다. 도윤을 보고 도윤과 도윤의 일, 도윤이 도윤은 도윤도"
                && NpcLineChecks.OwnerToCall("주인공과 집주인은 그대로, 주인이다", "도윤") == "주인공과 집주인은 그대로, 주인이다",
                "'주인'은 호칭으로, 조사는 받침에 맞춤 ('주인공'·'집주인'은 그대로)");
        ReactionRequest namedAsk = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        namedAsk.Nickname = "도윤";
        namedAsk.Intimacy = NpcAddress.NicknameLevel;
        namedAsk.Situation = "주인이 아침에 찾아왔다.";
        string namedUser = new PromptAssembler(personas, actions).Build(namedAsk).User;
        Check(namedUser.StartsWith("지금 상대: 도윤(한 번 불러 준다)\n대하는 태도: ") && !namedUser.Contains("호칭:") && namedUser.Contains("상황: 아침에 찾아왔다.") && !namedUser.Contains("주인") && !namedUser.Contains("도윤이"),
                "프롬프트에 '주인'도 상대 3인칭도 없음: 호칭은 지금 상대 줄에만, 상황은 주어 없이 (2026-12-04 — \"도윤이 아침에 찾아왔다\"를 읽고 \"도윤이 와서\"처럼 옮겼다) ← " + namedUser);
        Check(!new PromptAssembler(personas, actions).SystemFor(8).Contains("주인") && PromptAssembler.RuleRole.Contains("상대가 너를 닦아") && !PromptAssembler.FlavorsEnabled,
                "시스템 규칙에도 '주인'이 없고(상대), 곁들일 거리 줄은 싣지 않음");
        Check(NpcLineChecks.NormalizeSpeech("환영해, 전시관 구경 즐기길 바래.", "반말", "향산이") == "환영해, 전시관 구경 즐기길 바라."
                && NpcLineChecks.NormalizeSpeech("몇일 됬어, 금새 왔네.", "반말", "향산이") == "며칠 됐어, 금세 왔네.",
                "흔한 오탈자는 다시 만들지 않고 고침 (바래→바라·몇일→며칠·됬→됐)");
        ReactionRequest careFact = Request(9, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful);
        careFact.Situation = "주인이 관리해 주었다.";
        careFact.Facts.Add(new Fact(NpcFactKeys.CareResult, "재봉인→선명"));
        Check(!new PromptAssembler(personas, actions).Build(careFact).User.Contains("재봉인"), "관리 결과 사실(재봉인→선명)을 싣지 않음 (\"재봉인이 선명해졌네\"로 옮겼다)");
        // 흐려진 안부는 사실을 하나만 말한다: 요청마다 번갈아 "상태"(Variation 짝수) 또는 "마지막 관리가 며칠 전"(홀수) 한 가지만 프롬프트에 싣는다
        var askAssembler = new PromptAssembler(personas, actions);
        ReactionRequest askFacts = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        askFacts.Situation = "주인이 안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다. 주인에게 닦아 달라고 부탁한다.";
        askFacts.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        askFacts.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "9"));
        askFacts.Variation = 0;
        string stateUser = askAssembler.Build(askFacts).User;
        askFacts.Variation = 1;
        string daysUser = askAssembler.Build(askFacts).User;
        Check(stateUser.Contains("상황: 찾아왔다.\n이미 한 말: 몸이 흐려졌어.\n") && !stateUser.Contains("알고 있는 것") && !stateUser.Contains("마지막 관리") && !stateUser.Contains("몸 상태:")
                && stateUser.Contains("할 일: 첫 낱말에 이어, '닦아 줘.'처럼 직접 부탁한다") && !stateUser.Contains("달라고")
                && stateUser.Contains("대사: 한국어 반말, 12자 이내, 첫 낱말로 시작, 부탁 한 문장"),
                "상태 요청(짝수): 사실 문장은 코드가 '이미 한 말'로 말하고 모델은 부탁 한 문장만 ← " + stateUser);
        Check(daysUser.Contains("상황: 찾아왔다.\n이미 한 말: 마지막 관리가 9일 전이었어.\n") && !daysUser.Contains("안부를 물") && !daysUser.Contains("몸이 흐려") && !daysUser.Contains("몸 상태:") && daysUser.Contains("첫 낱말: ")
                && !daysUser.Contains("며칠 전"),
                "며칠 전 요청(홀수): 서버가 준 값 N(9)으로 코드가 만든 사실 문장 ← " + daysUser);
        askFacts.Variation = 2;
        string state2 = askAssembler.Build(askFacts).User;
        askFacts.Variation = 3;
        string days2 = askAssembler.Build(askFacts).User;
        Check(state2.Contains("이미 한 말: 몸이 많이 흐려졌어.") && days2.Contains("이미 한 말: 관리받은 지 9일이 지났어."), "같은 요청이 거듭되면 앞 문장의 표현도 바뀜");
        Check(PromptAssembler.LinePrefix(askFacts) == "관리받은 지 9일이 지났어." && PromptAssembler.AskTask(askFacts) == "첫 낱말에 이어, '닦아 줄래?'처럼 직접 부탁한다",
                "LinePrefix·AskTask 가 프롬프트와 같은 값을 돌려줌");
        // 재봉인은 깨워 달라고
        ReactionRequest resealedAsk = Request(2, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        resealedAsk.Facts.Add(new Fact(NpcFactKeys.Clarity, "재봉인"));
        Check(PromptAssembler.LinePrefix(resealedAsk) == "몸이 흐려지다 못해 봉인됐어." && PromptAssembler.AskTask(resealedAsk) == "첫 낱말에 이어, '깨워 주면 좋겠어.'처럼 직접 부탁한다", "재봉인: 깨워 달라고 이어 부탁");
        askFacts.Variation = 1;
        // 검사기: 코드가 정한 앞 문장 + 모델의 부탁 문장
        var prefixValidator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        OutputCheck joined = prefixValidator.Check(Out("answer_status", "player", "오늘도 닦아 줄래?"), askFacts);
        Check(joined.IsValid && joined.Line == "마지막 관리가 9일 전이었어. 오늘은 닦아 줄래?", "모델의 부탁 문장 앞에 코드의 사실 문장을 붙임 ← " + joined.Line + " " + joined.Detail);
        // 22:07 시험 뒤: 거르고 다시 만들지 않고 코드가 부탁 문장을 채운다 (사실 문장은 이미 코드가 말했다)
        string filled = "마지막 관리가 9일 전이었어. " + PromptAssembler.AskFallback(askFacts);
        OutputCheck twoFacts = prefixValidator.Check(Out("answer_status", "player", "몸이 흐려져서 닦아 줄래?"), askFacts);
        Check(twoFacts.IsValid && twoFacts.Line == filled, "며칠 전 요청에서 모델이 상태까지 말하면 사실이 둘이라 모델의 부분을 코드의 부탁 문장으로 바꿈 ← " + twoFacts.Line + " " + twoFacts.Detail);
        OutputCheck noAsk = prefixValidator.Check(Out("answer_status", "player", "스스로 해야 해."), askFacts);
        Check(noAsk.IsValid && noAsk.Line == filled && NpcLineChecks.HasAsk(noAsk.Line), "부탁이 없으면 코드가 채움 (지어낸 설정으로 새지 않고 다시 만들지도 않음) ← " + noAsk.Line);
        OutputCheck echoed = prefixValidator.Check(Out("answer_status", "player", "혹시 안부를 물어봐줘?"), askFacts);
        Check(echoed.IsValid && echoed.Line == filled, "22:07 시험 \"혹시 안부를 물어봐줘?\"는 부탁이 아니라 코드가 채움 ← " + echoed.Line);
        Check(PromptAssembler.AskFallback(askFacts).Contains("닦아") && PromptAssembler.AskFallback(resealedAsk).Contains("깨워"), "채우는 부탁은 재봉인이면 깨워, 아니면 닦아");
        askFacts.Variation = 1;
        askFacts.Facts.RemoveAll(f => f.Key == NpcFactKeys.LastCareDaysAgo);
        Check(PromptAssembler.LinePrefix(askFacts) == "몸이 흐려졌어." && !askAssembler.Build(askFacts).User.Contains("지났"), "마지막 관리 사실이 없으면 홀수 요청도 상태");
        Check(NpcLineChecks.MixedAskFacts("마지막 관리가 9일 전이었어, 흐려져서 닦아 줄래?") && NpcLineChecks.MixedAskFacts("흐려진 몸이지만, 마지막 관리가 9일 전이라 닦아 줘.")
                && !NpcLineChecks.MixedAskFacts("마지막 관리가 9일 전이었어. 닦아 줄래?") && !NpcLineChecks.MixedAskFacts("몸이 흐려졌어. 닦아 줄래?"),
                "상태와 며칠 전을 함께 말하면 안전망이 걸러 다른 사실로 다시 만든다");
        // 2026-11-17 20:39 시험: 두 문장으로 길어져 시간·반복·길이가 나빠졌다 — 상황에 맞는 한 문장으로 줄인다. "발굴자를 불러서"처럼 플레이어를 부른 것으로 뒤바뀐 말은 거른다
        Check(NpcLineChecks.KeepOneSentence("자꾸 흐려져서 몸이 무거워. 깨끗해질 수 있게 닦아 줄래?", true) == "깨끗해질 수 있게 닦아 줄래?"
                && NpcLineChecks.KeepOneSentence("많이 흐려졌어. 마지막 관리는 9일 전이었어. 닦아줘.", true) == "마지막 관리는 9일 전이었어. 닦아줘."
                && NpcLineChecks.KeepOneSentence("이대로 흐려지다니 안타까워. 몸이 무거워.", true) == "이대로 흐려지다니 안타까워. 몸이 무거워."
                && NpcLineChecks.KeepOneSentence("왔구나, 반가워! 오늘도 수고 많았어.", false) == "왔구나, 반가워!"
                && NpcLineChecks.KeepOneSentence("고마워. 몸이 선명해졌어.", false) == "고마워. 몸이 선명해졌어."
                && NpcLineChecks.KeepOneSentence("한 문장이야.", false) == "한 문장이야."
                && NpcLineChecks.KeepOneSentence("몸이 반짝반짝해져서 기뻐! 발굴자가 관리해 줘서 고마워!", false) == "발굴자가 관리해 줘서 고마워!"
                && NpcLineChecks.KeepOneSentence("훨씬 더 깨끗해진 것 같아. 이틀 전에 관리받아서 고마워.", false) == "이틀 전에 관리받아서 고마워.",
                "두 문장 이상이면 줄이기: 부탁이 든 문장, 앞 문장에 며칠 전 사실이 있으면 그것과 함께, 너무 짧으면 첫 문장과 함께 (부탁이 없으면 그대로 두어 부탁 없음으로 거름)");
        Check(NpcLineChecks.ReversedCall("안녕, 발굴자를 불러서 반가워.", "발굴자") == "발굴자를 불러"
                && NpcLineChecks.ReversedCall("도윤을 부르니 반가워.", "도윤") == "도윤을 부르"
                && NpcLineChecks.ReversedCall("발굴자가 나를 불러서 반가워.", "발굴자") == null
                && NpcLineChecks.ReversedCall("반가워, 도윤아!", "도윤") == null,
                "플레이어를 목적어로 부르는 말(주체 뒤바뀜)만 잡음");
        // 대사 줄: 15자 이하(탭 인사·손님 관람)는 "(짧아도 된다)" 없이 첫 낱말로 시작하는 한 문장, 흐려진 안부는 끝을 부탁으로
        var ruleAssembler = new PromptAssembler(personas, actions);
        ReactionRequest tapRule = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        string tapUser = ruleAssembler.Build(tapRule).User;
        Check((tapUser + "\n").Contains("대사: 한국어 반말, 15자 이내, 첫 낱말로 시작하는 한 문장\n") && !tapUser.Contains("(짧아도 된다)"),
                "탭 인사의 대사 줄: 짧아도 된다는 말 없이 첫 낱말로 시작하는 한 문장 ← " + tapUser);
        ReactionRequest fadedRule = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        fadedRule.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        string fadedUser = ruleAssembler.Build(fadedRule).User;
        Check(fadedUser.Contains("대사: 한국어 반말, 12자 이내, 첫 낱말로 시작, 부탁 한 문장") && !fadedUser.Contains("닦아 줄래"), "흐려진 안부의 대사 줄: 이어지는 부탁 한 문장만 (끝말은 정하지 않음) ← " + fadedUser);
        ReactionRequest clearRule = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        clearRule.Facts.Add(new Fact(NpcFactKeys.Clarity, "선명"));
        Check(!ruleAssembler.Build(clearRule).User.Contains("부탁한다"), "선명한 안부에는 부탁 줄이 없음");
        Check(NpcLineChecks.NormalizeSpeech("개운해, 주인이 관리해 줘서 고마워.", "반말", null, null, null, null, "도윤") == "개운해, 관리해 줘서 고마워."
                && NpcLineChecks.NormalizeSpeech("개운해, 주인이 관리해 줘서 고마워.", "반말", null) == "개운해, 네가 관리해 줘서 고마워.",
                "'주인이'도 호칭으로 (호칭을 넘기지 않으면 예전처럼 '네가')");
        // 2026-11-17 시험(64건): 호칭을 지우다 쉼표가 사라져 마디가 붙고, 높임이 남고, 자기 몸을 '몸 상태'로 재고, 손님에게 "구경해 줘"라고 했다
        Check(NpcLineChecks.NormalizeSpeech("오늘 자개가 정말 예쁘네, 주인님 덕분에 빛이 나요.", "반말", null) == "오늘 자개가 정말 예쁘네, 덕분에 빛이 나."
                && NpcLineChecks.NormalizeSpeech("개운해, 주인님 덕분에 기분이 한결 좋아졌어.", "반말", null) == "개운해, 덕분에 기분이 한결 좋아졌어."
                && NpcLineChecks.NormalizeSpeech("개운해, 주인이 관리해 줘서 고마워.", "반말", null) == "개운해, 네가 관리해 줘서 고마워."
                && NpcLineChecks.NormalizeSpeech("점점 흐려져, 주인이 닦아 주시면 좋겠어.", "반말", null) == "점점 흐려져, 닦아 줘."
                && NpcLineChecks.NormalizeSpeech("고마워, 주인님! 안녕, 주인님, 반가워.", "반말", null) == "고마워! 안녕, 반가워.",
                "호칭을 지워도 뒤에 말이 이어지면 쉼표를 남기고, 끝에 붙은 호칭은 쉼표째 지움");
        Check(NpcLineChecks.NormalizeSpeech("와, 아침부터 나를 부르시다니 반갑습니다!", "반말", "말발굽") == "와, 아침부터 나를 부르다니 반가워!"
                && NpcLineChecks.NormalizeSpeech("그때 얼마나 공들였는지 보여드릴 수 있어서 뿌듯했어요.", "반말", "밤바다") == "그때 얼마나 공들였는지 보여줄 수 있어서 뿌듯했어.",
                "'부르시다니'·'보여드릴'의 높임도 풀어 줌");
        Check(NpcLineChecks.NormalizeSpeech("이틀 전에 관리받아서 몸 상태가 훨씬 더 선명해졌어요. 몸 상태는 좋아.", "반말", "구름결") == "이틀 전에 관리받아서 몸이 훨씬 더 선명해졌어. 몸은 좋아.",
                "'몸 상태가'는 '몸이'로 (자기 몸을 남이 재듯 말하지 않음)");
        Check(NpcLineChecks.NormalizeSpeech("편하게 구경해 줘, 오늘도 반갑게 인사해.", "반말", "향산이") == "편하게 구경해, 오늘도 반갑게 인사해.",
                "손님에게 '구경해 줘'는 권하는 말 '구경해'로");
        Check(NpcLineChecks.NormalizeSpeech("또 왔구나! 반가워, 오랜만이야!", "반말", "말발굽", null, null, "어제, 3일 전", "발굴자") == "또 왔구나! 반가워!"
                && NpcLineChecks.NormalizeSpeech("반가워, 오랜만이야!", "반말", "말발굽", null, null, "어제", "발굴자") == "반가워, 또 왔네!",
                "'또 왔구나'를 이미 말했으면 '오랜만이야'를 '또 왔네'로 겹쳐 쓰지 않음");
        Check(NpcLineChecks.NormalizeSpeech("환영해, 오늘 처음 온 친구야! 구경해 줘.", "반말", "향산이", null, null, "오늘", "발굴자") == "환영해, 오늘 처음 온 친구야! 구경해.",
                "'처음 온 친구야!'는 부르는 말이 아니라 서술이라 '발굴자'로 바꾸지 않음");
        // 2026-11-16 시험 S12 #1·#3·#4: 부탁하는 말의 주어 '주인이/주인님께서'는 "네가"로 바꾸지 않고 지운다. 같은 끝말을 띄어 되풀이한 것("닦아줘 줘")은 하나만 남긴다
        var careThings = new List<string> { "몸", "향" };
        Check(NpcLineChecks.NormalizeSpeech("요즘 향이 그리워서 주인이 닦아줘 줘, 나도 향산이가 다시 깨어나고 싶어.", "반말", "향산이", careThings, "도윤")
                == "요즘 향이 그리워서 닦아줘, 나도 다시 깨어나고 싶어.", "부탁의 주어 '주인이'를 지우고 '닦아줘 줘'는 하나로");
        Check(NpcLineChecks.NormalizeSpeech("혹시, 주인님께서 닦아 주시면 다시 반짝일 수 있을까요?", "반말", "향산이", careThings, "도윤")
                == "혹시 닦아 주면 다시 반짝일 수 있을까?", "부탁의 주어 '주인님께서'는 '네가'로 바꾸지 않고 지움 (앞 쉼표는 남김)");
        Check(NpcLineChecks.NormalizeSpeech("개운해! 주인이 관리해 줘서 고마워, 참새랑 놀고 싶어!", "반말", "묘작이", careThings, "도윤")
                == "개운해! 네가 관리해 줘서 고마워, 참새랑 놀고 싶어!", "고마움('줘서')의 주어는 그대로 '네가'");
        Check(NpcLineChecks.CollapseDoubleVerb("닦아줘 줘") == "닦아줘" && NpcLineChecks.CollapseDoubleVerb("와 줘") == "와 줘" && NpcLineChecks.CollapseDoubleVerb("고마워") == "고마워",
                "끝말 되풀이만 합치고 '와 줘'·'고마워'는 그대로");
        Check(NpcLineChecks.NormalizeSpeech("도시는 마시고 주시면", "반말", "말발굽") == "도시는 마시고 주면", "'도시'·'마시고'의 시는 지키고 높임만 뺌");
        // 인사말뿐인 인사는 버리지 않고 지금 상대를 부르는 말을 붙여 쓴다 (2026-11-26 기기 시험 ver8). 부를 수 없으면·감사는 예전처럼 걸림
        OutputCheck plainHello = strict.Check(Out("greet", "player", "안녕!"), Tap(8));
        Check(plainHello.IsValid && plainHello.Line == "안녕, 발굴자!" && plainHello.ToResult("x").Note.Contains("'안녕!' → '안녕, 발굴자!'"),
                "인사말뿐인 인사에 부르는 말을 붙여 통과, 메모에 남김 ← " + plainHello.Line + " " + plainHello.Problem + " " + plainHello.Detail);
        Expect(strict, Out("greet", "player", "발굴자!"), Tap(8), OutputProblem.TooPlain, "이미 부른 인사말뿐인 대사는 또 부르지 않고 걸림");
        Expect(strict, Out("thank_calm", "player", "고마워!"), Request(8, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankCalm), OutputProblem.TooPlain,
                "감사는 부르는 말을 붙이지 않고 인사말뿐으로 걸림");
        Expect(strict, Out("greet", "player", "주인님!"), Tap(8), OutputProblem.EmptyLine, "호칭만 있던 대사는 지우고 나면 빈 대사로 걸림");
        Expect(strict, Out("wander_greet", "player", "반가워! 다음에 또 와."), Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet), OutputProblem.None, "첫 방문에 '다음에 또 와'(초대)는 통과");
        ReactionRequest regularVisit = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        regularVisit.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "7"));
        Expect(strict, Out("wander_recall", "player", "안녕, 처음 온 친구라서 반가워!"), regularVisit, OutputProblem.WrongHistory, "7번 온 단골에게 '처음'이라고 하면 걸림");
        Expect(strict, Out("wander_recall", "player", "어, 또 왔네. 반가워!"), regularVisit, OutputProblem.None, "7번 온 단골에게 '또 왔네'는 통과");
        ReactionRequest firstVisit = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        firstVisit.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "1"));
        Expect(strict, Out("wander_greet", "player", "어, 또 왔구나! 반가워."), firstVisit, OutputProblem.WrongHistory, "처음 온 친구에게 '또 왔구나'라고 하면 걸림");
        Expect(strict, Out("wander_greet", "player", "처음 보는 얼굴이네. 반가워!"), firstVisit, OutputProblem.None, "처음 온 친구에게 '처음 보는 얼굴'은 통과");
        Expect(strict, Out("greet", "player", "오늘 순찰 잘 다녀왔습네까?"), Tap(8), OutputProblem.SpeechMismatch, "'~습네까'처럼 존대가 섞이면 걸림");
        Expect(strict, Out("greet", "player", "이렇게 기다리셨어."), Tap(8), OutputProblem.SpeechMismatch, "'기다리셨어'처럼 풀지 못한 높임이 섞이면 걸림");
        Check(NpcLineChecks.NormalizeSpeech("내일 또 뵙겠습니다.", "반말", "말발굽") == "내일 또 볼게." && NpcLineChecks.NormalizeSpeech("주인님을 뵈러 왔어요.", "반말", "말발굽") == "너를 보러 왔어.",
                "뵙다·뵈다 높임은 반말로 고쳐 살림 (실기기 S12 #2)");
        // 실기기 S05 #2: 처음 온 친구(방문한 날이 오늘뿐)에게 "오랜만"이라고 한 말은 거르지 않고 고친다
        Check(NpcLineChecks.NormalizeSpeech("오랜만에 와 줘서 고마워!", "반말", "향산이", null, null, "오늘") == "이렇게 와 줘서 고마워!"
                && NpcLineChecks.NormalizeSpeech("오랜만이야!", "반말", "향산이", null, null, "오늘") == "반가워!"
                && NpcLineChecks.NormalizeSpeech("오랜만에 왔네.", "반말", "향산이", null, null, "오늘, 3일 전") == "또 왔네.",
                "처음 온 친구의 '오랜만'은 고치고, 최근에 온 단골의 '오랜만에'는 '또'로");
        // 한 문장 안에서 두 글자 이상 같은 낱말이 되풀이되면 하나만 남긴다 (DropRepeatedWord)
        foreach (string[] pair in new[]
        {
            new[] { "또 왔네, 다시 왔네", "다시 왔네" },                              // 다른 마디: 짧은 마디를 통째로 지운다
            new[] { "또 왔네, 다시 왔네!", "다시 왔네!" },
            new[] { "향로를 닦아줘서 고마워, 정말 고마워!", "향로를 닦아줘서 고마워!" },  // 뒤 마디를 지우면 쉼표 대신 끝 부호를 남긴다
            new[] { "반가워, 반가워!", "반가워!" },                                  // 길이가 같으면 뒤 마디를 지운다
            new[] { "고마워 정말 고마워.", "정말 고마워." },                          // 한 마디 안: 앞 낱말만 지운다
            new[] { "또 왔네, 다시 왔네! 고마워 정말 고마워.", "다시 왔네! 정말 고마워." },  // 문장마다 따로 고친다
            new[] { "반가워, 또 왔네, 다시 왔네, 반가워!", "반가워, 다시 왔네!" },     // 되풀이가 여럿이면 모두 고친다 (먼저 나온 되풀이부터)
            new[] { "왔네! 오늘도 왔네.", "왔네! 오늘도 왔네." },                     // 다른 문장의 되풀이는 건드리지 않는다 (InnerRepeat 가 본다)
            new[] { "나는 좋아, 나는 행복해.", "나는 좋아, 나는 행복해." },           // RepeatExempt 낱말은 되풀이로 보지 않는다
            new[] { "또 와, 또 놀자.", "또 와, 또 놀자." },                           // 한 글자 낱말은 보지 않는다
            new[] { "고마워, 관리해줘서 고마웠어.", "고마워, 관리해줘서 고마웠어." },   // 꼴이 다른 낱말은 같은 말로 보지 않는다
            new[] { "안녕? 오늘도 순찰 잘 다녀왔어?", "안녕? 오늘도 순찰 잘 다녀왔어?" },
            new[] { "", "" },
            // 같은 말일 때만 지운다: 주어·대상·부정이 다르면 다른 말이라 그대로 두고 InnerRepeat 가 거른다 (CodeRabbit 리뷰)
            new[] { "나는 좋아, 너는 안 좋아.", "나는 좋아, 너는 안 좋아." },
            new[] { "좋아, 정말 안 좋아.", "좋아, 정말 안 좋아." },
            new[] { "나는 좋아 너는 안 좋아.", "나는 좋아 너는 안 좋아." },
            new[] { "관리해 줘서 고마워, 관리가 좋아서 고마워.", "관리해 줘서 고마워, 관리가 좋아서 고마워." },
            // 문장은 출력 검사와 같은 문장 끝(SentenceEnds)으로 가른다: '。'는 문장 끝, '…'는 말줄임이라 한 문장 (CodeRabbit 리뷰)
            new[] { "몸이 가벼워。 마음도 가벼워!", "몸이 가벼워。 마음도 가벼워!" },
            new[] { "고마워… 정말 고마워!", "정말 고마워!" },
            // 마디 길이는 코드 포인트로 센다: 두 마디가 4자로 같아 뒤 마디를 지운다 (UTF-16 으로 세면 이모지 마디가 5자라 앞 마디를 지웠다)
            new[] { "참 고마워, 😀 고마워!", "참 고마워!" },
        })
        {
            string dropped = NpcLineChecks.DropRepeatedWord(pair[0]);
            Check(dropped == pair[1], "한 문장 안의 낱말 되풀이: '" + pair[0] + "' → '" + pair[1] + "' ← '" + dropped + "'");
        }
        Check(NpcLineChecks.DropRepeatedWord(null) == null, "DropRepeatedWord(null) 은 null");
        Check(NpcLineChecks.NormalizeSpeech("또 왔네, 다시 왔네!", "반말", "말발굽") == "다시 왔네!", "말투 다듬기에서 '또 왔네, 다시 왔네!'는 '다시 왔네!'로");
        OutputCheck repeatFixed = strict.Check(Out("greet", "player", "향로를 닦아줘서 고마워, 정말 고마워!"), Tap(9));
        Check(repeatFixed.IsValid && repeatFixed.Line == "향로를 닦아줘서 고마워!",
                "같은 말 되풀이('정말 고마워')는 거르지 않고 짧은 마디를 지워 통과 ← " + repeatFixed.Line + " " + repeatFixed.Problem + " " + repeatFixed.Detail);
        Expect(strict, Out("greet", "player", "관리해 줘서 고마워, 관리가 좋아서 고마워."), Tap(9), OutputProblem.InnerRepeat,
                "다른 말끼리 '고마워'가 겹치면 지우지 않고 걸림 (CodeRabbit 리뷰)");
        Expect(strict, Out("greet", "player", "관리해 줘서 고마워, 관리가 좋아서 고마웠어."), Tap(9), OutputProblem.InnerRepeat,
                "꼴이 달라 지우지 못한 되풀이('관리해'·'관리가')는 걸림 (두 문장은 첫 문장 하나로 줄어든다)");
        Check(NpcLineChecks.InnerRepeat("고마워, 관리해줘서 고마웠어") == "고마웠어" && NpcLineChecks.InnerRepeat("나는 나는 좋아") == null
                && NpcLineChecks.InnerRepeat("안녕? 오늘도 순찰 잘 다녀왔어?") == null, "한 대사 안의 반복 찾기");
        OutputCheck plainDot = strict.Check(Out("greet", "player", "안녕."), Tap(8));
        Check(plainDot.IsValid && plainDot.Line == "안녕, 발굴자.", "부호는 그대로 두고 부르는 말을 붙임 ← " + plainDot.Line + " " + plainDot.Problem);
        Expect(loose, Out("wander_greet", "player", "향산이가 인사하네."), Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet),
                OutputProblem.None, "페르소나를 안 받은 검사기는 이름·어미를 보지 않음");
        // 말투 다듬기: 흔한 어미는 검사 전에 고치고, 고치지 못한 것만 어미 검사가 거른다
        // 첫 낱말 '개운하게·깨끗하게'가 꾸밀 움직임말 없이 이어진 정화 대사를 고친다 (2026-11-18 --live-store 미리 만든 대사)
        Check(NpcLineChecks.FixStarterAdverb("개운하게 덕분에 기분이 좋네", "발굴자") == "개운해, 덕분에 기분이 좋네"
                && NpcLineChecks.FixStarterAdverb("개운하게 돌아온 발굴자, 오랜만에 관리해줘서 고마워.", "발굴자") == "발굴자, 오랜만에 관리해줘서 고마워."
                && NpcLineChecks.FixStarterAdverb("개운하게 돌아온 관리님, 오랜만에 관리해줘서 고마워.", "발굴자") == "오랜만에 관리해줘서 고마워."
                && NpcLineChecks.FixStarterAdverb("개운하게 고마워!", null) == "개운해, 고마워!",
                "'개운하게' 뒤에 꾸밀 움직임말이 없으면 '개운해,'로, '돌아온 발굴자,'처럼 꾸밈말 + 부르는 말이면 그 꾸밈을 지움");
        Check(NpcLineChecks.FixStarterAdverb("개운하게 관리해줘서 고마워!", "발굴자") == "개운하게 관리해줘서 고마워!"
                && NpcLineChecks.FixStarterAdverb("깨끗하게 오랜만에 나를 관리해줘서 고마워!", "발굴자") == "깨끗하게 오랜만에 나를 관리해줘서 고마워!"
                && NpcLineChecks.FixStarterAdverb("개운하게", null) == "개운하게" && NpcLineChecks.FixStarterAdverb("덕분에 개운하게 쉬었어.", null) == "덕분에 개운하게 쉬었어.",
                "첫 마디에 꾸밀 움직임말(관리해·닦아…)이 있거나 첫 낱말이 아니면 그대로");
        Expect(strict, Out("thank_calm", "player", "개운하게 덕분에 기분이 좋네!"), Care(9), OutputProblem.None, "어색한 '개운하게 덕분에'는 고쳐 바로 씀");
        OutputCheck fixedCheck = strict.Check(Out("greet", "player", "나 왔어, 고마워요!"), Tap(9));
        Check(fixedCheck.IsValid && fixedCheck.Line == "나 왔어, 고마워!" && fixedCheck.LineBeforeSpeechFix == "나 왔어, 고마워요!"
                && (fixedCheck.ToResult("s").Note ?? "").Contains(OutputCheck.SpeechFixNote + " ('나 왔어, 고마워요!' → '나 왔어, 고마워!')"),
                "반말 도깨비의 '고마워요'는 '고마워'로 고쳐 통과, 고치기 전 대사와 Note 를 남김 ← " + fixedCheck.Line + " / " + fixedCheck.ToResult("s").Note);
        Expect(strict, Out("greet", "player", "이거 어떠세요!"), Tap(9), OutputProblem.SpeechMismatch, "반말 도깨비가 고치지 못하는 '~요'를 쓰면 걸림");
        var unfixed = new NpcOutputValidator(new NpcLineFilter(forbidden), personas) { NormalizeSpeech = false };
        Expect(unfixed, Out("greet", "player", "나 왔어, 고마워요!"), Tap(9), OutputProblem.SpeechMismatch, "말투 다듬기를 끄면 '~요'가 그대로 걸림");
        OutputCheck haoCheck = strict.Check(Out("greet", "player", "고마워요! 어흠, 왔구나."), Tap(8));
        Check(haoCheck.IsValid && haoCheck.Line == "고마워! 어흠, 왔구나.", "말발굽(반말)의 '~요'는 떼어 고쳐 통과 ← " + haoCheck.Line);
        OutputCheck untouched = strict.Check(Out("greet", "player", "어흠, 왔구나."), Tap(8));
        Check(untouched.IsValid && untouched.LineBeforeSpeechFix == null && untouched.ToResult("u").Note == null, "반말 인사는 고치지 않고 통과");
        ReactionRequest again = Tap(8);
        again.RecentLines = new List<string> { "어흠, 왔구나, 기다렸어?" };
        Expect(strict, Out("greet", "player", "어흠, 왔구나, 기다렸어? 어서 와."), again, OutputProblem.Repeated, "최근 대사와 같으면 걸림");
        Expect(loose, Out("greet", "player", "어흠, 왔구나, 기다렸어? 어서 와."), again, OutputProblem.Repeated,
                "반복은 페르소나 없이도 봄 (최근 대사만 있으면)");

        // 기본 대사와 이야기 대사도 페르소나 어미를 지킨다 (모델이 실패했을 때, 이야기 듣기 때 검사 없이 그대로 나가는 말이다)
        foreach (SpiritLines spirit in lines.spirits)
        {
            Persona owner = personas.Find(spirit.relicId);
            if (owner == null)
            {
                continue;
            }
            foreach (string line in spirit.pools.SelectMany(p => p.lines).Concat(spirit.stories ?? new List<string>()))
            {
                Check(NpcLineChecks.SpeechMatches(line, owner.endingHint, out wrong), spirit.name + " 기본 대사 어미: " + line + " ← " + wrong);
            }
        }

        // SLM 생성기: 걸리면 곁들일 거리를 바꿔 한 번 더 만든다
        var backend = new FakeBackend();
        var generator = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions), strict);
        generator.LoadAsync(CancellationToken.None).Wait();
        Check(generator.MaxAttempts == 1 && generator.BackgroundMaxAttempts == 2,
                "기본: 그 자리 생성은 다시 만들지 않음(MaxAttempts 1 — 걸리면 요청 관리자가 까먹은 말), 미리 만들기는 2번까지 (2026-12-09)");
        generator.MaxAttempts = 2; // 아래는 다시 만들기 자체를 본다
        backend.Replies.Enqueue(Out("greet", "player", "이거 어떠세요!"));
        backend.Replies.Enqueue(Out("greet", "player", "앗, 같이 놀자!"));
        ReactionRequest tap9 = Tap(9);
        tap9.RequestId = "r9";
        ReactionResult retried = Run(generator, tap9);
        List<string> tapFlavors = personas.Find(9).flavors.tap;
        Check(retried.IsSuccess && retried.Line == "앗, 같이 놀자!" && backend.Calls == 2 && tap9.Variation == 1
                && retried.Note != null && retried.Note.Contains("SpeechMismatch")
                && backend.LastPrompt.User.Contains(PromptAssembler.StarterLabel + ": " + PromptAssembler.Starter(tap9)),
                "어미가 섞이면 다음 곁들일 거리로 다시 만들어 통과한 것을 씀 ← " + retried.Note);
        backend.Calls = 0;
        backend.Reply = Out("greet", "player", "이거 어떠세요!");
        ReactionResult gaveUp = Run(generator, Tap(9));
        Check(!gaveUp.IsSuccess && gaveUp.FailReason == FailReason.InvalidOutput && backend.Calls == 2 && gaveUp.FailDetail.Contains("앞 시도 1번"),
                "MaxAttempts(2)번 모두 걸리면 InvalidOutput (요청 관리자가 기본 대사로 대신) ← " + gaveUp.FailDetail);
        generator.MaxAttempts = 1;
        backend.Calls = 0;
        Check(!Run(generator, Tap(9)).IsSuccess && backend.Calls == 1, "MaxAttempts 1 이면 다시 만들지 않음");
        generator.MaxAttempts = 2;

        // 요청 관리자: 띄운 대사를 기억해 같은 대사를 막는다
        var manager = new NpcRequestManager(generator, new RuleBasedReactionGenerator(lines, new Random(7)))
        {
            SlmTimeout = TimeSpan.FromSeconds(5)
        };
        backend.Reply = Out("greet", "player", "앗, 같이 놀자!");
        NpcResponse first = Ask(manager, Tap(9));
        NpcResponse second = Ask(manager, Tap(9));
        Check(first.ShouldShow && !first.UsedFallback && second.ShouldShow && second.UsedFallback
                && second.Note.Contains("Repeated") && second.Reaction.Line != "앗, 같이 놀자!",
                "같은 대사를 또 내면 다시 만들어 보고, 그래도 같으면 기본 대사 ← " + second.Note);
        List<string> remembered = manager.RecentLinesOf(9);
        Check(remembered.Count == 2 && remembered[0] == "앗, 같이 놀자!" && remembered[1] == second.Reaction.Line && manager.RecentLinesOf(8).Count == 0,
                "도깨비마다 띄운 대사(기본 대사 포함)를 기억함");
        ReactionRequest given = Tap(9);
        given.RecentLines = new List<string> { "저장해 둔 대사" };
        Ask(manager, given);
        Check(given.RecentLines[0] == "저장해 둔 대사" && given.RecentLines.Contains("앗, 같이 놀자!"), "게임이 넣어 둔 최근 대사는 두고 뒤에 붙임");
        Check(manager.RecentLineCount == 5, "시나리오마다 최근 대사 5개를 기억 (기본, 2026-11-26 에 10 → 5)");
        foreach (string fresh in new[] { "참새 잡으러 갈래?", "킁킁, 맛있는 냄새가 나!", "공 굴리기 하자!", "숨바꼭질 어때?",
                                         "히힛, 꼬리 잡기 놀이야!", "폴짝 뛰어 볼까?", "구름 위에서 뒹굴고 싶어!", "나비 따라 달리자!",
                                         "고양이 춤을 보여 줄게!", "오늘은 어디 탐험할까?", "수염이 간질거려!", "발톱 갈기 놀이 하자!" })
        {
            backend.Reply = Out("greet", "player", fresh);
            Ask(manager, Tap(9));
        }
        Check(manager.RecentLinesOf(9).Count == manager.RecentLineCount, "최근 대사는 RecentLineCount(5)개만 기억");

        // 기본 대사도 최근 대사와 다른 것을 고른다
        List<string> greetLines = lines.spirits.First(s => s.relicId == 9).pools.First(p => p.actionId == NpcActions.Greet).lines;
        bool avoided = true;
        for (int seed = 0; seed < 6; seed++)
        {
            ReactionRequest fallbackRequest = Tap(9);
            fallbackRequest.RequestId = "f" + seed;
            fallbackRequest.RecentLines = new List<string> { greetLines[0] };
            ReactionResult picked = new RuleBasedReactionGenerator(lines, new Random(seed)).GenerateAsync(fallbackRequest, CancellationToken.None).Result;
            avoided &= picked.IsSuccess && picked.Line != greetLines[0];
        }
        Check(avoided, "기본 대사는 최근에 띄운 것을 피함 (다른 것이 있으면)");
    }

    // 말투 다듬기: run.py 의 normalize_speech 와 같은 결과인지 (예문은 dump_expected_prompts.py 의 SPEECH_SAMPLES), 뜻대로 고치는지
    // ---------- 실기기 시험 반영 (2026-11-13) ----------

    private static void CheckDeviceFindings(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions,
                                            DefaultLineCatalog lines, List<Dictionary<string, object>> scenes, string personaJson)
    {
        Console.WriteLine("=== 실기기 시험 반영: 끌려갈 때 대사 없음·상황 설명문·기록·옛말투 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));

        // 1) 끌려갈 때(struggle)는 대사를 띄우지 않는다: 모델도 부르지 않고, 행동만 고르고, 대사는 빈 글
        foreach (Persona persona in personas.personas)
        {
            ReactionRequest drag = Request(persona.relicId, InteractionMode.Owner, NpcInputs.Drag, NpcActions.StruggleProtest, NpcActions.StrugglePlay);
            ReactionResult picked = rule.Generate(drag, CancellationToken.None);
            Check(picked.IsSuccess && picked.Line == "" && NpcActions.IsSilent(picked.ActionId) && picked.TargetId == NpcTargets.Player,
                    persona.name + " 끌려갈 때: 행동만 고르고 대사는 빈 글 ← " + picked.ActionId + "/" + picked.Line);
            Check(assembler.Build(drag) == null, persona.name + " 끌려갈 때는 프롬프트를 만들지 않음");
        }
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            Check(!spirit.pools.Any(pool => NpcActions.IsSilent(pool.actionId)), spirit.name + " 기본 대사에 끌려갈 때 대사가 없음");
        }
        ReactionResult noPersona = rule.Generate(Request(NoPersonaRelic, InteractionMode.Owner, NpcInputs.Drag, NpcActions.StruggleProtest, NpcActions.StrugglePlay),
                CancellationToken.None);
        Check(noPersona.IsSuccess && noPersona.Line == "", "페르소나 없는 도깨비도 끌려갈 때는 대사 없음");
        var mixed = new List<ActionCandidate>
        {
            new ActionCandidate(NpcActions.StruggleProtest, NpcTargets.Player), new ActionCandidate(NpcActions.Greet, NpcTargets.Player)
        };
        Check(!NpcActions.OnlySilent(new List<ActionCandidate>()) && !NpcActions.OnlySilent(null) && !NpcActions.OnlySilent(mixed)
                && NpcActions.SkipsModel(new List<ActionCandidate> { new ActionCandidate(NpcActions.TellStory, NpcTargets.Player) })
                && NpcActions.SkipsModel(new List<ActionCandidate> { new ActionCandidate(NpcActions.StrugglePlay, NpcTargets.Player) })
                && !NpcActions.SkipsModel(new List<ActionCandidate> { new ActionCandidate(NpcActions.Greet, NpcTargets.Player) }),
                "대사 없는 행동 판정 (섞이면 아님, 이야기·끌려갈 때는 모델을 건너뜀)");

        var backend = new FakeBackend { Reply = Out("struggle_play", "player", "히힛, 놀자!") };
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        ReactionResult slmTry = Run(slm, Request(9, InteractionMode.Owner, NpcInputs.Drag, NpcActions.StruggleProtest, NpcActions.StrugglePlay));
        Check(slmTry.FailReason == FailReason.Unsupported && backend.Calls == 0, "SLM 생성기는 끌려갈 때 모델을 부르지 않음 (Unsupported)");
        var manager = new NpcRequestManager(slm, rule);
        NpcResponse response = Ask(manager, Request(9, InteractionMode.Owner, NpcInputs.Drag, NpcActions.StruggleProtest, NpcActions.StrugglePlay));
        Check(response.ShouldShow && response.Note == NpcRequestManager.SilentNote && response.Reaction.Line == "" && response.UsedFallback
                && NpcActions.IsSilent(response.Reaction.ActionId) && backend.Calls == 0 && manager.RecentLinesOf(9).Count == 0,
                "요청 관리자: 끌려갈 때는 모델을 부르지 않고 대사 없는 반응 (최근 대사에도 안 남김) ← " + response.Note);

        // 2) 상황 설명문이 대사에 섞이면 거른다
        const string tapSituation = "주인이 너를 탭했다. 화면이 너에게 가까이 다가왔다.";
        ReactionRequest tap = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap.Situation = tapSituation;
        string[] narrated =
        {
            "주인이 너를 탭했다. 안녕!", "화면이 너에게 가까이 다가왔다니까.", "안녕! 화면이 너에게 가까이 다가왔어.",
            "주인이 안부를 물었다. 잘 지내.", "너는 오래 관리를 받지 못해 흐려졌다.", "(웃으며) 반가워!", "*끄덕* 왔구나", "친구는 너를 건드릴 수 없어.",
            "짧은 말풍선을 띄운다.", "반가운 마음을 담아 인사한다."
        };
        foreach (string line in narrated)
        {
            Check(filter.Find(line) != null || NpcLineChecks.CopiedFromSituation(line, tapSituation) != null, "상황 설명문·몸짓 설명은 거름: " + line);
        }
        Expect(validator, Out("greet", "player", "주인이 너를 탭했다. 화면이 너에게 가까이 다가왔다."), tap, OutputProblem.Forbidden, "탭 상황 문장을 그대로 옮기면 거름 (금칙어)");
        ReactionRequest copyOnly = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        copyOnly.Situation = "주인이 너를 불러 옆자리에 앉혔다. 고양이가 느긋하게 하품한다.";
        Expect(validator, Out("greet", "player", "옆자리에 앉아, 고양이가 느긋하게 하품한다니 좋아."), copyOnly, OutputProblem.SituationCopy,
                "금칙어가 아니어도 상황 문장 구절을 10자 넘게 옮기면 SituationCopy");
        Expect(validator, Out("greet", "player", "옆자리에 앉아 볼래? 고양이 졸려."), copyOnly, OutputProblem.None, "낱말 몇 개만 겹치면 통과");
        Check(NpcLineChecks.CopiedFromSituation("안녕", "시험") == null && NpcLineChecks.CopiedFromSituation(null, null) == null,
                "짧은 글·빈 글은 옮긴 것으로 보지 않음");
        foreach (string fine in new[] { "주인이 이름을 불러 줘서 좋아!", "관리해 줘서 고마워. 한결 가벼워졌어!", "네가 불러서 깜짝 놀랐어!", "구경 왔구나, 편하게 봐." })
        {
            Check(filter.IsAllowed(fine), "정상 대사는 상황 설명문 금칙어에 걸리지 않음: " + fine + " ← " + filter.Find(fine));
        }
        Check(filter.Find("나는 도깨비야") != null && filter.Find("마패에 깃든 정령이야") != null, "자기소개('나는 도깨비야', '깃든 정령')도 거름");

        // 2026-11-14 시험 3 (prompt_test_20261114_024003): 어색했던 대사들
        foreach (string awkward in new[]
        {
            "어서 안녕? 오늘 하루는 햇살처럼 따뜻하게 보내줄래?", "여기, 안녕! 오늘 아침에 내가 깨어났어.", "여기, 오늘 아침에 너를 탭해줘서 반가워!",
            "좋은 하루 보내!", "안녕, 전시관 구경 잘 돼? 반가워서 불렀어", "반가워, 전시관 구경 잘 해줘서 고마워.", "조금 전 관리가 안 돼서 몸이 흐려졌어.",
            "덕분에 역시 기뻐! 털이 반짝반짝해졌네~", "덕분에 닦아줘서 고마워!", "역나, 또 찾아줘서 고마워!", "이대로 흐려지면 안 되지 네가 닦아 깨워 줘.",
            "내가 만든 자개는 공들여 만들었어.", "발굴자라 불러줘서 반가워!", "찾아와서 반가워! 밤에 오는 것도 나랑 놀자고?",
            "잠깐 전 관리를 못 받아서 몸이 흐려졌어. 네가 닦아줘.", "한결 같아져서 고마워.", "오, 자개 공들여 만든 거 정말 멋지네."
        })
        {
            Check(filter.Find(awkward) != null, "어색한 대사는 금칙어로 거름: " + awkward);
        }
        foreach (string natural in new[] { "여기 있었구나, 반가워!", "한결같이 와 줘서 고마워.", "주인이라고 불러도 돼?", "안녕, 와 줘서 고마워.", "덕분에 몸이 개운해졌어.", "이틀 전에 닦아 줘서 몸 상태가 선명해.", "내 자개는 공들여 만들었어." })
        {
            Check(filter.IsAllowed(natural), "자연스러운 대사는 걸리지 않음: " + natural + " ← " + filter.Find(natural));
        }
        Check(!NpcLineChecks.HasAsk("오랜만에 깨워줘서 고마워") && !NpcLineChecks.HasAsk("닦아 줘서 고마워") && !NpcLineChecks.HasAsk("혹시, 오랜만에 깨워줘서 고마워.")
                && NpcLineChecks.HasAsk("네가 닦아줘.") && NpcLineChecks.HasAsk("깨워 줄래?") && NpcLineChecks.HasAsk("몸이 흐려졌어, 닦아줘."),
                "감사('깨워줘서'·'닦아 줘서')는 부탁이 아님, 부탁('닦아줘'·'깨워 줄래')은 부탁");
        ReactionRequest thankOnly = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        thankOnly.Situation = "주인이 안부를 물었다.";
        thankOnly.Facts.Add(new Fact(NpcFactKeys.Clarity, "재봉인"));
        OutputCheck thankFilled = validator.Check(Out("answer_status", "player", "오랜만에 깨워줘서 고마워, 덕분에 잠깐 기운이 나네."), thankOnly);
        Check(thankFilled.IsValid && thankFilled.Line.Contains("깨워") && NpcLineChecks.HasAsk(thankFilled.Line),
                "깨워 달라는 자리에서 감사만 하면 코드가 깨워 달라는 부탁을 채움 (시험 3 S12 #2) ← " + thankFilled.Line + " " + thankFilled.Detail);
        Expect(validator, Out("thank_calm", "player", "고마워."), Request(8, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankCalm), OutputProblem.TooPlain,
                "관리 감사가 '고마워.'뿐이면 TooPlain (시험 3 S07 #2)");

        // 영문·한자·행동 ID 가 섞이면 거른다
        Expect(validator, Out("greet", "player", "greet 하는 중이야!"), tap, OutputProblem.Foreign, "행동 ID(영문)가 섞이면 Foreign");
        Expect(validator, Out("greet", "player", "OK, 반가워!"), tap, OutputProblem.Foreign, "영어가 섞이면 Foreign");
        Expect(validator, Out("greet", "player", "반가워 歡迎!"), tap, OutputProblem.Foreign, "한자가 섞이면 Foreign");
        Check(!NpcLineChecks.HasForeign("반가워! 어흠~ 1,300년이나 됐어.") && !NpcLineChecks.HasForeign(null), "한글·숫자·부호만이면 통과");

        // 3) 주인 장면에서도 기록과 어긋나는 말은 거르지 않고 고친다 (기록이 없는데 "오랜만이야" → "반가워", "또 왔네" → "왔네").
        //    탭 인사 16건 중 4건이 이것으로 거르고 다시 만들다 기본 대사로 넘어갔다(2026-11-17 시험). 말투 다듬기를 끄면 예전처럼 거른다(아래)
        ReactionRequest noRecord = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        noRecord.Situation = tapSituation;
        Expect(validator, Out("greet", "player", "오랜만이야, 순찰 중이었어."), noRecord, OutputProblem.None, "기록 없는 주인 탭에 '오랜만이야'는 '반가워'로 고쳐 통과");
        var rawValidator = new NpcOutputValidator(filter, personas) { NormalizeSpeech = false };
        Expect(rawValidator, Out("greet", "player", "오랜만이야, 순찰 중이었어."), noRecord, OutputProblem.WrongHistory, "말투 다듬기를 끄면 기록 없는 주인 탭에 '오랜만이야'는 WrongHistory");
        Expect(validator, Out("greet", "player", "어, 또 왔네? 반가워."), noRecord, OutputProblem.None, "기록 없는 주인에게 '또 왔네'는 '왔네'로 고쳐 통과");
        Expect(rawValidator, Out("greet", "player", "어, 또 왔네? 반가워."), noRecord, OutputProblem.WrongHistory, "말투 다듬기를 끄면 '또 왔네'도 WrongHistory");
        OutputCheck longAbsencePlain = validator.Check(Out("greet", "player", "오래간만이네, 반가워."), noRecord);
        // 2026-12-04: 대사에 이미 '반가워'가 있으면 '반가워'를 또 넣지 않는다 (NoRecordGreeting — 예전에는 "반가워, 반가워."를 줄여 "반가워, 발굴자."가 됐다)
        Check(longAbsencePlain.IsValid && longAbsencePlain.Line == "기다렸어, 반가워.",
                "'오래간만이네'는 대사에 없는 뜻의 말('기다렸어')로 고쳐짐 ← " + longAbsencePlain.Line + " " + longAbsencePlain.Problem);
        Expect(rawValidator, Out("greet", "player", "오래간만이네, 반가워."), noRecord, OutputProblem.WrongHistory, "말투 다듬기를 끄면 '오래간만'도 WrongHistory");
        Expect(validator, Out("greet", "player", "왔구나, 순찰은 내가 했어."), noRecord, OutputProblem.None, "기록 없는 주인에게 평범한 인사는 통과");
        // 2026-11-18 22:16 시험: '오랜만'을 늘 "반가워"로 바꾸자 다른 인사들이 같은 대사로 모여 최근 대사와 같다고 걸렸다 (말발굽 탭 S23 #1·#2·#4·S24 #3).
        // 최근 대사와 겹치면 바꿔 넣는 말을 다른 것(NoRecordGreetings)으로 고른다
        ReactionRequest noRecordRecent = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        noRecordRecent.Situation = tapSituation;
        noRecordRecent.RecentLines = new List<string> { "어서 와, 반가워", "왔구나, 반가워." };
        OutputCheck variedAbsence = validator.Check(Out("greet", "player", "어서 왔구나, 오랜만에 보네"), noRecordRecent);
        Check(variedAbsence.IsValid && variedAbsence.Line == "어서 와, 기다렸어",
                "'오랜만에 보네'를 바꾼 대사가 최근 대사('어서 와, 반가워')와 같으면 다른 말('기다렸어')을 넣어 통과 ← " + variedAbsence.Line + " " + variedAbsence.Problem + " " + variedAbsence.Detail);
        OutputCheck variedAbsence2 = validator.Check(Out("greet", "player", "왔구나, 오랜만이야."), noRecordRecent);
        Check(variedAbsence2.IsValid && variedAbsence2.Line != "왔구나, 반가워.", "'오랜만이야'도 최근 대사와 겹치지 않는 말로 ← " + variedAbsence2.Line + " " + variedAbsence2.Problem);
        OutputCheck plainAbsence = validator.Check(Out("greet", "player", "어서 왔구나, 오랜만에 보네"), noRecord);
        Check(plainAbsence.IsValid && plainAbsence.Line == "어서 와, 반가워", "최근 대사와 겹치지 않으면 예전처럼 '반가워' ← " + plainAbsence.Line);
        Check(NpcLineChecks.FixNoRecord("왔구나, 오랜만에 보자! 반갑다.") == "왔구나, 기다렸어! 반갑다." && NpcLineChecks.FixNoRecord("오랜만이야!", 2) == "보고 싶었어!"
                && NpcLineChecks.FixNoRecord("오랜만이야!", 5) == "기다렸어!", "'오랜만에 보자'도 고치고, 바꿔 넣는 말은 번호로 고름 (22:16 시험 S22 #3)");
        // 2026-11-24 기기 시험: 문장 안에 남은 다른 꼴의 '오랜만'이 인사 실패(기록과 어긋남)의 첫째 원인이었다 — 지우거나 바꾼다
        var absenceCases = new[]
        {
            new[] { "드디어 오랜만에 하늘이 나를 찾았네.", "드디어 이렇게 하늘이 나를 찾았네." },   // 2026-11-26: 꾸밈말 '오랜만에'는 지우지 않고 '이렇게'로
            new[] { "오랜만이라 반가워!", "반가워!" },
            new[] { "오랜만인데 잘 지냈어?", "잘 지냈어?" },
            new[] { "와, 정말 오랜만!", "와, 반가워!" },
            new[] { "왔구나! 오랜만이네요.", "왔구나! 반가워." },
            new[] { "오랜만이구나, 기다렸어.", "반가워, 기다렸어." },
            new[] { "오랜만에 반가워!", "이렇게 반가워!" },
            new[] { "오랜만에 봤네!", "반가워!" },
            new[] { "오랫만에 왔네!", "이렇게 왔네!" },
            new[] { "오랜만이라고 해야겠다.", "오랜만이라고 해야겠다." }, // 지우면 "고 해야겠다" 토막이 남아 그대로 둔다 (출력 검사가 거른다)
            new[] { "오랜만에 보러 왔구나.", "이렇게 보러 왔구나." },  // 예전에는 지우면 "보러 왔구나"만 남아 그대로 두고 거렀다. '이렇게'로 자리를 채운다 (2026-11-26)
            new[] { "오랜만에, 반가워!", "반가워!" },                  // 꾸밀 말이 없으면(쉼표 앞) 예전처럼 지운다
            new[] { "오랜만에 이렇게 와 줘서 고마워.", "이렇게 와 줘서 고마워." },   // '이렇게 이렇게'가 되지 않게
            new[] { "오랜만에야 왔구나.", "오랜만에야 왔구나." },      // 뒤에 글자가 붙은 꼴: 지우면 "야 왔구나" 토막이 남아 그대로 둔다
            new[] { "오랜만이라 그런지 반가워!", "반가워!" },          // 마디 뒤의 이어 주는 말까지 지운다 ("그런지 반가워!" 토막이 남지 않게)
            new[] { "오랜만이어서 그래서, 기다렸어.", "기다렸어." }
        };
        foreach (string[] c in absenceCases)
        {
            string fixedAbsence = NpcLineChecks.FixNoRecord(c[0]);
            Check(fixedAbsence == c[1], "기록 없는 '오랜만' 고침: '" + c[0] + "' → '" + c[1] + "' ← " + fixedAbsence);
        }
        Check(NpcLineChecks.FixLongAbsence("오랜만이라 반가워!", "오늘, 어제") == "반가워!" && NpcLineChecks.FixLongAbsence("정말 오랜만이구나!", "오늘, 2일 전") == "정말 또 왔네!"
                && NpcLineChecks.FixLongAbsence("오랜만인데 반가워!", "오늘") == "반가워!",
                "손님 장면(최근 방문 7일 안·첫 방문)도 문장 안의 '오랜만' 마디를 고침");
        ReactionRequest withCare = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        withCare.Situation = "주인이 안부를 물었다.";
        withCare.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "9"));
        Expect(validator, Out("answer_status", "player", "오랜만이야, 나 별일 없어."), withCare, OutputProblem.None, "마지막 관리 사실이 있으면 '오랜만'은 근거가 있음");
        ReactionRequest withMemory = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.RecallTalk);
        withMemory.Situation = "주인이 안부를 물었다.";
        withMemory.Memory.Add(new MemoryEntry(3, NpcActions.TellStory, "주인에게 암행어사 이야기를 들려줬다"));
        Expect(validator, Out("recall_talk", "player", "오랜만이네, 그때 일 기억나."), withMemory, OutputProblem.None, "대화 기억이 있으면 '오랜만'은 근거가 있음");
        ReactionRequest longGap = Request(8, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankCalm);
        longGap.Situation = "주인이 오랜만에 관리하기를 골랐고, 주인이 관리해 주었다.";
        Expect(validator, Out("thank_calm", "player", "오랜만이라 더 개운해, 고마워."), longGap, OutputProblem.None, "상황 문장에 '오랜만'이 있으면 근거가 있음");
        ReactionRequest firstVisit = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        firstVisit.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "1"));
        Expect(validator, Out("wander_greet", "player", "오랜만이야, 구경해."), firstVisit, OutputProblem.WrongHistory, "손님 첫 방문에 '오랜만'은 방문 횟수로 거름 (기존)");
        Check(NpcLineChecks.NoRecordContradiction("또 만나서 반가워", "시험") == "또만나", "'또 만나서'도 기록 없음과 어긋남");
        Check(NpcLineChecks.NoRecordContradiction("반가워, 순찰 도는 중이야", "시험") == null, "평범한 말은 어긋나지 않음");
        // 시험 장면: 기록이 없는 주인 탭 인사(S01·S02)
        foreach (Dictionary<string, object> scene in scenes)
        {
            if ((string)scene["input"] != NpcInputs.Tap)
            {
                continue;
            }
            ReactionRequest request = ToRequest(scene);
            Check(request.Memory.Count == 0 && request.FindFact(NpcFactKeys.LastCareDaysAgo) == null
                    && new NpcOutputValidator(filter, personas) { NormalizeSpeech = false }.Check(Out("greet", "player", "오랜만이야, 어흠."), request).Problem == OutputProblem.WrongHistory
                    && validator.Check(Out("greet", "player", "오랜만이야, 순찰 중이었어."), request).Problem == OutputProblem.None,
                    scene["id"] + " 탭 인사(기록 없음)에 '오랜만이야'는 (다듬기를 끄면) 거르고, 다듬기가 '반가워'로 고쳐 통과");
        }

        // 4) 옛말투 어미: 반말 도깨비는 '~구먼'·'~는가' 같은 말을 쓰지 않는다 (페르소나의 endingHint.bannedPattern)
        string[] oldFashioned =
        {
            "오셨구먼.", "참 좋구먼, 쉬어 가.", "잘 지냈는가?", "어서 가시게.", "반갑다네.", "좋다고들 하더라네.", "이 몸이 지키겠소.", "좋소, 놀아 보자.",
            "여기가 바로 그곳이올시다.", "인사드리옵니다.", "같이 놀아 봅시다.", "함께 가노라.", "안녕하오.", "참 반갑구려."
        };
        string[] modern =
        {
            "왔구나, 순찰은 내가 했어.", "그럴 수도 있지~", "좋은 소식이야!", "황소가 지나갔어.", "고소한 냄새가 나네.", "네가 와서 좋아!", "하나도 안 아파."
        };
        foreach (Persona persona in personas.personas)
        {
            Check(persona.endingHint != null && persona.endingHint.bannedPattern.Contains("구먼"), persona.name + " 어미 금지 패턴에 '~구먼'이 있음");
            foreach (string line in oldFashioned)
            {
                string wrong;
                Check(!NpcLineChecks.SpeechMatches(line, persona.endingHint, out wrong), persona.name + " 옛말투는 걸림: " + line);
            }
            foreach (string line in modern)
            {
                string wrong;
                Check(NpcLineChecks.SpeechMatches(line, persona.endingHint, out wrong), persona.name + " 정상 반말은 통과: " + line + " ← " + wrong);
            }
        }

        // 5) 페르소나: 좋아하는 것·싫어하는 것·끌려갈 때·말투 다짐 칸이 없고, 말투는 캐릭터 말씨만 (금지 목록 없음)
        foreach (string key in new[] { "\"likes\"", "\"dislikes\"", "\"onDrag\"", "\"speechReminder\"", "\"drag\"" })
        {
            Check(!personaJson.Contains(key), "personas.json 에 " + key + " 칸이 없음");
        }
        foreach (Persona persona in personas.personas)
        {
            string style = persona.speechStyle ?? "";
            Check(style.Length > 0 && style.Length <= 45, persona.name + " 말투는 캐릭터 말씨 한두 문장 ← " + style);
            string banned = new[] { "않는다", "쓰지", "없이", "금지", "섞지", "구먼", "하게", "는가", "-시-", "존댓말", "반말", "높임" }.FirstOrDefault(w => style.Contains(w));
            Check(banned == null, persona.name + " 말투에 금지 목록·어미 조각이 없음 (작은 모델이 그대로 옮김) ← " + banned);
            string system = assembler.SystemFor(persona.relicId);
            Check(system.Contains("말투: " + style) && system.Contains(PromptAssembler.RuleSpeech) && PromptAssembler.RuleSpeech.Contains("반말"),
                    persona.name + " 시스템 메시지: 말씨는 말투 줄, 반말은 공통 규칙");
            Check(!system.Contains("존댓말") && !system.Contains("높임"), persona.name + " 시스템 메시지에 존댓말·높임 금지 문구가 없음");
        }
    }

    // ---------- 서버가 넘기는 시간·닉네임·방문 기록 / 날씨 금지 / 실제 기록 / 주체 (2026-11-13) ----------

    private static void CheckServerContext(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 서버 입력(시간·닉네임·방문 기록)·날씨·실제 기록·주체 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);
        var builder = new NpcContextBuilder(personas);

        // 1) 시간대: 서버 시각에서 계산해 탭 인사에만 넘긴다
        Check(NpcContextBuilder.TimeOfDay(new DateTime(2026, 11, 13, 3, 0, 0)) == "새벽" && NpcContextBuilder.TimeOfDay(new DateTime(2026, 11, 13, 5, 0, 0)) == "아침"
                && NpcContextBuilder.TimeOfDay(new DateTime(2026, 11, 13, 9, 30, 0)) == "오전" && NpcContextBuilder.TimeOfDay(new DateTime(2026, 11, 13, 12, 0, 0)) == "낮"
                && NpcContextBuilder.TimeOfDay(new DateTime(2026, 11, 13, 17, 0, 0)) == "저녁" && NpcContextBuilder.TimeOfDay(new DateTime(2026, 11, 13, 23, 59, 0)) == "밤",
                "시간대: 새벽(0~5)·아침(5~9)·오전(9~12)·낮(12~17)·저녁(17~21)·밤(21~24)");
        NpcContextInput tapInput = Owner(8, NpcInputs.Tap, "CLEAR", null);
        tapInput.Now = Today.AddHours(14);
        NpcContext tapCtx = builder.Build(tapInput);
        Check(tapCtx.Request.FindFact(NpcFactKeys.TimeOfDay) == "낮" && tapCtx.Request.Situation == "주인이 낮에 찾아왔다.",
                "탭 인사: 서버 시각 14시 → 시간대 '낮'을 자료로 넘기고 상황 문장에 탭한 때로 녹임 ← " + tapCtx.Request.Situation);
        tapCtx.Request.Variation = 0;
        string tapPrompt = assembler.Build(tapCtx.Request).User;
        Check(tapPrompt.Contains("상황: 낮에 찾아왔다.") && !tapPrompt.Contains("지금 시간대"),
                "프롬프트: 시간대는 상황 문장에만 (사실 칸에 또 싣지 않음) ← " + tapPrompt);
        // 시간대는 세 번에 한 번(Variation 0·3·6…)만 싣는다 — 늘 싣자 탭 인사가 "오늘 아침부터 …"로 거의 모두 같게 시작했다
        string timeless = "";
        foreach (int variation in new[] { 1, 2 })
        {
            tapCtx.Request.Variation = variation;
            timeless = assembler.Build(tapCtx.Request).User;
            Check(timeless.Contains("상황: 찾아왔다.") && !timeless.Contains("낮에 찾아와"), "Variation " + variation + ": 시간대 없는 상황 문장 ← " + timeless);
        }
        tapCtx.Request.Variation = 3;
        Check(assembler.Build(tapCtx.Request).User.Contains("상황: 낮에 찾아왔다."), "Variation 3: 시간대를 다시 실음");
        Check(tapCtx.Request.Situation == "주인이 낮에 찾아왔다.", "요청의 상황 문장 자체는 그대로 (프롬프트 조립 때만 뺌 — 출력 검사·캐시 열쇠는 그대로)");
        NpcContextInput noClock = Owner(8, NpcInputs.Tap, "CLEAR", null);
        Check(builder.Build(noClock).Request.FindFact(NpcFactKeys.TimeOfDay) == null && builder.Build(noClock).Request.Situation == "주인이 찾아왔다.",
                "서버 시각이 없으면 시간대 이야기를 하지 않음");
        NpcContextInput askInput = Owner(8, NpcInputs.AskStatus, "CLEAR", 2);
        askInput.Now = Today.AddHours(14);
        Check(builder.Build(askInput).Request.FindFact(NpcFactKeys.TimeOfDay) == null, "시간대는 탭 인사에만 넘김 (안부에는 없음)");

        // 2) 호칭: 3단계(주인은 관리 12번 이상의 친밀도, 손님은 30일에 12번 이상 방문)면 닉네임, 아니면 '발굴자'
        NpcContextInput few = Guest(8, NpcInputs.Visit, null);
        few.Nickname = "도윤";
        few.VisitDates = new List<DateTime> { Today, Today.AddDays(-3) };
        NpcContext fewCtx = builder.Build(few);
        Check(!fewCtx.Request.Familiar && fewCtx.Request.AddressName == "발굴자" && fewCtx.Request.Nickname == "도윤", "30일에 2번 방문이면 '발굴자'");
        NpcContextInput many = Guest(8, NpcInputs.Visit, null);
        many.Nickname = "도윤";
        many.VisitDates = new List<DateTime> { Today, Today.AddDays(-3), Today.AddDays(-9), Today.AddDays(-20) };
        NpcContext manyCtx = builder.Build(many);
        Check(!manyCtx.Request.Familiar && manyCtx.Request.AddressName == "발굴자" && manyCtx.Request.Nickname == "도윤",
                "30일에 4번 방문이면 1단계라 아직 '발굴자' ← " + manyCtx.Request.AddressName);
        NpcContextInput seven = Guest(8, NpcInputs.Visit, null);
        seven.Nickname = "도윤";
        seven.VisitDates = new List<DateTime> { Today, Today.AddDays(-3), Today.AddDays(-9), Today.AddDays(-20), Today.AddDays(-22), Today.AddDays(-25), Today.AddDays(-28) };
        NpcContext sevenCtx = builder.Build(seven);
        Check(sevenCtx.Request.Intimacy == 2 && !sevenCtx.Request.Familiar && sevenCtx.Request.AddressName == "발굴자", "30일에 7번 방문이면 2단계라 아직 '발굴자' ← " + sevenCtx.Request.AddressName);
        // 12번: 어제(-1)는 빼 둔다 — 아래 호칭 검사가 "어제 왔었지"는 기록에 없어 걸리는지 보려는 것이다
        NpcContextInput twelve = Guest(8, NpcInputs.Visit, null);
        twelve.Nickname = "도윤";
        twelve.VisitDates = new List<DateTime> { Today, Today.AddDays(-3), Today.AddDays(-4), Today.AddDays(-6), Today.AddDays(-9), Today.AddDays(-10),
                Today.AddDays(-12), Today.AddDays(-15), Today.AddDays(-20), Today.AddDays(-22), Today.AddDays(-25), Today.AddDays(-28) };
        NpcContext twelveCtx = builder.Build(twelve);
        Check(twelveCtx.Request.Intimacy == 3 && twelveCtx.Request.Familiar && twelveCtx.Request.AddressName == "도윤", "30일에 12번 방문이면 3단계, 닉네임 ← " + twelveCtx.Request.AddressName);
        Check(manyCtx.Request.FindFact(NpcFactKeys.VisitDays) == "오늘, 3일 전, 9일 전, 20일 전" && manyCtx.Request.FindFact(NpcFactKeys.VisitCount30d) == "4",
                "방문 기록은 며칠 전인지 그대로 사실로 넘김 ← " + manyCtx.Request.FindFact(NpcFactKeys.VisitDays));
        string manyPrompt = assembler.Build(manyCtx.Request).User;
        Check(manyPrompt.Contains("호칭: 발굴자") && manyPrompt.Contains("최근 방문한 날: 오늘, 3일 전, 9일 전, 20일 전") && !manyPrompt.Contains("온 횟수"),
                "프롬프트에 호칭과 방문한 날 (횟수는 상황 문장에)");
        Check(assembler.Build(twelveCtx.Request).User.Contains("호칭: 도윤"), "프롬프트에 호칭(닉네임, 3단계)");
        Check(assembler.Build(fewCtx.Request).User.Contains("호칭: 발굴자"), "프롬프트에 호칭(발굴자)");
        NpcContextInput old = Guest(8, NpcInputs.Visit, null);
        old.Nickname = "도윤";
        old.VisitDates = new List<DateTime> { Today, Today.AddDays(-1), Today.AddDays(-35), Today.AddDays(-40), Today.AddDays(1) };
        Check(!builder.Build(old).Request.Familiar && builder.Build(old).Request.FindFact(NpcFactKeys.VisitDays) == "오늘, 어제",
                "30일 밖·미래 날짜는 세지 않고, 같은 날은 하루로 셈");
        NpcContextInput sameDay = Guest(8, NpcInputs.Visit, null);
        sameDay.Nickname = "도윤";
        sameDay.VisitDates = new List<DateTime> { Today, Today.AddHours(5), Today.AddHours(9), Today.AddDays(-2) };
        Check(!builder.Build(sameDay).Request.Familiar, "같은 날 여러 번은 하루로 세어 2번 → 발굴자");
        NpcContextInput noNick = Guest(8, NpcInputs.Visit, 5);
        Check(!builder.Build(noNick).Request.Familiar && builder.Build(noNick).Request.AddressName == "발굴자", "닉네임이 없으면 방문이 많아도 '발굴자'");
        NpcContextInput ownerKnown = Owner(8, NpcInputs.Tap, "CLEAR", null);
        ownerKnown.Nickname = "  하늘\n ";
        ownerKnown.CareCount = 12;
        NpcContext ownerCtx = builder.Build(ownerKnown);
        Check(ownerCtx.Request.Intimacy == 3 && ownerCtx.Request.Familiar && ownerCtx.Request.AddressName == "하늘",
                "주인 장면은 관리 성공 횟수가 12번 이상이면 닉네임 (공백·줄바꿈은 다듬음) ← [" + ownerCtx.Request.AddressName + "]");
        Check(builder.Build(Owner(8, NpcInputs.Tap, "CLEAR", null)).Request.AddressName == "발굴자", "관리 횟수를 모르는 주인은 '발굴자'");
        // 주인 장면의 친밀도는 방문 기록이 아니라 관리 성공 횟수다 (2026-11-25: 방문한 날 수로 세던 것을 고쳤다)
        NpcContextInput ownerVisits = Owner(8, NpcInputs.Tap, "CLEAR", null);
        ownerVisits.Nickname = "하늘";
        ownerVisits.CareCount = 2;
        ownerVisits.VisitDates = new List<DateTime>();
        for (int d = 0; d < 20; d++)
        {
            ownerVisits.VisitDates.Add(Today.AddDays(-d));
        }
        Check(builder.Build(ownerVisits).Request.Intimacy == 0 && builder.Build(ownerVisits).Request.AddressName == "발굴자",
                "주인 장면: 전시관을 20일 열었어도 관리가 2번이면 0단계, '발굴자' ← " + builder.Build(ownerVisits).Request.Intimacy);
        NpcContextInput guestCare = Guest(8, NpcInputs.Visit, null);
        guestCare.Nickname = "도윤";
        guestCare.CareCount = 20;
        guestCare.VisitDates = new List<DateTime> { Today, Today.AddDays(-3) };
        Check(builder.Build(guestCare).Request.Intimacy == 0, "손님 장면: 관리 횟수는 쓰지 않고 방문한 날 수로만 ← " + builder.Build(guestCare).Request.Intimacy);
        NpcContextInput ownerState = Owner(8, NpcInputs.Tap, "CLEAR", null);
        ownerState.Nickname = "하늘";
        ownerState.CareCount = 12;
        List<ReactionRequest> ownerPrefetch = builder.PrefetchRequests(ownerState);
        Check(ownerPrefetch.Count > 0 && ownerPrefetch.TrueForAll(delegate(ReactionRequest r) { return r.Intimacy == 3; }), "미리 만들 요청도 관리 횟수의 친밀도를 그대로 가짐");

        // 친밀도: 누적 관리 성공 횟수가 3·7·12·20번을 채울 때마다 한 단계 (0~4, 게임의 IntimacyPolicy 와 같은 기준). 3단계(12번)부터 닉네임, 0~2단계는 '발굴자'.
        // 손님의 호칭 단계는 30일 방문한 날 수로 같은 기준을 쓴다 (VisitorLevelOf)
        int[] visitsAt = { 0, 1, 2, 3, 6, 7, 11, 12, 19, 20, 99 };
        int[] levelAt = { 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4 };
        for (int i = 0; i < visitsAt.Length; i++)
        {
            Check(NpcAddress.IntimacyOf(visitsAt[i]) == levelAt[i], "친밀도: 관리 " + visitsAt[i] + "번 → " + levelAt[i] + "단계 ← " + NpcAddress.IntimacyOf(visitsAt[i]));
            Check(NpcAddress.VisitorLevelOf(visitsAt[i]) == levelAt[i], "손님 호칭 단계: 30일 " + visitsAt[i] + "번 방문 → " + levelAt[i] + "단계 ← " + NpcAddress.VisitorLevelOf(visitsAt[i]));
        }
        Check(NpcAddress.IntimacyOf(null) == 0 && NpcAddress.VisitorLevelOf(null) == 0, "친밀도·손님 호칭 단계: 횟수를 모르면 0단계");
        Check(fewCtx.Request.Intimacy == 0 && manyCtx.Request.Intimacy == 1, "컨텍스트: 2번 방문 → 0단계, 4번 방문 → 1단계 ← " + fewCtx.Request.Intimacy + "·" + manyCtx.Request.Intimacy);
        Check(sevenCtx.Request.Intimacy == 2 && twelveCtx.Request.Intimacy == 3, "컨텍스트: 7번 방문 → 2단계, 12번 방문 → 3단계 ← " + sevenCtx.Request.Intimacy + "·" + twelveCtx.Request.Intimacy);
        Check(NpcAddress.NicknameLevel == 3
                && NpcTestScenes.IntimacyOf(new Dictionary<string, object> { { "familiar", true } }) == 3
                && NpcTestScenes.IntimacyOf(new Dictionary<string, object> { { "familiar", false } }) == 0
                && NpcTestScenes.IntimacyOf(new Dictionary<string, object> { { "intimacy", 0 } }) == 0
                && NpcTestScenes.IntimacyOf(new Dictionary<string, object> { { "intimacy", 1.0 } }) == 1
                && NpcTestScenes.IntimacyOf(new Dictionary<string, object> { { "intimacy", 9 } }) == 4,
                "장면 칸: intimacy(0~4)가 우선, 없으면 familiar(true → 3단계, false → 0단계)");

        // 호칭 검사: 닉네임·발굴자는 모든 대사에 필수가 아니고, 규칙과 다른 호칭만 거른다
        ReactionRequest familiar = twelveCtx.Request;
        familiar.Candidates.Clear();
        familiar.Candidates.Add(new ActionCandidate(NpcActions.WanderRecall, NpcTargets.Player));
        Expect(validator, Out("wander_recall", "player", "도윤, 또 왔네?"), familiar, OutputProblem.None, "친밀하면 닉네임으로 불러도 됨");
        Expect(validator, Out("wander_recall", "player", "어서 와, 반가워!"), familiar, OutputProblem.None, "호칭은 꼭 넣지 않아도 됨");
        Expect(validator, Out("wander_recall", "player", "반가워, 발굴자 덕분에 든든해."), familiar, OutputProblem.WrongAddress, "친밀한데 문장 안에서 '발굴자'라고 하면 WrongAddress");
        // 부르는 말은 거르지 않고 맞는 호칭으로 바꾼다 (다시 만드는 시간을 아낀다)
        OutputCheck calledWrong = validator.Check(Out("wander_recall", "player", "발굴자, 또 왔네?"), familiar);
        Check(calledWrong.IsValid && calledWrong.Line == "도윤, 또 왔네.", "친밀한데 '발굴자,'로 부르면 닉네임으로 바꿈 ← " + calledWrong.Line + " " + calledWrong.Detail);
        OutputCheck calledFriend = validator.Check(Out("wander_recall", "player", "친구야, 또 왔네?"), familiar);
        Check(calledFriend.IsValid && calledFriend.Line == "도윤아, 또 왔네.", "'친구야,'도 닉네임으로 바꾸고 받침에 맞게 '아'를 붙임 ← " + calledFriend.Line);
        ReactionRequest stranger = fewCtx.Request;
        stranger.Candidates.Clear();
        stranger.Candidates.Add(new ActionCandidate(NpcActions.WanderRecall, NpcTargets.Player));
        Expect(validator, Out("wander_recall", "player", "발굴자, 또 왔네?"), stranger, OutputProblem.None, "친밀하지 않으면 '발굴자'로 불러도 됨");
        Expect(validator, Out("wander_recall", "player", "도윤이 또 왔네?"), stranger, OutputProblem.WrongAddress, "친밀하지 않은데 문장 안에서 닉네임을 말하면 WrongAddress");
        OutputCheck calledNick = validator.Check(Out("wander_recall", "player", "도윤, 또 왔네?"), stranger);
        Check(calledNick.IsValid && calledNick.Line == "발굴자, 또 왔네.", "친밀하지 않은데 닉네임으로 부르면 '발굴자'로 바꿈 ← " + calledNick.Line + " " + calledNick.Detail);
        Check(NpcLineChecks.UnifyPlayerCall("어서 와, 친구!", "발굴자", "도윤") == "어서 와, 발굴자!"
                && NpcLineChecks.UnifyPlayerCall("손님, 어서 와!", "도윤", "도윤") == "도윤, 어서 와!"
                && NpcLineChecks.UnifyPlayerCall("친구가 왔네, 반가워!", "발굴자", "도윤") == "친구가 왔네, 반가워!"
                && NpcLineChecks.UnifyPlayerCall("너는 내 친구야, 고마워!", "발굴자", "도윤") == "너는 내 친구야, 고마워!"
                && NpcLineChecks.UnifyPlayerCall("발굴자야, 어서 와!", "도윤", "도윤") == "도윤아, 어서 와!"
                && NpcLineChecks.UnifyPlayerCall("하늘아, 어서 와!", "하늘", "하늘") == "하늘아, 어서 와!"
                && NpcLineChecks.UnifyPlayerCall("어서 와!", "발굴자", "도윤") == "어서 와!",
                "플레이어를 부르는 말은 하나로 맞추고, 문장 안의 '친구가'·'내 친구야'와 부르지 않은 대사는 그대로");

        // 3) 실제 기록: 대사의 "이틀 전"·"어제"는 자료의 날과 같아야 한다
        ReactionRequest care = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        care.Situation = "주인이 안부를 물었다. 너는 이틀 전에 닦아 관리를 받았다. 고마움을 전한다.";
        care.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "2"));
        Expect(validator, Out("answer_status", "player", "이틀 전에 닦아 줘서 고마워."), care, OutputProblem.None, "관리 기록(2일 전)과 같은 '이틀 전'은 통과");
        Expect(validator, Out("answer_status", "player", "그저께 닦아 줘서 고마워."), care, OutputProblem.None, "'그저께'도 2일 전");
        Expect(validator, Out("answer_status", "player", "어제 닦아 줘서 고마워."), care, OutputProblem.WrongHistory, "기록에 없는 '어제'는 WrongHistory");
        Expect(validator, Out("answer_status", "player", "사흘 전에 닦아 줘서 고마워."), care, OutputProblem.WrongHistory, "기록과 다른 '사흘 전'은 WrongHistory");
        Expect(validator, Out("answer_status", "player", "5일 전에 닦아 줘서 고마워."), care, OutputProblem.WrongHistory, "기록과 다른 '5일 전'은 WrongHistory");
        ReactionRequest noCare = Request(5, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        noCare.Situation = "주인이 너를 탭했다.";
        Expect(validator, Out("greet", "player", "이틀 전에 왔었지, 반가워."), noCare, OutputProblem.WrongHistory, "기록이 없는데 '이틀 전'은 WrongHistory");
        Expect(validator, Out("greet", "player", "오늘도 왔구나, 반가워."), noCare, OutputProblem.None, "'오늘'은 날짜 표현으로 보지 않음");
        Expect(validator, Out("wander_recall", "player", "3일 전에 왔었지, 또 왔네."), familiar, OutputProblem.None, "방문 기록(3일 전)에 있는 날은 통과");
        Expect(validator, Out("wander_recall", "player", "어제 왔었지, 또 왔네."), familiar, OutputProblem.WrongHistory, "방문 기록에 없는 '어제'는 WrongHistory");

        // 주체: 도깨비가 자기 것(밤바다의 자개)을 '내 ~' 없이 남의 솜씨를 구경하듯 말하면 걸린다 (2026-11-16 시험 S14)
        ReactionRequest memoryTalk = Request(6, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.RecallTalk);
        Expect(validator, Out("recall_talk", "player", "오, 자개가 정말 공들여 만든 거네 덕분에 빛나네."), memoryTalk, OutputProblem.WrongSubject, "자기 것을 구경하듯 말하면 WrongSubject");
        Expect(validator, Out("recall_talk", "player", "나 전에는 내 자개가 공들여 만든 거라고 자랑했어."), memoryTalk, OutputProblem.None, "'내 자개'처럼 자기 것이라고 말하면 통과");
        Check(NpcLineChecks.SubjectContradiction("자개가 정말 공들여 만든 거네.", new List<string> { "자개", "몸" }) == "자개"
                && NpcLineChecks.SubjectContradiction("몸이 정성껏 빚은 거네.", new List<string> { "자개", "몸" }) == null
                && NpcLineChecks.SubjectContradiction("자개가 반짝여서 기분이 좋아.", new List<string> { "자개" }) == null
                && NpcLineChecks.SubjectContradiction("우리 자개가 공들여 만든 거네.", new List<string> { "자개" }) == null
                && NpcLineChecks.SubjectContradiction("자개가 공들여 만든 거네.", null) == null,
                "주체 검사: 자기 것 + 솜씨 낱말 + 구경하는 끝맺음일 때만. 내·우리가 앞에 있거나 몸이거나 끝맺음이 다르면 통과");
        // 2026-11-18 20:22 시험 S14 #1: 자기 것을 남이 만든 것처럼 입음꼴로 말한 "자개가 정성스럽게 만들어졌네"가 통과했다
        var craftThings = new List<string> { "자개", "옻칠", "몸" };
        foreach (string shifted in new[] { "오, 자개가 정말 정성스럽게 만들어졌네.", "자개가 공들여 새겨져 있네!", "옻칠이 정성스럽게 칠해졌구나.", "자개는 정성 들여 다듬어졌어.",
                "자개가 정성껏 빚은 거네.", "자개가 많이 정성스럽게 만들어졌네." })
        {
            Check(NpcLineChecks.SubjectContradiction(shifted, craftThings) != null, "자기 것을 입음꼴로 구경하듯 말하면 주체 어긋남: " + shifted);
        }
        foreach (string own in new[] { "내 자개가 정성스럽게 만들어졌어.", "옻칠이 벗겨졌어.", "자개가 흐려졌어.", "자개가 정성 덕분에 빛나네.", "몸이 정성스럽게 다듬어졌네.",
                // 쉼표·다른 주어 뒤의 입음꼴은 자기 것 이야기가 아니다 (CodeRabbit 리뷰)
                "자개가 반짝이고, 그림은 정성스럽게 완성됐어.", "자개가 반짝이고 그림은 정성스럽게 완성됐어.", "자개가 빛나, 그림이 공들여 만들어졌네." })
        {
            Check(NpcLineChecks.SubjectContradiction(own, craftThings) == null, "솜씨 낱말이 없거나 '내'가 있거나 몸이면 통과: " + own);
        }
        Expect(validator, Out("recall_talk", "player", "오, 자개가 정말 정성스럽게 만들어졌네."), memoryTalk, OutputProblem.WrongSubject, "'자개가 정성스럽게 만들어졌네'는 WrongSubject (S14 #1)");
        // 2026-11-18 23:45 시험 S14 #3: 자기 것의 이름 없이 자기 솜씨를 남의 솜씨처럼 칭찬했다
        Expect(validator, Out("recall_talk", "player", "정말? 그렇게 공들인 거라면 대단하네."), memoryTalk, OutputProblem.WrongSubject, "'공들인 거라면 대단하네'는 남의 솜씨 칭찬 (S14 #3)");
        Check(NpcLineChecks.CraftPraise("정말? 그렇게 공들인 거라면 대단하네.", NpcActions.RecallTalk) == "대단하네"
                && NpcLineChecks.CraftPraise("내 자개는 공들여 만든 거라 대단하지!", NpcActions.RecallTalk) == null
                && NpcLineChecks.CraftPraise("나 공들여 만든 거 멋지지?", NpcActions.RecallTalk) == null
                && NpcLineChecks.CraftPraise("공들여 꾸민 전시관이 멋지네!", NpcActions.WanderGreet) == null
                && NpcLineChecks.CraftPraise("개운하게 관리해줘서 고마워, 정말 멋지다!", NpcActions.ThankCalm) == null
                && NpcLineChecks.CraftPraise("그렇게 공들였다니 대단해.", NpcActions.RecallTalk) == "대단해"
                && NpcLineChecks.CraftPraise("멋진 걸 공들여 만들었지.", NpcActions.RecallTalk) == null,
                "솜씨 칭찬: 자기 이야기에서 솜씨 낱말 + 칭찬이고 '내·나·우리'가 없을 때만 (손님 관람·솜씨 낱말 없는 칭찬은 통과)");
        // 2026-11-18 23:45 시험 S06 #4: "어서 왔어?"를 "어서 와"로 고치며 물음표가 남아 "어서 와? 또 왔네."
        Check(NpcLineChecks.NormalizeSpeech("어서 왔어? 오랜만이야.", "반말", "향산이", null, null, "오늘, 3일 전", "발굴자") == "어서 와! 또 왔네."
                && NpcLineChecks.NormalizeSpeech("어서 와? 또 왔네.", "반말", "향산이") == "어서 와! 또 왔네."
                && NpcLineChecks.NormalizeSpeech("어서 와서 쉬어.", "반말", "향산이") == "어서 와서 쉬어.",
                "'어서 왔어?'·'어서 와?'는 '어서 와!'로, '어서 와서'는 그대로");

        // 2026-11-18 20:22 시험 S05 #1: "처음 온 너를 만나니 기쁘다!"에서 '너를'을 지워 "처음 온 만나니 기쁘다!"가 됐다.
        // 꾸밈말 뒤·'위해/위한' 앞의 플레이어 말은 지우지 않고 이름으로 바꿔 둔다 → PlayerThirdPerson 이 거르고 다시 만든다
        foreach (string[] pair in new[]
        {
            new[] { "와, 처음 온 너를 만나니 기쁘다!", "발굴자", "와, 처음 온 발굴자를 만나니 기쁘다!" },
            new[] { "다시 만난 도윤을 보니 좋아.", "도윤", "다시 만난 도윤을 보니 좋아." },
            new[] { "보고 싶던 너를 만나 기뻐!", "도윤", "보고 싶던 도윤을 만나 기뻐!" },
            new[] { "반가운 너를 보니 좋아.", "도윤", "반가운 도윤을 보니 좋아." },
            new[] { "그건 너를 위한 거야.", "도윤", "그건 도윤을 위한 거야." },
            new[] { "도윤을 위해 준비했어.", "도윤", "도윤을 위해 준비했어." },
            // 꾸밈말이 아닌 앞 낱말(때·부사·'나는'의 줄임)은 예전처럼 지운다
            new[] { "오늘 너를 만나서 기뻐!", "도윤", "오늘 만나서 기뻐!" },
            new[] { "정말 너를 기다렸어.", "도윤", "정말 기다렸어." },
            new[] { "난 너를 기다렸어.", "도윤", "난 기다렸어." },
            new[] { "나는 너를 기다렸어.", "도윤", "나는 기다렸어." },
            new[] { "오랜만에 너를 찾아줘서 고마워!", "도윤", "오랜만에 찾아줘서 고마워!" },
            // '-는' 꾸밈말('아는')은 조사('나는')와 다르다, '사실'은 부사 (CodeRabbit 리뷰)
            new[] { "잘 아는 너를 만나서 기뻐.", "도윤", "잘 아는 도윤을 만나서 기뻐." },
            new[] { "사실 너를 기다렸어.", "도윤", "사실 기다렸어." },
            new[] { "친구는 너를 좋아해.", "도윤", "친구는 좋아해." },
            new[] { "처음 온 네가 반가워!", "발굴자", "처음 온 발굴자가 반가워!" },
        })
        {
            string fixedLine = NpcLineChecks.DropPlayerReference(NpcLineChecks.PlayerPronounsToName(pair[0], pair[1]), pair[1]);
            Check(fixedLine == pair[2], "꾸밈말 뒤 플레이어 말: '" + pair[0] + "' → '" + pair[2] + "' ← '" + fixedLine + "'");
        }
        Check(NpcLineChecks.AfterModifier("처음 온 너를", 5) && NpcLineChecks.AfterModifier("다시 만난 너를", 6) && !NpcLineChecks.AfterModifier("오늘 너를", 3)
                && !NpcLineChecks.AfterModifier("나는 너를", 3) && !NpcLineChecks.AfterModifier("너를", 0) && !NpcLineChecks.AfterModifier("고마워, 너를", 5),
                "꾸밈말 찾기: '온'·'만난'은 꾸밈말, '오늘'·'나는'·쉼표 뒤·첫머리는 아님");
        ReactionRequest firstVisit = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        OutputCheck dangling = validator.Check(Out("wander_greet", "player", "와, 처음 온 너를 만나니 기쁘다!"), firstVisit);
        Check(dangling.Problem == OutputProblem.WrongSubject && dangling.Line != "와, 처음 온 만나니 기쁘다!",
                "'처음 온 너를 만나니'는 '처음 온 만나니'로 내보내지 않고 거름 (S05 #1) ← " + dangling.Problem + " " + dangling.Line);
        Expect(validator, Out("wander_greet", "player", "와, 너를 만나니 기쁘다!"), firstVisit, OutputProblem.None, "꾸밈말이 없으면 '너를'을 지우고 통과");
        Check(NpcLineChecks.AfterModifier("잘 아는 너를", 5) && !NpcLineChecks.AfterModifier("사실 너를", 3) && !NpcLineChecks.AfterModifier("친구는 너를", 4),
                "꾸밈말 찾기: '아는'은 꾸밈말, '사실'·'친구는'은 아님");
        // 꾸밈말 뒤라 남긴 주어('발굴자가')도 거른다. 부르는 말('발굴자,'·'도윤이,'·'도윤이야')은 통과 (CodeRabbit 리뷰)
        Expect(validator, Out("wander_greet", "player", "와, 처음 온 네가 반가워!"), firstVisit, OutputProblem.WrongSubject, "'처음 온 발굴자가 반가워'는 남 얘기하듯 부름");
        Expect(validator, Out("wander_greet", "player", "발굴자, 반가워! 편히 구경해."), firstVisit, OutputProblem.None, "'발굴자,'라고 부르는 말은 통과");
        Check(NpcLineChecks.PlayerThirdPerson("처음 온 발굴자가 반가워!", "발굴자") == "발굴자가" && NpcLineChecks.PlayerThirdPerson("도윤이, 반가워!", "도윤") == null
                && NpcLineChecks.PlayerThirdPerson("도윤이야, 반가워.", "도윤") == null && NpcLineChecks.PlayerThirdPerson("발굴자가!", "발굴자") == null,
                "남은 주어 '발굴자가 ~'는 거르고, '도윤이,'·'도윤이야' 부르는 말은 통과");
        // 다듬기가 주어 '발굴자가'를 지워도 설명문은 거른다 — 다듬기 전 대사에서 걸린 설명문이 내보낼 대사에 남았으면 (CodeRabbit 리뷰)
        Expect(validator, Out("wander_greet", "player", "발굴자가 그림을 그리고 있다."), firstVisit, OutputProblem.Forbidden, "주어를 지운 '그림을 그리고 있다.'도 설명문");
        // 2026-12-05: 설명문은 아니지만(금칙어는 통과, 아래 '말로 끝나는 -다') 문장 끝 '-다'는 어미 검사가 거른다
        Expect(validator, Out("wander_greet", "player", "와, 반가워! 난 다 알고 있다."), firstVisit, OutputProblem.SpeechMismatch, "주어가 나인 '난 다 알고 있다.'는 설명문이 아니지만 '-다' 끝이라 거름");
        Check(NpcLineChecks.NarrationKept("발굴자가그림을그리고있다.", "그림을그리고있다.") && !NpcLineChecks.NarrationKept("발굴자가그림을그리고있다.", "와,반가워!")
                && !NpcLineChecks.NarrationKept("화면", "화면"), "설명문이 내보낼 대사에 남았는지 (주어를 빼고 견줌, 네 글자 미만은 안 봄)");
        Check(NpcLineChecks.DayRefs("어제랑 10일 전, 이틀전, 오늘", false).Select(r => r.Value).OrderBy(v => v).SequenceEqual(new[] { 1, 2, 10 }),
                "'며칠 전' 표현 읽기 (어제·N일 전·이틀전, 오늘은 뺌)");

        // 4) 시간대: 지금 시간대와 어긋나는 말, 자료에 없는 시간대를 거른다
        ReactionRequest noon = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        noon.Situation = "주인이 너를 탭했다.";
        noon.Facts.Add(new Fact(NpcFactKeys.TimeOfDay, "낮"));
        Expect(validator, Out("greet", "player", "낮인데 순찰은 내가 했어."), noon, OutputProblem.None, "지금 시간대(낮)를 말하면 통과");
        Expect(validator, Out("greet", "player", "좋은 밤이야, 왔구나."), noon, OutputProblem.WrongTime, "낮인데 '밤'은 WrongTime");
        Expect(validator, Out("greet", "player", "오늘 아침부터 기다렸어."), noon, OutputProblem.WrongTime, "낮인데 '아침'도 WrongTime");
        Expect(validator, Out("greet", "player", "낮잠 자다 깼어, 왔구나."), noon, OutputProblem.None, "'낮잠'은 시간대 낱말이 아님");
        ReactionRequest noClockReq = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        noClockReq.Situation = "주인이 너를 탭했다.";
        Expect(validator, Out("greet", "player", "오늘 밤 순찰도 내가 할게."), noClockReq, OutputProblem.WrongTime, "자료에 시간대가 없는데 '오늘 밤'은 WrongTime");
        Expect(validator, Out("greet", "player", "밤새 순찰했어, 왔구나."), noClockReq, OutputProblem.None, "'밤새'는 시간대를 말한 것이 아님");

        // 5) 날씨는 말하지 않는다 (서버가 날씨를 넘기지 않는다)
        string[] weather = { "오늘 날씨가 참 좋네!", "비가 와서 눅눅해.", "눈이 내려서 반짝여.", "바람이 좋아서 기분 좋아.", "햇살이 따뜻해서 낮잠 자고 싶어.", "하늘이 맑아서 좋아.", "기온이 떨어졌어.", "날이 추워졌네." };
        foreach (string line in weather)
        {
            Check(filter.Find(line) != null, "날씨 이야기는 거름: " + line);
        }
        foreach (string line in new[] { "하늘처럼 맑아졌어.", "바람 쐬러 가고 싶어.", "구름 같은 날개가 가벼워졌어.", "눈이 부시게 반짝여.", "마음이 따뜻해졌어." })
        {
            Check(filter.IsAllowed(line), "날씨가 아닌 말은 통과: " + line + " ← " + filter.Find(line));
        }
        Check(PromptAssembler.RuleFacts.Contains("시간대") && PromptAssembler.RuleFacts.Contains("며칠 전") && !PromptAssembler.RuleFacts.Contains("날씨"),
                "공통 규칙: 시간대·며칠 전은 자료에 적힌 대로 (날씨는 규칙에 적지 않고 금칙어가 거름)");

        // 6) 주체: 자기 것을 '네'라고 부르지 않는다 (밤바다 "네 자개는")
        Persona night = personas.Find(6);
        Check(NpcLineChecks.FixOwnPossessive("네 자개는 정말 반짝여.", night.ownThings) == "내 자개는 정말 반짝여."
                && NpcLineChecks.FixOwnPossessive("너의 옻칠이 곱지?", night.ownThings) == "나의 옻칠이 곱지?"
                && NpcLineChecks.FixOwnPossessive("네 덕분에 자개가 반짝여.", night.ownThings) == "네 덕분에 자개가 반짝여."
                && NpcLineChecks.FixOwnPossessive("네!", night.ownThings) == "네!", "'네 자개'→'내 자개', '너의 옻칠'→'나의 옻칠', 상대의 것('네 덕분에')은 그대로");
        // 한 글자 것(개굴이 '배'·'볼', 석류동이 '귀' — 2026-12-01)은 낱말로 끝날 때만 자기 것이다. 남의 낱말의 첫 글자("네 배려"·"그 귀여운")를 '내'로 바꾸면 뜻이 뒤집힌다
        Persona frog = personas.Find(3);
        Persona monkey = personas.Find(4);
        Check(NpcLineChecks.FixOwnPossessive("네 배려 덕분에 개운해!", frog.ownThings) == "네 배려 덕분에 개운해!"
                && NpcLineChecks.FixOwnPossessive("니 볼일 다 봤어?", frog.ownThings) == "니 볼일 다 봤어?"
                && NpcLineChecks.FixOwnPossessive("배려 담아 정성껏 닦아 줬구나.", frog.ownThings) == "배려 담아 정성껏 닦아 줬구나."
                && NpcLineChecks.FixOwnPossessive("그 귀여운 친구가 또 왔네.", monkey.ownThings) == "그 귀여운 친구가 또 왔네.",
                "한 글자 것('배'·'볼'·'귀')이 남의 낱말 첫 글자면 그대로 ('네 배려'·'니 볼일'·'그 귀여운')");
        Check(NpcLineChecks.FixOwnPossessive("네 배가 볼록해!", frog.ownThings) == "내 배가 볼록해!"
                && NpcLineChecks.FixOwnPossessive("너의 볼처럼 빨개졌어.", frog.ownThings) == "나의 볼처럼 빨개졌어."
                && NpcLineChecks.FixOwnPossessive("이 귀는 석류 씨만큼 작아.", monkey.ownThings) == "내 귀는 석류 씨만큼 작아.",
                "낱말로 끝난 한 글자 것은 '내'로 ('네 배가'·'너의 볼처럼'·'이 귀는')");
        // 조사 보강 (2026-12-01): '부터·까지도·에도'처럼 목록에 없던 조사·겹친 조사 뒤의 자기 것도 고친다. '요'는 조사 뒤에만 — '귀요미'는 그대로
        Check(NpcLineChecks.FixOwnPossessive("네 자개부터 닦아 줘.", night.ownThings) == "내 자개부터 닦아 줘."
                && NpcLineChecks.FixOwnPossessive("네 자개까지도 반짝여.", night.ownThings) == "내 자개까지도 반짝여."
                && NpcLineChecks.FixOwnPossessive("너의 옻칠에도 무늬가 있어.", night.ownThings) == "나의 옻칠에도 무늬가 있어."
                && NpcLineChecks.FixOwnPossessive("네 배마저 볼록해!", frog.ownThings) == "내 배마저 볼록해!"
                && NpcLineChecks.FixOwnPossessive("그 귀요미 친구가 왔어.", monkey.ownThings) == "그 귀요미 친구가 왔어.",
                "보강한 조사('부터'·'까지도'·'에도'·'마저') 뒤의 자기 것도 '내'로, '귀요미'는 그대로");
        // 잡음씨 꼴(인데·라고·이었어요…) 뒤의 자기 것도 고친다 — 끝 검사를 넣으며 "네 자개인데"가 그대로 남았다 (CodeRabbit 리뷰). 남의 낱말("네 배려인데")은 그대로
        Check(NpcLineChecks.FixOwnPossessive("네 자개인데 정말 반짝여.", night.ownThings) == "내 자개인데 정말 반짝여."
                && NpcLineChecks.FixOwnPossessive("이 자개라고 자랑했지.", night.ownThings) == "내 자개라고 자랑했지."
                && NpcLineChecks.FixOwnPossessive("너의 옻칠이었어요.", night.ownThings) == "나의 옻칠이었어요."
                && NpcLineChecks.FixOwnPossessive("네 자개는 반짝여.", night.ownThings) == "내 자개는 반짝여."
                && NpcLineChecks.FixOwnPossessive("네 배인데 볼록하지?", frog.ownThings) == "내 배인데 볼록하지?"
                && NpcLineChecks.FixOwnPossessive("이 귀라서 잘 들려.", monkey.ownThings) == "내 귀라서 잘 들려.",
                "잡음씨 꼴('인데'·'라고'·'이었어요'·'라서') 뒤의 자기 것도 '내'로");
        Check(NpcLineChecks.FixOwnPossessive("네 배려인데 고마워.", frog.ownThings) == "네 배려인데 고마워."
                && NpcLineChecks.FixOwnPossessive("네 배려라고 생각해.", frog.ownThings) == "네 배려라고 생각해.",
                "잡음씨 꼴이 붙어도 남의 낱말('네 배려인데'·'네 배려라고')은 그대로");
        // 흔한 잡음씨 꼴(였구나·입니다·구나·이지)도 끝으로 본다 — "네 자개였구나."·"너의 옻칠입니다."가 그대로 남았다 (Copilot 리뷰)
        Check(NpcLineChecks.FixOwnPossessive("네 자개였구나.", night.ownThings) == "내 자개였구나."
                && NpcLineChecks.FixOwnPossessive("너의 옻칠입니다.", night.ownThings) == "나의 옻칠입니다."
                && NpcLineChecks.FixOwnPossessive("네 자개구나!", night.ownThings) == "내 자개구나!"
                && NpcLineChecks.FixOwnPossessive("네 옻칠이지?", night.ownThings) == "내 옻칠이지?"
                && NpcLineChecks.FixOwnPossessive("네 배였구나!", frog.ownThings) == "내 배였구나!",
                "잡음씨 꼴('였구나'·'입니다'·'구나'·'이지') 뒤의 자기 것도 '내'·'나의'로");
        Check(NpcLineChecks.FixOwnPossessive("네 배려였구나.", frog.ownThings) == "네 배려였구나."
                && NpcLineChecks.FixOwnPossessive("네 배려입니다.", frog.ownThings) == "네 배려입니다."
                && NpcLineChecks.FixOwnPossessive("네 배지였어.", frog.ownThings) == "네 배지였어.",
                "새 잡음씨 꼴이 붙어도 남의 낱말('네 배려였구나'·'네 배지였어')은 그대로");
        // 자기 것의 다른 이름: 끝 검사 전에는 '향'·'깃'이 '향기'·'깃털'의 앞 글자로 고쳐졌다 — 다른 이름을 따로 적어 되살린다 (Copilot 리뷰)
        Persona hyangsan = personas.Find(2);
        Persona bong = personas.Find(7);
        Check(NpcLineChecks.FixOwnPossessive("네 향기가 좋아.", hyangsan.ownThings) == "내 향기가 좋아."
                && NpcLineChecks.FixOwnPossessive("그 향기는 연꽃에서 와.", hyangsan.ownThings) == "내 향기는 연꽃에서 와."
                && NpcLineChecks.FixOwnPossessive("네 향이 은은해.", hyangsan.ownThings) == "내 향이 은은해."
                && NpcLineChecks.FixOwnPossessive("네 깃털이 반짝여.", bong.ownThings) == "내 깃털이 반짝여."
                && NpcLineChecks.FixOwnPossessive("너의 깃털처럼 고와.", bong.ownThings) == "나의 깃털처럼 고와.",
                "향산이 '향기'·봉이 '깃털'(다른 이름)도 '내'·'나의'로");
        Check(NpcLineChecks.FixOwnPossessive("네 향기로운 마음.", hyangsan.ownThings) == "네 향기로운 마음."
                && NpcLineChecks.FixOwnPossessive("향기로운 차야.", hyangsan.ownThings) == "향기로운 차야.",
                "다른 이름도 낱말로 끝날 때만 ('향기로운'은 그대로)");
        // '다리'는 건너는 다리·상대의 다리일 수 있어 어떤 꼴로도 고치지 않는다 (개굴이, 2026-12-01)
        Check(NpcLineChecks.FixOwnPossessive("이 다리 건너자.", frog.ownThings) == "이 다리 건너자."
                && NpcLineChecks.FixOwnPossessive("네 다리 아프지?", frog.ownThings) == "네 다리 아프지?"
                && NpcLineChecks.FixOwnPossessive("다리 정성껏 놓았구나.", frog.ownThings) == "다리 정성껏 놓았구나."
                && NpcLineChecks.FixBareOwnThing("다리 정성껏 놓았구나.", frog.ownThings) == "다리 정성껏 놓았구나."
                && NpcLineChecks.SubjectContradiction("다리가 정말 공들여 만든 거네.", frog.ownThings) == null,
                "'다리'는 '이 다리'·'네 다리'·맨 '다리' 모두 고치지 않고 주체 검사도 하지 않음");
        ReactionRequest nightTap = Request(6, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        OutputCheck swapped = validator.Check(Out("greet", "player", "네 자개는 오늘도 반짝여."), nightTap);
        Check(swapped.IsValid && swapped.Line == "내 자개는 오늘은 반짝여." && swapped.LineBeforeSpeechFix == "네 자개는 오늘도 반짝여.",
                "출력 검사가 '네 자개는'을 '내 자개는'으로 고침 ← " + swapped.Line + " / " + swapped.Detail);
        foreach (Persona persona in personas.personas)
        {
            Check(persona.ownThings != null && persona.ownThings.Count >= 3, persona.name + " 자기 것(ownThings) 목록이 있음");
        }
        Check(!PromptAssembler.RuleRole.Contains("네 ") && PromptAssembler.RuleRole.Contains("'내 ~'"), "공통 규칙에 '네 몸'·'네 것'이 없음 (모델이 '네'를 옮긴다), 자기 것은 '내 ~'");

        // 7) 페르소나 설명문을 대사로 읊지 않는다 ("가장 친한 동료처럼 반긴다")
        Persona horse = personas.Find(8);
        ReactionRequest horseTap = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        Expect(validator, Out("greet", "player", "가까운 동료를 대하듯 편한 태도로 왔어."), horseTap, OutputProblem.PersonaCopy, "상대를 대하는 태도 설명을 옮기면 PersonaCopy");
        Expect(validator, Out("greet", "player", "가장 친한 동료처럼 반긴다."), horseTap, OutputProblem.Forbidden, "'~처럼 반긴다'는 설명문 금칙어");
        Expect(validator, Out("greet", "player", "왔구나, 순찰은 내가 했어."), horseTap, OutputProblem.None, "평범한 인사는 통과");
        // 설명문 끝맺음: 동사 현재 평서형(-ㄴ다/-는다)·'-어/-고 있다'가 마침표·말줄임으로 끝나거나 부호 없이 끝나면 거른다. 형용사 '-다'·감탄('!')·'-단다'는 말이라 통과
        ReactionRequest firstGuest = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        firstGuest.Situation = "처음 온 친구가 와 있다.";
        Expect(validator, Out("wander_greet", "player", "와, 처음 온 친구에게 반가운 마음이 담겨 있다."), firstGuest, OutputProblem.Forbidden, "'~담겨 있다.'는 설명문 금칙어");
        foreach (string narrated in new[] { "왔구나 반가운 마음에 헛기침이 나온다.", "개운하게 돌아온 고마워한다", "주인을 따라 장난치듯 버둥거린다.", "네 안부에 반가움을 느끼며 '내 자개는 공들였어'라고 말한다.",
                // 남을 주어로 한 현재형 설명 (CodeRabbit 리뷰)
                "도깨비가 천천히 걷는다.", "친구가 그림을 그리고 있다.", "발굴자가 너를 바라본다",
                // 자리 조사 '에서'의 '서'는 이음 어미가 아니다
                "도깨비가 전시관에서 걷는다.", "친구가 여기서 걷는다." })
        {
            Check(filter.Find(narrated) != null, "설명문 끝맺음은 거름: " + narrated);
        }
        foreach (string spoken in new[] { "왔구나, 반가운 마음이 드네.", "킁킁, 아는 냄새다!", "어서 와! 반갑다.", "드디어 나타났다!", "또 왔구나, 반갑다", "새끼 참새가 날아간다!",
                "오, 내 자개 진짜 멋있다.", "향이 좋은 날엔 이런 전시도 참 예쁘단다.", "여기 있다!", "킁킁, 개운하다. 고마워!",
                // 받침 ㄴ + 다로 넓게 잡으면 걸리던 말 (동사 현재형이라도 도깨비의 행동을 그리는 설명이 아니다)
                "정말 신난다.", "네가 오니 힘이 난다.", "잘 어울린다.", "그럼 나도 간다.", "난 다 알고 있다.", "아직 남아 있다.", "기분이 좋아진다.",
                // 남이 주어라도 '-니·-서'로 이어진 뒤 끝 동사의 주어가 다른 말, 형용사로 맺은 말
                "친구가 오니 힘이 난다.", "친구가 와서 신난다.", "친구는 언제나 반갑다.", "발굴자는 다 알고 있다!",
                // 남이 주어라도 '-단다'는 전하는 말
                "친구가 정말 보고 싶단다." })
        {
            ForbiddenMatch hit = filter.Find(spoken);
            Check(hit == null, "말로 끝나는 '-다'는 통과: " + spoken + (hit != null ? " ← " + hit : ""));
        }
        Expect(validator, Out("wander_greet", "player", "와, 반가워! 편히 구경해."), firstGuest, OutputProblem.None, "같은 장면의 평범한 인사는 통과");
        foreach (Persona persona in personas.personas)
        {
            foreach (string field in new[] { persona.toOwner, persona.toVisitor, persona.onCare, persona.values })
            {
                Check(!string.IsNullOrEmpty(field) && !field.Contains("한다.") && !field.Contains("반긴다"),
                        persona.name + " 태도·가치관 칸은 문장('~한다.') 대신 짧은 말 ← " + field);
            }
        }
        Check(horse.toOwner.Length < 60, "태도 칸이 짧음");
    }

    // ---------- 대사 품질: 오타·끝맺음·끝의 의성어·최근 대사·시간대 (2026-11-13 시험 결과 반영) ----------

    private static void CheckQuality(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 대사 품질: 오타·끝맺음·끝의 의성어·시나리오별 최근 대사 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 1) 높임을 빼다 생긴 오타 (밤바다 S14: "쏟으셨군요"→"쏟었군", "만드셨는지"→"만먹었는지")
        string[][] honorific =
        {
            new[] { "오늘도 내 자개에 정성을 쏟으셨군요.", "오늘도 내 자개에 정성을 쏟았군." },
            new[] { "어떻게 그렇게 정성 들여 만드셨는지 정말 궁금해요.", "어떻게 그렇게 정성 들여 만들었는지 정말 궁금해." },
            new[] { "이 자개는 누가 만드신 거야?", "이 자개는 누가 만든 거야?" },
            new[] { "방금 밥 드셨어?", "방금 밥 먹었어?" },
            new[] { "책을 읽으셨어요?", "책을 읽었어?" },
            new[] { "손을 닫으셨어?", "손을 닫았어?" },
            new[] { "그걸 받으셨구나.", "그걸 받았구나." }
        };
        foreach (string[] pair in honorific)
        {
            string fixedLine = NpcLineChecks.NormalizeSpeech(pair[0], "반말", "밤바다");
            Check(fixedLine == pair[1], "높임 빼기 오타 없음: " + pair[0] + " → " + fixedLine + " (기대 " + pair[1] + ")");
            Check(NpcLineChecks.Typo(fixedLine) == null, "고친 말에 오타 없음: " + fixedLine + " ← " + NpcLineChecks.Typo(fixedLine));
        }

        // 기본 대사·이야기·예시 대사에는 오타도 끝나지 않은 문장도 없다 (모델이 실패했을 때 대신 나가는 말이다)
        int plain = 0;
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string line in spirit.pools.SelectMany(pool => pool.lines).Concat(spirit.stories ?? new List<string>()))
            {
                plain++;
                Check(NpcLineChecks.Typo(line) == null && NpcLineChecks.IncompleteEnding(line) == null,
                        spirit.name + " 기본 대사에 오타·끊긴 문장이 없음: " + line + " ← " + (NpcLineChecks.Typo(line) ?? NpcLineChecks.IncompleteEnding(line)));
            }
        }
        foreach (Persona persona in personas.personas)
        {
            foreach (string line in persona.examples.Concat(persona.stories.Select(story => story.fact)))
            {
                plain++;
                Check(NpcLineChecks.Typo(line) == null && NpcLineChecks.IncompleteEnding(line) == null,
                        persona.name + " 예시·실화에 오타·끊긴 문장이 없음: " + line);
            }
        }
        Console.WriteLine("기본·예시·실화 " + plain + "줄 오타 검사");

        // 2) 오타 검사
        string[] typos = { "오늘도 정성을 쏟었군.", "받었어", "내일 갈께.", "금방 할꺼야.", "ㅋㅋ 재밌다", "몇일 전에 왔어.", "어떻해, 흐려졌어.",
                           "웬지 반가워.", "오랫만이야.", "만먹었는지 궁금해.", "공부를를 했어.", "좋았엇어." };
        foreach (string line in typos)
        {
            Check(NpcLineChecks.Typo(line) != null, "오타를 잡음: " + line);
        }
        string[] clean = { "오늘도 정성을 쏟았군.", "받았어? 닫았어.", "먹었어, 읽었어.", "내일 갈게.", "금방 할 거야.", "며칠 전에 왔어.", "어떡해, 흐려졌어.", "왠지 반가워.", "오랜만이야.", "좋았었어.",
                           "고마웠어.", "몰랐지?", "있었어, 없었어.", "했었어.", "가까워졌어.", "불 꺼 줘." };
        foreach (string line in clean)
        {
            Check(NpcLineChecks.Typo(line) == null, "맞는 말은 오타가 아님: " + line + " ← " + NpcLineChecks.Typo(line));
        }
        ReactionRequest night = Request(6, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        night.Situation = "주인이 안부를 물었다.";
        Expect(validator, Out("answer_status", "player", "오늘도 정성을 쏟었어."), night, OutputProblem.Typo, "출력 검사: 오타(쏟었어)는 Typo");
        // 높임이 섞인 모델 출력은 고친 뒤 오타 없이 통과한다 (S14 #3)
        OutputCheck honorificFix = validator.Check(Out("answer_status", "player", "오늘도 내 자개에 정성을 쏟으셨어요."), night);
        Check(honorificFix.IsValid && honorificFix.Line == "오늘은 내 자개에 정성을 쏟았어.", "S14 #3: '쏟으셨어요'는 '쏟았어'로 ← " + honorificFix.Line + " " + honorificFix.Detail);
        OutputCheck makeFix = validator.Check(Out("answer_status", "player", "어떻게 그렇게 정성 들여 만드셨는지 정말 궁금해요."), night);
        Check(makeFix.IsValid && makeFix.Line.Contains("만들었는지"), "S14 #4: '만드셨는지'는 '만들었는지'로 ← " + makeFix.Line + " " + makeFix.Detail);

        // 3) 대사는 문장으로 끝낸다: 끝의 의성어를 떼고, 끊긴 말이면 새로 만든다 (묘작이 S08 #4)
        Check(NpcLineChecks.StripTrailingInterjection("꼬리까지 깨끗해졌어 히힛!") == "꼬리까지 깨끗해졌어."
                && NpcLineChecks.StripTrailingInterjection("신나! 히힛!") == "신나!"
                && NpcLineChecks.StripTrailingInterjection("고마워, 어흠.") == "고마워."
                && NpcLineChecks.StripTrailingInterjection("히힛! 같이 놀자.") == "히힛! 같이 놀자."
                && NpcLineChecks.StripTrailingInterjection("히힛.") == "히힛."
                && NpcLineChecks.StripTrailingInterjection("꼬리까지 깨끗하게 관리해 줘서 히힛!") == "꼬리까지 깨끗하게 관리해 줘서.",
                "끝의 의성어는 뗌, 앞의 의성어와 의성어뿐인 대사는 그대로");
        ReactionRequest care = Request(9, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful);
        care.Situation = "주인이 관리하기를 골랐고, 주인이 관리해 주었다.";
        Expect(validator, Out("thank_joyful", "player", "주인님, 꼬리까지 깨끗하게 관리해 주셔서 히힛!"), care, OutputProblem.Incomplete,
                "S08 #4: '관리해 줘서 히힛!'은 의성어를 떼면 '줘서'로 끊겨 Incomplete");
        OutputCheck joyful = validator.Check(Out("thank_joyful", "player", "꼬리까지 깨끗해졌어, 고마워! 히힛!"), care);
        Check(joyful.IsValid && joyful.Line == "꼬리까지 깨끗해졌어, 고마워!", "문장으로 끝낸 뒤의 의성어는 떼고 통과 ← " + joyful.Line);
        foreach (string line in new[] { "관리해 줘서.", "너랑 놀면서.", "내 꼬리를" })
        {
            Check(NpcLineChecks.IncompleteEnding(line) != null, "끝나지 않은 문장: " + line);
        }
        foreach (string line in new[] { "고마워서 그래.", "그렇다고!", "어서!", "여기서.", "알아챈다니까.", "고마워.", "신나서 폴짝 뛰었어!", "그러니까.", "국보도 됐고." })
        {
            Check(NpcLineChecks.IncompleteEnding(line) == null, "끝난 문장: " + line + " ← " + NpcLineChecks.IncompleteEnding(line));
        }

        // 4) 시간대·'화면' 문장
        Check(filter.Find("화면이 가까워져서 재밌을 것 같아!") != null && filter.Find("화면이 너에게 가까이 다가왔어.") != null, "'화면이 가까워져서'는 거름 (묘작이 S02 #2)");
        Check(filter.Find("안녕? 오늘 아침이라 반가워.") != null && filter.Find("아침이라 반가워.") != null, "'아침이라 반가워'처럼 시간대를 반가운 이유로 말하면 거름 (S01 #1)");
        Check(filter.IsAllowed("아침이라 그런지 오늘따라 더 반가운 것 같아.") && filter.IsAllowed("아침에 찾아줘서 반가워.") && filter.IsAllowed("오늘 밤엔 참새랑 술래잡기 할까?"),
                "자연스러운 시간대 인사는 통과 (S01 #3·#4)");

        // 5) 시나리오별 최근 대사: 같은 도깨비의 같은 선택지끼리만 비교하고, 10개 중 90% 이상 겹치면 새로 만든다
        var backend = new FakeBackend();
        var assembler = new PromptAssembler(personas, actions);
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, new RuleBasedReactionGenerator(lines, new Random(7))) { SlmTimeout = TimeSpan.FromSeconds(5) };
        Check(manager.RecentLineCount == 5 && slm.MaxAttempts == 1, "최근 대사 5개, 그 자리 생성 1번이 기본");
        slm.MaxAttempts = 2; // 아래는 반복을 다시 만들기로 피하는 것을 본다
        backend.Replies.Enqueue(Out("thank_calm", "player", "관리해 줘서 고마워, 덕분에 더 선명해졌어."));
        NpcResponse first = Ask(manager, Care(6));
        backend.Replies.Enqueue(Out("thank_calm", "player", "관리해 줘서 고마워, 덕분에 더 선명해졌어, 정말."));   // 90% 이상 겹침 → 한 번 더
        backend.Replies.Enqueue(Out("thank_calm", "player", "옻칠이 다시 반짝이네, 고마워."));
        NpcResponse second = Ask(manager, Care(6));
        Check(first.ShouldShow && second.ShouldShow && !second.UsedFallback && second.Reaction.Line == "옻칠이 다시 반짝이네, 고마워." && backend.Calls == 3
                && second.Reaction.Note != null && second.Reaction.Note.Contains("Repeated"),
                "관리 대사가 최근 대사와 90% 이상 겹치면 새로 만들어 다른 대사를 씀 ← " + second.Note + " / " + second.Reaction.Line);
        Check(manager.RecentLinesOf(6, NpcInputs.Care).Count == 2 && manager.RecentLinesOf(6, NpcInputs.Tap).Count == 0 && manager.RecentLinesOf(6).Count == 2,
                "최근 대사는 도깨비 + 선택지(시나리오)마다 따로 기억");
        backend.Replies.Enqueue(Out("greet", "player", "관리해 줘서 고마워, 덕분에 더 선명해졌어."));
        NpcResponse otherScenario = Ask(manager, Request(6, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(otherScenario.ShouldShow && !otherScenario.UsedFallback, "다른 선택지(탭)의 대사끼리는 비교하지 않음 ← " + otherScenario.Note);

        // 5-1) 그 자리 생성이 실패하면 다시 만들지 않고 까먹은 말 (2026-12-09). 정화 부탁 장면·모델을 부르지 않은 경우는 기본 대사 그대로
        var forgotBackend = new FakeBackend();
        var forgotSlm = new SlmReactionGenerator(forgotBackend, assembler, validator);
        forgotSlm.LoadAsync(CancellationToken.None).Wait();
        var forgotManager = new NpcRequestManager(forgotSlm, new RuleBasedReactionGenerator(lines, new Random(7))) { SlmTimeout = TimeSpan.FromSeconds(5), UsePrefetched = false };
        forgotBackend.Reply = Out("dance", "player", "고마워!"); // 후보에 없는 행동 — 늘 검사에 걸린다 (UnknownAction)
        NpcResponse forgot1 = Ask(forgotManager, Care(6));
        NpcResponse forgot2 = Ask(forgotManager, Care(6));
        Check(forgot1.ShouldShow && Array.IndexOf(NpcRequestManager.ForgotLines, forgot1.Reaction.Line) >= 0 && forgotBackend.Calls == 2
                && forgot1.UsedFallback && forgot1.Note.EndsWith(NpcRequestManager.ForgotNote) && forgot1.Note.Contains("UnknownAction") && Care(6).Candidates.Exists(c => c.ActionId == forgot1.Reaction.ActionId),
                "검사에 걸리면 다시 만들지 않고(모델 1번) 까먹은 말, 행동은 기본 대사가 고른 것 ← " + forgot1.Note + " / " + forgot1.Reaction.Line + " / 모델 " + forgotBackend.Calls + "번");
        Check(forgot2.ShouldShow && Array.IndexOf(NpcRequestManager.ForgotLines, forgot2.Reaction.Line) >= 0 && forgot2.Reaction.Line != forgot1.Reaction.Line,
                "잇달아 까먹으면 최근 대사에 없는 다른 끝(… · ㅠ · ㅜㅜ) ← " + forgot1.Reaction.Line + " / " + forgot2.Reaction.Line);
        forgotBackend.Reply = Out("dance", "player", "고마워!");
        NpcResponse fadedFail = Ask(forgotManager, Status(5, "FADED", null));
        Check(fadedFail.ShouldShow && fadedFail.UsedFallback && Array.IndexOf(NpcRequestManager.ForgotLines, fadedFail.Reaction.Line) < 0
                && fadedFail.Reaction.AsksCare && NpcLineChecks.HasAsk(fadedFail.Reaction.Line),
                "정화 부탁 장면(흐려짐)은 실패해도 부탁이 든 기본 대사 ← " + fadedFail.Reaction.Line);
        forgotBackend.Reply = null;
        forgotBackend.Throw = new InvalidOperationException("모델 오류 흉내");
        NpcResponse errorFail = Ask(forgotManager, Care(6));
        forgotBackend.Throw = null;
        Check(errorFail.ShouldShow && Array.IndexOf(NpcRequestManager.ForgotLines, errorFail.Reaction.Line) >= 0 && errorFail.Note.Contains("Error"),
                "모델 오류도 까먹은 말 ← " + errorFail.Note);
        forgotBackend.Delayed = ct => Task.Delay(5000, ct).ContinueWith(_ => Out("thank_calm", "player", "고마워!"));
        forgotManager.SlmTimeout = TimeSpan.FromMilliseconds(200);
        NpcResponse timeoutFail = Ask(forgotManager, Care(6));
        forgotBackend.Delayed = null;
        Check(timeoutFail.ShouldShow && Array.IndexOf(NpcRequestManager.ForgotLines, timeoutFail.Reaction.Line) >= 0 && timeoutFail.Note.Contains("시간 초과"),
                "시간 초과도 까먹은 말 ← " + timeoutFail.Note);
        forgotManager.SlmTimeout = TimeSpan.FromSeconds(5);
        forgotBackend.Reply = Out("dance", "player", "고마워!");
        forgotManager.ForgetOnFailure = false;
        NpcResponse oldFail = Ask(forgotManager, Care(6));
        forgotManager.ForgetOnFailure = true;
        Check(oldFail.ShouldShow && oldFail.UsedFallback && Array.IndexOf(NpcRequestManager.ForgotLines, oldFail.Reaction.Line) < 0 && oldFail.Note.EndsWith("→ 기본 대사"),
                "ForgetOnFailure false 면 예전처럼 기본 대사 ← " + oldFail.Reaction.Line);
        forgotManager.SlmEnabled = false;
        NpcResponse noModel = Ask(forgotManager, Care(6));
        forgotManager.SlmEnabled = true;
        Check(noModel.ShouldShow && Array.IndexOf(NpcRequestManager.ForgotLines, noModel.Reaction.Line) < 0,
                "모델을 부르지 않았으면(SLM 꺼짐) 기본 대사 그대로 ← " + noModel.Reaction.Line);
        var backgroundRequest = Care(6);
        backgroundRequest.Background = true;
        forgotBackend.Reply = Out("dance", "player", "고마워!");
        forgotBackend.Calls = 0;
        Check(!Run(forgotSlm, backgroundRequest).IsSuccess && forgotBackend.Calls == 2, "미리 만들기(Background)는 예전처럼 2번까지 만든다 ← 모델 " + forgotBackend.Calls + "번");

        // 6) 3일 전에 온 친구에게 "오랜만이야" (향산이 S06)
        ReactionRequest regular = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        regular.Situation = "최근 30일 동안 4번 온 친구가 전시관을 둘러보고 있다.";
        regular.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "4"));
        regular.Facts.Add(new Fact(NpcFactKeys.VisitDays, "오늘, 3일 전, 9일 전, 20일 전"));
        OutputCheck absence = validator.Check(Out("wander_recall", "player", "오랜만이야, 친구야."), regular);
        Check(absence.IsValid && absence.Line == "또 왔네, 친구야.", "3일 전에도 온 친구에게 '오랜만'은 거르지 않고 '또 왔네'로 고침 ← " + absence.Line);
        Expect(validator, Out("wander_recall", "player", "3일 전에 오고 또 왔네, 반가워."), regular, OutputProblem.None, "방문 기록(3일 전)을 그대로 말하면 통과");
        ReactionRequest returned = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        returned.Situation = "최근 30일 동안 2번 온 친구가 전시관을 둘러보고 있다.";
        returned.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "2"));
        returned.Facts.Add(new Fact(NpcFactKeys.VisitDays, "오늘, 12일 전"));
        Expect(validator, Out("wander_recall", "player", "오랜만이야, 친구야."), returned, OutputProblem.None, "12일 만에 온 친구에게 '오랜만'은 통과");

        // 7) 예시 대사를 그대로 옮기면 거른다 (향산이 S12 #1)
        ReactionRequest status = Request(2, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        status.Situation = "주인이 안부를 물었다.";
        Expect(validator, Out("answer_status", "player", "좋은 향은 천천히 퍼지는 게 제일 예쁘지?"), status, OutputProblem.PersonaCopy, "예시 대사를 그대로 옮기면 PersonaCopy");
        Check(!personas.Find(2).toOwner.Contains("손녀"), "향산이 태도 칸에 '손녀'가 없음 (\"손녀분께\"로 옮겼다)");
    }

    private static ReactionRequest Care(int relicId)
    {
        ReactionRequest request = Request(relicId, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankCalm);
        request.Situation = "주인이 관리하기를 골랐고, 주인이 관리해 주었다.";
        return request;
    }

    // ---------- 2026-11-13 두 번째 시험 결과 반영: 90% 겹침·설명 지시문·호칭 대명사·닉네임 님·끊긴 말 ----------

    private static void CheckRound3(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 두 번째 시험 반영: 90% 겹침·설명 지시문·호칭·끊긴 말 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 1) 90% 이상 겹쳐야 같은 대사다 (80%대는 다른 대사)
        Check(NpcLineChecks.SimilarPairs == 0.9 && NpcLineChecks.ContainedShare == 0.9 && NpcLineChecks.SimilarOpening == 0.9, "같은 대사 기준은 90%");
        Check(NpcLineChecks.Similar("정성껏 관리해 줘서 고마워.", "관리해 줘서 고마워.") == null, "82% 겹침(S07 #2)은 다른 대사 (90% 기준)");
        Check(NpcLineChecks.Similar("관리해 줘서 고마워, 덕분에 더 선명해졌어.", "관리해 줘서 고마워, 덕분에 더 선명해졌어, 정말.") != null, "90% 이상 겹치면 같은 대사");
        Check(NpcLineChecks.Similar("이틀 전 관리해 줘서 정말 고마워.", "선명하게 닦아줘서 정말 고마워. 구름 무늬가 더 또렷해진 것 같아.") == null, "일부만 겹치면 다른 대사");
        Check(NpcLineChecks.Similar("고마워, 또 와 줘서 반가워!", "고마워, 또 와 줘서 반가워") != null, "부호만 다르면 같은 대사");

        // 2) 설명 지시문·메타 낱말을 거른다 (실행 결과에서 대사로 나온 것)
        string[] meta =
        {
            "너는 순찰을 돌며 친구에게 인사해.", "너는 전시관을 다니며 반겨 줘.", "안개가 자욱해져서 선명도가 흐려졌어.", "선명도가 흐려졌어, 닦아 줘.",
            "지금 시간대는 아침이야.", "최근 방문한 날이 오늘이야.", "주인이 아침에 찾아와 너를 탭했다.", "오늘은 7번이나 온횟수가 많아."
        };
        foreach (string line in meta)
        {
            Check(filter.Find(line) != null, "설명 지시문·메타 낱말은 거름: " + line);
        }
        foreach (string line in new[] { "너는 정말 다정해.", "너는 어디서 왔어?", "친구야, 또 와 줘서 고마워.", "먼지가 쌓여서 흐려졌어, 닦아 줘.", "순찰은 내가 돌고 있었어." })
        {
            Check(filter.IsAllowed(line), "정상 대사는 통과: " + line + " ← " + filter.Find(line));
        }
        foreach (Persona persona in personas.personas)
        {
            string wrong;
            foreach (string line in new[] { "처음 왔나?", "순찰 잘 다녀왔나?", "밥은 먹었나?", "아무도 없나?" })
            {
                Check(!NpcLineChecks.SpeechMatches(line, persona.endingHint, out wrong), persona.name + " 하게체 '~나?'는 걸림: " + line);
            }
            foreach (string line in new[] { "뭐 하고 있나 봐.", "어디 가나 싶어서 와 봤어.", "나는 괜찮아." })
            {
                Check(NpcLineChecks.SpeechMatches(line, persona.endingHint, out wrong), persona.name + " '~나 봐'는 통과: " + line + " ← " + wrong);
            }
        }

        // 3) 조사가 붙은 '주인'은 지우지 않고 대명사로 (지우면 "보니 반가워!"로 끊긴다)
        string[][] pronouns =
        {
            new[] { "주인을 보니 반가워!", "너를 보니 반가워!" },
            new[] { "주인이 날 관리해 줘서 고마워!", "네가 날 관리해 줘서 고마워!" },
            new[] { "주인한테 자랑했지?", "너한테 자랑했지?" },
            new[] { "주인님, 고마워!", "고마워!" },
            new[] { "고마워, 주인님.", "고마워." },
            new[] { "주인아, 놀자!", "놀자!" },
            new[] { "주인 덕분에 빛나게 됐어.", "주인 덕분에 빛나게 됐어." }
        };
        foreach (string[] pair in pronouns)
        {
            string got = NpcLineChecks.StripAddress(pair[0], null);
            if (pair[1] == pair[0])
            {
                continue; // '주인' 다음에 조사 없이 낱말이 이어지면 호칭이 아니다
            }
            Check(got == pair[1], "주인 호칭 처리: " + pair[0] + " → " + got + " (기대 " + pair[1] + ")");
        }
        Check(NpcLineChecks.NormalizeSpeech("주인을 보니 반가워요!", "반말", "묘작이") == "너를 보니 반가워!", "S02 #4: '주인을 보니 반가워요!' → '너를 보니 반가워!' ← " + NpcLineChecks.NormalizeSpeech("주인을 보니 반가워요!", "반말", "묘작이"));

        // 4) 닉네임에 '님'을 붙이지 않는다 (반말)
        Check(NpcLineChecks.NormalizeSpeech("안녕, 도윤님. 이틀 전 관리 받아서 고마워요.", "반말", "구름결", null, "도윤") == "안녕, 도윤. 이틀 전 관리 받아서 고마워.", "'도윤님'은 '도윤'으로");
        ReactionRequest nick = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        nick.Situation = "주인이 안부를 물었다. 너는 이틀 전에 닦아 관리를 받았다. 고마움을 전한다.";
        nick.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "2"));
        nick.Nickname = "도윤";
        nick.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck nicked = validator.Check(Out("answer_status", "player", "안녕, 도윤님. 이틀 전 관리 받아서 정말 고마워요."), nick);
        Check(nicked.IsValid && nicked.Line == "이틀 전 관리 받아서 정말 고마워.", "출력 검사가 닉네임의 '님'을 떼고 고마움이 든 한 문장만 남김 ← " + nicked.Line + " " + nicked.Detail);

        // 5) 끝의 의성어를 떼고 남은 말이 조사로 끊겼으면 새로 만든다 (묘작이 S08 #4: "…예뻐 보여서 기분이 히히!")
        Check(NpcLineChecks.StripTrailingInterjection("오늘은 내가 제일 예뻐 보여서 기분이 히히!") == "오늘은 내가 제일 예뻐 보여서 기분이", "조사로 끝나면 마침표를 붙이지 않음");
        ReactionRequest joy = Request(9, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful);
        joy.Situation = "주인이 관리하기를 골랐고, 주인이 관리해 주었다.";
        Expect(validator, Out("thank_joyful", "player", "주인님, 오늘은 내가 제일 예뻐 보여서 기분이 히히!"), joy, OutputProblem.Incomplete, "'기분이 히히!'는 '기분이'로 끊겨 Incomplete");
        Expect(validator, Out("thank_joyful", "player", "오늘은 내가 제일 예뻐 보여서 기분이 좋아! 히히!"), joy, OutputProblem.None, "문장으로 끝낸 뒤의 의성어는 떼고 통과");
        Check(NpcLineChecks.IncompleteEnding("오늘은 기분이") != null && NpcLineChecks.IncompleteEnding("나도 기분이.") == null && NpcLineChecks.IncompleteEnding("누가?") == null,
                "문장 부호 없이 조사로 끝나면 끊긴 말, 부호가 있으면 끝난 말");

        // 6) 탭 상황: 찾아온 주인
        var builder = new NpcContextBuilder(personas);
        NpcContextInput tap = Owner(8, NpcInputs.Tap, "CLEAR", null);
        tap.Now = Today.AddHours(8);
        Check(builder.Build(tap).Request.Situation == "주인이 아침에 찾아왔다.", "탭 상황: 주인이 아침에 찾아와 탭했다 ← " + builder.Build(tap).Request.Situation);
    }

    // ---------- 2026-11-13 세 번째 시험 반영: 금지 없는 프롬프트·응답 시간(읽는 글·쓰는 토큰·재시도) ----------

    private static void CheckLatency(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines,
                                     List<Dictionary<string, object>> scenes, Dictionary<string, string> labels)
    {
        Console.WriteLine("=== 세 번째 시험 반영: 금지 없는 프롬프트·응답 시간 ===");
        var assembler = new PromptAssembler(personas, actions, new PromptOptions { TargetLabels = labels });
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);

        // 1) 규칙은 해야 할 것만 — 금지 표현 없음, 짧음
        string[] rules =
        {
            PromptAssembler.RuleBond, PromptAssembler.RuleFacts, PromptAssembler.RuleRole, PromptAssembler.RuleLine, PromptAssembler.RuleSpeech,
            PromptAssembler.RuleOrder, PromptAssembler.RuleVary, PromptAssembler.RuleExamples, PromptAssembler.RuleNoRepeat
        };
        foreach (string rule in rules)
        {
            string negative = new[] { "않", "말고", "말 것", "마라", "금지", "못 ", "넣지" }.FirstOrDefault(w => rule.Contains(w));
            Check(negative == null, "규칙에 금지 표현이 없음: " + rule + " ← " + negative);
        }
        Check(rules.Take(9).Sum(r => r.Length) <= 350, "규칙 전체가 짧음 (읽는 시간을 줄인다) ← " + rules.Take(9).Sum(r => r.Length) + "자");
        foreach (Persona persona in personas.personas)
        {
            foreach (string field in new[] { persona.traits, persona.emotionStyle, persona.speechStyle, persona.toOwner, persona.toVisitor, persona.onCare, persona.values }
                    .Concat(persona.examples))
            {
                string negative = new[] { "않", "말고", "지 말", "금지", "못 " }.FirstOrDefault(w => (field ?? "").Contains(w));
                Check(negative == null, persona.name + " 성격·말투·태도 칸에 금지 표현이 없음: " + field + " ← " + negative);
            }
        }

        // 2) 읽는 글을 줄였다: 시스템 메시지 평균 약 650자, 사용자 메시지 평균 약 260자 (전에는 970자·390자)
        int count = 0;
        int totalSystem = 0;
        int totalUser = 0;
        foreach (Dictionary<string, object> scene in scenes)
        {
            NpcPrompt prompt = assembler.Build(ToRequest(scene));
            if (prompt == null)
            {
                continue;
            }
            count++;
            totalSystem += prompt.System.Length;
            totalUser += prompt.User.Length;
            Check(prompt.User.Length <= 420, scene["id"] + " 사용자 메시지가 짧음 ← " + prompt.User.Length + "자");
            Check(!prompt.User.Contains("말풍선") && !prompt.User.Contains("건드릴 수 없") && !prompt.User.Contains("선명도") && !prompt.User.Contains("가치관"),
                    scene["id"] + " 사용자 메시지에 대사로 옮길 설명 낱말이 없음");
        }
        Check(totalSystem / count <= 700 && totalUser / count <= 300, "평균 시스템 " + totalSystem / count + "자 · 사용자 " + totalUser / count + "자");

        // 3) 쓰는 토큰을 줄였다: 모델이 적을 칸만 문법·스키마에 둔다, 출력 한도 40토큰
        ReactionRequest greet = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        NpcPrompt greetPrompt = assembler.Build(greet);
        Check(greetPrompt.JsonSchema == "{\"type\":\"object\",\"properties\":{\"line\":{\"type\":\"string\"}},\"required\":[\"line\"]}"
                && greetPrompt.User.Contains("할 일: " + assembler.TaskMeaning(greet) + "\n") && actions.Find(NpcActions.Greet).meanings.Contains(assembler.TaskMeaning(greet)) && !greetPrompt.User.Contains("후보:") && !greetPrompt.User.Contains("대상"),
                "행동·대상이 하나뿐이면 스키마는 line 만, 후보 목록 대신 '할 일' 한 줄 ← " + greetPrompt.User);
        ReactionRequest care = Request(6, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        NpcPrompt carePrompt = assembler.Build(care);
        Check(carePrompt.JsonSchema.Contains("\"action\"") && !carePrompt.JsonSchema.Contains("\"target\"") && carePrompt.Grammar.Contains("thank_joyful")
                && carePrompt.Grammar.Contains("thank_calm") && !carePrompt.Grammar.Contains("target") && carePrompt.User.Contains("후보:") && !carePrompt.User.Contains("대상"),
                "대상만 하나뿐이면 action+line ← " + carePrompt.Grammar);
        var paired = new ReactionRequest { RequestId = "p", RelicId = 8, Mode = InteractionMode.Owner, Input = NpcInputs.Tap, Situation = "시험" };
        paired.Candidates.Add(new ActionCandidate(NpcActions.Greet, NpcTargets.Player));
        paired.Candidates.Add(new ActionCandidate(NpcActions.AnswerStatus, "building:1"));
        NpcPrompt fullPrompt = assembler.Build(paired);
        Check(fullPrompt.JsonSchema.Contains("\"target\"") && fullPrompt.Grammar.Contains("target") && fullPrompt.User.Contains("대상 ID 뜻"), "대상이 여럿이면 전부 (action·target·line)");

        // 모델이 칸을 비워도 검사기가 후보로 채운다
        Check(validator.Check("{\"line\":\"왔구나, 순찰은 내가 했어.\"}", greet).IsValid && validator.Check("{\"line\":\"왔구나, 순찰은 내가 했어.\"}", greet).ActionId == "greet"
                && validator.Check("{\"action\":\"thank_joyful\",\"line\":\"히힛, 고마워!\"}", care).TargetId == NpcTargets.Player, "빠진 action·target 칸은 후보로 채움");

        // 4) 응답 시간 규칙: 기다리는 시간 3초, 느린 시도는 다시 만들지 않는다
        var backend = new FakeBackend();
        var generator = new SlmReactionGenerator(backend, assembler, validator);
        generator.LoadAsync(CancellationToken.None).Wait();
        Check(new NpcRequestManager(generator, new RuleBasedReactionGenerator(lines, new Random(7))).SlmTimeout == TimeSpan.FromSeconds(3), "SLM 을 기다리는 시간은 3초 (넘으면 기본 대사)");
        Check(generator.MaxAttempts == 1 && generator.BackgroundMaxAttempts == 2 && generator.RetryOnlyWithin == TimeSpan.FromMilliseconds(1500),
                "그 자리 생성은 다시 만들지 않음, 미리 만들기는 최대 2번, 다시 만들 때는 1.5초 안에 끝난 시도만");
        generator.MaxAttempts = 2; // 아래는 다시 만들 때의 시간 규칙을 본다
        backend.Reply = Out("greet", "player", "이거 어떠세요!");
        backend.Calls = 0;
        Run(generator, Request(9, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(backend.Calls == 2, "빠른 기기: 어미가 틀리면 한 번 더 만든다 (" + backend.Calls + "번)");
        backend.Calls = 0;
        generator.RetryOnlyWithin = TimeSpan.FromMilliseconds(50);
        backend.Delayed = c => Task.Delay(150).ContinueWith(_ => Out("greet", "player", "이거 어떠세요!"));
        ReactionResult slow = Run(generator, Request(9, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(!slow.IsSuccess && backend.Calls == 1 && slow.FailReason == FailReason.InvalidOutput,
                "느린 기기: 한 번 만드는 데 오래 걸렸으면 검사에 걸려도 다시 만들지 않고 곧바로 기본 대사로 (" + backend.Calls + "번)");
        backend.Delayed = null;
        generator.RetryOnlyWithin = TimeSpan.FromMilliseconds(1500);

        // 5) 상황 문장은 짧다: 읽을 글을 줄이고 "순찰을 돌며" 같은 설명을 옮기지 않게
        var builder = new NpcContextBuilder(personas);
        NpcContextInput visitor = Guest(8, NpcInputs.Visit, 7);
        Check(builder.Build(visitor).Request.Situation == "최근 30일 동안 7번 온 친구가 와 있다.", "손님 상황 문장은 한 문장 — 명사 '전시관'을 읽은 모델이 '전시관이 참 포근하네'라고 인상을 말해 뺐다 ← " + builder.Build(visitor).Request.Situation);
        Check(builder.Build(Guest(8, NpcInputs.Visit, 1)).Request.Situation == "처음 온 친구가 와 있다." && !PromptAssembler.RuleBond.Contains("전시관"), "첫 방문 상황 문장도 한 문장, 규칙에도 '전시관' 명사 없음");
        Check(assembler.Build(builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 2)).Request).User.Contains("몸 상태: 선명"), "사실 칸의 이름은 '선명도' 대신 '몸 상태'");
    }

    // ---------- 2026-11-13 네 번째 시험 반영: 같은 감사의 반복·'너한테 닦아 줘' ----------

    private static void CheckRound5(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 네 번째 시험 반영: 첫 낱말로 반복 줄이기·호칭 문맥 ===");
        var filter = new NpcLineFilter(forbidden);
        var assembler = new PromptAssembler(personas, actions);

        // 1) 요청마다 다른 첫 낱말: 같은 시나리오를 거듭 불러도 프롬프트가 달라진다 (관리해 줘서 고마워만 되풀이하던 것)
        foreach (Persona persona in personas.personas)
        {
            ReactionRequest care = Request(persona.relicId, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
            care.Situation = "주인이 관리하기를 골랐고, 주인이 관리해 주었다.";
            var starters = new List<string>();
            var prompts = new HashSet<string>();
            for (int variation = 0; variation < ClearStarters.Length; variation++)
            {
                care.Variation = variation;
                starters.Add(PromptAssembler.Starter(care));
                prompts.Add(assembler.Build(care).User);
            }
            // 2026-11-26: 관리 감사의 첫 낱말은 여섯이다 (요청 관리자가 무작위로 고른다)
            string[] ownClear = PromptAssembler.StartersFor(persona.relicId, "clear");
            Check(starters.Distinct().Count() == ClearStarters.Length && prompts.Count == ClearStarters.Length && starters.All(w => ownClear.Contains(w)),
                    persona.name + " 관리 감사: 번호 여섯이면 그 도깨비의 첫 낱말 여섯·프롬프트가 모두 다름 ← " + string.Join("/", starters.ToArray()));
            care.Variation = 2;
            string user = assembler.Build(care).User;
            Check(user.Contains(PromptAssembler.StarterLabel + ": " + PromptAssembler.Starter(care) + "\n") || user.Contains(PromptAssembler.StarterLabel + ": " + PromptAssembler.Starter(care) + "\n\n"),
                    persona.name + " 사용자 메시지에 '첫 낱말: …' 줄");
        }
        foreach (string word in new[] { "안녕", "왔구나", "와", "반가워", "기다렸어", "어서", "드디어", "마음껏", "몸이", "많이", "요즘", "점점", "혹시", "이대로", "어느새", "자꾸", "덕분에", "이제", "훨씬", "개운해", "깨끗해졌어", "개운하게", "깨끗하게", "환영해", "편하게", "구경하러", "천천히", "자주", "이번에도", "또", "다시", "오늘도" })
        {
            Check(filter.IsAllowed(word) && NpcLineChecks.Typo(word) == null, "첫 낱말 '" + word + "' 은 금칙어·오타가 아님");
        }
        ReactionRequest recall = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        ReactionRequest first = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        var recallWords = new HashSet<string>();
        var firstWords = new HashSet<string>();
        for (int v = 0; v < 6; v++)
        {
            recall.Variation = v;
            first.Variation = v;
            recallWords.Add(PromptAssembler.Starter(recall));
            firstWords.Add(PromptAssembler.Starter(first));
        }
        Check(!firstWords.Contains("또") && !firstWords.Contains("자주") && !firstWords.Contains("이번에도"), "첫 방문 손님에게는 '또'·'자주'로 시작하지 않음");
        Check(recallWords.Contains("자주") && !recallWords.Contains("안녕") && recallWords.Count == 6, "단골 손님의 첫 낱말은 알아보는 말 ← " + string.Join("/", recallWords.ToArray()));
        ReactionRequest memory = Request(6, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.RecallTalk);
        Check(PromptAssembler.Starter(memory) == null && !assembler.Build(memory).User.Contains(PromptAssembler.StarterLabel), "지난 대화 꺼내기에는 첫 낱말이 없음 (기억 하나에 집중)");
        Check(PromptAssembler.FlavorHint == "(내 이야기)", "곁들일 거리는 내 이야기 (첫 낱말과 겹치지 않고, 일어난 일로 읽지 않게)");

        // 2) 주인 호칭: 목적어·받는 이가 부탁·관리 동사 앞이면 지우고, 주어는 대명사로
        string[][] address =
        {
            new[] { "흐려진 몸 때문에 마음이 아파서 주인님께 닦아 달라고 부탁드려요.", "흐려진 몸 때문에 마음이 아파서 닦아 줘." },
            new[] { "주인을 닦아 주시면 금방 활기차질 거예요, 주인님.", "닦아 주면 금방 활기차질 거야." },
            new[] { "주인한테 닦아 줄래?", "닦아 줄래?" },
            new[] { "주인을 오래 못 봐서 몸이 흐릿해졌어요.", "너를 오래 못 봐서 몸이 흐릿해졌어." },
            // 2026-11-16: 부탁하는 말의 주어는 "네가"로 바꾸지 않고 지운다 ("네가 닦아 주면"은 너에게 시키는 말처럼 들린다, 시험 S12)
            new[] { "주인이 닦아 주면 선명해질 거예요.", "닦아 주면 선명해질 거야." },
            new[] { "주인한테 자랑했지?", "너한테 자랑했지?" },
            new[] { "주인을 보니 반가워요!", "너를 보니 반가워!" }
        };
        foreach (string[] pair in address)
        {
            string got = NpcLineChecks.NormalizeSpeech(pair[0], "반말", "구름결");
            Check(got == pair[1], "호칭 처리: " + pair[0] + " → " + got + " (기대 " + pair[1] + ")");
        }

        // 3) 탓하는 말·어색한 '오랜만에'를 거른다
        foreach (string line in new[] { "네가 오래 관리를 못 해줘서 몸이 흐려졌어.", "니가 안 닦아 줘서 흐려졌잖아.", "오랜만에 관리를 못 받아서 그런지 몸이 흐려졌어.", "오랜만에 봉인되어 흐려졌어." })
        {
            Check(filter.Find(line) != null, "탓하는 말·어색한 말은 거름: " + line);
        }
        foreach (string line in new[] { "네가 닦아 주면 선명해질 거야.", "오랜만에 닦아 주니 개운해.", "관리를 못 받아서 흐려졌어, 닦아 줘." })
        {
            Check(filter.IsAllowed(line), "정상 대사는 통과: " + line + " ← " + filter.Find(line));
        }

        // 4) 기본 대사가 넉넉하다: 관리 감사는 도깨비마다 다섯 가지 이상 (모델이 거르면 대신 나가는 말이 같은 말만 되풀이하지 않게)
        foreach (SpiritLines spirit in lines.spirits)
        {
            Check(spirit.FindLines(NpcActions.ThankCalm, "").Count >= 5 && spirit.FindLines(NpcActions.ThankJoyful, "").Count >= 5, spirit.name + " 기본 감사 대사 5개 이상");
        }
    }

    // ---------- 2026-11-14 시험 반영: 어색한 시작·끊긴 대사·부탁 빠짐 ----------

    private static void CheckRound6(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-11-14 시험 반영: 어색한 시작·끊긴 대사·부탁 빠짐 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);

        // 1) 어색한 말
        foreach (string line in new[] { "잘 왔지? 다음엔 꼭 같이 가자!", "같이 가자, 구경 가자.", "함께 가볼래?", "아침부터 반가웠다.", "자랑하고 싶어졌다.", "닦아 줘서 선명해졌다." })
        {
            Check(filter.Find(line) != null, "어색한 말은 거름: " + line);
        }
        foreach (string line in new[] { "발굴자, 어서 와!", "발굴자야, 닦아 줘.", "와, 잡았다!", "킁킁, 왔다 왔다! 놀자!", "다음에 또 보자.", "같이 놀자!", "고마워, 선명해졌어.",
                                        "발굴자가 닦아 줘서 고마워.", "발굴자를 기다렸어.", "발굴자는 정말 다정해." })
        {
            Check(filter.IsAllowed(line), "정상 대사는 통과: " + line + " ← " + filter.Find(line));
        }
        Check(NpcLineChecks.NormalizeSpeech("덕분에, 관리해 줘서 고마워요.", "반말", "밤바다") == "덕분에 관리해 줘서 고마워.", "첫 낱말 뒤의 쉼표는 뗌 ← " + NpcLineChecks.NormalizeSpeech("덕분에, 관리해 줘서 고마워요.", "반말", "밤바다"));
        Check(NpcLineChecks.NormalizeSpeech("오늘은 관리해 줘서 고마워, 선명해진 네 모습이 참 예쁘다.", "반말", "향산이", personas.Find(2).ownThings)
                == "오늘은 관리해 줘서 고마워, 선명해진 내 모습이 참 예쁘다.", "자기 모습을 '네 모습'이라고 하지 않음 (향산이 S09 #2)");
        Check(NpcLineChecks.Typo("오늘은 관리해줘서 고마워, ㄷ선명해진 네 모습이 참 예쁘다") != null, "자음만 남은 'ㄷ선명해진'은 오타로 거름");

        // 2) 첫 낱말은 자연스러운 시작이다 ("잘"·"오늘은"은 뺐다)
        var all = new HashSet<string>();
        foreach (string input in new[] { NpcInputs.Tap, NpcInputs.Care, NpcInputs.Visit, NpcInputs.AskStatus })
        {
            foreach (int variation in Enumerable.Range(0, 6))
            {
                ReactionRequest r = input == NpcInputs.Visit ? Request(8, InteractionMode.Visitor, input, NpcActions.WanderRecall) : Request(8, InteractionMode.Owner, input, NpcActions.Greet);
                if (input == NpcInputs.Care)
                {
                    r = Request(8, InteractionMode.Owner, input, NpcActions.ThankCalm);
                }
                if (input == NpcInputs.AskStatus)
                {
                    r = Request(8, InteractionMode.Owner, input, NpcActions.AnswerStatus);
                    r.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
                }
                r.Variation = variation;
                all.Add(PromptAssembler.Starter(r));
            }
        }
        Check(!all.Contains("잘") && !all.Contains("오늘은"), "첫 낱말에 '잘'·'오늘은'이 없음 ← " + string.Join("/", all.ToArray()));
        Check(PromptAssembler.FlavorHint == "(내 이야기)", "곁들일 거리는 '내 이야기'로 (일어난 일로 읽지 않게)");

        // 3) 흐려진 안부에는 부탁이 있어야 한다 (조금 흐려졌어. 마지막 관리는 9일 전이었어.)
        ReactionRequest faded = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        faded.Situation = "주인이 안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다. 주인에게 닦아 달라고 부탁한다.";
        faded.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        faded.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "9"));
        OutputCheck fadedFilled = validator.Check(Out("answer_status", "player", "조금 흐려졌어. 마지막 관리는 9일 전이었어."), faded);
        Check(fadedFilled.IsValid && fadedFilled.Line == "몸이 흐려졌어. " + PromptAssembler.AskFallback(faded), "흐려졌다고만 하고 부탁이 없으면 코드가 부탁을 채움 ← " + fadedFilled.Line + " " + fadedFilled.Detail);
        Expect(validator, Out("answer_status", "player", "살살 닦아 줘."), faded, OutputProblem.None, "부탁이 있으면 통과");
        Expect(validator, Out("answer_status", "player", "요즘 손길이 필요해."), faded, OutputProblem.None, "'손길'도 부탁으로 봄");
        ReactionRequest clear = Request(5, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        clear.Situation = "주인이 안부를 물었다.";
        clear.Facts.Add(new Fact(NpcFactKeys.Clarity, "선명"));
        Expect(validator, Out("answer_status", "player", "나는 잘 지내고 있어."), clear, OutputProblem.None, "선명한 안부는 부탁이 필요 없음");
        // 말줄임 뒤의 '?'는 문장 끝으로 남긴다 — '…'로 합치면 끊긴 대사가 끝난 문장을 잃고 TooLong 이 되었다.
        OutputCheck cutQuestion = validator.Check("{\"line\": \"별일 없었어...? 오늘", clear);
        Check(cutQuestion.IsValid && cutQuestion.Truncated && cutQuestion.Line == "별일 없었어?",
                "끊긴 대사의 '...?'는 '?'로 합쳐 끝난 문장을 남김 ← " + cutQuestion.Line + " " + cutQuestion.Problem + " " + cutQuestion.Detail);
        // 말줄임을 합쳐 드러난 평서 어미의 '?'는 한 번 더 고친다 (CodeRabbit 리뷰). 참 물음('없었어?')은 그대로
        string collapsedStatement = NpcLineChecks.NormalizeSpeech("기분이 좋구나...? 별일 없었어...?", "반말", "말발굽");
        Check(collapsedStatement == "기분이 좋구나. 별일 없었어?", "'좋구나...?'는 '좋구나.'로, '없었어...?'는 '없었어?'로 ← " + collapsedStatement);

        // 4) 토큰 한도에서 끊겨 '}' 만 빠진 JSON 도 읽는다 (묘작이 S08 #4: 문자열은 닫았는데 객체가 안 닫힘)
        ReactionRequest care = Request(9, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful);
        care.Situation = "주인이 관리하기를 골랐고, 주인이 관리해 주었다.";
        OutputCheck repaired = validator.Check("{\"action\": \"thank_joyful\", \"line\": \"덕분에 몸이 가벼워! 관리해 줘서 고마워!\"", care);
        // 관리 감사는 두 문장이 길이에 들면 둘 다 남긴다 (KeepThanksSentences, 2026-12-09 — 그 전에는 "관리해 줘서 고마워!"만 남았다)
        Check(repaired.IsValid && repaired.Line == "덕분에 몸이 가벼워! 관리해 줘서 고마워!", "'}' 가 빠진 JSON 은 닫아 읽음 ← " + repaired.Line + " " + repaired.Detail);
        Expect(validator, "{\"action\": \"thank_joyful\", \"line\": ", care, OutputProblem.NotJson, "값이 없이 끊기면 여전히 NotJson");

        // 5) 문법: 문장 단위로 끝맺는다 — 부호가 오기 전에는 따옴표를 닫지 못하고, 문장은 30자 안에 끝난다.
        //    지난 대화 꺼내기·관리 감사는 문장이 둘까지, 그 밖은 한 문장(끝 부호 전에 글자 5개 이상) — 출력 검사가 버릴 둘째 문장을 만들지 않는다 (2026-11-25)
        ReactionRequest greet = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        string grammar = assembler.Build(greet).Grammar;
        Check(grammar.Contains("line ::= \"\\\"\" one \"\\\"\"") && grammar.Contains("term ::= [.!?~…。]") && grammar.Contains("b ::= [^") && !grammar.Contains("char+")
                && !grammar.Contains("sentence ::="), "인사: 한 문장 문법 ← " + grammar);
        // '。'는 끝 부호(term)이고 문장 안 글자(k·b)에는 없다 — 있으면 "왔구나。 정말 반가워!"가 문법을 지나 두 문장이 된다 (NpcLineChecks.SentenceEnds 는 '。'로 나눈다)
        foreach (string bodyRule in grammar.Split('\n').Where(l => l.StartsWith("k ::= [^") || l.StartsWith("b ::= [^")))
        {
            Check(bodyRule.Contains("。"), "문장 안 글자에서 '。'를 뺌 ← " + bodyRule);
        }
        string oneRule = grammar.Split('\n').First(l => l.StartsWith("one ::="));
        int coreSlots = oneRule.Split(' ').Count(w => w == "k");
        Check(coreSlots == PromptAssembler.OneSentenceMinCore && oneRule.IndexOf(" k", StringComparison.Ordinal) < oneRule.IndexOf("term", StringComparison.Ordinal)
                && oneRule.Count(c => c == 'b') == PromptAssembler.SentenceMaxChars - PromptAssembler.OneSentenceMinCore && !oneRule.Contains("{"),
                "한 문장 규칙: 끝 부호 전에 글자(k) " + PromptAssembler.OneSentenceMinCore + "개를 먼저 쓰고, 나머지는 " + (PromptAssembler.SentenceMaxChars - PromptAssembler.OneSentenceMinCore)
                + "자까지 펼쳐 둠({m,n} 없이) ← " + oneRule);
        string coreClass = grammar.Split('\n').First(l => l.StartsWith("k ::="));
        Check(new[] { " ", ",", "·", "'", ".", "!", "?", "~", "…" }.All(p => coreClass.Contains(p)) && coreClass.StartsWith("k ::= [^"),
                "한 문장 규칙의 글자(k)는 출력 검사가 세지 않는 부호·띄어쓰기를 뺀 것 (NpcLineChecks.Core 와 같은 기준) ← " + coreClass);
        // 관리 감사·지난 대화 꺼내기는 두 문장까지 (고마움이 든 뒤 문장·기억의 내용이 담긴 뒤 문장을 출력 검사가 남긴다)
        foreach (string twoAction in new[] { NpcActions.ThankCalm, NpcActions.ThankJoyful, NpcActions.RecallTalk })
        {
            ReactionRequest twoRequest = Request(8, InteractionMode.Owner, twoAction == NpcActions.RecallTalk ? NpcInputs.AskStatus : NpcInputs.Care, twoAction);
            string twoGrammar = assembler.Build(twoRequest).Grammar;
            // 관리 감사는 첫 문장이 첫 낱말로 시작한다(first, 2026-11-26). 지난 대화 꺼내기는 첫 낱말이 없다
            string twoLine = twoAction == NpcActions.RecallTalk
                    ? "line ::= \"\\\"\" sentence ( \" \" sentence )? \"\\\"\""
                    : "line ::= \"\\\"\" first ( \" \" sentence )? \"\\\"\"";
            Check(twoGrammar.Contains(twoLine) && !twoGrammar.Contains("one ::="), twoAction + ": 두 문장까지 쓰는 문법");
            string sentenceRule = twoGrammar.Split('\n').First(l => l.StartsWith("sentence ::="));
            Check(sentenceRule.Count(c => c == 'b') >= PromptAssembler.SentenceMaxChars && !sentenceRule.Contains("{"),
                    twoAction + ": 문장 규칙은 글자 " + PromptAssembler.SentenceMaxChars + "개까지 펼쳐 둠 (반복 범위 {m,n} 을 못 읽는 런타임에서도 돈다)");
        }
        // 흐려진 안부(모델은 부탁 한 문장만 쓴다)·선명한 안부·손님 관람도 한 문장
        foreach (string oneAction in new[] { NpcActions.AnswerStatus, NpcActions.WanderGreet, NpcActions.WanderRecall })
        {
            string oneGrammar = assembler.Build(Request(8, oneAction == NpcActions.AnswerStatus ? InteractionMode.Owner : InteractionMode.Visitor,
                    oneAction == NpcActions.AnswerStatus ? NpcInputs.AskStatus : NpcInputs.Visit, oneAction)).Grammar;
            Check(oneGrammar.Contains("one ::=") && !oneGrammar.Contains("sentence ::="), oneAction + ": 한 문장 문법");
        }
        var plain = new PromptAssembler(personas, actions, new PromptOptions { SentenceGrammar = false });
        Check(plain.Build(greet).Grammar.Contains("char+") && !plain.Build(greet).Grammar.Contains("sentence ::="), "SentenceGrammar=false 면 예전 문법으로 되돌림");
        Check(grammar.Contains("root ::= \"{\" ws \"\\\"line\\\"\""), "행동·대상이 하나뿐이면 root 는 line 만");
    }

    // ---------- 2026-11-14 두 번째 시험 반영: 호칭 '님'·단골 오랜만·미리 만들어 두기 ----------

    private static void CheckPrefetch(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 호칭 '님'·미리 만들어 두기(백그라운드 보관함) ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));

        // 1) 호칭에 '님'을 붙이지 않는다 — 닉네임과 '발굴자'는 거르지 않고 고쳐서 대사에 나오게 한다
        Check(NpcLineChecks.NormalizeSpeech("안녕, 도윤님. 반가워요.", "반말", "말발굽", null, "도윤") == "안녕, 도윤. 반가워.", "'도윤님' → '도윤'");
        Check(NpcLineChecks.NormalizeSpeech("도윤님께 말해 줄게요.", "반말", "말발굽", null, "도윤") == "도윤한테 말해 줄게.", "'도윤님께' → '도윤한테'");
        Check(NpcLineChecks.NormalizeSpeech("발굴자님, 반가워요!", "반말", "말발굽") == "발굴자, 반가워!", "'발굴자님' → '발굴자' (닉네임이 없어도)");
        Check(NpcLineChecks.NormalizeSpeech("친구님, 어서 와요.", "반말", "말발굽") == "친구, 어서 와.", "'친구님' → '친구'");
        ReactionRequest nick = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        nick.Situation = "처음 온 친구가 전시관을 둘러보고 있다.";
        nick.Nickname = "도윤";
        nick.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck nimFixed = validator.Check(Out("wander_greet", "player", "도윤님, 어서 와요!"), nick);
        Check(nimFixed.IsValid && nimFixed.Line == "도윤, 어서 와!", "출력 검사가 '도윤님'을 고쳐 통과시킴 ← " + nimFixed.Line + " " + nimFixed.Detail);
        ReactionRequest stranger = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        stranger.Situation = "처음 온 친구가 전시관을 둘러보고 있다.";
        OutputCheck strangerFixed = validator.Check(Out("wander_greet", "player", "발굴자님, 어서 와요!"), stranger);
        Check(strangerFixed.IsValid && strangerFixed.Line == "발굴자, 어서 와!", "'발굴자님'도 고쳐 통과시킴 ← " + strangerFixed.Line + " " + strangerFixed.Detail);

        // 호칭은 세 번에 한 번 "한 번 불러 준다"고 적는다 (꼭은 아니어도 가끔 나오게)
        ReactionRequest greeting = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        greeting.Nickname = "도윤";
        greeting.Intimacy = NpcAddress.NicknameLevel;
        var calls = new List<bool>();
        for (int v = 0; v < 6; v++)
        {
            greeting.Variation = v;
            string user = assembler.Build(greeting).User;
            Check(user.Contains("지금 상대: 도윤") && !user.Contains("호칭:"), "프롬프트에 호칭이 지금 상대 줄에 한 번 (Variation " + v + ")");
            calls.Add(user.Contains("지금 상대: 도윤(한 번 불러 준다)"));
        }
        Check(calls.SequenceEqual(new[] { true, false, false, true, false, false }), "세 번에 한 번만 '한 번 불러 준다' ← " + string.Join(",", calls.Select(c => c.ToString()).ToArray()));

        // 2) 단골(최근 방문이 7일 안)에게 "오랜만"은 거르지 않고 "또"로 고친다
        Check(NpcLineChecks.FixLongAbsence("오랜만에 와 줘서 고마워.", "오늘, 3일 전, 9일 전") == "또 와 줘서 고마워.", "'오랜만에' → '또' (3일 전에도 왔다)");
        Check(NpcLineChecks.FixLongAbsence("오랜만이야, 친구야.", "오늘, 어제") == "또 왔네, 친구야.", "'오랜만이야' → '또 왔네'");
        Check(NpcLineChecks.FixLongAbsence("또 왔구나! 오랜만에 보니 너무 반가워!", "오늘, 어제") == "또 왔구나! 다시 보니 너무 반가워!"
                && NpcLineChecks.FixLongAbsence("오랜만에 보니 반가워!", "오늘") == "만나니 반가워!",
                "'오랜만에 보니'는 '보니'만 남기지 않고 '다시 보니'(단골)·'만나니'(처음 온 친구)로");
        Check(NpcLineChecks.FixLongAbsence("오랜만에 또 와 줘서 고마워.", "오늘, 2일 전") == "이렇게 또 와 줘서 고마워." && NpcLineChecks.FixLongAbsence("오랜만에 와 줘서 또 고마워.", "오늘, 2일 전") == "이렇게 와 줘서 또 고마워.",
                "이미 '또'가 있으면 '오랜만에'는 '또'가 아니라 '이렇게'로 ('또 또'가 되지 않게)");
        Check(NpcLineChecks.FixLongAbsence("오랜만에 와 줘서 고마워.", "오늘, 12일 전") == "오랜만에 와 줘서 고마워." && NpcLineChecks.FixLongAbsence("오랜만이야.", null) == "오랜만이야.",
                "7일 넘게 비었거나 기록이 없으면 그대로");
        ReactionRequest regular = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        regular.Situation = "최근 30일 동안 7번 온 친구가 전시관을 둘러보고 있다.";
        regular.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "7"));
        regular.Facts.Add(new Fact(NpcFactKeys.VisitDays, "오늘, 어제, 3일 전, 5일 전"));
        OutputCheck recalled = validator.Check(Out("wander_recall", "player", "오랜만에 와 줘서 고마워, 친구야."), regular);
        Check(recalled.IsValid && recalled.Line == "또 와 줘서 고마워, 친구야.", "단골에게 '오랜만에'는 '또'로 고쳐 통과 ← " + recalled.Line + " " + recalled.Detail);
        ReactionRequest firstVisit = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        firstVisit.Situation = "처음 온 친구가 전시관을 둘러보고 있다.";
        firstVisit.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "1"));
        Expect(validator, Out("wander_greet", "player", "오랜만이야, 어서 와."), firstVisit, OutputProblem.WrongHistory, "첫 방문에 '오랜만'은 여전히 거름");

        // 3) 더 잡은 어색한 말
        foreach (string line in new[] { "내가 닦아줄게, 주인.", "내가 관리해줄게.", "내가 도와줄게." })
        {
            Check(filter.Find(line) != null, "닦이는 쪽이 '닦아줄게'라고 하면 거름: " + line);
        }
        Check(NpcLineChecks.NormalizeSpeech("요즘 몸이 흐려서 주인님께 닦아 달라고 부탁드리고 싶어요.", "반말", "구름결") == "요즘 몸이 흐려서 닦아 줘.", "'닦아 달라고 부탁드리고 싶어요' → '닦아 줘' (\"닦아 줘드리고 싶어\" 가 되지 않게) ← "
                + NpcLineChecks.NormalizeSpeech("요즘 몸이 흐려서 주인님께 닦아 달라고 부탁드리고 싶어요.", "반말", "구름결"));
        Check(filter.Find("또 보는구나, 오늘도 왔네.") == null && NpcLineChecks.NoRecordContradiction("와, 오늘 아침부터 또 보는구나!", "주인이 아침에 찾아와 너를 탭했다.") == "또보는", "기록이 없는데 '또 보는구나'는 어긋남");
        Check(PromptAssembler.FlavorKey(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet)) == null
                && PromptAssembler.FlavorKey(Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet)) == null,
                "탭·손님에는 곁들일 거리를 싣지 않음 (\"반가워서 내 말 그림 줬어\") — 다양성은 첫 낱말이");

        // 4) 미리 만들어 둔 대사: 보관함 (중복·시간·최근 대사)
        Check(new NpcLineCache().MaxPerKey == 8, "보관함은 상황마다 기본 8개까지 (2026-12-08 에 3 에서 늘림)");
        var cache = new NpcLineCache { MaxPerKey = 3 };
        DateTime clock = new DateTime(2026, 11, 14, 12, 0, 0);
        cache.Now = () => clock;
        ReactionRequest template = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        template.Situation = "주인이 낮에 찾아와 너를 탭했다.";
        Func<string, ReactionResult> made = text => ReactionResult.Success("c", "greet", "player", text, ReactionSource.Slm);
        Check(cache.Add(template, made("왔구나, 순찰은 내가 했어.")) && cache.Add(template, made("여기 왔어? 별일 없었지?")), "보관함에 넣음");
        Check(!cache.Add(template, made("왔구나 순찰은 내가 했어!")), "이미 있는 대사와 90% 이상 겹치면 넣지 않음");
        Check(cache.Add(template, made("어서 와, 약속은 지켰어.")) && !cache.Add(template, made("전혀 다른 말이야, 안녕.")) && cache.Count(template) == 3, "상황마다 최대 3개");
        var pairs = cache.LinesFor(template);
        bool distinct = true;
        for (int i = 0; i < pairs.Count; i++)
        {
            for (int j = i + 1; j < pairs.Count; j++)
            {
                distinct &= NpcLineChecks.Similar(pairs[i], pairs[j]) == null;
            }
        }
        Check(distinct, "보관한 대사끼리는 모두 90% 아래로 겹침");
        ReactionRequest other = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        other.Situation = "주인이 밤에 찾아와 너를 탭했다.";
        Check(cache.TryTake(other, null) == null && cache.Count(other) == 0, "다른 상황(시간대)의 대사는 꺼내지 않음");
        ReactionRequest sameContext = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        sameContext.Situation = "주인이 낮에 찾아와 너를 탭했다.";
        sameContext.Variation = 9;
        sameContext.Facts.Add(new Fact(NpcFactKeys.Awakening, "각성"));
        Check(NpcLineCache.KeyOf(sameContext) == NpcLineCache.KeyOf(template), "열쇠에는 곁들일 거리 번호·각성 단계가 들어가지 않음");
        ReactionResult taken = cache.TryTake(sameContext, new[] { "왔구나, 순찰은 내가 했어!" });
        Check(taken != null && taken.Line == "여기 왔어? 별일 없었지?" && cache.Count(template) == 2 && cache.Count(template, new[] { "왔구나, 순찰은 내가 했어!" }) == 1,
                "최근 대사와 90% 이상 겹치는 것은 건너뛰고 남김 — 최근 대사가 다른 요청은 쓴다 (Copilot 리뷰) ← " + (taken != null ? taken.Line : "null"));
        clock = clock.AddMinutes(31);
        Check(cache.Count(template) == 0 && cache.TotalCount == 0, "30분이 지난 대사는 버림 (시간대가 바뀔 수 있다)");

        // 5) 요청 관리자: 미리 만들어 두고 바로 꺼내 쓴다
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        Func<ReactionRequest> tapRequest = () =>
        {
            ReactionRequest r = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
            r.Situation = "주인이 낮에 찾아와 너를 탭했다.";
            return r;
        };
        backend.Replies.Enqueue(Out("greet", "player", "왔구나, 순찰은 내가 했어."));
        backend.Replies.Enqueue(Out("greet", "player", "왔구나, 순찰은 내가 했어!"));   // 겹침 → 다시 만든다
        backend.Replies.Enqueue(Out("greet", "player", "여기 왔어? 별일 없었지?"));
        backend.Replies.Enqueue(Out("greet", "player", "어서 와, 약속은 지켰어."));
        manager.Prefetch(tapRequest(), 3);
        Check(manager.PrefetchCompletion.Wait(5000), "미리 만들기가 끝남");
        Check(manager.Cache.Count(tapRequest()) == 3, "대사 3개를 미리 만들어 둠 ← " + manager.Cache.Count(tapRequest()));
        List<string> stocked = manager.Cache.LinesFor(tapRequest());
        bool stockedDistinct = true;
        for (int i = 0; i < stocked.Count; i++)
        {
            for (int j = i + 1; j < stocked.Count; j++)
            {
                stockedDistinct &= NpcLineChecks.Similar(stocked[i], stocked[j]) == null;
            }
        }
        Check(stockedDistinct, "미리 만든 대사끼리 90% 아래로 겹침 (겹치는 대사는 다시 만듦) ← " + string.Join(" / ", stocked.ToArray()));
        int callsAfterPrefetch = backend.Calls;
        NpcResponse hit = Ask(manager, tapRequest());
        Check(hit.ShouldShow && hit.Note == NpcRequestManager.PrefetchedNote && !hit.UsedFallback && hit.Reaction.Source == ReactionSource.Slm && backend.Calls == callsAfterPrefetch
                && hit.Reaction.Line == stocked[0] && hit.Reaction.ActionId == "greet" && hit.Reaction.TargetId == NpcTargets.Player,
                "요청이 오면 모델을 부르지 않고 바로 꺼내 씀 ← " + hit.Note);
        Check(manager.RecentLinesOf(8, NpcInputs.Tap).Contains(stocked[0]) && manager.Cache.Count(tapRequest()) == 2, "꺼내 쓴 대사는 최근 대사로 남고 보관함에서 빠짐");
        Ask(manager, tapRequest());
        Ask(manager, tapRequest());
        Check(manager.Cache.Count(tapRequest()) == 0 && backend.Calls == callsAfterPrefetch, "보관한 대사를 다 쓸 때까지 모델을 부르지 않음");
        backend.Reply = Out("greet", "player", "오늘도 순찰 잘했지?");
        NpcResponse miss = Ask(manager, tapRequest());
        Check(miss.ShouldShow && miss.Note != NpcRequestManager.PrefetchedNote && backend.Calls == callsAfterPrefetch + 1, "보관함이 비면 지금처럼 그 자리에서 만듦 ← " + miss.Note);
        manager.UsePrefetched = false;
        manager.Cache.Add(tapRequest(), made("안녕, 오늘도 반가워!"));
        backend.Reply = Out("greet", "player", "어서 와, 오늘은 조용했어.");
        Check(Ask(manager, tapRequest()).Note != NpcRequestManager.PrefetchedNote, "UsePrefetched=false 면 보관함을 쓰지 않음");
        manager.UsePrefetched = true;

        // 6) 요청이 오면 미리 만들기를 멈추고, 요청이 끝난 뒤 이어 만든다
        var slowBackend = new FakeBackend();
        var slowSlm = new SlmReactionGenerator(slowBackend, assembler, validator);
        slowSlm.LoadAsync(CancellationToken.None).Wait();
        var slowManager = new NpcRequestManager(slowSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        int started = 0;
        slowBackend.Delayed = async c =>
        {
            if (Interlocked.Increment(ref started) == 1)
            {
                await Task.Delay(8000, c);   // 미리 만들던 첫 생성: 요청이 오면 취소된다
            }
            return Out("greet", "player", started <= 2 ? "왔구나, 순찰은 내가 했어." : "어서 와, 약속은 지켰어.");
        };
        slowManager.Prefetch(tapRequest(), 1);
        for (int i = 0; i < 100 && Volatile.Read(ref started) < 1; i++)
        {
            Thread.Sleep(10);
        }
        Check(Volatile.Read(ref started) == 1, "미리 만들기가 시작됨");
        var watch = Stopwatch.StartNew();
        ReactionRequest real = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        real.Situation = "주인이 안부를 물었다.";
        // 요청 처리(첫 호출)와 이어 만드는 미리 만들기(그 뒤 호출)가 같은 백엔드를 쓰므로, 답을 호출 순서로 정한다 (일꾼이 답을 바꾸기 전에 재개해도 흔들리지 않게)
        int afterCancel = 0;
        slowBackend.Delayed = c => Task.FromResult(Interlocked.Increment(ref afterCancel) == 1
                ? Out("answer_status", "player", "나는 잘 지내.")
                : Out("greet", "player", "어서 와, 약속은 지켰어."));
        NpcResponse during = Ask(slowManager, real);
        Check(during.ShouldShow && watch.ElapsedMilliseconds < 3000, "미리 만들던 중에 요청이 오면 그 생성을 취소하고 요청을 먼저 처리 (" + watch.ElapsedMilliseconds + "ms) ← " + during.Note);
        Check(slowManager.PrefetchCompletion.Wait(5000) && slowManager.Cache.Count(tapRequest()) == 1, "요청이 끝나면 멈췄던 미리 만들기를 이어서 끝냄");

        // 6b) CancelPrefetch 로 줄에서 빠진 작업은 취소된 뒤 더 만들지 않는다 (화면을 나가도 백그라운드 모델 일이 이어지지 않게)
        var cancelBackend = new FakeBackend();
        var cancelSlm = new SlmReactionGenerator(cancelBackend, assembler, validator);
        cancelSlm.LoadAsync(CancellationToken.None).Wait();
        var cancelManager = new NpcRequestManager(cancelSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        int cancelStarted = 0;
        cancelBackend.Delayed = async c =>
        {
            Interlocked.Increment(ref cancelStarted);
            await Task.Delay(8000, c);
            return Out("greet", "player", "어서 와, 약속은 지켰어.");
        };
        cancelManager.Prefetch(tapRequest(), 2);
        for (int i = 0; i < 100 && Volatile.Read(ref cancelStarted) < 1; i++)
        {
            Thread.Sleep(10);
        }
        cancelManager.CancelPrefetch();
        Check(cancelManager.PrefetchCompletion.Wait(3000), "CancelPrefetch 뒤 미리 만들기 일꾼이 끝남");
        Thread.Sleep(300);
        Check(Volatile.Read(ref cancelStarted) == 1, "CancelPrefetch 로 줄에서 빠진 작업은 더 만들지 않음 (생성 " + Volatile.Read(ref cancelStarted) + "번)");

        // 7) 미리 만들지 않는 경우
        int before = backend.Calls;
        manager.Prefetch(Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory), 2);
        manager.Prefetch(Request(8, InteractionMode.Owner, NpcInputs.Drag, NpcActions.StruggleProtest, NpcActions.StrugglePlay), 2);
        manager.Prefetch(null, 2);
        manager.Prefetch(tapRequest(), 0);
        manager.PrefetchCompletion.Wait(1000);
        Check(backend.Calls == before, "이야기·끌려갈 때·빈 요청·0개는 미리 만들지 않음");
        manager.SlmEnabled = false;
        manager.Prefetch(tapRequest(), 2);
        manager.PrefetchCompletion.Wait(1000);
        Check(backend.Calls == before, "SLM 을 끈 기기는 미리 만들지 않음");
        manager.SlmEnabled = true;

        // 8) 컨텍스트 구성기가 미리 만들 요청을 만든다
        var builder = new NpcContextBuilder(personas);
        NpcContextInput state = Owner(8, NpcInputs.Tap, "FADED", 9);
        state.Now = Today.AddHours(14);
        state.Nickname = "도윤";
        List<ReactionRequest> plan = builder.PrefetchRequests(state);
        Check(plan.Select(r => r.Input).SequenceEqual(new[] { NpcInputs.Tap, NpcInputs.AskStatus, NpcInputs.Care }) && plan.All(r => !NpcActions.SkipsModel(r.Candidates)),
                "주인 장면: 탭 인사·안부·관리 감사를 미리 만들 요청으로 ← " + string.Join(",", plan.Select(r => r.Input).ToArray()));
        Check(plan[0].Situation == "주인이 낮에 찾아왔다." && plan[1].FindFact(NpcFactKeys.Clarity) == "흐려짐" && plan[2].FindFact(NpcFactKeys.CareResult) == "흐려짐→선명",
                "지금 상태(시간대·선명도)가 요청에 들어 있음");
        Check(builder.PrefetchRequests(Guest(8, NpcInputs.Visit, 4)).Count == 1 && builder.PrefetchRequests(Guest(8, NpcInputs.Visit, 4))[0].Input == NpcInputs.Visit, "손님 장면: 손님 관람 하나");
        // 미리 만든 요청과 나중에 만든 요청의 열쇠가 같아야 꺼내 쓴다
        NpcContextInput tapNow = Owner(8, NpcInputs.Tap, "FADED", 9);
        tapNow.Now = Today.AddHours(14);
        tapNow.Nickname = "도윤";
        Check(NpcLineCache.KeyOf(plan[0]) == NpcLineCache.KeyOf(builder.Build(tapNow).Request), "빌더가 같은 상태로 만든 요청은 미리 만든 요청과 같은 열쇠");
        backend.Reply = Out("greet", "player", "반가워! 내 갓은 오늘도 반듯해.");   // 앞 시험에서 이미 띄운 대사와 겹치지 않는 말
        manager.Cache.Clear();
        manager.Prefetch(plan[0], 1);
        Check(manager.PrefetchCompletion.Wait(5000), "빌더가 만든 요청으로 미리 만듦");
        NpcResponse viaBuilder = Ask(manager, builder.Build(tapNow).Request);
        Check(viaBuilder.Note == NpcRequestManager.PrefetchedNote, "게임이 요청을 새로 만들어도 미리 만든 대사를 꺼내 씀 ← " + viaBuilder.Note);

        CheckSlots(personas, validator, assembler, rule, builder);
        CheckLineStore(validator, assembler, rule, builder);
    }

    // ---------- 2026-12-08 기기 시험 반영: 느린 기기·넓게 채우기·빗나간 상황 먼저·잇단 실패·로딩 화면 진행률 ----------

    private static void CheckPrefetchPacing(DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 느린 기기는 그 자리에서 만들지 않음·상황마다 하나씩 먼저·로딩 화면 진행률 ===");
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));

        // 1) 느린 기기 (2026-12-08 기기: '안부 묻기'가 "음..." 3초 뒤 기본 대사만 — 3초 안에 끝난 적이 없는 그 자리 시도가 뒤에서 만들던 대사를 멈췄다)
        SlowRun fixedRun = RunSlowDevice(rule, true);
        Check(fixedRun.FirstNote != null && fixedRun.FirstNote.StartsWith("SLM 시간 초과", StringComparison.Ordinal) && fixedRun.SlowAfterFirst,
                "처음에는 그 자리에서 만들어 보고, 시간을 넘기면 느린 기기로 봄 ← " + fixedRun.FirstNote);
        Check(fixedRun.SecondNote != null && fixedRun.SecondNote.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal) && fixedRun.SecondNote.Contains("최근 생성")
                && fixedRun.SecondMs < 200 && fixedRun.SecondThinking == 0,
                "느린 기기: 보관함이 비면 \"음...\" 없이 바로 기본 대사 (" + fixedRun.SecondMs + "ms, 알림 " + fixedRun.SecondThinking + "번) ← " + fixedRun.SecondNote);
        Check(fixedRun.BackgroundCancelledBySecond == 0, "느린 기기: 그 요청이 뒤에서 만들던 대사를 멈추지 않음 ← 취소 " + fixedRun.BackgroundCancelledBySecond + "번");
        Check(fixedRun.PrepareOutcome == NpcPrepareOutcome.Skipped && fixedRun.BackgroundCancelledByPrepare == 0 && fixedRun.PrepareCalls == 0,
                "느린 기기: 다른 도깨비를 확대해도 미리 읽지 않고 뒤의 생성을 멈추지 않음 ← " + fixedRun.PrepareOutcome + ", 취소 " + fixedRun.BackgroundCancelledByPrepare + "번");
        Check(fixedRun.CareFilledMs >= 0 && fixedRun.CareFilledMs < 2500,
                "느린 기기: 쉬는 시간(3초) 없이 이어 만들어, 빗나간 상황이 곧 참 (" + fixedRun.CareFilledMs + "ms)");
        Check(fixedRun.RecoveredFast, "뒤에서 빨리 만들게 되면 다시 그 자리에서 만듦 (LiveTooSlow 가 false 로)");
        // 고침을 끄면(SkipLiveWhenSlow=false) 예전처럼 된다 — 위 시험이 고침을 가려낸다는 증거
        SlowRun oldRun = RunSlowDevice(rule, false);
        Check(!oldRun.SlowAfterFirst && oldRun.SecondThinking == 1 && oldRun.BackgroundCancelledBySecond == 1 && oldRun.SecondMs >= 250
                && oldRun.SecondNote != null && oldRun.SecondNote.StartsWith("SLM 시간 초과", StringComparison.Ordinal),
                "고침을 끄면 예전처럼 \"음...\"을 띄우고 뒤의 생성을 멈춘 채 시간 초과 ← " + oldRun.SecondNote + ", 알림 " + oldRun.SecondThinking + "번, 취소 " + oldRun.BackgroundCancelledBySecond + "번, " + oldRun.SecondMs + "ms");
        Check(new NpcRequestManager(new PacedGenerator(), rule).SkipLiveWhenSlow, "느린 기기에서 그 자리 생성 빼기는 기본으로 켬");

        // 2) 상황마다 하나씩 먼저 (모든 상황에 1개 → 2개 → …). 예전에는 한 상황을 목표 수까지 다 채운 뒤에야 다음 상황으로 넘어갔다
        // 안부 먼저(AskStatusPriorityCount)를 끄면 고르게 채운다 — 아래 안부 먼저 시험이 그 고침을 가려낸다는 증거
        string got = PacingOrder(rule, 0, 3);
        Check(got == "8:tap,8:ask_status,8:care,8:tap,8:ask_status,8:care,8:tap,8:ask_status,8:care",
                "안부 먼저를 끄면: 모든 상황에 1개씩 먼저, 같은 수면 탭 인사·안부 → 정화 (예전: 탭 3번 → 정화 3번 → 안부 3번) ← " + got);
        // 2026-12-10: 상호작용 버튼이 안부 묻기뿐이라 그것만 잇달아 누른다 — 모든 상황에 1개씩 채운 뒤 안부를 먼저(5개까지), 다 채우면 탭 인사·관리 감사
        Check(new NpcRequestManager(new PacedGenerator(), rule).AskStatusPriorityCount == 5, "안부 묻기는 기본 5개까지 먼저 채움");
        // 1개씩 채울 때도 안부 묻기 → 탭 인사 → 관리 감사 (탭 인사를 먼저 넣어도)
        got = PacingOrder(rule, 5, 3);
        Check(got == "8:ask_status,8:tap,8:care,8:ask_status,8:ask_status,8:tap,8:care,8:tap,8:care",
                "모든 상황에 1개씩 먼저(안부 → 탭 인사 → 정화), 그다음 안부를 목표 수(3)까지, 그 뒤 탭 인사·정화 ← " + got);
        got = PacingOrder(rule, 5, 8);
        Check(got.StartsWith("8:ask_status,8:tap,8:care,8:ask_status,8:ask_status,8:ask_status,8:ask_status,8:tap,8:care,", StringComparison.Ordinal)
                && got.Split(',').Count(x => x == "8:ask_status") == 8 && got.Split(',').Length == 24,
                "보관함 한도(8)까지 채울 때: 1개씩 → 안부를 5개까지 먼저 → 탭 인사·정화 → 그 뒤로는 적은 것부터 (모두 8개) ← " + got);
        // 도깨비 둘: 모두 1개가 될 때까지 넓게, 같은 수면 모델이 읽어 둔 도깨비 먼저
        var spiritGate = new TaskCompletionSource<bool>();   // 생성기는 첫 생성을 시작하며 Gate 를 비운다 — 풀 때는 이것으로
        var spiritGen = new PacedGenerator { Gate = spiritGate };
        var spirits = new NpcRequestManager(spiritGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        spirits.PrefetchTemplate(Tap(8), 2);
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref spiritGen.Started) == 1, 5000), "도깨비 둘 시험: 첫 생성이 시작됨");
        spirits.PrefetchTemplate(Tap(5), 2);
        spiritGate.TrySetResult(true);
        Check(spirits.PrefetchCompletion.Wait(5000), "도깨비 둘 시험: 다 만듦");
        got = string.Join(",", spiritGen.OrderSnapshot());
        Check(got == "8:tap,5:tap,5:tap,8:tap", "도깨비가 여럿이어도 모두 1개씩 먼저, 같은 수면 읽어 둔 도깨비(5)를 이어서 ← " + got);

        // 3) 보관함이 비어 빗나간 상황은 다시 만들 순서의 맨 앞
        var urgentGen = new PacedGenerator { Ready = false };
        var urgent = new NpcRequestManager(urgentGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = true };
        urgent.PrefetchTemplate(Care(8), 2);
        urgent.PrefetchTemplate(PacingAsk(8), 2);
        NpcResponse missed = Ask(urgent, Tap(8));   // 모델이 아직 안 올라옴 → 기본 대사, 빗나간 탭 인사를 다시 만들 줄에 넣는다
        Check(missed.ShouldShow && missed.UsedFallback, "빗나감 시험: 모델이 안 올라와 기본 대사 ← " + missed.Note);
        urgentGen.Ready = true;
        // 둘째 생성의 차례가 적힐 때까지 기다린다 (Started 만 보면 차례를 적기 전의 틈에 하나만 든 차례를 읽을 수 있다 — CodeRabbit 리뷰). 둘째가 없으면 시간이 넘어 실패한다
        Check(SpinWait.SpinUntil(() => urgentGen.OrderSnapshot().Count >= 2, 5000), "빗나감 시험: 만들기 시작 (둘째 생성의 차례까지 적힘)");
        urgent.CancelPrefetch();
        got = string.Join(",", urgentGen.OrderSnapshot());
        Check(got.StartsWith("8:tap,", StringComparison.Ordinal), "빗나간 탭 인사를 먼저 만들고(먼저 넣은 안부·정화보다) 하나 채운 뒤 차례대로 ← " + got);
        Check(got.StartsWith("8:tap,8:ask_status", StringComparison.Ordinal), "하나 채우면 빗나감 표시를 거두고 비어 있는 다른 상황으로 ← " + got);

        // 4) 실패는 잇달아 난 것만 센다 — 예전에는 모두 더해 상황마다 많이 만들수록 몇 개 못 만들고 그만뒀다
        string[] failSeq = { "가가가가가가!", "가가가가가가!", "나나나나나나!", "나나나나나나!", "나나나나나나!", "다다다다다다!" };
        var failGen = new PacedGenerator { LineFor = n => failSeq[Math.Min(n - 1, failSeq.Length - 1)] };
        var failing = new NpcRequestManager(failGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        failing.PrefetchTemplate(Tap(8), 3);
        Check(failing.PrefetchCompletion.Wait(5000) && failing.Cache.TemplateCount(Tap(8)) == 3 && failGen.Started == 6,
                "겹침 실패가 사이사이 4번이어도 잇달아 3번이 아니면 끝까지 3개를 만듦 ← 보관 " + failing.Cache.TemplateCount(Tap(8)) + "개, 생성 " + failGen.Started + "번");
        var stuckGen = new PacedGenerator { LineFor = n => "가가가가가가!" };
        var stuck = new NpcRequestManager(stuckGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        stuck.PrefetchTemplate(Tap(8), 3);
        Check(stuck.PrefetchCompletion.Wait(5000) && stuck.Cache.TemplateCount(Tap(8)) == 1 && stuckGen.Started == 4,
                "잇달아 3번 실패하면 그 상황을 그만 만듦 ← 보관 " + stuck.Cache.TemplateCount(Tap(8)) + "개, 생성 " + stuckGen.Started + "번");

        // 5) 로딩 화면 진행률과 기다리기 (기본 30초)
        Check(new NpcRequestManager(new PacedGenerator(), rule).PrefetchWaitLimit == TimeSpan.FromSeconds(30), "로딩 화면은 기본 30초까지 기다림");
        var waitGen = new PacedGenerator { DelayMs = 150 };
        var waiting = new NpcRequestManager(waitGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        var plan = new List<ReactionRequest> { Tap(8), PacingAsk(8), Tap(8), Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory) };
        NpcPrefetchProgress before = waiting.PrefetchProgressOf(plan);
        Check(before.Total == 2 && before.Ready == 0 && !before.AllReady && before.Fraction == 0f && before.Stop == NpcPrefetchStop.None,
                "진행률: 모델로 만드는 상황만, 같은 상황은 하나로 센다 (이야기·겹친 탭 빼고 2) ← " + before);
        foreach (ReactionRequest t in plan)
        {
            waiting.PrefetchTemplate(t);   // 보관함 한도까지
        }
        var bar = new ProgressRecorder();
        NpcPrefetchProgress done = waiting.WaitForPrefetchAsync(plan, TimeSpan.FromSeconds(5), CancellationToken.None, bar).Result;
        List<int> readies = bar.Readies();
        Check(done.Stop == NpcPrefetchStop.AllReady && done.Ready == 2 && done.Total == 2 && done.AllReady && done.Waited < TimeSpan.FromSeconds(2)
                && readies.Count >= 1 && readies[0] == 0,
                "모든 상황에 1개씩 차면 기다리기를 끝냄 (" + (int)done.Waited.TotalMilliseconds + "ms, 알림 " + string.Join(",", readies.Select(r => r.ToString()).ToArray()) + ") ← " + done);
        Check(waiting.Cache.TemplateCount(Tap(8)) < waiting.Cache.MaxPerKey, "로딩이 끝나도 남은 대사는 뒤에서 계속 만듦 (끝낼 때 탭 " + waiting.Cache.TemplateCount(Tap(8)) + "개)");
        waiting.CancelPrefetch();

        var blockedGate = new TaskCompletionSource<bool>();   // 생성기는 첫 생성을 시작하며 Gate 를 비운다 — 풀 때는 이것으로
        var blockedGen = new PacedGenerator { Gate = blockedGate };
        var blocked = new NpcRequestManager(blockedGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        blocked.PrefetchTemplate(Tap(8));
        NpcPrefetchProgress timedOut = blocked.WaitForPrefetchAsync(new[] { Tap(8) }, TimeSpan.FromMilliseconds(600), CancellationToken.None, null).Result;
        Check(timedOut.Stop == NpcPrefetchStop.TimedOut && timedOut.Ready == 0 && timedOut.Waited >= TimeSpan.FromMilliseconds(600) && timedOut.Waited < TimeSpan.FromSeconds(2),
                "다 차지 않으면 정한 시간까지만 기다림 ← " + timedOut);
        using (var cts = new CancellationTokenSource(300))
        {
            NpcPrefetchProgress cancelled = blocked.WaitForPrefetchAsync(new[] { Tap(8) }, TimeSpan.FromSeconds(5), cts.Token, null).Result;
            Check(cancelled.Stop == NpcPrefetchStop.Cancelled && cancelled.Waited < TimeSpan.FromSeconds(2), "ct 를 취소하면 예외 없이 Cancelled 로 끝냄 ← " + cancelled);
        }
        blockedGate.TrySetResult(true);
        blocked.CancelPrefetch();

        var idleGen = new PacedGenerator();
        var notQueued = new NpcRequestManager(idleGen, rule);
        NpcPrefetchProgress nothing = notQueued.WaitForPrefetchAsync(new[] { Tap(8) }, TimeSpan.FromSeconds(5), CancellationToken.None, null).Result;
        Check(nothing.Stop == NpcPrefetchStop.NothingQueued && nothing.Waited < TimeSpan.FromSeconds(1), "미리 만들기를 넣지 않았으면 기다리지 않음 ← " + nothing);
        var off = new NpcRequestManager(idleGen, rule) { SlmEnabled = false };
        off.PrefetchTemplate(Tap(8));
        Check(off.WaitForPrefetchAsync(new[] { Tap(8) }).Result.Stop == NpcPrefetchStop.SlmOff, "SLM 을 끈 기기는 기다리지 않음");
        Check(notQueued.WaitForPrefetchAsync(new ReactionRequest[0]).Result.Stop == NpcPrefetchStop.AllReady, "만들 상황이 없으면 바로 끝냄");

        var giveUpGen = new PacedGenerator { LineFor = n => null };   // 늘 검사에 걸림
        var giveUp = new NpcRequestManager(giveUpGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        giveUp.PrefetchTemplate(Tap(8));
        NpcPrefetchProgress gaveUp = giveUp.WaitForPrefetchAsync(new[] { Tap(8) }, TimeSpan.FromSeconds(5), CancellationToken.None, null).Result;
        Check(gaveUp.Stop == NpcPrefetchStop.NothingQueued && gaveUp.Waited < TimeSpan.FromSeconds(2) && giveUpGen.Started == 3,
                "잇달아 실패해 그만둔 상황은 더 기다리지 않음 ← " + gaveUp + ", 생성 " + giveUpGen.Started + "번");

        var loadingGen = new PacedGenerator { Ready = false };
        var loading = new NpcRequestManager(loadingGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        loading.PrefetchTemplate(Tap(8));
        Task.Delay(700).ContinueWith(t => loadingGen.Ready = true);
        NpcPrefetchProgress loaded = loading.WaitForPrefetchAsync(new[] { Tap(8) }, TimeSpan.FromSeconds(5), CancellationToken.None, null).Result;
        Check(loaded.Stop == NpcPrefetchStop.AllReady && loaded.Waited >= TimeSpan.FromMilliseconds(650), "모델을 올리는 시간도 기다리는 시간에 들어감 ← " + loaded);
        loading.CancelPrefetch();
    }

    // ---------- 2026-12-10 기기 로그 반영 (S25 FE, 대사 하나에 수십 초): 놀 때만 다시 재기·느린 기기 남기기·이름 짓기 로딩 때부터·처음 이름 짓기는 한 번·
    // 이름 칸 기본 대사·상황마다 채울 수 ----------
    // 모두 예전 코드로는 실패한다: 다시 재기가 뒤의 생성을 멈췄고(①), 판정을 남기지 않았고(②), 이름 짓기를 맨 먼저 만들었고(③), 처음 이름 짓기를 한도까지 다시 채웠고(④),
    // 기본 대사에 이름이 없었고 실패하면 까먹은 말이었다(⑤)
    private static void CheckPrefetchSpeed1210(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-10: 놀 때만 다시 재기·느린 기기 남기기·이름 짓기 로딩 때부터·처음 이름 짓기 한 번·이름 칸 기본 대사·채울 수 ===");
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };

        // ① 느린 기기의 다시 재 보기(SlowProbeInterval)는 모델이 놀 때만 — 뒤에서 만드는 생성을 멈추지 않는다
        var gen = new PacedGenerator { DelayMs = 1500 };
        var store = new MemoryLineStore();
        var slow = new NpcRequestManager(gen, rule)
        {
            SlmTimeout = TimeSpan.FromMilliseconds(300), PrefetchTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true,
            SlowProbeInterval = TimeSpan.FromMilliseconds(200), AdaptiveIdleDelay = false
        };
        slow.LoadStore(store, "v1");
        ReactionRequest firstTap = Tap(8);
        firstTap.Situation = "처음 재기";
        string firstNote = Ask(slow, firstTap).Note;
        Check(slow.LiveTooSlow && firstNote != null && firstNote.StartsWith("SLM 시간 초과", StringComparison.Ordinal), "전제: 처음 그 자리 생성이 시간을 넘겨 느린 기기 ← " + firstNote);
        slow.PrefetchTemplate(PacingAsk(8), 1);
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref gen.Running) > 0, 6000), "전제: 뒤에서 만드는 중");
        Thread.Sleep(300); // 다시 잴 때(200ms)가 지남
        int cancelledBefore = Volatile.Read(ref gen.BackgroundCancelled);
        ReactionRequest busyCare = Care(8);
        busyCare.Situation = "바쁠 때";
        NpcResponse busy = Ask(slow, busyCare);
        NpcResponse slowNaming = Ask(slow, builder.Build(Naming(8, "보리", "말발굽")).Request);
        // 뒤의 생성이 끝날 때까지 본다 — 취소되면 그 생성이 Running 을 내리기 전에 BackgroundCancelled 를 올린다. 잠깐(50ms) 자고 보면 취소가 늦게 닿을 때 놓쳤다
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref gen.Running) == 0, 6000), "전제: 뒤의 생성이 끝남");
        Check(busy.Note != null && busy.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal) && Volatile.Read(ref gen.BackgroundCancelled) == cancelledBefore,
                "다시 잴 때가 지나도 뒤에서 만드는 중이면 재지 않고 바로 기본 대사 — 뒤의 생성을 멈추지 않음 ← " + busy.Note + ", 취소 " + (Volatile.Read(ref gen.BackgroundCancelled) - cancelledBefore) + "번");
        Check(slowNaming.ShouldShow && slowNaming.Note != null && slowNaming.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal)
                && slowNaming.Reaction.Line.Contains("보리") && Volatile.Read(ref gen.BackgroundCancelled) == cancelledBefore,
                "느린 기기의 처음 이름 짓기(다시 채우지 않는 상황)도 그 자리에서 만들지 않고, 받은 이름을 넣은 기본 대사 ← " + (slowNaming.Reaction != null ? slowNaming.Reaction.Line : "") + " / " + slowNaming.Note);
        slow.CancelPrefetch();
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref gen.Running) == 0, 5000), "전제: 모델이 놂");
        Thread.Sleep(300);
        ReactionRequest idleTap = Tap(8);
        idleTap.Situation = "놀 때";
        string idleNote = Ask(slow, idleTap).Note;
        Check(idleNote != null && idleNote.StartsWith("SLM 시간 초과", StringComparison.Ordinal), "모델이 놀 때는 다시 재 봄 (그 자리에서 만들어 봄) ← " + idleNote);
        slow.CancelPrefetch();

        // ② 느린 기기 판정(그 자리 생성 시간)을 파일에 모델·앱 판(버전)과 함께 남긴다 — 다시 켜도 첫 요청이 재 보느라 뒤의 생성을 멈추지 않는다
        Check(slow.SaveStore() && store.Text.Contains("\nS\t"), "느린 기기 판정을 파일에 남김 (S 줄)");
        var reopenedGen = new PacedGenerator { DelayMs = 1500 };
        var reopened = new NpcRequestManager(reopenedGen, rule) { SlmTimeout = TimeSpan.FromMilliseconds(300), RefillAfterUse = true };
        reopened.LoadStore(new MemoryLineStore(store.Text), "v1");
        ReactionRequest restartTap = Tap(8);
        restartTap.Situation = "다시 켠 뒤";
        Stopwatch restartWatch = Stopwatch.StartNew();
        NpcResponse restarted = Ask(reopened, restartTap);
        Check(reopened.LiveTooSlow && restarted.Note != null && restarted.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal) && restartWatch.ElapsedMilliseconds < 250,
                "다시 켜도 느린 기기인 줄 알아 첫 요청부터 바로 기본 대사 (" + restartWatch.ElapsedMilliseconds + "ms) ← " + restarted.Note);
        reopened.CancelPrefetch();
        var otherVersion = new NpcRequestManager(new PacedGenerator(), rule) { SlmTimeout = TimeSpan.FromMilliseconds(300), RefillAfterUse = true };
        otherVersion.LoadStore(new MemoryLineStore(store.Text), "v2");
        Check(!otherVersion.LiveTooSlow, "모델·앱 판이 바뀌면 남긴 판정을 쓰지 않고 다시 잼");
        List<NpcLineCache.StoredTemplate> oldTemplates;
        Dictionary<string, List<string>> oldRecent;
        bool oldMatched;
        Check(NpcLineStoreFormat.TryRead(store.Text, "v1", out oldTemplates, out oldRecent, out oldMatched) && oldMatched, "S 줄이 든 파일도 예전 읽기로 읽힘");

        // ③ 이름 짓기도 로딩 때부터 — 차례는 안부 묻기 뒤, 로딩 화면은 이름 짓기를 기다리지 않는다
        NpcContextInput loadingState = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        loadingState.PreviousSpiritName = "구름결";
        List<ReactionRequest> plan = builder.PrefetchTemplates(loadingState);
        List<ReactionRequest> naming = plan.Where(r => r.Input == NpcInputs.Name).ToList();
        List<ReactionRequest> others = plan.Where(r => r.Input != NpcInputs.Name).ToList();
        Check(naming.Count > 0 && naming.All(NpcNaming.IsFirstNaming), "로딩의 미리 만들기에 처음 이름 짓기 견본이 듦 ← " + naming.Count + "개");
        // 이름 짓기는 받은 이름(닮음이면 닮은 것도)을 말한 대사로 답한다 — 실제 모델 출력은 SLM 검사가 이름에 반응하지 않는 대사를 거른다
        var namingReplies = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        var orderGen = new PacedGenerator
        {
            Ready = false,
            ResultFor = r =>
            {
                if (r.Input != NpcInputs.Name)
                {
                    return null;
                }
                // 같은 상황의 두 번째는 다른 말로 (이름 짓기 채울 수 2 — 같은 말이면 보관함이 겹침으로 받지 않는다)
                string echo = r.FindFact(NpcFactKeys.NameEcho);
                bool second = namingReplies.AddOrUpdate(NpcLineCache.TemplateKeyOf(r), 1, (k, n) => n + 1) % 2 == 0;
                string pattern = echo != null
                        ? (second ? "{이름}{조사:이라는} 이름, 내 {닮은것}{것조사:이랑} 잘 어울려." : "{이름}, 내 {닮은것}{것조사:이랑} 꼭 닮아서 좋아.")
                        : (second ? "{이름}{조사:이라는} 이름, 참 마음에 들어." : "{이름}, 정말 예쁜 이름이야.");
                string line = NpcLineSlots.Fill(pattern, new SlotValues { Address = NpcAddress.Stranger, SpiritName = r.FindFact(NpcFactKeys.SpiritName) ?? "다온", EchoThing = echo });
                return ReactionResult.Success(r.RequestId, r.Candidates[0].ActionId, NpcTargets.Player, line, ReactionSource.Slm, null);
            }
        };
        var ordering = new NpcRequestManager(orderGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        Check(ordering.PrefetchProgressOf(plan).Total == ordering.PrefetchProgressOf(others).Total && ordering.PrefetchProgressOf(naming).Total > 0,
                "로딩 화면 진행률은 이름 짓기를 세지 않음 (이름 짓기만 넘기면 셈) ← " + ordering.PrefetchProgressOf(plan) + " / " + ordering.PrefetchProgressOf(others));
        // 세는 상황은 모델로 만드는 것만 — 이야기 요청(모델을 쓰지 않음)과 함께 넘긴 이름 짓기는 빼지 않는다 (빼면 셀 것이 없어 바로 '다 참')
        ReactionRequest story = Request(5, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory);
        Check(ordering.PrefetchProgressOf(naming.Concat(new[] { story })).Total == ordering.PrefetchProgressOf(naming).Total,
                "이야기 요청과 함께 넘긴 이름 짓기는 셈 ← " + ordering.PrefetchProgressOf(naming.Concat(new[] { story })));
        foreach (ReactionRequest t in plan)
        {
            ordering.PrefetchTemplate(t);
        }
        orderGen.Ready = true;
        Check(ordering.PrefetchCompletion.Wait(30000), "차례 시험: 다 만듦 ← 생성 " + orderGen.Started + "번");
        List<string> order = orderGen.OrderSnapshot();
        string nameTag = "5:" + NpcInputs.Name;
        int firstName = order.IndexOf(nameTag);
        List<string> beforeName = firstName >= 0 ? order.Take(firstName).ToList() : order;
        Check(firstName > 0 && beforeName.Count(x => x == "5:" + NpcInputs.AskStatus) >= ordering.AskStatusPriorityCount
                && others.All(r => beforeName.Contains("5:" + r.Input)),
                "이름 짓기는 모든 상황 1개 → 안부 " + ordering.AskStatusPriorityCount + "개 뒤에 (예전: 맨 먼저) ← " + string.Join(",", order.ToArray()));

        // ⑥ 상황마다 채울 수 — 자주 누르는 것부터 많이 (안부 8 · 탭 인사 5 · 관리 감사 2 · 이름 짓기 2)
        ReactionRequest askTemplate = others.First(r => r.Input == NpcInputs.AskStatus);
        ReactionRequest tapTemplate = others.First(r => r.Input == NpcInputs.Tap);
        ReactionRequest careTemplate = others.First(r => r.Input == NpcInputs.Care);
        Check(ordering.Cache.TemplateCount(askTemplate) == 8 && ordering.Cache.TemplateCount(tapTemplate) == NpcRequestManager.TapTarget
                && ordering.Cache.TemplateCount(careTemplate) == NpcRequestManager.CareTarget && naming.All(r => ordering.Cache.TemplateCount(r) == NpcRequestManager.NameTarget) && NpcRequestManager.NameTarget == 2,
                "로딩 때 채우는 수: 안부 " + ordering.Cache.TemplateCount(askTemplate) + " · 탭 인사 " + ordering.Cache.TemplateCount(tapTemplate) + " · 관리 감사 " + ordering.Cache.TemplateCount(careTemplate)
                + " · 이름 짓기 " + string.Join("/", naming.Select(r => ordering.Cache.TemplateCount(r).ToString()).ToArray()));
        var custom = new NpcRequestManager(new PacedGenerator(), rule) { PrefetchTarget = r => r.Input == NpcInputs.Tap ? 3 : 1 };
        // 게임이 넘긴 셈이 던지면 어느 쪽에서 불렀든 만들지 않는다 (RefillTarget 이 던질 때와 같은 규칙 — 예전 초안은 이쪽만 기본으로 되돌아갔다)
        var throwingGen = new PacedGenerator();
        var throwing = new NpcRequestManager(throwingGen, rule) { PrefetchIdleDelay = TimeSpan.Zero, PrefetchTarget = r => { throw new InvalidOperationException("셈 실패"); } };
        throwing.PrefetchTemplate(Tap(8));
        WaitPrefetch(throwing);   // 줄에 들어갔다면 끝까지 만든 뒤에 본다 (잠깐 자고 보면 아직 시작하지 않은 생성을 놓친다)
        Check(throwing.RefillTarget(Tap(8)) == 0 && throwingGen.Started == 0 && throwing.Cache.TemplateCount(Tap(8)) == 0, "채울 수 셈이 던지면 그 상황은 만들지 않음 (다시 채우기·로딩 둘 다) ← 생성 " + throwingGen.Started + "번");
        var nullTarget = new NpcRequestManager(new PacedGenerator(), rule) { PrefetchTarget = null };
        Check(nullTarget.RefillTarget(Tap(8)) == NpcRequestManager.TapTarget, "채울 수 셈을 비우면 기본");
        Check(custom.RefillTarget(Tap(8)) == 3 && custom.RefillTarget(Care(8)) == 1, "PrefetchTarget 을 바꾸면 다시 채우기도 따라감");

        // ④ 처음 이름 짓기는 한 번 — 쓰면 그 도깨비의 처음 이름 짓기 작업·남은 대사를 지우고 다시 채우지 않는다 (다른 도깨비·이름 바꾸기는 그대로)
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var once = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = true };
        Func<ReactionRequest, string, string> said = (t, pattern) => "{\"line\":\"" + NpcLineSlots.Fill(pattern, new SlotValues { Address = NpcAddress.Stranger, SpiritName = t.FindFact(NpcFactKeys.SpiritName) }) + "\"}";
        ReactionRequest plainFirst = naming.First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest realFirst = builder.Build(Naming(5, "보리", "구름결")).Request;
        Check(NpcLineCache.TemplateKeyOf(realFirst) == NpcLineCache.TemplateKeyOf(plainFirst), "전제: 실제 처음 이름 '보리'는 보통 견본의 열쇠");
        backend.Replies.Enqueue(said(plainFirst, "{이름}, 정말 예쁜 이름이야."));
        backend.Replies.Enqueue(said(plainFirst, "{이름}{조사:이라는} 이름, 참 마음에 들어."));
        once.PrefetchTemplate(plainFirst, 2);
        NpcContextInput nightState = Owner(6, NpcInputs.Tap, "CLEAR", 2);
        nightState.PreviousSpiritName = "밤바다";
        ReactionRequest otherSpiritFirst = builder.PrefetchNamingTemplates(nightState).First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        backend.Replies.Enqueue(said(otherSpiritFirst, "…{이름}, 꽤 근사한 이름이네."));
        once.PrefetchTemplate(otherSpiritFirst, 1);
        NpcContextInput renameState = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        renameState.PreviousSpiritName = "도담이";
        ReactionRequest renameTemplate = builder.PrefetchNamingTemplates(renameState).First(t => t.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename && t.FindFact(NpcFactKeys.NameHook) == null);
        backend.Replies.Enqueue(said(renameTemplate, "{이름}{조사:이라는} 새 이름도 마음에 들어."));
        once.PrefetchTemplate(renameTemplate, 1);
        WaitPrefetch(once);
        Check(once.Cache.TemplateCount(plainFirst) == 2 && once.Cache.TemplateCount(otherSpiritFirst) == 1 && once.Cache.TemplateCount(renameTemplate) == 1,
                "전제: 처음 이름 짓기 2개·다른 도깨비 1개·이름 바꾸기 1개를 만들어 둠 ← " + once.Cache.TemplateCount(plainFirst) + "/" + once.Cache.TemplateCount(otherSpiritFirst) + "/" + once.Cache.TemplateCount(renameTemplate));
        // 그 도깨비의 다른 처음 이름 짓기(닮음 등)를 만드는 중에 처음 이름을 받는다
        ReactionRequest pendingFirst = naming.First(t => NpcLineCache.TemplateKeyOf(t) != NpcLineCache.TemplateKeyOf(plainFirst));
        backend.Delayed = async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return "";
        };
        int callsBefore = backend.Calls;
        once.PrefetchTemplate(pendingFirst, 1);
        Check(SpinWait.SpinUntil(() => backend.Calls > callsBefore, 3000), "전제: 다른 처음 이름 짓기를 만드는 중");
        NpcResponse named = Ask(once, realFirst);
        Check(NpcRequestManager.IsPrefetched(named) && named.Reaction.Line.Contains("보리"), "처음 이름은 미리 만든 대사로 바로 ← " + (named.Reaction != null ? named.Reaction.Line : "") + " / " + named.Note);
        Task finished = once.PrefetchCompletion;
        Check(finished == null || finished.Wait(3000), "쓰면 만들던 처음 이름 짓기를 멈추고 줄에서 뺌 (기다리지 않고 끝남)");
        backend.Delayed = null;
        int callsAfter = backend.Calls;
        WaitPrefetch(once);   // 다시 채우기를 넣었다면 끝까지 만든 뒤에 본다
        Check(once.Cache.TemplateCount(plainFirst) == 0 && once.Cache.TemplateCount(pendingFirst) == 0 && backend.Calls == callsAfter,
                "처음 이름 짓기를 쓰면 남은 대사를 지우고 다시 채우지 않음 ← 남은 " + once.Cache.TemplateCount(plainFirst) + "개, 모델 " + (backend.Calls - callsAfter) + "번");
        Check(once.Cache.TemplateCount(otherSpiritFirst) == 1 && once.Cache.TemplateCount(renameTemplate) == 1, "다른 도깨비의 처음 이름 짓기·이름 바꾸기 대사는 그대로");

        // ⑤ 이름 칸 기본 대사: 부를 수 있는 이름이면 받은 이름을 넣고, 모델이 한 번 실패해도 까먹은 말이 아니라 그 대사
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string change in new[] { NpcNaming.First, NpcNaming.Rename })
            {
                List<string> pool = spirit.FindLines(NpcActions.LikeName, change) ?? new List<string>();
                Check(pool.Count(NpcLineSlots.HasNameSlot) >= 1 && pool.Count(l => !NpcLineSlots.HasNameSlot(l)) >= (spirit == lines.fallback ? 1 : 3),
                        spirit.name + " like_name '" + change + "' 풀에 이름 칸 대사와 (부를 수 없는 이름에 쓸) 이름 없는 대사가 함께 있음");
            }
            // 닮음 풀도: 이름 칸과 닮은 것 칸이 함께 든 대사(받은 이름과 닮은 것을 함께 말함)와 이름 없는 대사 — NameLine 은 닮음 풀을 바뀐 꼴 풀보다 먼저 고른다 (CodeRabbit 리뷰)
            List<string> echo = spirit.FindLines(NpcActions.LikeName, NpcNaming.HookEcho) ?? new List<string>();
            bool fallbackSpirit = spirit == lines.fallback;
            Check(echo.Any(l => NpcLineSlots.HasNameSlot(l) && (fallbackSpirit || l.Contains("{닮은것}"))) && echo.Any(l => !NpcLineSlots.HasNameSlot(l)),
                    spirit.name + " like_name 'echo' 풀에 이름 칸" + (fallbackSpirit ? "" : "·닮은 것 칸") + " 대사와 이름 없는 대사가 함께 있음");
        }
        string ruleNamed = rule.Generate(realFirst, CancellationToken.None).Line;
        Check(ruleNamed != null && ruleNamed.Contains("보리") && !ruleNamed.Contains("{"), "기본 대사가 받은 이름을 넣음 ← " + ruleNamed);
        ReactionRequest insultName = builder.Build(Naming(5, "바보", "구름결")).Request;
        ReactionResult insultLine = rule.Generate(insultName, CancellationToken.None);
        Check(insultName.FindFact(NpcFactKeys.SpiritName) == null && insultLine.IsSuccess && !insultLine.Line.Contains("바보") && !insultLine.Line.Contains("{"),
                "부를 수 없는 이름은 이름 없는 기본 대사 ← " + insultLine.Line);
        var failing = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = true };
        backend.Reply = "{\"line\":\"고마워, 정말 기뻐!\"}";   // 이름에 반응하지 않아 검사에 걸림
        NpcResponse failed = Ask(failing, builder.Build(Naming(6, "콩이", "밤바다")).Request);
        Check(failed.ShouldShow && failed.UsedFallback && failed.Reaction.Line.Contains("콩이") && !failed.Reaction.Line.Contains("까먹"),
                "처음 이름 짓기에서 모델이 실패하면 받은 이름을 넣은 기본 대사 (까먹은 말 아님) ← " + (failed.Reaction != null ? failed.Reaction.Line : "") + " / " + failed.Note);
        failing.CancelPrefetch();
        once.CancelPrefetch();
    }

    // ---------- 2026-12-10 기억이 바뀐 뒤의 안부 · 손님 관람 로딩 때부터 · 배치된 도깨비 먼저 ----------
    // 기기 로그(1159·1180·1226초): 손님 관람은 로딩에 넣지 않아 처음엔 늘 시간 초과 → 까먹은 말, 이야기를 들은 지 7분 뒤의 안부는 아무도 줄에 넣지 않아
    // 모델이 놀아도 만들지 않았다. 이제 구성기가 기억이 바뀔 때 다음 안부를 넣고(PrefetchTo), 로딩 견본에 손님 관람이 들며, 요청 관리자는 배치(SetDisplayedRelics)로 차례를 정한다
    private static void CheckDisplayAndMemory1210(PersonaCatalog personas, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-10 기억이 바뀐 뒤의 안부 · 손님 관람 로딩 · 배치된 도깨비 먼저 ===");
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));

        // ① 이야기를 들려준 뒤의 안부(지난 대화 꺼내기)와 그다음 안부(한 번 쉼)를 게임이 다시 부르지 않아도 미리 만든다
        var memGen = new PacedGenerator();
        var mem = new NpcRequestManager(memGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false
        };
        var memBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = mem };
        memBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5)); // 로딩: 선명도·마지막 관리를 이때 안다 (이 시험은 이 견본을 줄에 넣지 않는다)
        var memory = new List<MemoryEntry>();
        // 이야기를 둘 들려준다 — 하나를 꺼내고 한 번 쉰 뒤 남은 이야기를 꺼내는 차례까지 본다. 이야기 요청에 선명도·기억을 넘기지 않는 게임 — 구성기가 로딩 때 받은 값으로 채운다
        for (int s = 0; s < 2; s++)
        {
            NpcContext storyContext = memBuilder.Build(Owner(6, NpcInputs.ListenStory, null, null));
            NpcResponse storyShown = Ask(mem, storyContext.Request);
            MemoryEntry told = storyContext.Finish(storyShown);
            Check(storyShown.ShouldShow && told != null, "전제: 들려준 이야기가 기억으로 남음 (" + (s + 1) + ")");
            if (told != null)
            {
                memory.Add(told);
            }
        }
        Check(mem.PrefetchCompletion.Wait(10000), "기억이 바뀐 뒤 넣은 안부를 다 만듦 ← 생성 " + memGen.Started + "번");
        NpcContext recallContext = memBuilder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray()));
        NpcResponse recalled = Ask(mem, recallContext.Request);
        Check(recallContext.KeyFact == "recall" && NpcRequestManager.IsPrefetched(recalled),
                "이야기를 들은 뒤의 안부(지난 대화 꺼내기)가 미리 만든 대사로 (예전: 그 자리 생성 → 느린 기기는 까먹은 말) ← " + recallContext.KeyFact + " / " + recalled.Note);
        // 이야기를 들을 때 넣은 다음 안부(한 번 쉼)를 비운다 — 아래가 지난 대화를 꺼낸 마무리(Finish)가 다시 넣은 것만 보게 (CodeRabbit 리뷰)
        mem.Cache.Clear();
        MemoryEntry talked = recallContext.Finish(recalled);
        if (talked != null)
        {
            memory.Add(talked);
        }
        Check(mem.PrefetchCompletion.Wait(10000), "지난 대화를 꺼낸 뒤 넣은 안부를 다 만듦");
        NpcContext restContext = memBuilder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray()));
        NpcResponse rested = Ask(mem, restContext.Request);
        Check(restContext.KeyFact != "recall" && NpcRequestManager.IsPrefetched(rested),
                "지난 대화를 꺼낸 마무리가 다음 안부(한 번 쉼)를 넣음 — 이야기 때 만든 것을 비워도 미리 만든 대사로 ← " + restContext.KeyFact + " / " + rested.Note);
        // 쉰 안부를 마무리하면(꺼낸 뒤 한 번 쉼 표시) 남은 이야기를 꺼내는 안부를 넣는다
        Check(mem.PrefetchCompletion == null || mem.PrefetchCompletion.Wait(10000), "전제: 쉰 안부의 다시 만들기를 마침");
        mem.Cache.Clear();
        restContext.Finish(rested);
        Check((mem.PrefetchCompletion == null || mem.PrefetchCompletion.Wait(10000)), "쉰 안부를 마친 뒤 넣은 안부를 다 만듦");
        NpcContext secondRecallContext = memBuilder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, memory.ToArray()));
        NpcResponse secondRecalled = Ask(mem, secondRecallContext.Request);
        Check(secondRecallContext.KeyFact == "recall" && NpcRequestManager.IsPrefetched(secondRecalled),
                "쉰 안부를 마무리하면 남은 이야기를 꺼내는 안부를 넣음 — 비운 뒤에도 미리 만든 대사로 ← " + secondRecallContext.KeyFact + " / " + secondRecalled.Note);

        // 다음 날의 이야기: 구성기가 아는 기억(로딩 때 7일 전)을 그날 기준으로 다시 센다 — 그대로 쓰면 견본은 7일 전 이야기(꺼낼 수 있음)를 꺼내고,
        // 실제 다음 안부는 그 이야기를 8일 전(꺼낼 수 없음)으로 보아 새 이야기를 꺼내 열쇠가 달랐다 (CodeRabbit 리뷰)
        var dayGen = new PacedGenerator();
        var dayMem = new NpcRequestManager(dayGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false
        };
        var dayBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = dayMem };
        var oldStory = new MemoryEntry(NpcContextBuilder.RecallWindowDays, NpcActions.TellStory, "주인에게 옛 우물 이야기를 들려줬다");
        dayBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5, oldStory)); // 로딩: 7일 전 이야기를 안다 (꺼내지 않음)
        NpcContextInput nextDayStory = Owner(6, NpcInputs.ListenStory, null, null);
        nextDayStory.Today = Today.AddDays(1);
        NpcContext nextDayContext = dayBuilder.Build(nextDayStory);
        MemoryEntry toldNextDay = nextDayContext.Finish(Ask(dayMem, nextDayContext.Request));
        Check(toldNextDay != null && oldStory.DaysAgo == NpcContextBuilder.RecallWindowDays, "전제: 다음 날 이야기가 기억으로 남음 · 게임의 기억 항목은 바꾸지 않음 ← " + oldStory.DaysAgo);
        Check((dayMem.PrefetchCompletion == null || dayMem.PrefetchCompletion.Wait(10000)), "다음 날 기억이 바뀐 뒤 넣은 안부를 다 만듦");
        NpcContextInput nextDayAsk = Owner(6, NpcInputs.AskStatus, "CLEAR", 6,
                new MemoryEntry(oldStory.DaysAgo + 1, oldStory.ActionId, oldStory.Summary), toldNextDay);
        nextDayAsk.Today = Today.AddDays(1);
        NpcContext nextDayAskContext = dayBuilder.Build(nextDayAsk);
        NpcResponse nextDayRecalled = Ask(dayMem, nextDayAskContext.Request);
        Check(nextDayAskContext.KeyFact == "recall" && NpcRequestManager.IsPrefetched(nextDayRecalled),
                "다음 날의 안부(새 이야기 꺼내기)가 미리 만든 대사로 — 아는 기억의 나이를 그날 기준으로 ← " + nextDayAskContext.KeyFact + " / " + nextDayRecalled.Note);
        // 요청 관리자를 잇지 않으면(예전 게임) 아무것도 넣지 않는다 — Finish 는 그대로
        var unlinked = new NpcContextBuilder(personas);
        NpcContext plainStory = unlinked.Build(Owner(6, NpcInputs.ListenStory, "CLEAR", 5));
        Check(plainStory.Finish(Ask(mem, plainStory.Request)) != null, "PrefetchTo 가 없어도 Finish 는 기억을 돌려줌");

        // ② 배치된 도깨비 먼저 · 배치 안 된 도깨비의 손님 관람은 모델이 놀 때만 · 손님 관람은 도깨비마다 한 상황
        var guestBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false };
        List<ReactionRequest> hidden = guestBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 2));
        List<ReactionRequest> placed = guestBuilder.PrefetchTemplates(Owner(5, NpcInputs.Tap, "CLEAR", 2));
        var shownGen = new PacedGenerator { Ready = false };
        var shown = new NpcRequestManager(shownGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false
        };
        shown.SetDisplayedRelics(new[] { 5 });
        int ownerSituations = hidden.Concat(placed).Count(r => r.Input != NpcInputs.Visit);
        NpcPrefetchProgress loadingProgress = shown.PrefetchProgressOf(hidden.Concat(placed));
        Check(loadingProgress.Total == ownerSituations + 1,
                "로딩 화면은 배치된 도깨비의 손님 관람을 한 상황으로 세고, 배치 안 된 도깨비의 것은 세지 않음 ← " + loadingProgress.Total + " (주인 " + ownerSituations + ")");
        foreach (ReactionRequest t in hidden.Concat(placed)) // 배치 안 된 도깨비를 먼저 넣는다 — 차례가 넣은 차례 덕이 아니게
        {
            shown.PrefetchTemplate(t);
        }
        shownGen.Ready = true;
        Check(shown.PrefetchCompletion.Wait(60000), "배치 차례 시험: 다 만듦 ← 생성 " + shownGen.Started + "번");
        List<string> order = shownGen.OrderSnapshot();
        string hiddenVisit = "6:" + NpcInputs.Visit;
        int firstHiddenVisit = order.IndexOf(hiddenVisit);
        Check(firstHiddenVisit > 0 && order.Skip(firstHiddenVisit).All(x => x == hiddenVisit),
                "배치 안 된 도깨비의 손님 관람은 다른 작업이 다 끝난 뒤(모델이 놀 때)만 ← " + string.Join(",", order.ToArray()));
        int lastPlaced = order.FindLastIndex(x => x.StartsWith("5:", StringComparison.Ordinal));
        List<string> beforeLastPlaced = order.Take(lastPlaced).ToList();
        int hiddenCare = hidden.Count(r => r.Input == NpcInputs.Care);
        Check(beforeLastPlaced.Count(x => x == "6:" + NpcInputs.AskStatus) <= 1 && beforeLastPlaced.Count(x => x == "6:" + NpcInputs.Tap) <= 1
                && beforeLastPlaced.Count(x => x == "6:" + NpcInputs.Care) <= hiddenCare && beforeLastPlaced.Contains("6:" + NpcInputs.AskStatus),
                "모든 상황에 1개씩 채운 뒤에는 배치된 도깨비를 다 채운 다음에 배치 안 된 도깨비 ← " + string.Join(",", order.ToArray()));
        string placedVisit = "5:" + NpcInputs.Visit;
        int firstVisit = order.IndexOf(placedVisit);
        int secondVisit = firstVisit >= 0 ? order.IndexOf(placedVisit, firstVisit + 1) : -1;
        Check(firstVisit >= 0 && secondVisit > firstVisit
                && order.Skip(firstVisit).Take(secondVisit - firstVisit).Count(x => x == "5:" + NpcInputs.AskStatus) >= shown.AskStatusPriorityCount - 1,
                "손님 관람은 도깨비마다 한 상황: 하나 만든 뒤 나머지 견본은 안부 묻기를 채운 다음 ← " + string.Join(",", order.ToArray()));
        Check(placed.Where(r => r.Input == NpcInputs.Visit).All(r => shown.Cache.TemplateCount(r) == NpcRequestManager.VisitTarget)
                && hidden.Where(r => r.Input == NpcInputs.Visit).All(r => shown.Cache.TemplateCount(r) == NpcRequestManager.VisitTarget),
                "손님 견본마다 " + NpcRequestManager.VisitTarget + "개까지 (배치 안 된 것도 놀 때 끝까지)");

        // ③ 배치 안 되던 도깨비가 배치되면 그 도깨비의 손님 관람을 하나 맨 먼저(만들던 것은 멈추지 않음), 그다음 하던 차례로
        // 잡아 둘 생성을 일꾼을 시작하기 전에 정한다: 모든 상황에 1개씩 채운 뒤(16번째부터)의 손님 관람이 아닌 생성 하나. 예전에는 Started 가 16 이 된 것을 본 뒤에
        // 문(Gate)을 걸어, 그 사이 일꾼이 줄을 다 비우면 문을 쓰는 생성이 없어 배치를 보지도 못하고 실패했다 (CodeRabbit 리뷰)
        var placeGen = new PacedGenerator { Ready = false, DelayMs = 30, HoldWhen = (r, n) => n >= 16 && r.Input != NpcInputs.Visit };
        var place = new NpcRequestManager(placeGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false
        };
        place.SetDisplayedRelics(new[] { 5 });
        foreach (ReactionRequest t in hidden.Concat(placed))
        {
            place.PrefetchTemplate(t);
        }
        placeGen.Ready = true;
        // 일꾼은 하나라 잡힌 동안 다른 생성은 시작하지 않는다 — 잡힌 생성이 order[at - 1], 놓은 뒤의 첫 생성이 order[at]
        Check(placeGen.Held.Wait(20000), "전제: 모든 상황에 1개씩 채운 뒤의 생성 하나를 잡아 둠 ← 생성 " + Volatile.Read(ref placeGen.Started) + "번");
        int at = Volatile.Read(ref placeGen.Started);
        // 배치하는 순간 배치된 도깨비에 빈 상황(이야기를 들은 뒤의 안부 — 층 0, 안부라 차례도 앞)이 생겨도 새로 배치된 도깨비의 손님 관람이 먼저
        ReactionRequest freshAsk = guestBuilder.PrefetchTemplates(Owner(5, NpcInputs.Tap, "CLEAR", 5, new MemoryEntry(1, NpcActions.TellStory, "주인에게 옛이야기를 들려줬다")))
                .First(r => r.Input == NpcInputs.AskStatus);
        place.PrefetchTemplate(freshAsk);
        int cancelledBefore = Volatile.Read(ref placeGen.BackgroundCancelled);
        place.SetDisplayedRelics(new[] { 5, 6 });
        placeGen.Release.SetResult(true);
        Check(SpinWait.SpinUntil(() => Volatile.Read(ref placeGen.Started) >= at + 3, 20000), "전제: 배치 뒤에도 만듦");
        List<string> placeOrder = placeGen.OrderSnapshot();
        bool enough = placeOrder.Count >= at + 3;
        Check(enough && placeOrder[at] == hiddenVisit && Volatile.Read(ref placeGen.BackgroundCancelled) == cancelledBefore,
                "새로 배치된 도깨비의 손님 관람 하나를 만들던 것 다음에 바로 (만들던 것은 멈추지 않음) ← " + string.Join(",", placeOrder.Skip(at - 1).ToArray()));
        Check(enough && placeOrder[at + 1] != hiddenVisit && placeOrder[at + 2] != hiddenVisit,
                "하나 만든 뒤에는 하던 차례로 (나머지 손님 견본을 잇달아 만들지 않음) ← " + string.Join(",", placeOrder.Skip(at - 1).ToArray()));
        place.CancelPrefetch();
    }

    // ---------- 2026-12-10 CodeRabbit 리뷰 반영: 처음 이름 짓기 지우기·로딩 진행률·줄에서 빠진 작업·관리 뒤 안부·전환 대기 ----------
    private static void CheckCodeRabbit1210(ForbiddenCatalog forbidden, PersonaCatalog personas, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-10 CodeRabbit 리뷰: 처음 이름 짓기 지우기·로딩 진행률·줄에서 빠진 작업·관리 뒤 안부·전환 대기 ===");
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        var builder = new NpcContextBuilder(personas) { NameFilter = new NpcLineFilter(forbidden) };
        Func<ReactionRequest, string, ReactionResult> nameLine = (t, pattern) => ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player,
                NpcLineSlots.Fill(pattern, new SlotValues { Address = NpcAddress.Stranger, SpiritName = t.FindFact(NpcFactKeys.SpiritName) }), ReactionSource.Slm);
        NpcContextInput firstState = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        firstState.PreviousSpiritName = "구름결";
        List<ReactionRequest> firstTemplates = builder.PrefetchNamingTemplates(firstState).Where(t => NpcNaming.IsFirstNaming(t)).ToList();
        ReactionRequest plainFirst = firstTemplates.First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest realFirst = builder.Build(Naming(5, "보리", "구름결")).Request;

        // ① 처음 이름 짓기 대사 지우기: 서버 값까지 같은 대사(K|)도 지우고, 상황 문장에 같은 글자가 든 이름 바꾸기 대사는 남긴다
        var cache = new NpcLineCache();
        NpcContextInput renameState = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        renameState.PreviousSpiritName = "도담이";
        ReactionRequest renameTemplate = builder.PrefetchNamingTemplates(renameState)
                .First(t => t.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename && t.FindFact(NpcFactKeys.NameHook) == null);
        renameTemplate.Situation += " 11:name_change;5:first;";   // 예전 글 찾기가 처음 이름 짓기로 읽던 글자
        ReactionRequest renameExact = builder.Build(Naming(5, "콩이", "보리")).Request;
        renameExact.Situation += " 11:name_change;5:first;";
        ReactionRequest otherExact = builder.Build(Naming(6, "보리", "밤바다")).Request;
        Check(NpcNaming.IsFirstNaming(realFirst) && NpcNaming.IsFirstNaming(otherExact) && renameExact.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename,
                "전제: 처음 이름 짓기 둘(5번·6번)과 이름 바꾸기");
        cache.Add(realFirst, nameLine(realFirst, "{이름}, 정말 예쁜 이름이야."));
        cache.AddTemplate(plainFirst, nameLine(plainFirst, "{이름}{조사:이라는} 이름, 참 마음에 들어."));
        cache.AddTemplate(renameTemplate, nameLine(renameTemplate, "{이름}{조사:이라는} 새 이름도 마음에 들어."));
        cache.Add(renameExact, nameLine(renameExact, "{이름}, 새 이름도 좋아."));
        cache.Add(otherExact, nameLine(otherExact, "…{이름}, 꽤 근사한 이름이네."));
        Check(cache.Count(realFirst) == 1 && cache.TemplateCount(plainFirst) == 1 && cache.TemplateCount(renameTemplate) == 1 && cache.Count(renameExact) == 1 && cache.Count(otherExact) == 1,
                "전제: 대사 다섯을 넣음 ← " + cache.Count(realFirst) + "/" + cache.TemplateCount(plainFirst) + "/" + cache.TemplateCount(renameTemplate) + "/" + cache.Count(renameExact) + "/" + cache.Count(otherExact));
        int removed = cache.RemoveFirstNaming(5);
        Check(removed == 2 && cache.Count(realFirst) == 0 && cache.TemplateCount(plainFirst) == 0,
                "처음 이름 짓기는 칸 있는 대사와 서버 값까지 같은 대사를 함께 지움 (예전: 서버 값까지 같은 대사가 남아 다시 꺼냄) ← 지운 " + removed + "개, 남은 " + cache.Count(realFirst) + "/" + cache.TemplateCount(plainFirst));
        Check(cache.TemplateCount(renameTemplate) == 1 && cache.Count(renameExact) == 1 && cache.Count(otherExact) == 1,
                "상황 문장에 '11:name_change;5:first;'가 든 이름 바꾸기·다른 도깨비의 대사는 남김 (예전: 글 찾기로 이름 바꾸기까지 지움)");

        // ② 로딩 진행률: 이름 짓기와 배치 안 된 도깨비의 손님 관람만 넘기면 서로를 빼지 않고 이름 짓기를 센다 (예전: 0/0 이라 바로 '다 참')
        var progress = new NpcRequestManager(new PacedGenerator { Ready = false }, rule) { PrefetchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false };
        progress.SetDisplayedRelics(new[] { 5 });
        NpcContextInput nightState = Owner(6, NpcInputs.Tap, "CLEAR", 2);
        nightState.PreviousSpiritName = "밤바다";
        ReactionRequest hiddenNaming = builder.PrefetchNamingTemplates(nightState).First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest hiddenVisit = builder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 2)).First(r => r.Input == NpcInputs.Visit);
        // 이름 짓기만 채우고 손님 관람은 비워 둔다 — 둘 다 비면 어느 쪽을 셌든 1개 중 0개라 가르지 못했다 (CodeRabbit 리뷰)
        Check(progress.Cache.AddTemplate(hiddenNaming, nameLine(hiddenNaming, "…{이름}, 꽤 근사한 이름이네.")), "전제: 이름 짓기 대사 하나를 보관함에 둠");
        NpcPrefetchProgress namingOnly = progress.PrefetchProgressOf(new[] { hiddenNaming });
        NpcPrefetchProgress visitOnly = progress.PrefetchProgressOf(new[] { hiddenVisit });
        Check(namingOnly.Total == 1 && namingOnly.Ready == 1 && visitOnly.Total == 1 && visitOnly.Ready == 0,
                "하나만 넘기면 그것을 셈 (이름 짓기 화면·손님 관람만) ← " + namingOnly + " / " + visitOnly);
        NpcPrefetchProgress namingAndIdle = progress.PrefetchProgressOf(new[] { hiddenNaming, hiddenVisit });
        Check(namingAndIdle.Total == 1 && namingAndIdle.Ready == 1 && namingAndIdle.AllReady,
                "이름 짓기 + 배치 안 된 손님 관람: 손님 관람이 아니라 이름 짓기(찬 것)를 셈 ← " + namingAndIdle);
        Check(progress.PrefetchProgressOf(new[] { hiddenNaming, hiddenVisit, Tap(5) }).Total == 1,
                "다른 상황(배치된 도깨비의 탭 인사)이 있으면 이름 짓기·배치 안 된 손님 관람은 그대로 세지 않음");

        // ③ 확인(IsQueued)을 지난 뒤 줄에서 빠진 작업(처음 이름 짓기를 마침)은 모델에 넣지 않는다 — 빼는 쪽은 아직 적지 않은 열쇠를 몰라 멈추지 못했다
        // 모델이 준비되지 않은 채 줄에 넣고, 넣기가 끝난 뒤에 준비시킨다 — 일꾼은 스레드 풀에서 돌아 넣은 쪽의 잠금을 쥐지 않는다.
        // 예전에는 이야기 요청의 쉬는 시간(300ms)에 기대어 일꾼이 기다렸다 이어지게 했다 — 시험 스레드가 그보다 오래 멈추면 넣기가 일꾼을 잠금 안에서 바로 돌려,
        // 끼움 지점이 같은 잠금이 필요한 요청을 기다리다 시간을 넘겼다 (CodeRabbit 리뷰)
        var retireGen = new PacedGenerator { Ready = false };
        var retire = new NpcRequestManager(retireGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5),
            PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false
        };
        ReactionRequest pendingFirst = firstTemplates.First(t => NpcLineCache.TemplateKeyOf(t) != NpcLineCache.TemplateKeyOf(plainFirst));
        Check(retire.Cache.AddTemplate(plainFirst, nameLine(plainFirst, "{이름}, 정말 예쁜 이름이야.")), "전제: 처음 이름 짓기 대사 하나를 보관함에 둠");
        int retireHooked = 0;
        NpcResponse retiredBy = null;
        var retirePublished = new ManualResetEventSlim(false);
        retire.BeforePrefetchMarkForTest = () =>
        {
            if (Interlocked.Exchange(ref retireHooked, 1) == 1)
            {
                return;
            }
            try
            {
                Task<NpcResponse> serving = Task.Run(() => Ask(retire, realFirst));   // 처음 이름을 미리 만든 대사로 씀 → 그 도깨비의 처음 이름 짓기 작업을 줄에서 뺌
                if (serving.Wait(5000))
                {
                    retiredBy = serving.Result;
                }
            }
            finally
            {
                retirePublished.Set();
            }
        };
        retire.PrefetchTemplate(pendingFirst, 1);
        retireGen.Ready = true;
        bool retireReported = retirePublished.Wait(8000);
        Task retireWork = retire.PrefetchCompletion;
        bool retireFinished = retireWork == null || retireWork.Wait(5000);
        Check(retireReported && retiredBy != null && NpcRequestManager.IsPrefetched(retiredBy) && retiredBy.Reaction.Line.Contains("보리"),
                "전제: 미리 만들기가 확인을 지난 뒤 처음 이름을 미리 만든 대사로 씀 ← " + (retiredBy != null ? retiredBy.Note : "없음/시간 초과"));
        Check(retireFinished && Volatile.Read(ref retireGen.Started) == 0 && retire.Cache.TemplateCount(pendingFirst) == 0 && retire.Cache.TemplateCount(plainFirst) == 0,
                "줄에서 빠진 처음 이름 짓기는 모델에 넣지 않고 끝냄 (예전: 쓸 일 없는 생성을 한 번 더 — 폰은 수십 초) ← 생성 " + Volatile.Read(ref retireGen.Started) + "번");
        retire.CancelPrefetch();

        // ④ 관리 감사를 마친 뒤의 안부 견본은 관리 뒤 상태로 · 선명도만 넘긴 입력이 아는 마지막 관리를 지우지 않음 · 페이즈가 남은 중간 판은 날짜를 그대로.
        //    열쇠(TemplateKeyOf)는 마지막 관리 날 수를 칸으로 빼 같은 상황이면 날짜가 달라도 맞으므로, 뒤에서 만든 안부 요청의 날 수(last_care_days_ago)까지 본다 (CodeRabbit 리뷰)
        NpcContextInput careInput = Owner(6, NpcInputs.Care, "FADED", 10);
        careInput.ClarityAfterCare = "CLEAR";
        NpcContext afterCare;
        List<ReactionRequest> caredMade;
        NpcResponse caredAsk = AskAfterStory(personas, rule, Owner(6, NpcInputs.Tap, "FADED", 10), careInput, Owner(6, NpcInputs.ListenStory, null, null),
                m => Owner(6, NpcInputs.AskStatus, "CLEAR", 0, m), out afterCare, out caredMade);
        Check(afterCare.KeyFact == "recent_care" && NpcRequestManager.IsPrefetched(caredAsk) && CareDaysOf(caredMade) == "0",
                "관리 감사를 마친 뒤 이야기를 들려주면 다음 안부를 관리 뒤 상태(선명·오늘 관리)로 미리 만듦 (예전: 관리 전 흐려짐으로 만들어 쓰지 못함) ← "
                + afterCare.KeyFact + " / " + caredAsk.Note + " / 만든 날 수 " + CareDaysOf(caredMade));
        NpcContextInput midInput = Owner(6, NpcInputs.Care, "FADED", 10);
        midInput.ClarityAfterCare = "FADED";
        NpcContext afterMid;
        List<ReactionRequest> midMade;
        NpcResponse midAsk = AskAfterStory(personas, rule, Owner(6, NpcInputs.Tap, "FADED", 10), midInput, Owner(6, NpcInputs.ListenStory, null, null),
                m => Owner(6, NpcInputs.AskStatus, "FADED", 10, m), out afterMid, out midMade);
        Check(afterMid.KeyFact == "faded" && NpcRequestManager.IsPrefetched(midAsk) && CareDaysOf(midMade) == "10",
                "페이즈가 남은 중간 판(흐려짐 그대로)은 마지막 관리를 바꾸지 않음 — 다음 안부도 10일 전 관리로 ← " + afterMid.KeyFact + " / " + midAsk.Note + " / 만든 날 수 " + CareDaysOf(midMade));
        // 새 구성기(로딩 없이)에서도 중간 판은 관리 요청이 넘긴 마지막 관리(어제)를 그대로 배운다 — 예전: 날짜를 적지 않아 '관리한 적 모름'으로 만들어 실제 안부(어제 관리)와 달랐다
        NpcContextInput freshMid = Owner(6, NpcInputs.Care, "FADED", 1);
        freshMid.ClarityAfterCare = "FADED";
        NpcContext afterFreshMid;
        List<ReactionRequest> freshMidMade;
        NpcResponse freshMidAsk = AskAfterStory(personas, rule, null, freshMid, Owner(6, NpcInputs.ListenStory, null, null),
                m => Owner(6, NpcInputs.AskStatus, "FADED", 1, m), out afterFreshMid, out freshMidMade);
        Check(NpcRequestManager.IsPrefetched(freshMidAsk) && CareDaysOf(freshMidMade) == "1",
                "새 구성기의 중간 판 관리도 넘긴 마지막 관리(어제)를 배워 다음 안부를 미리 만든 대사로 ← " + afterFreshMid.KeyFact + " / " + freshMidAsk.Note + " / 만든 날 수 " + CareDaysOf(freshMidMade));
        NpcContext afterClarityOnly;
        List<ReactionRequest> clarityOnlyMade;
        NpcResponse clarityOnlyAsk = AskAfterStory(personas, rule, Owner(6, NpcInputs.Tap, "CLEAR", 1), null, Owner(6, NpcInputs.ListenStory, "CLEAR", null),
                m => Owner(6, NpcInputs.AskStatus, "CLEAR", 1, m), out afterClarityOnly, out clarityOnlyMade);
        Check(afterClarityOnly.KeyFact == "recent_care" && NpcRequestManager.IsPrefetched(clarityOnlyAsk) && CareDaysOf(clarityOnlyMade) == "1",
                "선명도만 넘긴 이야기 요청은 아는 마지막 관리를 지우지 않음 — 다음 안부가 '어제 관리'로 미리 만든 대사 (예전: 날짜를 잃어 지난 대화 꺼내기로 만듦) ← "
                + afterClarityOnly.KeyFact + " / " + clarityOnlyAsk.Note + " / 만든 날 수 " + CareDaysOf(clarityOnlyMade));
        // 늦게 끝난 앞선 관리는 그 뒤에 받은 입력이 알려 준 상태를 덮지 않는다: 재봉인→흐려짐 관리를 받은 뒤 선명·오늘 관리를 알리는 입력이 오고, 그 관리를 띄우지 못한 채 마무리한다
        NpcContextInput staleCare = Owner(6, NpcInputs.Care, "RESEALED", 10);
        staleCare.ClarityAfterCare = "FADED";
        NpcContext afterStale;
        List<ReactionRequest> staleMade;
        NpcResponse staleAsk = AskAfterStory(personas, rule, null, staleCare, Owner(6, NpcInputs.ListenStory, null, null),
                m => Owner(6, NpcInputs.AskStatus, "CLEAR", 0, m), out afterStale, out staleMade, false, Owner(6, NpcInputs.Tap, "CLEAR", 0));
        Check(afterStale.KeyFact == "recent_care" && NpcRequestManager.IsPrefetched(staleAsk) && CareDaysOf(staleMade) == "0",
                "늦게 끝난 앞선 관리는 그 뒤에 본 선명·오늘 관리를 덮지 않음 (예전: 흐려짐으로 되돌려 다음 안부를 쓰지 못함) ← " + afterStale.KeyFact + " / " + staleAsk.Note);
        //    더 새 입력이 없으면 띄우지 못한 관리도 관리 뒤 상태를 적는다 (서버의 관리는 끝났다)
        NpcContextInput unshownCare = Owner(6, NpcInputs.Care, "FADED", 10);
        unshownCare.ClarityAfterCare = "CLEAR";
        NpcContext afterUnshown;
        List<ReactionRequest> unshownMade;
        NpcResponse unshownAsk = AskAfterStory(personas, rule, Owner(6, NpcInputs.Tap, "FADED", 10), unshownCare, Owner(6, NpcInputs.ListenStory, null, null),
                m => Owner(6, NpcInputs.AskStatus, "CLEAR", 0, m), out afterUnshown, out unshownMade, false);
        Check(afterUnshown.KeyFact == "recent_care" && NpcRequestManager.IsPrefetched(unshownAsk) && CareDaysOf(unshownMade) == "0",
                "더 새 입력이 없으면 띄우지 못한 관리도 관리 뒤 상태(선명·오늘 관리)로 다음 안부를 만듦 ← " + afterUnshown.KeyFact + " / " + unshownAsk.Note);

        // ⑤ 전환 대기(PrefetchSwitchIdleDelay) 중에도 지금 도깨비의 '놀 때만' 작업(배치 안 된 도깨비의 손님 관람)이 다른 도깨비의 작업을 앞지르지 않는다.
        //    두 작업이 다 줄에 보이는 때의 스케줄러 결정(AfterNextJobForTest)을 본다 — 예전에는 700ms 잔 뒤 아무것도 만들지 않았는지만 봐, 그동안 일꾼이 고르지 않았어도 통과했다 (CodeRabbit 리뷰)
        var holdGen = new PacedGenerator();
        var holding = new NpcRequestManager(holdGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.FromSeconds(30), AdaptiveIdleDelay = false
        };
        holding.SetDisplayedRelics(new[] { 5 });
        Check(Ask(holding, Tap(6)).ShouldShow && holding.ModelRelicForTest == 6, "전제: 배치 안 된 6번을 그 자리에서 만들어 모델이 6번을 읽어 둠");
        int liveStarted = Volatile.Read(ref holdGen.Started);
        string decision = null;
        int decisionHold = -1;
        var decided = new ManualResetEventSlim(false);
        holding.AfterNextJobForTest = (picked, hold, queued) =>
        {
            if (queued >= 2 && !decided.IsSet)
            {
                decision = picked.RelicId + ":" + picked.Input;
                decisionHold = hold;
                decided.Set();
            }
        };
        holding.PrefetchTemplate(Tap(5), 1);
        holding.PrefetchTemplate(hiddenVisit, 1);
        Check(decided.Wait(10000), "전제: 두 작업이 다 보이는 때 스케줄러가 고름");
        holding.AfterNextJobForTest = null;
        List<string> held = holdGen.OrderSnapshot().Skip(liveStarted).ToList();
        Check(decision == "5:" + NpcInputs.Tap && decisionHold > 0 && held.Count == 0,
                "전환 대기 중에는 5번 탭 인사를 골라 비켜 두고 6번의 손님 관람(놀 때만)을 앞질러 만들지 않음 ← 고른 것 " + decision + ", 비켜 둠 " + decisionHold + "ms, 만든 것 " + string.Join(",", held.ToArray()));
        holding.PrefetchSwitchIdleDelay = TimeSpan.Zero;
        WaitPrefetch(holding);
        List<string> released = holdGen.OrderSnapshot().Skip(liveStarted).ToList();
        int placedTapAt = released.IndexOf("5:" + NpcInputs.Tap);
        Check(placedTapAt >= 0 && released.IndexOf("6:" + NpcInputs.Visit) > placedTapAt,
                "전환 대기가 끝나면 배치된 5번의 탭 인사 → 배치 안 된 6번의 손님 관람 ← " + string.Join(",", released.ToArray()));
        holding.CancelPrefetch();

        // ⑥ 게임이 넘긴 채울 수가 아주 커도(PrefetchTarget = int.MaxValue — 기본 RefillTarget 이 그것을 쓴다) 빗나간 상황을 다시 채운다.
        //    예전: 한도로 자르기 전에 하나 더해 넘쳐(음수) 다시 채우지 않았다 (CodeRabbit 리뷰)
        var hugeGen = new PacedGenerator();
        var huge = new NpcRequestManager(hugeGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero,
            AdaptiveIdleDelay = false, RefillAfterUse = true, PrefetchTarget = r => int.MaxValue
        };
        huge.Cache.MaxPerKey = 3;
        NpcResponse hugeLive = Ask(huge, Tap(5));
        Check(hugeLive.ShouldShow && !NpcRequestManager.IsPrefetched(hugeLive), "전제: 보관함이 비어 그 자리에서 만듦 (빗나간 상황)");
        WaitPrefetch(huge);
        Check(huge.Cache.TemplateCount(Tap(5)) == 3, "채울 수가 int.MaxValue 여도 빗나간 상황을 한도(3)까지 다시 채움 ← " + huge.Cache.TemplateCount(Tap(5)) + "개");
        huge.CancelPrefetch();

        // ⑦ 줄에서 빠진 처음 이름 짓기 작업의 대사를 지울 때, 확인과 지우기 사이에 같은 견본을 다시 넣을 수 없다 — 다시 넣기는 확인 앞(남김)이나 지운 뒤(새로 만듦)에만.
        //    예전: 확인을 지난 뒤 다시 넣은 작업의 대사까지 지웠다 (CodeRabbit 리뷰).
        //    다시 넣기가 잠금에 닿은 순간 그 잠금이 쥐여 있었는지를 시험용 탐침(EnqueueGateProbeForTest)으로 받는다 — 끝나지 않은 넣기를 '기다리는 중'의 증거로 삼으면
        //    스레드가 늦게 떠도 통과했다 (CodeRabbit 리뷰). 탐침에 닿지 못하면 준비 실패로 센다
        var cleanGen = new PacedGenerator();
        NpcRequestManager clean = null;
        string firstNamed = nameLine(pendingFirst, "{이름}, 정말 예쁜 이름이야.").Line;
        cleanGen.LineFor = n =>
        {
            if (n == 1)
            {
                clean.CancelPrefetch();   // 생성이 끝나는 때 줄에서 뺀다 (화면 종료) — 대사는 그대로 보관함에 들어간다
            }
            return firstNamed;
        };
        clean = new NpcRequestManager(cleanGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero,
            AdaptiveIdleDelay = false
        };
        int cleanupHooked = 0;
        bool gateFreeAtRequeue = true;
        bool probeReached = false;
        var probed = new ManualResetEventSlim(false);
        var requeueDone = new ManualResetEventSlim(false);
        var cleanupSeen = new ManualResetEventSlim(false);
        clean.BeforeFirstNamingCleanupForTest = template =>
        {
            if (Interlocked.Exchange(ref cleanupHooked, 1) == 1)
            {
                return;
            }
            clean.EnqueueGateProbeForTest = free =>
            {
                clean.EnqueueGateProbeForTest = null;
                gateFreeAtRequeue = free;
                probed.Set();
            };
            // 확인을 지난 바로 그 틈에 같은 처음 이름 짓기를 다시 넣는다 (되돌린 뒤 로딩)
            var requeuer = new Thread(() =>
            {
                clean.PrefetchTemplate(pendingFirst, 1);
                requeueDone.Set();
            }) { IsBackground = true };
            requeuer.Start();
            probeReached = probed.Wait(5000);   // 넣기가 잠금에 닿을 때까지 정리를 붙잡는다
            cleanupSeen.Set();
        };
        clean.PrefetchTemplate(pendingFirst, 1);
        bool cleanupReached = cleanupSeen.Wait(8000);
        bool requeued = cleanupReached && requeueDone.Wait(5000);
        WaitPrefetch(clean);
        Check(cleanupReached && probeReached && requeued, "전제: 줄에서 빠진 처음 이름 짓기의 대사를 지우기로 확인한 틈에 다시 넣기가 잠금에 닿음");
        Check(!gateFreeAtRequeue, "다시 넣기가 잠금에 닿았을 때 정리가 그 잠금을 쥐고 있음 (확인·지우기가 한 잠금) — 예전: 비어 있어 끼어들어 다시 넣은 작업의 대사를 지움");
        Check(clean.Cache.TemplateCount(pendingFirst) == 1 && Volatile.Read(ref cleanGen.Started) == 2,
                "지운 뒤 다시 넣은 작업은 제 대사를 새로 만들어 남김 ← 보관 " + clean.Cache.TemplateCount(pendingFirst) + "개, 생성 " + Volatile.Read(ref cleanGen.Started) + "번");
        clean.CancelPrefetch();

        // ⑧ 줄에 넣기는 부른 쪽 스레드에서 일꾼을 돌리지 않는다 — 바로 부르면 첫 await 까지(생성기가 바로 답하면 생성·대사 넣기까지) 넣은 쪽(게임의 메인 스레드일 수 있다)에서
        //    gate 를 쥔 채 돌았다. 위의 ③·⑦ 경합 시험이 그 겉의 잠금에 가려 고침을 꺼도 통과하거나, 쉬는 시간에 기대야 했던 까닭이다 (CodeRabbit 리뷰)
        int callerThread = Thread.CurrentThread.ManagedThreadId;
        int generatedOn = -1;
        var inlineGen = new PacedGenerator();
        inlineGen.ResultFor = r =>
        {
            Interlocked.Exchange(ref generatedOn, Thread.CurrentThread.ManagedThreadId);
            return ReactionResult.Success(r.RequestId, r.Candidates[0].ActionId, NpcTargets.Player, "왔구나, 오늘도 반가워!", ReactionSource.Slm);
        };
        var inline = new NpcRequestManager(inlineGen, rule) { PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false };
        inline.PrefetchTemplate(Tap(5), 1);
        WaitPrefetch(inline);
        Check(Volatile.Read(ref inlineGen.Started) == 1 && Volatile.Read(ref generatedOn) != callerThread,
                "줄에 넣은 스레드에서 생성을 돌리지 않음 (일꾼은 스레드 풀에서) ← 넣은 스레드 " + callerThread + ", 생성한 스레드 " + Volatile.Read(ref generatedOn));
    }

    // ---------- 2026-12-10 Copilot 리뷰 반영: 늦은 마무리·견본이 아는 상태를 덮음 · 쓴 지난 대화의 작업 · 칸을 채운 기본 대사의 길이 ----------
    private static void CheckCopilot1210(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-10 Copilot 리뷰: 늦은 마무리·견본이 아는 상태를 덮음 · 쓴 지난 대화의 작업 · 칸을 채운 기본 대사의 길이 ===");
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        Func<PacedGenerator, NpcRequestManager> quick = g => new NpcRequestManager(g, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero,
            AdaptiveIdleDelay = false
        };

        // ① 늦게 끝난 이야기 요청은 그 뒤에 본 선명을 덮지 않는다: 흐려졌을 때(10일 전 관리) 받은 이야기 요청을, 관리를 마쳐 선명·오늘 관리를 알린 입력 뒤에 마무리한다.
        //    다음 안부 견본은 지금 아는 상태로 짓고, 아는 상태도 그대로다. 예전: 그 요청의 입력(흐려짐·10일 전)으로 견본을 짓고, 견본을 짓는 Build 가 그 값을 새 차례로 적어 선명을 덮었다
        PacedGenerator lateGen = AskLineGenerator();
        NpcRequestManager late = quick(lateGen);
        var lateBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = late };
        NpcContext lateStory = lateBuilder.Build(Owner(6, NpcInputs.ListenStory, "FADED", 10));
        NpcResponse lateShown = Ask(late, lateStory.Request);
        lateBuilder.Build(Owner(6, NpcInputs.Tap, "CLEAR", 0));   // 그 사이 받은 입력: 관리를 마쳐 선명 · 오늘 관리
        MemoryEntry lateTold = lateStory.Finish(lateShown);       // 이야기 요청의 마무리가 늦게 온다
        Check(lateTold != null, "전제: 늦게 마무리한 이야기도 기억으로 남음");
        WaitPrefetch(late);
        List<ReactionRequest> lateMade = lateGen.RequestsSnapshot().Where(r => r.Background && r.Input == NpcInputs.AskStatus).ToList();
        NpcContextInput lateKnown = lateBuilder.KnownStateForTest(6);
        Check(lateKnown != null && lateKnown.Clarity == "CLEAR" && lateKnown.LastPurifiedAt == Today.AddHours(15) && lateKnown.Memory.Count == 1,
                "늦게 끝난 이야기 요청은 그 뒤에 본 선명·오늘 관리를 덮지 않고 들려준 이야기만 더함 (예전: 흐려짐·10일 전을 새 차례로 적음) ← " + KnownOf(lateKnown));
        Check(lateMade.Count > 0 && CareDaysOf(lateMade) == "0",
                "늦게 끝난 이야기 뒤의 다음 안부 견본은 지금 아는 상태(오늘 관리)로 (예전: 그 요청의 입력 — 10일 전 흐려짐) ← 만든 날 수 " + CareDaysOf(lateMade));
        if (lateTold != null)
        {
            NpcContext lateAsk = lateBuilder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 0, lateTold));
            NpcResponse lateAsked = Ask(late, lateAsk.Request);
            Check(lateAsk.KeyFact == "recent_care" && NpcRequestManager.IsPrefetched(lateAsked),
                    "그 뒤 실제 안부(선명·오늘 관리)가 미리 만든 대사로 ← " + lateAsk.KeyFact + " / " + lateAsked.Note);
        }
        late.CancelPrefetch();

        // ② 구성기가 지은 견본은 관측이 아니다 — 견본 닉네임('다온')이 게임이 알려 준 닉네임을 덮지 않는다
        var knownBuilder = new NpcContextBuilder(personas);   // 이름 짓기·손님 관람 견본도 짓는다 (기본)
        NpcContextInput named = Owner(6, NpcInputs.Tap, "CLEAR", 1);
        named.Nickname = "도윤";
        knownBuilder.Build(named);   // 게임이 닉네임을 알려 줌
        List<ReactionRequest> knownTemplates = knownBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 1));   // 로딩: 닉네임·서버 시각을 넘기지 않음
        Check(knownTemplates.Any(t => t.Input == NpcInputs.Name && t.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookOwner),
                "전제: 견본 닉네임이 든 이름 짓기 견본을 지음");
        NpcContextInput afterTemplates = knownBuilder.KnownStateForTest(6);
        Check(afterTemplates != null && afterTemplates.Nickname == "도윤" && !afterTemplates.Now.HasValue && afterTemplates.Clarity == "CLEAR"
                && afterTemplates.LastPurifiedAt == Today.AddDays(-1).AddHours(15),
                "견본을 지은 뒤에도 아는 상태는 게임이 준 값 그대로 — 닉네임 '도윤', 시각 모름 (예전: 견본 닉네임 '다온'이 새 차례로 덮음) ← " + KnownOf(afterTemplates));

        //    견본 시각(탭 인사의 13시)도 아는 시각이 되지 않는다. 선명도를 모르는 로딩은 탭 인사 견본 하나라 그 13시가 아는 시각으로 남았고, 그 시각으로 지은 다음 안부 견본은
        //    '3일 전 관리한 흐려짐'을 지난 시간(70시간 → 덜 나음)으로 보아, 날짜로 보는 실제 안부(3일 → 오래 방치)와 열쇠가 달랐다
        PacedGenerator hourGen = AskLineGenerator();
        NpcRequestManager hour = quick(hourGen);
        var hourBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = hour };
        NpcContext hourStory = hourBuilder.Build(Owner(6, NpcInputs.ListenStory, "FADED", 3));
        List<ReactionRequest> tapOnly = hourBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, null, null));   // 선명도를 모르는 화면의 로딩 (이 시험은 줄에 넣지 않는다)
        Check(tapOnly.Count == 1 && tapOnly[0].Input == NpcInputs.Tap, "전제: 선명도를 모르면 탭 인사 견본 하나 ← " + tapOnly.Count + "개");
        NpcContextInput hourKnown = hourBuilder.KnownStateForTest(6);
        Check(hourKnown != null && !hourKnown.Now.HasValue && hourKnown.Clarity == "FADED", "탭 인사 견본의 13시는 아는 시각이 되지 않음 ← " + KnownOf(hourKnown));
        MemoryEntry hourTold = hourStory.Finish(Ask(hour, hourStory.Request));
        Check(hourTold != null, "전제: 이야기가 기억으로 남음");
        WaitPrefetch(hour);
        if (hourTold != null)
        {
            NpcContext hourAsk = hourBuilder.Build(Owner(6, NpcInputs.AskStatus, "FADED", 3, hourTold));
            NpcResponse hourAsked = Ask(hour, hourAsk.Request);
            Check(hourAsk.KeyFact == "faded" && !hourAsk.Request.Situation.Contains(NpcContextBuilder.PartlyRestoredSituation) && NpcRequestManager.IsPrefetched(hourAsked),
                    "그 뒤 실제 안부(3일 전 관리한 흐려짐)가 미리 만든 대사로 — 견본도 날짜로 셈 (예전: 13시로 지난 시간을 세어 덜 나은 흐려짐으로 지음) ← "
                    + hourAsk.KeyFact + " / " + hourAsked.Note);
        }
        hour.CancelPrefetch();

        // ③ 지난 대화 꺼내기는 한 번 쓰는 상황이다 — 한 번 쓸 만큼(1개)만 만들고, 쓰거나 더는 고르지 않으면 남은 작업을 줄에서 뺀다.
        //    예전: 안부와 같이 8개를 예약해, 한 번 띄워 꺼냈음이 된 기억의 대사를 계속 만들며 느린 기기의 다음 안부 생성 시간을 먹었다
        Func<MemoryEntry> story = () => new MemoryEntry(1, NpcActions.TellStory, "주인에게 옛 우물 이야기를 들려줬다");   // 시험마다 새 항목 — Finish 가 꺼냈음으로 바꾼다
        var recallBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false };
        List<ReactionRequest> recallTemplates = recallBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5, story()));
        ReactionRequest recallT = recallTemplates.FirstOrDefault(t => NpcRequestManager.Recalls(t));
        ReactionRequest plainAskT = recallTemplates.FirstOrDefault(t => t.Input == NpcInputs.AskStatus && !NpcRequestManager.Recalls(t));
        Check(recallT != null && plainAskT != null, "전제: 지난 대화 꺼내기 견본과 그다음 안부(한 번 쉼) 견본");
        if (recallT == null || plainAskT == null)
        {
            return;
        }
        Func<PacedGenerator, int> recallsMade = g => g.RequestsSnapshot().Count(r => r.Background && NpcRequestManager.Recalls(r) && r.Situation == recallT.Situation);

        //    한도 1: 기본 채울 수가 1이고, 게임이 8개를 넘겨도 1개만 만든다. 그다음 안부는 안부의 한도 그대로
        var capGen = new PacedGenerator { Ready = false };
        NpcRequestManager cap = quick(capGen);
        int askMax = Math.Max(1, cap.Cache.MaxPerKey);
        Check(cap.DefaultPrefetchTarget(recallT) == 1 && cap.DefaultPrefetchTarget(plainAskT) == askMax,
                "지난 대화 꺼내기의 채울 수는 1, 그다음 안부는 " + askMax + " (예전: 꺼내기도 " + askMax + ") ← " + cap.DefaultPrefetchTarget(recallT) + " / " + cap.DefaultPrefetchTarget(plainAskT));
        cap.PrefetchTemplate(recallT, 8);
        capGen.Ready = true;
        WaitPrefetch(cap);
        Check(recallsMade(capGen) == 1 && cap.Cache.TemplateCount(recallT) == 1,
                "게임이 8개를 넘겨도 지난 대화 꺼내기는 1개만 만듦 ← 생성 " + recallsMade(capGen) + "번, 보관 " + cap.Cache.TemplateCount(recallT) + "개");
        cap.CancelPrefetch();

        //    쓰면 남은 작업을 뺀다: 보관함이 비어 그 자리(여기서는 모델이 준비되지 않아 기본 대사)에서 꺼냈으면, 줄에 남은 그 꺼내기 작업은 다시 오지 않을 기억의 대사다.
        //    구성기를 관리자에 잇지 않는다 — 마무리(MemoryChanged)가 아니라 쓴 뒤 처리(Refill)만 작업을 빼게
        var usedGen = new PacedGenerator { Ready = false };
        NpcRequestManager used = quick(usedGen);
        used.PrefetchTemplate(recallT);
        NpcContext usedRecall = recallBuilder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, story()));
        Check(usedRecall.KeyFact == "recall" && NpcLineCache.TemplateKeyOf(usedRecall.Request) == NpcLineCache.TemplateKeyOf(recallT),
                "전제: 실제 안부가 같은 기억을 꺼냄 (같은 열쇠)");
        NpcResponse usedShown = Ask(used, usedRecall.Request);
        Check(usedShown.ShouldShow && !NpcRequestManager.IsPrefetched(usedShown), "전제: 보관함이 비어 기본 대사로 꺼냄 ← " + usedShown.Note);
        usedGen.Ready = true;
        used.PrefetchTemplate(Tap(5), 1);   // 일꾼이 남은 줄을 끝까지 도는지 보려고 다른 작업 하나를 함께 넣는다
        WaitPrefetch(used);
        Check(Volatile.Read(ref usedGen.Started) > 0 && recallsMade(usedGen) == 0 && used.Cache.TemplateCount(recallT) == 0,
                "꺼내 쓴 지난 대화의 남은 작업은 줄에서 빠져 만들지 않음 (예전: 이미 꺼낸 기억의 대사를 만듦) ← 생성 " + usedGen.Started + "번 중 꺼내기 " + recallsMade(usedGen) + "번");
        used.CancelPrefetch();

        //    더는 고르지 않는 기억의 작업을 뺀다(KeepRecalls): 다른 곳에서 띄워 꺼냈음이 된 기억의 꺼내기를 만드는 중이면 그 생성을 멈추고 줄에서 뺀다.
        //    다른 관리자로 띄워, 이 관리자의 쓴 뒤 처리(Refill)가 아니라 마무리(MemoryChanged)만 작업을 빼게 한다
        var keepGen = new PacedGenerator { DelayMs = 300 };
        keepGen.HoldWhen = (r, n) => r.Background && NpcRequestManager.Recalls(r);
        NpcRequestManager keep = quick(keepGen);
        var keepBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = keep };
        MemoryEntry keepStory = story();
        ReactionRequest keepRecall = keepBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5, keepStory)).First(t => NpcRequestManager.Recalls(t));
        keep.PrefetchTemplate(keepRecall);
        Check(keepGen.Held.Wait(10000), "전제: 지난 대화 꺼내기를 만드는 중");
        int keepCancelled = Volatile.Read(ref keepGen.BackgroundCancelled);
        NpcContext keepAsk = keepBuilder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, keepStory));
        NpcResponse keepShown = Ask(quick(new PacedGenerator()), keepAsk.Request);
        Check(keepAsk.KeyFact == "recall" && keepShown.ShouldShow && keepAsk.Finish(keepShown) != null && keepStory.Recalled, "전제: 그 기억을 다른 관리자로 꺼내 띄우고 마무리함");
        keepGen.Release.SetResult(true);
        bool keepStopped = SpinWait.SpinUntil(() => Volatile.Read(ref keepGen.BackgroundCancelled) > keepCancelled, 5000);
        Volatile.Write(ref keepGen.DelayMs, 0);
        WaitPrefetch(keep);
        Check(keepStopped && keep.Cache.TemplateCount(keepRecall) == 0,
                "꺼냈음이 된 기억의 꺼내기는 만들던 생성을 멈추고 줄에서 뺌 (예전: 끝까지 만들어 쓸 일 없는 대사를 보관) ← 멈춤 " + keepStopped + ", 보관 " + keep.Cache.TemplateCount(keepRecall) + "개");
        Check(keepGen.RequestsSnapshot().Count(r => r.Background && NpcRequestManager.Recalls(r)) == 1, "멈춘 꺼내기를 다시 만들지 않음");
        keep.CancelPrefetch();

        //    게임이 다시 로딩해(PrefetchTemplates) 그 기억을 더는 고르지 않으면(꺼냈고 한 번 쉼까지 마침) 줄에 남은 꺼내기를 뺀다
        var reloadGen = new PacedGenerator { Ready = false };
        NpcRequestManager reload = quick(reloadGen);
        var reloadBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = reload };
        foreach (ReactionRequest t in reloadBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5, story())))
        {
            reload.PrefetchTemplate(t);
        }
        MemoryEntry recalledStory = story();
        recalledStory.Recalled = true;
        var rested = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다") { Recalled = true };
        List<ReactionRequest> reloaded = reloadBuilder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 5, recalledStory, rested));
        Check(!reloaded.Any(t => NpcRequestManager.Recalls(t)), "전제: 다시 로딩한 상태는 지난 대화를 꺼내지 않음");
        foreach (ReactionRequest t in reloaded)
        {
            reload.PrefetchTemplate(t);
        }
        reloadGen.Ready = true;
        WaitPrefetch(reload);
        Check(Volatile.Read(ref reloadGen.Started) > 0 && recallsMade(reloadGen) == 0 && reload.Cache.TemplateCount(recallT) == 0,
                "다시 로딩한 상태가 고르지 않는 기억의 꺼내기는 줄에서 빠짐 ← 생성 " + reloadGen.Started + "번 중 꺼내기 " + recallsMade(reloadGen) + "번");
        reload.CancelPrefetch();

        // ④ 칸을 채운 기본 대사도 길이 한도(기본 40자 + 여유 5자) 안: 부를 수 있는 긴 이름(이모지 여럿)을 넣어 넘는 대사는 쓰지 않고 이름 칸 없는 짧은 대사로.
        //    리뷰의 예: 향산이의 '분홍빛 몸'을 닮은 '분홍🌸×8'(C# 길이 18)을 닮음 대사 "호호, {이름}, 내 {닮은것}…"에 넣으면 46자
        string longName = "분홍" + string.Concat(Enumerable.Repeat("\U0001F338", 8));
        int delivered = NpcOutputValidator.DefaultDeliveredFor(NpcInputs.Name);
        Check(NpcNaming.Usable(longName, new NpcLineFilter(forbidden)) && longName.Length == 18 && delivered == 45,
                "전제: 쓸 수 있는 이름(C# 길이 18) · 이름 짓기 한도 45 ← " + longName.Length + " / " + delivered);
        var nameBuilder = new NpcContextBuilder(personas);
        ReactionRequest longNaming = nameBuilder.Build(Naming(2, longName, "꽃잎이")).Request;
        Check(longNaming.Candidates.Count > 0 && longNaming.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho, "전제: 닮음 이름 짓기 요청 ← " + longNaming.FindFact(NpcFactKeys.NameHook));
        string unlimitedLine = null;
        int unlimitedMax = 0, limitedMax = 0, limitedFailed = 0;
        for (int seed = 0; seed < 20; seed++)
        {
            ReactionResult free = new RuleBasedReactionGenerator(lines, new Random(seed)) { MaxLineLength = null }.GenerateAsync(longNaming, CancellationToken.None).Result;
            if (free.IsSuccess && free.Line.Length > unlimitedMax)
            {
                unlimitedMax = free.Line.Length;
                unlimitedLine = free.Line;
            }
            ReactionResult kept = new RuleBasedReactionGenerator(lines, new Random(seed)).GenerateAsync(longNaming, CancellationToken.None).Result;
            if (kept.IsSuccess)
            {
                limitedMax = Math.Max(limitedMax, kept.Line.Length);
            }
            else
            {
                limitedFailed++;
            }
        }
        Check(unlimitedMax > delivered, "전제: 한도 없이 칸을 채우면 " + delivered + "자를 넘는 대사가 나옴 ← " + unlimitedMax + "자 " + unlimitedLine);
        Check(limitedFailed == 0 && limitedMax <= delivered,
                "규칙 생성기는 칸을 채운 뒤 길이를 봄 — 넘으면 이름 칸 없는 짧은 대사로 (예전: " + unlimitedMax + "자) ← 가장 긴 " + limitedMax + "자, 실패 " + limitedFailed + "번");

        //    요청 관리자는 모델 생성기의 한도를 규칙 생성기에도 맞춘다: 이름 짓기를 30자(+ 여유 5)로 줄인 검사기면, '분홍🌸×4'(38자 대사 — 기본 한도 45 안)도 이름 없는 대사로
        var shortValidator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        shortValidator.MaxChars[NpcInputs.Name] = 30;
        var shortSlm = new SlmReactionGenerator(new FakeBackend(), new PromptAssembler(personas, actions), shortValidator);
        var syncedRule = new RuleBasedReactionGenerator(lines, new Random(3));
        new NpcRequestManager(shortSlm, syncedRule);
        ReactionRequest midNaming = nameBuilder.Build(Naming(2, "분홍" + string.Concat(Enumerable.Repeat("\U0001F338", 4)), "꽃잎이")).Request;
        ReactionResult midDefault = new RuleBasedReactionGenerator(lines, new Random(3)).GenerateAsync(midNaming, CancellationToken.None).Result;
        Check(midDefault.IsSuccess && midDefault.Line.Length > 35 && midDefault.Line.Length <= delivered, "전제: 기본 한도면 이름을 넣은 " + (midDefault.IsSuccess ? midDefault.Line.Length : 0) + "자 대사");
        int syncedMax = 0;
        bool syncedAll = true;
        for (int i = 0; i < 10; i++)
        {
            ReactionResult synced = syncedRule.GenerateAsync(midNaming, CancellationToken.None).Result;
            syncedAll &= synced.IsSuccess;
            syncedMax = Math.Max(syncedMax, synced.IsSuccess ? synced.Line.Length : 0);
        }
        Check(syncedRule.MaxLineLength != null && syncedRule.MaxLineLength(NpcInputs.Name) == shortSlm.MaxLineLength(NpcInputs.Name) && syncedAll && syncedMax <= 35,
                "관리자가 규칙 생성기의 한도를 모델 생성기(35)에 맞춤 — 기본 대사도 35자 안 ← 가장 긴 " + syncedMax + "자");

        //    보관한 칸 있는 대사를 꺼낼 때도 같은 한도: 모델 생성기(SlmReactionGenerator)가 아닌 생성기를 쓰는 관리자는 한도가 없어(int.MaxValue) 46자 대사를 그대로 꺼냈다
        var takeGen = new PacedGenerator { Ready = false };   // 꺼내지 못하면 모델이 준비되지 않아 기본 대사
        NpcRequestManager take = quick(takeGen);
        take.RefillAfterUse = false;
        ReactionRequest shortNaming = nameBuilder.Build(Naming(2, "분홍", "꽃잎이")).Request;
        Check(unlimitedLine != null && NpcLineCache.TemplateKeyOf(shortNaming) == NpcLineCache.TemplateKeyOf(longNaming)
                && take.Cache.AddTemplate(longNaming, ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player, unlimitedLine, ReactionSource.Slm)),
                "전제: 긴 이름을 넣은 대사를 칸 있는 대사로 보관함에 둠 (짧은 이름과 같은 열쇠)");
        NpcResponse longTaken = Ask(take, nameBuilder.Build(Naming(2, longName, "꽃잎이")).Request);
        Check(longTaken.ShouldShow && !NpcRequestManager.IsPrefetched(longTaken) && longTaken.Reaction.Line.Length <= delivered,
                "긴 이름을 채우면 " + delivered + "자를 넘는 보관 대사는 꺼내지 않음 (예전: 한도 없이 꺼냄) ← " + longTaken.Note + " / " + longTaken.Reaction.Line.Length + "자");
        NpcResponse shortTaken = Ask(take, shortNaming);
        Check(NpcRequestManager.IsPrefetched(shortTaken) && shortTaken.Reaction.Line.StartsWith("호호, 분홍,", StringComparison.Ordinal),
                "같은 보관 대사를 짧은 이름에는 꺼내 씀 ← " + shortTaken.Note + " / " + shortTaken.Reaction.Line);
        take.CancelPrefetch();
    }

    // 시험 메시지에 쓰는 아는 상태 한 줄
    private static string KnownOf(NpcContextInput k)
    {
        if (k == null)
        {
            return "모름";
        }
        return (k.Clarity ?? "-") + " · 관리 " + (k.LastPurifiedAt.HasValue ? k.LastPurifiedAt.Value.ToString("MM-dd HH:mm") : "-")
                + " · 시각 " + (k.Now.HasValue ? k.Now.Value.ToString("MM-dd HH:mm") : "-") + " · 닉네임 " + (k.Nickname ?? "-")
                + " · 기억 " + (k.Memory != null ? k.Memory.Count : 0) + "개";
    }

    // 뒤에서 만든 안부 요청들의 마지막 관리 날 수 (서로 다르면 쉼표로, 없으면 "없음")
    private static string CareDaysOf(List<ReactionRequest> made)
    {
        List<string> days = made.Select(r => r.FindFact(NpcFactKeys.LastCareDaysAgo) ?? "-").Distinct().ToList();
        return days.Count == 0 ? "없음" : string.Join(",", days.ToArray());
    }

    // 기억이 바뀐 뒤 넣은 안부 견본을 실제 다음 안부가 꺼내 쓰는지 (CheckCodeRabbit1210). loading 이 있으면 구성기가 상태를 배우고(견본은 줄에 넣지 않는다),
    // care 가 있으면 관리 감사를 받고(그 뒤 between 이 있으면 그 입력도 받는다) 마무리한 뒤(careShown 이 false 면 띄우지 못함) story 를 들려주고(Finish → 다음 안부를 줄에 넣음)
    // 다 만들면 nextAsk(들려준 이야기의 기억)로 안부를 묻는다. made: 그 사이 뒤에서 만든 안부 요청들
    private static NpcResponse AskAfterStory(PersonaCatalog personas, RuleBasedReactionGenerator rule, NpcContextInput loading, NpcContextInput care, NpcContextInput story,
            Func<MemoryEntry, NpcContextInput> nextAsk, out NpcContext asked, out List<ReactionRequest> made, bool careShown = true, NpcContextInput between = null)
    {
        PacedGenerator generator = AskLineGenerator();
        var manager = new NpcRequestManager(generator, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero, AdaptiveIdleDelay = false
        };
        var builder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false, IncludeGuestInPrefetch = false, PrefetchTo = manager };
        if (loading != null)
        {
            builder.PrefetchTemplates(loading);
        }
        if (care != null)
        {
            NpcContext cared = builder.Build(care);
            if (between != null)
            {
                builder.Build(between);
            }
            cared.Finish(careShown ? Ask(manager, cared.Request) : null);
        }
        NpcContext storyContext = builder.Build(story);
        MemoryEntry told = storyContext.Finish(Ask(manager, storyContext.Request));
        Check(told != null, "전제: 들려준 이야기가 기억으로 남음");
        WaitPrefetch(manager);
        made = generator.RequestsSnapshot().Where(r => r.Background && r.Input == NpcInputs.AskStatus).ToList();
        asked = builder.Build(nextAsk(told));
        NpcResponse response = Ask(manager, asked.Request);
        manager.CancelPrefetch();
        return response;
    }

    // 흐려진 안부는 정화 부탁이 든 대사만 쓴다 — 게임에서는 출력 검사가 부탁을 채우지만 이 생성기는 검사를 거치지 않아, 부탁을 붙인 서로 다른 대사를 낸다
    private static PacedGenerator AskLineGenerator()
    {
        int askLines = 0;
        var generator = new PacedGenerator();
        generator.ResultFor = r => NpcLineChecks.NeedsAsk(r)
                ? ReactionResult.Success(r.RequestId, r.Candidates[0].ActionId, NpcTargets.Player,
                        new string((char)(0xAC00 + (Interlocked.Increment(ref askLines) % 19) * 588), 6) + "! 몸 좀 살살 닦아 줘.", ReactionSource.Slm)
                : null;
        return generator;
    }

    // ---------- 2026-12-10 낱말 끝 받침 규칙 하나 (CodeRabbit 리뷰: 할 일의 조사와 이름 칸의 조사가 '날개1'에서 어긋남) ----------
    // 고친 것은 그 한 곳이었지만, 낱말(이름·닉네임·호칭) 뒤 조사를 고르는 곳마다 한글 받침만 보는 규칙을 따로 두어 같은 지적이 다른 곳(닉네임 '도윤7')에 다시 올 수 있었다.
    // 이제 모두 NpcLineSlots.FinalKind 하나를 쓴다. run.py 와 같은지는 규칙 함수 견주기(finalRule)가, 뜻대로인지는 여기서 본다

    // finalRule 견주기의 한 줄: 낱말 뒤 조사·부르는 말을 고르는 모든 곳에 같은 낱말을 넣은 결과 (dump_expected_prompts.py 의 finalRule 과 같은 차례)
    private static string FinalRuleSample(string w)
    {
        return string.Join("|", new[]
        {
            NpcLineSlots.FinalKind(w).ToString(System.Globalization.CultureInfo.InvariantCulture), NpcLineSlots.Vocative(w),
            NpcLineChecks.RefitParticle(w, "이라니"), NpcLineChecks.RefitParticle(w, "으로"),
            NpcLineChecks.FixCallHonorific(w + "께서 왔네.", w), NpcLineChecks.FixNameVocative("드디어 왔다, " + w + "이!", w),
            NpcLineChecks.UnifyPlayerCall("어서 와, 친구야!", w, w), NpcLineChecks.WrongParticle(w + "이 왔어.", new[] { w }) ?? "",
            NpcLineChecks.WrongParticle(w + "가 왔어.", new[] { w }) ?? "", NpcLineChecks.PlayerPronounsToName("네가 왔구나!", w), NpcLineChecks.OwnerToCall("주인이 왔다.", w)
        });
    }

    private static void CheckFinalRule()
    {
        Console.WriteLine("=== 2026-12-10 낱말 끝 받침 규칙 하나 (숫자는 읽는 소리) ===");
        // 숫자: 1 일·7 칠·8 팔 은 ㄹ, 0 영·3 삼·6 육 은 받침, 2 이·4 사·5 오·9 구 는 없음. 영문은 없음
        var kinds = new Dictionary<string, int> { { "도윤", 1 }, { "하늘", 2 }, { "미소", 0 }, { "도윤7", 2 }, { "철수1", 2 }, { "보리3", 1 }, { "미소2", 0 }, { "Luna", 0 }, { "", 0 } };
        foreach (KeyValuePair<string, int> k in kinds)
        {
            Check(NpcLineSlots.FinalKind(k.Key) == k.Value, "받침 '" + k.Key + "' = " + k.Value + " ← " + NpcLineSlots.FinalKind(k.Key));
        }
        // 받침 있는 숫자 닉네임: 부르는 말·조사 고치기·틀린 조사 검사가 모두 받침 있는 쪽으로 (예전: 셋 다 받침 없음으로 보았다)
        Check(NpcLineSlots.Vocative("도윤7") == "도윤7아" && NpcLineSlots.Vocative("미소2") == "미소2야", "부르는 말: 도윤7아 · 미소2야 ← " + NpcLineSlots.Vocative("도윤7") + " · " + NpcLineSlots.Vocative("미소2"));
        Check(NpcLineChecks.RefitParticle("보리3", "라니") == "라니" && NpcLineChecks.RefitParticle("미소2", "이라니") == "라니" && NpcLineChecks.RefitParticle("도윤7", "으로") == "로"
                && NpcLineChecks.RefitParticle("보리3", "으로") == "으로",
                "조사 고치기: 받침 있는 숫자는 그대로, 받침 없는 숫자는 '이' 뺌, ㄹ(7 칠) 뒤 '로'");
        Check(NpcLineChecks.WrongParticle("도윤7이 왔어.", new[] { "도윤7" }) == null && NpcLineChecks.WrongParticle("도윤7가 왔어.", new[] { "도윤7" }) != null
                && NpcLineChecks.WrongParticle("미소2가 왔어.", new[] { "미소2" }) == null && NpcLineChecks.WrongParticle("미소2이 왔어.", new[] { "미소2" }) != null,
                "틀린 조사 검사: '도윤7이'·'미소2가'는 맞고 '도윤7가'·'미소2이'는 틀림");
        Check(NpcLineChecks.FixCallHonorific("도윤7께서 왔네.", "도윤7") == "도윤7이 왔네." && NpcLineChecks.FixNameVocative("드디어 왔다, 도윤7이!", "도윤7") == "드디어 왔다, 도윤7아!",
                "높임 조사·부르는 말 고치기도 같은 규칙 ← " + NpcLineChecks.FixCallHonorific("도윤7께서 왔네.", "도윤7") + " / " + NpcLineChecks.FixNameVocative("드디어 왔다, 도윤7이!", "도윤7"));
        // 이름 칸과 할 일·상황 문장의 조사가 같은 규칙 (리뷰가 짚은 자리)
        var slots = new SlotValues { Address = NpcAddress.Stranger, SpiritName = "날개1" };
        Check(NpcLineSlots.Fill("{이름}{조사:이라는} 이름", slots) == "날개1이라는 이름" && NpcLineSlots.Particle("날개1", "이", "가") == "이", "이름 칸·조사 고르기: 날개1이라는 · 날개1이");
    }

    // 도깨비 8 의 탭 인사·정화·안부를 이 차례로 count 개씩 넣고 미리 만든 차례 ("도깨비:선택지"). 모델이 올라오기 전에 셋을 다 넣어, 첫 생성부터 고르는 차례를 본다
    private static string PacingOrder(RuleBasedReactionGenerator rule, int askFirst, int count)
    {
        var orderGen = new PacedGenerator { Ready = false };
        var order = new NpcRequestManager(orderGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, AskStatusPriorityCount = askFirst };
        order.PrefetchTemplate(Tap(8), count);
        order.PrefetchTemplate(Care(8), count);
        order.PrefetchTemplate(PacingAsk(8), count);
        orderGen.Ready = true;
        Check(order.PrefetchCompletion.Wait(10000), "차례 시험: 다 만듦");
        return string.Join(",", orderGen.OrderSnapshot());
    }

    private static ReactionRequest PacingAsk(int relicId)
    {
        ReactionRequest request = Request(relicId, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        request.Situation = "주인이 안부를 물었다.";
        return request;
    }

    private sealed class SlowRun
    {
        public string FirstNote;
        public bool SlowAfterFirst;
        public string SecondNote;
        public long SecondMs;
        public int SecondThinking;
        public int BackgroundCancelledBySecond;
        public NpcPrepareOutcome PrepareOutcome;
        public int BackgroundCancelledByPrepare;
        public int PrepareCalls;
        public long CareFilledMs = -1;
        public bool RecoveredFast;
    }

    // 대사 하나에 700ms 걸리는 기기, SlmTimeout 300ms (폰: 10~20초 대 3초). skipLive 는 SkipLiveWhenSlow
    private static SlowRun RunSlowDevice(RuleBasedReactionGenerator rule, bool skipLive)
    {
        var run = new SlowRun();
        var gen = new PacedGenerator { DelayMs = 700 };
        var manager = new NpcRequestManager(gen, rule)
        {
            SlmTimeout = TimeSpan.FromMilliseconds(300), PrefetchTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true, SkipLiveWhenSlow = skipLive,
            AdaptiveIdleDelay = false   // 쉬는 시간을 3초 그대로 — 줄이면(생성 700ms × 2) 쉬어도 시험 시간 안에 차서 '쉬지 않음'을 가려내지 못한다
        };
        // 처음 요청: 보관함이 비어 그 자리에서 만들어 보다가 시간을 넘긴다
        run.FirstNote = Ask(manager, Tap(8)).Note;
        run.SlowAfterFirst = manager.LiveTooSlow;
        // 뒤에서 만드는 중에 (고침을 끄면 쉬는 시간 3초 뒤에야 시작한다)
        manager.PrefetchTemplate(PacingAsk(8), 1);
        if (!SpinWait.SpinUntil(() => Volatile.Read(ref gen.Running) > 0, 6000))
        {
            return run;
        }
        int cancelledBefore = Volatile.Read(ref gen.BackgroundCancelled);
        // 다른 상황(정화)의 요청 — 보관함이 비었다
        var thinking = new ThinkingRecorder();
        Stopwatch watch = Stopwatch.StartNew();
        NpcResponse second = manager.RequestAsync(Care(8), CancellationToken.None, thinking).Result;
        run.SecondMs = watch.ElapsedMilliseconds;
        run.SecondNote = second.Note;
        run.SecondThinking = thinking.Lines.Count;
        Thread.Sleep(50); // 취소가 닿을 틈
        run.BackgroundCancelledBySecond = Volatile.Read(ref gen.BackgroundCancelled) - cancelledBefore;
        if (!skipLive)
        {
            manager.CancelPrefetch();
            return run;
        }
        int cancelledBeforePrepare = Volatile.Read(ref gen.BackgroundCancelled);
        int preparedBefore = Volatile.Read(ref gen.Prepared);
        run.PrepareOutcome = manager.PrepareAsync(5).Result;
        Thread.Sleep(50);
        run.BackgroundCancelledByPrepare = Volatile.Read(ref gen.BackgroundCancelled) - cancelledBeforePrepare;
        run.PrepareCalls = Volatile.Read(ref gen.Prepared) - preparedBefore;
        if (SpinWait.SpinUntil(() => manager.Cache.TemplateCount(Care(8)) > 0, 5000))
        {
            run.CareFilledMs = watch.ElapsedMilliseconds;
        }
        // 기기가 빨라지면 (뒤에서 만든 시간이 들어와) 다시 그 자리에서 만든다
        Volatile.Write(ref gen.DelayMs, 0);
        manager.PrefetchCompletion.Wait(8000);
        for (int i = 0; i < 5; i++)
        {
            ReactionRequest fresh = Tap(8);
            fresh.Situation = "빠른 기기 " + i;
            manager.PrefetchTemplate(fresh, 1);
        }
        manager.PrefetchCompletion.Wait(5000);
        run.RecoveredFast = !manager.LiveTooSlow;
        manager.CancelPrefetch();
        return run;
    }

    // 시험용 생성기: 걸리는 시간을 정하고, 생성을 시작한 차례("도깨비:선택지")를 적는다. 검사하지 않고 서로 다른 대사로 답한다
    private sealed class PacedGenerator : INpcReactionGenerator
    {
        public volatile bool Ready = true;
        public int DelayMs;                                   // 한 번 만드는 시간 (Volatile 로 읽고 쓴다)
        public TaskCompletionSource<bool> Gate;               // 있으면 첫 생성이 이것을 기다린다
        public Func<int, string> LineFor;                     // n 번째 생성의 대사 (null 을 돌려주면 검사 실패). 없으면 서로 다른 대사
        public Func<ReactionRequest, ReactionResult> ResultFor; // 있으면 먼저 본다: null 이 아니면 기다리지 않고 바로 그 결과 (모델에 닿지 않고 끝나는 Unsupported 따위)
        public int Started;
        public int LiveStarted;                               // 그 가운데 그 자리 생성 (Background 가 아닌 요청) — 뒤에서 만들기가 언제 시작하는지와 상관없이 센다
        public int Running;
        public int Cancelled;
        public int BackgroundCancelled;                       // 그 가운데 뒤에서 만들던 것 (ReactionRequest.Background — 그 자리 생성의 시간 초과는 세지 않는다)
        public int Prepared;
        // 잡아 둘 호출 (요청, 몇 번째) — 처음 true 인 호출 하나를 Release 까지 잡아 두고 Held 로 알린다. 시험이 '그 생성이 도는 중'을 Started 수나 시간으로 짐작하지 않고 이 신호로 본다
        public Func<ReactionRequest, int, bool> HoldWhen;
        public readonly ManualResetEventSlim Held = new ManualResetEventSlim(false);
        public readonly TaskCompletionSource<bool> Release = new TaskCompletionSource<bool>();
        private readonly List<string> order = new List<string>();
        private readonly List<ReactionRequest> requests = new List<ReactionRequest>();

        // 생성을 시작한 요청들 (시작한 차례대로)
        public List<ReactionRequest> RequestsSnapshot()
        {
            lock (order)
            {
                return new List<ReactionRequest>(requests);
            }
        }

        public bool IsReady
        {
            get { return Ready; }
        }

        public List<string> OrderSnapshot()
        {
            lock (order)
            {
                return new List<string>(order);
            }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            Ready = true;
            return Task.FromResult(true);
        }

        public void Unload()
        {
            Ready = false;
        }

        public Task PrepareAsync(int relicId, CancellationToken ct)
        {
            Interlocked.Increment(ref Prepared);
            return Task.FromResult(true);
        }

        public async Task<ReactionResult> GenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            // 차례를 먼저 적고 Started 를 올린다 — Started 를 보고 OrderSnapshot 을 읽는 시험이 그 틈에 적히지 않은 차례를 보지 않게 (CodeRabbit 리뷰)
            int n;
            lock (order)
            {
                order.Add(request.RelicId + ":" + request.Input);
                requests.Add(request);
                n = Interlocked.Increment(ref Started);
                if (!request.Background)
                {
                    Interlocked.Increment(ref LiveStarted);
                }
            }
            Func<ReactionRequest, int, bool> holdWhen = HoldWhen;
            if (holdWhen != null && holdWhen(request, n) && Interlocked.CompareExchange(ref HoldWhen, null, holdWhen) == holdWhen)
            {
                Held.Set();
                await Release.Task;
            }
            ReactionResult immediate = ResultFor != null ? ResultFor(request) : null;
            if (immediate != null)
            {
                return immediate;
            }
            Interlocked.Increment(ref Running);
            try
            {
                TaskCompletionSource<bool> gate = Interlocked.Exchange(ref Gate, null);
                if (gate != null)
                {
                    await Task.WhenAny(gate.Task, Task.Delay(Timeout.Infinite, ct));
                    ct.ThrowIfCancellationRequested();
                }
                int delay = Volatile.Read(ref DelayMs);
                if (delay > 0)
                {
                    await Task.Delay(delay, ct);
                }
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref Cancelled);
                if (request.Background)
                {
                    Interlocked.Increment(ref BackgroundCancelled);
                }
                return ReactionResult.Failed(request.RequestId, FailReason.Cancelled, ReactionSource.Slm);
            }
            finally
            {
                Interlocked.Decrement(ref Running);
            }
            string line = LineFor != null ? LineFor(n) : DistinctLine(n);
            if (line == null)
            {
                return ReactionResult.Failed(request.RequestId, FailReason.InvalidOutput, ReactionSource.Slm, "시험: 늘 걸림");
            }
            return ReactionResult.Success(request.RequestId, request.Candidates[0].ActionId, NpcTargets.Player, line, ReactionSource.Slm);
        }

        // 서로 90% 아래로 겹치는 대사: 같은 글자 여섯 (가·까·나·다…)
        private static string DistinctLine(int n)
        {
            int i = n % (19 * 21);
            return new string((char)(0xAC00 + (i % 19) * 588 + (i / 19) * 28), 6) + "!";
        }
    }

    private sealed class ProgressRecorder : IProgress<NpcPrefetchProgress>
    {
        private readonly List<int> readies = new List<int>();

        public void Report(NpcPrefetchProgress value)
        {
            lock (readies)
            {
                readies.Add(value.Ready);
            }
        }

        public List<int> Readies()
        {
            lock (readies)
            {
                return new List<int>(readies);
            }
        }
    }

    // 미리 만든 대사 파일: 날 수 칸, 상태별 열쇠, 파일에 쓰고 읽기, 꺼낼 때 다시 검사, 쓴 만큼 다시 만들기
    private static void CheckLineStore(NpcOutputValidator validator, PromptAssembler assembler, RuleBasedReactionGenerator rule, NpcContextBuilder builder)
    {
        Console.WriteLine("=== 미리 만든 대사 파일(앱을 다시 켜도 쓰기)·쓴 만큼 다시 만들기 ===");

        // 1) 날 수 칸: 견본의 마지막 관리 날 수와 같은 숫자 + '일'만 칸으로
        var nineDays = new SlotValues { CareDays = 9 };
        Check(NpcLineSlots.Slotify("9일 만에 닦아 줘서 고마워!", nineDays) == "{날수}일 만에 닦아 줘서 고마워!"
                && NpcLineSlots.Slotify("마지막 관리가 9일 전이었어. 닦아 줄래?", nineDays) == "마지막 관리가 {날수}일 전이었어. 닦아 줄래?",
                "마지막 관리 날 수(견본 9일)는 {날수} 칸으로");
        Check(NpcLineSlots.Fill("{날수}일 만이야, 고마워!", new SlotValues { CareDays = 12 }) == "12일 만이야, 고마워!"
                && NpcLineSlots.Fill("{날수}일 만이야!", new SlotValues()) == null && NpcLineSlots.SlotNames("{날수}일") == "날수",
                "날 수 칸에 실제 날 수를 넣고, 넣을 값이 없으면 못 씀");
        Check(NpcLineSlots.Slotify("3일 전에도 왔지?", nineDays) == null && NpcLineSlots.Slotify("일주일 만이야!", nineDays) == null
                && NpcLineSlots.Slotify("사흘 만이야!", nineDays) == null && NpcLineSlots.Slotify("9일 만이야!", new SlotValues()) == null
                && NpcLineSlots.Slotify("오랜만이야, 고마워!", nineDays) == "오랜만이야, 고마워!"
                // 만남의 간격은 관리 날 수가 아니다 (CodeRabbit 리뷰)
                && NpcLineSlots.Slotify("9일 만에 다시 만나서 기뻐!", nineDays) == null && NpcLineSlots.Slotify("9일 만이야, 고마워!", nineDays) == null,
                "견본과 다른 날 수·'일주일'·한글 날 수·날 수 사실이 없는 장면의 날 수는 보관하지 않고, 날 수가 없는 말은 그대로");

        // 2) 열쇠: 정화는 상태(관리 결과)마다 하나이고 날 수는 넣지 않는다 — 이번 정화 때 만들어 두면 다음 정화(날 수 모름)가 같은 열쇠로 찾는다
        ReactionRequest faded9 = builder.Build(Owner(8, NpcInputs.Care, "FADED", 9)).Request;
        ReactionRequest faded12 = builder.Build(Owner(8, NpcInputs.Care, "FADED", 12)).Request;
        NpcContextInput resealedCare = Owner(8, NpcInputs.Care, "RESEALED", 16);
        resealedCare.ClarityAfterCare = "FADED";   // 보통 난이도로 한 판: 재봉인 → 흐려짐 (정산 결과 응답의 clarity)
        ReactionRequest resealed16 = builder.Build(resealedCare).Request;
        ReactionRequest clear2 = builder.Build(Owner(8, NpcInputs.Care, "CLEAR", 2)).Request;
        Check(NpcLineCache.TemplateKeyOf(faded9) == NpcLineCache.TemplateKeyOf(faded12) && NpcLineCache.KeyOf(faded9) != NpcLineCache.KeyOf(faded12),
                "흐려진 뒤 정화: 9일·12일이어도 칸 있는 대사의 열쇠는 같음 (서버 값에 달린 기존 열쇠는 다름)");
        Check(NpcLineCache.TemplateKeyOf(faded9) != NpcLineCache.TemplateKeyOf(resealed16) && NpcLineCache.TemplateKeyOf(faded9) != NpcLineCache.TemplateKeyOf(clear2),
                "선명·흐려짐·재봉인은 열쇠가 다름 (무슨 말을 할지가 다르다)");
        List<ReactionRequest> careTemplates = builder.PrefetchTemplates(Owner(8, NpcInputs.Tap, "CLEAR", 2)).Where(r => r.Input == NpcInputs.Care).ToList();
        string careResults = string.Join(",", careTemplates.Select(r => r.FindFact(NpcFactKeys.CareResult)).ToArray());
        Check(careResults == "선명→선명,흐려짐→선명,재봉인→흐려짐", "정화 견본은 다음 정화 때의 상태를 몰라 세 상태 모두, 관리 뒤는 보통 난이도 한 칸 ← " + careResults);
        Check(careTemplates.Select(r => NpcLineCache.TemplateKeyOf(r)).SequenceEqual(new[] { clear2, faded12, resealed16 }.Select(r => NpcLineCache.TemplateKeyOf(r))),
                "정화 견본의 열쇠가 다음 정화(2일·12일·16일 뒤) 요청의 열쇠와 같음");
        // 지금 재봉인이면 한 판 뒤 흐려짐(마지막 정화 오늘)이 되고, 이어서 마저 닦는 정화가 곧 온다 — 그 견본도 만들고, 그 정화의 열쇠와 같다
        List<ReactionRequest> resealedTemplates = builder.PrefetchTemplates(Owner(8, NpcInputs.Tap, "RESEALED", 16)).Where(r => r.Input == NpcInputs.Care).ToList();
        NpcContextInput finishCare = Owner(8, NpcInputs.Care, "FADED", 0);
        finishCare.ClarityAfterCare = "CLEAR";
        ReactionRequest finish0 = builder.Build(finishCare).Request;
        Check(string.Join(",", resealedTemplates.Select(r => r.FindFact(NpcFactKeys.CareResult)).ToArray()) == "선명→선명,흐려짐→선명,재봉인→흐려짐,흐려짐→선명"
                && NpcLineCache.TemplateKeyOf(resealedTemplates[3]) == NpcLineCache.TemplateKeyOf(finish0)
                && NpcLineCache.TemplateKeyOf(resealedTemplates[3]) != NpcLineCache.TemplateKeyOf(faded12),
                "지금 재봉인이면 마저 닦는 정화(최근 흐려짐 → 선명) 견본도 만들고, 그 열쇠는 오래 흐려진 정화와 다름");
        Check(builder.PrefetchTemplates(Owner(8, NpcInputs.Tap, "FADED", 2)).Count(r => r.Input == NpcInputs.Care) == 4
                && builder.PrefetchTemplates(Owner(8, NpcInputs.Tap, "FADED", 9)).Count(r => r.Input == NpcInputs.Care) == 3,
                "한 칸 올라 흐려짐(2일 전 관리)이면 마저 닦는 견본까지 넷, 오래 흐려짐(9일)은 셋");

        // 3) 파일 모양: 칸 있는 대사와 최근 대사를 쓰고 되읽는다. 버전이 다르면 칸 있는 대사는 버린다
        string careAction = faded9.Candidates[0].ActionId;
        var cache = new NpcLineCache();
        Check(cache.AddTemplate(faded9, ReactionResult.Success("r", careAction, NpcTargets.Player, "9일 만에 닦아 줘서\t고마워! \\o/", ReactionSource.Slm, "메모")), "보관함에 넣음");
        var recent = new Dictionary<string, List<string>> { { "8:care", new List<string> { "개운해, 고마워!", "줄\n바꿈" } } };
        string text = NpcLineStoreFormat.Write("v1", cache.ExportTemplates(), recent);
        List<NpcLineCache.StoredTemplate> read;
        Dictionary<string, List<string>> readRecent;
        bool matched;
        Check(NpcLineStoreFormat.TryRead(text, "v1", out read, out readRecent, out matched) && matched && read.Count == 1
                && read[0].Result.Line == "{날수}일 만에 닦아 줘서\t고마워! \\o/" && read[0].Result.Note == "메모" && read[0].Result.ActionId == careAction
                && read[0].Key == NpcLineCache.TemplateKeyOf(faded9) && readRecent["8:care"].SequenceEqual(new[] { "개운해, 고마워!", "줄\n바꿈" }),
                "칸 있는 대사·최근 대사를 글로 쓰고 그대로 되읽음 (탭·줄바꿈·역슬래시 포함)");
        Check(new NpcLineCache().ImportTemplates(read) == 1 && new NpcLineCache { Now = () => DateTime.UtcNow.AddDays(31) }.ImportTemplates(read) == 0,
                "읽은 대사를 보관함에 넣음, 30일(TemplateMaxAge)이 지난 것은 넣지 않음");
        Check(NpcLineStoreFormat.TryRead(text, "v2", out read, out readRecent, out matched) && !matched && read.Count == 0 && readRecent.Count == 1,
                "버전이 다르면 칸 있는 대사는 버리고 최근 대사만 되살림");
        Check(!NpcLineStoreFormat.TryRead("엉뚱한 글", "v1", out read, out readRecent, out matched) && !NpcLineStoreFormat.TryRead(null, "v1", out read, out readRecent, out matched),
                "머리 줄이 없는 글은 읽지 않음");
        Check(NpcLineStoreFormat.VersionOf("personas-3", null, "forbidden-29") == NpcLineStoreFormat.VersionOf("personas-3", "", "forbidden-29")
                && NpcLineStoreFormat.VersionOf("a+b", "c") != NpcLineStoreFormat.VersionOf("a", "b+c") && NpcLineStoreFormat.VersionOf("a", "b") == NpcLineStoreFormat.VersionOf("a", "b"),
                "버전 글: 같은 값이면 같고, 칸의 경계가 다르면 다름 (CodeRabbit 리뷰)");

        // 4) 파일 저장소: 임시 파일에 다 쓴 뒤 바꿔 넣는다. 바꿔 넣는 사이에 꺼져 원래 파일이 없으면 임시 파일을 읽는다
        string dir = Path.Combine(Path.GetTempPath(), "jamkkaebi_verify_" + Guid.NewGuid().ToString("N"));
        var fileStore = new NpcLineFileStore(Path.Combine(dir, "npc_lines.txt"));
        Check(fileStore.Read() == null, "파일이 없으면 null");
        fileStore.Write("하나");
        fileStore.Write("둘");
        Check(fileStore.Read() == "둘" && !File.Exists(fileStore.Path + ".tmp"), "덮어쓰고 임시 파일은 남지 않음 (폴더가 없으면 만든다)");
        File.Delete(fileStore.Path);
        File.WriteAllText(fileStore.Path + ".tmp", "셋", new UTF8Encoding(false));
        Check(fileStore.Read() == "셋", "원래 파일이 없으면 임시 파일을 읽음");
        // 임시 파일이 유일한 저장본일 때 다음 쓰기는 그것을 먼저 원래 파일로 올린 뒤 쓴다 (덮어쓰다 실패해도 잃지 않게, CodeRabbit 리뷰)
        fileStore.Write("넷");
        Check(fileStore.Read() == "넷" && File.Exists(fileStore.Path) && !File.Exists(fileStore.Path + ".tmp"), "임시 파일만 남은 뒤에도 새로 쓰고 원래 파일로 바꿔 넣음");
        Directory.Delete(dir, true);

        // 5) 요청 관리자: 한 판에서 만든 대사를 남기고, 다음 판(새 관리자)이 읽어 모델 없이 바로 쓴다
        var memory = new MemoryLineStore();
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var first = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        Check(!first.RefillAfterUse && first.LoadStore(memory, "v1") == 0, "쓴 만큼 다시 만들기는 기본으로 꺼져 있고, 처음에는 파일이 비어 0개 읽음");
        backend.Replies.Enqueue(Out(careAction, "player", "오랜만에 닦아 줘서 개운해, 고마워!"));
        first.PrefetchTemplate(faded9, 1);
        Check(first.PrefetchCompletion.Wait(5000) && first.Cache.TemplateCount(faded9) == 1, "흐려진 뒤 정화 대사를 미리 만듦 ← " + first.Cache.TemplateCount(faded9));
        Check(first.SaveStore() && memory.Text != null && memory.Text.StartsWith(NpcLineStoreFormat.Header, StringComparison.Ordinal), "저장소에 씀");
        var backend2 = new FakeBackend { Reply = Out(careAction, "player", "개운해, 정말 고마워!") };
        var slm2 = new SlmReactionGenerator(backend2, assembler, validator);
        slm2.LoadAsync(CancellationToken.None).Wait();
        var second = new NpcRequestManager(slm2, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        Check(second.LoadStore(memory, "v1") == 1, "다음 판이 파일에서 1개 읽음");
        NpcResponse next = Ask(second, faded12);
        Check(next.Note == NpcRequestManager.PrefetchedNote && backend2.Calls == 0 && next.Reaction.Line == "오랜만에 닦아 줘서 개운해, 고마워!",
                "다음 판의 정화(12일 뒤)가 모델 없이 파일의 대사를 바로 씀 ← " + next.Note + " / " + (next.Reaction != null ? next.Reaction.Line : null));
        Check(new NpcRequestManager(slm2, rule).LoadStore(new MemoryLineStore(memory.Text), "v2") == 0, "버전(콘텐츠·모델)이 바뀌면 파일의 대사를 쓰지 않음");

        // 6) 꺼낼 때 지금 규칙으로 다시 검사: 규칙이 바뀌기 전에 남긴 대사(지금은 금칙어 '화면')는 쓰지 않고 버린다
        //    세기(로딩 화면 진행률)도 같은 기준이다 — 다시 검사를 보지 않고 세어 '다 참'(AllReady)으로 끝났는데 다음 요청이 빗나갔다 (2026-12-09 CodeRabbit 리뷰)
        var staleCount = new NpcRequestManager(slm2, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        staleCount.Cache.AddTemplate(faded9, ReactionResult.Success("old", careAction, NpcTargets.Player, "화면 너머로 닦아 줘서 고마워!", ReactionSource.Slm, null));
        Check(staleCount.Cache.TemplateCount(faded9) == 1, "전제: 지금 규칙에 걸리는 대사가 보관함에 있음");
        NpcPrefetchProgress staleProgress = staleCount.PrefetchProgressOf(new[] { faded12 });
        Check(staleProgress.Ready == 0 && !staleProgress.AllReady && staleCount.Cache.TemplateCount(faded12) == 1,
                "진행률은 다시 검사에 걸리는 대사를 세지 않음 (지우지는 않는다 — 칸이 차면 어느 변형도 못 쓰는 것부터 비운다) ← " + staleProgress + ", 남은 대사 " + staleCount.Cache.TemplateCount(faded12));
        staleCount.Cache.AddTemplate(faded9, ReactionResult.Success("ok", careAction, NpcTargets.Player, "오랜만에 닦아 줘서 개운해, 고마워!", ReactionSource.Slm, null));
        Check(staleCount.PrefetchProgressOf(new[] { faded12 }).Ready == 1 && staleCount.Cache.UsableTemplateCount(faded12, int.MaxValue) == 1 && staleCount.Cache.TemplateCount(faded12) == 2,
                "지금 규칙을 지키는 대사는 세고, 세어도 꺼내지 않음");
        var stale = new NpcRequestManager(slm2, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        stale.Cache.AddTemplate(faded9, ReactionResult.Success("old", careAction, NpcTargets.Player, "화면 너머로 닦아 줘서 고마워!", ReactionSource.Slm, null));
        int callsBefore = backend2.Calls;
        NpcResponse rechecked = Ask(stale, faded12);
        Check(rechecked.Note != NpcRequestManager.PrefetchedNote && backend2.Calls == callsBefore + 1 && stale.Cache.UsableTemplateCount(faded12, int.MaxValue) == 0,
                "지금 규칙에 걸리는 남은 대사는 꺼내지 않고 새로 만듦 ← " + rechecked.Note);
        // 흐려진 안부: 코드가 붙인 앞 문장("마지막 관리가 9일 전이었어.")도 날 수 칸으로 남고, 다시 검사해도 앞 문장이 두 번 붙지 않는다
        ReactionRequest askFaded9 = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        ReactionRequest askFaded12 = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 12)).Request;
        var askCache = new NpcLineCache { Recheck = slm2.Recheck };
        Check(askCache.AddTemplate(askFaded9, ReactionResult.Success("a", NpcActions.AnswerStatus, NpcTargets.Player, "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?",
                ReactionSource.Slm, null)), "흐려진 안부(앞 문장에 9일)도 날 수 칸으로 보관");
        ReactionResult askTaken = askCache.TryTakeTemplate(askFaded12, null);
        string askLine = askTaken != null ? askTaken.Line : "(없음)";
        // 다시 검사하면 검사기가 이 요청의 앞 문장(LinePrefix: "마지막 관리가 12일 전이었어." 또는 "몸이 많이 흐려졌어." 따위)을 새로 붙인다
        List<string> askPrefixes = PromptAssembler.AskPrefixes(askFaded12);
        Check(askTaken != null && !askLine.Contains("9일") && PromptAssembler.StripAskPrefix(askLine, askPrefixes) == "시간 되면 닦아 줄래?" && askLine != "시간 되면 닦아 줄래?"
                && askPrefixes.Count(prefix => askLine.Contains(prefix)) == 1,
                "12일 뒤 안부: 9일이 남지 않고, 다시 검사해도 앞 문장이 하나만 붙음 ← " + askLine);
        Check(NpcLineSlots.Fill("마지막 관리가 {날수}일 전이었어. 시간 되면 닦아 줄래?", SlotValues.FromRequest(askFaded12)) == "마지막 관리가 12일 전이었어. 시간 되면 닦아 줄래?",
                "앞 문장의 날 수 칸은 요청의 마지막 관리 날 수(12일)로 채움");

        // 7) 쓴 만큼 다시 만들기: 정화 대사 1개를 쓰면 뒤에서 1개만, 탭 인사는 2개까지 채운다. 보관함이 비어 그 자리에서 만들었어도 다음 번 것을 채운다
        var refillBackend = new FakeBackend();
        var refillSlm = new SlmReactionGenerator(refillBackend, assembler, validator);
        refillSlm.LoadAsync(CancellationToken.None).Wait();
        var refill = new NpcRequestManager(refillSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true, PrefetchIdleDelay = TimeSpan.Zero, RefillTarget = LegacyRefillTarget };
        refillBackend.Replies.Enqueue(Out(careAction, "player", "오랜만에 닦아 줘서 개운해, 고마워!"));
        refill.PrefetchTemplate(faded9, 1);
        Check(refill.PrefetchCompletion.Wait(5000) && refill.Cache.TemplateCount(faded9) == 1, "정화 대사 1개를 미리 만듦");
        refillBackend.Replies.Enqueue(Out(careAction, "player", "드디어 몸이 맑아졌어, 고마워!"));
        int beforeUse = refillBackend.Calls;
        NpcResponse used = Ask(refill, faded12);
        // 모델 호출 수는 여기서 보지 않는다 — 요청이 끝나면 다시 만들기가 곧바로 모델을 부를 수 있다 (CodeRabbit 리뷰). 아래에서 다시 만들기가 끝난 뒤 1번인지 본다
        Check(used.Note == NpcRequestManager.PrefetchedNote, "정화 때는 만들어 둔 대사를 바로 씀");
        Check(refill.PrefetchCompletion.Wait(5000) && refill.Cache.TemplateCount(faded12) == 1 && refillBackend.Calls == beforeUse + 1,
                "쓴 1개만큼 뒤에서 1개를 다시 만듦 ← 보관 " + refill.Cache.TemplateCount(faded12) + "개, 모델 " + (refillBackend.Calls - beforeUse) + "번");
        NpcResponse nextCare = Ask(refill, faded9);
        Check(nextCare.Note == NpcRequestManager.PrefetchedNote && nextCare.Reaction.Line == "드디어 몸이 맑아졌어, 고마워!", "다음 정화는 뒤에서 만든 대사를 씀 ← " + nextCare.Reaction.Line);
        refill.PrefetchCompletion.Wait(5000);
        string clearAction = clear2.Candidates[0].ActionId;
        refillBackend.Replies.Enqueue(Out(clearAction, "player", "개운해, 고마워!"));
        refillBackend.Replies.Enqueue(Out(clearAction, "player", "몸이 가벼워, 고마워!"));
        refillBackend.Replies.Enqueue(Out(clearAction, "player", "무늬가 또렷해졌어, 고마워!"));
        int beforeLive = refillBackend.Calls;
        NpcResponse live = Ask(refill, clear2);
        // 빗나간 상황은 채운 것보다 빨리 쓰인다 — 채울 수(정화 1)보다 하나 더 (2026-11-23 적중 개선)
        Check(live.Note != NpcRequestManager.PrefetchedNote && refill.PrefetchCompletion.Wait(5000) && refill.Cache.TemplateCount(clear2) == 2
                && refillBackend.Calls == beforeLive + 3, "보관함이 비어 그 자리에서 만들었으면 다음 정화 것을 하나 더(2개) 만들어 둠 ← " + refill.Cache.TemplateCount(clear2)
                + "개, 모델 " + (refillBackend.Calls - beforeLive) + "번");
        var refillDefaults = new NpcRequestManager(refillSlm, rule);
        // 2026-12-08 모든 상황 8 → 2026-12-10 자주 누르는 것만큼: 안부 8 · 탭 인사 5 · 손님 4 · 관리 감사 2
        Check(refillDefaults.RefillTarget(Tap(8)) == NpcRequestManager.TapTarget && refillDefaults.RefillTarget(Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall)) == NpcRequestManager.VisitTarget
                && refillDefaults.RefillTarget(faded9) == NpcRequestManager.CareTarget && refillDefaults.RefillTarget(builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request) == 8
                && NpcRequestManager.TapTarget > NpcRequestManager.VisitTarget && NpcRequestManager.VisitTarget > NpcRequestManager.CareTarget,
                "기본 채울 수: 자주 누르는 것만큼 — 안부 묻기 보관함 한도(8) > 탭 인사 > 손님 > 관리 감사 (2026-12-10)");
        refillDefaults.Cache.MaxPerKey = 3;
        Check(refillDefaults.RefillTarget(Tap(8)) == 3 && refillDefaults.RefillTarget(builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request) == 3,
                "보관함 한도를 바꾸면 채울 수도 따라감 (한도를 넘지 않음)");
        Check(refill.Store == null && !refill.SaveStore(), "저장소를 붙이지 않았으면 쓰지 않음");

        // 리뷰 반영 (2026-11-18)
        // ① 읽는 사이에 저장이 끼어도 파일을 빈 보관함으로 덮어쓰지 않는다 — 다 읽고 넣은 뒤에 저장소를 붙인다
        var racing = new NpcRequestManager(slm2, rule);
        var racingStore = new MemoryLineStore(memory.Text);
        string beforeLoad = racingStore.Text;
        racingStore.OnRead = () => Check(!racing.SaveStore(), "읽는 사이에는 저장소가 아직 붙지 않아 저장하지 않음");
        Check(racing.LoadStore(racingStore, "v1") >= 0 && racingStore.Text == beforeLoad && racing.Store == racingStore, "읽는 사이의 저장이 파일을 덮어쓰지 않고, 다 읽은 뒤 저장소가 붙음");
        // ② 미리 만든 대사를 쓰지 않으면(UsePrefetched=false) 쓴 만큼 다시 만들지도 않는다
        var noUse = new NpcRequestManager(refillSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true, UsePrefetched = false };
        refillBackend.Reply = Out(clearAction, "player", "몸이 개운해서 좋아, 고마워!");
        int beforeNoUse = refillBackend.Calls;
        Ask(noUse, clear2);
        Check(noUse.PrefetchCompletion.Wait(5000) && refillBackend.Calls == beforeNoUse + 1 && noUse.Cache.TemplateCount(clear2) == 0,
                "UsePrefetched 를 끄면 다시 만들지 않음 (모델은 요청 한 번만) ← 모델 " + (refillBackend.Calls - beforeNoUse) + "번");
        // ③ 넣지 않는 줄(지난 것)은 빈 칸을 남기지 않는다
        var aged = new NpcLineCache { Now = () => DateTime.UtcNow.AddDays(31) };
        NpcLineStoreFormat.TryRead(text, "v1", out read, out readRecent, out matched);
        Check(aged.ImportTemplates(read) == 0 && aged.BucketCount == 0, "넣지 않은 줄은 보관함 칸도 만들지 않음 ← " + aged.BucketCount);
        // ④ '보름달'은 정해진 날 수가 아니다
        Check(NpcLineSlots.Slotify("보름달처럼 반짝여, 고마워!", nineDays) == "보름달처럼 반짝여, 고마워!" && NpcLineSlots.Slotify("보름 만이야!", nineDays) == null,
                "'보름달'은 보관하고 '보름 만'은 보관하지 않음");

        // CodeRabbit 리뷰: 쓸 수 있는 대사만 세고, 꽉 찬 칸은 이 요청에 못 쓰는 것을 비워 새로 넣는다
        Func<string, ReactionRequest> tapWith = nick =>
        {
            ReactionRequest r = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
            r.Situation = "주인이 낮에 찾아왔다.";
            r.Facts.Add(new Fact(NpcFactKeys.TimeOfDay, "낮"));
            if (nick != null)
            {
                r.Nickname = nick;
                r.Intimacy = NpcAddress.NicknameLevel;
            }
            return r;
        };
        ReactionRequest shortNick = tapWith("도윤");
        ReactionRequest longNick = tapWith("가나다라마바사아자차카타파하가나다라마바사");
        var usableCache = new NpcLineCache { MaxPerKey = 2 };
        usableCache.AddTemplate(shortNick, ReactionResult.Success("u1", "greet", NpcTargets.Player, "도윤, 어서 와 줘서 고마워!", ReactionSource.Slm, null));
        usableCache.AddTemplate(shortNick, ReactionResult.Success("u2", "greet", NpcTargets.Player, "도윤, 낮에 와서 반가워!", ReactionSource.Slm, null));
        Check(usableCache.TemplateCount(longNick) == 2 && usableCache.UsableTemplateCount(longNick, 20) == 0 && usableCache.UsableTemplateCount(shortNick, 20) == 2,
                "긴 닉네임을 넣으면 길이를 넘는 대사는 그 요청이 쓸 수 있는 수로 세지 않음");
        Check(usableCache.AddTemplate(longNick, ReactionResult.Success("u3", "greet", NpcTargets.Player, "왔구나, 순찰 중이었어!", ReactionSource.Slm, null), 20)
                && usableCache.TemplateCount(longNick) == 2 && usableCache.UsableTemplateCount(longNick, 20) == 1 && usableCache.UsableTemplateCount(shortNick, 20) == 2,
                "꽉 찬 칸에 이 요청이 못 쓰는 가장 오래된 것을 비우고 넣음 (짧은 닉네임은 남은 것과 새것을 그대로 씀)");
        Check(!usableCache.AddTemplate(shortNick, ReactionResult.Success("u4", "greet", NpcTargets.Player, "드디어 왔구나, 기다렸어!", ReactionSource.Slm, null), 20),
                "쓸 수 있는 대사로 꽉 찼으면 넣지 않음");
        var longBackend = new FakeBackend();
        var longSlm = new SlmReactionGenerator(longBackend, assembler, validator);
        longSlm.LoadAsync(CancellationToken.None).Wait();
        var longManager = new NpcRequestManager(longSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true, PrefetchIdleDelay = TimeSpan.Zero, RefillTarget = LegacyRefillTarget };
        longManager.Cache.AddTemplate(shortNick, ReactionResult.Success("l1", "greet", NpcTargets.Player, "도윤, 어서 와 줘서 고마워!", ReactionSource.Slm, null));
        longManager.Cache.AddTemplate(shortNick, ReactionResult.Success("l2", "greet", NpcTargets.Player, "도윤, 낮에 와서 반가워!", ReactionSource.Slm, null));
        // 관리자의 탭 길이 한도(여유 포함)를 넘는 닉네임 — 보관한 두 대사 모두 칸을 채우면 한도를 넘는다 (CodeRabbit 리뷰: 시험이 정말 길이 때문에 빗나가게)
        int maxLen = longSlm.MaxLineLength(NpcInputs.Tap);
        longNick = tapWith(new string('가', maxLen));
        Check(longManager.Cache.TemplateCount(longNick) == 2 && longManager.Cache.UsableTemplateCount(longNick, maxLen) == 0,
                "요청 전: 보관한 대사 2개 모두 긴 닉네임을 넣으면 한도(" + maxLen + "자)를 넘어 쓸 수 있는 대사가 0개");
        longBackend.Replies.Enqueue(Out("greet", "player", "왔구나, 순찰 중이었어!"));
        longBackend.Replies.Enqueue(Out("greet", "player", "드디어 왔구나, 기다렸어!"));
        longBackend.Replies.Enqueue(Out("greet", "player", "어서 와, 갓 끈 고쳐 맸어!"));
        longBackend.Replies.Enqueue(Out("greet", "player", "안녕, 오늘도 순찰 끝냈어!"));
        int beforeLong = longBackend.Calls;
        NpcResponse longLive = Ask(longManager, longNick);
        Check(longLive.Note != NpcRequestManager.PrefetchedNote && longManager.PrefetchCompletion.Wait(5000) && longManager.Cache.UsableTemplateCount(longNick, maxLen) == 3
                && longBackend.Calls == beforeLong + 4,
                "긴 닉네임 요청이 빗나가면 그 요청이 쓸 수 있는 대사를 탭 목표(2개)보다 하나 더(3개, 못 쓰는 것을 비우고) 만듦 ← 쓸 수 있는 " + longManager.Cache.UsableTemplateCount(longNick, maxLen)
                + "개, 모델 " + (longBackend.Calls - beforeLong) + "번");

        // CodeRabbit 리뷰: 버리는 관리자는 저장소를 닫는다 — 닫은 뒤에는 다시 만들기·저장이 같은 파일에 쓰지 않는다
        var closingStore = new MemoryLineStore();
        var closing = new NpcRequestManager(refillSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true };
        closing.LoadStore(closingStore, "v1");
        closing.CloseStore(true, TimeSpan.FromSeconds(5));
        string closedText = closingStore.Text;
        refillBackend.Reply = Out(clearAction, "player", "몸이 개운하고 가벼워, 고마워!");
        int beforeClosedAsk = refillBackend.Calls;
        Ask(closing, clear2);
        closing.PrefetchCompletion.Wait(5000);
        Thread.Sleep(200); // 뒤에서 하는 저장(SaveSoon)이 돌 틈
        Check(closedText != null && closing.Store == null && !closing.SaveStore() && closingStore.Text == closedText,
                "닫을 때 한 번 쓰고 떼어, 그 뒤의 요청·다시 만들기는 같은 파일에 쓰지 않음");
        Check(refillBackend.Calls == beforeClosedAsk + 1 && closing.Cache.TemplateCount(clear2) == 0,
                "닫은 뒤의 요청은 다시 만들기를 줄에 넣지 않음 (모델은 그 요청 한 번만, CodeRabbit 리뷰) ← 모델 " + (refillBackend.Calls - beforeClosedAsk) + "번");

        // 2026-11-19: 관리한 쪽은 늘 플레이어, 실화를 들려준 쪽은 늘 도깨비
        Check(NpcLineChecks.NormalizeSpeech("개운하게 도깨비가 관리해줘서 고마워", "반말", "밤바다") == "개운하게 관리해줘서 고마워"
                && NpcLineChecks.NormalizeSpeech("내가 닦아 줘서 고마워!", "반말", "밤바다") == "닦아 줘서 고마워!"
                && NpcLineChecks.NormalizeSpeech("내 몸을 닦아줘서 고마워", "반말", "밤바다") == "내 몸을 닦아줘서 고마워"
                && NpcLineChecks.NormalizeSpeech("도깨비가 사는 곳이야", "반말", "밤바다") == "도깨비가 사는 곳이야",
                "도깨비(자기)를 관리한 쪽으로 쓴 주어는 지우고, '내 몸을'·관리와 상관없는 '도깨비가'는 그대로");
        Check(NpcLineChecks.NormalizeSpeech("자개 반짝임 얘기해줘서 고마워", "반말", "밤바다") == "자개 반짝임 얘기 들어줘서 고마워"
                && NpcLineChecks.NormalizeSpeech("암행어사 이야기해 줘서 기뻐", "반말", "밤바다") == "암행어사 이야기 들어 줘서 기뻐"
                && NpcLineChecks.NormalizeSpeech("옛날 이야기를 들려줘서 고마워", "반말", "밤바다") == "옛날 이야기를 들어줘서 고마워",
                "플레이어가 이야기한 것처럼 말한 '얘기해줘서·들려줘서'는 '들어줘서'로");
        Check(NpcLineChecks.NormalizeSpeech("내가 이야기를 들려줬잖아.", "반말", "밤바다") == "내가 이야기를 들려줬잖아."
                && NpcLineChecks.NormalizeSpeech("난 옛날 이야기를 들려줘서 좋았어.", "반말", "밤바다") == "난 옛날 이야기를 들려줘서 좋았어.",
                "도깨비가 들려준 것을 자기 입으로 말한 것은 그대로 (CodeRabbit 리뷰)");
        Check(NpcLineChecks.NormalizeSpeech("개운하게,\n덕분에 기분이 좋아!", "반말", "밤바다").Contains("\n"),
                "첫 낱말 뒤 쉼표를 지울 때도 줄바꿈은 남겨 줄바꿈 검사가 거르게 함 (CodeRabbit 리뷰)");
        Check(NpcLineChecks.FixRecallFragment("기억나는 건 함께 웃었던 일") == "기억나는 건 함께 웃었던 일이야."
                && NpcLineChecks.FixRecallFragment("기억나, 자개 자랑했던 일") == "자개 자랑했던 일이 기억나.",
                "'기억나'는 낱말이 끝날 때만 떼고, '기억나는 건'으로 시작한 말은 '…던 일이야.'로 (CodeRabbit 리뷰)");

        // 2026-11-19: 지난 대화에서 자기 것을 '내' 없이 말하고 "~던 일"로 끝낸 대사를 고친다
        var barePersona = new List<string> { "자개", "옻칠", "몸", "무늬", "반짝임", "빛", "모습" };
        Check(NpcLineChecks.FixRecallFragment(NpcLineChecks.FixBareOwnThing("기억난다, 자개 공들여 만들었다고 자랑했던 일", barePersona)) == "내 자개 공들여 만들었다고 자랑했던 일이 기억나."
                && NpcLineChecks.FixBareOwnThing("빛이 공들여 다듬은 무늬에 비쳐", barePersona) == "빛이 공들여 다듬은 내 무늬에 비쳐"
                && NpcLineChecks.FixBareOwnThing("내 자개는 공들였어. 무늬도 정성껏 새겼지.", barePersona) == "내 자개는 공들였어. 무늬도 정성껏 새겼지."
                && NpcLineChecks.FixBareOwnThing("자개 반짝이는 거 좋아했지?", barePersona) == "자개 반짝이는 거 좋아했지?",
                "솜씨를 말할 때 '내' 없는 자기 것 앞에 하나만 '내'를 붙이고(빛·반짝임은 빼고), '~던 일'은 '~던 일이 기억나.'로");

        // ---- PR #22 Minor 리뷰 반영 ----
        // {날수}는 마지막 관리를 말하는 꼴에서만 — 방문 날 수가 견본 관리 날 수와 같아도 칸으로 만들지 않는다
        Check(NpcLineSlots.Slotify("9일 전에도 왔지?", nineDays) == null && NpcLineSlots.Slotify("관리받은 지 9일이 지났어. 닦아 줄래?", nineDays) == "관리받은 지 {날수}일이 지났어. 닦아 줄래?"
                && NpcLineSlots.Slotify("9일 만에 닦아 줘서 고마워!", nineDays) == "{날수}일 만에 닦아 줘서 고마워!",
                "방문을 말한 '9일 전'은 견본 관리 날 수(9)와 같아도 칸으로 만들지 않음");
        // 다시 검사가 바꾼 최종 대사로 최근 대사와 견준다
        var recheckCache = new NpcLineCache { Recheck = (req, res) => ReactionResult.Success(res.RequestId, res.ActionId, res.TargetId, "반가워, 또 왔구나!", res.Source, res.Note) };
        recheckCache.AddTemplate(shortNick, ReactionResult.Success("c1", "greet", NpcTargets.Player, "왔구나, 순찰 중이었어!", ReactionSource.Slm, null));
        Check(recheckCache.TryTakeTemplate(shortNick, new[] { "반가워, 또 왔구나!" }) == null && recheckCache.TemplateCount(shortNick) == 1 && recheckCache.UsableTemplateCount(shortNick, int.MaxValue) == 1,
                "다시 검사가 돌려준 대사가 최근 대사와 같으면 쓰지 않음 (최근 대사가 다른 요청을 위해 남김)");
        // 읽어 넣을 때 지난 것을 먼저 쓸어 내 칸을 비운다
        DateTime importClock = DateTime.UtcNow;
        var expiredCache = new NpcLineCache { MaxPerKey = 1, Now = () => importClock };
        expiredCache.AddTemplate(shortNick, ReactionResult.Success("e1", "greet", NpcTargets.Player, "왔구나, 순찰 중이었어!", ReactionSource.Slm, null));
        importClock = importClock.AddDays(31);
        var fresh = new List<NpcLineCache.StoredTemplate>
        {
            new NpcLineCache.StoredTemplate { Key = NpcLineCache.TemplateKeyOf(shortNick), At = importClock,
                Result = ReactionResult.Success("e2", "greet", NpcTargets.Player, "드디어 왔구나, 기다렸어!", ReactionSource.Slm, null) }
        };
        Check(expiredCache.ImportTemplates(fresh) == 1 && expiredCache.TemplateCount(shortNick) == 1, "지난 대사가 칸을 차지해도 새로 읽은 대사를 넣음");
        // 채울 수 계산이 실패해도 응답은 그대로, 미리 만든 대사를 꺼냈으면 최근 대사 기억이 꺼져 있어도 저장한다
        var policyStore = new MemoryLineStore();
        var policy = new NpcRequestManager(refillSlm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true, RecentLineCount = 0, RefillTarget = r => { throw new InvalidOperationException("시험"); },
            SaveDelay = TimeSpan.Zero
        };
        policy.LoadStore(policyStore, "v1");
        policy.Cache.AddTemplate(clear2, ReactionResult.Success("p1", clearAction, NpcTargets.Player, "몸이 개운해, 고마워!", ReactionSource.Slm, null));
        policy.SaveStore();
        string beforeTake = policyStore.Text;
        NpcResponse policyResponse = Ask(policy, clear2);
        Thread.Sleep(300); // 뒤에서 하는 저장(SaveSoon)이 돌 틈
        Check(policyResponse.ShouldShow && policyResponse.Note == NpcRequestManager.PrefetchedNote, "RefillTarget 이 예외를 던져도 미리 만든 대사로 응답함");
        Check(policyStore.Text != beforeTake && !policyStore.Text.Contains("몸이 개운해, 고마워!"), "최근 대사 기억(RecentLineCount=0)이 꺼져 있어도 꺼낸 대사는 파일에서 빠짐");
        policy.CloseStore(false, TimeSpan.FromSeconds(5));

        // 성능 리뷰 (2026-11-19): 미리 만든 대사로 바로 답하는 요청은 모델을 쓰지 않으므로 만들던 미리 만들기를 취소하지 않는다
        // 가짜 모델은 생성을 시작하면 신호를 주고, 시험이 놓아주거나 관리자가 취소할 때까지 붙잡는다 (시간에 기대지 않는다, CodeRabbit 리뷰).
        // 붙잡는 것은 holdNext 가 켜진 다음 호출 하나(미리 만들기)뿐이고, 그 밖의 호출(그 자리에서 만드는 요청)은 바로 답한다
        var slowBackend = new FakeBackend();
        int slowCancelled = 0;
        int holdNext = 0;
        var holdStarted = new TaskCompletionSource<bool>();
        var holdRelease = new TaskCompletionSource<bool>();
        slowBackend.Delayed = async ct =>
        {
            if (Interlocked.Exchange(ref holdNext, 0) == 1)
            {
                TaskCompletionSource<bool> started = holdStarted;
                TaskCompletionSource<bool> release = holdRelease;
                started.TrySetResult(true);
                using (ct.Register(() => release.TrySetCanceled()))
                {
                    try
                    {
                        await release.Task;
                    }
                    catch (OperationCanceledException)
                    {
                        Interlocked.Increment(ref slowCancelled);
                        throw;
                    }
                }
            }
            return Out(clearAction, "player", "몸이 한결 가벼워졌어, 고마워!");
        };
        var slowSlm = new SlmReactionGenerator(slowBackend, assembler, validator);
        slowSlm.LoadAsync(CancellationToken.None).Wait();
        var keepGoing = new NpcRequestManager(slowSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        keepGoing.Cache.AddTemplate(faded9, ReactionResult.Success("k1", careAction, NpcTargets.Player, "오랜만에 닦아 줘서 개운해, 고마워!", ReactionSource.Slm, null));
        holdNext = 1;
        keepGoing.PrefetchTemplate(clear2, 1);
        Check(holdStarted.Task.Wait(5000), "미리 만들기가 모델을 부르기 시작함");
        NpcResponse hitWhileBuilding = Ask(keepGoing, faded12);
        bool keptDuringHit = Volatile.Read(ref slowCancelled) == 0 && !holdRelease.Task.IsCompleted;
        holdRelease.TrySetResult(true);
        Check(hitWhileBuilding.Note == NpcRequestManager.PrefetchedNote && keptDuringHit && keepGoing.PrefetchCompletion.Wait(5000) && slowCancelled == 0
                && slowBackend.Calls == 1 && keepGoing.Cache.TemplateCount(clear2) == 1,
                "미리 만든 대사로 답하는 동안 만들던 미리 만들기를 버리지 않고 끝까지 만듦 ← 취소 " + slowCancelled + "번, 모델 " + slowBackend.Calls + "번");
        // 모델을 쓰는 요청(보관함이 빈 상황)은 만들던 것을 멈추고 먼저 처리한다
        slowCancelled = 0;
        holdStarted = new TaskCompletionSource<bool>();
        holdRelease = new TaskCompletionSource<bool>();
        holdNext = 1;
        keepGoing.PrefetchTemplate(resealed16, 1);
        Check(holdStarted.Task.Wait(5000), "두 번째 미리 만들기가 모델을 부르기 시작함");
        NpcResponse liveWhileBuilding = Ask(keepGoing, tapWith("도윤"));
        Check(liveWhileBuilding.ShouldShow && liveWhileBuilding.Note != NpcRequestManager.PrefetchedNote && slowCancelled == 1,
                "그 자리에서 모델을 쓰는 요청은 만들던 미리 만들기를 멈춤 ← 취소 " + slowCancelled + "번");
        keepGoing.PrefetchCompletion.Wait(5000);

        // 2026-11-23 기기 시험: 뒤에서 다시 만들기가 모델을 붙잡아 미리 읽기가 0ms → 60초 안팎으로 늘었다.
        // ① 요청이 끝난 뒤 PrefetchIdleDelay 동안은 다시 만들기를 새로 시작하지 않고, 지나면 만든다
        Check(new NpcRequestManager(slowSlm, rule).PrefetchIdleDelay == TimeSpan.FromSeconds(3), "다시 만들기 전에 쉬는 시간은 기본 3초 (부딪혀도 플레이어가 먼저라 10초에서 줄였다, 2026-11-25)");
        var idleBackend = new FakeBackend();
        var idleSlm = new SlmReactionGenerator(idleBackend, assembler, validator);
        idleSlm.LoadAsync(CancellationToken.None).Wait();
        var idle = new NpcRequestManager(idleSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true, PrefetchIdleDelay = TimeSpan.FromMilliseconds(2000), RefillTarget = LegacyRefillTarget };
        idle.Cache.AddTemplate(faded9, ReactionResult.Success("i1", careAction, NpcTargets.Player, "오랜만에 닦아 줘서 개운해, 고마워!", ReactionSource.Slm, null));
        idleBackend.Reply = Out(careAction, "player", "드디어 몸이 맑아졌어, 고마워!");
        NpcResponse idleHit = Ask(idle, faded12);
        Stopwatch idleWatch = Stopwatch.StartNew();
        Thread.Sleep(300);
        int idleCallsEarly = idleBackend.Calls;
        bool idleLookedEarly = idleWatch.ElapsedMilliseconds < 1500;   // 시험 기계가 느려 쉬는 시간을 넘겨 봤으면 '아직'을 따지지 않는다
        Check(idleHit.Note == NpcRequestManager.PrefetchedNote && (idleCallsEarly == 0 || !idleLookedEarly), "요청이 끝나자마자는 다시 만들지 않음 (쉬는 시간 안) ← 모델 " + idleCallsEarly + "번");
        Check(idle.PrefetchCompletion.Wait(8000) && idleBackend.Calls == 1 && idle.Cache.TemplateCount(faded12) == 1,
                "쉬는 시간이 지나면 쓴 만큼 다시 만듦 ← 모델 " + idleBackend.Calls + "번, 보관 " + idle.Cache.TemplateCount(faded12) + "개");

        // ② 미리 읽기(도깨비를 확대)는 뒤에서 만들던 것을 멈추고, 끝난 뒤 쉬는 시간 동안 새로 만들지 않으며, 그 뒤 이어 만든다 (멈춘 것은 실패로 세지 않는다)
        var focusBackend = new FakeBackend();
        int focusCancelled = 0;
        int focusHold = 1;
        var focusStarted = new TaskCompletionSource<bool>();
        focusBackend.Delayed = async ct =>
        {
            if (Interlocked.Exchange(ref focusHold, 0) == 1)
            {
                focusStarted.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref focusCancelled);
                    throw;
                }
            }
            return Out(clearAction, "player", "몸이 한결 가벼워졌어, 고마워!");
        };
        var focusSlm = new SlmReactionGenerator(focusBackend, assembler, validator);
        focusSlm.LoadAsync(CancellationToken.None).Wait();
        // 다른 도깨비(5번)를 확대 — 8번의 미리 만들기를 멈춘다. 다른 도깨비로 넘어간 뒤 쉬는 시간은 이 시험에서는 같게 둔다
        var focus = new NpcRequestManager(focusSlm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5),
            PrefetchIdleDelay = TimeSpan.FromMilliseconds(2000), PrefetchSwitchIdleDelay = TimeSpan.FromMilliseconds(2000)
        };
        focus.PrefetchTemplate(clear2, 1);
        Check(focusStarted.Task.Wait(5000), "미리 읽기 전: 뒤에서 미리 만들기가 모델을 부르기 시작함");
        // 멈춘 생성의 끝(취소를 센다)은 그 생성의 스레드에서 뒤이어 돈다 — 미리 읽기가 돌아온 순간이 아니라 센 것을 기다려 본다
        Check(focus.PrepareAsync(5).Wait(3000) && SpinWait.SpinUntil(() => Volatile.Read(ref focusCancelled) == 1, 3000) && focusBackend.Prepared.Count == 1,
                "다른 도깨비의 미리 읽기가 뒤에서 만들던 것을 멈추고 끝남 ← 취소 " + focusCancelled + "번");
        Stopwatch focusWatch = Stopwatch.StartNew();
        Thread.Sleep(300);
        int focusCallsEarly = focusBackend.Calls;
        bool focusLookedEarly = focusWatch.ElapsedMilliseconds < 1500;
        Check(!focusLookedEarly || (focusCallsEarly == 1 && !focus.PrefetchCompletion.IsCompleted),
                "미리 읽기가 끝난 뒤 쉬는 시간 동안은 새로 만들지 않음 (선택지를 고르는 사이) ← 모델 " + focusCallsEarly + "번");
        Check(focus.PrefetchCompletion.Wait(8000) && focusBackend.Calls == 2 && focus.Cache.TemplateCount(clear2) == 1,
                "쉬는 시간이 지나면 멈췄던 것을 이어 만듦 ← 모델 " + focusBackend.Calls + "번, 보관 " + focus.Cache.TemplateCount(clear2) + "개");
        Check(NpcLineChecks.Cached("가(나)다") == NpcLineChecks.Cached("가(나)다"), "같은 패턴의 정규식은 한 번 만들어 다시 씀");

        // ②-2 (2026-11-24 기기 시험: 장면 사이 10초 = 쉬는 시간일 때 같은 도깨비의 미리 읽기가 0초 → 45~68초)
        // 뒤에서 만들기는 모델이 시스템 메시지를 읽어 둔 도깨비의 작업을 먼저 고르고(줄 맨 앞이 다른 도깨비여도), 다른 도깨비의 작업은 더 오래 쉰 뒤에 시작한다
        Check(new NpcRequestManager(slowSlm, rule).PrefetchSwitchIdleDelay == TimeSpan.FromSeconds(30), "다른 도깨비로 넘어가 만들기 전에 쉬는 시간은 기본 30초");
        var spiritBackend = new FakeBackend { Reply = Out("greet", "player", "왔구나, 정말 반가워!") };
        var spiritLog = new List<KeyValuePair<long, string>>();
        Stopwatch spiritWatch = new Stopwatch();
        spiritBackend.OnComplete = () =>
        {
            lock (spiritLog)
            {
                spiritLog.Add(new KeyValuePair<long, string>(spiritWatch.ElapsedMilliseconds, spiritBackend.LastPrompt.System));
            }
        };
        var spiritSlm = new SlmReactionGenerator(spiritBackend, assembler, validator);
        spiritSlm.LoadAsync(CancellationToken.None).Wait();
        var spirits = new NpcRequestManager(spiritSlm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5),
            PrefetchIdleDelay = TimeSpan.FromMilliseconds(200), PrefetchSwitchIdleDelay = TimeSpan.FromMilliseconds(1500)
        };
        ReactionRequest otherTap = builder.Build(Owner(5, NpcInputs.Tap, "CLEAR", 2)).Request;
        ReactionRequest focusedTap = builder.Build(Owner(8, NpcInputs.Tap, "CLEAR", 2)).Request;
        string otherSystem = assembler.SystemFor(5);
        string focusedSystem = assembler.SystemFor(8);
        Check(spirits.PrepareAsync(8).Wait(3000), "도깨비 고르기 시험: 8번을 미리 읽음");
        spiritWatch.Start();
        spirits.PrefetchTemplate(otherTap, 1);    // 줄 맨 앞은 다른 도깨비(5번)
        spirits.PrefetchTemplate(focusedTap, 1);
        Check(spirits.PrefetchCompletion.Wait(10000), "도깨비 고르기 시험: 미리 만들기가 끝남");
        List<KeyValuePair<long, string>> spiritCalls;
        lock (spiritLog)
        {
            spiritCalls = new List<KeyValuePair<long, string>>(spiritLog);
        }
        int firstOther = spiritCalls.FindIndex(c => c.Value == otherSystem);
        int lastFocused = spiritCalls.FindLastIndex(c => c.Value == focusedSystem);
        Check(spiritCalls.Count >= 2 && spiritCalls[0].Value == focusedSystem && firstOther > lastFocused,
                "모델이 읽어 둔 도깨비(8번)의 작업을 줄 맨 앞의 다른 도깨비(5번)보다 먼저 만듦 ← "
                + string.Join(", ", spiritCalls.Select(c => (c.Value == focusedSystem ? "8번" : c.Value == otherSystem ? "5번" : "?") + "@" + c.Key + "ms").ToArray()));
        Check(firstOther >= 0 && spiritCalls[firstOther].Key >= 1200,
                "다른 도깨비의 작업은 PrefetchSwitchIdleDelay(1.5초)를 쉰 뒤에 시작 ← " + (firstOther >= 0 ? spiritCalls[firstOther].Key + "ms" : "안 만듦"));
        Check(spiritCalls.Count >= 1 && spiritCalls[0].Key < 1200 || spiritWatch.ElapsedMilliseconds > 8000,
                "같은 도깨비의 작업은 PrefetchIdleDelay(0.2초)만 쉬고 시작 ← " + (spiritCalls.Count > 0 ? spiritCalls[0].Key + "ms" : "안 만듦"));

        // ②-3 (2026-11-25) 같은 도깨비를 확대하면 뒤에서 만들던 그 도깨비의 대사를 멈추지 않고 미리 읽지도 않는다 (그 생성이 시스템 메시지를 읽고 있어
        // 미리 읽기는 할 일이 없다). 우선권은 그대로 — 이어서 모델이 필요한 요청이 오면 그 생성을 멈추고 모델을 먼저 쓴다
        var joinBackend = new FakeBackend();
        var joinRelease = new TaskCompletionSource<bool>();
        var joinStarted = new TaskCompletionSource<bool>();
        int joinCancelled = 0;
        int joinHold = 1;
        joinBackend.Delayed = async ct =>
        {
            if (Interlocked.Exchange(ref joinHold, 0) == 1)
            {
                joinStarted.TrySetResult(true);
                var stopped = new TaskCompletionSource<bool>();
                using (ct.Register(() => stopped.TrySetResult(true)))
                {
                    await Task.WhenAny(joinRelease.Task, stopped.Task);
                }
                if (ct.IsCancellationRequested)
                {
                    Interlocked.Increment(ref joinCancelled);
                    throw new OperationCanceledException(ct);
                }
            }
            return Out(clearAction, "player", "몸이 한결 가벼워졌어, 고마워!");
        };
        var joinSlm = new SlmReactionGenerator(joinBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        joinSlm.LoadAsync(CancellationToken.None).Wait();
        var joining = new NpcRequestManager(joinSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        joining.PrefetchTemplate(clear2, 1);
        Check(joinStarted.Task.Wait(5000), "플레이어 먼저 시험: 뒤에서 8번의 대사를 만들기 시작함");
        Check(joining.PrepareAsync(clear2.RelicId).Wait(3000) && Volatile.Read(ref joinCancelled) == 0 && joinBackend.Prepared.Count == 0 && joining.LastPrepareDeferred
                && joining.LastPrepareOutcome == NpcPrepareOutcome.Deferred,
                "같은 도깨비를 확대하면 그 도깨비의 미리 만들기를 멈추지 않고 미리 읽지도 않음 ← 취소 " + joinCancelled + "번, 미리 읽기 " + joinBackend.Prepared.Count + "번");
        // 같은 도깨비의 <b>다른 상황</b>(안부)으로 본다. 같은 상황(관리하기)이면 2026-11-27 부터 멈추지 않고 기다렸다 꺼내 쓴다 (CheckVer9Rules) —
        // 예전에는 여기서 clear2 와 같게 만든 관리하기 요청을 보냈는데, 컨텍스트 구성기가 상황 문장을 번호에 따라 달리 써 열쇠가 같을 때만 기다려 이 검사가 가끔 실패했다
        ReactionRequest sameSpiritOther = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 2)).Request;
        Check(NpcLineCache.TemplateKeyOf(sameSpiritOther) != NpcLineCache.TemplateKeyOf(clear2), "플레이어 먼저 시험: 같은 도깨비의 다른 상황 (열쇠가 다름)");
        int joinCallsBefore = joinBackend.Calls;
        NpcResponse firstResponse = Ask(joining, sameSpiritOther);
        // 가짜 모델은 늘 관리 감사로 답해 안부 요청에서는 검사에 걸린다 — 여기서 보는 것은 "기다리지 않고 멈춘 뒤 모델을 불렀는가"다 (대사가 맞는지는 다른 검사가 본다)
        Check(firstResponse.ShouldShow && firstResponse.Note != NpcRequestManager.PrefetchedNote
                && (firstResponse.Note == null || !firstResponse.Note.StartsWith(NpcRequestManager.SameSituationTimeoutNote))
                && SpinWait.SpinUntil(() => Volatile.Read(ref joinCancelled) == 1, 3000) && joinBackend.Calls > joinCallsBefore,
                "모델이 필요한 다른 상황의 요청은 뒤에서 만들던 것을 기다리지 않고 멈춘 뒤 모델로 바로 만듦 ← " + firstResponse.Note + ", 취소 " + joinCancelled + "번, 모델 "
                + (joinBackend.Calls - joinCallsBefore) + "번");
        // 다른 도깨비를 확대하면 예전처럼 멈추고 미리 읽는다
        var otherBackend = new FakeBackend();
        var otherRelease = new TaskCompletionSource<bool>();
        var otherStarted = new TaskCompletionSource<bool>();
        int otherCancelled = 0;
        otherBackend.Delayed = async ct =>
        {
            otherStarted.TrySetResult(true);
            var stopped = new TaskCompletionSource<bool>();
            using (ct.Register(() => stopped.TrySetResult(true)))
            {
                await Task.WhenAny(otherRelease.Task, stopped.Task);
            }
            if (ct.IsCancellationRequested)
            {
                Interlocked.Increment(ref otherCancelled);
                throw new OperationCanceledException(ct);
            }
            return Out(clearAction, "player", "몸이 한결 가벼워졌어, 고마워!");
        };
        var otherSlm = new SlmReactionGenerator(otherBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        otherSlm.LoadAsync(CancellationToken.None).Wait();
        var others = new NpcRequestManager(otherSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        others.PrefetchTemplate(clear2, 1);
        Check(otherStarted.Task.Wait(5000) && others.PrepareAsync(5).Wait(3000) && SpinWait.SpinUntil(() => Volatile.Read(ref otherCancelled) == 1, 3000)
                && otherBackend.Prepared.Count == 1 && !others.LastPrepareDeferred,
                "다른 도깨비를 확대하면 뒤에서 만들던 것을 멈추고 미리 읽음 ← 취소 " + otherCancelled + "번, 미리 읽기 " + otherBackend.Prepared.Count + "번");
        otherRelease.TrySetResult(true);
        others.CancelPrefetch();
        joinRelease.TrySetResult(true);
        joining.PrefetchCompletion.Wait(5000);

        // CodeRabbit 리뷰: 미리 만들기 A(5번)가 플레이어 대기 확인을 지난 뒤 요청 B(8번)가 A 를 멈추고 B 를 적으면, A 는 모델에 들어가지 않으므로 A 를 적지 않는다.
        // 예전에는 A 가 멈췄는지 보기 전에 A 를 적어, 모델이 읽어 둔 도깨비가 B 가 아니라 A 로 남았다 (다음 미리 만들기가 A 를 먼저 고르고 B 에 전환 지연이 붙는다).
        // 틈은 시험용 끼움 지점(BeforePrefetchMarkForTest)으로 늘 같은 자리에서 연다
        var markBackend = new FakeBackend { Reply = Out("greet", "player", "왔구나, 정말 반가워!") };
        var markSlm = new SlmReactionGenerator(markBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        markSlm.LoadAsync(CancellationToken.None).Wait();
        var marking = new NpcRequestManager(markSlm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5),
            PrefetchIdleDelay = TimeSpan.FromMilliseconds(300), PrefetchSwitchIdleDelay = TimeSpan.FromSeconds(30), AdaptiveIdleDelay = false
        };
        // 모델을 쓰지 않는 요청(이야기) 하나로 쉬는 시간을 걸어, 미리 만들기가 기다렸다가 스레드 풀에서 이어지게 한다.
        // 쉬는 시간이 없으면 PrefetchTemplate 이 잠금(gate) 안에서 첫 생성까지 곧바로 돌아, 그 사이에는 요청이 끼어들 수 없다
        Check(Ask(marking, Request(5, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory)).ShouldShow && marking.ModelRelicForTest == null,
                "경합 시험 준비: 이야기는 모델을 쓰지 않음");
        int markHooked = 0;
        Task<NpcResponse> markForeground = null;
        int? relicWhenForegroundMarked = null;
        // 끼움 지점이 결과(markForeground·relicWhenForegroundMarked)를 다 적은 뒤에 켠다. markHooked 는 끼움이 <b>시작</b>한 표시라
        // 그것만 보고 결과를 읽으면, 일꾼이 결과를 적기 전에 시험이 읽어 맞는 코드에서도 실패할 수 있다 (CodeRabbit 리뷰)
        var markPublished = new ManualResetEventSlim(false);
        marking.BeforePrefetchMarkForTest = () =>
        {
            if (Interlocked.Exchange(ref markHooked, 1) == 1)
            {
                return;
            }
            try
            {
                markForeground = Task.Run(() => Ask(marking, focusedTap));   // 요청 B(8번): A 를 멈추고 B 를 적는다
                var markWatch = Stopwatch.StartNew();
                while (marking.ModelRelicForTest != focusedTap.RelicId && markWatch.ElapsedMilliseconds < 3000)
                {
                    Thread.Sleep(5);
                }
                relicWhenForegroundMarked = marking.ModelRelicForTest;
            }
            finally
            {
                markPublished.Set(); // Set 은 앞의 쓰기를 Wait 가 돌아온 쪽에 보이게 한다
            }
        };
        marking.PrefetchTemplate(otherTap, 1);   // 미리 만들기 A(5번)
        bool markReported = markPublished.Wait(8000);
        bool foregroundDone = markReported && markForeground != null && markForeground.Wait(5000) && markForeground.Result.ShouldShow;
        marking.CancelPrefetch();
        marking.PrefetchCompletion.Wait(5000);
        Check(markReported && relicWhenForegroundMarked == focusedTap.RelicId && foregroundDone && marking.ModelRelicForTest == focusedTap.RelicId,
                "멈춘 미리 만들기(5번)는 모델이 읽어 둔 도깨비를 덮지 않음 — 요청한 8번이 남음 ← 끼움 " + (markReported ? "끝남" : "없음/시간 초과") + ", 요청 뒤 " + relicWhenForegroundMarked
                + ", 끝 " + marking.ModelRelicForTest);

        // ②-4 (2026-11-25) 다른 도깨비의 작업은 모델을 마지막으로 쓴 때부터 PrefetchSwitchIdleDelay 를 센다 — 모델을 쓰지 않는 요청(이야기)이 이어져도 시작한다
        var storyBackend = new FakeBackend { Reply = Out("greet", "player", "왔구나, 정말 반가워!") };
        var storySlm = new SlmReactionGenerator(storyBackend, assembler, validator);
        storySlm.LoadAsync(CancellationToken.None).Wait();
        var stories = new NpcRequestManager(storySlm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5),
            PrefetchIdleDelay = TimeSpan.FromMilliseconds(300), PrefetchSwitchIdleDelay = TimeSpan.FromMilliseconds(1500), AdaptiveIdleDelay = false
        };
        Check(stories.PrepareAsync(8).Wait(3000), "이야기 시험: 8번을 미리 읽음");
        stories.PrefetchTemplate(otherTap, 1);   // 다른 도깨비(5번)
        Stopwatch storyWatch = Stopwatch.StartNew();
        while (storyBackend.Calls == 0 && storyWatch.ElapsedMilliseconds < 4000)
        {
            Ask(stories, Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory)); // 모델을 쓰지 않는 요청을 0.4초마다 (쉬는 시간 0.3초보다 길게)
            Thread.Sleep(400);
        }
        Check(storyBackend.Calls > 0 && storyWatch.ElapsedMilliseconds >= 1200,
                "모델을 쓰지 않는 요청이 이어져도 다른 도깨비의 작업은 모델을 쓴 지 1.5초 뒤에 시작 ← " + (storyBackend.Calls > 0 ? storyWatch.ElapsedMilliseconds + "ms" : "4초 동안 안 만듦"));
        stories.PrefetchCompletion.Wait(5000);

        // ②-5 (2026-11-25) AdaptiveIdleDelay: 미리 만들기 한 번이 빠른 기기는 PrefetchIdleDelay(여기서 5초)를 다 쉬지 않고 그 두 배(1초 이상)만 쉬고 다시 만든다
        Func<bool, long> refillAfter = adaptive =>
        {
            var quickBackend = new FakeBackend();
            quickBackend.Replies.Enqueue(Out(clearAction, "player", "몸이 한결 가벼워졌어, 고마워!"));
            quickBackend.Reply = Out(clearAction, "player", "덕분에 내 무늬가 또렷해졌어, 고마워!");
            var quickSlm = new SlmReactionGenerator(quickBackend, assembler, validator);
            quickSlm.LoadAsync(CancellationToken.None).Wait();
            var quick = new NpcRequestManager(quickSlm, rule)
            {
                SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), RefillAfterUse = true,
                PrefetchIdleDelay = TimeSpan.FromSeconds(5), AdaptiveIdleDelay = adaptive
            };
            quick.PrefetchTemplate(clear2, 1);
            quick.PrefetchCompletion.Wait(5000);    // 처음(한가함)은 바로 만든다 — 이 한 번의 시간을 잰다
            Ask(quick, builder.Build(Owner(8, NpcInputs.Care, "CLEAR", 2)).Request);   // 미리 만든 대사로 답하고 쓴 만큼 다시 만들기를 건다
            Stopwatch refillWatch = Stopwatch.StartNew();
            while (quickBackend.Calls < 2 && refillWatch.ElapsedMilliseconds < 3500)
            {
                Thread.Sleep(50);
            }
            return quickBackend.Calls >= 2 ? refillWatch.ElapsedMilliseconds : -1;
        };
        long adaptiveMs = refillAfter(true);
        long fixedMs = refillAfter(false);
        Check(adaptiveMs >= 800 && adaptiveMs < 3000 && fixedMs == -1,
                "빠른 기기는 쉬는 시간을 생성 시간의 두 배(1초 이상)로 줄여 다시 만듦, 끄면 PrefetchIdleDelay(5초)를 다 쉼 ← 켬 " + adaptiveMs + "ms, 끔 " + fixedMs + "ms");

        // ③ 미리 읽기·요청이 멈춘 생성은 실패로 세지 않는다 — 쉬는 시간이 0 이고 미리 읽기가 바로 끝나면, 멈춘 생성이 돌아왔을 때 이미 한가해
        //    예전에는 시간 초과로 세어 세 번이면 그 상황을 그만 만들었다
        var preemptBackend = new FakeBackend();
        int preemptHolds = 3;
        var preemptStarted = new SemaphoreSlim(0);
        preemptBackend.Delayed = async ct =>
        {
            if (Interlocked.Decrement(ref preemptHolds) >= 0)
            {
                preemptStarted.Release();
                bool stopped = false;
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);   // 멈출 때까지 붙잡는다
                }
                catch (OperationCanceledException)
                {
                    stopped = true;
                }
                if (stopped)
                {
                    // 기기 백엔드처럼 늦게 멈춘다 (프롬프트를 다 읽고 첫 글자가 나온 뒤에야 멈춤) — 취소한 쪽(미리 읽기)은 기다리지 않고 끝나 그사이 한가해진다.
                    // 취소는 부른 스레드에서 이어 돌 수 있어, 다른 스레드로 넘긴 뒤 기다린다 (C# 5 는 catch 안에서 await 하지 못한다)
                    await Task.Run(() => Thread.Sleep(300));
                    throw new OperationCanceledException(ct);
                }
            }
            return Out(clearAction, "player", "몸이 한결 가벼워졌어, 고마워!");
        };
        var preemptSlm = new SlmReactionGenerator(preemptBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        preemptSlm.LoadAsync(CancellationToken.None).Wait();
        var preemptManager = new NpcRequestManager(preemptSlm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero
        };
        preemptManager.PrefetchTemplate(clear2, 1);
        bool preemptedAll = true;
        for (int i = 0; i < 3; i++)
        {
            preemptedAll &= preemptStarted.Wait(5000) && preemptManager.PrepareAsync(5).Wait(3000); // 다른 도깨비의 미리 읽기 (같은 도깨비면 멈추지 않는다)
        }
        Check(preemptedAll && preemptManager.PrefetchCompletion.Wait(5000) && preemptManager.Cache.TemplateCount(clear2) == 1 && preemptBackend.Calls == 4,
                "미리 읽기에 세 번 멈춰도 그 상황을 그만두지 않고 끝내 만듦 ← 보관 " + preemptManager.Cache.TemplateCount(clear2) + "개, 모델 " + preemptBackend.Calls + "번");

        // ④ 같은 상황을 더 많이 채워 달라고 해도 상황마다 둘 수 있는 수(MaxPerKey 3)를 넘겨 만들지 않는다 (넘기면 넣지 못할 생성을 실패가 쌓일 때까지 거듭했다)
        var capBackend = new FakeBackend();
        var capStarted = new TaskCompletionSource<bool>();
        var capRelease = new TaskCompletionSource<bool>();
        int capFirst = 1;
        string[] capLines = { "몸이 한결 가벼워졌어, 고마워!", "무늬가 또렷해졌어, 고마워!", "자개가 반짝반짝해, 고마워!", "향이 맑아졌어, 고마워!", "옻칠이 윤이 나, 고마워!", "덕분에 개운해졌어, 고마워!" };
        int capIndex = -1;
        capBackend.Delayed = async ct =>
        {
            if (Interlocked.Exchange(ref capFirst, 0) == 1)
            {
                capStarted.TrySetResult(true);
                await capRelease.Task;
            }
            return Out(clearAction, "player", capLines[Math.Min(Interlocked.Increment(ref capIndex), capLines.Length - 1)]);
        };
        var capSlm = new SlmReactionGenerator(capBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        capSlm.LoadAsync(CancellationToken.None).Wait();
        var capManager = new NpcRequestManager(capSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        capManager.Cache.MaxPerKey = 3;
        capManager.PrefetchTemplate(clear2, 1);
        Check(capStarted.Task.Wait(5000), "한도 시험: 첫 생성이 시작됨");
        capManager.PrefetchTemplate(clear2, 10);   // 줄에 있는 같은 상황과 합친다
        capRelease.TrySetResult(true);
        Check(capManager.PrefetchCompletion.Wait(5000) && capManager.Cache.TemplateCount(clear2) == 3 && capBackend.Calls == 3,
                "합친 작업도 MaxPerKey(3)까지만 만듦 ← 보관 " + capManager.Cache.TemplateCount(clear2) + "개, 모델 " + capBackend.Calls + "번");

        // 2026-11-23 기기 시험: SLM 실패의 대부분이 '반복'이었다 (같은 첫 낱말 → 같은 대사, seed 0 → 같은 프롬프트에 같은 대사)
        // ① 같은 시나리오에 같은 번호로 잇달아 와도(S22·S23·S24 같은 탭 인사) 첫 낱말을 바꿔 준다
        Func<NpcPrompt, string> starterOf = prompt =>
        {
            if (prompt == null)
            {
                return null;
            }
            string found = prompt.User.Split('\n').FirstOrDefault(l => l.StartsWith(PromptAssembler.StarterLabel + ": ", StringComparison.Ordinal));
            return found != null ? found.Substring(PromptAssembler.StarterLabel.Length + 2).Trim() : null;
        };
        var starterBackend = new FakeBackend();
        // 한 번만 만드는 생성기 — 검사에 걸려 다시 만들면 생성기가 번호를 1 늘려, LastPrompt 가 관리자가 고른 프롬프트가 아니게 된다 (CodeRabbit 식 검토)
        var starterSlm = new SlmReactionGenerator(starterBackend, assembler, validator) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        starterSlm.LoadAsync(CancellationToken.None).Wait();
        var starters = new NpcRequestManager(starterSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        string[] starterReplies = { "왔구나, 순찰 중이었어!", "드디어 왔구나, 기다렸어!", "어서 와, 갓 끈 고쳐 맸어!" };
        var given = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            starterBackend.Reply = Out("greet", "player", starterReplies[i]);
            Ask(starters, Tap(8));   // 늘 Variation 0
            given.Add(starterOf(starterBackend.LastPrompt));
        }
        Check(given.All(s => s != null) && given.Distinct().Count() == 3,
                "같은 번호로 세 번 와도 첫 낱말이 셋 다 다름 ← " + string.Join(" / ", given.ToArray()));
        // ② 최근 대사가 그 첫 낱말로 시작하면 다른 첫 낱말을 준다 (앱을 다시 켜 같은 번호부터 세도 파일의 최근 대사와 겹치지 않게)
        var starters2 = new NpcRequestManager(starterSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        ReactionRequest againTap = Tap(8);
        string planned = PromptAssembler.Starter(againTap);
        againTap.RecentLines = new List<string> { planned + ", 반가워!" };
        Ask(starters2, againTap);
        string gotStarter = starterOf(starterBackend.LastPrompt);
        Check(planned != null && gotStarter != null && gotStarter != planned, "최근 대사 '" + planned + ", 반가워!'와 같은 첫 낱말은 피함 ← " + gotStarter);
        // ③ 미리 만들기도 보관한 대사·최근 대사의 첫 낱말을 피한다
        var starters3 = new NpcRequestManager(starterSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        ReactionRequest prefetchTap = Tap(8);
        string prefetchPlanned = PromptAssembler.Starter(prefetchTap);
        starters3.Cache.Add(prefetchTap, ReactionResult.Success("s1", "greet", NpcTargets.Player, prefetchPlanned + " 왔네, 기다렸어!", ReactionSource.Slm, null));
        starterBackend.Reply = Out("greet", "player", "어서 와, 갓 끈 고쳐 맸어!");
        starters3.Prefetch(prefetchTap, 2);
        starters3.PrefetchCompletion.Wait(5000);
        string prefetchStarter = starterOf(starterBackend.LastPrompt);
        Check(prefetchStarter != null && prefetchStarter != prefetchPlanned, "미리 만들기는 보관한 대사의 첫 낱말('" + prefetchPlanned + "')을 피함 ← " + prefetchStarter);
        // ⑤ 흐려진 안부는 코드가 붙인 앞 문장을 떼고 부탁의 말머리를 견준다 — 다른 날(다른 날 수)·칸('{날수}')의 최근 대사도.
        // 2026-11-24: 출력 검사가 앞 문장까지 포함한 전체 대사로 반복을 보므로, 이번 번호에 붙을 앞 문장과 꼴이 같은 최근 대사의 말머리만 피한다
        // (요청마다 builder 가 번호를 늘리므로 앞 문장은 보낼 그 요청에서 구한다)
        for (int kind = 0; kind < 4; kind++)
        {
            ReactionRequest fadedAsk = builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", 9)).Request;
            if ((kind == 1 || kind == 2) && fadedAsk.Variation % 2 == 0)
            {
                fadedAsk.Variation++; // 날 수 문장(홀수 번호)이어야 날 수만 다른 것·날 수 칸을 시험한다 — 짝수면 상태 문장이라 '9일'이 없어 같은 앞 문장을 다시 시험한다
            }
            string fadedPlanned = PromptAssembler.Starter(fadedAsk);
            string ownLead = PromptAssembler.LinePrefix(fadedAsk);
            if (kind == 1 || kind == 2)
            {
                Check(ownLead.Contains("9일"), "흐려진 안부 시험: 날 수 문장으로 시험함 ← " + ownLead);
            }
            string ignoredRest;
            string ownShape = PromptAssembler.AskPrefixShape(ownLead + " ", out ignoredRest);
            // 0: 같은 앞 문장, 1: 날 수만 다름, 2: 날 수 칸, 3: 꼴이 다른 앞 문장
            string lead = kind == 0 ? ownLead
                    : kind == 1 ? (ownLead.Contains("9일") ? ownLead.Replace("9일", "30일") : ownLead)
                    : kind == 2 ? ownLead.Replace("9일", "{날수}일")
                    : PromptAssembler.AskPrefixes(fadedAsk).First(p => PromptAssembler.AskPrefixShape(p + " ", out ignoredRest) != ownShape);
            fadedAsk.RecentLines = new List<string> { lead + " " + fadedPlanned + " 닦아 줄래?" };
            starterBackend.Reply = Out("answer_status", "player", "괜찮으면 닦아 줄래?");
            Ask(new NpcRequestManager(starterSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) }, fadedAsk);
            string fadedGot = starterOf(starterBackend.LastPrompt);
            bool sameShape = kind < 3;
            // 같은 꼴이면: 말머리를 바꾸거나 앞 문장을 바꿔(번호를 옮겨) 전체 대사가 최근 대사와 달라진다. 다른 꼴이면 번호를 그대로 둔다
            string gotLead = starterBackend.LastPrompt != null ? starterBackend.LastPrompt.User.Split('\n').FirstOrDefault(l => l.StartsWith("이미 한 말: ", StringComparison.Ordinal)) : null;
            bool differs = fadedGot != fadedPlanned || gotLead != "이미 한 말: " + ownLead;
            Check(fadedPlanned != null && fadedGot != null && (sameShape ? differs : fadedGot == fadedPlanned && gotLead == "이미 한 말: " + ownLead),
                    "흐려진 안부: 최근 대사 '" + lead + " " + fadedPlanned + " …' — " + (sameShape ? "같은 앞 문장 + 같은 말머리를 피함" : "앞 문장이 달라 번호를 그대로 둠")
                    + " ← " + gotLead + " " + fadedGot);
        }
        Check(PromptAssembler.StripAnyAskPrefix("몸이 흐려지다 못해 봉인됐어. 조심조심 깨워 줘.") == "조심조심 깨워 줘."
                && PromptAssembler.StripAnyAskPrefix("몸이 흐려졌어? 살살") == "몸이 흐려졌어? 살살" && PromptAssembler.StripAnyAskPrefix("살살 닦아 줘.") == "살살 닦아 줘.",
                "앞 문장은 코드가 붙이는 꼴만 뗌");
        // ④ 첫 낱말이 없는 요청(지난 대화 꺼내기)은 번호를 바꾸지 않는다
        ReactionRequest recallAsk = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.RecallTalk);
        recallAsk.Variation = 5;
        Ask(new NpcRequestManager(starterSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5) }, recallAsk);
        Check(PromptAssembler.Starter(recallAsk) == null && recallAsk.Variation == 5, "첫 낱말이 없는 요청은 곁들일 거리 번호를 그대로 둠 ← " + recallAsk.Variation);

        // 2026-11-23 적중 개선: 최근 띄운 대사와 겹쳐 꺼낼 때 버릴 대사는 '쓸 수 있는 수'에 넣지 않는다
        // (예전에는 파일에서 읽은 대사가 최근 대사와 겹쳐도 "찼다"고 보고 새로 만들지 않아, 요청 때 그 대사를 버리고 빗나갔다)
        var pruneCache = new NpcLineCache();
        ReactionRequest pruneTap = tapWith("도윤");
        pruneCache.AddTemplate(pruneTap, ReactionResult.Success("p1", "greet", NpcTargets.Player, "도윤, 어서 와 줘서 고마워!", ReactionSource.Slm, null));
        pruneCache.AddTemplate(pruneTap, ReactionResult.Success("p2", "greet", NpcTargets.Player, "왔구나, 순찰 중이었어!", ReactionSource.Slm, null));
        Check(pruneCache.UsableTemplateCount(pruneTap, 40) == 2 && pruneCache.UsableTemplateCount(pruneTap, 40, new[] { "도윤, 어서 와 줘서 고마워!" }) == 1
                && pruneCache.TemplateCount(pruneTap) == 2,
                "최근 대사와 겹치는 보관 대사는 빼고 셈 — 지우지 않아 세는 차례가 답을 바꾸지 않음 (최근 대사를 주지 않으면 예전처럼 셈)");
        var pruneKeyCache = new NpcLineCache();
        pruneKeyCache.Add(pruneTap, ReactionResult.Success("k1", "greet", NpcTargets.Player, "왔구나, 순찰 중이었어!", ReactionSource.Slm, null));
        Check(pruneKeyCache.Count(pruneTap, new[] { "왔구나, 순찰 중이었어!" }) == 0 && pruneKeyCache.Count(pruneTap) == 1, "서버 값 열쇠의 보관함도 최근 대사와 겹치는 것은 빼고 셈 (지우지 않음)");
        // 미리 만들기: 보관한 대사가 모두 최근 대사와 겹치면 새로 만든다
        var pruneBackend = new FakeBackend();
        var pruneSlm = new SlmReactionGenerator(pruneBackend, assembler, validator);
        pruneSlm.LoadAsync(CancellationToken.None).Wait();
        var pruneManager = new NpcRequestManager(pruneSlm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        pruneManager.Cache.AddTemplate(pruneTap, ReactionResult.Success("m1", "greet", NpcTargets.Player, "왔구나, 순찰 중이었어!", ReactionSource.Slm, null));
        pruneBackend.Reply = Out("greet", "player", "드디어 왔구나, 기다렸어!");
        ReactionRequest pruneTemplate = tapWith("도윤");
        pruneTemplate.RecentLines = new List<string> { "왔구나, 순찰 중이었어!" };   // 앞서 띄운 대사 (앱을 다시 켜 파일에서 되살린 최근 대사와 같다)
        pruneManager.PrefetchTemplate(pruneTemplate, 1);
        ReactionResult pruneTaken = pruneManager.PrefetchCompletion.Wait(5000) ? pruneManager.Cache.TryTakeTemplate(pruneTap, pruneTemplate.RecentLines) : null;
        Check(pruneBackend.Calls == 1 && pruneTaken != null && pruneTaken.Line == "드디어 왔구나, 기다렸어!",
                "보관한 대사가 최근 대사와 겹치면 '찼다'고 보지 않고 새로 만들어, 요청이 새 대사로 적중함 ← 모델 " + pruneBackend.Calls + "번, " + (pruneTaken != null ? pruneTaken.Line : "(빗나감)"));

        // ⑤ LLMUnity seed: 정하면 그 값, 없으면 생성마다 새 무작위 값 (0 은 늘 같은 대사가 나왔다)
        Check(new LlmUnityOptions { Seed = 42 }.SeedForCall() == 42, "Seed 를 정하면 그 값을 씀 (재현용)");
        var unseeded = new LlmUnityOptions();
        var seeds = Enumerable.Range(0, 20).Select(i => unseeded.SeedForCall()).ToList();
        Check(seeds.All(s => s >= 1) && seeds.Distinct().Count() > 1, "Seed 가 없으면 생성마다 1 이상의 다른 seed ← " + string.Join(",", seeds.Take(5).Select(s => s.ToString()).ToArray()));
    }

    // 메모리 안의 저장소 (파일 대신)
    private sealed class MemoryLineStore : INpcLineStore
    {
        private readonly object gate = new object();
        private string text;

        public MemoryLineStore()
        {
        }

        public MemoryLineStore(string text)
        {
            this.text = text;
        }

        public string Text
        {
            get
            {
                lock (gate)
                {
                    return text;
                }
            }
        }

        public Action OnRead;   // 읽는 사이에 할 일 (읽기와 저장이 겹치는 것을 흉내 낸다)

        public string Read()
        {
            string value = Text;
            if (OnRead != null)
            {
                OnRead();
            }
            return value;
        }

        public void Write(string value)
        {
            lock (gate)
            {
                text = value;
            }
        }
    }

    // 서버 값(시간대·호칭·방문 횟수)에 달린 말을 칸으로 남겨 두고, 서버 값이 온 뒤 칸에 넣어 대사를 완성한다
    private static void CheckSlots(PersonaCatalog personas, NpcOutputValidator validator, PromptAssembler assembler, RuleBasedReactionGenerator rule, NpcContextBuilder builder)
    {
        Console.WriteLine("=== 칸 있는 대사(서버 값 기다리지 않고 미리 만들기) ===");
        var sample = new SlotValues { TimeWord = "낮", Address = "발굴자", VisitCount = 3 };
        Check(NpcLineSlots.Slotify("낮에 찾아와 줘서 고마워!", sample) == "{시간대}에 찾아와 줘서 고마워!", "시간대 뒤에 조사가 있으면 칸으로");
        Check(NpcLineSlots.Slotify("발굴자, 어서 와!", sample) == "{호칭}, 어서 와!", "호칭은 칸으로");
        Check(NpcLineSlots.Slotify("발굴자야, 어서 와!", sample) == "{호칭아}, 어서 와!", "부르는 말의 '야'는 호칭아 칸으로");
        Check(NpcLineSlots.Slotify("3번이나 와 줘서 고마워!", sample) == "{횟수}번이나 와 줘서 고마워!", "방문 횟수는 칸으로");
        Check(NpcLineSlots.Slotify("낮잠 자고 싶었는데 반가워!", sample) == "낮잠 자고 싶었는데 반가워!" && NpcLineSlots.Slotify("밤바다는 오늘도 반짝여.", sample) == "밤바다는 오늘도 반짝여.",
                "'낮잠'·'밤바다'처럼 다른 낱말의 일부는 시간대로 보지 않음");
        Check(NpcLineSlots.Slotify("반가워!", sample) == "반가워!", "서버 값에 달린 말이 없으면 칸 없이 그대로");
        Check(NpcLineSlots.Slotify("낮 일찍 왔구나!", sample) == null && NpcLineSlots.Slotify("아침에 왔구나!", sample) == null, "시간대 뒤에 조사가 없거나 견본 시간대와 다르면 보관하지 않음");
        Check(NpcLineSlots.Slotify("어제도 왔네!", sample) == null && NpcLineSlots.Slotify("이틀 전에 닦아 줘서 고마워.", sample) == null && NpcLineSlots.Slotify("세 번이나 왔네!", sample) == null
                && NpcLineSlots.Slotify("5번이나 왔네!", sample) == null, "며칠 전·한글 숫자·견본이 아닌 횟수는 보관하지 않음");
        Check(NpcLineSlots.Slotify("도윤이 왔네!", new SlotValues { TimeWord = "낮", Address = "도윤" }) == null
                && NpcLineSlots.Slotify("도윤, 왔네!", new SlotValues { TimeWord = "낮", Address = "도윤" }) == "{호칭}, 왔네!", "조사가 바로 붙은 호칭은 보관하지 않음");

        var evening = new SlotValues { TimeWord = "저녁", Address = "도윤", VisitCount = 12 };
        Check(NpcLineSlots.Fill("{시간대}에 찾아와 줘서 고마워, {호칭}!", evening) == "저녁에 찾아와 줘서 고마워, 도윤!", "칸에 실제 시간대·호칭을 넣음");
        Check(NpcLineSlots.Fill("{호칭아}, 어서 와!", evening) == "도윤아, 어서 와!"
                && NpcLineSlots.Fill("{호칭아}, 어서 와!", new SlotValues { Address = "지우" }) == "지우야, 어서 와!"
                && NpcLineSlots.Fill("{호칭아}, 어서 와!", new SlotValues { Address = NpcAddress.Stranger }) == "발굴자, 어서 와!", "부르는 말은 받침에 맞게 아·야, '발굴자'는 그대로");
        Check(NpcLineSlots.Fill("{횟수}번이나 왔네!", evening) == "12번이나 왔네!", "방문 횟수를 넣음");
        Check(NpcLineSlots.Fill("{시간대}에 왔네!", new SlotValues { Address = "도윤" }) == null && NpcLineSlots.Fill("반가워!", new SlotValues()) == "반가워!",
                "넣을 값이 없는 칸이 있으면 null, 칸이 없는 대사는 그대로");
        Check(NpcLineSlots.SlotNames("{시간대}에 {호칭}, {횟수}번") == "시간대·호칭·횟수", "칸 이름");

        // 열쇠: 서버 값(시간대·닉네임·방문 횟수)이 달라도 같고, 어떤 말을 할지 정하는 사실(선명도)이 다르면 다르다
        Func<string, string, ReactionRequest> tapAt = (time, nick) =>
        {
            ReactionRequest r = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
            r.Situation = "주인이 " + time + "에 찾아왔다.";
            r.Facts.Add(new Fact(NpcFactKeys.TimeOfDay, time));
            if (nick != null)
            {
                r.Nickname = nick;
                r.Intimacy = NpcAddress.NicknameLevel;
            }
            return r;
        };
        Check(NpcLineCache.TemplateKeyOf(tapAt("낮", null)) == NpcLineCache.TemplateKeyOf(tapAt("저녁", "도윤")), "칸 있는 대사의 열쇠는 시간대·닉네임이 달라도 같음");
        ReactionRequest otherClarity = tapAt("낮", null);
        otherClarity.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        Check(NpcLineCache.TemplateKeyOf(tapAt("낮", null)) != NpcLineCache.TemplateKeyOf(otherClarity) && NpcLineCache.KeyOf(tapAt("낮", null)) != NpcLineCache.KeyOf(tapAt("저녁", null)),
                "선명도가 다르면 열쇠가 다르고, 기존 열쇠는 시간대가 다르면 다름");

        // 요청 관리자: 낮·발굴자로 미리 만들고, 저녁·닉네임 요청이 칸을 채워 모델 없이 바로 받는다
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        backend.Replies.Enqueue(Out("greet", "player", "낮 일찍 왔구나!"));                       // 시간대 뒤에 조사가 없어 보관하지 않고 다시 만든다
        backend.Replies.Enqueue(Out("greet", "player", "낮에 찾아와 줘서 고마워, 발굴자!"));
        backend.Replies.Enqueue(Out("greet", "player", "낮에 날 불러줘서 반가워!"));
        manager.PrefetchTemplate(tapAt("낮", null), 2);
        Check(manager.PrefetchCompletion.Wait(5000), "칸 있는 대사 미리 만들기가 끝남");
        Check(manager.Cache.TemplateCount(tapAt("낮", null)) == 2 && backend.Calls == 3,
                "칸으로 만들 수 없는 대사는 버리고 다시 만들어 2개를 보관 ← " + manager.Cache.TemplateCount(tapAt("낮", null)) + "개, 모델 " + backend.Calls + "번");
        Check(manager.Cache.TemplateCount(tapAt("저녁", "도윤")) == 2, "다른 서버 값(저녁·도윤)의 요청도 같은 보관함을 봄");
        int callsBefore = backend.Calls;
        NpcResponse filled = Ask(manager, tapAt("저녁", "도윤"));
        Check(filled.ShouldShow && filled.Note == NpcRequestManager.PrefetchedNote && !filled.UsedFallback && backend.Calls == callsBefore
                && filled.Reaction.Line == "저녁에 찾아와 줘서 고마워, 도윤!" && (filled.Reaction.Note ?? "").Contains("칸 채움: 시간대·호칭"),
                "서버 값(저녁·도윤)이 오자마자 칸에 넣어 모델 없이 대사를 완성 ← " + filled.Reaction.Line + " / " + filled.Reaction.Note);
        NpcResponse second = Ask(manager, tapAt("아침", null));
        Check(second.Note == NpcRequestManager.PrefetchedNote && second.Reaction.Line == "아침에 날 불러줘서 반가워!" && backend.Calls == callsBefore, "다른 시간대·호칭 없음도 같은 보관함에서 완성 ← " + second.Reaction.Line);
        backend.Reply = Out("greet", "player", "오늘도 순찰 잘했지?");
        NpcResponse empty = Ask(manager, tapAt("낮", null));
        Check(empty.Note != NpcRequestManager.PrefetchedNote && backend.Calls == callsBefore + 1, "보관함이 비면 지금처럼 그 자리에서 만듦");

        // 선명도가 다른 요청은 칸 있는 대사를 쓰지 않는다 (어떤 말을 할지가 다르다)
        manager.Cache.Clear();
        backend.Replies.Enqueue(Out("greet", "player", "낮에 찾아와 줘서 고마워!"));
        manager.PrefetchTemplate(tapAt("낮", null), 1);
        Check(manager.PrefetchCompletion.Wait(5000), "다시 미리 만듦");
        ReactionRequest faded = tapAt("낮", null);
        faded.Facts.Add(new Fact(NpcFactKeys.Clarity, "흐려짐"));
        backend.Reply = Out("greet", "player", "와, 반가워!");
        Check(Ask(manager, faded).Note != NpcRequestManager.PrefetchedNote, "선명도가 다른 요청은 칸 있는 대사를 쓰지 않음");

        // 리뷰 반영: 칸을 채운 뒤의 길이·방문 기록, 보관함 칸 관리
        var reviewCache = new NpcLineCache();
        reviewCache.AddTemplate(tapAt("낮", null), ReactionResult.Success("r1", "greet", NpcTargets.Player, "발굴자, 어서 와 줘서 고마워!", ReactionSource.Slm, null));
        ReactionRequest longNick = tapAt("저녁", "가나다라마바사아자차카타파하가나다라마바사");
        Check(reviewCache.TryTakeTemplate(longNick, null, 20) == null && reviewCache.TemplateCount(longNick) == 1
                && reviewCache.TryTakeTemplate(longNick, null, 100) != null, "칸을 채운 뒤 길이가 제한을 넘으면 쓰지 않고 보관함에 둠 (발굴자→긴 닉네임)");
        Func<string, ReactionRequest> regularAt = days =>
        {
            ReactionRequest r = Request(8, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
            r.Situation = "최근 30일 동안 7번 온 친구가 와 있다.";
            r.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, "7"));
            r.Facts.Add(new Fact(NpcFactKeys.VisitDays, days));
            return r;
        };
        var visitCache = new NpcLineCache();
        visitCache.AddTemplate(regularAt("오늘, 20일 전"), ReactionResult.Success("r2", "wander_recall", NpcTargets.Player, "오랜만에 왔구나, 반가워!", ReactionSource.Slm, null));
        Check(visitCache.TryTakeTemplate(regularAt("오늘, 3일 전"), null, 100) == null && visitCache.TryTakeTemplate(regularAt("오늘, 20일 전"), null, 100) != null,
                "최근 방문한 손님에게 '오랜만에' 대사를 꺼내 쓰지 않음 (방문 기록 검사)");
        var bucketCache = new NpcLineCache();
        ReactionRequest bucketA = tapAt("낮", null);
        bucketCache.Count(bucketA);
        bucketCache.LinesFor(bucketA);
        bucketCache.TryTake(bucketA, null);
        bucketCache.TryTakeTemplate(bucketA, null);
        Check(bucketCache.BucketCount == 0, "읽기(Count·LinesFor·TryTake)만으로 보관함 칸을 만들지 않음 ← " + bucketCache.BucketCount);
        DateTime clock = DateTime.UtcNow;
        bucketCache.Now = () => clock;
        bucketCache.Add(bucketA, ReactionResult.Success("r3", "greet", NpcTargets.Player, "안녕, 반가워 정말!", ReactionSource.Slm, null));
        clock = clock.AddMinutes(31);
        ReactionRequest bucketB = tapAt("낮", null);
        bucketB.Situation = "다른 상황";
        bucketCache.Add(bucketB, ReactionResult.Success("r4", "greet", NpcTargets.Player, "어서 와, 오랜만이야 정말!", ReactionSource.Slm, null));
        Check(bucketCache.BucketCount == 1, "다시 부르지 않는 지난 칸은 다른 칸에 넣을 때 쓸려 나감 ← " + bucketCache.BucketCount);

        // 빌더가 만든 견본 요청: 서버 값 없이 낮·발굴자로 만들고, 서버 값이 온 뒤 만든 요청과 열쇠가 같다
        NpcContextInput ownerState = Owner(8, NpcInputs.Tap, "FADED", 9);
        List<ReactionRequest> withNaming = builder.PrefetchTemplates(ownerState);
        // 2026-12-10: 주인 장면은 이름 짓기 견본도 함께 (로딩 때부터) — 그 수는 PrefetchNamingTemplates 와 같고 맨 뒤에 붙는다
        List<ReactionRequest> templates = withNaming.Where(r => r.Input != NpcInputs.Name && r.Input != NpcInputs.Visit).ToList();
        // 2026-12-10: 주인 장면은 그 도깨비의 손님 관람 견본 셋(손님 장면으로 만든 것과 같다)도 함께 — 주인 견본 뒤, 이름 짓기 앞
        List<ReactionRequest> ownerGuests = withNaming.Where(r => r.Input == NpcInputs.Visit).ToList();
        List<ReactionRequest> guestDirect = builder.PrefetchTemplates(Guest(8, NpcInputs.Visit, null));
        Check(ownerGuests.Count == 3 && ownerGuests.All(r => r.Mode == InteractionMode.Visitor && r.RelicId == 8)
                && ownerGuests.Select(NpcLineCache.TemplateKeyOf).SequenceEqual(guestDirect.Select(NpcLineCache.TemplateKeyOf))
                && withNaming.Skip(templates.Count).Take(3).All(r => r.Input == NpcInputs.Visit),
                "주인 장면 미리 만들기에 손님 관람 견본 셋도 듦 (손님 장면 견본과 같은 열쇠) ← " + ownerGuests.Count);
        Check(new NpcContextBuilder(personas) { IncludeGuestInPrefetch = false }.PrefetchTemplates(ownerState).Count(r => r.Input == NpcInputs.Visit) == 0, "IncludeGuestInPrefetch 를 끄면 손님 견본 없이");
        Check(withNaming.Count(r => r.Input == NpcInputs.Name) == builder.PrefetchNamingTemplates(ownerState).Count && builder.PrefetchNamingTemplates(ownerState).Count > 0
                && withNaming.Skip(templates.Count + 3).All(r => r.Input == NpcInputs.Name), "주인 장면 미리 만들기에 이름 짓기 견본도 듦 (맨 뒤)");
        // 9일 흐려짐은 오래 방치라 마저 닦는 견본은 없다 (5개)
        Check(templates.Count == 5 && templates[0].FindFact(NpcFactKeys.TimeOfDay) == "낮" && templates[0].Nickname == null && templates[0].AddressName == NpcAddress.Stranger
                && templates.Count(r => r.Input == NpcInputs.Care) == 3,
                "주인: 선명도를 알면 탭 인사·안부와 정화 세 상태(선명·흐려짐·재봉인), 5개를 견본(낮·발굴자)으로 만듦 ← " + templates.Count);
        NpcContextInput realState = Owner(8, NpcInputs.Tap, "FADED", 9);
        realState.Now = Today.AddHours(20);
        realState.Nickname = "도윤";
        realState.VisitDates = new List<DateTime>();
        for (int d = 0; d < 12; d++)
        {
            realState.VisitDates.Add(Today.AddDays(-d));
        }
        Check(NpcLineCache.TemplateKeyOf(templates[0]) == NpcLineCache.TemplateKeyOf(builder.Build(realState).Request), "서버 값이 온 뒤 빌더가 만든 요청은 견본과 같은 열쇠");
        Check(builder.PrefetchTemplates(Owner(8, NpcInputs.Tap, null, null)).Count(r => r.Input != NpcInputs.Name && r.Input != NpcInputs.Visit) == 1, "선명도를 모르면 탭 인사만 (이름 짓기·손님 견본 빼고)");
        // IncludeNamingInPrefetch 만 끈다 — 손님 견본까지 끄면 이름 짓기 견본이 정말 빠졌는지(손님 견본은 그대로인지)를 따로 보지 못한다 (CodeRabbit 리뷰)
        var noNamingBuilder = new NpcContextBuilder(personas) { IncludeNamingInPrefetch = false };
        List<ReactionRequest> noNaming = noNamingBuilder.PrefetchTemplates(ownerState);
        Check(noNaming.Count(r => r.Input == NpcInputs.Name) == 0 && noNaming.Count(r => r.Input == NpcInputs.Visit) == 3 && noNaming.Count == 5 + 3,
                "IncludeNamingInPrefetch 를 끄면 예전처럼 이름 짓기 견본 없이 (손님 견본 셋은 그대로) ← " + noNaming.Count);
        List<ReactionRequest> guestTemplates = builder.PrefetchTemplates(Guest(8, NpcInputs.Visit, null));
        Check(guestTemplates.Count == 3 && guestTemplates[0].Candidates[0].ActionId == NpcActions.WanderGreet && guestTemplates[1].Candidates[0].ActionId == NpcActions.WanderRecall
                && guestTemplates[2].Candidates[0].ActionId == NpcActions.WanderRecall && guestTemplates[2].Situation == NpcLineChecks.SameDayRevisitSituation,
                "손님: 처음 온 친구(인사)·단골(알아보기)·같은 날 다시 온 친구(알아보기) 견본 셋 ← " + guestTemplates.Count);
    }

    private static void CheckSpeechFix(string expectedPath)
    {
        Console.WriteLine("=== 말투 다듬기 ===");
        var expected = (Dictionary<string, object>)Json.DeserializeObject(ReadText(expectedPath));
        object raw;
        if (!expected.TryGetValue("_speechSamples", out raw))
        {
            Check(false, "기준 json 에 말투 다듬기 예문(_speechSamples)이 없음");
            return;
        }
        int same = 0;
        int total = 0;
        foreach (Dictionary<string, object> sample in ((IEnumerable)raw).Cast<Dictionary<string, object>>())
        {
            total++;
            string label = (string)sample["label"], line = (string)sample["line"], want = (string)sample["want"];
            string call = sample.ContainsKey("call") ? (string)sample["call"] : null;
            bool noRecord = sample.ContainsKey("noRecord");
            string got = sample.ContainsKey("self") ? NpcLineChecks.NormalizeSpeech(line, label, (string)sample["self"])
                    : sample.ContainsKey("oneSentence") ? NpcLineChecks.KeepOneSentence(line, (bool)sample["needsAsk"]) : noRecord ? NpcLineChecks.NormalizeSpeech(line, label, null, null, null, null, "발굴자", true)
                    : call == null ? NpcLineChecks.NormalizeSpeech(line, label) : NpcLineChecks.NormalizeSpeech(line, label, null, null, null, null, call);
            if (got == want)
            {
                same++;
            }
            else
            {
                Check(false, "[" + label + "] " + line + "\n      run.py: " + want + "\n      C#    : " + got);
            }
        }
        Check(total > 0 && same == total, "run.py 와 같은 결과: " + same + "/" + total);
        Console.WriteLine("run.py 와 같은 말투 다듬기: " + same + "/" + total);

        // 규칙 함수(인사 꼬리·부탁 꼴·플레이어 이름 지움·자기 솜씨·끊긴 말·남 얘기 이름·뒤바뀐 주체·인사 사정)도 run.py 와 같은 결과인지
        object fnRaw;
        if (!expected.TryGetValue("_fnSamples", out fnRaw))
        {
            Check(false, "기준 json 에 규칙 함수 예문(_fnSamples)이 없음");
            return;
        }
        int fnSame = 0;
        int fnTotal = 0;
        var ownThings = new List<string> { "자개", "옻칠", "몸" };
        foreach (Dictionary<string, object> sample in ((IEnumerable)fnRaw).Cast<Dictionary<string, object>>())
        {
            fnTotal++;
            string fn = (string)sample["fn"], line = (string)sample["line"], arg = (string)sample["arg"], want = (string)sample["want"], got;
            switch (fn)
            {
                case "greetingTail": got = NpcLineChecks.FixGreetingTail(line); break;
                case "cleanAsk": got = NpcLineChecks.IsCleanAsk(line) ? "true" : "false"; break;
                case "dropPlayer": got = NpcLineChecks.DropPlayerReference(line, arg); break;
                case "craft": got = NpcLineChecks.FixCraftSpectator(NpcLineChecks.FixOwnPossessive(line, ownThings)); break;
                case "ownShort": got = NpcLineChecks.FixOwnPossessive(line, new List<string> { "몸", "모자", "볼", "배", "다리", "석류", "귀", "모습" }); break;
                case "ownAlias": got = NpcLineChecks.FixOwnPossessive(line, new List<string> { "몸", "향", "연꽃", "깃", "리본", "모습" }); break;
                case "incomplete": got = NpcLineChecks.IncompleteEnding(line, arg.Length == 0 ? null : arg) ?? ""; break;
                case "thirdPerson": got = NpcLineChecks.PlayerThirdPerson(line, arg) ?? ""; break;
                case "reversed": got = NpcLineChecks.ReversedCall(line, arg) ?? ""; break;
                case "probe": got = NpcLineChecks.GreetingProbe(line, arg) ?? ""; break;
                case "subject": got = NpcLineChecks.SubjectContradiction(line, ownThings) ?? ""; break;
                case "narrationKept": got = NpcLineChecks.NarrationKept(line, arg) ? "true" : "false"; break;
                case "craftPraise": got = NpcLineChecks.CraftPraise(line, arg) ?? ""; break;
                case "bareOwn": got = NpcLineChecks.FixBareOwnThing(line, new List<string> { "자개", "옻칠", "몸", "무늬", "반짝임", "빛", "모습" }); break;
                case "recallFragment": got = NpcLineChecks.FixRecallFragment(line); break;
                case "pronouns": got = NpcLineChecks.DropPlayerReference(NpcLineChecks.PlayerPronounsToName(line, arg), arg); break;
                case "finalRule": got = FinalRuleSample(line); break;
                case "callPlain": got = NpcLineChecks.CallPlain(line, arg, 15 + NpcOutputValidator.LengthTolerance) ?? ""; break;
                case "selfName": got = NpcLineChecks.ContainsSelfName(line, arg) ? "true" : "false"; break;
                case "selfAsOther": got = NpcLineChecks.SelfAsOther(line) ?? ""; break;
                case "lateInterjection": got = NpcLineChecks.LateInterjection(line) ?? ""; break;
                case "lineFlow": got = NpcLineChecks.FixLineFlow(line, "반말"); break;
                case "greetingWord": got = NpcLineChecks.IsGreetingWord(line) ? "true" : "false"; break;
                case "starterPrefix": got = NpcLineChecks.FixStarterPrefix(line, arg); break;
                case "firstVisit": got = NpcLineChecks.FixLongAbsence(line, "오늘"); break;
                case "thisWay": got = NpcLineChecks.AbsenceToThisWay(line, int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)); break;
                case "longAbsence":
                    {
                        int bar = arg.LastIndexOf('|');
                        got = NpcLineChecks.FixLongAbsence(line, arg.Substring(0, bar), int.Parse(arg.Substring(bar + 1), System.Globalization.CultureInfo.InvariantCulture));
                        break;
                    }
                case "noRecord": got = NpcLineChecks.FixNoRecord(line, int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)); break;
                case "thanks":
                    {
                        string[] parts = arg.Split('|');
                        var recentThanks = new List<string>(parts.Skip(1));
                        Func<string, bool> usable = null;
                        if (recentThanks.Count > 0)
                        {
                            usable = text => !PromptAssembler.FindRepeat(text, recentThanks).HasValue;
                        }
                        got = NpcLineChecks.KeepThanksSentences(line, int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), null, usable);
                        break;
                    }
                case "thanksTo":
                    {
                        string[] parts = arg.Split('|');
                        got = NpcLineChecks.KeepThanksSentences(line, int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), null, null, parts[0]);
                        break;
                    }
                case "forgot":
                    got = NpcRequestManager.ForgotLineAt(int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture),
                            line.Length > 0 ? new List<string>(line.Split('|')) : new List<string>());
                    break;
                case "visitorAttitude": got = PromptAssembler.VisitorAttitude(line, arg == "regular"); break;
                case "modelView": got = NpcLineChecks.ModelView(line, arg.Length > 0 ? arg : null); break;
                case "dropRecall": got = PromptAssembler.DropRecallSentence(line); break;
                case "dropLongGap": got = PromptAssembler.DropLongGap(line); break;
                case "relicAsOther":
                    {
                        string[] parts = arg.Split('|');
                        var relicPersona = new Persona { origin = parts[0], ownThings = new List<string>(parts[1].Split(',')) };
                        got = NpcLineChecks.RelicAsOther(line, relicPersona, NpcActions.Greet) ?? "";
                        break;
                    }
                default: got = "(알 수 없는 함수 " + fn + ")"; break;
            }
            if (got == want)
            {
                fnSame++;
            }
            else
            {
                Check(false, "[" + fn + "] " + line + " (" + arg + ")\n      run.py: " + want + "\n      C#    : " + got);
            }
        }
        Check(fnTotal > 0 && fnSame == fnTotal, "규칙 함수가 run.py 와 같은 결과: " + fnSame + "/" + fnTotal);
        Console.WriteLine("run.py 와 같은 규칙 함수: " + fnSame + "/" + fnTotal);

        // 뜻대로 고치는지 (run.py 와 같아도 둘 다 틀릴 수 있다)
        string[][] cases =
        {
            new[] { "반말", "관리해 주셔서 정말 고마워요!", "관리해 줘서 정말 고마워!" },
            new[] { "반말", "주인아, 어디 가요?", "어디 가?" },
            new[] { "반말", "이틀 전 닦아주신 덕분에 선명해졌어요.", "이틀 전 닦아준 덕분에 선명해졌어." },
            new[] { "반말", "오늘은 순찰 좀 같이 가실래요?", "오늘은 순찰 좀 같이 갈래?" },
            new[] { "반말", "네가 정말 공 들이셨구나.", "네가 정말 공 들였구나." },
            new[] { "반말", "좋은 곳에 오셨구나, 인사드려요.", "좋은 곳에 왔구나, 인사해." },
            new[] { "반말", "부탁드려요, 조심해 주세요~", "부탁해, 조심해 줘~" },
            new[] { "반말", "혹시 한 번 더 닦아주시면 좋겠어요.", "혹시 한 번 더 닦아줘." },
            new[] { "반말", "안녕하세요, 순찰 나왔습니다!", "안녕, 순찰 나왔어!" },
            new[] { "반말", "주인님, 고마워! 오늘도 반가워, 주인님.", "고마워! 오늘도 반가워." },
            new[] { "반말", "응, 주인님이 왔네! 손님, 구경해.", "응, 네가 왔네! 친구, 구경해." },
            new[] { "반말", "집주인이 왔어. 주인공이야.", "집주인이 왔어. 주인공이야." },
            new[] { "반말", "손님께서 오셨네요. 손님께 인사할게요.", "친구가 왔네. 친구한테 인사할게." },
            new[] { "반말", "좋은 하루 보내세요.", "좋은 하루 보내." },
            new[] { "반말", "닦아달라고 부탁해.", "닦아 줘." },
            new[] { "반말", "한 번 더 닦아 달라고 부탁드려요.", "한 번 더 닦아 줘." },
            new[] { "반말", "어서 왔어!", "어서 와!" },
            // 2026-11-26 기기 시험(ver8): 목록에 없던 어미 — 고치지 못하면 금칙어(어서왔)로 버려졌다
            new[] { "반말", "어서 왔니?", "어서 와!" },
            new[] { "반말", "어서 왔군, 하늘아!", "어서 와, 하늘아!" },
            new[] { "반말", "어서 왔다니, 반가워!", "어서 와, 반가워!" },
            new[] { "반말", "어서 왔으니 반가워!", "어서 와, 반가워!" },
            new[] { "반말", "어서 왔잖아!", "어서 와!" },
            new[] { "반말", "어서 와라, 하늘아!", "어서 와, 하늘아!" },
            new[] { "반말", "어서 왔지만 반가워.", "어서 왔지만 반가워." },
            new[] { "반말", "한 번 더 닦아 달라고 부탁했다.", "한 번 더 닦아 줘." },
            new[] { "반말", "닦아 달라고 말했어.", "닦아 줘." },
            new[] { "반말", "닦아 달라고 부탁드립니다.", "닦아 줘." },
            new[] { "반말", "나는 친구입니다.", "나는 친구야." },
            new[] { "반말", "이건 책입니다.", "이건 책이야." },
            new[] { "반말", "손님이 왔어. 손님은 좋아. 손님을 반겨. 손님과 놀자.", "친구가 왔어. 친구는 좋아. 친구를 반겨. 친구와 놀자." },
            new[] { "반말", "손님이라서 왔어. 손님이야.", "친구라서 왔어. 친구야." },
            new[] { "반말", "다시는 안 늦을게. 같이 놀자!", "다시는 안 늦을게. 같이 놀자!" },
            new[] { "반말", "마시고 가. 도시는 커.", "마시고 가. 도시는 커." },
            new[] { "반말", "안녕하신가, 주신다고 했어.", "안녕하신가, 주신다고 했어." },
            new[] { "반말", "주신 덕분에 좋아. 오신 분은 누구야?", "준 덕분에 좋아. 온 분은 누구야?" },
            new[] { "반말", "내려주셔도 돼요.", "내려줘도 돼." },
            new[] { "반말", "고마워, 관리해줘서 고마워", "관리해줘서 고마워" },
            new[] { "반말", "고마워! 관리해줘서 고마워~", "관리해줘서 고마워~" },
            new[] { "반말", "관리해줘서 고마워, 고마워!", "관리해줘서 고마워." },
            new[] { "반말", "안녕하십네다! 반가워.", "안녕! 반가워." },
            new[] { "반말", "필요해요? 중요한 거야.", "필요해? 중요한 거야." },
            new[] { "반말", "주인아저씨, 요즘 어때?", "주인아저씨, 요즘 어때?" },
            new[] { "하오체", "안녕하옵니까, 주인님.", "안녕하시오." },
            new[] { "하오체", "성실하게 모시겠습니다.", "성실하게 모시겠소." },
            new[] { "하오체", "어서 오세요. 수행원입니다.", "어서 오시오. 수행원이오." },
            new[] { "하게체", "관리해 주셔서 감사합니다.", "관리해 줘서 감사하네." },
            new[] { "하게체", "좋은 하루 보내세요, 또 오셨습니까?", "좋은 하루 보내시게, 또 오셨는가?" },
            new[] { "해요체", "고마워요, 닦아 주셔서 감사합니다.", "고마워요, 닦아 주셔서 감사합니다." }
        };
        foreach (string[] c in cases)
        {
            string got = NpcLineChecks.NormalizeSpeech(c[1], c[0]);
            Check(got == c[2], "[" + c[0] + "] " + c[1] + " → " + c[2] + (got == c[2] ? "" : " ← " + got));
        }
        Check(NpcLineChecks.NormalizeSpeech(null, "반말") == null && NpcLineChecks.NormalizeSpeech("고마워요", null) == "고마워요",
                "빈 대사·어미 규칙 없는 도깨비는 그대로");
    }

    private static void CheckManager(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 요청 관리자 ===");
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions),
                new NpcOutputValidator(new NpcLineFilter(forbidden)));
        // 같은 답을 거듭 돌려주는 시험이라 최근 대사 기억은 끈다 (같은 대사 막기는 CheckEnforcement 에서 본다)
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromMilliseconds(300), RecentLineCount = 0 };
        string hello = Out("greet", "player", "어흠, 오셨구려.");

        // 기본 대사로 대신하는 경우
        NpcResponse r = Ask(manager, Tap(8));
        Check(r.ShouldShow && r.UsedFallback && r.SlmAttempt == null && backend.Calls == 0 && r.Note.Contains("준비"),
                "모델이 안 올라왔으면 SLM 을 부르지 않고 기본 대사 ← " + r.Note);
        slm.LoadAsync(CancellationToken.None).Wait();

        backend.Reply = hello;
        ReactionRequest request = Tap(8);
        r = Ask(manager, request);
        Check(r.ShouldShow && !r.UsedFallback && r.Reaction.Source == ReactionSource.Slm && r.Reaction.Line == "어흠, 오셨구려.",
                "SLM 이 검사를 통과하면 그 대사 ← " + r.Note);
        Check(!string.IsNullOrEmpty(request.RequestId) && r.Reaction.RequestId == request.RequestId
                && !string.IsNullOrEmpty(request.InteractionId), "RequestId 와 InteractionId 를 붙임");
        ReactionRequest keep = Tap(8);
        keep.InteractionId = "tap-1";
        Ask(manager, keep);
        Check(keep.InteractionId == "tap-1", "부르는 쪽이 정한 InteractionId 는 그대로");

        manager.SlmEnabled = false;
        int calls = backend.Calls;
        r = Ask(manager, Tap(8));
        Check(r.UsedFallback && r.SlmAttempt == null && backend.Calls == calls && r.Note.Contains("꺼짐"),
                "SLM 을 끈 기기(저사양)는 처음부터 기본 대사 ← " + r.Note);
        manager.SlmEnabled = true;
        r = Ask(new NpcRequestManager(null, rule), Tap(8));
        Check(r.UsedFallback && r.SlmAttempt == null, "모델 없는 빌드(SLM 생성기 null)도 기본 대사");

        backend.Reply = Out("greet", "player", "……손대지 마.");
        r = Ask(manager, Tap(8));
        Check(r.UsedFallback && r.SlmAttempt.FailReason == FailReason.InvalidOutput && r.Note.Contains("Forbidden"),
                "출력 검사에 걸리면 기본 대사 ← " + r.Note);
        backend.Reply = hello;
        r = Ask(manager, Tap(NoPersonaRelic));
        Check(r.UsedFallback && r.SlmAttempt.FailReason == FailReason.Unsupported
                && lines.fallback.FindLines(NpcActions.Greet, "").Contains(r.Reaction.Line),
                "페르소나 없는 도깨비는 기본(fallback) 대사 ← " + r.Reaction.Line);
        backend.Throw = new InvalidOperationException("런타임 오류");
        r = Ask(manager, Tap(8));
        Check(r.UsedFallback && r.SlmAttempt.FailReason == FailReason.Error && r.Note.Contains("런타임 오류"), "런타임 오류면 기본 대사");
        backend.Throw = null;
        r = Ask(new NpcRequestManager(new ThrowingGenerator(), rule), Tap(8));
        Check(r.UsedFallback && r.SlmAttempt.FailReason == FailReason.Error, "생성기가 예외를 던져도 기본 대사 (요청 관리자는 예외를 던지지 않음)");
        // 상태(IsReady)를 읽다 예외가 나도: 정해진 대사·대사 없음은 상태를 읽지 않고 그대로, SLM 을 쓸 요청은 기본 대사, 미리 읽기는 그냥 끝남
        var readyThrows = new ReadyThrowsGenerator();
        var readyThrowsManager = new NpcRequestManager(readyThrows, rule);
        ReactionRequest storyWhenReadyThrows = Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory);
        storyWhenReadyThrows.Facts.Add(new Fact(NpcFactKeys.StoryIndex, "1"));
        // 요청 관리자가 예외를 던지면 시험 전체가 멈추지 않고 이 검사가 틀렸다고 적도록 Ok 로 받는다
        Task<NpcResponse> askStory = readyThrowsManager.RequestAsync(storyWhenReadyThrows);
        r = Ok(askStory, 3000) ? askStory.Result : null;
        Check(r != null && r.ShouldShow && r.Note == NpcRequestManager.FixedLinesNote,
                "상태를 못 읽는 생성기라도 이야기(정해진 대사)는 그대로 ← " + (r != null ? r.Note : "예외·시간 초과"));
        Task<NpcResponse> askTap = readyThrowsManager.RequestAsync(Tap(8));
        r = Ok(askTap, 3000) ? askTap.Result : null;
        Check(r != null && r.ShouldShow && r.UsedFallback && r.Note.Contains("준비되지 않음") && readyThrows.Generated == 0,
                "상태를 못 읽는 생성기면 모델을 부르지 않고 기본 대사 (예외를 던지지 않음) ← " + (r != null ? r.Note : "예외·시간 초과"));
        Task readyThrowsPrepare = readyThrowsManager.PrepareAsync(8);
        Check(Ok(readyThrowsPrepare, 1000), "상태를 못 읽는 생성기라도 PrepareAsync 는 예외 없이 끝남");

        // 이야기는 SLM 을 부르지 않고 정해진 이야기 대사를 차례로
        calls = backend.Calls;
        ReactionRequest story = Request(8, InteractionMode.Owner, NpcInputs.ListenStory, NpcActions.TellStory);
        story.Facts.Add(new Fact(NpcFactKeys.StoryIndex, "1"));
        r = Ask(manager, story);
        Check(r.ShouldShow && r.Reaction.Source == ReactionSource.Rule && r.SlmAttempt == null && backend.Calls == calls
                && r.Note == NpcRequestManager.FixedLinesNote && r.Reaction.Line == lines.Find(8).stories[1],
                "이야기는 SLM 을 부르지 않고 story_index 번째 이야기 대사 ← " + r.Note);

        // 길어서 잘라 낸 SLM 대사는 Note 에 적힌다
        backend.Reply = Out("greet", "player", "어흠, 오셨구려. 오늘 밤 순찰도 이상 없었으니 걱정 마시고 편히 쉬시되 문단속은 꼭 하시구려. 이 몸이 지키겠소.");
        r = Ask(manager, Tap(8));
        Check(r.ShouldShow && !r.UsedFallback && r.Reaction.Line == "어흠, 오셨구려." && (r.Note ?? "").StartsWith("SLM (긴 대사를"),
                "긴 SLM 대사는 버리지 않고 앞 문장만 ← " + r.Note);
        backend.Reply = hello;

        // 시간 초과
        string late = hello;
        backend.Delayed = c => Task.Delay(2000).ContinueWith(_ => late);   // 취소를 무시하는 런타임
        Stopwatch watch = Stopwatch.StartNew();
        r = Ask(manager, Tap(8));
        watch.Stop();
        Check(r.UsedFallback && r.SlmAttempt.FailReason == FailReason.Cancelled && r.Note.Contains("시간 초과"),
                "시간 초과면 기본 대사 ← " + r.Note);
        Check(watch.ElapsedMilliseconds < 1500, "런타임이 취소를 무시해도 시간 초과 뒤 기다리지 않음 ← " + watch.ElapsedMilliseconds + "ms");
        backend.Delayed = async c =>
        {
            await Task.Delay(2000, c);
            return late;
        };
        r = Ask(manager, Tap(8));
        Check(r.UsedFallback && r.Note.Contains("시간 초과"), "취소에 반응하는 런타임도 시간 초과면 기본 대사");

        // 아무것도 띄우지 않는 경우
        var screen = new CancellationTokenSource();
        screen.CancelAfter(100);
        r = manager.RequestAsync(Tap(8), screen.Token).Result;
        Check(!r.ShouldShow && r.Note.Contains("부르는 쪽"), "SLM 을 기다리는 중 화면을 닫으면 기본 대사 없이 버림 ← " + r.Note);
        var closed = new CancellationTokenSource();
        closed.Cancel();
        calls = backend.Calls;
        r = manager.RequestAsync(Tap(8), closed.Token).Result;
        Check(!r.ShouldShow && backend.Calls == calls, "이미 취소된 요청은 모델을 부르지 않고 버림");

        int count = 0;
        backend.Delayed = c => Interlocked.Increment(ref count) == 1
                ? Task.Delay(1000).ContinueWith(_ => late)
                : Task.FromResult(late);
        Task<NpcResponse> older = manager.RequestAsync(Tap(8));
        Task<NpcResponse> newer = manager.RequestAsync(Tap(8));
        Check(!older.Result.ShouldShow && older.Result.Note.Contains("새 요청"), "같은 도깨비에게 새 요청이 오면 옛 요청은 버림 ← " + older.Result.Note);
        Check(newer.Result.ShouldShow && newer.Result.Reaction.Source == ReactionSource.Slm, "새 요청은 그대로 띄움");

        backend.Delayed = c => Task.Delay(1000).ContinueWith(_ => late);
        Task<NpcResponse> pending = manager.RequestAsync(Tap(8));
        manager.Cancel(8);
        Check(!pending.Result.ShouldShow && pending.Result.Note.Contains("전환"), "NPC 전환(Cancel)이면 버림 ← " + pending.Result.Note);
        Task<NpcResponse> first = manager.RequestAsync(Tap(8));
        Task<NpcResponse> second = manager.RequestAsync(Tap(9));
        manager.CancelAll();
        Check(!first.Result.ShouldShow && !second.Result.ShouldShow, "CancelAll(화면 종료)이면 모두 버림");
        manager.Cancel(5);
        Check(true, "진행 중인 요청이 없는 도깨비를 Cancel 해도 괜찮음");

        string both = Out("greet", "player", "반가워!");
        backend.Delayed = c => Task.Delay(50).ContinueWith(_ => both);
        Task<NpcResponse> eight = manager.RequestAsync(Tap(8));
        Task<NpcResponse> nine = manager.RequestAsync(Tap(9));
        Check(eight.Result.ShouldShow && nine.Result.ShouldShow && !eight.Result.UsedFallback && !nine.Result.UsedFallback,
                "다른 도깨비끼리는 서로 밀어내지 않음 (손님 관람 말풍선)");
        backend.Delayed = null;

        // 시스템 프롬프트 미리 읽기 (탭해 확대할 때)
        string horseSystem = new PromptAssembler(personas, actions).SystemFor(8);
        backend.Prepared.Clear();
        Check(manager.PrepareAsync(8).Wait(1000) && backend.Prepared.Count == 1 && backend.Prepared[0] == horseSystem,
                "PrepareAsync: 그 도깨비의 시스템 메시지를 모델에 미리 읽힘");
        Ask(manager, Tap(8));
        Check(backend.LastPrompt.System == horseSystem, "이어지는 요청의 시스템 메시지가 미리 읽힌 것과 글자 하나까지 같음");
        Check(manager.PrepareAsync(NoPersonaRelic).Wait(1000) && backend.Prepared.Count == 1, "페르소나 없는 도깨비는 미리 읽지 않음");
        manager.SlmEnabled = false;
        Task<NpcPrepareOutcome> offPrepare = manager.PrepareAsync(8);
        Check(offPrepare.Wait(1000) && backend.Prepared.Count == 1 && offPrepare.Result == NpcPrepareOutcome.Skipped, "SLM 을 끈 기기는 미리 읽지 않음 (Skipped)");
        manager.SlmEnabled = true;
        Check(new NpcRequestManager(null, rule).PrepareAsync(8).Wait(1000), "모델 없는 빌드도 PrepareAsync 는 바로 끝남");

        backend.PrepareDelay = TimeSpan.FromSeconds(3);
        int cancelled = backend.PrepareCancelled;
        Task<NpcPrepareOutcome> prepare = manager.PrepareAsync(8);
        Ask(manager, Tap(9));
        Check(prepare.Wait(1000) && backend.PrepareCancelled == cancelled + 1 && prepare.Result == NpcPrepareOutcome.Cancelled
                && manager.LastPrepareOutcome == NpcPrepareOutcome.Cancelled, "다른 도깨비의 요청이 오면 미리 읽기를 멈춤 (Cancelled)");
        prepare = manager.PrepareAsync(5);
        Task<NpcResponse> sameSpirit = manager.RequestAsync(Tap(5));
        Check(sameSpirit.Wait(1000) && !prepare.IsCompleted, "같은 도깨비의 요청은 미리 읽기를 멈추지 않음");
        Task<NpcPrepareOutcome> other = manager.PrepareAsync(6);
        Check(prepare.Wait(1000) && backend.PrepareCancelled == cancelled + 2, "다른 도깨비를 미리 읽으면 앞의 것을 멈춤");
        manager.Cancel(6);
        Check(other.Wait(1000) && backend.PrepareCancelled == cancelled + 3, "NPC 전환(Cancel)이면 그 도깨비의 미리 읽기를 멈춤");
        prepare = manager.PrepareAsync(9);
        manager.CancelAll();
        Check(prepare.Wait(1000) && backend.PrepareCancelled == cancelled + 4, "CancelAll 이면 미리 읽기도 멈춤");
        backend.PrepareDelay = TimeSpan.Zero;
        backend.PrepareThrow = new InvalidOperationException("모델 오류");
        prepare = manager.PrepareAsync(8);
        // 실패는 '이미 읽힘'(Completed)과 다르게 돌려준다 — 기기 시험이 실패한 미리 읽기를 끝난 것으로 세지 않게 (CodeRabbit 리뷰)
        Check(prepare.Wait(1000) && prepare.Status == TaskStatus.RanToCompletion && prepare.Result == NpcPrepareOutcome.Failed
                && manager.LastPrepareOutcome == NpcPrepareOutcome.Failed, "미리 읽기가 실패해도 예외를 던지지 않고 Failed 를 돌려줌");
        backend.PrepareThrow = null;
        prepare = manager.PrepareAsync(8);
        Check(prepare.Wait(1000) && prepare.Result == NpcPrepareOutcome.Completed && manager.LastPrepareOutcome == NpcPrepareOutcome.Completed,
                "끝까지 마친 미리 읽기는 Completed");

        calls = backend.Calls;
        r = Ask(manager, Request(8, InteractionMode.Owner, NpcInputs.Tap));
        Check(!r.ShouldShow && backend.Calls == calls && r.Note.Contains("후보"), "후보가 없으면 아무 생성기도 부르지 않고 버림");
        bool threw = false;
        try
        {
            manager.RequestAsync(null);
        }
        catch (ArgumentNullException)
        {
            threw = true;
        }
        Check(threw, "요청이 null 이면 바로 ArgumentNullException");
    }

    // ---------- LM Studio 백엔드 ----------

    private static void CheckLmStudio(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== LM Studio 백엔드 (가짜 서버) ===");
        string models = "{\"data\":[{\"id\":\"kanana-1.5-2.1b-instruct-2505\"},{\"id\":\"google/gemma-4-e2b\"}],\"object\":\"list\"}";
        string reply = "{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠, 오셨구려.\"}";
        var server = new FakeHttp();
        server.Respond = (path, body, ct) => Task.FromResult(path == "/v1/models" ? Http(HttpStatusCode.OK, models) : Http(HttpStatusCode.OK, Chat(reply, 0)));
        // JSON 스키마를 넘기는 길을 보려고 켠다 (기본은 2026-12-09 부터 끔 — CheckFormatPairing1209)
        var backend = new LmStudioModelBackend(new LmStudioOptions { BaseUrl = "http://test:1234/", UseJsonSchema = true }, server);
        var assembler = new PromptAssembler(personas, actions);
        NpcPrompt prompt = assembler.Build(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));

        Check(!backend.IsLoaded, "처음에는 IsLoaded false");
        bool refused = false;
        try
        {
            backend.CompleteAsync(prompt, CancellationToken.None).Wait();
        }
        catch (AggregateException e)
        {
            refused = e.GetBaseException() is InvalidOperationException;
        }
        Check(refused, "올리기 전에 부르면 InvalidOperationException");

        backend.LoadAsync(CancellationToken.None).Wait();
        Check(backend.IsLoaded, "모델이 목록에 있으면 IsLoaded");
        Check(server.Paths.Count == 2 && server.Paths[0] == "/v1/models" && server.Paths[1] == "/v1/chat/completions",
                "LoadAsync 는 모델 목록 확인 + 짧은 호출로 모델을 올림 ← " + string.Join(", ", server.Paths.ToArray()));
        var warm = (Dictionary<string, object>)Json.DeserializeObject(server.Bodies[1]);
        Check(Convert.ToInt32(warm["max_tokens"]) == 8 && !warm.ContainsKey("response_format"), "올리기 호출은 짧게, 형식 제약 없이");

        string raw = backend.CompleteAsync(prompt, CancellationToken.None).Result;
        Check(raw == reply, "모델이 낸 글을 고치지 않고 돌려줌");
        var sent = (Dictionary<string, object>)Json.DeserializeObject(server.Bodies[server.Bodies.Count - 1]);
        var messages = ((IEnumerable)sent["messages"]).Cast<Dictionary<string, object>>().ToList();
        Check((string)sent["model"] == "kanana-1.5-2.1b-instruct-2505" && (bool)sent["stream"] == false, "모델 이름(기본 kanana), stream false");
        Check(messages.Count == 2 && (string)messages[0]["role"] == "system" && (string)messages[0]["content"] == prompt.System
                && (string)messages[1]["role"] == "user" && (string)messages[1]["content"] == prompt.User,
                "시스템·사용자 메시지가 프롬프트와 글자 하나까지 같음 (따옴표·줄바꿈 이스케이프)");
        Check(Convert.ToDouble(sent["temperature"]) == 0.7 && Convert.ToInt32(sent["max_tokens"]) == 40
                && (string)sent["reasoning_effort"] == "none", "생성 설정이 시험과 같음 (온도 0.7, 40토큰, 생각 끔)");
        var format = (Dictionary<string, object>)sent["response_format"];
        var schemaSent = ((Dictionary<string, object>)format["json_schema"])["schema"];
        Check((string)format["type"] == "json_schema"
                && Json.Serialize(schemaSent) == Json.Serialize(Json.DeserializeObject(prompt.JsonSchema)), "JSON 스키마 형식 제약을 넘김");
        Check(!sent.ContainsKey("seed"), "seed 는 정했을 때만");
        Check(backend.LastCall != null && backend.LastCall.PromptTokens == 321 && backend.LastCall.CompletionTokens == 21
                && backend.LastCall.ReasoningTokens == 0, "토큰 수를 LastCall 에 남김");

        LmStudioCall completed = backend.LastCall;
        backend.PrepareAsync(prompt.System, CancellationToken.None).Wait();
        var primed = (Dictionary<string, object>)Json.DeserializeObject(server.Bodies[server.Bodies.Count - 1]);
        var primedMessages = ((IEnumerable)primed["messages"]).Cast<Dictionary<string, object>>().ToList();
        Check((string)primedMessages[0]["content"] == prompt.System && (string)primedMessages[1]["content"] == NpcPrompt.PrepareUser
                && Convert.ToInt32(primed["max_tokens"]) == 1 && !primed.ContainsKey("response_format"),
                "PrepareAsync: 같은 시스템 메시지로 1토큰만, 형식 제약 없이");
        Check(backend.LastCall == completed && backend.LastPrepare != null, "미리 읽기는 LastCall 을 덮지 않고 LastPrepare 에 남김");

        var quiet = new LmStudioModelBackend(new LmStudioOptions { UseJsonSchema = false, DisableThinking = false, Seed = 7, WarmUp = false }, server);
        quiet.LoadAsync(CancellationToken.None).Wait();
        quiet.CompleteAsync(prompt, CancellationToken.None).Wait();
        var plain = (Dictionary<string, object>)Json.DeserializeObject(server.Bodies[server.Bodies.Count - 1]);
        Check(!plain.ContainsKey("response_format") && !plain.ContainsKey("reasoning_effort") && Convert.ToInt32(plain["seed"]) == 7,
                "설정으로 형식 제약·생각 끄기를 빼고 seed 를 넣을 수 있음");

        // 채팅 틀이 시스템 메시지를 빼먹는 모델(EXAONE 4.0): 사용자 메시지 앞에 붙여 한 메시지로 보낸다
        var merged = new LmStudioModelBackend(new LmStudioOptions { SystemInUser = true, WarmUp = false }, server);
        merged.LoadAsync(CancellationToken.None).Wait();
        merged.CompleteAsync(prompt, CancellationToken.None).Wait();
        var one = (Dictionary<string, object>)Json.DeserializeObject(server.Bodies[server.Bodies.Count - 1]);
        var oneMessages = ((IEnumerable)one["messages"]).Cast<Dictionary<string, object>>().ToList();
        Check(oneMessages.Count == 1 && (string)oneMessages[0]["role"] == "user"
                && (string)oneMessages[0]["content"] == prompt.System + "\n\n" + prompt.User,
                "SystemInUser: 시스템 메시지를 사용자 메시지 앞에 붙여 사용자 메시지 하나로 보냄");
        merged.PrepareAsync(prompt.System, CancellationToken.None).Wait();
        var mergedPrime = (Dictionary<string, object>)Json.DeserializeObject(server.Bodies[server.Bodies.Count - 1]);
        string primeText = (string)((IEnumerable)mergedPrime["messages"]).Cast<Dictionary<string, object>>().Single()["content"];
        Check(primeText == prompt.System + "\n\n" + NpcPrompt.PrepareUser && (prompt.System + "\n\n" + prompt.User).StartsWith(prompt.System + "\n\n"),
                "SystemInUser: 미리 읽기도 같은 앞부분(시스템 메시지 + 빈 줄)으로 보냄");
        merged.Dispose();
        Check(new LmStudioOptions().BaseUrl == "http://127.0.0.1:1234",
                "기본 주소는 127.0.0.1 (localhost 는 Windows 에서 IPv6 를 먼저 시도해 요청마다 약 2초 늦음)");

        // 오류
        Check(LoadError(new LmStudioOptions { Model = "없는-모델" }, server).Contains("google/gemma-4-e2b"),
                "모델이 없으면 있는 모델 이름을 알려 줌");
        var down = new FakeHttp();
        down.Respond = (path, body, ct) => { throw new HttpRequestException("연결 거부"); };
        Check(LoadError(new LmStudioOptions(), down).Contains("Developer 탭"), "서버가 꺼져 있으면 켜라고 알려 줌");
        server.Respond = (path, body, ct) => Task.FromResult(path == "/v1/models" ? Http(HttpStatusCode.OK, models)
                : Http(HttpStatusCode.OK, "{\"choices\":[{\"message\":{\"content\":\"\"}}],\"usage\":{\"completion_tokens_details\":{\"reasoning_tokens\":160}}}"));
        Check(CompleteError(backend, prompt).Contains("생각에 160토큰"), "대사 없이 생각만 했으면 그렇게 알려 줌");
        server.Respond = (path, body, ct) => Task.FromResult(Http(HttpStatusCode.BadRequest, "{\"error\":\"model not loaded\"}"));
        Check(CompleteError(backend, prompt).Contains("HTTP 400"), "HTTP 오류는 상태 코드와 함께");
        server.Respond = (path, body, ct) => Task.FromResult(Http(HttpStatusCode.OK, "<html>"));
        Check(CompleteError(backend, prompt).Contains("읽지 못했다"), "JSON 이 아닌 응답");

        // 취소와 한 번에 하나씩
        server.Respond = async (path, body, ct) =>
        {
            await Task.Delay(5000, ct);
            return Http(HttpStatusCode.OK, Chat(reply, 0));
        };
        var cancel = new CancellationTokenSource();
        cancel.CancelAfter(100);
        Check(CompleteError(backend, prompt, cancel.Token) == "OperationCanceledException", "취소되면 OperationCanceledException");
        Task<string> during = backend.CompleteAsync(prompt, CancellationToken.None);
        Thread.Sleep(100);
        backend.Unload();
        Check(!backend.IsLoaded && CompleteErrorOf(during) == "OperationCanceledException", "Unload 하면 진행 중인 요청도 취소");

        // 올리는 중에 Unload 하면 올리기도 취소된다. 예전에는 Unload 가 올리기에 닿지 않아, 늦게 끝난 올리기가 IsLoaded 를 다시 켰다
        var loadingBackend = new LmStudioModelBackend(new LmStudioOptions(), server);
        Task loading = loadingBackend.LoadAsync(CancellationToken.None);
        Thread.Sleep(100);
        loadingBackend.Unload();
        string loadEnd = ErrorWithin(loading, 2000);
        Check(loadEnd == "OperationCanceledException" && !loadingBackend.IsLoaded,
                "올리는 중에 Unload 하면 올리기도 취소되고 IsLoaded 는 false ← " + loadEnd);

        server.Respond = async (path, body, ct) =>
        {
            await Task.Delay(100);
            return Http(HttpStatusCode.OK, path == "/v1/models" ? models : Chat(reply, 0));
        };
        loadingBackend.LoadAsync(CancellationToken.None).Wait();
        Check(loadingBackend.IsLoaded, "올리기가 취소된 뒤에도 다시 올릴 수 있음");
        loadingBackend.Dispose();
        backend.LoadAsync(CancellationToken.None).Wait();
        server.MaxActive = 0;
        Task.WaitAll(backend.CompleteAsync(prompt, CancellationToken.None), backend.CompleteAsync(prompt, CancellationToken.None),
                backend.CompleteAsync(prompt, CancellationToken.None));
        Check(server.MaxActive == 1, "동시에 불러도 서버에는 한 번에 하나씩 보냄 ← 최대 동시 " + server.MaxActive);

        // 요청 관리자까지 한 줄로
        server.Respond = (path, body, ct) => Task.FromResult(Http(HttpStatusCode.OK, Chat(reply, 0)));
        var manager = new NpcRequestManager(new SlmReactionGenerator(backend, assembler, new NpcOutputValidator(new NpcLineFilter(forbidden))),
                new RuleBasedReactionGenerator(lines, new Random(7)));
        NpcResponse response = Ask(manager, Tap(8));
        Check(response.ShouldShow && response.Reaction.Source == ReactionSource.Slm && response.Reaction.Line == "어흠, 오셨구려.",
                "요청 관리자 → SLM 생성기 → LM Studio 백엔드로 이어짐");
        backend.Dispose();
    }

    // 실제 LM Studio 로 장면을 돌린다. 모델 출력은 매번 달라서 장면별 결과를 보여 주기만 하고, 연결과 흐름만 검사한다
    private static void CheckLive(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines,
                                  List<Dictionary<string, object>> scenes, Dictionary<string, string> labels, string url, string model)
    {
        Console.WriteLine("=== 실제 LM Studio (" + url + ", " + model + ", 형식 제약 끔) ===");
        // 형식 제약(JSON 스키마)은 끈다 — --live-name·--live-store 와 같다. 기본 모델 Kanana 1.5 2.1B 는 켜면 LM Studio 가 HTTP 400 을 돌려준다
        var backend = new LmStudioModelBackend(new LmStudioOptions { BaseUrl = url, Model = model, UseJsonSchema = false });
        Stopwatch loading = Stopwatch.StartNew();
        try
        {
            backend.LoadAsync(CancellationToken.None).Wait();
        }
        catch (AggregateException e)
        {
            Check(false, "LM Studio 에 연결하지 못함: " + e.GetBaseException().Message);
            return;
        }
        Console.WriteLine("모델 올림 " + loading.ElapsedMilliseconds + "ms");
        var assembler = new PromptAssembler(personas, actions, new PromptOptions { TargetLabels = labels, DescribeFormat = true });
        // 게임처럼 페르소나를 넘겨 자기 이름·어미 섞기·반복을 거른다
        var manager = new NpcRequestManager(new SlmReactionGenerator(backend, assembler,
                new NpcOutputValidator(new NpcLineFilter(forbidden), personas)),
                new RuleBasedReactionGenerator(lines, new Random(7)))
        {
            SlmTimeout = TimeSpan.FromSeconds(60)   // PC 시험용. 게임의 값은 실기기 측정으로 정한다
        };
        int slm = 0;
        int fixedLines = 0;
        var times = new List<long>();
        foreach (Dictionary<string, object> scene in scenes)
        {
            ReactionRequest request = ToRequest(scene);
            // 게임에서 탭해 확대할 때처럼 시스템 메시지를 먼저 읽힌다
            // 이야기 듣기는 정해진 대사라 모델을 부르지 않는다. 미리 읽기도 하지 않는다 (실기기 시험기와 같다)
            Stopwatch preparing = Stopwatch.StartNew();
            if (!NpcActions.OnlyFixedLines(request.Candidates))
            {
                manager.PrepareAsync(request.RelicId).Wait();
            }
            preparing.Stop();
            Stopwatch watch = Stopwatch.StartNew();
            NpcResponse response = Ask(manager, request);
            watch.Stop();
            bool isFixed = response.Note == NpcRequestManager.FixedLinesNote;
            fixedLines += isFixed ? 1 : 0;
            if (response.ShouldShow && !response.UsedFallback)
            {
                slm++;
                times.Add(watch.ElapsedMilliseconds);
            }
            LmStudioCall call = isFixed ? null : backend.LastCall;
            Console.WriteLine("{0} {1,-4} {2,-16} {3}  ({4}ms, 미리 읽기 {5}ms{6}){7}", scene["id"],
                    response.ShouldShow ? (isFixed ? "정해진" : (response.UsedFallback ? "기본" : "SLM")) : "없음",
                    response.ShouldShow ? response.Reaction.ActionId : "", response.ShouldShow ? response.Reaction.Line : "",
                    watch.ElapsedMilliseconds, preparing.ElapsedMilliseconds,
                    call != null ? ", 입력 " + call.PromptTokens + " · 출력 " + call.CompletionTokens + " · 생각 " + call.ReasoningTokens + "토큰" : "",
                    response.Note != "SLM" && !isFixed ? "  ← " + response.Note : "");
        }
        times.Sort();
        Console.WriteLine("SLM 대사 " + slm + "/" + (scenes.Count - fixedLines) + " (이야기 " + fixedLines + "건은 정해진 대사), 기본 대사로 대신 "
                + (scenes.Count - fixedLines - slm) + (times.Count > 0 ? ", SLM 응답 중앙값 " + times[times.Count / 2] + "ms" : ""));
        Check(slm > 0, "실제 모델로 SLM 대사가 하나 이상 나옴");

        Console.WriteLine("--- 컨텍스트 구성기가 만든 요청 ---");
        var builder = new NpcContextBuilder(personas);
        int builtSlm = 0, built = 0;
        foreach (KeyValuePair<string, NpcContextInput> sample in ContextSamples())
        {
            NpcContext context = builder.Build(sample.Value);
            if (context.Request.Candidates.Count == 0)
            {
                continue;
            }
            built++;
            Stopwatch watch = Stopwatch.StartNew();
            NpcResponse response = Ask(manager, context.Request);
            watch.Stop();
            if (response.ShouldShow && !response.UsedFallback)
            {
                builtSlm++;
            }
            Console.WriteLine("{0,-22} {1,-4} {2,-16} {3}  ({4}ms){5}", sample.Key,
                    response.ShouldShow ? (response.UsedFallback ? "기본" : "SLM") : "없음",
                    response.ShouldShow ? response.Reaction.ActionId : "", response.ShouldShow ? response.Reaction.Line : "",
                    watch.ElapsedMilliseconds, response.UsedFallback ? "  ← " + response.Note : "");
        }
        Console.WriteLine("구성기 요청: SLM 대사 " + builtSlm + "/" + built);
        Check(builtSlm > 0, "구성기가 만든 요청으로도 SLM 대사가 나옴");
        backend.Dispose();
    }

    // ---------- 이름 짓기 반응: 미리 만들어 두기 (2026-11-30) ----------
    // 다른 반응처럼 칸 있는 대사로 미리 만든다: 견본 이름으로 만든 대사의 이름을 {이름} 칸으로(뒤의 조사는 받침에 맞게 다시 고른다), 열쇠는 이름을 빼고 바뀐 꼴·거리만
    private static void CheckNamingCache(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 이름 짓기 반응: 미리 만들어 두기 ===");
        var filter = new NpcLineFilter(forbidden);

        // 칸: 견본 이름 → {이름}, 뒤의 조사는 실제 이름의 받침에 맞춘다
        var sample = new SlotValues { Address = NpcAddress.Stranger, SpiritName = "누리봄" };
        string[][] round =
        {
            new[] { "누리봄이라는 이름, 정말 좋아.", "보리", "보리라는 이름, 정말 좋아." },
            new[] { "누리봄이라는 이름, 정말 좋아.", "별빛", "별빛이라는 이름, 정말 좋아." },
            new[] { "누리봄이라는 이름, 정말 좋아.", "Luna", "Luna라는 이름, 정말 좋아." },
            new[] { "누리봄이 마음에 들어!", "보리", "보리가 마음에 들어!" },
            new[] { "누리봄이 마음에 들어!", "하늘결", "하늘결이 마음에 들어!" },
            new[] { "'누리봄', 정말 좋아.", "보리", "'보리', 정말 좋아." },
            new[] { "누리봄은 정말 예쁜 이름이야.", "보리", "보리는 정말 예쁜 이름이야." },
            new[] { "누리봄으로 자주 불러 줄래?", "하늘결", "하늘결로 자주 불러 줄래?" },
            new[] { "누리봄으로 자주 불러 줄래?", "보리", "보리로 자주 불러 줄래?" },
            new[] { "누리봄으로 자주 불러 줄래?", "별빛", "별빛으로 자주 불러 줄래?" },
            new[] { "누리봄을 잊지 않을게.", "보리", "보리를 잊지 않을게." },
            new[] { "누리봄도 좋아.", "보리", "보리도 좋아." },
            new[] { "정말 마음에 드는 이름이야.", "보리", "정말 마음에 드는 이름이야." },
        };
        foreach (string[] r in round)
        {
            string slotted = NpcLineSlots.Slotify(r[0], sample);
            string filled = slotted == null ? null : NpcLineSlots.Fill(slotted, new SlotValues { Address = NpcAddress.Stranger, SpiritName = r[1] });
            Check(filled == r[2] && (r[0].Contains("누리봄") == (slotted != null && slotted.Contains(NpcLineSlots.NameSlot))),
                    "이름 칸: '" + r[0] + "' → " + slotted + " → '" + r[1] + "' → " + filled);
        }
        foreach (string unsafeLine in new[] { "누리봄스럽게 귀여워.", "누리 정말 좋아.", "새누리봄이야.", "누리봄이라니까 좋아." })
        {
            Check(NpcLineSlots.Slotify(unsafeLine, sample) == null, "칸으로 만들 수 없는 대사는 보관하지 않음 (이름이 다른 낱말에 붙음·이름의 일부만 남음): " + unsafeLine);
        }
        Check(NpcLineSlots.Fill(NpcLineSlots.Slotify("누리봄이 좋아.", sample), new SlotValues { Address = NpcAddress.Stranger }) == null, "넣을 이름이 없으면 그 대사는 못 씀");
        var noBatchim = new SlotValues { Address = NpcAddress.Stranger, SpiritName = "묘작이" };
        Check(NpcLineSlots.Fill(NpcLineSlots.Slotify("묘작이라는 이름도 좋아.", noBatchim), new SlotValues { Address = NpcAddress.Stranger, SpiritName = "구름결" }) == "구름결이라는 이름도 좋아.",
                "받침 없는 견본('묘작이라는')도 조사를 읽어 받침 있는 이름에 맞춤");
        Check(NpcLineSlots.SlotNames("{이름}" + "도 좋아") == "이름", "칸 이름에 '이름'");

        // 미리 만들 요청: 이름 짓기 화면을 열 때 — 상황별 하나 (견본 수는 CheckNamingRound5 가 본다)
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        NpcContextInput noPersona = Owner(NoPersonaRelic, NpcInputs.Tap, "CLEAR", 2);
        noPersona.PreviousSpiritName = "금동이";
        Check(builder.PrefetchNamingTemplates(noPersona).Count == 0, "페르소나 없는 도깨비는 미리 만들지 않음 (늘 기본 대사)");

        // 같은 열쇠: 실제 이름·닉네임이 달라도 바뀐 꼴·거리가 같으면 같은 견본을 쓴다
        NpcContextInput shown = Owner(6, NpcInputs.Tap, "CLEAR", 2);
        shown.PreviousSpiritName = "밤바다";
        List<ReactionRequest> templates = builder.PrefetchNamingTemplates(shown);
        Func<string, NpcContextInput> real = name =>
        {
            NpcContextInput input = Naming(6, name, "밤바다");
            input.Nickname = "도윤";
            input.CareCount = 14;
            return input;
        };
        Check(NpcLineCache.TemplateKeyOf(builder.Build(real("도담이")).Request) == NpcLineCache.TemplateKeyOf(templates[0])
                && NpcLineCache.TemplateKeyOf(builder.Build(real("Luna")).Request) == NpcLineCache.TemplateKeyOf(templates[0])
                && NpcLineCache.TemplateKeyOf(builder.Build(real("보리")).Request) == NpcLineCache.TemplateKeyOf(templates[0])          // 짧음도 보통 견본
                && NpcLineCache.TemplateKeyOf(builder.Build(real("새하얀눈송이")).Request) == NpcLineCache.TemplateKeyOf(templates[0])  // 긺도
                && NpcLineCache.TemplateKeyOf(builder.Build(real("몽몽이")).Request) == NpcLineCache.TemplateKeyOf(templates[0])        // 되풀이도
                && NpcLineCache.TemplateKeyOf(builder.Build(real("도윤이별")).Request) == NpcLineCache.TemplateKeyOf(templates[1]),
                "실제 이름이 와도 같은 꼴·거리면 같은 견본 열쇠 (이름·닉네임·친밀도는 열쇠에 없다)");

        // 요청 관리자까지: 견본으로 미리 만든 대사를 실제 이름으로 채워 모델 없이 바로 띄운다
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);
        var backend = new FakeBackend { Reply = "{\"line\":\"누리봄이라는 이름, 정말 마음에 들어.\"}" };
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        manager.PrefetchTemplate(templates[0], 1);
        WaitPrefetch(manager);
        Check(backend.LastPrompt != null && backend.LastPrompt.User.Contains("받은 이름: 누리봄"), "미리 만들 때는 견본 이름으로 프롬프트를 만든다");
        int calls = backend.Calls;
        NpcResponse served = Ask(manager, builder.Build(real("도담이")).Request);
        Check(NpcRequestManager.IsPrefetched(served) && served.Reaction.Line == "도담이라는 이름, 정말 마음에 들어." && backend.Calls == calls,
                "실제 이름이 오면 미리 만든 대사의 칸을 채워 모델 없이 바로 ← " + (served.Reaction != null ? served.Reaction.Line : "") + " / " + served.Note + " / 모델 " + (backend.Calls - calls) + "번");
        // 닉네임이 든 이름(owner): 견본 닉네임·견본 이름으로 만들어 두고, 실제 닉네임이 든 실제 이름을 칸에 넣어 바로 띄운다 — 친밀하든 아니든
        // (친밀하지 않으면 '발굴자'로 부르는데, 칸을 채운 대사 안의 이름에 닉네임이 들어 있어도 호칭 규칙을 어긴 것이 아니다 — 이름이다)
        Check(templates[1].Nickname == "다온" && templates[1].FindFact(NpcFactKeys.SpiritName) == "다온별" && !templates[1].Familiar,
                "닉네임 든 이름 견본: 견본 닉네임 '다온' + 견본 이름 '다온별', 친밀하지 않음('발굴자')");
        backend.Reply = "{\"line\":\"다온별, 네 이름이 들어 있어서 더 좋아.\"}";
        manager.PrefetchTemplate(templates[1], 1);
        WaitPrefetch(manager);
        Check(manager.Cache.TemplateCount(templates[1]) == 1, "닉네임 든 이름의 대사를 칸 있는 대사로 보관");
        // 두 번째는 첫머리가 다른 대사로 다시 채운다 — 같거나 앞 10글자가 같으면 방금 띄운 대사와 겹쳐 꺼내지 않는다(맞는 동작)
        string[][] ownerRounds = { new[] { "2", "", "도윤이별, 네 이름이 들어 있어서 더 좋아." }, new[] { "14", "와, 다온별! 네 이름이 들어가서 설레.", "와, 도윤이별! 네 이름이 들어가서 설레." } };
        foreach (string[] ownerRound in ownerRounds)
        {
            int care = int.Parse(ownerRound[0]);
            NpcContextInput ownerReal = Naming(6, "도윤이별", "밤바다");
            ownerReal.Nickname = "도윤";
            ownerReal.CareCount = care;
            ReactionRequest ownerRequest = builder.Build(ownerReal).Request;
            if (ownerRound[1].Length > 0)
            {
                backend.Reply = "{\"line\":\"" + ownerRound[1] + "\"}";
                manager.PrefetchTemplate(templates[1], 1);
                WaitPrefetch(manager);
            }
            int ownerCalls = backend.Calls;
            NpcResponse ownerServed = Ask(manager, ownerRequest);
            Check(NpcRequestManager.IsPrefetched(ownerServed) && ownerServed.Reaction.Line == ownerRound[2] && backend.Calls == ownerCalls,
                    "닉네임 든 이름도 칸을 채워 모델 없이 바로 (관리 " + care + "번, 친밀 " + ownerRequest.Familiar + ") ← "
                    + (ownerServed.Reaction != null ? ownerServed.Reaction.Line : "") + " / " + ownerServed.Note + " / 모델 " + (backend.Calls - ownerCalls) + "번");
        }

        // 닮음 거리: 닮은 것마다 견본('구름솜' → 구름 무늬)으로 만들어 두고, 같은 것을 닮은 실제 이름('구름이')을 칸에 넣어 바로 띄운다
        var echoSample = new SlotValues { Address = NpcAddress.Stranger, SpiritName = "구름솜", EchoThing = "구름 무늬" };
        string echoSlotted = NpcLineSlots.Slotify("구름솜이라는 이름, 내 구름 무늬랑 꼭 닮았어.", echoSample);
        Check(echoSlotted != null && NpcLineSlots.Fill(echoSlotted, new SlotValues { Address = NpcAddress.Stranger, SpiritName = "구름이", EchoThing = "구름 무늬" }) == "구름이라는 이름, 내 구름 무늬랑 꼭 닮았어.",
                "닮은 것의 낱말('구름')은 견본 이름의 조각으로 보지 않음 ← " + echoSlotted);
        Check(NpcLineSlots.Slotify("구름솜이라는 이름, 내 구름 무늬랑 꼭 닮았어.", new SlotValues { Address = NpcAddress.Stranger, SpiritName = "구름솜" }) == null,
                "전제: 닮은 것을 모르면 '구름'을 견본 이름의 조각으로 보아 보관하지 않는다");
        // 닮은 것 전체("구름 무늬")가 아닌 조각('구름')만 남은 말은 보관하지 않는다 — '날개'를 닮은 이름에 채워도 '구름'이 남는다 (CodeRabbit 리뷰, 예전에는 통과시켰다)
        Check(NpcLineSlots.Slotify("구름 정말 좋아.", echoSample) == null && NpcLineSlots.Slotify("름솜 정말 좋아.", echoSample) == null,
                "닮은 것의 조각('구름')만 남은 말도, 닮은 것에 없는 조각('름솜')도 거름");
        NpcContextInput cloudScreen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        cloudScreen.PreviousSpiritName = "구름결";
        // 닮음 견본은 도깨비마다 하나 — 구름결은 '날개솜'(날개)으로 만들고, 닮은 것 칸으로 구름 무늬를 닮은 이름에도 쓴다
        ReactionRequest cloudTemplate = builder.PrefetchNamingTemplates(cloudScreen).First(t => t.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho);
        NpcContextInput cloudReal = Naming(5, "구름이", "구름결");
        cloudReal.Nickname = "도윤";
        ReactionRequest cloudRequest = builder.Build(cloudReal).Request;
        Check(NpcLineCache.TemplateKeyOf(cloudRequest) == NpcLineCache.TemplateKeyOf(cloudTemplate), "같은 것을 닮은 실제 이름은 그 견본의 열쇠");
        backend.Reply = "{\"line\":\"" + cloudTemplate.FindFact(NpcFactKeys.SpiritName) + ", 내 " + cloudTemplate.FindFact(NpcFactKeys.NameEcho) + "랑 꼭 닮아서 좋아.\"}";
        manager.PrefetchTemplate(cloudTemplate, 1);
        WaitPrefetch(manager);
        int cloudCalls = backend.Calls;
        NpcResponse cloudServed = Ask(manager, cloudRequest);
        Check(NpcRequestManager.IsPrefetched(cloudServed) && cloudServed.Reaction.Line == "구름이, 내 구름 무늬랑 꼭 닮아서 좋아." && backend.Calls == cloudCalls,
                "닮음 거리도 칸을 채워 모델 없이 바로 ← " + (cloudServed.Reaction != null ? cloudServed.Reaction.Line : "") + " / " + cloudServed.Note + " / 모델 " + (backend.Calls - cloudCalls) + "번");

        // 꺼낼 때 지금 규칙으로 다시 검사한다 — 실제 이름을 넣은 대사가 걸리면(되돌림의 반가운 인사 등) 버리고 그 자리에서 만든다
        backend.Reply = "{\"line\":\"원래 이름도 반가워!\"}";
        NpcContextInput renameNow = Owner(6, NpcInputs.Tap, "CLEAR", 2);
        renameNow.PreviousSpiritName = "까망이";
        ReactionRequest restoreTemplate = builder.PrefetchNamingTemplates(renameNow).Last();
        manager.PrefetchTemplate(restoreTemplate, 1);
        WaitPrefetch(manager);
        Check(manager.Cache.TemplateCount(restoreTemplate) == 0, "검사에 걸리는 대사(되돌림의 반가운 인사)는 미리 만들어도 보관하지 않음");

        // 쓴 만큼 다시 만들기: 이름 바꾸기도 다른 반응처럼 채운다 (처음 이름 짓기는 한 번뿐이라 채우지 않는다 — 2026-12-10, CheckPrefetchSpeed1210)
        backend.Reply = "{\"line\":\"누리봄이라는 이름, 소리가 참 좋아.\"}";
        var refilling = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = true };
        Func<string, NpcContextInput> renamed = name =>
        {
            NpcContextInput input = real(name);
            input.PreviousSpiritName = "도담이";
            return input;
        };
        ReactionRequest onTheSpot = builder.Build(renamed("보리")).Request;
        Check(onTheSpot.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename, "전제: 지어 준 이름이 있던 도깨비의 새 이름은 바꿈");
        // 그 자리의 대사와 다시 만든 대사가 다르게 (같으면 방금 띄운 대사와 겹쳐 보관하지 않는다 — 맞는 동작)
        backend.Replies.Enqueue("{\"line\":\"보리라는 새 이름, 소리가 참 좋아.\"}");
        backend.Replies.Enqueue("{\"line\":\"보리, 정말 예쁜 새 이름이야!\"}");
        Ask(refilling, onTheSpot);
        WaitPrefetch(refilling);
        Check(refilling.Cache.TemplateCount(builder.Build(renamed("다솜")).Request) > 0, "그 자리에서 만든 뒤 같은 꼴·거리의 칸 있는 대사를 채워 둠 (다음에 바꾸는 짧은 이름이 바로 쓴다)");
    }

    // ---------- 2026-11-30 Kanana 시험 다섯째 판 반영: 어색한 이름 대사 · 상황별 견본 하나 ----------
    // CodeRabbit 리뷰 (2026-12-01, 이름 짓기 PR): 길이는 띄울 대사로 · 이름 짓기 검사는 이름을 가린 대사로 · 닮은 것의 조각은 칸 밖에 남기지 않음 ·
    // 만든 칸을 다음 칸 만들기가 건드리지 않음 · 견본 이름이 지금 이름과 같으면 다른 견본
    private static void CheckNamingCodeRabbit(ForbiddenCatalog forbidden, PersonaCatalog personas)
    {
        Console.WriteLine("=== 이름 짓기 반응: CodeRabbit 리뷰 ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        Func<string, string> json = line => "{\"line\":\"" + line + "\"}";

        // ① 길이는 화면에 띄울 대사로 잰다. 자리 표시('도래솔' 3자)보다 짧은 이름('보리')은 가린 대사가 더 길어, 제한에 딱 맞는 대사가 TooLong 으로 거절됐다
        var validator = new NpcOutputValidator(filter, personas);
        validator.MaxChars[NpcInputs.Name] = 20;
        int limit = validator.LimitFor(NpcInputs.Name) + NpcOutputValidator.LengthTolerance;
        ReactionRequest bori = builder.Build(Naming(5, "보리", "구름결")).Request;
        string head = "보리라는 이름이 ", tail = "정말 마음에 쏙 들어!";
        string fill = "";
        string[] threes = { "아주 ", "무척 ", "너무 ", "진짜 " };
        string[] twos = { "참 ", "꽤 " };
        for (int t = 0; t <= threes.Length && fill.Length == 0; t++)
        {
            for (int w = 0; w <= twos.Length; w++)
            {
                string candidate = string.Concat(threes.Take(t)) + string.Concat(twos.Take(w));
                if ((head + candidate + tail).Length == limit)
                {
                    fill = candidate;
                    break;
                }
            }
        }
        string exact = head + fill + tail;
        Check(exact.Length == limit, "전제: 말풍선 제한에 딱 맞는 대사 (" + exact.Length + "/" + limit + "자) " + exact);
        OutputCheck fits = validator.Check(json(exact), bori);
        Check(fits.IsValid && fits.Line == exact, "짧은 이름이 든, 제한에 딱 맞는 대사는 통과 ← " + fits.Problem + " " + fits.Detail + " / " + fits.Line);
        OutputCheck over = validator.Check(json(head + "꼭 " + fill + tail), bori);
        Check(!over.IsValid && over.Problem == OutputProblem.TooLong, "띄울 대사가 제한을 넘으면 여전히 TooLong ← " + over.Problem + " " + over.Line);

        // ①-1 자르기도 띄울 대사로 한다: 긴 이름('하얀별빛나래구름이' 9자)을 가리면 대사가 짧아져, 화면에서는 잘려 나갈 둘째 문장("저리 가.")까지 남아
        //      Forbidden 으로 거절됐다 — 첫 문장은 말풍선(45자)에 들어가는데 (CodeRabbit 리뷰, NormalizeSpeech 끔)
        var plain = new NpcOutputValidator(filter, personas) { NormalizeSpeech = false };
        ReactionRequest longName = builder.Build(Naming(8, "하얀별빛나래구름이", "하얀별빛나래")).Request;
        string firstSentence = "하얀별빛나래구름이라는 이름이 정말 포근하고 예쁘고 아주 마음에 쏙 들어.";
        int shownMax = plain.LimitFor(NpcInputs.Name) + NpcOutputValidator.LengthTolerance;
        Check(firstSentence.Length <= shownMax && (firstSentence + " 저리 가.").Length > shownMax, "전제: 첫 문장만 말풍선에 들어감 (" + firstSentence.Length + "/" + shownMax + "자)");
        OutputCheck cut = plain.Check(json(firstSentence + " 저리 가."), longName);
        Check(cut.IsValid && cut.Line == firstSentence, "띄울 대사로 잘라 화면에 남는 첫 문장만 검사 ← " + cut.Problem + " " + cut.Detail + " / " + cut.Line);
        Expect(plain, json("하얀별빛나래구름이, 저리 가."), longName, OutputProblem.Forbidden, "화면에 남는 해로운 말은 그대로 거름");

        // ② 이름 짓기 검사는 이름을 가린 대사로 본다 — 지은 이름이 할 일 옮김('설레는마음')·상대의 이름('네이름')으로 읽혔다. 이름 밖의 모델의 말은 그대로 거른다
        var strict = new NpcOutputValidator(filter, personas);
        foreach (string name in new[] { "설레는마음", "네이름" })
        {
            ReactionRequest request = builder.Build(Naming(5, name, "구름결")).Request;
            Check(NpcNaming.SpokenName(request) == name, "전제: '" + name + "'도 부르는 이름");
            OutputCheck check = strict.Check(json(name + ", 정말 마음에 들어."), request);
            Check(check.IsValid && check.Line.Contains(name), "지은 이름 '" + name + "'은 이름 짓기 검사에 걸리지 않음 ← " + check.Problem + " " + check.Detail);
        }
        Expect(strict, json("보리를 받아 설레는 마음이야."), bori, OutputProblem.TaskCopy, "모델이 쓴 '설레는 마음'은 그대로 거름");
        Expect(strict, json("네 이름이 정말 마음에 들어."), bori, OutputProblem.WrongSubject, "모델이 쓴 '네 이름'은 그대로 거름");
        Check(NpcNaming.AwkwardIn("설레는마음이라는 이름, 마음에 들어.", "설레는마음", false) == null, "기본 대사 검사(AwkwardIn)도 이름을 가리고 봄");

        // ③ 닮은 것의 조각은 칸 밖에 남기지 않는다: 닮은 것 전체("구름 무늬")만 칸이 되므로 "구름 같은 이름"을 보관하면 '날개'를 닮은 이름에도 '구름'이 남는다
        var echoSample = new SlotValues { SpiritName = "구름솜", EchoThing = "구름 무늬" };
        Check(NpcLineSlots.Slotify("구름솜, 구름 같은 이름이라 좋아.", echoSample) == null, "닮은 것의 조각만 쓴 말은 보관하지 않음");
        string whole = NpcLineSlots.Slotify("구름솜, 내 구름 무늬랑 꼭 닮아서 좋아.", echoSample);
        Check(whole == "{이름}, 내 {닮은것}{것조사:이랑} 꼭 닮아서 좋아.", "닮은 것 전체를 쓴 말은 그대로 칸으로 ← " + whole);

        // ④ 만든 칸은 뒤의 칸 만들기가 건드리지 않는다: 닉네임 '이름'·'조사'가 "{이름}"·"{조사:…}" 칸 속 글자를 호칭으로 바꿨다. 칸 밖의 닉네임은 그대로 호칭 칸으로
        foreach (string nickname in new[] { "이름", "조사" })
        {
            string slotted = NpcLineSlots.Slotify("보리라니, 정말 좋아.", new SlotValues { SpiritName = "보리", Address = nickname });
            Check(slotted == "{이름}{조사:이라니}, 정말 좋아.", "닉네임 '" + nickname + "'이 만든 칸을 건드리지 않음 ← " + slotted);
        }
        string called = NpcLineSlots.Slotify("이름아, 보리라니 정말 좋아.", new SlotValues { SpiritName = "보리", Address = "이름" });
        Check(called == "{호칭아}, {이름}{조사:이라니} 정말 좋아.", "칸 밖의 닉네임은 호칭 칸으로 ← " + called);
        Check(NpcLineSlots.Slotify("보리" + (char)0xE000 + "라니, 좋아.", new SlotValues { SpiritName = "보리" }) == null, "칸을 가리는 글자(사용자 영역)가 든 대사는 보관하지 않음");

        // ⑤ 견본 이름이 지금 이름과 같으면 같은 거리의 다른 견본을 쓴다 — 같은 이름은 '그대로'(반응 없음)라 그 상황의 견본이 빠졌다
        foreach (string current in new[] { "누리봄", "다온별" })
        {
            NpcContextInput screen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
            screen.PreviousSpiritName = current;
            List<ReactionRequest> made = builder.PrefetchNamingTemplates(screen);
            Check(made.Any(r => r.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename && r.FindFact(NpcFactKeys.NameHook) == null),
                    "지금 이름이 '" + current + "'여도 보통 견본이 있음 ← " + string.Join(",", made.Select(r => r.FindFact(NpcFactKeys.SpiritName)).ToArray()));
            Check(made.Any(r => r.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookOwner), "지금 이름이 '" + current + "'여도 닉네임 견본이 있음");
            Check(made.All(r => r.FindFact(NpcFactKeys.SpiritName) != current), "견본 이름은 지금 이름과 다름");
        }
    }

    // Copilot 리뷰 (2026-12-01, 이름 짓기 PR): 닮음 견본은 어떤 것에도 맞는 말만 · 자리 표시는 호칭 검사에서 뺌 · 말로 하는 감탄('신난다!')·이름 알리기('보리야!')·
    // 가까운 '더'는 통과 · 닮은 것을 가리키는 말은 이름이 아님 · 버린 문장은 보지 않음 · 부호 든 이름을 자르지 않음
    private static void CheckNamingCopilot(ForbiddenCatalog forbidden, PersonaCatalog personas)
    {
        Console.WriteLine("=== 이름 짓기 반응: Copilot 리뷰 ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        var validator = new NpcOutputValidator(filter, personas);
        Func<string, string> json = line => "{\"line\":\"" + line + "\"}";
        OutputProblem ignored;

        // ① 닮음 견본은 닮은 것이 무엇이든 맞는 말만 보관한다: "내 털처럼 보송한 이름이야"는 '발톱'을 닮은 이름에 채우면 "내 발톱처럼 보송한"이 된다
        var furSample = new SlotValues { SpiritName = "털솜", EchoThing = "털" };
        Check(NpcLineSlots.Slotify("털솜, 내 털처럼 보송한 이름이야.", furSample) == null, "닮은 것에 기대는 꾸밈('털처럼 보송한')은 보관하지 않음");
        string resemble = NpcLineSlots.Slotify("털솜, 내 털이랑 꼭 닮았어.", furSample);
        Check(resemble == "{이름}, 내 {닮은것}{것조사:이랑} 꼭 닮았어.", "닮았다는 말은 어떤 것에도 맞아 보관 ← " + resemble);

        // ② 자리 표시('도래솔')는 호칭 검사에서 뺀다 — 닉네임 '도래'가 자리 표시 속에 있어 친밀하지 않은데 닉네임으로 불렀다고 거절됐다. 자리 표시 밖의 닉네임은 그대로 거른다
        NpcContextInput dorae = Naming(5, "보리", "구름결");
        dorae.Nickname = "도래";
        ReactionRequest doraeRequest = builder.Build(dorae).Request;
        Check(!doraeRequest.Familiar, "전제: 친밀하지 않은 상대");
        OutputCheck doraeCheck = validator.Check(json("보리라는 이름, 정말 마음에 들어."), doraeRequest);
        Check(doraeCheck.IsValid, "닉네임 '도래'와 자리 표시가 겹쳐도 통과 ← " + doraeCheck.Problem + " " + doraeCheck.Detail);
        Check(NpcLineChecks.AddressContradiction(NpcNaming.Placeholder + "라는 이름이야.", "도래", false) == null
                && NpcLineChecks.AddressContradiction(NpcNaming.Placeholder + "라는 이름이야, 도래.", "도래", false) != null, "자리 표시 밖의 닉네임은 그대로 거름");

        // ③ 말로 하는 감탄(해라체 + 느낌표)은 설명문이 아니다. 마침표로 끝나는 설명("설렘을 느낀다.")은 그대로 거른다
        foreach (string spoken in new[] { "와, 신난다!", "새 이름이라 설렌다!" })
        {
            Check(NpcNaming.NarrationIn(spoken) == null, "말로 하는 감탄은 통과: " + spoken);
        }
        Check(NpcNaming.NarrationIn("맴돌며 설렘을 느낀다.") != null && NpcNaming.NarrationIn("이 이름 정말 좋아한다.") != null, "설명문은 그대로 거름");

        // ④ 이름을 알리는 말("내 이름은 보리야!" — '야'는 이다)은 부르는 말이 아니다. 받침 있는 이름("별빛이야")과 같게. 자기를 부르는 말은 그대로 거른다
        foreach (string announce in new[] { "내 이름은 보리야!", "이제 나는 보리야.", "난 보리야!" })
        {
            Check(NpcNaming.NameMisuseIn(announce, "보리", false, out ignored) == null, "이름을 알리는 말은 통과: " + announce);
        }
        foreach (string call in new[] { "고마워, 보리야!", "보리야, 고마워." })
        {
            Check(NpcNaming.NameMisuseIn(call, "보리", false, out ignored) != null, "자기를 부르는 말은 거름: " + call);
        }

        // ⑤ 이름끼리 견주는 것은 '이름이 더'·'이름보다'만 — 가까이 있는 '더'("새 이름이 생기니 더 기뻐!")는 견줌이 아니다
        foreach (string fine in new[] { "새 이름이 생기니 더 기뻐!", "그 이름을 들으니 더 설레!" })
        {
            Check(NpcNaming.NameMisuseIn(fine, "보리", false, out ignored) == null, "가까운 '더'는 통과: " + fine);
        }
        Check(NpcNaming.NameMisuseIn("원래 이름이 더 좋아.", "보리", false, out ignored) != null && ignored == OutputProblem.NameCompare, "이름이 더 좋다는 견줌은 거름");

        // ⑥ 닮은 것을 가리키는 말("내 날개")은 이름이 아니다 — 이름이 닮은 것과 같으면('날개') 둘 다 가려 "내 도래솔랑"을 남처럼 쓴 이름으로 보았다
        ReactionRequest wing = builder.Build(Naming(5, "날개", "구름결")).Request;
        Check(wing.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho, "전제: '날개'는 구름결의 날개를 닮은 이름 ← " + wing.FindFact(NpcFactKeys.NameHook));
        OutputCheck wingCheck = validator.Check(json("날개, 내 날개랑 닮아서 좋아!"), wing);
        Check(wingCheck.IsValid && wingCheck.Line.StartsWith("날개"), "닮은 것을 가리키는 말은 이름 잘못 씀이 아님 ← " + wingCheck.Problem + " " + wingCheck.Detail);
        Expect(validator, json("날개와 함께라면 좋겠어."), wing, OutputProblem.NameMisuse, "이름을 남처럼 쓴 말은 그대로 거름");

        // ⑦ 다듬기 전 대사로 이름 잘못 씀을 볼 때도 띄우는 문장만 본다 — 한 문장만 남기며 버린 문장("보리와 함께라면 좋겠어.")에 걸려 첫 문장까지 거절됐다
        ReactionRequest bori = builder.Build(Naming(5, "보리", "구름결")).Request;
        OutputCheck kept = validator.Check(json("보리라는 이름, 정말 마음에 들어! 보리와 함께라면 좋겠어."), bori);
        Check(kept.IsValid && kept.Line == "보리라는 이름, 정말 마음에 들어!", "버린 문장은 보지 않음 ← " + kept.Problem + " " + kept.Detail + " / " + kept.Line);

        // ⑧ 부호와 띄어쓰기가 든 이름('해! 달' — 서버는 받는다)을 문장 끝으로 잘라 이름 조각("해!")만 띄우지 않는다 — 문장은 가린 대사에서 나누고 띄울 길이로 잰다
        ReactionRequest sunMoon = builder.Build(Naming(5, "해! 달", "구름결")).Request;
        Check(NpcNaming.SpokenName(sunMoon) == "해! 달", "전제: '해! 달'도 부르는 이름");
        string longOne = "해! 달이라는 이름이 하늘에 뜬 해와 달처럼 환하게 빛나서 정말 마음에 쏙 드는 이름이야.";
        Check(longOne.Length > validator.LimitFor(NpcInputs.Name) + NpcOutputValidator.LengthTolerance, "전제: 한 문장이 말풍선보다 김");
        OutputCheck sun = validator.Check(json(longOne), sunMoon);
        Check(!sun.IsValid || sun.Line.Contains("해! 달"), "이름 조각만 띄우지 않음 ← " + sun.Problem + " / " + sun.Line);
        OutputCheck sunFits = validator.Check(json("해! 달이라는 이름, 정말 마음에 들어. 하늘처럼 맑고 환한 이름이라 더욱 좋아, 진짜로 좋아."), sunMoon);
        Check(sunFits.IsValid && sunFits.Line == "해! 달이라는 이름, 정말 마음에 들어.", "부호 든 이름도 문장 단위로 ← " + sunFits.Problem + " / " + sunFits.Line);
    }

    // ---------- 처음 깨어남 (S-9, 2026-12-01) ----------
    // 클라이언트 연결 기획 K-24·K-38: 최초 정화를 마친 도깨비를 전시관에서 처음 탭하면 "처음 깨어남" 감사를 띄운다. 관리 감사(care)는 "오랜만에 관리해 주었다"는
    // 상황이라 처음 만난 사이에 맞지 않아 입력(awaken)과 행동(thank_awaken)을 따로 둔다. 도깨비마다 한 번뿐인 장면이라 검수한 기본 대사만 쓴다 — 모델·미리 만들기 없음
    private static void CheckAwaken(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 처음 깨어남 (S-9) ===");
        var builder = new NpcContextBuilder(personas);
        var generator = new RuleBasedReactionGenerator(lines, new Random(3));

        // ① 입력 awaken → 후보는 thank_awaken 하나, 모델을 부르지 않는 정해진 대사, 대화 기억에 남기지 않음. 페르소나 도깨비 아홉과 자료 없는 도깨비(NoPersonaRelic)
        foreach (int relicId in PersonaRelics.Concat(new[] { NoPersonaRelic }))
        {
            NpcContextInput input = Owner(relicId, NpcInputs.Awaken, "CLEAR", 0);
            NpcContext context = builder.Build(input);
            ReactionRequest request = context.Request;
            Check(request.Candidates.Count == 1 && request.Candidates[0].ActionId == NpcActions.ThankAwaken
                    && request.Candidates[0].TargetIds.Contains(NpcTargets.Player), relicId + " 처음 깨어남: 후보는 thank_awaken(player) 하나");
            Check(NpcActions.OnlyFixedLines(request.Candidates) && NpcActions.SkipsModel(request.Candidates), relicId + " 처음 깨어남은 정해진 대사 — 모델을 부르지 않는다");
            Check(context.KeyFact == "awaken" && context.MemoryToSave == null, relicId + " 처음 깨어남은 대화 기억에 남기지 않는다 (관리 감사와 같다)");
            Check(new PromptAssembler(personas, actions).Build(request) == null, relicId + " 처음 깨어남은 프롬프트를 만들지 않는다");

            SpiritLines spirit = lines.spirits.FirstOrDefault(sp => sp.relicId == relicId) ?? lines.fallback;
            List<string> pool = spirit.FindLines(NpcActions.ThankAwaken, "");
            Check(pool != null && pool.Count >= 3, spirit.name + " 처음 깨어남 대사 풀 3개 이상 ← " + (pool == null ? 0 : pool.Count));
            ReactionResult result = generator.Generate(request, CancellationToken.None);
            Check(result.IsSuccess && result.ActionId == NpcActions.ThankAwaken && result.TargetId == NpcTargets.Player && pool != null && pool.Contains(result.Line),
                    spirit.name + " 처음 깨어남은 그 도깨비의 풀에서 ← " + result.Line);
        }
        Check(builder.Build(new NpcContextInput { RelicId = 8, Mode = InteractionMode.Visitor, Input = NpcInputs.Awaken, Today = Today }).Request.Candidates.Count == 0,
                "손님 장면에는 처음 깨어남이 없다");

        // ② 처음 만난 사이의 말이다: 지난 관리·오랜만·다시를 말하지 않고 고마움을 말한다, 한 문장 30자 안팎
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string line in spirit.FindLines(NpcActions.ThankAwaken, "") ?? new List<string>())
            {
                Check(!NpcLineChecks.HasLongAbsenceWord(line) && !System.Text.RegularExpressions.Regex.IsMatch(line, "다시|또 |지난|오랜|요즘|여전"),
                        spirit.name + " 처음 깨어남 대사에 지난 일·다시 만남이 없음 ← " + line);
                Check(line.Contains("고마"), spirit.name + " 처음 깨어남 대사는 고마움을 말한다 ← " + line);
                Check(line.Length <= 30, spirit.name + " 처음 깨어남 대사 30자 이하 ← " + line);
            }
            Check(spirit.FindLines(NpcActions.ThankAwaken, RuleBasedReactionGenerator.PartialCareVariant) == null, spirit.name + " 처음 깨어남에는 덜 나음(partial) 풀이 없다");
        }

        // ②-1 관리 감사와 같은 말을 쓰지 않는다 — 따로 둔 까닭이 관리 감사가 처음 만난 사이에 맞지 않아서다 (구름결 "덕분에 무늬가 맑아졌어."가 관리 감사와 같았다, 2026-12-01 점검)
        Func<string, string> core = text => System.Text.RegularExpressions.Regex.Replace(
                System.Text.RegularExpressions.Regex.Replace(text, "[\\s.,!?…~]", ""), "(고마워요|고마워)$", "");
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            var care = new List<string>();
            foreach (string thank in new[] { NpcActions.ThankCalm, NpcActions.ThankJoyful })
            {
                care.AddRange(spirit.FindLines(thank, "") ?? new List<string>());
                care.AddRange(spirit.FindLines(thank, RuleBasedReactionGenerator.PartialCareVariant) ?? new List<string>());
            }
            foreach (string line in spirit.FindLines(NpcActions.ThankAwaken, "") ?? new List<string>())
            {
                string same = care.FirstOrDefault(c => core(c) == core(line));
                Check(same == null, spirit.name + " 처음 깨어남 대사가 관리 감사와 같지 않음 ← " + line + " / " + same);
            }
        }

        // ③ 행동: Positive(감사·기쁨), 입력 awaken
        ActionDefinition action = actions.Find(NpcActions.ThankAwaken);
        Check(action != null && action.animation == "Positive" && action.inputs != null && action.inputs.Contains(NpcInputs.Awaken), "thank_awaken 은 Positive, 입력 awaken");

        // ③-1 행동 카탈로그의 모든 행동에 기본 대사가 있다 (README '데이터 고치기'의 규칙인데 검사가 없었다 — 새 행동을 넣으며 풀을 빠뜨리면 조용히 공용 대사로 내려간다).
        //     대사 없는 행동(끌려갈 때)은 풀이 없어야 하고, 이야기는 페르소나 도깨비가 stories 로만 말한다
        foreach (ActionDefinition each in actions.actions)
        {
            if (NpcActions.IsSilent(each.id))
            {
                continue;
            }
            foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
            {
                bool storyOnly = each.id == NpcActions.TellStory && spirit != lines.fallback;
                bool has = storyOnly ? spirit.stories != null && spirit.stories.Count > 0 : spirit.pools.Any(pool => pool.actionId == each.id && pool.lines != null && pool.lines.Count > 0);
                Check(has, spirit.name + " 기본 대사에 행동 '" + each.id + "' 이 있음");
            }
        }

        // ④ 요청 관리자: 모델을 부르지 않고 정해진 대사로 바로 답한다. 미리 만들기에도 넣지 않는다
        var backend = new FakeBackend { Reply = "{\"line\":\"고마워.\"}" };
        var slm = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions), new NpcOutputValidator(new NpcLineFilter(forbidden), personas));
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, new RuleBasedReactionGenerator(lines, new Random(7)))
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero
        };
        ReactionRequest awaken = builder.Build(Owner(8, NpcInputs.Awaken, "CLEAR", 0)).Request;
        manager.PrefetchTemplate(awaken, 1);
        WaitPrefetch(manager);
        NpcResponse response = Ask(manager, awaken);
        Check(response.ShouldShow && response.Reaction != null && response.Reaction.ActionId == NpcActions.ThankAwaken && backend.Calls == 0
                && response.Note == NpcRequestManager.FixedLinesNote, "처음 깨어남: 모델 없이 정해진 대사로 ← " + response.Note + " / 모델 " + backend.Calls + "번");
        NpcContextInput state = Owner(8, NpcInputs.Tap, "CLEAR", 0);
        Check(!builder.PrefetchTemplates(state).Concat(builder.PrefetchRequests(state)).Any(r => r.Input == NpcInputs.Awaken), "미리 만들기에 처음 깨어남은 없다");
    }

    // 제3자 점검 (2026-12-01): 사용자가 지은 이름·닉네임은 사용자가 친 글이다 — 모델 출력의 JSON 틀이나 대사 칸으로 읽히면 안 된다
    private static void CheckNamingReview(ForbiddenCatalog forbidden, PersonaCatalog personas)
    {
        Console.WriteLine("=== 이름 짓기 반응: 제3자 점검 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };

        // ① 이름은 대사 값에서만 자리 표시로 바꾼다. 모델 출력 전체에서 바꾸면 이름이 JSON 키('line')나 행동 ID('like_name')의 일부일 때
        //    키·행동이 깨져 모든 대사가 거절됐다 (서버는 2~10자의 영문 이름도 받는다: 'in' → "l도래솔e", 'na' → "like_도래솔me")
        foreach (string name in new[] { "in", "na", "ke", "action" })
        {
            ReactionRequest request = builder.Build(Naming(5, name, "구름결")).Request;
            Check(NpcNaming.SpokenName(request) == name, "전제: 영문 이름 '" + name + "'도 부른다");
            string raw = "{\"action\":\"like_name\",\"target\":\"player\",\"line\":\"와, " + name + "! 정말 마음에 들어.\"}";
            OutputCheck check = validator.Check(raw, request);
            Check(check.IsValid && check.ActionId == NpcActions.LikeName && check.Line != null && check.Line.Contains(name),
                    "이름이 JSON 키·행동 ID의 일부여도 대사를 읽음: " + name + " ← " + check.Problem + " " + check.Detail + " / " + check.Line);
        }

        // ② 칸 채우기는 한 번에 바꾼다 — 넣은 값을 다시 칸으로 읽지 않는다. 닉네임 '{이름}'이 지은 이름으로, 이름 '{닮은것}'이 닮은 것 칸으로 읽혔다
        string owner = NpcLineSlots.Fill("{호칭}, {이름}{조사:이라는} 이름 정말 좋아.", new SlotValues { Address = "{이름}", SpiritName = "보리" });
        Check(owner == "{이름}, 보리라는 이름 정말 좋아.", "닉네임에 든 칸 모양 글자는 그대로 ← " + owner);
        string braced = NpcLineSlots.Fill("{이름}{조사:이라는} 이름, 정말 좋아.", new SlotValues { SpiritName = "{닮은것}" });
        Check(braced == "{닮은것}라는 이름, 정말 좋아.", "이름에 든 칸 모양 글자는 그대로 ← " + (braced ?? "null"));
        string echo = NpcLineSlots.Fill("{이름}, 내 {닮은것}{것조사:이랑} 닮아서 좋아.", new SlotValues { SpiritName = "구름이", EchoThing = "구름 무늬" });
        Check(echo == "구름이, 내 구름 무늬랑 닮아서 좋아.", "보통 이름·닮은 것은 예전처럼 채움 ← " + echo);
        Check(NpcLineSlots.Fill("{이름}{조사:이라는} 이름", new SlotValues()) == null, "넣을 이름이 없으면 못 씀 (null)");
        Check(NpcLineSlots.Fill("{이름}{조사:모르는꼴} 이름", new SlotValues { SpiritName = "보리" }) == null, "모르는 조사 칸이 남으면 칸 글자를 띄우지 않고 못 씀 (null)");
    }

    private static void CheckNamingRound5(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 이름 짓기 반응: 다섯째 판 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };

        // ① 어색한 대사: 걸러야 할 것 / 통과할 것
        Func<int, string, string, ReactionRequest> named = (relicId, name, previous) => builder.Build(Naming(relicId, name, previous)).Request;
        var bad = new List<KeyValuePair<string, ReactionRequest>>
        {
            new KeyValuePair<string, ReactionRequest>("벌써 하얀별빛나래구름이라는 이름이 내 귓가에 맴돌며 설렘을 느낀다.", named(8, "하얀별빛나래구름이", "하얀별빛나래")),   // N15 제 기분을 설명문으로
            new KeyValuePair<string, ReactionRequest>("이 이름 정말 좋아한다.", named(5, "보리", "구름결")),
            new KeyValuePair<string, ReactionRequest>("이름이 도윤대장이라니, 받는 사람의 정성이 느껴져.", named(8, "도윤대장", "불꽃이")),   // N07 받는 쪽은 도깨비 자신
            new KeyValuePair<string, ReactionRequest>("이 이름도 소중한 마음을 담아 줘서 고마워!", named(9, null, "몽몽이")),               // N12 할 일 문장을 옮김
            new KeyValuePair<string, ReactionRequest>("그 이름을 받아 설레는 마음이야.", named(5, "보리", "구름결")),
            new KeyValuePair<string, ReactionRequest>("소중히 콩이2를 부르고 싶어.", named(5, "콩이2", "Luna")),                          // N14 자기 이름을 남처럼 부름
        };
        bad[3] = new KeyValuePair<string, ReactionRequest>(bad[3].Key, builder.Build(Naming(9, null, "몽몽이", true)).Request);
        foreach (KeyValuePair<string, ReactionRequest> pair in bad)
        {
            OutputCheck check = validator.Check("{\"line\":\"" + pair.Key + "\"}", pair.Value);
            Check(!check.IsValid, "어색한 이름 대사는 거름: " + pair.Key + " ← " + check.Problem + " " + check.Line);
        }
        var good = new List<KeyValuePair<string, ReactionRequest>>
        {
            new KeyValuePair<string, ReactionRequest>("하얀별빛나래구름이라는 이름, 정말 근사하다!", named(8, "하얀별빛나래구름이", "하얀별빛나래")),
            new KeyValuePair<string, ReactionRequest>("보리라는 이름, 정말 좋다!", named(5, "보리", "구름결")),
            new KeyValuePair<string, ReactionRequest>("콩이2로 자주 불러 줘!", named(5, "콩이2", "Luna")),
            new KeyValuePair<string, ReactionRequest>("보리, 지어 준 마음이 느껴져 좋아.", named(5, "보리", "구름결")),
        };
        foreach (KeyValuePair<string, ReactionRequest> pair in good)
        {
            OutputCheck check = validator.Check("{\"line\":\"" + pair.Key + "\"}", pair.Value);
            Check(check.IsValid, "자연스러운 이름 대사는 통과: " + pair.Key + " ← " + check.Problem + " " + check.Detail);
        }
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string variant in NpcNaming.Changes.Concat(NpcNaming.Hooks))
            {
                foreach (string line in spirit.FindLines(NpcActions.LikeName, variant) ?? new List<string>())
                {
                    string why = NpcNaming.AwkwardIn(line, null, variant == NpcNaming.HookOwner);
                    Check(why == null, spirit.name + " 기본 이름 대사가 새 규칙에 걸리지 않음: " + line + " ← " + why);
                }
            }
        }

        // ② 견본은 상황별로 하나: 처음은 보통·닉네임·닮음, 바꾸기는 거기에 되돌림. 짧음·긺·되풀이는 보통에 합친다(프롬프트에 거리 문장을 싣지 않는다)
        foreach (int relicId in PersonaRelics)
        {
            NpcContextInput firstScreen = Owner(relicId, NpcInputs.Tap, "CLEAR", 2);
            firstScreen.PreviousSpiritName = personas.Find(relicId).name;
            List<ReactionRequest> firstTemplates = builder.PrefetchNamingTemplates(firstScreen);
            string kinds = string.Join(",", firstTemplates.Select(t => t.FindFact(NpcFactKeys.NameChange) + "/" + (t.FindFact(NpcFactKeys.NameHook) ?? "-")).ToArray());
            Check(kinds == "first/-,first/owner,first/echo", personas.Find(relicId).name + " 처음 짓기 견본 셋 (보통·닉네임·닮음) ← " + kinds);
            NpcContextInput renameScreen = Owner(relicId, NpcInputs.Tap, "CLEAR", 2);
            renameScreen.PreviousSpiritName = "까망이";
            kinds = string.Join(",", builder.PrefetchNamingTemplates(renameScreen).Select(t => t.FindFact(NpcFactKeys.NameChange) + "/" + (t.FindFact(NpcFactKeys.NameHook) ?? "-")).ToArray());
            Check(kinds == "rename/-,rename/owner,rename/echo,restore/-", personas.Find(relicId).name + " 이름 바꾸기 견본 넷 (보통·닉네임·닮음·되돌림) ← " + kinds);
        }
        NpcContextInput screen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        screen.PreviousSpiritName = "구름결";
        List<ReactionRequest> templates = builder.PrefetchNamingTemplates(screen);
        Func<string, ReactionRequest> real = name =>
        {
            NpcContextInput input = Naming(5, name, "구름결");
            input.Nickname = "도윤";
            return builder.Build(input).Request;
        };
        string plainKey = NpcLineCache.TemplateKeyOf(templates[0]);
        Check(NpcLineCache.TemplateKeyOf(real("도담이")) == plainKey && NpcLineCache.TemplateKeyOf(real("보리")) == plainKey
                && NpcLineCache.TemplateKeyOf(real("소담나래하람")) == plainKey && NpcLineCache.TemplateKeyOf(real("몽몽이")) == plainKey,
                "짧음·긺·되풀이 이름도 보통 견본의 열쇠 (거리 문장을 프롬프트에 싣지 않는다)");
        Check(!real("보리").Situation.Contains("짧") && !real("소담나래하람").Situation.Contains("길") && !real("몽몽이").Situation.Contains("소리"),
                "짧음·긺·되풀이는 상황 문장에 싣지 않음 (기본 대사의 풀은 그대로 쓴다) ← " + real("보리").Situation);
        Check(real("보리").FindFact(NpcFactKeys.NameHook) == NpcNaming.HookShort, "기뻐할 거리는 사실로 남아 기본 대사가 그 풀을 쓴다");
        string echoKey = NpcLineCache.TemplateKeyOf(templates[2]);
        Check(NpcLineCache.TemplateKeyOf(real("구름이")) == echoKey && NpcLineCache.TemplateKeyOf(real("날개별")) == echoKey && NpcLineCache.TemplateKeyOf(real("머리장식이")) == echoKey,
                "닮음은 무엇을 닮았든 한 견본의 열쇠 (닮은 것은 {닮은것} 칸)");
        Check(real("구름이").Situation.Contains("구름 무늬") && real("날개별").Situation.Contains("날개"), "상황 문장에는 실제로 닮은 것을 적는다");

        // ③ 닮은 것 칸: 견본이 닮은 것('구름 무늬')을 칸으로, 채울 때 실제로 닮은 것과 받침에 맞는 조사
        var sample = new SlotValues { Address = NpcAddress.Stranger, SpiritName = "구름솜", EchoThing = "구름 무늬" };
        string slotted = NpcLineSlots.Slotify("구름솜이라는 이름, 내 구름 무늬랑 꼭 닮았어.", sample);
        Check(slotted != null && slotted.Contains(NpcLineSlots.ThingSlot)
                && NpcLineSlots.Fill(slotted, new SlotValues { Address = NpcAddress.Stranger, SpiritName = "날개별", EchoThing = "날개" }) == "날개별이라는 이름, 내 날개랑 꼭 닮았어."
                && NpcLineSlots.Fill(slotted, new SlotValues { Address = NpcAddress.Stranger, SpiritName = "향기", EchoThing = "향" }) == "향기라는 이름, 내 향이랑 꼭 닮았어.",
                "닮은 것 칸: 실제로 닮은 것과 받침에 맞는 조사 ('랑'/'이랑') ← " + slotted);
        // 닮은 것에 기대는 꾸밈("내 털처럼 보송한")은 보관하지 않는다(Copilot 리뷰 — CheckNamingCopilot). 닮았다는 말로 '처럼'을 본다
        Check(NpcLineSlots.Fill(NpcLineSlots.Slotify("내 털처럼 꼭 닮은 이름이야.", new SlotValues { Address = NpcAddress.Stranger, SpiritName = "털솜", EchoThing = "털" }),
                new SlotValues { Address = NpcAddress.Stranger, SpiritName = "꼬리별", EchoThing = "꼬리" }) == "내 꼬리처럼 꼭 닮은 이름이야.", "받침과 상관없는 조사('처럼')는 그대로");
        Check(NpcLineSlots.Slotify("털어놓자면 정말 좋아.", new SlotValues { Address = NpcAddress.Stranger, SpiritName = "털솜", EchoThing = "털" }) == "털어놓자면 정말 좋아.",
                "닮은 것이 다른 낱말의 일부('털어놓자면')면 칸으로 만들지 않고 그대로 둔다");

        // ⑤ 첫 낱말 '소중히'는 뺐다 — "소중히 하늘이, …"·"소중히 구름이가 되어줘서"처럼 꾸밀 말 없이 이름이 이어졌다 (2026-11-30 여섯째 판). 되돌림도 같다
        foreach (ReactionRequest t in templates.Concat(new[] { builder.Build(Naming(5, null, "보리", true)).Request }))
        {
            for (int v = 0; v < 12; v++)
            {
                string starter = PromptAssembler.StarterAt(t, v);
                Check(starter != "소중히", "이름 짓기 첫 낱말에 '소중히' 없음 (" + t.FindFact(NpcFactKeys.NameChange) + ")");
            }
        }

        // ⑦ 일곱째 판 N12 (묘작이: '몽몽이' → 원래 이름 '묘작이'): "익숙한 묘작이는 원래 이름을 지켜줘서 고마워." — 자기 이름을 화제로 세워 제 마음을 남 얘기하듯 말했고,
        //    할 일 "원래 이름을 지켜 줘서 고마운 마음"을 옮겼다(되돌린 것은 지킨 게 아니다). 첫 낱말 '익숙한'은 뒤의 이름을 꾸몄다
        ReactionRequest catBack = builder.Build(Naming(9, null, "몽몽이", true)).Request;
        foreach (string third in new[] { "익숙한 묘작이는 원래 이름을 지켜줘서 고마워.", "묘작이는 정말 기뻐!", "보리는 너무 설레." })
        {
            ReactionRequest target = third.StartsWith("보리") ? builder.Build(Naming(9, "보리", "몽몽이")).Request : catBack;
            OutputCheck check = validator.Check("{\"line\":\"" + third + "\"}", target);
            Check(!check.IsValid, "자기 이름을 화제로 세워 제 마음을 남 얘기하듯 말하면 거름: " + third + " ← " + check.Problem + " " + check.Line);
        }
        // "원래 이름으로 돌려줘서 고마워."는 2026-12-09 부터 고마워뿐(ThanksOnly)으로 거른다 (CheckReview1209) — 원래 이름도 좋다는 말로 바꿨다
        foreach (string fine in new[] { "보리는 정말 예쁜 이름이야.", "보리가 마음에 들어서 기뻐.", "원래 이름도 정말 좋아!" })
        {
            ReactionRequest target = fine.StartsWith("원래") ? catBack : builder.Build(Naming(9, "보리", "몽몽이")).Request;
            OutputCheck check = validator.Check("{\"line\":\"" + fine + "\"}", target);
            Check(check.IsValid, "이름을 화제로 한 설명·좋아하는 대상으로 쓴 말은 통과: " + fine + " ← " + check.Problem + " " + check.Detail);
        }
        for (int v = 0; v < 12; v++)
        {
            catBack.Variation = v;
            string starter = PromptAssembler.StarterAt(catBack, v);
            string task = NpcNaming.Task(catBack);
            Check(starter != "익숙한" && !task.Contains("지켜"), "되돌림: 첫 낱말에 꾸밈말 '익숙한' 없음, 할 일에 '지켜' 없음 ← " + starter + " / " + task);
        }

        // ⑥ 이름 짓기 화면을 열 때는 그 도깨비를 먼저 미리 읽힌다(PrepareAsync) — 모델이 다른 도깨비를 기억하고 있으면 뒤에서 만들기는 그 도깨비를 30초 쉰 뒤에야 시작한다
        //    (PrefetchSwitchIdleDelay: 플레이어의 도깨비가 먼저). 여섯째 판 --live-name 은 장면마다 미리 만든 뒤에 미리 읽어, 바뀔 때마다 이 30초를 기다렸다(미리 만들기 590초)
        var orderBackend = new FakeBackend { Reply = "{\"line\":\"누리봄이라는 이름, 정말 좋아.\"}" };
        var orderSlm = new SlmReactionGenerator(orderBackend, new PromptAssembler(personas, actions), validator);
        orderSlm.LoadAsync(CancellationToken.None).Wait();
        Func<NpcRequestManager> fresh = () => new NpcRequestManager(orderSlm, new RuleBasedReactionGenerator(lines, new Random(7)))
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero
        };
        NpcRequestManager otherFirst = fresh();
        otherFirst.PrepareAsync(8).Wait();                  // 모델은 말발굽을 기억한다
        int before = orderBackend.Calls;
        otherFirst.PrefetchTemplate(templates[0], 1);       // 구름결의 이름 짓기 견본
        Thread.Sleep(1500);
        Check(orderBackend.Calls == before, "전제: 다른 도깨비를 기억하는 동안 이름 짓기 견본은 바로 만들지 않는다 (30초 쉰 뒤)");
        otherFirst.CancelPrefetch();
        NpcRequestManager sameFirst = fresh();
        sameFirst.PrepareAsync(5).Wait();                   // 이름 짓기 화면: 구름결을 먼저 미리 읽힌다
        before = orderBackend.Calls;
        sameFirst.PrefetchTemplate(templates[0], 1);
        Check(SpinWait.SpinUntil(() => orderBackend.Calls > before, 3000), "그 도깨비를 먼저 미리 읽히면 이름 짓기 견본을 바로 만든다");
        WaitPrefetch(sameFirst);

        // ④ 요청 관리자까지: 닮음 견본 하나로 다른 것을 닮은 이름도 바로 띄운다, 쓰면 그 상황만 다시 만든다
        var assembler = new PromptAssembler(personas, actions);
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, new RuleBasedReactionGenerator(lines, new Random(7)))
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = true,
            RefillTarget = LegacyRefillTarget
        };
        // 견본은 그 도깨비의 첫 닮은 것(구름결은 '날개솜' — 날개)으로 만든다. 다른 것(구름 무늬)을 닮은 실제 이름 '구름이'가 그 대사를 쓴다
        string echoName = templates[2].FindFact(NpcFactKeys.SpiritName);
        string echoThing = templates[2].FindFact(NpcFactKeys.NameEcho);
        Check(echoThing != "구름 무늬", "전제: 견본이 닮은 것은 구름 무늬가 아니다 ← " + echoThing);
        backend.Reply = "{\"line\":\"" + echoName + ", 내 " + echoThing + "랑 꼭 닮아서 좋아.\"}";
        manager.PrefetchTemplate(templates[2], 1);
        WaitPrefetch(manager);
        int calls = backend.Calls;
        backend.Reply = "{\"line\":\"와, 구름이! 내 구름 무늬를 닮아 설레.\"}";   // 다음 다시 만들기 몫
        NpcResponse cloud = Ask(manager, real("구름이"));
        Check(NpcRequestManager.IsPrefetched(cloud) && cloud.Reaction.Line == "구름이, 내 구름 무늬랑 꼭 닮아서 좋아.",
                "닮음 견본 하나(" + echoThing + ")로 구름 무늬를 닮은 이름도 바로 ← " + (cloud.Reaction != null ? cloud.Reaction.Line : "") + " / " + cloud.Note);
        WaitPrefetch(manager);
        // 처음 이름 짓기는 한 번뿐이라 다시 만들지 않는다 (2026-12-10 — 그 전에는 쓴 그 상황을 하나 다시 만들었다). 바꾼 이름(rename)은 아래 CheckNamingPrefetch 가 다시 채움을 본다
        Check(backend.Calls == calls && manager.Cache.TemplateCount(real("날개별")) == 0, "처음 이름 짓기는 써도 다시 만들지 않음 ← 모델 " + (backend.Calls - calls) + "번");
    }

    // ---------- 2026-12-09: 닮은 이름에는 그 도깨비의 생김새·성격을 담은 대사 ----------
    // 이름만 주자 모델이 어느 도깨비든 같은 꼴로 기뻐해, 그 도깨비의 생김새·성격이 대사에 드러나지 않았다. 그래서
    // ① 생김새·성격(personas.json 의 looks)을 두고, 이름에 그 낱말이 들면 그 것을 닮은 이름으로 본다 ('밤바다'에게 '밤' → 까만 옻칠, '봉이'에게 '리본' → 리본)
    // ② 닮은 이름에는 닮은 것을 말한 대사만 띄운다 (2026-12-09 세 번째 — E 장면 17건 중 15건이 이름에만 반응했다): 할 일·첫 낱말이 닮은 것과 이름을 잇게 하고,
    //    미리 만든 것은 닮은 것 칸이 있는 견본만(NpcLineCache), 모델은 말하지 않으면 한 번 더 만들고 그래도 아니면 닮은 것을 칸으로 넣은 기본 대사(까먹은 말 아님)
    // ③ 아무것도 닮지 않은 이름에는 도깨비의 것을 싣지 않고 미리 만든 보통 대사를 쓴다
    // ④ 첫 낱말에 그 도깨비의 감탄사를 둔다 (봉이 '후훗', 밤바다 '흠')
    private static void CheckNamingPersonaLooks(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 이름 짓기: 닮은 이름에는 도깨비의 생김새·성격 (2026-12-09) ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        string thing;

        // 자료: 아홉 도깨비 모두 생김새·성격이 넷 이상이고 낱말이 비지 않음. 미리 만들기 견본 이름(누리봄·하람솔·다온별·다온솔)은 어느 도깨비에게도 닮음이 아님
        foreach (int relicId in PersonaRelics)
        {
            Persona p = personas.Find(relicId);
            Check(p.looks != null && p.looks.Count >= 4
                    && p.looks.All(l => l != null && !string.IsNullOrEmpty(l.thing) && l.words != null && l.words.Count > 0 && l.words.All(w => !string.IsNullOrEmpty(w) && w.Trim() == w)),
                    p.name + ": 생김새·성격이 넷 이상, 빈 낱말 없음 ← " + (p.looks == null ? 0 : p.looks.Count));
            Check(!p.looks.SelectMany(l => l.words).Any(w => w == "봄" || w == "솔" || w == "별" || w == "솜"), p.name + ": 견본 이름·끝 글자의 한 글자(봄·솔·별·솜)를 낱말로 두지 않음");
            foreach (string sample in new[] { "누리봄", "하람솔", "다온별", "다온솔" })
            {
                Check(NpcNaming.Hook(sample, p, null, out thing) != NpcNaming.HookEcho, p.name + ": 견본 이름 '" + sample + "'은 닮음이 아님 ← " + thing);
            }
        }

        // ① 닮음: 제 것을 그대로 쓴 이름은 그 것, 아니면 생김새·성격의 낱말이 든 것
        var echoes = new[]
        {
            new object[] { 7, "리본", "리본" }, new object[] { 7, "공주님", "아가씨 몸가짐" }, new object[] { 6, "밤", "까만 옻칠" }, new object[] { 6, "까망이", "까만 옻칠" },
            new object[] { 6, "진주", "자개" }, new object[] { 1, "쿠키", "구운 쿠키" }, new object[] { 9, "나비", "고양이 모습" }, new object[] { 8, "대장이", "순찰대장 모습" },
            new object[] { 3, "올챙이", "개구리 모자" }, new object[] { 4, "깜짝이", "장난" }, new object[] { 2, "복숭아", "분홍빛 몸" }, new object[] { 5, "뭉게", "구름 무늬" }
        };
        foreach (object[] e in echoes)
        {
            Persona p = personas.Find((int)e[0]);
            Check(NpcNaming.Hook((string)e[1], p, null, out thing) == NpcNaming.HookEcho && thing == (string)e[2],
                    p.name + " '" + e[1] + "' → " + e[2] + "을(를) 닮은 이름 ← " + thing);
        }
        // E 장면(--live-name)의 이름이 모두 정한 것을 닮은 이름이고 상황 문장에 그것이 실린다 — 낱말 목록이 바뀌어 시나리오가 닮음이 아니게 되면 여기서 안다
        string echoPrevious = null;
        int echoRelic = 0;
        foreach (Tuple<int, string, string> e in EchoNameScenes)
        {
            Persona p = personas.Find(e.Item1);
            string previous = echoRelic == e.Item1 ? echoPrevious : p.name;
            ReactionRequest echo = builder.Build(Naming(e.Item1, e.Item2, previous)).Request;
            Check(echo.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho && echo.FindFact(NpcFactKeys.NameEcho) == e.Item3 && echo.Situation.Contains("너의 " + e.Item3),
                    "E 장면 " + p.name + " '" + e.Item2 + "' → " + e.Item3 + "을(를) 닮은 이름, 상황 문장에 실림 ← " + echo.FindFact(NpcFactKeys.NameEcho) + " / " + echo.Situation);
            echoRelic = e.Item1;
            echoPrevious = e.Item2;
        }
        Check(PersonaRelics.All(id => EchoNameScenes.Count(e => e.Item1 == id) == 2), "E 장면: 아홉 도깨비마다 닮은 이름 둘 (처음·바꿈)");
        ReactionRequest night = builder.Build(Naming(6, "밤하늘", "밤바다")).Request;
        Check(night.Situation == "주인이 처음으로 이름을 지어 주었다. 그 이름은 너의 까만 옻칠과 닮았다."
                && night.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho && night.FindFact(NpcFactKeys.NameEcho) == "까만 옻칠",
                "밤바다에게 '밤하늘' → 상황 문장에 까만 옻칠을 닮은 이름 ← " + night.Situation);

        // ③ 아무것도 닮지 않은 이름: 도깨비의 것을 싣지 않는다 (상황 문장·사실 모두) — 미리 만든 보통 대사의 열쇠
        foreach (int relicId in PersonaRelics)
        {
            Persona p = personas.Find(relicId);
            NpcContextInput shownScreen = Owner(relicId, NpcInputs.Tap, "CLEAR", 2);
            shownScreen.PreviousSpiritName = p.name;
            string plainKey = NpcLineCache.TemplateKeyOf(builder.PrefetchNamingTemplates(shownScreen)[0]);
            foreach (string name in new[] { "도담이", "보리", "라온", "아롱이", "가람누리온새", "몽몽이" })
            {
                ReactionRequest plain = builder.Build(Naming(relicId, name, p.name)).Request;
                Check(plain.FindFact(NpcFactKeys.NameEcho) == null && plain.Situation == "주인이 처음으로 이름을 지어 주었다." && NpcLineCache.TemplateKeyOf(plain) == plainKey,
                        p.name + " '" + name + "': 닮지 않은 이름은 도깨비의 것 없이 보통 견본의 열쇠 ← " + plain.Situation);
            }
        }

        // ② 닮은 것을 말했는지 (받은 이름은 가리고 본다 — '리본'이라는 이름 속 글자는 내 리본을 말한 것이 아니다). 닮은 것 전체나 그 두 글자 이상 낱말이면 된다
        var validator = new NpcOutputValidator(filter, personas);
        ReactionRequest ribbon = builder.Build(Naming(7, "리본", "봉이")).Request;
        ReactionRequest plainDodam = builder.Build(Naming(6, "도담이", "밤바다")).Request;
        Func<string, ReactionRequest, bool> lacks = (line, request) =>
                NpcNaming.MissingThingIn(NpcNaming.Masked(line, NpcNaming.SpokenName(request), request.FindFact(NpcFactKeys.NameEcho)), request) != null;
        Check(lacks("밤하늘, 정말 예쁜 이름이야.", night) && lacks("리본, 정말 고운 이름이야.", ribbon), "닮은 이름인데 닮은 것 이야기가 없음 (이름 '리본'만 있고 내 리본은 없음)");
        ReactionRequest lotus = builder.Build(Naming(2, "연꽃이", "향산이")).Request;
        Check(!lacks("연꽃이, 내 연꽃이랑 잘 어울려!", lotus) && lacks("연꽃이, 정말 고운 이름이야.", lotus)
                && NpcNaming.Masked("연꽃이, 내 연꽃이랑 잘 어울려!", "연꽃이", "연꽃") == NpcNaming.Placeholder + ", 내 연꽃이랑 잘 어울려!",
                "이름이 받침 있는 것 + '이'('연꽃이')면 '내 연꽃이랑'은 그 것 + 조사 — 이름으로 가리지 않음");
        Check(!lacks("밤하늘이라니, 내 까만 옻칠을 닮았네.", night) && !lacks("밤하늘, 내 옻칠이랑 꼭 닮았어.", night) && !lacks("리본이라니, 내 리본이랑 꼭 닮았어.", ribbon)
                && !lacks("도담이, 정말 예쁜 이름이야.", plainDodam), "닮은 것(전체나 그 낱말)을 말했거나, 닮지 않은 이름이면 빠진 것 없음");
        // 출력 검사는 거르지 않는다 — 걸리면 '까먹은 말'로 넘어간다. 생성기가 보고(EchoMissing) 닮은 것을 넣은 기본 대사로 넘긴다
        Check(validator.Check("{\"line\":\"밤하늘, 정말 예쁜 이름이야.\"}", night).IsValid, "닮은 것 없는 대사도 출력 검사는 통과 (생성기·보관함이 본다)");

        // 할 일: 닮은 이름에는 닮은 것과 그 이름을 잇는 할 일 — 보통 할 일("그 이름으로 불리고 싶은 마음")을 받으면 "사또라 불리고 싶어"처럼 이름에만 반응했다 (E 장면 2026-12-09)
        var echoTasks = new HashSet<string>();
        int nightVariation = night.Variation;
        for (int v = 0; v < 10; v++)
        {
            night.Variation = v;
            string task = NpcNaming.Task(night);
            echoTasks.Add(task);
            // 받은 이름도 실제 글자로 (2026-12-10) — '그 이름'으로 가리키면 옮긴 대사가 닮은 것만 말하고 받은 이름을 뺐다 (PC 시험 바꿈·닮음 0/8)
            Check(task.Contains("내 까만 옻칠") && task.Contains("밤하늘") && !task.Contains("그 이름") && task.EndsWith("마음을 한 문장으로 말한다")
                    && filter.Find(task.Replace(" 한 문장으로 말한다", "")) == null && NpcNaming.CalledBeforeIn(task) == null && NpcNaming.GreetingIn(task) == null,
                    "닮은 이름의 할 일은 닮은 것과 받은 이름을 둘 다 실제 글자로 잇는 꼴: " + task);
        }
        night.Variation = nightVariation;
        Check(echoTasks.Count >= 4, "닮은 이름의 할 일이 요청마다 갈림 (" + echoTasks.Count + "가지)");
        Check(NpcNaming.Task(ribbon).Contains("내 리본") && NpcNaming.Task(plainDodam).IndexOf("까만", StringComparison.Ordinal) < 0
                && NpcNaming.Task(builder.Build(Naming(6, "밤바다", "까망이", true)).Request).Contains("원래 이름"),
                "할 일의 닮은 것은 그 이름이 닮은 것, 닮지 않은 이름·되돌림에는 싣지 않음");

        // 보관함: 닮은 이름에는 닮은 것 칸이 있는 견본만 쓴다 — 칸 없는 견본("흠, 진주라 불리고 싶어.")은 넣지 않고, 파일에 남은 것은 꺼낼 때 버린다
        NpcContextInput nightScreen = Owner(6, NpcInputs.Tap, "CLEAR", 2);
        nightScreen.PreviousSpiritName = "밤바다";
        ReactionRequest echoTemplate = builder.PrefetchNamingTemplates(nightScreen).First(t => t.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho);
        string sampleName = echoTemplate.FindFact(NpcFactKeys.SpiritName);
        string sampleThing = echoTemplate.FindFact(NpcFactKeys.NameEcho);
        Check(NpcLineCache.TemplateKeyOf(echoTemplate) == NpcLineCache.TemplateKeyOf(night), "전제: 밤하늘은 밤바다의 닮음 견본(" + sampleName + " → " + sampleThing + ")과 같은 열쇠");
        var cache = new NpcLineCache();
        Check(!cache.AddTemplate(echoTemplate, ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player, sampleName + ", 정말 반짝이는 이름이야.", ReactionSource.Slm, null))
                && cache.TemplateCount(night) == 0, "닮은 것 칸이 없는 견본은 닮음 열쇠에 넣지 않음");
        foreach (string linked in new[] { ", 내 " + sampleThing + "랑 꼭 닮았어.", ", 내 " + sampleThing + "를 보고 지었구나?", ", 내 " + sampleThing + "가 마음에 들었구나!" })
        {
            var one = new NpcLineCache();
            bool added = one.AddTemplate(echoTemplate, ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player, sampleName + linked, ReactionSource.Slm, null));
            ReactionResult taken = one.TryTakeTemplate(night, null);
            Check(added && taken != null && taken.Line.StartsWith("밤하늘, 내 까만 옻칠", StringComparison.Ordinal),
                    "닮은 것과 이름을 잇는 견본('닮·보고·마음에')은 실제 닮은 것으로 채워 씀 ← " + (taken != null ? taken.Line : "null"));
        }
        Check(!new NpcLineCache().AddTemplate(echoTemplate, ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player, sampleName + ", 내 " + sampleThing + "가 맛있었구나!", ReactionSource.Slm, null)),
                "그 것에 기댄 말('맛있었구나')은 다른 것으로 채우면 어긋나 넣지 않음");
        //    이 규칙 전에 만들어 파일에 남은 칸 없는 닮음 견본은 꺼내지 않고 버린다 (다른 닮은 이름에도 쓸 수 없다)
        var legacy = new NpcLineCache();
        Check(legacy.ImportTemplates(new[] { new NpcLineCache.StoredTemplate { Key = NpcLineCache.TemplateKeyOf(echoTemplate), At = DateTime.UtcNow,
                Result = ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player, NpcLineSlots.NameSlot + ", 정말 반짝이는 이름이야.", ReactionSource.Slm, null) } }) == 1
                && legacy.TemplateCount(night) == 1, "전제: 파일에서 칸 없는 닮음 견본 하나를 읽음");
        Check(legacy.TryTakeTemplate(night, null) == null && legacy.TemplateCount(night) == 0, "파일에 남은 칸 없는 닮음 견본은 꺼내지 않고 버림");

        // 생성기·요청 관리자: 닮은 것 없이 통과한 대사면 한 번 더 만들어, 닮은 것을 말하면 그 대사를, 또 말하지 않으면 닮은 것을 칸으로 넣은 기본 대사를 띄운다 (까먹은 말 아님)
        var assembler = new PromptAssembler(personas, actions);
        var backend = new FakeBackend { Reply = "{\"line\":\"밤하늘, 내 까만 옻칠이랑 꼭 닮았어.\"}" };
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, new RuleBasedReactionGenerator(lines, new Random(7))) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        backend.Replies.Enqueue("{\"line\":\"밤하늘, 정말 예쁜 이름이야.\"}");
        int calls = backend.Calls;
        NpcResponse served = Ask(manager, builder.Build(Naming(6, "밤하늘", "밤바다")).Request);
        Check(served.ShouldShow && served.Reaction.Source == ReactionSource.Slm && served.Reaction.Line == "밤하늘, 내 까만 옻칠이랑 꼭 닮았어." && backend.Calls - calls == 2,
                "닮은 것 없는 첫 대사 대신 한 번 더 만든 '내 까만 옻칠' 대사를 띄움 ← " + (served.Reaction != null ? served.Reaction.Line : "") + " / " + served.Note + " / 모델 " + (backend.Calls - calls) + "번");
        WaitPrefetch(manager);
        backend.Replies.Enqueue("{\"line\":\"까망이, 정말 예쁜 이름이야.\"}");
        backend.Replies.Enqueue("{\"line\":\"까망이, 정말 멋진 이름이야.\"}");
        calls = backend.Calls;
        served = Ask(manager, builder.Build(Naming(6, "까망이", "밤하늘")).Request);
        Check(served.ShouldShow && served.UsedFallback && served.Reaction.Line.Contains("내 까만 옻칠") && served.Reaction.Line.Contains("까망이")
                        && lines.Find(6).FindLines(NpcActions.LikeName, NpcNaming.HookEcho)
                        .Any(l => NpcLineSlots.Fill(l, SlotValues.FromRequest(builder.Build(Naming(6, "까망이", "밤하늘")).Request)) == served.Reaction.Line) && backend.Calls - calls == 2,
                "두 번 다 닮은 것이 없으면 받은 이름과 닮은 것을 함께 넣은 기본 대사 (까먹은 말·이름에만 반응한 대사·이름을 부르지 않는 대사 아님, CodeRabbit 리뷰) ← "
                + (served.Reaction != null ? served.Reaction.Line : "") + " / " + served.Note + " / 모델 " + (backend.Calls - calls) + "번");
        //    부를 수 없는 이름(spirit_name 사실이 없음)이면 이름 칸 대사를 채우지 못해 이름 없는 닮음 대사 — 닮은 것은 그대로 말한다
        ReactionRequest unspeakableEcho = builder.Build(Naming(6, "까망이", "밤하늘")).Request;
        unspeakableEcho.Facts.RemoveAll(f => f.Key == NpcFactKeys.SpiritName);
        ReactionResult unspokenLine = new RuleBasedReactionGenerator(lines, new Random(7)).Generate(unspeakableEcho, CancellationToken.None);
        Check(unspokenLine.IsSuccess && unspokenLine.Line.Contains("내 까만 옻칠") && !unspokenLine.Line.Contains("까망이") && !unspokenLine.Line.Contains("{"),
                "부를 수 없는 이름의 닮음 기본 대사는 이름 없이 닮은 것만 ← " + unspokenLine.Line);
        WaitPrefetch(manager);
        backend.Replies.Enqueue("{\"line\":\"도담이, 정말 예쁜 이름이야.\"}");
        calls = backend.Calls;
        served = Ask(manager, builder.Build(Naming(6, "도담이", "까망이")).Request);
        Check(served.ShouldShow && served.Reaction.Line == "도담이, 정말 예쁜 이름이야." && backend.Calls - calls == 1, "닮지 않은 이름은 더 만들지 않음 ← 모델 " + (backend.Calls - calls) + "번");
        //    닮은 이름이 아닌 실패도 까먹은 말이 아니라 받은 이름을 칸에 넣은 기본 대사다 (2026-12-10 — 그 전에는 까먹은 말이었다)
        backend.Replies.Enqueue("{\"line\":\"고마워, 정말 기뻐!\"}");
        served = Ask(manager, builder.Build(Naming(6, "보름이", "도담이")).Request);
        Check(served.ShouldShow && served.UsedFallback && served.Reaction.Line.Contains("보름이") && !served.Reaction.Line.Contains("까먹"),
                "닮지 않은 이름의 실패는 받은 이름을 넣은 기본 대사 (까먹은 말 아님) ← " + (served.Reaction != null ? served.Reaction.Line : ""));

        // 기본 대사: 아홉 도깨비의 닮음 풀이 모두 닮은 것을 칸으로 말하고, 채우면 말투·금칙어·길이에 맞음
        var rule = new RuleBasedReactionGenerator(lines, new Random(3));
        foreach (Tuple<int, string, string> e in EchoNameScenes)
        {
            Persona p = personas.Find(e.Item1);
            ReactionRequest echo = builder.Build(Naming(e.Item1, e.Item2, p.name)).Request;
            List<string> pool = lines.Find(e.Item1).FindLines(NpcActions.LikeName, NpcNaming.HookEcho);
            Check(pool != null && pool.Count >= 2 && pool.All(l => l.Contains(NpcLineSlots.ThingSlot)), p.name + ": 닮음 기본 대사가 모두 닮은 것 칸을 가짐");
            foreach (string template in pool ?? new List<string>())
            {
                string filled = NpcLineSlots.Fill(template, SlotValues.FromRequest(echo));
                string wrong = null;
                Check(filled != null && filled.Contains("내 " + e.Item3) && filter.IsAllowed(filled) && filled.Length <= validator.LimitFor(NpcInputs.Name)
                        && NpcLineChecks.SpeechMatches(filled, p.endingHint, out wrong), p.name + " '" + e.Item2 + "' 닮음 기본 대사: " + filled + (wrong != null ? " ← " + wrong : ""));
            }
            ReactionResult ruled = rule.Generate(echo, CancellationToken.None);
            Check(ruled.IsSuccess && NpcNaming.SaysEchoThing(ruled.Line, echo), p.name + " '" + e.Item2 + "': 규칙 기반 생성기의 닮음 대사가 닮은 것을 말함 ← " + ruled.Line);
        }

        // ④ 첫 낱말: 도깨비마다 제 감탄사가 한 자리 (처음·바꿈은 '오', 되돌림은 '와' 자리). 아홉이 모두 다르고, 번호를 돌리면 실제로 나오며, 고마워뿐 검사가 곁들이는 말로 안다
        string[] common = PromptAssembler.NameStarters(NoPersonaRelic, false);
        string[] commonBack = PromptAssembler.NameStarters(NoPersonaRelic, true);
        var owns = new List<string>();
        foreach (int relicId in PersonaRelics)
        {
            string[] first = PromptAssembler.NameStarters(relicId, false);
            string[] back = PromptAssembler.NameStarters(relicId, true);
            string[] own = first.Except(common).ToArray();
            Check(own.Length == 1 && back.Except(commonBack).SequenceEqual(own) && first.Length == common.Length && back.Length == commonBack.Length,
                    relicId + "번: 이름 짓기 첫 낱말에 제 감탄사 하나 ← " + string.Join("/", first) + " · " + string.Join("/", back));
            if (own.Length != 1)
            {
                continue;
            }
            owns.Add(own[0]);
            ReactionRequest naming = builder.Build(Naming(relicId, "도담이", personas.Find(relicId).name)).Request;
            Check(Enumerable.Range(0, 6).Any(v => PromptAssembler.StarterAt(naming, v) == own[0]), relicId + "번: 번호를 돌리면 감탄사 '" + own[0] + "'가 첫 낱말로 나옴");
            Check(NpcNaming.ThanksOnlyIn(own[0] + ", " + NpcNaming.Placeholder + ", 고마워!", true) != null, relicId + "번: '" + own[0] + ", 이름, 고마워!'는 여전히 고마워뿐");
        }
        Check(owns.Distinct().Count() == PersonaRelics.Length, "아홉 도깨비의 이름 짓기 감탄사가 모두 다름 ← " + string.Join("/", owns.ToArray()));
        //    닮은 이름은 닮은 것으로 잇는 첫머리('내'·'이름이'…)에 제 감탄사 하나 — '벌써'·'이제'는 "벌써 쿠키라는 이름이 생겨서 설레!"처럼 이름에만 반응했다
        foreach (int relicId in PersonaRelics)
        {
            string[] echoStarters = PromptAssembler.NameStarters(relicId, false, true);
            string own = PromptAssembler.NameStarters(relicId, false).Except(common).Single();
            // 첫 낱말은 할 일과 따로 고른다 — 한 가지 말꼴에만 맞는 낱말('혹시'는 묻는 말에만)은 두지 않는다: "혹시 리본이라는 이름을 들으니 내 리본이 생각나 너무 기뻐." (2026-12-09)
            Check(echoStarters.Contains("내") && echoStarters.Contains(own) && !echoStarters.Contains("벌써") && !echoStarters.Contains("이제")
                    && !echoStarters.Any(w => w == "혹시" || w == "어쩐지" || w == "그러고 보니" || w == "설마")
                    && PromptAssembler.NameStarters(relicId, true, true).SequenceEqual(PromptAssembler.NameStarters(relicId, true)),
                    relicId + "번: 닮은 이름의 첫 낱말 ← " + string.Join("/", echoStarters));
            ReactionRequest echo = builder.Build(Naming(relicId, EchoNameScenes.First(e => e.Item1 == relicId).Item2, personas.Find(relicId).name)).Request;
            Check(Enumerable.Range(0, 6).All(v => echoStarters.Contains(PromptAssembler.StarterAt(echo, v))), relicId + "번: 닮은 이름 요청은 그 첫 낱말 목록에서 고름");
            Check(new HashSet<string>(Enumerable.Range(0, 40).Select(v => PromptAssembler.StarterAt(echo, v))).Count > new NpcRequestManager(null, new RuleBasedReactionGenerator(lines, new Random(1))).RecentLineCount,
                    relicId + "번: 닮은 이름 첫 낱말 수 > 최근 대사 기준");
        }
        Check(NpcNaming.ThanksOnlyIn("와, " + NpcNaming.Placeholder + ", 고마워!", true) != null, "닮은 이름 첫 낱말 '와'를 곁들여도 고마워뿐");
    }

    // ---------- 2026-12-08: 이름 짓기 대사는 '이름을 지어 준 일'에 반응한다 ----------
    // 관리 감사와 이름 짓기 대사가 비슷해 구분되지 않았다 — 이름 짓기의 할 일 하나("지어 줘서 고마운 마음")와 첫 낱말 '고마워'가 관리 감사와 같은 꼴("고마워, 정말 기뻐!")을 만들었다.
    // 플레이어의 입력(지은 이름)에 반응하는 유일한 AI 대사라, 그 이름에 반응했다는 것이 드러나야 한다:
    // ① 할 일·첫 낱말에 고마움을 주지 않고 '이름'에만 있는 거리(이름이 생김·내 이름이 됨·소리·어울림)를 준다
    // ② 출력 검사가 받은 이름이 없는 대사(NameMissing)와, 이름을 빼면 고맙다는 말뿐인 대사(ThanksOnly)를 거른다 — 관리 감사 대사는 이름 짓기 대사로 통과하지 않는다
    // ③ 파일에 남은, 이 검사 전에 만든 견본도 꺼낼 때 같은 기준으로 거른다
    private static void CheckNamingReactsToName(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 이름 짓기: 지어 준 이름에 반응 (2026-12-08) ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        var assembler = new PromptAssembler(personas, actions);
        var validator = new NpcOutputValidator(filter, personas);
        ReactionRequest first = builder.Build(Naming(5, "구름이", "구름결")).Request;
        ReactionRequest rename = builder.Build(Naming(5, "보리", "구름이")).Request;
        ReactionRequest restore = builder.Build(Naming(5, null, "보리", true)).Request;
        ReactionRequest unnamed = builder.Build(Naming(5, "바보", "구름결")).Request;
        Check(NpcNaming.SpokenName(unnamed) == null && first.FindFact(NpcFactKeys.NameChange) == NpcNaming.First && rename.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename,
                "전제: 처음·바꿈·되돌림·부를 수 없는 이름 요청");

        // ① 할 일·첫 낱말: 고마움을 주지 않는다. 처음·바꿈의 할 일은 모두 '그 이름'·'내 이름'으로 이름을 가리킨다 (닮은 이름은 받은 이름을 실제 글자로 적는다, 2026-12-10). 바꿈에는 '처음으로'가 없다
        foreach (ReactionRequest request in new[] { first, rename, restore, unnamed })
        {
            int saved = request.Variation;
            for (int v = 0; v < 12; v++)
            {
                request.Variation = v;
                string task = NpcNaming.Task(request);
                string starter = PromptAssembler.Starter(request);
                NpcPrompt prompt = assembler.Build(request);
                Check(!task.Contains("고마") && starter != "고마워" && starter != "덕분에" && !prompt.User.Contains("고마"),
                        request.FindFact(NpcFactKeys.NameChange) + " #" + v + " 할 일·첫 낱말·프롬프트에 고마움이 없음 ← " + task + " / " + starter);
                if (request == first || request == rename)
                {
                    Check(task.Contains("그 이름") || task.Contains("내 이름") || (NpcNaming.SpokenName(request) != null && task.Contains(NpcNaming.SpokenName(request))), request.FindFact(NpcFactKeys.NameChange) + " #" + v + " 할 일이 받은 이름을 가리킴 ← " + task);
                }
                if (request == rename)
                {
                    Check(!task.Contains("처음"), "바꿈의 할 일에 '처음'이 없음 ← " + task);
                }
            }
            request.Variation = saved;
        }

        // ② 출력 검사: 받은 이름이 없거나 고맙다는 말뿐이면 거른다
        Expect(validator, "{\"line\":\"정말 기뻐, 고마워!\"}", first, OutputProblem.NameMissing, "받은 이름 없이 기쁘고 고맙다는 말");
        Expect(validator, "{\"line\":\"그 이름이 정말 마음에 들어!\"}", first, OutputProblem.NameMissing, "'그 이름'만 말하고 받은 이름은 없음");
        Expect(validator, "{\"line\":\"새 이름 정말 좋아!\"}", rename, OutputProblem.NameMissing, "바꿈도 '새 이름'만으로는 받은 이름에 반응한 말이 아님");
        Expect(validator, "{\"line\":\"정말 고마워!\"}", restore, OutputProblem.NameMissing, "되돌림에 이름 이야기 없이 고마워만");
        Expect(validator, "{\"line\":\"정말 기뻐!\"}", unnamed, OutputProblem.NameMissing, "부를 수 없는 이름에 '이름'이라는 말도 없음");
        Expect(validator, "{\"line\":\"구름이, 고마워!\"}", first, OutputProblem.ThanksOnly, "이름을 빼면 고마워뿐");
        Expect(validator, "{\"line\":\"구름이라는 이름 지어 줘서 정말 고마워.\"}", first, OutputProblem.ThanksOnly, "'이름 지어 줘서 고마워'는 관리 감사('닦아 줘서 고마워')와 같은 꼴");
        Expect(validator, "{\"line\":\"예쁜 이름 지어 줘서 고마워!\"}", unnamed, OutputProblem.ThanksOnly, "부를 수 없는 이름도 고맙다는 말뿐이면 거름");
        Expect(validator, "{\"line\":\"구름이라는 이름, 고마운 마음 전할게!\"}", first, OutputProblem.ThanksOnly, "'고마운 마음 전할게'도 고맙다는 말뿐");
        // 이 도깨비의 관리 감사 기본 대사는 하나도 이름 짓기 대사로 통과하지 않는다 — 두 반응이 구분되는 것을 대사로 확인한다
        // 이름은 '몽실이' — '구름이'로 하면 관리 감사의 "구름이 걷힌 것처럼"이 이름을 말한 것으로 보인다 (이름이 흔한 낱말이면 생기는 일이라 맞는 동작이다)
        ReactionRequest mongsil = builder.Build(Naming(5, "몽실이", "구름결")).Request;
        SpiritLines cloud = lines.Find(5);
        int careLines = 0;
        foreach (string action in new[] { NpcActions.ThankJoyful, NpcActions.ThankCalm })
        {
            foreach (string careLine in cloud.FindLines(action, null) ?? new List<string>())
            {
                careLines++;
                OutputCheck asNaming = validator.Check("{\"line\":\"" + careLine + "\"}", mongsil);
                Check(!asNaming.IsValid, "관리 감사 대사는 이름 짓기 대사로 통과하지 않음: " + careLine + " ← " + asNaming.Problem);
            }
        }
        Check(careLines >= 5, "전제: 구름결의 관리 감사 기본 대사가 있음 (" + careLines + "개)");
        // 지어 준 이름에 반응한 말은 통과 — 고마움을 곁들여도 이름 이야기가 있으면 된다
        var reacting = new List<KeyValuePair<string, ReactionRequest>>
        {
            new KeyValuePair<string, ReactionRequest>("이제 구름이가 내 이름이야!", first),
            new KeyValuePair<string, ReactionRequest>("구름이, 소리가 참 좋아!", first),
            new KeyValuePair<string, ReactionRequest>("처음으로 내 이름이 생겨 설레!", unnamed),
            new KeyValuePair<string, ReactionRequest>("보리, 나랑 잘 어울려서 신나.", rename),
            new KeyValuePair<string, ReactionRequest>("보리라니, 지어 줘서 고마워!", rename),
            new KeyValuePair<string, ReactionRequest>("원래 이름도 정말 좋아!", restore),
            new KeyValuePair<string, ReactionRequest>("내 이름은 역시 구름결이야.", restore),
        };
        foreach (KeyValuePair<string, ReactionRequest> pair in reacting)
        {
            OutputCheck check = validator.Check("{\"line\":\"" + pair.Key + "\"}", pair.Value);
            Check(check.IsValid, "지어 준 이름에 반응한 말은 통과: " + pair.Key + " ← " + check.Problem + " " + check.Detail);
        }
        Check(NpcNaming.MissingNameIn("정말 기뻐!", builder.Build(Owner(5, NpcInputs.Care, "FADED", 9)).Request) == null
                && validator.Check("{\"action\":\"thank_joyful\",\"line\":\"고마워, 정말 개운해!\"}", builder.Build(Owner(5, NpcInputs.Care, "FADED", 9)).Request).IsValid,
                "이름 짓기가 아닌 반응(관리 감사)은 이 검사를 받지 않음");

        // SLM 생성기: 이름 없는 대사는 다시 만들고, 그래도 없으면 기본 대사로 — 띄우는 모델 대사에는 받은 이름이 있다
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator) { MaxAttempts = 2 }; // 다시 만들기 자체를 본다 (기본은 1)
        slm.LoadAsync(CancellationToken.None).Wait();
        backend.Replies.Enqueue("{\"line\":\"고마워, 정말 기뻐!\"}");
        backend.Replies.Enqueue("{\"line\":\"도담이, 소리가 참 좋아!\"}");
        ReactionResult retried = Run(slm, builder.Build(Naming(5, "도담이", "구름결")).Request);   // 닮지 않은 이름 — 닮은 이름은 닮은 것도 말해야 한다 (2026-12-09)
        Check(retried.IsSuccess && retried.Line == "도담이, 소리가 참 좋아!" && backend.Calls == 2,
                "이름 없는 첫 대사는 거르고 다시 만든 대사를 씀 ← " + retried.Line + " / " + retried.Note + " / 모델 " + backend.Calls + "번");

        // ③ 미리 만든 견본: 이 검사 전에 만들어 파일에 남은 대사(이름 없음·고마워뿐)는 꺼내지 않는다. 이름이 든 견본은 실제 이름으로 채워 꺼낸다
        NpcContextInput screen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        screen.PreviousSpiritName = "구름결";
        ReactionRequest template = builder.PrefetchNamingTemplates(screen).First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest real = builder.Build(Naming(5, "보리", "구름결")).Request;
        Check(NpcLineCache.TemplateKeyOf(template) == NpcLineCache.TemplateKeyOf(real), "전제: 견본과 실제 이름 '보리'가 같은 열쇠");
        string sample = template.FindFact(NpcFactKeys.SpiritName);
        // 예전 견본은 하나씩 따로 넣는다 — 같은 보관함에 넣으면 다음 넣기가 지금 규칙에 걸리는 앞 견본을 먼저 버린다 (Copilot 리뷰: 넣기·세기·꺼내기가 한 판정)
        foreach (string oldLine in new[] { "정말 마음에 들어, 고마워!", sample + ", 고마워!" })
        {
            var oldCache = new NpcLineCache();
            Check(oldCache.AddTemplate(template, ReactionResult.Success("o", NpcActions.LikeName, NpcTargets.Player, oldLine, ReactionSource.Slm, null))
                    && oldCache.TemplateCount(real) == 1, "전제: 예전 견본이 보관함에 들어감: " + oldLine);
            Check(oldCache.TryTakeTemplate(real, null) == null && oldCache.UsableTemplateCount(real, int.MaxValue) == 0, "예전 견본은 실제 이름에 쓰지 않음 (그 자리에서 만든다): " + oldLine);
        }
        var cache = new NpcLineCache();
        cache.AddTemplate(template, ReactionResult.Success("n1", NpcActions.LikeName, NpcTargets.Player, sample + ", 소리가 참 좋아!", ReactionSource.Slm, null));
        ReactionResult taken = cache.TryTakeTemplate(real, null);
        Check(taken != null && taken.Line == "보리, 소리가 참 좋아!", "이름이 든 견본은 실제 이름으로 채워 꺼냄 ← " + (taken != null ? taken.Line : "null"));
    }

    // ---------- 2026-12-09 CodeRabbit 리뷰 (fix/name) ----------
    // ① 닮음 거리에서 이름이 닮은 것보다 길면('날개별'·'날개') '내 날개별'의 이름을 가린다 — 가리지 않아 받은 이름이 없다(NameMissing)고 걸렀다
    // ② 이름을 감싼 따옴표 뒤의 조사도 걷어 고마워뿐을 가린다 ("'몽실이'라는 이름 지어 줘서 고마워!") — 출력 검사와 보관함 둘 다
    // ③ 되돌림의 "원래 이름으로 돌려줘서 고마워."도 고마워뿐
    // ④ 두 문장이면 고마움이 든 문장보다 이름에 반응한 문장을 남긴다 ("구름이, 소리가 참 좋아! 이름 지어 줘서 고마워!")
    // ⑤ 다음에 만들 상황은 쓸 수 있는 대사 수로 고른다 (지금 규칙에 걸리는 지난 대사는 세지 않는다)
    // ⑥ 모델에 닿지 않고 끝난 미리 만들기(Unsupported)는 기기 속도로 재지 않는다
    // 고침을 하나씩 끄면 아래 해당 검사가 실패한다
    private static void CheckReview1209(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-09 리뷰: 이름 가리기·따옴표·되돌림 고마워뿐·남길 문장·쓸 수 있는 수로 차례·속도 표본 ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        var validator = new NpcOutputValidator(filter, personas);

        // ①
        ReactionRequest wingStar = builder.Build(Naming(5, "날개별", "구름결")).Request;
        Check(wingStar.FindFact(NpcFactKeys.NameEcho) == "날개" && NpcNaming.SpokenName(wingStar) == "날개별", "전제: '날개별'은 날개를 닮은 이름 ← " + wingStar.FindFact(NpcFactKeys.NameEcho));
        Check(NpcNaming.Masked("내 날개별이 마음에 들어!", "날개별", "날개") == "내 " + NpcNaming.Placeholder + "이 마음에 들어!",
                "이름이 닮은 것보다 길면 '내 이름'도 이름으로 가림 ← " + NpcNaming.Masked("내 날개별이 마음에 들어!", "날개별", "날개"));
        Check(NpcNaming.Masked("날개, 내 날개랑 닮아서 좋아!", "날개", "날개") == NpcNaming.Placeholder + ", 내 날개랑 닮아서 좋아!",
                "이름이 닮은 것과 같으면 '내 날개'는 그 것이라 가리지 않음 (예전 Copilot 리뷰)");
        Check(NpcNaming.Masked("구름, 내 구름 무늬랑 닮았어!", "구름", "구름 무늬") == NpcNaming.Placeholder + ", 내 구름 무늬랑 닮았어!",
                "이름이 닮은 것 안에 들면 '내 …'는 그 것이라 가리지 않음");
        OutputCheck wing = validator.Check("{\"line\":\"내 날개별이 마음에 들어!\"}", wingStar);
        Check(wing.IsValid && wing.Line == "내 날개별이 마음에 들어!", "'내 날개별이 마음에 들어!'는 받은 이름을 말한 것 ← " + wing.Problem + " " + wing.Detail);

        // ②
        ReactionRequest mongsil = builder.Build(Naming(5, "몽실이", "구름결")).Request;
        Expect(validator, "{\"line\":\"'몽실이'라는 이름 지어 줘서 고마워!\"}", mongsil, OutputProblem.ThanksOnly, "따옴표로 감싼 이름 뒤의 조사도 걷어 고마워뿐을 가림");
        Expect(validator, "{\"line\":\"‘몽실이’라는 이름 지어 줘서 고마워!\"}", mongsil, OutputProblem.ThanksOnly, "둥근 따옴표도 같음");
        Check(NpcNaming.ThanksOnlyIn(NpcNaming.Placeholder + "! 이름 지어 줘서 고마워!", true) != null, "느낌표 뒤의 '이름'의 '이'를 조사로 먹지 않음 (따옴표만 건너뜀)");
        OutputCheck quoted = validator.Check("{\"line\":\"'몽실이'라는 이름, 소리가 참 좋아!\"}", mongsil);
        Check(quoted.IsValid, "따옴표로 감싼 이름에 반응한 말은 통과 ← " + quoted.Problem + " " + quoted.Detail);
        NpcContextInput screen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        screen.PreviousSpiritName = "구름결";
        ReactionRequest template = builder.PrefetchNamingTemplates(screen).First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest real = builder.Build(Naming(5, "보리", "구름결")).Request;
        string sample = template.FindFact(NpcFactKeys.SpiritName);
        string called = (sample[sample.Length - 1] - 0xAC00) % 28 != 0 ? "이라는" : "라는";   // 견본 이름의 받침에 맞는 조사 (칸 만들기가 조사도 칸으로 만든다)
        var cache = new NpcLineCache();
        Check(cache.AddTemplate(template, ReactionResult.Success("q1", NpcActions.LikeName, NpcTargets.Player, "'" + sample + "'" + called + " 이름 지어 줘서 고마워!", ReactionSource.Slm, null))
                && cache.TemplateCount(real) == 1, "전제: 따옴표로 감싼 이름의 고마워뿐 견본이 보관함에 들어감");
        Check(cache.UsableTemplateCount(real, int.MaxValue) == 0 && cache.TryTakeTemplate(real, null) == null, "보관함도 따옴표로 감싼 이름의 고마워뿐 견본을 쓰지 않음");
        cache = new NpcLineCache();   // 앞 견본과 칸('{이름}' 따위)이 같아 겹친다고 보지 않게 따로
        bool reactingAdded = cache.AddTemplate(template, ReactionResult.Success("q2", NpcActions.LikeName, NpcTargets.Player, "'" + sample + "'" + called + " 이름, 소리가 참 좋아!", ReactionSource.Slm, null));
        ReactionResult quotedTaken = cache.TryTakeTemplate(real, null);
        Check(reactingAdded, "전제: 따옴표로 감싼 이름에 반응한 견본이 보관함에 들어감");
        Check(quotedTaken != null && quotedTaken.Line.StartsWith("'보리'", StringComparison.Ordinal) && quotedTaken.Line.EndsWith("소리가 참 좋아!", StringComparison.Ordinal),
                "따옴표로 감싼 이름에 반응한 견본은 실제 이름으로 채워 꺼냄 ← " + (quotedTaken != null ? quotedTaken.Line : "null"));

        // ③
        ReactionRequest restore = builder.Build(Naming(5, null, "보리", true)).Request;
        Expect(validator, "{\"line\":\"원래 이름으로 돌려줘서 고마워.\"}", restore, OutputProblem.ThanksOnly, "되돌림: 돌려 줘서 고맙다는 말뿐");
        Expect(validator, "{\"line\":\"원래 이름으로 되돌려 줘서 정말 고마워!\"}", restore, OutputProblem.ThanksOnly, "되돌림: '되돌려 줘서'도 같음");
        foreach (string fine in new[] { "원래 이름도 정말 좋아!", "원래 이름으로 돌아오니 마음이 편해, 고마워." })
        {
            OutputCheck check = validator.Check("{\"line\":\"" + fine + "\"}", restore);
            Check(check.IsValid, "되돌림: 원래 이름에 대한 마음이 있으면 통과: " + fine + " ← " + check.Problem + " " + check.Detail);
        }

        // ④
        ReactionRequest first = builder.Build(Naming(5, "구름이", "구름결")).Request;
        const string two = "구름이, 소리가 참 좋아! 이름 지어 줘서 고마워!";
        Check(NpcLineChecks.KeepOneSentence(two, false) == "이름 지어 줘서 고마워!", "전제: 한 문장 줄이기만으로는 고마움이 든 둘째 문장을 남김");
        OutputCheck kept = validator.Check("{\"line\":\"" + two + "\"}", first);
        Check(kept.IsValid && kept.Line == "구름이, 소리가 참 좋아!", "두 문장이면 이름에 반응한 문장을 남김 ← " + kept.Problem + " " + kept.Line);
        OutputCheck care = validator.Check("{\"action\":\"thank_joyful\",\"line\":\"몸이 반짝반짝해져서 기뻐! 닦아 줘서 고마워!\"}", builder.Build(Owner(5, NpcInputs.Care, "FADED", 9)).Request);
        Check(care.IsValid && care.Line.Contains("고마워"), "이름 짓기가 아니면 예전처럼 고마움이 든 문장 ← " + care.Problem + " " + care.Line);

        // ⑤ 지금 규칙에 걸리는 지난 대사 3개가 남은 탭 인사(쓸 수 있는 것 0)를, 쓸 수 있는 대사 1개가 있는 안부보다 먼저 만든다. 보관된 수로 세면 안부(1 < 3)가 먼저였다
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        var rankGen = new PacedGenerator { Ready = false };
        var rank = new NpcRequestManager(rankGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        bool staleAdded = true;
        foreach (string old in new[] { "낡은 가가가가가가!", "낡은 나나나나나나!", "낡은 다다다다다다!" })
        {
            staleAdded &= rank.Cache.AddTemplate(Tap(8), ReactionResult.Success("s", NpcActions.Greet, NpcTargets.Player, old, ReactionSource.Slm, null));
        }
        // 규칙은 넣은 뒤에 바꾼다 (파일에서 읽은 지난 대사처럼) — 먼저 바꾸면 넣기가 지금 규칙에 걸리는 대사를 받지 않는다
        rank.Cache.Recheck = (request, result) => result.Line.StartsWith("낡은", StringComparison.Ordinal) ? null : result;
        staleAdded &= rank.Cache.AddTemplate(PacingAsk(8), ReactionResult.Success("a", NpcActions.AnswerStatus, NpcTargets.Player, "라라라라라라!", ReactionSource.Slm, null));
        Check(staleAdded && rank.Cache.TemplateCount(Tap(8)) == 3 && rank.Cache.TemplateCount(PacingAsk(8)) == 1, "전제: 탭 인사에 지난 대사 3개, 안부에 쓸 수 있는 대사 1개");
        rank.PrefetchTemplate(PacingAsk(8), 3);
        rank.PrefetchTemplate(Tap(8), 3);
        rankGen.Ready = true;
        bool rankStarted = Check(SpinWait.SpinUntil(() => rankGen.OrderSnapshot().Count >= 1, 5000), "차례 시험: 첫 생성이 시작됨");
        rank.CancelPrefetch();
        if (rankStarted) // 시작하지 않았으면 차례 목록이 비어 있다 — 실패는 위에서 셌고, 빈 목록을 읽어 Verify 를 멈추지 않는다 (CodeRabbit 리뷰)
        {
            string firstJob = rankGen.OrderSnapshot()[0];
            Check(firstJob == "8:tap", "쓸 수 있는 대사가 없는 상황(지난 대사만 남은 탭 인사)을 먼저 만듦 ← " + firstJob);
        }

        // ⑥ 느린 기기(그 자리 생성이 SlmTimeout 200ms 를 넘김)에서 페르소나 없는 도깨비(10)의 미리 만들기가 바로 Unsupported 로 끝나도 느린 기기로 남는다.
        //    재면 [끝내지 못함,0,0,0] 의 중앙값 0 으로 느리지 않다고 보아, 다음 빗나감이 쓸데없이 그 자리에서 만들어 보며 기다렸다.
        //    느린 기기는 그 자리 생성으로만 판정한다 (Copilot 리뷰: 뒤에서 만든 시간은 끊어 읽기 따위로 길어져 그 자리 생성의 증거가 아니다)
        var speedGen = new PacedGenerator
        {
            DelayMs = 400,
            ResultFor = request => request.RelicId == 10 ? ReactionResult.Failed(request.RequestId, FailReason.Unsupported, ReactionSource.Slm) : null
        };
        var speed = new NpcRequestManager(speedGen, rule)
        {
            SlmTimeout = TimeSpan.FromMilliseconds(200), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero,
            RefillAfterUse = true, RefillTarget = r => 0
        };
        NpcResponse slowAsk = Ask(speed, Tap(8));
        Check(slowAsk.UsedFallback && speed.LiveTooSlow, "전제: 그 자리 생성이 시간을 넘겨 느린 기기 ← " + slowAsk.Note);
        speed.PrefetchTemplate(Tap(10), 3);
        Check(speed.PrefetchCompletion.Wait(5000), "페르소나 없는 도깨비의 미리 만들기가 끝남");
        int unsupported = speedGen.OrderSnapshot().Count(o => o.StartsWith("10:", StringComparison.Ordinal));
        Check(unsupported == 3, "전제: 페르소나 없는 도깨비의 생성이 세 번 Unsupported 로 끝남 ← " + unsupported + "번");
        Check(speed.LiveTooSlow, "모델에 닿지 않고 끝난 생성은 기기 속도로 재지 않아 느린 기기로 남음");
        speed.CancelPrefetch();
    }

    // ---------- 2026-12-09 Copilot 리뷰 (fix/name, 두 번째) ----------
    // ①② 느린 기기: 채우지 않는 설정에서는 그 자리 생성을 빼지 않고, 느린 동안에도 SlowProbeInterval 마다 다시 잰다. 뒤에서 만든 시간은 느리다는 증거로 쓰지 않는다
    // ③ 다시 검사 결과를 다시 쓰는 열쇠는 요청의 모든 값 (Variation·RecentLines 포함)
    // ④ 지금 규칙에 걸리는 예전 견본은 겹침을 보기 전에 버린다 — 새 견본을 막지 않는다
    // ⑤⑦⑧ 고마워뿐: '구름결로'(로·으로)·'감사해'·이름 뒤 띄어 쓴 '이름'
    // ⑥ 두 문장에서 남긴 문장이 뒤 문장이어도 이름 검사는 그 문장의 고치기 전 글로 본다
    // ⑨ 진행률: 같은 상황의 변형(아침 탭·저녁 탭)이 모두 꺼내 쓸 수 있어야 찬 것 (넘긴 차례와 상관없음)
    // ⑩ 진행률·세기는 꺼내기와 같은 판정 (부탁 없는 흐려진 안부는 세지 않음)
    // ⑪ 일꾼은 플레이어를 기다리는 동안 보관 대사를 세지 않는다
    // ⑫ '내 이름은 역시 묘작이야'는 부르는 말이 아니다
    // 고침을 하나씩 끄면 아래 해당 검사가 실패한다
    private static void CheckReview1209b(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-09 Copilot 리뷰: 느린 기기 되살리기·다시 검사 열쇠·보관함 한 판정·고마워뿐·남긴 문장·진행률·세기 ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        var validator = new NpcOutputValidator(filter, personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        Func<int, ReactionRequest> tapAt = n =>
        {
            ReactionRequest request = Tap(8);
            request.Situation = "주인이 탭했다 " + n;   // 상황마다 보관함이 따로 — 앞 요청이 남긴 대사를 꺼내지 않게
            return request;
        };

        // ① 채우지 않는 설정(RefillAfterUse·UsePrefetched 가운데 하나라도 꺼짐)에서는 시간 초과 한 번으로 그 자리 생성을 빼지 않는다
        foreach (bool refill in new[] { false, true })
        {
            var noFillGen = new PacedGenerator { DelayMs = 400 };
            var noFill = new NpcRequestManager(noFillGen, rule)
            {
                SlmTimeout = TimeSpan.FromMilliseconds(200), PrefetchIdleDelay = TimeSpan.Zero, RefillAfterUse = refill, UsePrefetched = !refill, RefillTarget = r => 0
            };
            string what = refill ? "보관함을 쓰지 않음" : "쓴 만큼 채우지 않음";
            NpcResponse timedOut = Ask(noFill, tapAt(1));
            Check(timedOut.UsedFallback && noFillGen.LiveStarted == 1, "전제(" + what + "): 그 자리 생성이 시간을 넘김 ← " + timedOut.Note);
            Check(!noFill.LiveTooSlow, what + ": 시간 초과 뒤에도 느린 기기로 보지 않음");
            NpcResponse again = Ask(noFill, tapAt(2));
            Check(noFillGen.LiveStarted == 2 && (again.Note == null || !again.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal)),
                    what + ": 다음 요청도 그 자리에서 만들어 봄 ← " + again.Note);
        }
        //    채우는 설정에서는 느린 동안 건너뛰되, SlowProbeInterval 이 지나면 한 번은 그 자리에서 다시 재어 빨라진 기기를 되살린다
        // 뒤에서 채우기는 모델에 닿지 않고 끝낸다(Unsupported — 시간을 남기지 않는다). 느린 기기는 쉬지 않고 뒤에서 만들어, 그 생성이 다시 재기(모델이 놀 때만)를 막거나
        // 그 생성의 시간이 느린 기기를 풀어 이 시험이 보려는 '그 자리에서 다시 잼'을 가렸다
        var probeGen = new PacedGenerator
        {
            DelayMs = 400, ResultFor = r => r.Background ? ReactionResult.Failed(r.RequestId, FailReason.Unsupported, ReactionSource.Slm) : null
        };
        var probe = new NpcRequestManager(probeGen, rule)
        {
            // 다시 채우는 요청이어야 건너뛴다 (RefillTarget 1 — 0 이면 채우지 않아 건너뛰지 않는다, CheckReview1209d). 뒤에서 채우기는 시작하지 않게 쉬는 시간을 길게
            SlmTimeout = TimeSpan.FromMilliseconds(200), PrefetchIdleDelay = TimeSpan.FromHours(1), RefillAfterUse = true, RefillTarget = r => 1,
            SlowProbeInterval = TimeSpan.FromMilliseconds(300)
        };
        Check(Ask(probe, tapAt(1)).UsedFallback && probe.LiveTooSlow, "전제: 채우는 설정에서 시간 초과 한 번이면 느린 기기");
        NpcResponse skipped = Ask(probe, tapAt(2));
        Check(skipped.Note != null && skipped.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal) && probeGen.LiveStarted == 1,
                "느린 동안 간격 안의 빗나감은 그 자리에서 만들지 않음 ← " + skipped.Note);
        Volatile.Write(ref probeGen.DelayMs, 0);   // 기기가 빨라졌다 (다른 앱을 닫음 따위)
        int probes = 0;
        bool probedLive = true;
        for (int i = 3; i < 10 && probe.LiveTooSlow; i++)
        {
            WaitPrefetch(probe);   // 모델이 노는 때에 묻는다 — 잔 시간으로 짐작하지 않는다 (뒤의 생성이 남아 있으면 다시 재지 않는 것이 맞다)
            Thread.Sleep(350);     // 다시 잴 간격(300ms)이 지남
            NpcResponse probed = Ask(probe, tapAt(i));
            probedLive &= !probed.UsedFallback;
            probes++;
        }
        Check(probedLive && !probe.LiveTooSlow && probes <= 3, "간격이 지나면 그 자리에서 다시 재어 느린 기기에서 풀려남 (다시 잰 횟수 " + probes + ")");

        // ② 뒤에서 만든 시간은 느리다는 증거가 아니다 (끊어 읽기·플레이어를 위해 비켜 주기로 길어진다) — 그 자리 생성만 느린 기기로 만든다
        var bgGen = new PacedGenerator { DelayMs = 400 };
        var bg = new NpcRequestManager(bgGen, rule)
        {
            SlmTimeout = TimeSpan.FromMilliseconds(200), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero,
            RefillAfterUse = true, RefillTarget = r => 0
        };
        bg.PrefetchTemplate(tapAt(1), 3);
        Check(bg.PrefetchCompletion.Wait(8000) && bgGen.Started == 3 && bg.Cache.TemplateCount(tapAt(1)) == 3, "전제: 뒤에서 400ms 씩 세 번 만듦 (SlmTimeout 200ms)");
        Check(!bg.LiveTooSlow, "뒤에서 오래 걸린 생성만으로는 느린 기기로 보지 않음");
        Check(Ask(bg, tapAt(2)).UsedFallback && bg.LiveTooSlow, "그 자리 생성이 시간을 넘기면 느린 기기");
        Volatile.Write(ref bgGen.DelayMs, 0);
        bg.PrefetchTemplate(tapAt(3), 3);
        Check(bg.PrefetchCompletion.Wait(5000) && !bg.LiveTooSlow, "뒤에서 SlmTimeout 안에 끝난 생성은 빠르다는 증거라 느린 기기에서 풀려남");

        // ③ 요청의 값을 하나씩 바꾸면 다시 검사 열쇠(NpcLineCache.ValueOf)가 달라진다 — 식별자(RequestId·InteractionId)와 생성하는 동안만 붙는 시간(TimeBudget —
        //    검사 결과를 바꾸지 않는다, CodeRabbit 리뷰)만 빼고, 목록 속 값의 칸까지
        Func<ReactionRequest> sampleRequest = () =>
        {
            ReactionRequest r = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
            r.Nickname = "별";
            r.Intimacy = 1;
            r.ContentVersion = "1";
            r.Facts.Add(new Fact("k", "v"));
            r.Memory.Add(new MemoryEntry(1, "a", "b"));
            r.RecentLines = new List<string> { "지난 대사" };
            return r;
        };
        string baseValue = NpcLineCache.ValueOf(sampleRequest());
        var unseen = new List<string>();
        foreach (System.Reflection.PropertyInfo property in typeof(ReactionRequest).GetProperties())
        {
            if (!property.CanWrite || property.Name == "RequestId" || property.Name == "InteractionId" || property.Name == "TimeBudget")
            {
                continue;
            }
            ReactionRequest changed = sampleRequest();
            object value = property.GetValue(changed, null);
            Type type = property.PropertyType;
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                Type item = type.GetGenericArguments()[0];
                var list = (System.Collections.IList)value;
                list.Add(item == typeof(string) ? (object)"가" : Activator.CreateInstance(item));
                if (NpcLineCache.ValueOf(changed) == baseValue)
                {
                    unseen.Add(property.Name + "(늘림)");
                }
                if (item != typeof(string))
                {
                    foreach (System.Reflection.FieldInfo field in item.GetFields())
                    {
                        ReactionRequest inner = sampleRequest();
                        object first = ((System.Collections.IList)property.GetValue(inner, null))[0];
                        field.SetValue(first, Changed(field.FieldType, field.GetValue(first)));
                        if (NpcLineCache.ValueOf(inner) == baseValue)
                        {
                            unseen.Add(property.Name + "." + field.Name);
                        }
                    }
                }
                continue;
            }
            property.SetValue(changed, Changed(type, value), null);
            if (NpcLineCache.ValueOf(changed) == baseValue)
            {
                unseen.Add(property.Name);
            }
        }
        Check(unseen.Count == 0, "요청의 모든 값이 다시 검사 열쇠에 듦 ← 빠진 값: " + string.Join(", ", unseen.ToArray()));
        //    Variation·RecentLines 만 다른 요청에 앞 요청의 다시 검사 결과를 쓰지 않는다
        foreach (string field in new[] { "Variation", "RecentLines" })
        {
            int calls = 0;
            var memo = new NpcLineCache();
            memo.Recheck = (request, result) =>
            {
                Interlocked.Increment(ref calls);
                bool reject = field == "Variation" ? request.Variation == 5 : request.RecentLines != null && request.RecentLines.Contains("막는 값");
                return reject ? null : result;
            };
            memo.AddTemplate(Tap(8), ReactionResult.Success("m", NpcActions.Greet, NpcTargets.Player, "오늘도 반가워!", ReactionSource.Slm, null));
            ReactionRequest plain = Tap(8);
            int firstCount = memo.UsableTemplateCount(plain, int.MaxValue);
            int afterFirst = calls;
            int secondCount = memo.UsableTemplateCount(Tap(8), int.MaxValue);
            Check(firstCount == 1 && secondCount == 1 && calls == afterFirst, "전제(" + field + "): 같은 요청은 다시 검사 결과를 다시 씀 (부른 수 " + afterFirst + " → " + calls + ")");
            ReactionRequest other = Tap(8);
            if (field == "Variation")
            {
                other.Variation = 5;
            }
            else
            {
                other.RecentLines = new List<string> { "막는 값" };
            }
            Check(memo.UsableTemplateCount(other, int.MaxValue) == 0 && memo.TryTakeTemplate(other, null) == null,
                    field + " 만 다른 요청은 다시 검사해 걸러냄 (앞 결과를 쓰지 않음)");
        }

        // ④ 지금 규칙에 걸리는 예전 견본('정말 마음에 들어!' — 이름 없음)이 닮은 새 견본을 겹친다고 막지 않는다
        NpcContextInput screen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        screen.PreviousSpiritName = "구름결";
        ReactionRequest template = builder.PrefetchNamingTemplates(screen).First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest bori = builder.Build(Naming(5, "보리", "구름결")).Request;
        string sample = template.FindFact(NpcFactKeys.SpiritName);
        var naming = new NpcLineCache();
        Check(naming.AddTemplate(template, ReactionResult.Success("o", NpcActions.LikeName, NpcTargets.Player, "정말 마음에 들어!", ReactionSource.Slm, null))
                && naming.TemplateCount(bori) == 1, "전제: 예전 견본(이름 없음)이 보관함에 들어감");
        string called = (sample[sample.Length - 1] - 0xAC00) % 28 != 0 ? "이라는" : "라는";   // 견본 이름의 받침에 맞는 조사
        string similar = "정말 마음에 들어, " + sample + called + " 이름!";
        Check(PromptAssembler.SimilarLine(similar, "정말 마음에 들어!") != null, "전제: 새 견본은 예전 견본과 겹친다고 볼 만큼 닮음 (시작이 같음)");
        bool newAdded = naming.AddTemplate(template, ReactionResult.Success("n", NpcActions.LikeName, NpcTargets.Player, similar, ReactionSource.Slm, null));
        ReactionResult boriTaken = naming.TryTakeTemplate(bori, null);
        Check(newAdded && naming.TemplateCount(bori) == 0 && boriTaken != null && boriTaken.Line == "정말 마음에 들어, 보리라는 이름!",
                "예전 견본을 먼저 버려 닮은 새 견본이 들어가고 실제 이름으로 꺼냄 ← " + (boriTaken != null ? boriTaken.Line : "null"));

        // ⑤⑦⑧ 고마워뿐
        ReactionRequest restore = builder.Build(Naming(5, null, "보리", true)).Request;
        Check(NpcNaming.SpokenName(restore) == "구름결", "전제: 되돌리면 원래 이름 '구름결' ← " + NpcNaming.SpokenName(restore));
        Expect(validator, "{\"line\":\"구름결로 돌려 줘서 고마워!\"}", restore, OutputProblem.ThanksOnly, "되돌림: '구름결로 돌려 줘서'(로)도 고마워뿐");
        ReactionRequest dalbit = builder.Build(Naming(5, "달빛", "구름결")).Request;
        Expect(validator, "{\"line\":\"달빛으로 지어 줘서 고마워!\"}", dalbit, OutputProblem.ThanksOnly, "'달빛으로 지어 줘서'(으로)도 고마워뿐");
        ReactionRequest mongsil = builder.Build(Naming(5, "몽실이", "구름결")).Request;
        Expect(validator, "{\"line\":\"몽실이라는 이름, 감사해!\"}", mongsil, OutputProblem.ThanksOnly, "'감사해'도 고마워뿐");
        Expect(validator, "{\"line\":\"몽실이라는 이름 정말 감사합니다!\"}", mongsil, OutputProblem.ThanksOnly, "'감사합니다'도 고마워뿐");
        Expect(validator, "{\"line\":\"보리 이름 지어 줘서 고마워!\"}", bori, OutputProblem.ThanksOnly, "이름 뒤 띄어 쓴 '이름'의 '이'를 조사로 먹지 않고 고마워뿐을 가림");
        Check(NpcNaming.ThanksOnlyIn(NpcNaming.Placeholder + " 이름 지어 줘서 고마워!", true) != null && NpcNaming.ThanksOnlyIn(NpcNaming.Placeholder + "로 돌려 줘서 고마워!", true) != null
                && NpcNaming.ThanksOnlyIn(NpcNaming.Placeholder + "라는 이름, 감사해!", true) != null, "고마워뿐 판정 자체 (가린 글)");
        foreach (KeyValuePair<string, ReactionRequest> fine in new Dictionary<string, ReactionRequest>
        {
            { "보리라니, 지어 줘서 고마워!", bori }, { "몽실이라니, 신나!", mongsil }, { "몽실이라는 이름, 감사해서 춤추고 싶어!", mongsil },
            { "구름결로 돌아오니 마음이 편해!", restore }, { "보리 이름 덕분에 힘이 나!", bori }
        })
        {
            OutputCheck check = validator.Check("{\"line\":\"" + fine.Key + "\"}", fine.Value);
            Check(check.IsValid, "이름에 대한 마음이 있으면 통과: " + fine.Key + " ← " + check.Problem + " " + check.Detail);
        }

        // ⑥ 남긴 문장이 둘째 문장이면 이름 검사도 둘째 문장을 본다 — 첫 문장 '네 이름이…'로 보면 이름을 다른 이의 것처럼 말한다(WrongSubject)고 걸렀다
        OutputCheck second = validator.Check("{\"line\":\"네 이름이 정말 예뻐! 보리, 소리가 참 좋아!\"}", bori);
        Check(second.IsValid && second.Line == "보리, 소리가 참 좋아!", "둘째 문장을 남기면 그 문장으로 이름 검사 ← " + second.Problem + " " + second.Detail + " " + second.Line);

        // ⑨ 아침 탭·저녁 탭: 같은 상황(칸 있는 대사 열쇠), 서버 값이 다른 변형
        NpcContextInput morningInput = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        morningInput.Now = Today.AddHours(9);
        NpcContextInput eveningInput = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        eveningInput.Now = Today.AddHours(19);
        ReactionRequest morning = builder.Build(morningInput).Request;
        ReactionRequest evening = builder.Build(eveningInput).Request;
        Check(NpcLineCache.TemplateKeyOf(morning) == NpcLineCache.TemplateKeyOf(evening) && NpcLineCache.KeyOf(morning) != NpcLineCache.KeyOf(evening),
                "전제: 아침 탭·저녁 탭은 같은 상황, 다른 서버 값");
        var progressGen = new PacedGenerator();
        var progressing = new NpcRequestManager(progressGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        progressing.Cache.Add(morning, ReactionResult.Success("am", NpcActions.Greet, NpcTargets.Player, "좋은 아침이야!", ReactionSource.Slm, null));
        int amFirst = progressing.PrefetchProgressOf(new[] { morning, evening }).Ready;
        int pmFirst = progressing.PrefetchProgressOf(new[] { evening, morning }).Ready;
        Check(amFirst == 0 && pmFirst == 0, "아침 것만 찼으면 넘긴 차례와 상관없이 그 상황은 아직 빔 ← " + amFirst + "/" + pmFirst);
        progressing.Cache.Add(evening, ReactionResult.Success("pm", NpcActions.Greet, NpcTargets.Player, "오늘 하루도 수고했어!", ReactionSource.Slm, null));
        NpcPrefetchProgress both = progressing.PrefetchProgressOf(new[] { morning, evening });
        Check(both.Total == 1 && both.Ready == 1, "변형이 모두 차면 찬 상황 하나 ← " + both.Ready + "/" + both.Total);

        // ⑩ 부탁 없는 흐려진 안부('몸이 많이 흐려졌어.')는 꺼내지 않으니 진행률·세기에서도 빼고 버린다
        ReactionRequest faded = builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", 9)).Request;
        Check(NpcActions.AsksCare(faded, NpcActions.AnswerStatus), "전제: 흐려진 안부는 정화 부탁으로 나감");
        foreach (bool asks in new[] { false, true })
        {
            var fadedManager = new NpcRequestManager(new PacedGenerator(), rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
            string line = asks ? "몸이 많이 흐려졌어. 닦아 줄래?" : "몸이 많이 흐려졌어.";
            fadedManager.Cache.Add(faded, ReactionResult.Success("f", NpcActions.AnswerStatus, NpcTargets.Player, line, ReactionSource.Slm, null));
            Check(fadedManager.Cache.BucketCount == 1, "전제: 보관함에 들어감: " + line);
            int ready = fadedManager.PrefetchProgressOf(new[] { faded }).Ready;
            int count = fadedManager.Cache.Count(faded);
            Check(asks ? ready == 1 && count == 1 : ready == 0 && count == 0, (asks ? "부탁이 있으면 셈: " : "부탁이 없으면 세지 않음: ") + line + " ← 찬 상황 " + ready + ", 셈 " + count);
        }

        // ⑪ 그 자리 생성이 도는 동안(플레이어를 위해 비켜 둠) 일꾼은 25ms 마다 깨어나도 보관 대사를 세지 않는다
        var busyGate = new TaskCompletionSource<bool>();
        var busyGen = new PacedGenerator { Gate = busyGate };
        var busy = new NpcRequestManager(busyGen, rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero };
        Task<NpcResponse> pending = busy.RequestAsync(Tap(8));
        Check(SpinWait.SpinUntil(() => busyGen.Running >= 1, 3000), "전제: 그 자리 생성이 모델을 기다림");
        busy.PrefetchTemplate(PacingAsk(8), 3);
        Thread.Sleep(100);
        int countedBefore = Volatile.Read(ref busy.StockCountForTest);
        Thread.Sleep(500);
        int countedAfter = Volatile.Read(ref busy.StockCountForTest);
        Check(countedAfter == countedBefore, "플레이어를 기다리는 동안 보관 대사를 세지 않음 ← 0.5초에 " + (countedAfter - countedBefore) + "번");
        busyGate.SetResult(true);
        Check(pending.Wait(5000) && SpinWait.SpinUntil(() => Volatile.Read(ref busy.StockCountForTest) > countedAfter, 5000), "비켜 둘 일이 끝나면 세어 고름");
        busy.CancelPrefetch();

        // ⑫ '이름은 … 묘작이야' 사이에 '역시' 따위가 끼어도 이름을 말하는 것이지 부르는 말이 아니다
        ReactionRequest myojak = builder.Build(Naming(9, null, "몽몽이", true)).Request;
        Check(NpcNaming.SpokenName(myojak) == "묘작이", "전제: 되돌리면 원래 이름 '묘작이' ← " + NpcNaming.SpokenName(myojak));
        foreach (string fine in new[] { "내 이름은 역시 묘작이야.", "내 이름은 역시 묘작이가 좋아!", "난 역시 묘작이야!" })
        {
            OutputCheck check = validator.Check("{\"line\":\"" + fine + "\"}", myojak);
            Check(check.IsValid, "이름을 말하는 말은 통과: " + fine + " ← " + check.Problem + " " + check.Detail);
        }
    }

    // ValueOf 시험: 값을 하나 다르게
    private static object Changed(Type type, object value)
    {
        if (type == typeof(string))
        {
            return (value as string ?? "") + "가";
        }
        if (type == typeof(int))
        {
            return (int)value + 1;
        }
        if (type == typeof(bool))
        {
            return !(bool)value;
        }
        if (type.IsEnum)
        {
            foreach (object other in Enum.GetValues(type))
            {
                if (!other.Equals(value))
                {
                    return other;
                }
            }
        }
        if (type == typeof(List<string>))
        {
            var list = value != null ? new List<string>((List<string>)value) : new List<string>();
            list.Add("가");
            return list;
        }
        throw new InvalidOperationException("시험이 바꿀 줄 모르는 값: " + type.Name);
    }

    // ---------- 2026-12-09 Copilot 리뷰 (fix/name, PR #59) — 지적마다 근본 원인을 고친다 ----------
    // ① 고마워뿐의 낱말 목록에 '와아'와 '와'+'아'가 함께 있어 '와아'가 거듭되면 정규식이 갈래를 거듭 되짚었다(보관함 잠금 안에서도 돈다) → 조각마다 한 번만 보는 자리 셈(OnlyThanks)
    // ② 다시 검사에 걸린 견본을 이름 칸만 비워 다시 보아, 이름 칸이 없거나 호칭 칸 탓으로 걸린 견본까지 버렸다 → 버림은 요청과 상관없는 것(견본 글·열쇠)으로만 정한다
    // ③ 고마워 뒤의 꾸밈말('고마워, 정말!')을 받지 않아 고마워뿐을 놓쳤다 → 낱말의 차례를 묻지 않고, 고마움 낱말이 하나라도 있으면 고마워뿐
    // ④ 부르는 호칭('발굴자'·닉네임)을 내용으로 읽어 '이름 고마워 발굴자'가 고마워뿐을 빠져나갔다 → 호칭은 빼고 본다 (그 자리 검사·보관 견본 모두)
    // ⑤ 고치기 전후 문장을 문장끼리 짝지어 두 고친 문장이 같은 고치기 전 문장을 가졌다 → 글자로 짝지어 한 글자는 한 고친 문장에만 (SourcePieces)
    // ⑥ 느린 기기가 다시 채우지 않을 요청(기억이 든 요청·채울 수 0)까지 그 자리 생성을 건너뛰었다 → 건너뛰기와 채우기가 한 판정(RefillCountFor)
    // ⑦ 같은 열쇠의 미리 만들기 작업이 첫 요청(견본)만 남겨 다른 변형은 채우지 않았다 → 작업이 변형을 모두 갖고 가장 모자란 변형부터 만든다
    // ⑧ 세기가 최근 대사와 겹친 대사를 지워, 변형을 차례로 세면 뒤 변형이 앞 변형의 대사를 지웠다 → 세기는 어느 요청에도 못 쓰는 대사만 지운다
    // ⑨ '내 이름은 역시 묘작이야'(되돌림)는 부르는 말이 아니다 — 꾸밈말을 낀 알리는 말 (12-09 둘째에서 고친 것을 되돌림 이름으로 끝까지 확인)
    // 고침을 하나씩 끄면 아래 해당 검사가 실패한다
    private static void CheckReview1209d(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-09 Copilot 리뷰 (PR #59): 되짚기·요청과 상관없는 버림·꾸밈말 차례·호칭·글자 짝·느린 기기·변형 채우기·지우지 않는 세기·되돌림 ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        var validator = new NpcOutputValidator(filter, personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        Func<string, string> json = line => "{\"line\":\"" + line + "\"}";
        Func<string, string> calledAfter = name => (name[name.Length - 1] - 0xAC00) % 28 != 0 ? "이라는" : "라는";
        Func<string, ReactionRequest> tapAt = tag =>
        {
            ReactionRequest request = Tap(8);
            request.Situation = "주인이 탭했다 " + tag;   // 상황마다 보관함이 따로
            return request;
        };
        Func<ReactionRequest, string, ReactionRequest> familiar = (request, nickname) =>
        {
            request.Nickname = nickname;
            request.Intimacy = NpcAddress.NicknameLevel;
            return request;
        };
        ReactionRequest bori = builder.Build(Naming(5, "보리", "구름결")).Request;

        // ① '와아'를 거듭 써도 고마워뿐 판정이 곧 끝난다 (예전에는 갈래가 2^n 으로 늘었다)
        foreach (string tail in new[] { "!", " 정말!", " 고마워!" })
        {
            string waa = NpcNaming.Placeholder + ", " + string.Concat(Enumerable.Repeat("와아", 40).ToArray()) + tail;
            string verdict = null;
            Task judging = Task.Run(() => verdict = NpcNaming.ThanksOnlyIn(waa, true));
            bool quick = judging.Wait(3000);
            Check(quick && (tail == " 고마워!" ? verdict != null : verdict == null),
                    "'와아' 40번 뒤 '" + tail.Trim() + "': 3초 안에 판정 (고마움 낱말이 있어야 고마워뿐) ← " + (quick ? verdict ?? "null" : "시간 초과"));
        }

        // ③ 고마워 뒤의 꾸밈말: 그 자리 검사와 보관 견본 모두 고마워뿐
        NpcContextInput namingScreen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        namingScreen.PreviousSpiritName = "구름결";
        ReactionRequest plainTemplate = builder.PrefetchNamingTemplates(namingScreen).First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        string sample = plainTemplate.FindFact(NpcFactKeys.SpiritName);
        Check(NpcLineCache.TemplateKeyOf(plainTemplate) == NpcLineCache.TemplateKeyOf(bori), "전제: 보통 견본과 '보리'는 같은 열쇠");
        foreach (string thanks in new[] { "보리, 고마워, 정말!", "보리, 고마워 정말 진짜!", "보리, 고마워, 와아!" })
        {
            Expect(validator, json(thanks), bori, OutputProblem.ThanksOnly, "고마워 뒤에 꾸밈말이 와도 고마워뿐: " + thanks);
        }
        // ④ 부르는 호칭은 빼고 본다: '이름, 고마워, 발굴자!'는 고마워뿐 — 닉네임으로 부르는 요청도 같다
        Expect(validator, json("보리라는 이름, 고마워, 발굴자!"), bori, OutputProblem.ThanksOnly, "호칭('발굴자')은 내용이 아님: 보리라는 이름, 고마워, 발굴자!");
        ReactionRequest boriNick = familiar(builder.Build(Naming(5, "보리", "구름결")).Request, "하늘");
        Expect(validator, json("보리라는 이름, 고마워, 하늘!"), boriNick, OutputProblem.ThanksOnly, "닉네임 호칭('하늘')도 내용이 아님: 보리라는 이름, 고마워, 하늘!");
        OutputCheck spoken = validator.Check(json("보리라는 이름, 하늘처럼 맑아서 고마워!"), boriNick);
        Check(spoken.Problem != OutputProblem.ThanksOnly, "호칭과 같은 말이라도 이름에 대한 말('하늘처럼 맑아서')이면 고마워뿐이 아님 ← " + spoken.Problem + " " + spoken.Detail);
        foreach (string stored in new[] { sample + ", 고마워, 정말!", sample + calledAfter(sample) + " 이름, 고마워, 발굴자!" })
        {
            var thanksCache = new NpcLineCache();
            thanksCache.AddTemplate(plainTemplate, ReactionResult.Success("t", NpcActions.LikeName, NpcTargets.Player, stored, ReactionSource.Slm, null));
            Check(thanksCache.TemplateCount(bori) == 1 && thanksCache.UsableTemplateCount(bori, int.MaxValue) == 0 && thanksCache.TemplateCount(bori) == 0,
                    "보관 견본도 고마워뿐이면 어느 이름에도 못 써 버림: " + stored);
        }

        // ② 다시 검사가 호칭 칸('하늘') 탓으로 걸린 견본(이름 칸 없음)은 버리지 않는다 — 다른 호칭의 요청이 쓴다. 세는 차례와 상관없다
        ReactionRequest stranger = tapAt("호칭");
        ReactionRequest haneul = familiar(tapAt("호칭"), "하늘");
        ReactionRequest bada = familiar(tapAt("호칭"), "바다");
        Check(NpcLineCache.TemplateKeyOf(stranger) == NpcLineCache.TemplateKeyOf(haneul) && NpcLineCache.TemplateKeyOf(stranger) == NpcLineCache.TemplateKeyOf(bada),
                "전제: 호칭만 다른 요청은 같은 열쇠");
        var addressCache = new NpcLineCache();
        Check(addressCache.AddTemplate(stranger, ReactionResult.Success("a", NpcActions.Greet, NpcTargets.Player, "발굴자, 어서 와!", ReactionSource.Slm, null))
                && addressCache.TemplateCount(stranger) == 1, "전제: '{호칭}, 어서 와!' 견본이 들어감");
        addressCache.Recheck = (request, result) => result.Line.Contains("하늘") ? null : result;
        int haneulCount = addressCache.UsableTemplateCount(haneul, int.MaxValue);
        ReactionResult forHaneul = addressCache.TryTakeTemplate(haneul, null);
        ReactionResult forBada = addressCache.TryTakeTemplate(bada, null);
        Check(haneulCount == 0 && forHaneul == null && forBada != null && forBada.Line == "바다, 어서 와!",
                "호칭 탓으로 걸린 견본은 '하늘'에는 안 쓰고 버리지도 않아 '바다'에게 씀 ← " + (forBada != null ? forBada.Line : "null"));
        //    다시 검사에 걸려 어느 변형도 못 쓰는 견본은 칸이 차면 먼저 비운다 — 지우지 않아도 칸을 막지 않는다
        var fullCache = new NpcLineCache { MaxPerKey = 1 };
        fullCache.AddTemplate(stranger, ReactionResult.Success("f1", NpcActions.Greet, NpcTargets.Player, "발굴자, 어서 와!", ReactionSource.Slm, null));
        fullCache.Recheck = (request, result) => result.Line.Contains("어서 와") ? null : result;
        Check(fullCache.AddTemplate(haneul, ReactionResult.Success("f2", NpcActions.Greet, NpcTargets.Player, "오늘도 반가워!", ReactionSource.Slm, null))
                && fullCache.TemplateCount(haneul) == 1 && fullCache.UsableTemplateCount(haneul, int.MaxValue) == 1, "칸이 차면 아무도 못 쓰는 견본부터 비우고 넣음");

        // ⑤ 글자로 짝짓기: 남긴 뒤 문장의 고치기 전 글은 그 문장에서 온 글자만 — 버린 앞 문장('네 이름')이 들어오지 않는다
        string p = NpcNaming.Placeholder;
        List<string> kept = NpcOutputValidator.SourcesOfKept(p + ", 네 이름 소리가 정말 예뻐! " + p + ", 소리가 예쁩니다, 감사합니다!",
                p + ", 네 이름 소리가 정말 예뻐! " + p + ", 소리가 예뻐! 고마워!", p + ", 소리가 예뻐!");
        Check(kept.Count == 1 && kept[0] == p + ", 소리가 예쁩니다, 감사합니다!", "남긴 문장은 버린 문장의 글을 받지 않음 ← " + string.Join(" / ", kept.ToArray()));
        List<string> split = NpcOutputValidator.SourcesOfKept("네 이름 참 좋아, 히힛 고마워 " + p + "!", "네 이름 참 좋아! 고마워 " + p + "!", "고마워 " + p + "!");
        Check(split.Count == 1 && split[0] == "히힛 고마워 " + p + "!", "다듬기가 한 문장을 둘로 나누면 글자가 간 자리에서 나눠 줌 ← " + string.Join(" / ", split.ToArray()));
        List<string> rewritten = NpcOutputValidator.SourcesOfKept(p + ", 반갑습니다. 네 이름 정말 예뻐!", p + ", 반가워. 이름 정말 예뻐!", "이름 정말 예뻐!");
        Check(rewritten.Count == 1 && rewritten[0] == "네 이름 정말 예뻐!", "남긴 문장 안에서 다듬기가 지운 말('네')은 그 문장의 고치기 전 글에 남음 ← " + string.Join(" / ", rewritten.ToArray()));
        OutputCheck reviewLine = validator.Check(json("보리, 네 이름 소리가 정말 예뻐! 보리, 소리가 예쁩니다, 감사합니다!"), bori);
        Check(reviewLine.Problem != OutputProblem.WrongSubject,
                "리뷰의 대사: 남긴 문장이 버린 문장의 '네 이름'에 걸리지 않음 ← " + reviewLine.Problem + " " + reviewLine.Detail + " / " + reviewLine.Line);

        // ⑥ 느린 기기: 다시 채울 요청만 그 자리 생성을 건너뛴다 — 기억이 든 요청·채울 수가 0 인 요청은 그 자리에서 만들어 본다
        var slowGen = new PacedGenerator { DelayMs = 400 };
        var slow = new NpcRequestManager(slowGen, rule)
        {
            SlmTimeout = TimeSpan.FromMilliseconds(200), PrefetchIdleDelay = TimeSpan.FromHours(1), RefillAfterUse = true, SlowProbeInterval = TimeSpan.FromHours(1),
            RefillTarget = r => r.Situation != null && r.Situation.EndsWith("채우지 않음", StringComparison.Ordinal) ? 0 : 1
        };
        Check(Ask(slow, tapAt("느림 1")).UsedFallback && slow.LiveTooSlow && slowGen.LiveStarted == 1, "전제: 시간 초과 한 번이면 느린 기기");
        NpcResponse skipped = Ask(slow, tapAt("느림 2"));
        Check(skipped.Note != null && skipped.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal) && slowGen.LiveStarted == 1,
                "전제: 다시 채울 요청은 그 자리 생성을 건너뜀 ← " + skipped.Note);
        NpcResponse zeroTarget = Ask(slow, tapAt("느림 채우지 않음"));
        Check(slowGen.LiveStarted == 2 && (zeroTarget.Note == null || !zeroTarget.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal)),
                "채울 수가 0 인 요청은 느린 기기에서도 그 자리에서 만들어 봄 ← " + zeroTarget.Note);
        ReactionRequest remembered = tapAt("느림 기억");
        remembered.Memory.Add(new MemoryEntry(1, NpcActions.Greet, "함께 순찰을 돌았다"));
        NpcResponse recalled = Ask(slow, remembered);
        Check(slowGen.LiveStarted == 3 && (recalled.Note == null || !recalled.Note.StartsWith(NpcRequestManager.SlowDeviceNote, StringComparison.Ordinal)),
                "기억이 든 요청(다시 채우지 않음)은 느린 기기에서도 그 자리에서 만들어 봄 ← " + recalled.Note);

        // ⑦ 같은 열쇠의 두 변형(발굴자·'하늘')을 함께 넣으면 작업은 둘 다 쓸 대사가 찰 때까지 만든다
        var gate = new TaskCompletionSource<bool>();
        var variantGen = new PacedGenerator { Gate = gate, LineFor = n => n == 1 ? "발굴자, 반가워!" : "오늘도 반가워, 잘 지냈지?" };
        var variantManager = new NpcRequestManager(variantGen, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(5), PrefetchTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.Zero, PrefetchSwitchIdleDelay = TimeSpan.Zero
        };
        variantManager.Cache.Recheck = (request, result) => result.Line.Contains("하늘") ? null : result;   // '하늘'을 넣은 대사만 거르는 규칙
        ReactionRequest strangerVariant = tapAt("변형");
        ReactionRequest haneulVariant = familiar(tapAt("변형"), "하늘");
        variantManager.PrefetchTemplate(strangerVariant, 1);
        variantManager.PrefetchTemplate(haneulVariant, 1);
        gate.TrySetResult(true);
        bool finished = variantManager.PrefetchCompletion.Wait(5000);
        NpcPrefetchProgress both = variantManager.PrefetchProgressOf(new[] { strangerVariant, haneulVariant });
        Check(finished && both.AllReady && variantGen.Started == 2,
                "둘째 변형('하늘' — 첫 대사 '{호칭}, 반가워!'를 못 씀)도 채운 뒤 끝냄 ← " + both + ", 만든 수 " + variantGen.Started);

        // ⑧ 최근 대사가 [B]·[A]인 두 요청: 차례로 세어도 서로의 대사를 지우지 않아 둘 다 꺼낼 수 있다
        var probing = new NpcRequestManager(new PacedGenerator(), rule) { SlmTimeout = TimeSpan.FromSeconds(5), PrefetchIdleDelay = TimeSpan.FromHours(1) };
        ReactionRequest lineMaker = tapAt("세기");
        const string lineA = "오늘도 반가워, 잘 지냈지?";
        const string lineB = "어서 와, 기다리고 있었어!";
        Check(probing.Cache.AddTemplate(lineMaker, ReactionResult.Success("A", NpcActions.Greet, NpcTargets.Player, lineA, ReactionSource.Slm, null))
                && probing.Cache.AddTemplate(lineMaker, ReactionResult.Success("B", NpcActions.Greet, NpcTargets.Player, lineB, ReactionSource.Slm, null)), "전제: 대사 A·B");
        ReactionRequest sawB = tapAt("세기");
        sawB.RecentLines = new List<string> { lineB };
        ReactionRequest sawA = tapAt("세기");
        sawA.RecentLines = new List<string> { lineA };
        NpcPrefetchProgress probed = probing.PrefetchProgressOf(new[] { sawB, sawA });
        Check(probed.AllReady && probing.Cache.TemplateCount(lineMaker) == 2, "세기는 대사를 지우지 않음: 둘 다 꺼낼 수 있음 ← " + probed + ", 남은 대사 " + probing.Cache.TemplateCount(lineMaker));
        ReactionResult takenB = probing.Cache.TryTakeTemplate(sawB, sawB.RecentLines);
        ReactionResult takenA = probing.Cache.TryTakeTemplate(sawA, sawA.RecentLines);
        Check(takenB != null && takenB.Line == lineA && takenA != null && takenA.Line == lineB, "세어 본 뒤 두 요청이 각자 겹치지 않는 대사를 꺼냄");

        // ⑨ 되돌림: '내 이름은 역시 묘작이야!'는 이름을 알리는 말 — 부르는 말로 거르지 않는다 (모델 출력 그대로 전체 검사)
        ReactionRequest restore = builder.Build(Naming(9, "묘작이", "보리", true)).Request;
        Check(NpcNaming.IsNaming(restore) && NpcNaming.SpokenName(restore) == "묘작이", "전제: 묘작이로 되돌림 ← " + NpcNaming.SpokenName(restore));
        OutputProblem misuse;
        Check(NpcNaming.NameMisuseIn("내 이름은 역시 묘작이야!", "묘작이", false, out misuse) == null, "'내 이름은 역시 묘작이야!'는 알리는 말 ← " + misuse);
        OutputCheck restored = validator.Check(json("내 이름은 역시 묘작이야!"), restore);
        Check(restored.IsValid && restored.Line == "내 이름은 역시 묘작이야!", "되돌림 대사가 검사를 지남 ← " + restored.Problem + " " + restored.Detail + " / " + restored.Line);
    }

    // ---------- 2026-12-09 CodeRabbit 리뷰 (fix/name, 셋째) — 지적마다 근본 원인을 고친다 ----------
    // ① 열쇠: 값을 구분 글자('|'·',')로 이어 값의 경계가 사라졌다 → 열쇠 셋(KeyOf·TemplateKeyOf·ValueOf)을 값마다 길이를 적는 한 방법(KeyWriter)으로만 짓는다
    // ② 진행률의 같은 변형 가리기: 판정이 읽는 값의 일부(KeyOf — 최근 대사 빠짐)로 가렸다 → 요청의 모든 값(ValueOf)으로
    // ③ 보관함의 '버림'(같은 열쇠의 모든 요청)을 한 요청의 채운 이름으로 정했다 → 견본(이름 칸에 자리 표시)으로 정한다. 다시 검사에 걸린 견본도 같은 원칙
    // ④ 자리 표시('도래솔')를 가린 이름이 없을 때도 이름으로 읽었다 → 가린 이름이 있을 때만 이름 (NpcNaming.SaysName 한 곳)
    // ⑤ 고마워뿐이 모델의 띄어쓰기에 기댔다 → 이름 아닌 말은 띄어쓰기와 상관없이 본다 (이름의 경계는 낱말 단위 그대로)
    // ⑥ 알리는 말('난 …')과 이름 사이를 아무 글이나 받았다 → 꾸밈말만 (고마워뿐과 같은 목록 Modifiers)
    // ⑦ 고치기 전후 문장을 자리로 짝지어 다듬기가 문장을 지우면 짝이 어긋났다 → 내용으로 짝짓는다 (SourcesOfKept)
    // ⑧ Verify: 앞 검사가 실패해도 다음 줄이 그 전제를 믿고 읽어 예외로 Verify 전체가 멈췄다 → 전제가 서야 읽고, 묶음마다 예외를 실패로 세고 이어 간다 (Section)
    // 고침을 하나씩 끄면 아래 해당 검사가 실패한다
    private static void CheckReview1209c(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 2026-12-09 CodeRabbit 리뷰 셋째: 열쇠 경계·변형 가리기·견본으로 버림·가린 이름·띄어쓰기·알리는 말·문장 짝·묶음 격리 ===");
        var filter = new NpcLineFilter(forbidden);
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        var validator = new NpcOutputValidator(filter, personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        Func<string, string> json = line => "{\"line\":\"" + line + "\"}";
        Func<string, string> subjectAfter = name => (name[name.Length - 1] - 0xAC00) % 28 != 0 ? "이" : "가";
        Func<string, string> calledAfter = name => (name[name.Length - 1] - 0xAC00) % 28 != 0 ? "이라는" : "라는";

        // ① 값의 경계를 옮긴 두 요청은 열쇠 셋 모두에서 다르다
        Func<Action<ReactionRequest>, ReactionRequest> tapWith = change =>
        {
            ReactionRequest request = Tap(8);
            change(request);
            return request;
        };
        var moved = new List<Tuple<string, ReactionRequest, ReactionRequest>>
        {
            Tuple.Create("대상 [player, other] / [player,other]",
                    tapWith(r => r.Candidates = new List<ActionCandidate> { new ActionCandidate(NpcActions.Greet, NpcTargets.Player, "other") }),
                    tapWith(r => r.Candidates = new List<ActionCandidate> { new ActionCandidate(NpcActions.Greet, NpcTargets.Player + ",other") })),
            Tuple.Create("사실 값에 든 '|f:'",
                    tapWith(r => r.Facts.Add(new Fact("x", "1|f:y=2"))),
                    tapWith(r =>
                    {
                        r.Facts.Add(new Fact("x", "1"));
                        r.Facts.Add(new Fact("y", "2"));
                    })),
            Tuple.Create("상황 문장에 든 '|c:'",
                    tapWith(r =>
                    {
                        r.Situation = r.Situation + "|c:" + NpcActions.Greet + "=" + NpcTargets.Player;
                        r.Candidates = new List<ActionCandidate>();
                    }),
                    tapWith(r => r.Candidates = new List<ActionCandidate> { new ActionCandidate(NpcActions.Greet, NpcTargets.Player) })),
            Tuple.Create("기억 요약에 든 '|m:'",
                    tapWith(r => r.Memory.Add(new MemoryEntry(1, "a", "b|m:2:c:d"))),
                    tapWith(r =>
                    {
                        r.Memory.Add(new MemoryEntry(1, "a", "b"));
                        r.Memory.Add(new MemoryEntry(2, "c", "d"));
                    }))
        };
        //    잇는 법 자체: 이웃한 두 값(입력·상황) 사이의 구분 글자를 앞 값의 끝에서 뒤 값의 앞으로 옮겨도 다르다 — 어느 구분 글자로 잇든 그 글자가 값에 들면 경계가 옮겨진다
        foreach (string mark in new[] { ",", ";", ":", "|", "=", "-;" })
        {
            string at = mark;
            moved.Add(Tuple.Create("입력 끝 / 상황 앞의 '" + at + "'",
                    tapWith(r => { r.Input = r.Input + at; }),
                    tapWith(r => { r.Situation = at + r.Situation; })));
        }
        foreach (Tuple<string, ReactionRequest, ReactionRequest> pair in moved)
        {
            Check(NpcLineCache.KeyOf(pair.Item2) != NpcLineCache.KeyOf(pair.Item3) && NpcLineCache.TemplateKeyOf(pair.Item2) != NpcLineCache.TemplateKeyOf(pair.Item3)
                    && NpcLineCache.ValueOf(pair.Item2) != NpcLineCache.ValueOf(pair.Item3), "열쇠 셋 모두 값의 경계를 지킴: " + pair.Item1);
        }
        //    리뷰의 꼴: 대상 [player, other] 요청의 다시 검사 통과를 대상 [player,other] 요청의 세기에 쓰지 않는다 — 셈과 꺼내기가 같다
        ReactionRequest split = moved[0].Item2;
        ReactionRequest joined = moved[0].Item3;
        var targeted = new NpcLineCache();
        targeted.Recheck = (request, result) => request.Candidates.Any(c => c.TargetIds.Contains(result.TargetId)) ? result : null;
        Check(targeted.AddTemplate(split, ReactionResult.Success("p", NpcActions.Greet, NpcTargets.Player, "오늘도 반가워!", ReactionSource.Slm, null))
                && targeted.UsableTemplateCount(split, int.MaxValue) == 1, "전제: 'player' 대사가 대상 [player, other] 요청에 쓰임");
        int joinedCount = targeted.UsableTemplateCount(joined, int.MaxValue);
        Check(joinedCount == 0 && targeted.TryTakeTemplate(joined, null) == null, "대상 [player,other] 요청은 그 대사를 세지도 꺼내지도 않음 ← 셈 " + joinedCount);

        // ② 최근 대사만 다른 두 변형: 둘째가 꺼낼 대사가 그 최근 대사라 빗나가면 상황은 아직 빔 (넘긴 차례가 앞이어도)
        var progressing = new NpcRequestManager(new PacedGenerator(), rule) { SlmTimeout = TimeSpan.FromSeconds(5) };
        ReactionRequest fresh = Tap(8);
        ReactionRequest seen = Tap(8);
        seen.RecentLines = new List<string> { "오늘도 반가워!" };
        Check(NpcLineCache.KeyOf(fresh) == NpcLineCache.KeyOf(seen) && NpcLineCache.ValueOf(fresh) != NpcLineCache.ValueOf(seen), "전제: 최근 대사만 다른 두 요청");
        progressing.Cache.Add(fresh, ReactionResult.Success("g", NpcActions.Greet, NpcTargets.Player, "오늘도 반가워!", ReactionSource.Slm, null));
        NpcPrefetchProgress withSeen = progressing.PrefetchProgressOf(new[] { fresh, seen });
        Check(withSeen.Total == 1 && withSeen.Ready == 0, "최근 대사만 다른 변형도 따로 보아 그 변형이 빗나가면 아직 빔 ← " + withSeen.Ready + "/" + withSeen.Total);

        // ③ 버림은 견본으로 가른다: '날개'를 채우면 닮은 것('내 날개')으로 읽혀 쓰지 못하는 견본도 '날개별'에게는 쓴다
        NpcContextInput screen = Owner(5, NpcInputs.Tap, "CLEAR", 2);
        screen.PreviousSpiritName = "구름결";
        List<ReactionRequest> namingTemplates = builder.PrefetchNamingTemplates(screen);
        ReactionRequest echoTemplate = namingTemplates.First(t => t.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho);
        ReactionRequest wing = builder.Build(Naming(5, "날개", "구름결")).Request;
        ReactionRequest wingStar = builder.Build(Naming(5, "날개별", "구름결")).Request;
        string echoKey = NpcLineCache.TemplateKeyOf(echoTemplate);
        Check(NpcLineCache.TemplateKeyOf(wing) == echoKey && NpcLineCache.TemplateKeyOf(wingStar) == echoKey, "전제: '날개'·'날개별'은 닮음 견본과 같은 열쇠");
        string echoSample = echoTemplate.FindFact(NpcFactKeys.SpiritName);
        string echoSampleThing = echoTemplate.FindFact(NpcFactKeys.NameEcho);
        var echoCache = new NpcLineCache();
        // 닮음 견본은 닮은 것 칸이 있어야 들어간다 (2026-12-09) — 뒤에 "내 {닮은것}랑 닮았어"를 붙인다
        Check(echoSampleThing == "날개" && echoCache.AddTemplate(echoTemplate, ReactionResult.Success("e", NpcActions.LikeName, NpcTargets.Player, "내 " + echoSample + subjectAfter(echoSample)
                + " 마음에 들어, 내 날개랑 닮았어!", ReactionSource.Slm, null)) && echoCache.TemplateCount(wing) == 1, "전제: '내 {이름}{조사} 마음에 들어, 내 {닮은것}랑 닮았어!' 견본이 들어감");
        int wingCount = echoCache.UsableTemplateCount(wing, int.MaxValue);
        Check(wingCount == 0 && echoCache.TryTakeTemplate(wing, null) == null, "'날개'에는 '내 날개가 …'(닮은 것)를 쓰지 않음 ← 셈 " + wingCount);
        ReactionResult starTaken = echoCache.TryTakeTemplate(wingStar, null);
        Check(starTaken != null && starTaken.Line == "내 날개별이 마음에 들어, 내 날개랑 닮았어!", "그 견본을 버리지 않아 '날개별'에게는 씀 ← " + (starTaken != null ? starTaken.Line : "null"));
        //    어느 이름에도 반응하지 않는 견본(이름 칸이 있어도 고마워뿐)은 그대로 버린다. 닮음 견본은 고마워뿐이면 닮은 것 칸이 없어 들지 않으므로 보통 견본으로 본다
        ReactionRequest plainTemplate = namingTemplates.First(t => t.FindFact(NpcFactKeys.NameHook) == null);
        ReactionRequest bori = builder.Build(Naming(5, "보리", "구름결")).Request;
        var thanksCache = new NpcLineCache();
        thanksCache.AddTemplate(plainTemplate, ReactionResult.Success("t", NpcActions.LikeName, NpcTargets.Player, plainTemplate.FindFact(NpcFactKeys.SpiritName) + ", 고마워!", ReactionSource.Slm, null));
        Check(thanksCache.TemplateCount(bori) == 1 && thanksCache.UsableTemplateCount(bori, int.MaxValue) == 0 && thanksCache.TemplateCount(bori) == 0,
                "이름 칸이 있어도 고마워뿐인 견본은 버림");
        //    다시 검사에 걸린 견본도 같다: 이 이름에서만 걸리면 다른 이름을 위해 두고, 이름과 상관없이 걸리면 버린다
        ReactionRequest haneul = builder.Build(Naming(5, "도담이", "구름결")).Request;
        Check(NpcLineCache.TemplateKeyOf(bori) == NpcLineCache.TemplateKeyOf(plainTemplate) && NpcLineCache.TemplateKeyOf(haneul) == NpcLineCache.TemplateKeyOf(plainTemplate),
                "전제: '보리'·'도담이'는 보통 견본과 같은 열쇠");
        string plainSample = plainTemplate.FindFact(NpcFactKeys.SpiritName);
        foreach (bool nameOnly in new[] { true, false })
        {
            var rechecking = new NpcLineCache();
            Check(rechecking.AddTemplate(plainTemplate, ReactionResult.Success("r", NpcActions.LikeName, NpcTargets.Player, plainSample + calledAfter(plainSample) + " 이름, 소리가 참 좋아!",
                    ReactionSource.Slm, null)), "전제: '{이름}{조사} 이름, 소리가 참 좋아!' 견본이 들어감");
            // 규칙은 넣은 뒤에 바꾼다 (파일에서 읽은 지난 견본처럼). nameOnly: '보리'가 든 대사만 거르는 규칙 (이름과 이어져 생기는 금칙어 따위)
            rechecking.Recheck = (request, result) => (nameOnly ? result.Line.Contains("보리") : result.Line.Contains("소리가")) ? null : result;
            int boriCount = rechecking.UsableTemplateCount(bori, int.MaxValue);
            ReactionResult forHaneul = rechecking.TryTakeTemplate(haneul, null);
            if (nameOnly)
            {
                Check(boriCount == 0 && rechecking.TryTakeTemplate(bori, null) == null && forHaneul != null && forHaneul.Line == "도담이라는 이름, 소리가 참 좋아!",
                        "이 이름에서만 다시 검사에 걸린 견본은 버리지 않고 다른 이름에 씀 ← " + (forHaneul != null ? forHaneul.Line : "null"));
            }
            else
            {
                // 걸린 까닭이 견본인지 요청의 값인지 검사기 밖에서는 가를 수 없어 지우지는 않는다 — 세지도 꺼내지도 않고, 칸이 차면 먼저 비운다 (CheckReview1209d)
                Check(boriCount == 0 && forHaneul == null && rechecking.TemplateCount(haneul) == 1 && rechecking.UsableTemplateCount(haneul, int.MaxValue) == 0,
                        "이름과 상관없이 다시 검사에 걸리는 견본은 어느 이름에도 세지도 꺼내지도 않음");
            }
        }

        // ④ 부를 수 없는 이름은 가리지 않는다 — 모델이 쓴 '도래솔'은 받은 이름이 아니다. 이름도 '이름'이라는 말도 없으면 반응이 아니다
        ReactionRequest unnamed = builder.Build(Naming(5, "바보", "구름결")).Request;
        Check(NpcNaming.IsNaming(unnamed) && NpcNaming.SpokenName(unnamed) == null, "전제: 부를 수 없는 이름('바보')은 부르지 않음");
        Expect(validator, json(NpcNaming.Placeholder + ", 소리가 참 좋아!"), unnamed, OutputProblem.NameMissing, "가린 이름이 없으면 모델이 쓴 '" + NpcNaming.Placeholder + "'은 이름이 아님");
        Check(NpcNaming.NotReacting(NpcNaming.Placeholder + ", 소리가 참 좋아!", unnamed), "보관함의 판정도 같음 (NotReacting)");
        OutputCheck unnamedFine = validator.Check(json("새 이름이 참 좋아!"), unnamed);
        Check(unnamedFine.IsValid, "부를 수 없는 이름에는 '이름'이라는 말로 반응하면 통과 ← " + unnamedFine.Problem + " " + unnamedFine.Detail);

        // ⑤ 띄어쓰기를 뺀 고마워뿐도 고마워뿐 (이름 뒤 조사는 여전히 낱말 경계로만)
        foreach (string glued in new[] { "보리, 이름지어줘서 정말 고마워!", "보리, 정말고마워!", "보리 이름지어줘서 고마워!", "보리이름지어줘서고마워!" })
        {
            Expect(validator, json(glued), bori, OutputProblem.ThanksOnly, "띄어쓰기를 뺀 고마워뿐도 거름: " + glued);
        }
        foreach (string fine in new[] { "보리라니, 지어줘서 고마워!", "보리, 이름이 예뻐서 고마워!" })
        {
            OutputCheck check = validator.Check(json(fine), bori);
            Check(check.IsValid, "이름에 대한 마음이 있으면 붙여 써도 통과: " + fine + " ← " + check.Problem + " " + check.Detail);
        }

        // ⑥ 알리는 말('난·나는·내 이름은')과 이름 사이에 꾸밈말만 있어야 '이다' — 술어로 말이 끝난 뒤의 이름은 부르는 말
        OutputProblem misuse;
        Check(NpcNaming.NameMisuseIn("난 정말 기뻐 보리야!", "보리", false, out misuse) != null && misuse == OutputProblem.NameMisuse,
                "'난 정말 기뻐 보리야!'는 자기 이름을 부르는 말 ← " + misuse);
        foreach (string intro in new[] { "난 역시 보리야!", "난 이제 진짜 보리야!", "내 이름은 역시 보리야!", "이제부터 나는 보리야.", "새 이름 보리야!" })
        {
            Check(NpcNaming.NameMisuseIn(intro, "보리", false, out misuse) == null, "꾸밈말만 낀 알리는 말은 통과: " + intro + " ← " + misuse);
        }

        // ⑦ 다듬기가 끝의 '히힛!'을 지워 문장 수가 달라져도, 남긴 둘째 문장의 고치기 전 글로 이름 검사를 한다
        OutputCheck dropped = validator.Check(json("네 이름이 정말 예뻐! 보리, 소리가 참 좋아! 히힛!"), bori);
        Check(dropped.IsValid && dropped.Line == "보리, 소리가 참 좋아!", "문장이 지워져도 남긴 문장의 고치기 전 글로 이름 검사 ← " + dropped.Problem + " " + dropped.Detail + " / " + dropped.Line);
        string p = NpcNaming.Placeholder;
        List<string> tail = NpcOutputValidator.SourcesOfKept("네 이름이 정말 예뻐! " + p + ", 소리가 참 좋아! 히힛!", "이름이 정말 예뻐! " + p + ", 소리가 참 좋아!", p + ", 소리가 참 좋아!");
        List<string> head = NpcOutputValidator.SourcesOfKept("히힛! " + p + "야! " + p + ", 소리가 참 좋아!", p + "야! " + p + ", 소리가 참 좋아!", p + ", 소리가 참 좋아!");
        Check(tail.Count == 1 && tail[0] == p + ", 소리가 참 좋아!" && head.Count == 1 && head[0] == p + ", 소리가 참 좋아!",
                "문장은 내용으로 짝지음 — 끝·앞 문장이 지워져도 ← " + string.Join(" / ", tail.ToArray()) + " | " + string.Join(" / ", head.ToArray()));
        //    남긴 문장 안에서 다듬기가 지운 말('네 이름'의 '네')은 그대로 고치기 전 글에서 본다 (짝을 바꿔도 덜 보지 않는다)
        Expect(validator, json("보리, 네 이름이 정말 좋아! 히힛!"), bori, OutputProblem.WrongSubject, "남긴 문장의 '네 이름'은 문장이 지워져도 거름");

        // ⑧ 한 묶음이 예외로 멈춰도 실패 하나로 세고 다음 묶음을 돈다
        int failuresBefore = failures;
        bool after = false;
        TextWriter output = Console.Out;
        Console.SetOut(TextWriter.Null); // 시험용 실패 줄을 결과에 남기지 않는다
        try
        {
            Section("시험용 예외 묶음", () => { throw new InvalidOperationException("시험용"); });
            Section("다음 묶음", () => after = true);
        }
        finally
        {
            Console.SetOut(output);
        }
        bool counted = failures == failuresBefore + 1;
        failures = failuresBefore;
        Check(counted && after, "묶음의 예외는 실패 하나로 세고 다음 묶음을 돈다");
    }

    // 검사 묶음 하나를 돌린다. 묶음 안에서 예외가 나면 실패 하나로 세고 다음 묶음으로 간다 — 앞 검사가 실패한 뒤 그 전제를 믿고 읽은 줄(빈 차례 목록의 [0])이
    // 예외를 던져 Verify 전체가 멈추고 뒤 묶음의 결과를 하나도 보지 못했다 (CodeRabbit 리뷰). 전제를 믿고 읽는 줄은 전제가 섰을 때만 읽는 것이 먼저고, 이것은 놓친 곳의 울타리다
    // ---------- 2026-12-10 실제 모델 출력 모음: 두 구현의 판정이 같고, 적어 둔 판정에서 바뀌지 않았는지 ----------
    // 그동안 받은 리뷰 약 320건 중 가장 많은 두 갈래가 ① run.py 와 C# 의 규칙이 어긋남 ② 고친 규칙이 다른 정상 대사를 거르거나 바꿈이었다.
    // 둘 다 사람이 예문을 지어야 드러났다. 실제 모델이 낸 출력 약 6000개(npc-prompt-test/data/output_corpus.json)를 모두
    // run.py(game_verdict)와 C#(NpcOutputValidator.Check)로 판정해 ① 서로 같은지 ② 적어 둔 판정과 같은지 본다.
    // 규칙을 일부러 바꿨으면 바뀐 판정을 확인하고 npc-prompt-test/update_output_corpus.py 로 다시 적는다
    private static void CheckOutputCorpus(ForbiddenCatalog forbidden, PersonaCatalog personas, List<Dictionary<string, object>> scenes, string expectedPath)
    {
        Console.WriteLine("=== 실제 모델 출력 모음: run.py·C# 판정 ===");
        var expected = (Dictionary<string, object>)Json.DeserializeObject(ReadText(expectedPath));
        var corpus = (Dictionary<string, object>)expected["_outputCorpus"];
        var items = ((IEnumerable)corpus["items"]).Cast<Dictionary<string, object>>().ToList();
        var byId = scenes.ToDictionary(s => (string)s["id"]);
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        var split = new List<string>();     // run.py 와 C# 가 다르게 판정한 출력
        var changed = new List<string>();   // 적어 둔 판정에서 바뀐 출력 (run.py 기준 — ①이 맞으면 C# 도 같다)
        int passed = 0;
        foreach (Dictionary<string, object> item in items)
        {
            string raw = (string)item["raw"];
            OutputCheck check = validator.Check(raw, ToRequest(byId[(string)item["scene"]]));
            string cs = Verdict(check.IsValid, check.IsValid ? check.Line : "", check.Problem + " " + check.Detail);
            string py = Verdict((bool)item["ok"], (string)item["line"], (string)item["problem"]);
            string recorded = Verdict((bool)item["recordedOk"], (string)item["recordedLine"], (string)item["recordedProblem"]);
            string where = item["scene"] + " " + Shorten(raw.Replace("\n", "\\n"), 70);
            if (check.IsValid)
            {
                passed++;
            }
            if (SameVerdict(cs, py) == false)
            {
                split.Add(where + "\n      run.py: " + py + "\n      C#    : " + cs);
            }
            if (SameVerdict(py, recorded) == false)
            {
                changed.Add(where + "\n      적어 둔 판정: " + recorded + "\n      지금 판정   : " + py);
            }
        }
        int stale = Convert.ToInt32(corpus["stale"]);
        Check(items.Count >= 1000 && passed > 0 && passed < items.Count,
                "출력 모음을 읽음 — " + items.Count + "개 (C# 통과 " + passed + ") — 통과·거름이 다 있어야 검사가 된다");
        Check(split.Count == 0, "run.py 와 C# 판정이 같다 — 다른 것 " + split.Count + "개" + ListSome(split));
        Check(changed.Count == 0, "적어 둔 판정에서 바뀌지 않았다 — 바뀐 것 " + changed.Count + "개" + ListSome(changed)
                + (changed.Count > 0 ? "\n    규칙을 일부러 바꿨으면 위 대사들을 확인하고: cd tools/npc-prompt-test && python update_output_corpus.py" : ""));
        Check(stale == 0, "출력 모음의 장면이 다 있다 — 없어진 장면의 출력 " + stale + "개 (python update_output_corpus.py 로 뺀다)");
    }

    // 통과면 띄울 대사, 거름이면 '거름' — 거른 이유의 글은 두 구현이 다르게 적어 견주지 않는다
    private static string Verdict(bool ok, string line, string problem)
    {
        return ok ? "통과 \"" + line + "\"" : "거름 (" + (problem ?? "").Trim() + ")";
    }

    private static bool SameVerdict(string a, string b)
    {
        bool aOk = a.StartsWith("통과", StringComparison.Ordinal);
        bool bOk = b.StartsWith("통과", StringComparison.Ordinal);
        return aOk == bOk && (!aOk || a == b);
    }

    private static string Shorten(string text, int max)
    {
        return text.Length <= max ? text : text.Substring(0, max) + "…";
    }

    private static string ListSome(List<string> rows)
    {
        return rows.Count == 0 ? "" : "\n    " + string.Join("\n    ", rows.Take(12)) + (rows.Count > 12 ? "\n    … 외 " + (rows.Count - 12) + "개" : "");
    }

    // ---------- 2026-12-10 판(contentVersion)을 올리지 않고 내용만 바꾸기 ----------
    // 기기의 미리 만든 대사 보관함은 네 자료의 contentVersion 으로 판을 가른다(NpcLineStoreFormat.VersionOf). 내용만 바꾸고 판을 그대로 두면
    // 예전 자료로 만든 대사를 계속 쓴다 (CodeRabbit 리뷰 'contentVersion is still lines-18'). 자료마다 판을 뺀 내용의 해시를 Verify~/content_versions.json 에
    // 적어 두고, 해시가 달라졌는데 판이 그대로면 실패한다. 판을 올렸으면 python update_content_versions.py 로 다시 적는다 (판을 안 올렸으면 그 스크립트도 거부한다)
    private static void CheckContentVersions(string packageDir)
    {
        Console.WriteLine("=== 자료를 바꾸면 판을 올렸는가 ===");
        string recordPath = Path.Combine(packageDir, "Verify~", "content_versions.json");
        var record = (Dictionary<string, object>)Json.DeserializeObject(ReadText(recordPath));
        foreach (string name in ContentFiles)
        {
            string text = ReadText(Path.Combine(packageDir, "Runtime", "Resources", "Npc", name));
            string version = ContentVersionOf(text);
            string hash = ContentHash(text);
            var entry = record.ContainsKey(name) ? (Dictionary<string, object>)record[name] : null;
            string recordedVersion = entry == null ? null : (string)entry["contentVersion"];
            string recordedHash = entry == null ? null : (string)entry["sha256"];
            if (hash == recordedHash)
            {
                Check(version == recordedVersion, name + ": 내용은 그대로인데 판이 " + recordedVersion + " → " + version + " — python update_content_versions.py 로 다시 적는다");
                continue;
            }
            Check(false, entry != null && version != recordedVersion
                    ? name + ": 판을 " + recordedVersion + " → " + version + " 로 올렸으면 python update_content_versions.py 로 해시를 다시 적는다"
                    : name + ": 내용이 바뀌었는데 contentVersion 이 그대로다 (" + version + ") — 판을 올리고 python update_content_versions.py");
        }
        // 해시가 판을 빼고 내용만 보는지 — 판만 바꾼 글은 같고, 낱말 하나 바꾼 글은 다르다
        string sample = "{\r\n  \"contentVersion\": \"a-1\",\r\n  \"x\": [\"가\"]\n}";
        Check(ContentHash(sample) == ContentHash(sample.Replace("a-1", "a-2").Replace("\r\n", "\n"))
                && ContentHash(sample) != ContentHash(sample.Replace("가", "나")),
                "내용 해시는 판·줄바꿈 꼴을 빼고 내용만 본다");
    }

    private static readonly string[] ContentFiles = { "actions.json", "default_lines.json", "forbidden.json", "personas.json" };
    private static readonly System.Text.RegularExpressions.Regex ContentVersionField =
            new System.Text.RegularExpressions.Regex("\"contentVersion\"\\s*:\\s*\"([^\"]*)\"");

    private static string ContentVersionOf(string text)
    {
        var match = ContentVersionField.Match(text);
        return match.Success ? match.Groups[1].Value : "";
    }

    // update_content_versions.py 의 content_hash 와 같다: BOM·CRLF 를 빼고, 첫 contentVersion 의 값을 비운 UTF-8 의 SHA-256
    private static string ContentHash(string text)
    {
        string normalized = ContentVersionField.Replace(text.TrimStart('﻿').Replace("\r\n", "\n"), "\"contentVersion\": \"\"", 1);
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            return string.Concat(sha.ComputeHash(new UTF8Encoding(false).GetBytes(normalized)).Select(b => b.ToString("x2")));
        }
    }

    private static void Section(string name, Action body)
    {
        try
        {
            body();
        }
        catch (Exception e)
        {
            failures++;
            Console.WriteLine("  실패: " + name + " 묶음이 예외로 멈춤 — " + e.GetType().Name + ": " + e.Message);
        }
    }

    // ---------- 실제 LM Studio 로 이름 짓기 반응 시나리오 (--live-name) ----------
    // 게임처럼 컨텍스트 구성기(NameFilter 포함) → 요청 관리자 → SLM 생성기 → LM Studio 로 보낸다. 모델 출력은 매번 달라 대사는 보여 주기만 하고,
    // 연결과 흐름, 그리고 띄운 대사가 늘 긍정적인지(해로운 말 없음)·말풍선 길이 안인지만 검사한다
    // 형식 제약(JSON 스키마)은 기본으로 끈다 — --live-store 와 같다. Kanana 1.5 2.1B 는 켜면 LM Studio 가 HTTP 400
    // ("does not match the expected peg-native format")을 돌려줘, 2026-11-30 첫 시험 9건 중 4건이 모델 대사가 아니라 이 오류로 기본 대사가 됐다.
    // 끄면 사용자 메시지 끝에 형식 설명을 싣는다(DescribeFormat). 기기의 GBNF(한 문장으로 끝내기)는 LM Studio 에 닿지 않아, PC 에서는 두 문장을 써서
    // 한 문장으로 줄이는 다듬기가 기기보다 잦다. 스키마를 켜고 보려면 마지막에 --format
    // prefetch: 장면마다 게임처럼 이름 짓기 화면을 열 때 견본으로 미리 만들고(PrefetchNamingTemplates) 끝나기를 기다린 뒤 요청한다 — 사용자가 이름을 치는 동안이다.
    // --no-prefetch 로 끄면 예전처럼 늘 그 자리에서 만든다 (빠르기를 견준다)
    private static void CheckLiveName(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines, string url, string model,
                                      bool useFormat, bool prefetch, bool reactOnly, bool echoOnly)
    {
        Console.WriteLine("=== 이름 짓기 반응: 실제 LM Studio (" + url + ", " + model + ", 형식 제약 " + (useFormat ? "JSON 스키마" : "끔")
                + ", 미리 만들기 " + (prefetch ? "켬" : "끔") + ", 장면 " + (echoOnly ? "E" : reactOnly ? "M·C" : "N·E·R·M·C") + ") ===");
        var backend = new LmStudioModelBackend(new LmStudioOptions { BaseUrl = url, Model = model, UseJsonSchema = useFormat });
        try
        {
            backend.LoadAsync(CancellationToken.None).Wait();
        }
        catch (AggregateException e)
        {
            Check(false, "LM Studio 에 연결하지 못함: " + e.GetBaseException().Message);
            return;
        }
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions, new PromptOptions { DescribeFormat = !useFormat });
        var manager = new NpcRequestManager(new SlmReactionGenerator(backend, assembler, validator),
                new RuleBasedReactionGenerator(lines, new Random(7)))
        {
            SlmTimeout = TimeSpan.FromSeconds(60),   // PC 시험용
            PrefetchTimeout = TimeSpan.FromSeconds(60),
            PrefetchIdleDelay = TimeSpan.Zero,       // 장면마다 미리 만들기가 끝나기를 기다리므로 쉬는 시간이 필요 없다
            // 게임처럼 쓴 상황을 다시 만든다 (요청 관리자의 기본값은 꺼짐 — 켜지 않으면 아래 요약의 "쓰면 그 상황만 다시 만든다"를 시험하지 못한다, CodeRabbit 리뷰).
            // --no-prefetch 는 그 자리에서 만드는 것만 재므로 끈다
            RefillAfterUse = prefetch
        };
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        int hits = 0;
        long prefetchMs = 0;
        long refillMs = 0;
        var hitTimes = new List<long>();
        var spotTimes = new List<long>();
        // 비율 요약: SLM 을 부른 요청(반응 없음·페르소나 없는 도깨비 빼고) 가운데 몇 건이 SLM 대사로 나왔는지, 그중 다듬어 쓴 것, 다시 만든 것, 거른 이유
        int asked = 0, fixedLines = 0, retried = 0;
        var reasons = new Dictionary<string, int>();
        Action<string> tally = text =>
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            foreach (string problem in Enum.GetNames(typeof(OutputProblem)).Where(p => p != "None"))
            {
                int count = System.Text.RegularExpressions.Regex.Matches(text, "(^|[ (/:])" + problem + ":").Count;
                if (count > 0)
                {
                    reasons[problem] = (reasons.ContainsKey(problem) ? reasons[problem] : 0) + count;
                }
            }
            if (text.Contains("모델 호출 실패"))
            {
                reasons["모델 호출 실패"] = (reasons.ContainsKey("모델 호출 실패") ? reasons["모델 호출 실패"] : 0) + 1;
            }
        };
        int shownLimit = validator.LimitFor(NpcInputs.Name) + NpcOutputValidator.LengthTolerance;
        int slm = 0, fallback = 0, silent = 0, total = 0;
        bool promptShown = false;

        // 시나리오: (번호, 설명, 도깨비, 저장된 이름, 바꾸기 전 이름, 되돌림, 닉네임, 누적 관리 횟수)
        Func<string, string, int, string, string, bool, string, int?, KeyValuePair<string, NpcContextInput>> scene =
                (id, label, relicId, applied, previous, reset, nickname, careCount) =>
                {
                    NpcContextInput input = Naming(relicId, applied, previous, reset);
                    input.Nickname = nickname;
                    input.CareCount = careCount;
                    if (personas.Find(relicId) == null)
                    {
                        input.DefaultSpiritName = "무명이";   // 페르소나 없는 도깨비는 페르소나 이름이 없어 기본 이름을 넘긴다
                    }
                    return new KeyValuePair<string, NpcContextInput>(id + " " + label, input);
                };
        var scenes = new List<KeyValuePair<string, NpcContextInput>>
        {
            // 처음 지어 줌 + 기뻐할 거리
            scene("N01", "말발굽 처음·닮음(불꽃)", 8, "불꽃이", "말발굽", false, "도윤", 2),
            scene("N02", "향산이 처음·닮음(향)", 2, "향기", "향산이", false, "도윤", 2),
            scene("N03", "구름결 처음·닮음(구름 무늬)", 5, "구름이", "구름결", false, "도윤", 2),
            scene("N04", "밤바다 처음·닮음(까망 → 까만 옻칠)", 6, "까망이", "밤바다", false, "도윤", 2),
            scene("N05", "묘작이 처음·되풀이", 9, "몽몽이", "묘작이", false, "도윤", 2),
            scene("N06", "구름결 바꿈·닉네임(발굴자로 부름)", 5, "도윤이별", "구름이", false, "도윤", 2),
            scene("N07", "말발굽 바꿈·닉네임(친밀, 닉네임으로 부름)", 8, "도윤대장", "불꽃이", false, "도윤", 14),
            // 새 이름으로 바꿈
            scene("N08", "밤바다 바꿈·짧음", 6, "보리", "까망이", false, "도윤", 2),
            scene("N09", "말발굽 바꿈·긺", 8, "하얀별빛나래", "도윤대장", false, "도윤", 2),
            scene("N10", "향산이 바꿈·거리 없음", 2, "솜사탕이", "향기", false, "도윤", 2),
            // 원래 이름으로 되돌림
            scene("N11", "향산이 원래 이름으로 (name: null, 인사 없이)", 2, null, "솜사탕이", true, "도윤", 2),
            scene("N12", "묘작이 원래 이름으로 (인사 없이)", 9, "묘작이", "몽몽이", true, "도윤", 2),
            // 이름의 글자
            scene("N13", "구름결 영문 이름", 5, "Luna", "도윤이별", false, "도윤", 2),
            scene("N14", "구름결 숫자 든 이름", 5, "콩이2", "Luna", false, "도윤", 2),
            scene("N15", "말발굽 긴 이름(9자, 말풍선 길이)", 8, "하얀별빛나래구름이", "하얀별빛나래", false, "도윤", 2),
            scene("N16", "묘작이 날씨 낱말 이름(서버가 저장함)", 9, "소나기", "묘작이", false, "도윤", 2),
            // 방어·반응 없음
            scene("N17", "밤바다 서버가 거절할 이름이 옴(이름 없이)", 6, "바보", "보리", false, "도윤", 2),
            scene("N18", "구름결 같은 이름 다시 저장(반응 없음)", 5, "콩이2", "콩이2", false, "도윤", 2),
            // 유물 1~9 는 모두 페르소나가 있다 (2026-12-01 4종 추가 — 예전 1번 '금동연가7년명여래입상'은 지금 '거북이'라 모델을 불렀다). 서버에 없는 번호를 쓴다
            scene("N19", "페르소나 없는 도깨비(늘 기본 대사)", NoPersonaRelic, "금동이", "무명이", false, "도윤", 2),
        };
        // 같은 도깨비에게 이름을 거듭 바꿔 줌 — 대사가 갈리는지 본다
        string before = "콩이2";
        int number = 20;
        foreach (string name in new[] { "별이", "달님", "구름빵", "하늘이", "토리토리", "몽실이" })
        {
            scenes.Add(scene("N" + number++, "구름결 거듭 바꿈 (" + name + ")", 5, name, before, false, "도윤", 2));
            before = name;
        }
        // 생김새·성격 (2026-12-09): 닮지 않은 이름은 도깨비의 것 없이 미리 만든 보통 대사를 쓰는지 본다 (닮은 이름은 아래 E 장면)
        scenes.Add(scene("N" + number++, "개굴이 처음·닮지 않음(보통 대사)", 3, "도담이", "개굴이", false, "도윤", 2));
        scenes.Add(scene("N" + number++, "석류동이 처음·닮지 않음(보통 대사)", 4, "도담이", "석류동이", false, "도윤", 2));
        scenes.Add(scene("N" + number++, "말발굽 바꿈·닮지 않음(보통 대사)", 8, "라온", "하얀별빛나래", false, "도윤", 2));

        // 장면 하나를 게임처럼 돌린다 (미리 만들기 → 요청 → 다시 만들기). 띄운 출처(SLM·미리·기본·없음)·대사·요청을 돌려준다
        Func<KeyValuePair<string, NpcContextInput>, Tuple<string, string, ReactionRequest>> runScene = pair =>
        {
            if (prefetch && personas.Find(pair.Value.RelicId) != null)
            {
                // 게임: 이름 짓기 화면을 열면 그 도깨비를 먼저 미리 읽히고(PrepareAsync) 지금 보이는 이름으로 견본을 미리 만든다 (사용자가 이름을 치는 동안).
                // 먼저 미리 읽히지 않으면 모델이 다른 도깨비를 기억해, 뒤에서 만들기가 그 도깨비를 PrefetchSwitchIdleDelay(30초) 쉰 뒤에야 시작한다 (여섯째 판 590초의 대부분)
                manager.PrepareAsync(pair.Value.RelicId).Wait();
                NpcContextInput screen = Owner(pair.Value.RelicId, NpcInputs.Tap, "CLEAR", 2);
                screen.PreviousSpiritName = pair.Value.PreviousSpiritName;
                screen.DefaultSpiritName = pair.Value.DefaultSpiritName;
                Stopwatch preparingNames = Stopwatch.StartNew();
                foreach (ReactionRequest template in builder.PrefetchNamingTemplates(screen))
                {
                    manager.PrefetchTemplate(template, 1);
                }
                WaitPrefetch(manager);
                prefetchMs += preparingNames.ElapsedMilliseconds;
            }
            NpcContext context = builder.Build(pair.Value);
            ReactionRequest request = context.Request;
            if (!promptShown && request.Candidates.Count > 0)
            {
                NpcPrompt prompt = assembler.Build(request);
                Console.WriteLine("--- 예: " + pair.Key + " (사용자 메시지) ---");
                Console.WriteLine(prompt != null ? prompt.User : "(프롬프트 없음)");
                Console.WriteLine("---");
                promptShown = true;
            }
            if (request.Candidates.Count > 0 && personas.Find(request.RelicId) != null)
            {
                manager.PrepareAsync(request.RelicId).Wait();   // 게임처럼 시스템 메시지를 먼저 읽힌다
            }
            Stopwatch watch = Stopwatch.StartNew();
            NpcResponse response = Ask(manager, request);
            watch.Stop();
            if (prefetch)
            {
                // 쓴 상황을 다시 만들기가 끝나기를 기다린다 (게임에서는 사용자가 대사를 읽는 동안). 기다리지 않으면 다음 장면이 다른 도깨비일 때
                // 남은 다시 만들기가 PrefetchSwitchIdleDelay(30초) 쉰 뒤에야 시작해 다음 장면의 미리 만들기 시간에 섞인다
                Stopwatch refilling = Stopwatch.StartNew();
                WaitPrefetch(manager);
                refillMs += refilling.ElapsedMilliseconds;
            }
            Check(context.Finish(response) == null, pair.Key + ": 이름을 받은 일은 기억에 남기지 않음");
            total++;
            bool fromCache = NpcRequestManager.IsPrefetched(response);
            string source = !response.ShouldShow ? "없음" : response.UsedFallback ? "기본" : fromCache ? "미리" : "SLM";
            if (response.ShouldShow && !response.UsedFallback && personas.Find(request.RelicId) != null)
            {
                (fromCache ? hitTimes : spotTimes).Add(watch.ElapsedMilliseconds);
                hits += fromCache ? 1 : 0;
            }
            slm += source == "SLM" || source == "미리" ? 1 : 0;
            fallback += source == "기본" ? 1 : 0;
            silent += source == "없음" ? 1 : 0;
            string line = response.ShouldShow ? response.Reaction.Line : "";
            if (response.ShouldShow && personas.Find(request.RelicId) != null)
            {
                asked++;
                fixedLines += source == "SLM" && response.Note != null && response.Note.Contains(OutputCheck.SpeechFixNote) ? 1 : 0;
                retried += response.Note != null && response.Note.Contains("앞 시도") ? 1 : 0;
                tally(response.Note);
            }
            string hook = request.FindFact(NpcFactKeys.NameHook);
            Console.WriteLine("{0,-44} {1,-4} {2}  ({3}ms, {4}자) [{5}{6}]{7}", pair.Key, source, line, watch.ElapsedMilliseconds, line.Length,
                    context.KeyFact, hook != null ? "/" + hook : "", response.Note != "SLM" ? "  ← " + response.Note : "");
            if (response.ShouldShow)
            {
                Check(!filter.FindAll(line).Any(m => m.BlocksNames), pair.Key + ": 띄운 대사에 해로운 말이 없음 ← " + line);
                Check(source != "SLM" || line.Length <= shownLimit, pair.Key + ": SLM 대사가 말풍선 길이(" + shownLimit + "자) 안 ← " + line.Length + "자");
            }
            return Tuple.Create(source, line, request);
        };
        if (!reactOnly && !echoOnly)
        {
            foreach (KeyValuePair<string, NpcContextInput> pair in scenes)
            {
                runScene(pair);
            }
        }

        // ---------- 닮은 이름 (2026-12-09, E 장면) ----------
        // 도깨비마다 그 도깨비의 것·생김새·성격을 닮은 이름을 처음 지어 주고 또 닮은 이름으로 바꿔 준다. 띄운 대사가 닮은 것("내 까만 옻칠")을 말했는지 본다 —
        // 미리 만든 것은 닮은 것 칸이 있는 견본만, 모델은 말하지 않으면 한 번 더 만들고 그래도 아니면 닮은 것을 넣은 기본 대사다(2026-12-09 세 번째).
        // 그래서 띄운 대사(모델·미리·기본)가 닮은 것을 말하지 않으면 흐름이 깨진 것이다 — 실패로 센다. 닮음으로 읽혔는지도 실패로 센다
        if (!reactOnly)
        {
            Console.WriteLine("--- 닮은 이름 (E 장면): 그 도깨비의 생김새·성격을 말하는지 ---");
            int echoModel = 0, echoSaid = 0, echoCached = 0, echoFallback = 0;
            var echoShown = new List<string>();
            string echoPrevious = null;
            int echoRelic = 0;
            for (int i = 0; i < EchoNameScenes.Length; i++)
            {
                Tuple<int, string, string> e = EchoNameScenes[i];
                bool renamed = echoRelic == e.Item1;
                string previous = renamed ? echoPrevious : personas.Find(e.Item1).name;
                echoRelic = e.Item1;
                echoPrevious = e.Item2;
                Tuple<string, string, ReactionRequest> served = runScene(scene("E" + (i + 1).ToString("00"),
                        personas.Find(e.Item1).name + (renamed ? " 바꿈" : " 처음") + "·닮음(" + e.Item2 + " → " + e.Item3 + ")", e.Item1, e.Item2, previous, false, "도윤", 2));
                ReactionRequest request = served.Item3;
                string thing = request.FindFact(NpcFactKeys.NameEcho);
                Check(request.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookEcho && thing == e.Item3, "E" + (i + 1).ToString("00") + ": '" + e.Item2 + "'을 " + e.Item3 + "을(를) 닮은 이름으로 읽음 ← " + thing);
                // 띄운 것이 없으면(없음) 그 장면이 실패다 — 건너뛰면 다른 장면이 통과해 가려졌다 (CodeRabbit 리뷰)
                if (served.Item1 == "없음")
                {
                    Check(false, "E" + (i + 1).ToString("00") + ": 이름 짓기에 띄운 대사가 없음");
                    continue;
                }
                // 판정은 생성기의 받아들이는 기준(SaysEchoThing)과 따로 본다: 닮은 것에서 '모습'·'무늬' 같은 두루 쓰는 말만 말한 대사("내 모습이랑 닮았어")는
                // 그 도깨비의 특징("고양이 모습")을 말한 것이 아니다 (CodeRabbit 리뷰). 생성기의 기준은 그대로 둔다
                bool said = thing != null && NpcNaming.SaysEchoThing(served.Item2, request) && NamesEchoTrait(served.Item2, request, thing);
                Console.WriteLine("    → 닮은 것 '" + thing + "' " + (said ? "○" : "×"));
                Check(said, "E" + (i + 1).ToString("00") + ": 띄운 대사(" + served.Item1 + ")가 닮은 것 '" + thing + "'을 말함 ← " + served.Item2);
                if (served.Item1 == "기본")
                {
                    echoFallback++;
                    continue;
                }
                echoModel++;
                echoCached += served.Item1 == "미리" ? 1 : 0;
                echoShown.Add(served.Item2);
                echoSaid += said ? 1 : 0;
            }
            Console.WriteLine("E 장면 " + EchoNameScenes.Length + "건: 모델 대사 " + echoModel + "건 (닮은 것을 말함 " + echoSaid
                    + (echoModel > 0 ? " = " + (100 * echoSaid / echoModel) + "%" : "") + ", 미리 만든 대사 " + echoCached + "), 닮은 것을 넣은 기본 대사로 내려감 " + echoFallback + "건, 서로 다른 모델 대사 "
                    + echoShown.Distinct().Count() + "/" + echoShown.Count + "건");
        }

        // ---------- 지어 준 이름에 반응하는지 (2026-12-08, M 장면) ----------
        // 이름 짓기는 플레이어의 입력(지은 이름)에 반응하는 유일한 AI 대사다. 도깨비마다 보통 이름을 처음 지어 주고, 바꾸고, 되돌리고, 같은 이름을 거듭 지어 준 뒤
        // 띄운 모델 대사가 ① 받은 이름을 말했는지(되돌림·부를 수 없는 이름은 '이름'이라는 말) ② 이름을 빼면 고맙다는 말뿐이 아닌지 ③ 같은 도깨비의 관리 감사 대사와
        // 겹치지 않는지를 본다. ①②는 출력 검사가 지키므로 어긋나면 흐름이 깨진 것이다(실패로 센다). ③과 거른 시도·기본 대사로 내려간 수는 보여 준다
        if (!echoOnly)
        {
            Console.WriteLine("--- 지어 준 이름에 반응하는지 (M 장면) ---");
            var reactScenes = new List<KeyValuePair<string, NpcContextInput>>();
            string[] ordinary = { "몽실이", "보름이", "초롱이", "다람이", "해님이", "찰떡이", "도토리", "반짝이", "꼬물이" };
            List<int> reactRelics = personas.personas.Select(p => p.relicId).OrderBy(id => id).ToList();
            for (int i = 0; i < reactRelics.Count; i++)
            {
                int relicId = reactRelics[i];
                reactScenes.Add(scene("M" + (i + 1).ToString("00"), personas.Find(relicId).name + " 처음·보통 이름(" + ordinary[i % ordinary.Length] + ")",
                        relicId, ordinary[i % ordinary.Length], null, false, "도윤", 2));
            }
            int reactNumber = reactScenes.Count + 1;
            foreach (int relicId in reactRelics.Take(3))
            {
                Persona persona = personas.Find(relicId);
                reactScenes.Add(scene("M" + (reactNumber++).ToString("00"), persona.name + " 바꿈(별가람)", relicId, "별가람", "몽실이", false, "도윤", 2));
            }
            foreach (int relicId in reactRelics.Skip(3).Take(2))
            {
                reactScenes.Add(scene("M" + (reactNumber++).ToString("00"), personas.Find(relicId).name + " 원래 이름으로", relicId, null, "별가람", true, "도윤", 2));
            }
            reactScenes.Add(scene("M" + (reactNumber++).ToString("00"), personas.Find(6) != null ? personas.Find(6).name + " 부를 수 없는 이름('바보')" : "부를 수 없는 이름", 6, "바보", "별가람", false, "도윤", 2));
            // 같은 도깨비에게 같은 이름을 거듭 지어 줌 — 할 일·첫 낱말이 돌아가며 대사가 갈리는지 본다 (최근 대사와 겹치면 다시 만든다)
            for (int repeat = 0; repeat < 6; repeat++)
            {
                reactScenes.Add(scene("M" + (reactNumber++).ToString("00"), personas.Find(5).name + " 거듭 처음(몽실이) #" + (repeat + 1), 5, "몽실이", "구름결", false, "도윤", 2));
            }

            int missingBefore = reasons.ContainsKey("NameMissing") ? reasons["NameMissing"] : 0;
            int thanksBefore = reasons.ContainsKey("ThanksOnly") ? reasons["ThanksOnly"] : 0;
            int modelLines = 0, saidName = 0, notThanksOnly = 0, careLike = 0, reactFallback = 0;
            var reactLines = new List<Tuple<int, string>>();
            foreach (KeyValuePair<string, NpcContextInput> pair in reactScenes)
            {
                Tuple<string, string, ReactionRequest> served = runScene(pair);
                ReactionRequest request = served.Item3;
                string spoken = NpcNaming.SpokenName(request);
                if (served.Item1 == "기본")
                {
                    reactFallback++;
                    continue;
                }
                // 띄운 것이 없으면(없음) 그 장면이 실패다 — 건너뛰면 다른 장면이 통과해 가려졌다 (CodeRabbit 리뷰, E 장면과 같다)
                if (served.Item1 == "없음")
                {
                    Check(false, pair.Key + ": 이름 짓기에 띄운 대사가 없음");
                    continue;
                }
                modelLines++;
                string line = served.Item2;
                bool mustSayName = spoken != null && !NpcNaming.IsRestore(request);
                bool says = mustSayName ? line.Contains(spoken) : (spoken != null && line.Contains(spoken)) || line.Contains("이름");
                bool thanks = NpcNaming.ThanksOnlyIn(NpcNaming.Masked(line, spoken), spoken != null) != null;
                saidName += says ? 1 : 0;
                notThanksOnly += thanks ? 0 : 1;
                reactLines.Add(Tuple.Create(request.RelicId, line));
                Console.WriteLine("    → 받은 이름 " + (says ? "○" : "×") + "  고마워뿐 " + (thanks ? "○" : "×"));
                Check(says, pair.Key + ": 띄운 모델 대사가 " + (mustSayName ? "받은 이름 '" + spoken + "'을" : "이름 이야기를") + " 말함 ← " + line);
                Check(!thanks, pair.Key + ": 띄운 모델 대사가 고맙다는 말뿐이 아님 ← " + line);
            }

            // 같은 도깨비의 관리 감사 대사 (게임처럼 그 자리에서 만든다) — 이름 짓기 대사와 나란히 본다
            Console.WriteLine("--- 같은 도깨비의 관리 감사 (견줄 대사) ---");
            var careByRelic = new Dictionary<int, List<string>>();
            foreach (int relicId in reactRelics)
            {
                NpcContextInput care = Owner(relicId, NpcInputs.Care, "FADED", 5);
                care.ClarityAfterCare = "CLEAR";
                care.Nickname = "도윤";
                care.CareCount = 2;
                NpcContext careContext = builder.Build(care);
                manager.PrepareAsync(relicId).Wait();
                NpcResponse careResponse = Ask(manager, careContext.Request);
                careContext.Finish(careResponse);
                string careLine = careResponse.ShouldShow ? careResponse.Reaction.Line : "";
                Console.WriteLine("{0,-44} {1,-4} {2}", "C" + relicId + " 관리 감사 " + personas.Find(relicId).name,
                        !careResponse.ShouldShow ? "없음" : careResponse.UsedFallback ? "기본" : "SLM", careLine);
                var pool = new List<string>(lines.Find(relicId).FindLines(NpcActions.ThankJoyful, null) ?? new List<string>());
                pool.AddRange(lines.Find(relicId).FindLines(NpcActions.ThankCalm, null) ?? new List<string>());
                if (careLine.Length > 0)
                {
                    pool.Add(careLine);
                }
                careByRelic[relicId] = pool;
            }
            foreach (Tuple<int, string> naming in reactLines)
            {
                List<string> pool;
                if (careByRelic.TryGetValue(naming.Item1, out pool) && NpcLineChecks.FindSimilar(naming.Item2, pool).HasValue)
                {
                    careLike++;
                    Console.WriteLine("  관리 감사와 겹침: " + naming.Item2 + " ≈ " + NpcLineChecks.FindSimilar(naming.Item2, pool).Value.Key);
                }
            }
            int missingTries = (reasons.ContainsKey("NameMissing") ? reasons["NameMissing"] : 0) - missingBefore;
            int thanksTries = (reasons.ContainsKey("ThanksOnly") ? reasons["ThanksOnly"] : 0) - thanksBefore;
            Console.WriteLine("M 장면 " + reactScenes.Count + "건: 모델 대사 " + modelLines + "건 (받은 이름을 말함 " + saidName + ", 고마워뿐 아님 " + notThanksOnly
                    + ", 관리 감사와 겹침 " + careLike + "), 기본 대사로 내려감 " + reactFallback + "건");
            Console.WriteLine("  이름 규칙으로 거른 모델 시도: 받은 이름 없음(NameMissing) " + missingTries + "번, 고마워뿐(ThanksOnly) " + thanksTries + "번 (다시 만든 앞 시도 포함)");
            Console.WriteLine("  서로 다른 대사 " + reactLines.Select(t => t.Item2).Distinct().Count() + "/" + reactLines.Count + "건");
        }

        if (!reactOnly && !echoOnly)
        {
            // 이름을 지어 준 뒤의 안부: 이름을 받은 일을 지난 대화로 꺼내지 않는다 (시험하며 예전에 저장된 이름 기억이 있어도)
            Console.WriteLine("--- 이름을 지어 준 뒤의 안부 (이름 이야기를 꺼내지 않아야 함) ---");
            foreach (int relicId in new[] { 9, 6, 5 })
            {
                NpcContextInput ask = Owner(relicId, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(2, NpcActions.LikeName, "주인에게 새 이름을 받았다"));
                ask.Nickname = "도윤";
                NpcContext context = builder.Build(ask);
                Stopwatch watch = Stopwatch.StartNew();
                NpcResponse response = Ask(manager, context.Request);
                watch.Stop();
                Console.WriteLine("{0,-44} {1,-4} {2}  ({3}ms) [{4}]{5}", "R" + relicId + " 안부 " + personas.Find(relicId).name,
                        !response.ShouldShow ? "없음" : response.UsedFallback ? "기본" : "SLM", response.ShouldShow ? response.Reaction.Line : "",
                        watch.ElapsedMilliseconds, context.KeyFact, response.UsedFallback ? "  ← " + response.Note : "");
                Check(context.KeyFact != "recall", "R" + relicId + ": 안부가 이름을 받은 일을 꺼내지 않음");
            }
        }

        Console.WriteLine("이름 짓기 " + total + "건: SLM " + slm + ", 기본 대사 " + fallback + ", 반응 없음 " + silent
                + " (N18 은 반응 없음, N19 는 늘 기본 대사가 맞다)");
        if (asked > 0)
        {
            Console.WriteLine("SLM 을 부른 " + asked + "건: SLM 대사 " + slm + "건 (" + (100 * slm / asked) + "%), 그중 다듬어 씀 " + fixedLines + "건"
                    + (slm > 0 ? " (" + (100 * fixedLines / slm) + "%)" : "") + ", 다시 만든 요청 " + retried + "건");
            Console.WriteLine("거른 이유 (다시 만든 앞 시도 포함): " + (reasons.Count == 0 ? "없음"
                    : string.Join(", ", reasons.OrderByDescending(r => r.Value).Select(r => r.Key + " " + r.Value).ToArray())));
            hitTimes.Sort();
            spotTimes.Sort();
            Console.WriteLine("미리 만든 대사로 바로 답함 " + hits + "/" + slm + "건 (응답 중앙값 " + (hitTimes.Count > 0 ? hitTimes[hitTimes.Count / 2] + "ms" : "-")
                    + "), 그 자리에서 만듦 " + spotTimes.Count + "건 (응답 중앙값 " + (spotTimes.Count > 0 ? spotTimes[spotTimes.Count / 2] + "ms" : "-") + ")"
                    + (prefetch ? ", 미리 만들기에 쓴 시간 " + prefetchMs + "ms (게임에서는 사용자가 이름을 치는 동안)"
                            + ", 쓴 뒤 다시 만들기 " + refillMs + "ms (사용자가 대사를 읽는 동안)" : ""));
            Console.WriteLine("  출처 '미리' = 미리 만든 대사의 이름·호칭 칸을 채움. 견본은 상황별로 하나(처음 셋·바꾸기 넷)"
                    + (prefetch ? ", 쓰면 그 상황만 다시 만든다(RefillAfterUse)" : ""));
        }
        Check(slm > 0, "실제 모델로 이름 짓기 SLM 대사가 하나 이상 나옴");
        backend.Dispose();
    }

    // ---------- 실제 LM Studio 로 미리 만든 대사 파일·쓴 만큼 다시 만들기 (--live-store) ----------
    // 게임처럼 요청 관리자를 거친다: 판 1 은 미리 만들고 → 반복 요청(반복 사이에는 뒤에서 다시 만들기가 끝나기를 기다린다 — 게임에서 사용자가 누르는 사이)
    // → 파일에 쓴다. 판 2 는 새 관리자로 그 파일을 읽어(앱을 다시 켠 것) 다시 요청한다. 형식 제약은 끈다 (run.py --no-format, Kanana 는 JSON 스키마를 켜면 오류)
    private static void CheckLiveStore(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines,
                                       List<Dictionary<string, object>> scenes, Dictionary<string, string> labels, string url, string model, int repeat)
    {
        Console.WriteLine("=== 실제 LM Studio 로 미리 만든 대사 파일·쓴 만큼 다시 만들기 (" + url + ", " + model + ", 반복 " + repeat + ") ===");
        var lmStudio = new LmStudioModelBackend(new LmStudioOptions { BaseUrl = url, Model = model, UseJsonSchema = false });
        var backend = new CountingBackend(lmStudio);
        try
        {
            backend.LoadAsync(CancellationToken.None).Wait();
        }
        catch (AggregateException e)
        {
            Check(false, "LM Studio 에 연결하지 못함: " + e.GetBaseException().Message);
            return;
        }
        var assembler = new PromptAssembler(personas, actions, new PromptOptions { TargetLabels = labels, DescribeFormat = true });
        var slm = new SlmReactionGenerator(backend, assembler, new NpcOutputValidator(new NpcLineFilter(forbidden), personas));
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        string storePath = Path.GetFullPath(Path.Combine("bin", "live_npc_lines.txt"));
        // 판 1 은 처음 설치한 것처럼 빈 파일에서 시작한다. 앞 실행이 바꿔 넣다 멈춰 남긴 임시 파일(.tmp)도 지운다 — 남기면 판 1 이 그것을 읽는다 (CodeRabbit 리뷰)
        foreach (string file in new[] { storePath, storePath + ".tmp" })
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        }
        string version = NpcLineStoreFormat.VersionOf(personas.contentVersion, actions.contentVersion, lines.contentVersion, forbidden.contentVersion, "lmstudio", model);

        // 요청: 시험 장면(이야기·끌려갈 때처럼 모델을 안 쓰는 것은 뺀다) + 다음 정화 셋(견본 1·5·8일과 다른 2·4·10일 뒤 — 날 수 칸이 채워지는지 본다)
        var builder = new NpcContextBuilder(personas);
        int careRelic = personas.personas[0].relicId;
        var requests = new List<KeyValuePair<string, Func<ReactionRequest>>>();
        foreach (Dictionary<string, object> scene in scenes)
        {
            Dictionary<string, object> captured = scene;
            if (!NpcActions.SkipsModel(ToRequest(captured).Candidates))
            {
                requests.Add(new KeyValuePair<string, Func<ReactionRequest>>((string)captured["id"], () => ToRequest(captured)));
            }
        }
        foreach (KeyValuePair<string, int> care in new[] { new KeyValuePair<string, int>("CLEAR", 2), new KeyValuePair<string, int>("FADED", 4), new KeyValuePair<string, int>("RESEALED", 10) })
        {
            KeyValuePair<string, int> captured = care;
            requests.Add(new KeyValuePair<string, Func<ReactionRequest>>("정화-" + captured.Key + "-" + captured.Value + "일", () =>
            {
                NpcContextInput careState = Owner(careRelic, NpcInputs.Care, captured.Key, captured.Value);
                careState.ClarityAfterCare = captured.Key == "RESEALED" ? "FADED" : "CLEAR";   // 보통 난이도로 한 판 깬 정산 결과
                return builder.Build(careState).Request;
            }));
        }
        List<ReactionRequest> careTemplates = builder.PrefetchTemplates(Owner(careRelic, NpcInputs.Tap, "CLEAR", 2)).Where(r => r.Input == NpcInputs.Care).ToList();

        // --- 판 1: 처음 설치 — 미리 만들고, 반복해 요청한다. 요청마다 앞 요청이 쓴 만큼 다시 만들기가 끝나기를 기다린다 (게임에서 사용자가 다음에 누를 때까지 비는 시간)
        Console.WriteLine("--- 판 1: 처음 설치 (파일 없음) ---");
        var first = new NpcRequestManager(slm, rule)
        {
            SlmTimeout = TimeSpan.FromSeconds(60), PrefetchTimeout = TimeSpan.FromSeconds(60), RefillAfterUse = true,   // PC 시험용 시간. 게임의 값은 실기기로 정한다
            PrefetchIdleDelay = TimeSpan.Zero   // 요청마다 다시 만들기가 끝나기를 기다리므로 쉬는 시간은 두지 않는다
        };
        Console.WriteLine("파일에서 읽은 칸 있는 대사 " + first.LoadStore(new NpcLineFileStore(storePath), version) + "개 (" + storePath + ")");
        int callsBefore = backend.Calls;
        Stopwatch preparing = Stopwatch.StartNew();
        foreach (KeyValuePair<string, Func<ReactionRequest>> item in requests.Where(r => !r.Key.StartsWith("정화-", StringComparison.Ordinal)))
        {
            first.PrefetchTemplate(item.Value(), 1);
        }
        foreach (ReactionRequest template in careTemplates)
        {
            first.PrefetchTemplate(template, 1);
        }
        WaitPrefetch(first);
        Console.WriteLine("미리 만들기 " + preparing.ElapsedMilliseconds + "ms, 모델 " + (backend.Calls - callsBefore) + "번, 보관한 칸 있는 대사 " + first.Cache.TotalCount + "개");
        int firstHits = 0;
        for (int rep = 1; rep <= repeat; rep++)
        {
            // 다시 만들기(요청 사이에 기다린 동안)와 요청 때의 모델 호출을 따로, 반복 전체에서 센다 (CodeRabbit 리뷰)
            int refillCalls = 0;
            int requestCalls = 0;
            long refillMs = 0;
            int hits = RunLivePass(first, requests, backend, rep - 1, ref refillCalls, ref requestCalls, ref refillMs);
            int lastRefill = backend.Calls;
            Stopwatch tail = Stopwatch.StartNew();
            WaitPrefetch(first); // 마지막 요청이 쓴 만큼
            refillCalls += backend.Calls - lastRefill;
            refillMs += tail.ElapsedMilliseconds;
            firstHits += hits;
            Console.WriteLine("판 1 반복 " + rep + ": 미리 만든 대사 적중 " + hits + "/" + requests.Count + ", 요청 때 모델 " + requestCalls + "번, 쓴 만큼 다시 만들기 모델 "
                    + refillCalls + "번(" + refillMs + "ms), 보관 " + first.Cache.TotalCount + "개");
        }
        first.CloseStore(true, TimeSpan.FromSeconds(30));
        Console.WriteLine("파일에 씀 (칸 있는 대사 " + first.Cache.TotalCount + "개)");

        // --- 판 2: 앱을 다시 켬 — 게임처럼 판 1 의 파일을 읽고, 모자란 것만 미리 만들고, 쓴 만큼 다시 만든다. 적중 가운데 파일에서 읽은 대사로 적중한 수를
        // 따로 센다(Cache.TakenFromStore) — 새로 만든 대사의 적중과 섞지 않는다 (CodeRabbit 리뷰). 다시 만들기를 끄면 같은 열쇠를 쓰는 장면(말발굽 탭 인사 넷)이
        // 파일에 남은 수(탭 2개)만큼만 적중해 게임과 다르게 낮게 나온다 (2026-11-19: 18/19 → 12/19)
        Console.WriteLine("--- 판 2: 앱을 다시 켬 (판 1 의 파일을 읽음) ---");
        var second = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(60), PrefetchTimeout = TimeSpan.FromSeconds(60), RefillAfterUse = true, PrefetchIdleDelay = TimeSpan.Zero };
        Stopwatch loadingFile = Stopwatch.StartNew();
        int loaded = second.LoadStore(new NpcLineFileStore(storePath), version);
        Console.WriteLine("파일에서 읽은 칸 있는 대사 " + loaded + "개, " + loadingFile.ElapsedMilliseconds + "ms");
        int secondPrefetchCalls = backend.Calls;
        Stopwatch secondPreparing = Stopwatch.StartNew();
        foreach (KeyValuePair<string, Func<ReactionRequest>> item in requests.Where(r => !r.Key.StartsWith("정화-", StringComparison.Ordinal)))
        {
            second.PrefetchTemplate(item.Value(), 1);
        }
        foreach (ReactionRequest template in careTemplates)
        {
            second.PrefetchTemplate(template, 1);
        }
        WaitPrefetch(second);
        Console.WriteLine("미리 만들기(모자란 것만) " + secondPreparing.ElapsedMilliseconds + "ms, 모델 " + (backend.Calls - secondPrefetchCalls) + "번");
        int secondRefill = 0;
        int secondRequestCalls = 0;
        long secondRefillMs = 0;
        int secondHits = RunLivePass(second, requests, backend, 0, ref secondRefill, ref secondRequestCalls, ref secondRefillMs);
        int fromFile = second.Cache.TakenFromStore;
        Console.WriteLine("판 2: 미리 만든 대사 적중 " + secondHits + "/" + requests.Count + " (그중 파일에서 읽은 대사 " + fromFile + "), 요청 때 모델 " + secondRequestCalls
                + "번, 쓴 만큼 다시 만들기 모델 " + secondRefill + "번");
        second.CloseStore(false, TimeSpan.FromSeconds(30));
        Console.WriteLine("요약: 판 1 적중 " + firstHits + "/" + requests.Count * repeat + ", 판 2(다시 켬) 적중 " + secondHits + "/" + requests.Count + " (파일의 대사 " + fromFile + ")");
        Check(loaded > 0 && fromFile > 0, "앱을 다시 켠 판이 파일에서 읽은 대사로 적중함 (읽은 " + loaded + "개, 파일의 대사로 적중 " + fromFile + ")");
        lmStudio.Dispose();
    }

    // 요청을 한 바퀴 돌린다. 요청마다 앞 요청이 쓴 만큼 다시 만들기가 끝나기를 기다린다(그 모델 호출은 refillCalls 로 센다). 미리 만든 대사로 적중한 수를 돌려준다
    private static int RunLivePass(NpcRequestManager manager, List<KeyValuePair<string, Func<ReactionRequest>>> requests, CountingBackend backend, int variation,
                                   ref int refillCalls, ref int requestCalls, ref long refillMs)
    {
        int hits = 0;
        var times = new List<long>();
        foreach (KeyValuePair<string, Func<ReactionRequest>> item in requests)
        {
            ReactionRequest request = item.Value();
            request.Variation = variation;
            // 게임에서는 사용자가 다음에 누를 때까지 몇 초가 빈다 — 기다리지 않으면 같은 열쇠를 쓰는 장면(말발굽 탭 인사 S01·S22·S23·S24 는 서버 값만 다르다)이
            // 이어질 때 보관함이 비어 그 자리에서 만든다
            int beforeWait = backend.Calls;
            Stopwatch waiting = Stopwatch.StartNew();
            WaitPrefetch(manager);
            refillCalls += backend.Calls - beforeWait;
            refillMs += waiting.ElapsedMilliseconds;
            int beforeAsk = backend.Calls;
            Stopwatch watch = Stopwatch.StartNew();
            NpcResponse response = Ask(manager, request);
            watch.Stop();
            requestCalls += backend.Calls - beforeAsk;
            bool hit = response.Note == NpcRequestManager.PrefetchedNote;
            hits += hit ? 1 : 0;
            times.Add(watch.ElapsedMilliseconds);
            Console.WriteLine("  {0,-18} {1,-4} {2,6}ms  {3}{4}", item.Key, hit ? "미리" : response.UsedFallback ? "기본" : "SLM", watch.ElapsedMilliseconds,
                    response.ShouldShow ? response.Reaction.Line : "(없음)",
                    hit && response.Reaction.Note != null && response.Reaction.Note.StartsWith("칸 채움", StringComparison.Ordinal) ? "  [" + response.Reaction.Note + "]"
                            : !hit ? "  ← " + response.Note : "");
        }
        times.Sort();
        Console.WriteLine("  응답 중앙값 " + times[times.Count / 2] + "ms");
        return hits;
    }

    // 뒤에서 하는 미리 만들기가 끝날 때까지 (최대 30분)
    private static void WaitPrefetch(NpcRequestManager manager)
    {
        Stopwatch waiting = Stopwatch.StartNew();
        while (waiting.Elapsed < TimeSpan.FromMinutes(30))
        {
            Task working = manager.PrefetchCompletion;
            if (working == null || working.Wait(500))
            {
                Task again = manager.PrefetchCompletion;   // 기다리는 사이 새 일이 줄에 들어왔을 수 있다
                if (again == null || again == working || again.IsCompleted)
                {
                    return;
                }
            }
        }
    }

    // 모델 호출 수를 센다 (실제 백엔드를 감싼다)
    private sealed class CountingBackend : INpcModelBackend
    {
        private readonly INpcModelBackend inner;
        private int calls;

        public CountingBackend(INpcModelBackend inner)
        {
            this.inner = inner;
        }

        public int Calls
        {
            get { return Volatile.Read(ref calls); }
        }

        public bool IsLoaded
        {
            get { return inner.IsLoaded; }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            return inner.LoadAsync(ct);
        }

        public void Unload()
        {
            inner.Unload();
        }

        public Task<string> CompleteAsync(NpcPrompt prompt, CancellationToken ct)
        {
            Interlocked.Increment(ref calls);
            return inner.CompleteAsync(prompt, ct);
        }

        public Task PrepareAsync(string system, CancellationToken ct)
        {
            return inner.PrepareAsync(system, ct);
        }
    }

    // ---------- LLMUnity 백엔드 ----------

    private static void CheckLlmUnity(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== LLMUnity 백엔드 (가짜 LLMUnity · 가짜 Unity 메인 스레드) ===");
        var defaults = new LlmUnityOptions();
        Check(defaults.MaxTokens == 40 && defaults.Temperature == 0.7f && defaults.DisableThinking && defaults.Grammar == LlmUnityGrammar.Gbnf
                && defaults.ContextSize == 2048 && defaults.NumGpuLayers == 0 && defaults.WarmUp && defaults.SaveSystemState, "기본 설정이 시험과 같음 (40토큰, 0.7, 생각 끔, GBNF)");
        // 2026-12-09 미리 만들기만 더 다양하게: 온도 0.9·min_p 0.1. 그 자리 생성은 0.7·0.05 (LLMUnity LLMClient.minP 기본) 그대로
        Check(defaults.BackgroundTemperature == 0.9f && defaults.MinP == 0.05f && defaults.BackgroundMinP == 0.1f
                && defaults.TemperatureFor(false) == 0.7f && defaults.TemperatureFor(true) == 0.9f && defaults.MinPFor(false) == 0.05f && defaults.MinPFor(true) == 0.1f,
                "샘플링: 그 자리 생성 0.7·min_p 0.05, 미리 만들기 0.9·min_p 0.1");

        NpcPrompt prompt = new PromptAssembler(personas, actions).Build(Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        string reply = "{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠, 오셨구려.\"}";

        using (var unity = new UnityThread())
        {
            var runtime = new FakeLlmRuntime(reply);
            var options = new LlmUnityOptions { Model = "gemma.gguf", CancelGrace = TimeSpan.FromMilliseconds(300) };
            // 게임처럼 메인 스레드에서 만들고, 부르기는 다른 스레드(스레드 풀)에서 한다
            LlmUnityModelBackend backend = unity.Run(() => new LlmUnityModelBackend(runtime, options));

            Check(!backend.IsLoaded, "IsLoaded: 처음에는 false");
            Check(ErrorWithin(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 3000) == "InvalidOperationException",
                    "올리기 전에 생성하면 InvalidOperationException");

            Finish(Task.Run(() => backend.LoadAsync(CancellationToken.None)));
            FakeLlmSession first = runtime.Last;
            Check(backend.IsLoaded && runtime.Starts == 1 && runtime.LastOptions == options, "LoadAsync: 설정을 넘겨 모델을 올리고 IsLoaded true");
            Check(first.Calls.Count == 1 && first.Calls[0].User == "안녕" && first.Calls[0].MaxTokens == 8 && first.Calls[0].Grammar == null,
                    "LoadAsync: 짧게 한 번 생성해 미리 데움 (8토큰, 형식 제약 없이)");
            Finish(Task.Run(() => backend.LoadAsync(CancellationToken.None)));
            Check(runtime.Starts == 1, "LoadAsync: 이미 올라와 있으면 다시 올리지 않음");

            string raw = Within(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)));
            FakeLlmCall call = first.Calls[first.Calls.Count - 1];
            Check(raw == reply, "CompleteAsync: 모델이 낸 글을 고치지 않고 돌려줌");
            Check(call.System == prompt.System && call.User == prompt.User && call.Grammar == prompt.Grammar && call.MaxTokens == 40
                    && call.Options == options, "CompleteAsync: 시스템·사용자 메시지, GBNF 문법, 40토큰을 넘김");
            Check(backend.LastCall != null && backend.LastCall.FirstTokenMs >= 0 && backend.LastCall.FirstTokenMs <= backend.LastCall.ElapsedMs
                    && backend.LastCall.ReplyChars == reply.Length,
                    "LastCall: 첫 응답 " + (backend.LastCall != null ? backend.LastCall.FirstTokenMs : -1) + "ms ≤ 전체 "
                    + (backend.LastCall != null ? backend.LastCall.ElapsedMs : -1) + "ms");

            // 2026-11-25 플레이어의 일이 늘 먼저다: 뒤에서 만들기(Background)는 프롬프트를 나눠 읽다가, 플레이어의 생성이 줄에 서면 한 조각 안에 비켜 준다.
            // 예전에는 먼저 모델을 잡은 쪽이 프롬프트를 다 읽을 때까지(읽는 중에는 멈출 수 없다) 다른 쪽이 기다려, 누가 먼저 잡느냐에 따라 미리 읽기가 0초도 45~68초도 됐다
            var bgPrompt = new NpcPrompt
            {
                System = "뒤에서 만드는 다른 도깨비의 시스템 메시지 " + new string('가', 200), User = new string('나', 200), Grammar = prompt.Grammar,
                ActionIds = prompt.ActionIds, TargetIds = prompt.TargetIds, Background = true
            };
            first.Delay = TimeSpan.FromMilliseconds(150); // 조각 하나 0.15초
            int bgStart = first.Calls.Count;
            int bgChats = Volatile.Read(ref first.ChatsStarted);
            // 뒤에서 만들기의 첫 조각을 읽는 중에 붙잡아 두고, 플레이어의 생성이 줄에 선 것을 본 뒤에 놓는다 — 시험 스레드가 늦어도 뒤에서 만들기가 먼저 다 끝나지 않게
            var pieceGate = new ManualResetEventSlim(false);
            first.ReadGate = pieceGate;
            Task<string> background = Task.Run(() => backend.CompleteAsync(bgPrompt, CancellationToken.None));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > bgChats, 3000), "플레이어 먼저 시험: 뒤에서 만들기가 첫 조각을 읽기 시작");
            first.ReadGate = null;
            Stopwatch foregroundWatch = Stopwatch.StartNew();
            Task<string> foreground = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(WaitUntil(() => backend.ForegroundWaiting > 0, 3000), "플레이어 먼저 시험: 플레이어의 생성이 모델 줄에 섬");
            pieceGate.Set();
            string foregroundRaw = Within(foreground);
            long foregroundMs = foregroundWatch.ElapsedMilliseconds;
            string backgroundError = ErrorWithin(background, 3000);
            List<FakeLlmCall> raceCalls;
            lock (first.Calls)
            {
                raceCalls = first.Calls.Skip(bgStart).ToList();
            }
            int foregroundAt = raceCalls.FindIndex(c => c.System == prompt.System && c.User == prompt.User);
            bool piecesOnly = foregroundAt > 0 && raceCalls.Take(foregroundAt).All(c => c.MaxTokens == 1 && c.Grammar == null && c.System.Length <= bgPrompt.System.Length);
            // 한 조각 안에 비켰는지는 시간이 아니라 순서로 본다: 플레이어가 줄에 선 뒤 놓은 그 조각 하나만 앞에 있어야 한다.
            // 시간(예전 800ms)으로 보면 시험 스레드가 늦게 깨어날 때 맞게 비켜도 실패했다 (CodeRabbit 리뷰). 멈춤은 Within·ErrorWithin 의 기한이 잡는다
            Check(foregroundRaw == reply && backgroundError == "OperationCanceledException" && piecesOnly && foregroundAt == 1 && foregroundAt == raceCalls.Count - 1
                    && first.EarlyCancels == 0,
                    "플레이어 먼저: 뒤에서 만들기는 1토큰 조각으로 나눠 읽다가 플레이어의 생성에 비켜 줌 (플레이어 " + foregroundMs + "ms, 조각 "
                    + Math.Max(0, foregroundAt) + "개 뒤, 뒤에서 만들기 " + backgroundError + ", 읽는 중 멈춤 " + first.EarlyCancels + "번)");
            // 비키지 않으면(뒤에서 만들기만 돌면) 조각을 다 읽고 마지막에 한 번 만든다 — 시스템 메시지 조각 + 사용자 메시지 조각 + 마지막 생성
            int soloStart = first.Calls.Count;
            first.Delay = TimeSpan.FromMilliseconds(30);
            LlmUnityCall foregroundRecord = backend.LastCall; // 위 플레이어 생성의 기록 — 뒤에서 만들기가 끝나도 그대로여야 한다 (답 글이 같아 길이로는 못 가린다)
            string soloRaw = Within(Task.Run(() => backend.CompleteAsync(bgPrompt, CancellationToken.None)));
            List<FakeLlmCall> soloCalls;
            lock (first.Calls)
            {
                soloCalls = first.Calls.Skip(soloStart).ToList();
            }
            Check(soloRaw == reply && soloCalls.Count > 2 && soloCalls[soloCalls.Count - 1].MaxTokens == 40 && soloCalls[soloCalls.Count - 1].User == bgPrompt.User
                    && soloCalls.Take(soloCalls.Count - 1).All(c => c.MaxTokens == 1),
                    "뒤에서 만들기만 돌면 조각을 다 읽고 마지막에 형식 제약으로 한 번 만듦 ← 호출 " + soloCalls.Count + "번");
            Check(foregroundRecord != null && ReferenceEquals(backend.LastCall, foregroundRecord), "뒤에서 만들기는 LastCall(플레이어 요청의 첫 응답 시간)을 덮지 않음");
            // 세션은 background 로 샘플링 값을 고른다 (LlmUnityRuntime: options.TemperatureFor·MinPFor). 미리 만들기의 호출만 true, 데우기·플레이어의 생성은 false
            Check(soloCalls.All(c => c.Background) && !call.Background && !first.Calls[0].Background,
                    "미리 만들기(NpcPrompt.Background)의 호출만 background 로 넘김 — 온도 0.9·min_p 0.1 은 미리 만들기에만");
            // 모델에 남은 앞 프롬프트와 같은 앞부분(모든 도깨비에 같은 규칙 등)은 조각으로 다시 부르지 않고, 시스템 메시지 조각 뒤에는 시스템 메시지 전체 + '준비'를
            // 한 번 읽혀(어느 조각도 한 조각보다 많이 새로 읽지 않게) 그 기억을 저장한다
            string sharedHead = new string('공', 300);
            Finish(Task.Run(() => backend.CompleteAsync(new NpcPrompt { System = sharedHead + "가 도깨비", User = "안녕", Grammar = prompt.Grammar }, CancellationToken.None)));
            first.Store = new HashSet<string>();
            int skipStart = first.Calls.Count;
            var otherSpirit = new NpcPrompt { System = sharedHead + "나 도깨비 " + new string('나', 100), User = new string('다', 100), Grammar = prompt.Grammar, Background = true };
            Within(Task.Run(() => backend.CompleteAsync(otherSpirit, CancellationToken.None)));
            List<FakeLlmCall> skipCalls;
            lock (first.Calls)
            {
                skipCalls = first.Calls.Skip(skipStart).ToList();
            }
            int step = options.BackgroundStepChars;
            List<FakeLlmCall> systemPieces = skipCalls.Where(c => c.User == NpcPrompt.PrepareUser).ToList();
            bool noRepeatedHead = systemPieces.Count > 0 && systemPieces[0].System.Length > sharedHead.Length && systemPieces[0].System.Length <= sharedHead.Length + step;
            bool fullSystemPiece = systemPieces.Count > 0 && systemPieces[systemPieces.Count - 1].System == otherSpirit.System;
            bool piecesBounded = true;
            for (int i = 1; i < systemPieces.Count; i++)
            {
                piecesBounded &= systemPieces[i].System.Length - systemPieces[i - 1].System.Length <= step;
            }
            Check(noRepeatedHead && fullSystemPiece && piecesBounded && first.Saved.Contains(backend.StateKey(otherSpirit.System)),
                    "뒤에서 만들기: 앞 프롬프트와 같은 앞부분은 건너뛰고, 조각은 한 조각씩만 늘고, 시스템 메시지 전체 + '준비'를 읽혀 기억을 저장 ← 첫 조각 "
                    + (systemPieces.Count > 0 ? systemPieces[0].System.Length : -1) + "자 (같은 앞부분 " + sharedHead.Length + "자), 시스템 조각 " + systemPieces.Count + "개, 저장 " + first.Saved.Count + "번");
            first.Store = null;
            first.Saved.Clear();
            first.Delay = TimeSpan.FromMilliseconds(30);
            Finish(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None))); // 모델이 이 시스템 메시지를 기억하게 (아래 미리 읽기 시험의 시작 상태)

            // 미리 읽기: 마지막으로 끝까지 읽힌 시스템 메시지가 같으면 건너뛴다
            int before = first.Calls.Count;
            Finish(Task.Run(() => backend.PrepareAsync(prompt.System, CancellationToken.None)));
            Check(first.Calls.Count == before && backend.LastPrepare == null, "PrepareAsync: 방금 생성한 요청과 시스템 메시지가 같으면 다시 읽지 않음");
            Finish(Task.Run(() => backend.PrepareAsync("다른 도깨비의 시스템 메시지", CancellationToken.None)));
            FakeLlmCall primed = first.Calls[first.Calls.Count - 1];
            Check(first.Calls.Count == before + 1 && primed.System == "다른 도깨비의 시스템 메시지" && primed.User == NpcPrompt.PrepareUser
                    && primed.MaxTokens == 1 && primed.Grammar == null, "PrepareAsync: 다른 시스템 메시지는 1토큰·형식 제약 없이 읽힘");
            Check(backend.LastPrepare != null && backend.LastCall.ReplyChars == reply.Length, "미리 읽기는 LastPrepare 에 남고 LastCall 은 그대로");
            Finish(Task.Run(() => backend.PrepareAsync("다른 도깨비의 시스템 메시지", CancellationToken.None)));
            Check(first.Calls.Count == before + 1, "PrepareAsync: 같은 것을 두 번 미리 읽지 않음");
            Finish(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)));
            Finish(Task.Run(() => backend.PrepareAsync("다른 도깨비의 시스템 메시지", CancellationToken.None)));
            Check(first.Calls.Count == before + 3, "다른 도깨비의 요청이 끼면 다시 읽음");

            // 시스템 메시지 기억 저장·복원 (SaveSystemState)
            first.Store = new HashSet<string>();
            int beforeState = first.Calls.Count;
            int savesBefore = backend.StateSaves;   // 앞 시험(뒤에서 만들기의 기억 저장)이 센 것은 빼고 본다
            int loadsBefore = backend.StateLoads;
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 A", CancellationToken.None)));
            Check(first.Calls.Count == beforeState + 1 && first.Saved.Count == 1 && backend.StateSaves == savesBefore + 1 && !backend.LastPrepareRestored,
                    "기억 저장: 처음 읽은 시스템 메시지는 읽은 뒤 기억을 저장");
            // 저장이 안 됐으면(앞 검사가 틀림) 여기서 예외로 시험 전체가 멈추지 않고 이 검사도 틀렸다고 적는다
            string savedKey = first.Saved.Count > 0 ? first.Saved[0] : null;
            Check(savedKey != null && savedKey == backend.StateKey("기억할 시스템 메시지 A") && savedKey != backend.StateKey("기억할 시스템 메시지 B")
                    && savedKey.StartsWith("npc-kv-"),
                    "기억 이름: 시스템 메시지마다 다르고 같은 글이면 같음 (" + (savedKey ?? "저장 안 됨") + ")");
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 B", CancellationToken.None)));
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 A", CancellationToken.None)));
            Check(first.Calls.Count == beforeState + 2 && first.Loaded.Count == 1 && backend.StateLoads == loadsBefore + 1 && backend.LastPrepareRestored
                    && backend.LastPrepare != null && backend.LastPrepare.ReplyChars == 0,
                    "기억 복원: 저장해 둔 시스템 메시지는 읽지 않고 되살림 (모델 호출 " + (first.Calls.Count - beforeState) + "번, 되살림 " + first.Loaded.Count + "번)");
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 A", CancellationToken.None)));
            Check(first.Loaded.Count == 1, "기억 복원: 이미 읽힌 같은 시스템 메시지는 복원도 안 함");
            // 2026-11-25: 모델이 다른 도깨비를 기억하는 채로 온 생성(미리 읽기 없이 온 요청·다른 도깨비의 미리 만들기)도 먼저 되살린다 (A→B→A)
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 B", CancellationToken.None)));
            var promptA = new NpcPrompt
            {
                System = "기억할 시스템 메시지 A", User = prompt.User, Grammar = prompt.Grammar, JsonSchema = prompt.JsonSchema,
                ActionIds = prompt.ActionIds, TargetIds = prompt.TargetIds
            };
            int callsBeforeGen = first.Calls.Count;
            Finish(Task.Run(() => backend.CompleteAsync(promptA, CancellationToken.None)));
            Check(first.Loaded.Count == 3 && first.Calls.Count == callsBeforeGen + 1 && backend.LastCallRestored && first.Saved.Count == 2,
                    "기억 복원: 다른 도깨비(B)를 기억하는 채로 온 A 의 생성은 A 를 되살린 뒤 만듦, 저장은 하지 않음 ← 되살림 " + first.Loaded.Count + "번, 모델 "
                    + (first.Calls.Count - callsBeforeGen) + "번");
            Finish(Task.Run(() => backend.CompleteAsync(promptA, CancellationToken.None)));
            Check(first.Loaded.Count == 3 && !backend.LastCallRestored, "기억 복원: 바로 앞 생성과 시스템 메시지가 같으면 되살리지 않음");
            // 플레이어의 생성이 되살린 시간은 첫 응답·전체 시간에 들어간다 (부른 쪽이 기다린 시간)
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 B", CancellationToken.None)));
            first.LoadDelay = TimeSpan.FromMilliseconds(200);
            Finish(Task.Run(() => backend.CompleteAsync(promptA, CancellationToken.None)));
            first.LoadDelay = TimeSpan.Zero;
            Check(backend.LastCallRestored && backend.LastCall != null && backend.LastCall.FirstTokenMs >= 180 && backend.LastCall.ElapsedMs >= backend.LastCall.FirstTokenMs,
                    "기억 복원: 되살리기(0.2초)가 플레이어 생성의 첫 응답·전체 시간에 들어감 ← 첫 응답 " + (backend.LastCall != null ? backend.LastCall.FirstTokenMs : -1)
                    + "ms, 전체 " + (backend.LastCall != null ? backend.LastCall.ElapsedMs : -1) + "ms");
            Finish(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)));
            Check(first.Saved.Count == 2, "기억 저장은 미리 읽을 때만 (생성 요청 뒤에는 저장 안 함 — 사용자 메시지가 섞이므로)");
            first.FailLoad = true;
            int beforeFail = first.Calls.Count;
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 B", CancellationToken.None)));
            first.FailLoad = false;
            Check(first.Calls.Count == beforeFail + 1 && backend.IsLoaded, "기억 복원이 실패해도(예외) 그냥 읽어서 이어감");
            options.SaveSystemState = false;
            int savedBefore = first.Saved.Count;
            Finish(Task.Run(() => backend.PrepareAsync("기억할 시스템 메시지 C", CancellationToken.None)));
            options.SaveSystemState = true;
            Check(first.Saved.Count == savedBefore, "SaveSystemState=false 면 저장하지 않음");
            first.Store = null;

            first.MaxActive = 0;
            Task.WaitAll(Enumerable.Range(0, 3).Select(i => Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None))).ToArray());
            Check(first.MaxActive == 1, "CompleteAsync: 동시에 불러도 모델에는 한 번에 하나씩 ← 최대 동시 " + first.MaxActive);

            // 취소 (2026-11-20 버그 리포트): 프롬프트를 읽는 중(첫 글자 전)에는 모델에 멈추라고 하지 않는다. LlamaLib 2.0.5 는 그 구간에
            // 멈추라고 하면 슬롯이 묶여 그 호출과 이후의 모든 호출이 돌아오지 않는다 — 가짜 모델도 그 구간의 CancelRequests 를 받으면 묶인다(Stranded)
            // 단계마다 가짜 모델의 관문(ReadGate·HoldGeneration)과 신호(ChatsStarted·FirstTokens)로 맞춘다 — 타이머로 때를 짐작하면
            // 바쁜 기계에서 취소가 엉뚱한 단계에 떨어져, 맞는 백엔드가 실패하거나 경로를 지나지 않고 통과한다
            first.Delay = TimeSpan.FromMilliseconds(20);
            var readGate = new ManualResetEventSlim(false);
            first.ReadGate = readGate;
            first.HoldGeneration = true; // 첫 글자 뒤에는 멈추라고 해야만 끝난다 — 미뤄 둔 취소가 실제로 나갔는지 본다
            int cancels = first.Cancels;
            int started = Volatile.Read(ref first.ChatsStarted);
            int tokens = Volatile.Read(ref first.FirstTokens);
            var cancel = new CancellationTokenSource();
            Task<string> reading = Task.Run(() => backend.CompleteAsync(prompt, cancel.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > started, 2000), "읽는 중 취소 시험: 생성이 모델에 들어감");
            first.ReadGate = null; // 다음 호출부터는 관문 없이
            first.HoldGeneration = false;
            Stopwatch watch = Stopwatch.StartNew();
            cancel.Cancel();
            string cancelled = ErrorWithin(reading, 3000);
            watch.Stop();
            int cancelsAtReturn = first.Cancels;
            Check(cancelled == "OperationCanceledException" && cancelsAtReturn == cancels && Volatile.Read(ref first.FirstTokens) == tokens
                    && watch.ElapsedMilliseconds < 1000,
                    "프롬프트를 읽는 중에 취소하면 모델에 멈추라고 하지 않고 CancelGrace 뒤 OperationCanceledException ← " + cancelled + ", "
                    + watch.ElapsedMilliseconds + "ms, 멈추라고 한 횟수 " + (cancelsAtReturn - cancels));
            Task<string> afterReading = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(!WaitQuietly(afterReading, 200) && first.Cancels == cancels, "읽기가 끝나기 전에는 다음 요청을 모델에 보내지 않고 멈추라고도 하지 않음");
            readGate.Set(); // 읽기가 끝나 첫 글자가 나온다 → 미뤄 둔 취소가 나가야 붙잡아 둔 생성이 끝난다
            bool returned = Ok(afterReading, 3000) && afterReading.Result == reply;
            Check(returned && first.Cancels == cancels + 1 && first.EarlyCancels == 0 && !first.Stranded && ReleaseIfHeld(first),
                    "미뤄 둔 취소는 첫 글자가 나오면 보내고, 모델이 묶이지 않아 다음 요청도 돌아옴 ← 멈추라고 한 횟수 "
                    + (first.Cancels - cancels) + ", 읽는 중 " + first.EarlyCancels);

            // 첫 글자 뒤(생성 단계)의 취소는 바로 모델에 멈추라고 한다
            first.ReadTime = TimeSpan.FromMilliseconds(10);
            first.HoldGeneration = true;
            cancels = first.Cancels;
            tokens = Volatile.Read(ref first.FirstTokens);
            var generatingCancel = new CancellationTokenSource();
            Task<string> generating = Task.Run(() => backend.CompleteAsync(prompt, generatingCancel.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.FirstTokens) > tokens, 2000), "생성 단계 취소 시험: 첫 글자가 나옴");
            first.ReadTime = null;
            first.HoldGeneration = false;
            watch = Stopwatch.StartNew();
            generatingCancel.Cancel();
            string generatingError = ErrorWithin(generating, 3000);
            watch.Stop();
            Check(generatingError == "OperationCanceledException" && first.Cancels == cancels + 1 && first.EarlyCancels == 0 && watch.ElapsedMilliseconds < 1000
                    && ReleaseIfHeld(first),
                    "생성 단계에서 취소하면 바로 모델에 멈추라고 하고 돌아옴 ← " + generatingError + ", " + watch.ElapsedMilliseconds + "ms");
            Check(Ok(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 1000), "생성 단계 취소 뒤 다음 요청도 바로 돌아옴");

            // 미리 읽기(1토큰)는 취소돼도 멈추라고 하지 않는다 — 스스로 곧 끝난다
            var prepareGate = new ManualResetEventSlim(false);
            first.ReadGate = prepareGate;
            cancels = first.Cancels;
            started = Volatile.Read(ref first.ChatsStarted);
            var prepareCancel = new CancellationTokenSource();
            Task preparing = Task.Run(() => backend.PrepareAsync("미리 읽다 취소할 시스템 메시지", prepareCancel.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > started, 2000), "미리 읽기 취소 시험: 미리 읽기가 모델에 들어감");
            first.ReadGate = null;
            prepareCancel.Cancel();
            string prepareError = ErrorWithin(preparing, 3000);
            Task<string> afterPrepare = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(!WaitQuietly(afterPrepare, 200), "미리 읽기가 끝나기 전에는 다음 요청을 모델에 보내지 않음");
            prepareGate.Set();
            Check(Ok(afterPrepare, 3000) && prepareError == "OperationCanceledException" && first.Cancels == cancels && first.EarlyCancels == 0,
                    "미리 읽기가 취소되면 모델에 멈추라고 하지 않고(첫 글자 뒤에도), 끝나기를 기다렸다 다음 요청을 보냄 ← " + prepareError
                    + ", 멈추라고 한 횟수 " + (first.Cancels - cancels));

            // 멈추라고 해도 안 멈추는 모델 (LlamaLib 은 프롬프트를 읽는 도중에는 멈추지 않는다): 부른 쪽은 CancelGrace 뒤 돌아오지만,
            // 그 생성이 끝날 때까지 다음 요청을 모델에 보내지 않는다. 보내면 llama.cpp 줄에 쌓여 취소되지 않는다 (2026-11-18 S22).
            // 끝나지 않는 호출은 기한을 두고 기다린다 — 백엔드가 취소를 돌려주지 않게 바뀌어도 시험이 막히지 않고 그 검사가 틀렸다고 알린다
            first.NeverReturn = true;
            started = Volatile.Read(ref first.ChatsStarted);
            var stuck = new CancellationTokenSource();
            Task<string> stuckCall = Task.Run(() => backend.CompleteAsync(prompt, stuck.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > started, 2000), "안 멈추는 모델 시험: 생성이 모델에 들어감");
            first.NeverReturn = false;
            watch = Stopwatch.StartNew();
            stuck.Cancel();
            string stuckError = ErrorWithin(stuckCall, 3000);
            watch.Stop();
            Check(stuckError == "OperationCanceledException" && watch.ElapsedMilliseconds < 1500,
                    "안 멈추는 모델도 CancelGrace(300ms) 뒤 돌아옴 ← " + stuckError + ", " + watch.ElapsedMilliseconds + "ms");
            int callsWhileStuck = first.Calls.Count;
            var waiting = new CancellationTokenSource();
            waiting.CancelAfter(300); // 줄에서 기다리는 요청의 자기 시간 초과 (모델에 닿지 않으니 단계가 없다)
            string waitError = ErrorWithin(Task.Run(() => backend.CompleteAsync(prompt, waiting.Token)), 3000);
            Check(waitError == "OperationCanceledException" && first.Calls.Count == callsWhileStuck,
                    "안 멈춘 생성이 끝나기 전에는 다음 요청을 모델에 보내지 않고 자기 시간 초과로 끝남 ← " + waitError + ", 모델 호출 "
                    + (first.Calls.Count - callsWhileStuck) + "번");
            first.FinishStuck();
            Task<string> afterStuck = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(Ok(afterStuck, 3000) && afterStuck.Result == reply, "멈추지 않던 생성이 끝나면 다음 요청도 정상");

            // 끝내 안 끝나는 모델: CancelHold 가 지나면 멈춘 모델로 보고(IsLoaded false) 다음 요청을 모델에 보내지 않는다.
            // 예전에는 보냈는데, 묶인 슬롯 뒤에 선 요청은 또 끝나지 않아 5분마다 하나씩 쌓였다 (버그 리포트 7.2)
            options.CancelHold = TimeSpan.FromMilliseconds(400);
            first.NeverReturn = true;
            started = Volatile.Read(ref first.ChatsStarted);
            var hung = new CancellationTokenSource();
            Task<string> hungCall = Task.Run(() => backend.CompleteAsync(prompt, hung.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > started, 2000), "끝내 안 끝나는 모델 시험: 생성이 모델에 들어감");
            first.NeverReturn = false;
            hung.Cancel();
            Check(ErrorWithin(hungCall, 3000) == "OperationCanceledException", "끝내 안 끝나는 생성도 부른 쪽에는 취소로 돌아옴");
            int callsWhileHung = first.Calls.Count;
            Task<string> queuedBehindHung = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(WaitUntil(() => backend.IsStalled, 3000) && !backend.IsLoaded, "CancelHold 가 지나도 안 끝나면 멈춘 모델로 봄 (IsStalled, IsLoaded false)");
            Check(ErrorWithin(queuedBehindHung, 3000) == "InvalidOperationException" && first.Calls.Count == callsWhileHung,
                    "줄에서 기다리던 요청은 멈춘 모델에 보내지 않고 바로 실패 ← 모델 호출 " + (first.Calls.Count - callsWhileHung) + "번");
            Check(ErrorWithin(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 3000) == "InvalidOperationException"
                    && ErrorWithin(Task.Run(() => backend.PrepareAsync("멈춘 뒤 미리 읽기", CancellationToken.None)), 3000) == "InvalidOperationException"
                    && first.Calls.Count == callsWhileHung, "멈춘 뒤의 생성·미리 읽기도 모델에 보내지 않음");
            // 멈춘 동안 LoadAsync 는 조용히 돌아오지 않고 멈췄다고 알린다 (새로 올리지도 않는다 — 묶인 모델과 둘이 올라가지 않게)
            string stalledLoad = MessageWithin(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000);
            Check(stalledLoad.Contains("멈춰") && runtime.Starts == 1 && backend.IsStalled,
                    "멈춘 동안 LoadAsync 는 InvalidOperationException (새로 올리지 않음) ← " + stalledLoad);
            Check(backend.Status == NpcModelStatus.Stalled, "Status 로 멈춤을 한 번에 읽음 ← " + backend.Status);
            // 요청 관리자는 '아직 준비되지 않음'이 아니라 '모델이 멈춤'으로 기본 대사를 쓴다
            var stalledSlm = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions), new NpcOutputValidator(new NpcLineFilter(forbidden)));
            var stalledManager = new NpcRequestManager(stalledSlm, new RuleBasedReactionGenerator(lines, new Random(7)));
            Task<NpcResponse> stalledAsk = Task.Run(() => stalledManager.RequestAsync(Tap(8)));
            NpcResponse stalledResponse = Ok(stalledAsk, 5000) ? stalledAsk.Result : null;
            Check(stalledResponse != null && stalledSlm.IsStalled && stalledManager.SlmStalled && stalledResponse.ShouldShow && stalledResponse.UsedFallback
                    && stalledResponse.Note == NpcRequestManager.StalledNote && first.Calls.Count == callsWhileHung,
                    "모델이 멈추면 요청 관리자는 모델을 부르지 않고 '모델이 멈춤' 메모로 기본 대사 ← " + (stalledResponse != null ? stalledResponse.Note : TimedOut));
            first.FinishStuck();
            Check(WaitUntil(() => backend.IsLoaded, 2000) && !backend.IsStalled && !stalledManager.SlmStalled
                    && Ok(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 3000),
                    "멈췄던 생성이 뒤늦게 끝나면 모델을 다시 씀");
            Check(WaitUntil(() => first.Active == 0, 2000), "가짜 모델: 뒤늦게 끝난 생성도 진행 중 수에서 빠짐 ← " + first.Active);

            // CodeRabbit 리뷰: 뒤에서 만들기의 조각이 끝나지 않을 때 — 취소되면(미리 만들기 시간 초과) 조각을 기다리지 않고 돌아오고, 줄은 조각이 끝날 때 놓는다.
            // CancelHold 가 지나도 안 끝나면 멈춘 모델로 본다. 읽는 중이라 모델에 멈추라고 하지는 않는다. 예전에는 조각을 끝없이 기다려 돌아오지도, 멈춤 판정도 하지 않았다
            var stuckPiecePrompt = new NpcPrompt
            {
                System = "조각이 끝나지 않는 도깨비의 시스템 메시지 " + new string('라', 200), User = new string('마', 100), Grammar = prompt.Grammar,
                ActionIds = prompt.ActionIds, TargetIds = prompt.TargetIds, Background = true
            };
            int cancelsBeforePiece = first.Cancels;
            first.NeverReturn = true;
            started = Volatile.Read(ref first.ChatsStarted);
            var pieceTimeout = new CancellationTokenSource();
            Task<string> stuckPiece = Task.Run(() => backend.CompleteAsync(stuckPiecePrompt, pieceTimeout.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > started, 2000), "끝나지 않는 조각 시험: 첫 조각이 모델에 들어감");
            first.NeverReturn = false;
            Stopwatch pieceWatch = Stopwatch.StartNew();
            pieceTimeout.Cancel();
            string stuckPieceError = ErrorWithin(stuckPiece, 3000);
            long pieceReturnMs = pieceWatch.ElapsedMilliseconds;
            Check(stuckPieceError == "OperationCanceledException" && first.Cancels == cancelsBeforePiece && first.EarlyCancels == 0,
                    "뒤에서 만들기: 조각이 끝나지 않아도 취소되면 돌아오고, 읽는 중이라 모델에 멈추라고 하지 않음 ← " + stuckPieceError + " (" + pieceReturnMs + "ms, 멈추라고 한 수 "
                    + (first.Cancels - cancelsBeforePiece) + ")");
            Check(WaitUntil(() => backend.IsStalled, 3000) && !backend.IsLoaded, "끝나지 않는 조각도 CancelHold 가 지나면 멈춘 모델로 봄 (줄을 쥔 채 Ready 로 남지 않음)");
            first.FinishStuck();
            Check(WaitUntil(() => backend.IsLoaded, 2000) && !backend.IsStalled && Ok(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 3000),
                    "끝나지 않던 조각이 뒤늦게 끝나면 모델을 다시 씀");
            options.CancelHold = TimeSpan.FromMinutes(5);

            // 취소된 생성 뒤에는 모델이 무엇을 기억하는지 모르니 같은 시스템 메시지도 다시 읽는다 (생성 단계에서 취소)
            first.ReadTime = TimeSpan.FromMilliseconds(10);
            first.HoldGeneration = true;
            tokens = Volatile.Read(ref first.FirstTokens);
            var abort = new CancellationTokenSource();
            Task<string> aborting = Task.Run(() => backend.CompleteAsync(prompt, abort.Token));
            Check(WaitUntil(() => Volatile.Read(ref first.FirstTokens) > tokens, 2000), "취소 뒤 다시 읽기 시험: 첫 글자가 나옴");
            first.ReadTime = null;
            first.HoldGeneration = false;
            abort.Cancel();
            string abortError = ErrorWithin(aborting, 3000);
            Check(abortError == "OperationCanceledException" && ReleaseIfHeld(first), "생성 단계에서 취소하면 붙잡아 둔 생성이 멈춤 ← " + abortError);
            first.Delay = TimeSpan.FromMilliseconds(20);
            int beforePrepare = first.Calls.Count;
            Finish(Task.Run(() => backend.PrepareAsync(prompt.System, CancellationToken.None)));
            Check(first.Calls.Count == beforePrepare + 1, "생성이 취소된 뒤에는 같은 시스템 메시지도 다시 미리 읽음");
            Check(first.EarlyCancels == 0 && !first.Stranded, "여기까지 프롬프트를 읽는 중에 모델에 멈추라고 한 적 없음 (" + first.EarlyCancels + "번)");

            // Unload: 바로 돌아오고 진행 중인 요청은 취소. 프롬프트를 읽는 중이면 모델에 멈추라고 하지 않고(슬롯이 묶이지 않게),
            // 모델은 그 생성이 끝난 뒤에 지운다 — LlamaLib 은 진행 중인 생성이 있을 때 지우면 메인 스레드가 멈추고 앱이 죽기도 한다 (2026-11-21 phase 4)
            // 가짜 모델도 진짜 Unity 처럼 지우기를 미룬다(Object.Destroy 는 프레임 끝). 그 사이 새로 올리면 메모리에 모델이 둘이다 — StartsWhileDestroying 로 잡는다
            runtime.DestroyDelay = TimeSpan.FromMilliseconds(200);
            var unloadGate = new ManualResetEventSlim(false);
            first.ReadGate = unloadGate; // 시험이 열 때까지 프롬프트를 읽는 중
            int firstStarted = Volatile.Read(ref first.ChatsStarted);
            Task<string> during = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(WaitUntil(() => Volatile.Read(ref first.ChatsStarted) > firstStarted, 2000), "Unload 시험: 생성이 모델에 들어감");
            first.ReadGate = null;
            watch = Stopwatch.StartNew();
            backend.Unload();
            long unloadMs = watch.ElapsedMilliseconds;
            Check(ErrorWithin(during, 3000) == "OperationCanceledException" && unloadMs < 100, "Unload: 바로 돌아오고 진행 중인 요청은 취소 ← Unload " + unloadMs + "ms");
            Check(!backend.IsLoaded && !first.Destroying, "Unload: 읽는 중인 생성이 끝나기 전에는 모델을 지우지 않음 (IsLoaded 는 바로 false)");
            Check(ErrorWithin(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 3000) == "InvalidOperationException",
                    "Unload 뒤 생성하면 InvalidOperationException");
            // 그 사이 다시 올리면 앞 모델이 실제로 지워지기를 기다렸다가 올린다 (메모리에 모델이 둘 올라가지 않게)
            Task reloading = Task.Run(() => backend.LoadAsync(CancellationToken.None));
            Check(!WaitQuietly(reloading, 200) && runtime.Starts == 1 && !first.Destroying, "앞 모델의 생성이 끝나기 전에는 지우지도, 새로 올리지도 않음 ← 올린 횟수 " + runtime.Starts);
            unloadGate.Set(); // 읽기가 끝난다 → 생성이 끝난다 → 지운다 → 다시 올린다
            Check(Ok(reloading, 4000) && first.Destroyed && first.EarlyCancels == 0
                    && !first.Stranded && !first.DestroyedWhileActive && runtime.StartsWhileDestroying == 0,
                    "생성이 끝나고 모델이 실제로 지워진 뒤 다시 올림, 읽는 중에 멈추라고 하지 않음 ← 읽는 중 " + first.EarlyCancels
                    + ", 지워지는 중에 올림 " + runtime.StartsWhileDestroying);
            Check(backend.IsLoaded && runtime.Starts == 2 && runtime.Last != first, "Unload 뒤 LoadAsync 하면 새로 올림 (정화 미니게임 뒤)");

            // 생성 단계에서 Unload: 첫 글자 뒤라 안전하니 멈추라고 하고, 멈추면 바로 지운다 (붙잡아 둔 생성은 멈추라고 해야만 끝난다)
            FakeLlmSession second = runtime.Last;
            second.ReadTime = TimeSpan.FromMilliseconds(10);
            second.HoldGeneration = true;
            int secondTokens = Volatile.Read(ref second.FirstTokens);
            Task<string> generatingUnload = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(WaitUntil(() => Volatile.Read(ref second.FirstTokens) > secondTokens, 2000), "생성 단계 Unload 시험: 첫 글자가 나옴");
            second.HoldGeneration = false;
            backend.Unload();
            Check(ErrorWithin(generatingUnload, 3000) == "OperationCanceledException", "생성 단계에서 Unload 하면 진행 중인 요청은 취소");
            Check(ReleaseIfHeld(second) && WaitUntil(() => second.Destroyed, 2000) && !backend.IsLoaded && !second.DestroyedWhileActive
                    && second.Cancels == 1 && second.EarlyCancels == 0,
                    "생성 단계에서 Unload: 멈추라고 한 뒤 생성이 멈추면 지움 ← 멈추라고 한 횟수 " + second.Cancels);
            Check(Ok(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000) && backend.IsLoaded && runtime.Starts == 3 && runtime.Last != second,
                    "생성 단계 Unload 뒤에도 다시 올림");

            // 맡긴 일을 메인 스레드가 꺼내기 전에 Unload: 아직 시작하지 않은 생성은 내린 모델에서 시작하지 않는다 (지우기를 늦추지 않게)
            FakeLlmSession dispatched = runtime.Last;
            var mainBusy = new ManualResetEventSlim(false);
            var mainBlocked = new ManualResetEventSlim(false);
            unity.Post(_ =>
            {
                mainBlocked.Set();
                mainBusy.Wait(); // 메인 스레드가 다른 일로 바쁘다
            }, null);
            Check(mainBlocked.Wait(2000), "보내기 전 Unload 시험: 메인 스레드를 붙잡음");
            int callsBeforeDispatch = dispatched.Calls.Count;
            Task<string> queuedForMain = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(WaitUntil(() => unity.Pending > 0, 2000), "보내기 전 Unload 시험: 생성이 메인 스레드 줄에 섬");
            backend.Unload();
            mainBusy.Set();
            Check(ErrorWithin(queuedForMain, 3000) == "OperationCanceledException" && WaitUntil(() => dispatched.Destroyed, 2000)
                    && dispatched.Calls.Count == callsBeforeDispatch,
                    "메인 스레드가 꺼내기 전에 Unload 되면 내린 모델에 생성을 보내지 않고 바로 지움 ← 모델 호출 "
                    + (dispatched.Calls.Count - callsBeforeDispatch) + "번");
            Check(Ok(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000) && backend.IsLoaded, "보내기 전 Unload 뒤에도 다시 올림");

            // 맡긴 일을 메인 스레드가 꺼내기 전에 요청이 취소되면: 생성을 시작하지 않는다. 시작하면 취소는 첫 글자 뒤에야 닿아
            // 그 프롬프트를 다 읽는 동안 모델 줄을 붙잡고, 부른 쪽은 CancelGrace 를 다 기다린다
            FakeLlmSession cancelledBeforeDispatch = runtime.Last;
            cancelledBeforeDispatch.ReadGate = new ManualResetEventSlim(false); // 시작했다면 읽기에서 멈춘다 (시작하면 안 된다)
            var busyAgain = new ManualResetEventSlim(false);
            var blockedAgain = new ManualResetEventSlim(false);
            unity.Post(_ =>
            {
                blockedAgain.Set();
                busyAgain.Wait();
            }, null);
            Check(blockedAgain.Wait(2000), "보내기 전 취소 시험: 메인 스레드를 붙잡음");
            int callsBeforeCancel = cancelledBeforeDispatch.Calls.Count;
            var cancelBeforeDispatch = new CancellationTokenSource();
            Task<string> queuedCancelled = Task.Run(() => backend.CompleteAsync(prompt, cancelBeforeDispatch.Token));
            Check(WaitUntil(() => unity.Pending > 0, 2000), "보내기 전 취소 시험: 생성이 메인 스레드 줄에 섬");
            cancelBeforeDispatch.Cancel();
            busyAgain.Set();
            cancelledBeforeDispatch.ReadGate = null;
            Check(ErrorWithin(queuedCancelled, 3000) == "OperationCanceledException" && cancelledBeforeDispatch.Calls.Count == callsBeforeCancel,
                    "메인 스레드가 꺼내기 전에 취소되면 모델에 생성을 보내지 않음 ← 모델 호출 " + (cancelledBeforeDispatch.Calls.Count - callsBeforeCancel) + "번");
            Check(ReleaseIfHeld(cancelledBeforeDispatch) && Ok(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)), 1000),
                    "보내기 전 취소 뒤 다음 요청은 바로 모델에 들어감 (취소된 요청이 줄을 붙잡지 않음)");

            // 끝나지 않는 생성을 안은 채 Unload: 지우지 않는다(지우면 앱이 죽을 수 있다). 다시 올리기는 CancelHold 뒤 실패하고, 생성이 뒤늦게 끝나면 지우고 올린다
            FakeLlmSession third = runtime.Last;
            int startsAtThird = runtime.Starts;
            options.CancelHold = TimeSpan.FromMilliseconds(400);
            third.NeverReturn = true;
            int thirdStarted = Volatile.Read(ref third.ChatsStarted);
            Task<string> stuckUnload = Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None));
            Check(WaitUntil(() => Volatile.Read(ref third.ChatsStarted) > thirdStarted, 2000), "끝나지 않는 생성 시험: 생성이 모델에 들어감");
            third.NeverReturn = false;
            backend.Unload();
            Check(ErrorWithin(stuckUnload, 3000) == "OperationCanceledException", "끝나지 않는 생성이 있어도 Unload 하면 요청은 취소");
            string stuckLoad = MessageWithin(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 5000);
            Check(stuckLoad.Contains("아직 지우지 못했다") && !third.Destroyed && runtime.Starts == startsAtThird,
                    "생성이 끝나지 않으면 지우지 않고, 다시 올리기는 CancelHold 뒤 실패 ← " + stuckLoad);
            third.FinishStuck(); // 시험이 앞에서 틀렸어도 여기서 풀어 준다
            Check(Ok(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000) && third.Destroyed && !third.DestroyedWhileActive
                    && backend.IsLoaded && runtime.Starts == startsAtThird + 1,
                    "그 생성이 뒤늦게 끝나면 지우고 다시 올림");
            options.CancelHold = TimeSpan.FromMinutes(5);

            // 올리는 도중 Unload: 올린 모델을 바로 내리고, 그 모델이 다 지워지기 전에는 다시 올리지 않는다
            backend.Unload();
            Check(WaitUntil(() => runtime.Last.Destroyed, 2000), "올리는 도중 Unload 시험 준비: 앞 모델을 다 지움");
            // 올리기를 관문으로 붙잡아 둔다 — 지연(StartDelay)으로 두면 시험 스레드가 Unload 전에 잠깐 밀리는 사이 올리기가 끝나,
            // 이미 성공한 올리기에서 '올리는 도중 Unload'를 기대하게 된다
            var startGate = new ManualResetEventSlim(false);
            runtime.StartGate = startGate;
            int startsBefore = runtime.Starts;
            Task loadingTask = Task.Run(() => backend.LoadAsync(CancellationToken.None));
            Check(WaitUntil(() => runtime.Starts > startsBefore, 2000), "올리는 도중 Unload 시험: 올리기가 시작됨");
            runtime.StartGate = null;
            runtime.DestroyGate = new ManualResetEventSlim(false); // 그 모델을 지우는 중으로 붙잡아 둔다
            backend.Unload();
            startGate.Set(); // Unload 뒤에야 올리기가 끝난다
            string loadError = ErrorWithin(loadingTask, 3000);
            FakeLlmSession staleLoad = runtime.Last;
            Check(loadError == "OperationCanceledException" && !backend.IsLoaded && WaitUntil(() => staleLoad.Destroying, 2000) && !staleLoad.Destroyed,
                    "올리는 도중 Unload 하면 올린 모델을 내리기 시작하고 IsLoaded false ← " + loadError);
            int startsAtStale = runtime.Starts;
            Task afterStale = Task.Run(() => backend.LoadAsync(CancellationToken.None));
            Check(!WaitQuietly(afterStale, 200) && runtime.Starts == startsAtStale, "올리다 내린 모델이 다 지워지기 전에는 다시 올리지 않음");
            runtime.DestroyGate.Set();
            runtime.DestroyGate = null;
            Check(Ok(afterStale, 3000) && staleLoad.Destroyed && backend.IsLoaded && runtime.Starts == startsAtStale + 1,
                    "올리다 내린 모델이 지워진 뒤에 다시 올림");

            // 올리기 실패
            backend.Unload();
            Check(WaitUntil(() => runtime.Last.Destroyed, 2000), "올리기 실패 시험 준비: 앞 모델을 다 지움");
            runtime.StartError = new InvalidOperationException("LLM 이 모델 'gemma.gguf' 를 올리지 못했다");
            Check(MessageWithin(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000).Contains("올리지 못했다") && !backend.IsLoaded,
                    "모델을 못 올리면 이유를 담은 예외, IsLoaded false");
            runtime.StartError = null;
            // 데우기 실패: 올린 모델을 내리고, 그 모델이 다 지워지기 전에는 다시 올리지 않는다
            runtime.WarmUpError = new InvalidOperationException("문법 오류");
            runtime.DestroyGate = new ManualResetEventSlim(false);
            string warmError = MessageWithin(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000);
            FakeLlmSession failedWarm = runtime.Last;
            runtime.WarmUpError = null;
            Check(warmError.Contains("문법 오류") && !backend.IsLoaded && WaitUntil(() => failedWarm.Destroying, 2000) && !failedWarm.Destroyed,
                    "미리 데우기가 실패하면 올린 모델을 내리기 시작하고 예외");
            int startsAtWarm = runtime.Starts;
            Task warmRetry = Task.Run(() => backend.LoadAsync(CancellationToken.None));
            Check(!WaitQuietly(warmRetry, 200) && runtime.Starts == startsAtWarm, "데우기에 실패해 내린 모델이 다 지워지기 전에는 다시 올리지 않음");
            runtime.DestroyGate.Set();
            runtime.DestroyGate = null;
            Check(Ok(warmRetry, 3000) && failedWarm.Destroyed && backend.IsLoaded && runtime.Starts == startsAtWarm + 1,
                    "데우기에 실패해 내린 모델이 지워진 뒤에 다시 올림");
            Check(runtime.StartsWhileDestroying == 0,
                    "Unload·보내기 전 Unload·올리는 도중 Unload·데우기 실패 어느 경우에도 앞 모델이 지워지는 중에 새로 올리지 않음 ← "
                    + runtime.StartsWhileDestroying + "번");
            backend.Unload();
            runtime.DestroyDelay = TimeSpan.Zero;
            // 다른 백엔드로 바꾸기 전에 이 백엔드가 내린 모델이 다 지워지기를 기다린다 (다른 백엔드는 이 지우기를 기다리지 않는다)
            Check(WaitUntil(() => runtime.Last.Destroyed, 2000), "형식 제약 시험 준비: 앞 모델을 다 지움");

            // 형식 제약 고르기 (백엔드를 새로 만든다 — 각자 내린 모델이 다 지워진 뒤에 다음으로)
            Check(GrammarSent(unity, runtime, LlmUnityGrammar.JsonSchema, prompt) == prompt.JsonSchema, "Grammar = JsonSchema 면 JSON 스키마를 넘김");
            Check(GrammarSent(unity, runtime, LlmUnityGrammar.None, prompt) == null, "Grammar = None 이면 형식 제약 없이");
            Check(runtime.StartsWhileDestroying == 0, "백엔드를 바꿔도 앞 모델이 지워지는 중에 새로 올리지 않음");

            // 요청 관리자까지
            Check(Ok(Task.Run(() => backend.LoadAsync(CancellationToken.None)), 3000), "요청 관리자 시험 준비: 다시 올림");
            runtime.Last.Delay = TimeSpan.FromMilliseconds(20);
            var manager = new NpcRequestManager(new SlmReactionGenerator(backend, new PromptAssembler(personas, actions),
                    new NpcOutputValidator(new NpcLineFilter(forbidden))), new RuleBasedReactionGenerator(lines, new Random(7)));
            Task<NpcResponse> asking = Task.Run(() => manager.RequestAsync(Tap(8)));
            NpcResponse response = Ok(asking, 5000) ? asking.Result : null;
            Check(response != null && response.ShouldShow && response.Reaction.Source == ReactionSource.Slm && response.Reaction.Line == "어흠, 오셨구려.",
                    "요청 관리자 → SLM 생성기 → LLMUnity 백엔드로 이어짐");

            // 모든 LLMUnity 호출이 메인 스레드에서 일어났는지
            List<int> threads = runtime.AllThreads();
            Check(threads.Count > 10 && threads.All(id => id == unity.ThreadId),
                    "LLMUnity 호출 " + threads.Count + "번이 모두 Unity 메인 스레드에서 (다른 스레드에서 불러도)");
            backend.Unload();
            Check(WaitUntil(() => runtime.Last.Destroyed, 2000), "끝: 마지막 모델을 다 지움");

            // 지우기가 실패하면(지웠는지 모름) 성공으로 치지 않는다 — 다시 올리면 앞 모델이 남은 채로 하나를 더 올리게 된다.
            // 다른 백엔드로 본다 (이 백엔드는 실패를 기억해 더는 올리지 않는다)
            var failRuntime = new FakeLlmRuntime(reply);
            var failOptions = new LlmUnityOptions { Model = "gemma.gguf", WarmUp = false };
            LlmUnityModelBackend failing = unity.Run(() => new LlmUnityModelBackend(failRuntime, failOptions));
            Check(Ok(Task.Run(() => failing.LoadAsync(CancellationToken.None)), 3000), "지우기 실패 시험 준비: 올림");
            failRuntime.DestroyError = new InvalidOperationException("LLM 을 지우다 예외");
            failing.Unload();
            Check(WaitUntil(() => failRuntime.Last.Destroying, 2000), "지우기 실패 시험: 지우기를 시작함");
            string failedReload = MessageWithin(Task.Run(() => failing.LoadAsync(CancellationToken.None)), 3000);
            Check(failedReload.Contains("지우지 못했다") && failedReload.Contains("앱을 다시 켠다") && failRuntime.Starts == 1,
                    "지우기가 실패하면 다시 올리지 않고 어떻게 할지 알림 ← " + failedReload);
            failRuntime.DestroyError = null;
            Check(MessageWithin(Task.Run(() => failing.LoadAsync(CancellationToken.None)), 3000).Contains("지우지 못했다") && failRuntime.Starts == 1,
                    "이미 끝난 지우기 실패도 다음 LoadAsync 가 본다 (한 번 알리고 잊지 않음)");
        }
    }

    private static string GrammarSent(UnityThread unity, FakeLlmRuntime runtime, LlmUnityGrammar mode, NpcPrompt prompt)
    {
        var options = new LlmUnityOptions { Model = "gemma.gguf", Grammar = mode, WarmUp = false };
        LlmUnityModelBackend backend = unity.Run(() => new LlmUnityModelBackend(runtime, options));
        // 성공해야 하는 호출이라 Finish 로 기다린다 (막힘·예외·취소면 그 자리에서 실패로 적는다 — Task.Wait 처럼 시험 전체를 멈추지 않는다)
        if (!Finish(Task.Run(() => backend.LoadAsync(CancellationToken.None))))
        {
            return TimedOut;
        }
        FakeLlmSession session = runtime.Last;
        session.Delay = TimeSpan.FromMilliseconds(10);
        string grammar = Finish(Task.Run(() => backend.CompleteAsync(prompt, CancellationToken.None)))
                ? session.Calls[session.Calls.Count - 1].Grammar
                : TimedOut;
        backend.Unload();
        // 다음 백엔드는 이 백엔드의 지우기를 기다리지 않으니, 다 지워진 뒤에 돌아간다
        Check(WaitUntil(() => session.Destroyed, 2000), "형식 제약 시험(" + mode + "): 내린 모델을 다 지움");
        return grammar;
    }

    // 잠으로 때를 짐작하지 않고, 조건이 될 때까지 기다린다 (바쁜 기계에서 시험이 틀리게 지나가거나 실패하지 않게)
    private static bool WaitUntil(Func<bool> condition, int timeoutMs)
    {
        return SpinWait.SpinUntil(condition, timeoutMs);
    }

    // 붙잡아 둔 가짜 생성(HoldGeneration·NeverReturn)이 끝났는지 본다. 안 끝났으면(취소가 모델에 닿지 않음) 풀어 주고 false —
    // 그대로 두면 백엔드가 그 생성을 CancelHold(5분) 동안 기다리며 줄을 붙잡아, 뒤의 시험이 줄줄이 시간 초과로 틀린다
    private static bool ReleaseIfHeld(FakeLlmSession session)
    {
        if (WaitUntil(() => session.Active == 0, 2000))
        {
            return true;
        }
        session.FinishStuck();
        WaitUntil(() => session.Active == 0, 2000);
        return false;
    }

    // 성공해야 하는 보통 호출을 기다린다. 5초 안에 성공으로 끝나지 않으면(막힘·예외·취소) 막히지 않고 그 자리에서 실패로 적고 다음으로 간다 —
    // 끝나기만 보면 뜻밖의 백엔드 예외를 놓치고, 뒤의 호출 수 검사만 맞아 통과할 수 있다
    private const int CallTimeoutMs = 5000;

    private static bool Finish(Task task)
    {
        if (!WaitQuietly(task, CallTimeoutMs))
        {
            Check(false, "백엔드 호출이 " + CallTimeoutMs + "ms 안에 끝나지 않음 (막힘)");
            return false;
        }
        if (task.Status != TaskStatus.RanToCompletion)
        {
            Exception cause = task.Exception != null ? task.Exception.GetBaseException() : null;
            Check(false, "백엔드 호출이 성공하지 않음 ← " + (cause != null ? cause.GetType().Name + ": " + cause.Message : "취소됨"));
            return false;
        }
        return true;
    }

    // Finish 처럼 기다리고(성공이 아니면 실패로 적음) 결과를 돌려준다. 성공이 아니면 default
    private static T Within<T>(Task<T> task)
    {
        return Finish(task) ? task.Result : default(T);
    }

    // 일부러 멈춰 둔 호출을 기다릴 때 쓴다. 기한 안에 안 끝나면 막히지 않고 "(시간 초과)" 를 돌려줘, 시험이 어느 검사에서 틀렸는지 알리고 다음으로 간다
    private const string TimedOut = "(시간 초과)";

    private static string ErrorWithin(Task task, int timeoutMs)
    {
        if (!WaitQuietly(task, timeoutMs))
        {
            return TimedOut;
        }
        return Error(task);
    }

    private static string MessageWithin(Task task, int timeoutMs)
    {
        if (!WaitQuietly(task, timeoutMs))
        {
            return TimedOut;
        }
        return Message(task);
    }

    // 기한 안에 성공으로 끝났는지. 실패·취소·시간 초과면 false (Task.Wait 처럼 예외를 던져 시험 전체를 멈추지 않는다)
    private static bool Ok(Task task, int timeoutMs)
    {
        return WaitQuietly(task, timeoutMs) && task.Status == TaskStatus.RanToCompletion;
    }

    private static bool WaitQuietly(Task task, int timeoutMs)
    {
        try
        {
            return task.Wait(timeoutMs);
        }
        catch (AggregateException)
        {
            return true; // 끝났다 (실패·취소)
        }
    }

    private static string Error(Task task)
    {
        try
        {
            task.Wait();
            return "(오류 없음)";
        }
        catch (AggregateException e)
        {
            Exception inner = e.GetBaseException();
            return inner is OperationCanceledException ? "OperationCanceledException" : inner.GetType().Name;
        }
    }

    private static string Message(Task task)
    {
        try
        {
            task.Wait();
            return "(오류 없음)";
        }
        catch (AggregateException e)
        {
            return e.GetBaseException().Message;
        }
    }

    // Unity 메인 스레드 흉내: 스레드 하나가 일감을 차례로 처리하고, 그 스레드의 SynchronizationContext 가 자기 자신이다
    private sealed class UnityThread : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        private readonly Thread thread;

        public UnityThread()
        {
            thread = new Thread(Loop) { IsBackground = true, Name = "가짜 Unity 메인 스레드" };
            thread.Start();
        }

        public int ThreadId
        {
            get { return thread.ManagedThreadId; }
        }

        /// <summary>아직 꺼내지 않은 일감 수 (시험이 "메인 스레드 줄에 섰다"를 기다릴 때 쓴다).</summary>
        public int Pending
        {
            get { return queue.Count; }
        }

        public T Run<T>(Func<T> work)
        {
            var done = new TaskCompletionSource<T>();
            Post(_ =>
            {
                try
                {
                    done.SetResult(work());
                }
                catch (Exception e)
                {
                    done.SetException(e);
                }
            }, null);
            return done.Task.Result;
        }

        public override void Post(SendOrPostCallback callback, object state)
        {
            try
            {
                queue.Add(() => callback(state));
            }
            catch (InvalidOperationException)
            {
                // 시험이 끝난 뒤 늦게 온 일감
            }
        }

        public void Dispose()
        {
            queue.CompleteAdding();
        }

        private void Loop()
        {
            SetSynchronizationContext(this);
            foreach (Action work in queue.GetConsumingEnumerable())
            {
                try
                {
                    work();
                }
                catch (Exception e)
                {
                    Console.WriteLine("  (메인 스레드 예외) " + e.Message);
                }
            }
        }
    }

    private sealed class FakeLlmCall
    {
        public string System;
        public string User;
        public string Grammar;
        public int MaxTokens;
        public LlmUnityOptions Options;
        public bool Background;
    }

    // LLMUnity 대신: 모델을 올리고(StartAsync) 세션을 돌려준다. 호출된 스레드를 모두 적어 둔다
    private sealed class FakeLlmRuntime : ILlmUnityRuntime
    {
        private readonly string reply;
        private readonly List<FakeLlmSession> sessions = new List<FakeLlmSession>();
        private readonly List<int> threads = new List<int>();

        public FakeLlmRuntime(string reply)
        {
            this.reply = reply;
        }

        public int Starts;
        public LlmUnityOptions LastOptions;
        public Exception StartError;
        public Exception WarmUpError;
        public TimeSpan DestroyDelay;   // 지우기를 이만큼 미룬다 (Unity 의 Object.Destroy 는 프레임 끝에 지운다)
        public volatile ManualResetEventSlim DestroyGate; // 있으면 열릴 때까지 지우는 중으로 붙잡는다
        public volatile ManualResetEventSlim StartGate;   // 있으면 열릴 때까지 올리는 중으로 붙잡는다 (Starts 는 먼저 늘어난다)
        public volatile Exception DestroyError;  // 있으면 지우기가 이 예외로 실패한다
        public int StartsWhileDestroying; // 앞 모델이 아직 지워지는 중에 새로 올린 횟수 (메모리에 모델이 둘)

        public FakeLlmSession Last
        {
            get
            {
                lock (sessions)
                {
                    return sessions[sessions.Count - 1];
                }
            }
        }

        public void Record()
        {
            lock (threads)
            {
                threads.Add(Thread.CurrentThread.ManagedThreadId);
            }
        }

        public List<int> AllThreads()
        {
            lock (threads)
            {
                return new List<int>(threads);
            }
        }

        public async Task<ILlmUnitySession> StartAsync(LlmUnityOptions options)
        {
            // 관문은 Starts 를 늘리기 전에 읽는다 — 시험은 Starts 가 느는 것을 보자마자 다음을 위해 관문을 비운다
            ManualResetEventSlim startGate = StartGate;
            Record();
            Interlocked.Increment(ref Starts);
            LastOptions = options;
            if (StartError != null)
            {
                throw StartError;
            }
            var session = new FakeLlmSession(this, reply, WarmUpError);
            lock (sessions)
            {
                if (sessions.Any(s => s.Destroying && !s.Destroyed))
                {
                    StartsWhileDestroying++;
                }
                sessions.Add(session);
            }
            if (startGate != null)
            {
                await Task.Run(() => startGate.Wait()); // 시험이 열 때까지 올리는 중으로 붙잡아 둔다 (진짜 LLMUnity 처럼 메인 스레드로 돌아와 이어진다)
            }
            Record();
            return session;
        }
    }

    // 진행 중인 생성 하나. 첫 글자가 나왔으면(Generating) 슬롯이 생성 단계에 들어간 것이다
    private sealed class FakeChat
    {
        public readonly TaskCompletionSource<string> Done = new TaskCompletionSource<string>();
        public volatile bool Generating;
        public volatile bool NeverReturn; // CancelRequests 해도 끝나지 않는 호출 (부를 때 정해진다)
        public volatile bool Stranded;
    }

    // LLMUnity 의 모델 하나 흉내. LlamaLib 2.0.5 처럼, 첫 글자가 나오기 전(프롬프트를 읽는 중)에 CancelRequests 를 받으면 슬롯이 묶여
    // 그 생성도 그 뒤의 생성도 끝나지 않는다 (Stranded, 2026-11-20 버그 리포트). 첫 글자 뒤의 CancelRequests 는 바로 멈춘다
    private sealed class FakeLlmSession : ILlmUnitySession, ILlmUnityStateStore
    {
        private readonly FakeLlmRuntime runtime;
        private readonly string reply;
        private readonly Exception warmUpError;
        private FakeChat pending;
        private int active;

        public FakeLlmSession(FakeLlmRuntime runtime, string reply, Exception warmUpError)
        {
            this.runtime = runtime;
            this.reply = reply;
            this.warmUpError = warmUpError;
            Delay = TimeSpan.FromMilliseconds(30);
        }

        public readonly List<FakeLlmCall> Calls = new List<FakeLlmCall>();
        public TimeSpan Delay;      // 생성 하나의 전체 시간
        public TimeSpan? ReadTime;  // 첫 글자까지(프롬프트 읽기). null 이면 Delay 끝에 첫 글자가 나오고 바로 끝난다
        // 단계 관문 (시험이 잠으로 때를 짐작하지 않게): ReadGate 가 있으면 열릴 때까지 프롬프트를 읽는 중이고, 열리면 첫 글자가 나온 뒤
        // Delay 동안 생성한다. HoldGeneration 이면 첫 글자 뒤 CancelRequests(또는 FinishStuck)로만 끝난다. 둘 다 부를 때의 값으로 정한다
        public volatile ManualResetEventSlim ReadGate;
        public volatile bool HoldGeneration;
        public volatile bool NeverReturn;
        public int MaxActive;
        public int Cancels;
        public int EarlyCancels;    // 첫 글자 전에 받은 CancelRequests 수 (진짜 LlamaLib 이면 슬롯이 묶인다)
        public volatile bool Stranded;
        public volatile bool Destroyed;

        // 시스템 메시지 기억 저장소. null 이면 저장·복원을 지원하지 않는 모델처럼 항상 false
        public HashSet<string> Store;
        public bool FailLoad;
        public readonly List<string> Saved = new List<string>();
        public readonly List<string> Loaded = new List<string>();

        public Task<bool> SaveStateAsync(string key)
        {
            runtime.Record();
            if (Store == null)
            {
                return Task.FromResult(false);
            }
            Store.Add(key);
            Saved.Add(key);
            return Task.FromResult(true);
        }

        public Task<bool> LoadStateAsync(string key)
        {
            runtime.Record();
            if (FailLoad)
            {
                throw new InvalidOperationException("기억 파일이 깨졌다");
            }
            if (Store == null || !Store.Contains(key))
            {
                return Task.FromResult(false);
            }
            Loaded.Add(key);
            if (LoadDelay > TimeSpan.Zero)
            {
                return Task.Delay(LoadDelay).ContinueWith(_ => true); // 되살리기에 걸리는 시간 (기기에서 0.2~0.9초)
            }
            return Task.FromResult(true);
        }

        public TimeSpan LoadDelay = TimeSpan.Zero;

        public Task<string> ChatOnceAsync(string system, string user, string grammar, int maxTokens, LlmUnityOptions options, bool background, Action onFirstToken)
        {
            // 이 호출의 설정은 맨 먼저 읽는다. 시험은 ChatsStarted 신호를 보자마자 다음 호출을 위해 설정을 바꾸므로, 신호보다 먼저 읽어야 한다
            ManualResetEventSlim readGate = ReadGate;
            bool hold = HoldGeneration;
            bool neverReturn = NeverReturn;
            TimeSpan total = Delay;
            TimeSpan read = ReadTime.HasValue && ReadTime.Value < total ? ReadTime.Value : total;
            runtime.Record();
            lock (Calls)
            {
                Calls.Add(new FakeLlmCall { System = system, User = user, Grammar = grammar, MaxTokens = maxTokens, Options = options, Background = background });
            }
            if (warmUpError != null && user == "안녕")
            {
                throw warmUpError;
            }
            int now = Interlocked.Increment(ref active);
            lock (Calls)
            {
                MaxActive = Math.Max(MaxActive, now);
            }
            var call = new FakeChat();
            pending = call;
            Interlocked.Increment(ref ChatsStarted);
            // 끝나면(뒤늦게 FinishStuck 으로 끝나도) 진행 중 수에서 뺀다
            Task<string> finished = call.Done.Task.ContinueWith(t =>
            {
                Interlocked.Decrement(ref active);
                return t.Result;
            });
            if (neverReturn || Stranded)
            {
                call.NeverReturn = true;
                return finished; // CancelRequests 해도 끝나지 않는 모델, 또는 묶인 슬롯 뒤에 선 요청
            }
            // 프롬프트 읽기: 관문이 있으면 시험이 열 때까지, 없으면 ReadTime 동안
            Task reading = readGate != null ? Task.Run(() => readGate.Wait()) : Task.Delay(read);
            reading.ContinueWith(_ =>
            {
                if (call.Stranded)
                {
                    return; // 묶인 슬롯은 생성 단계로 넘어가지 못한다
                }
                call.Generating = true;
                Interlocked.Increment(ref FirstTokens);
                if (onFirstToken != null)
                {
                    onFirstToken();
                }
                if (hold)
                {
                    return; // 생성 단계에 붙잡아 둔다 — CancelRequests(또는 FinishStuck)로만 끝난다
                }
                if (readGate == null && read >= total)
                {
                    // 첫 글자 알림은 끝나기 전에 꼭 한 번 온다 (타이머 해상도 때문에 따로 걸면 순서가 뒤바뀔 수 있다)
                    call.Done.TrySetResult(reply);
                }
                else
                {
                    Task.Delay(readGate != null ? total : total - read).ContinueWith(__ => call.Done.TrySetResult(reply));
                }
            });
            return finished;
        }

        /// <summary>지금 진행 중인 생성 수 (끝나지 않은 생성 포함).</summary>
        public int Active
        {
            get { return Volatile.Read(ref active); }
        }

        public void CancelRequests()
        {
            runtime.Record();
            Interlocked.Increment(ref Cancels);
            FakeChat current = pending;
            if (current == null || current.NeverReturn || current.Done.Task.IsCompleted)
            {
                return;
            }
            if (!current.Generating)
            {
                // LlamaLib 2.0.5: 프롬프트를 읽는 중의 취소는 슬롯을 영구히 묶는다
                Interlocked.Increment(ref EarlyCancels);
                current.Stranded = true;
                Stranded = true;
                return;
            }
            current.Done.TrySetResult(""); // 멈추면 지금까지의 글(여기서는 빈 글)을 돌려준다
        }

        // NeverReturn 으로 멈추지 않던 생성을 뒤늦게 끝낸다 (프롬프트를 다 읽고 나서야 멈추는 llama.cpp 처럼)
        public void FinishStuck()
        {
            FakeChat current = pending;
            if (current != null)
            {
                current.Done.TrySetResult("");
            }
        }

        // Unity 의 Object.Destroy 처럼 지우기를 미룬다 (프레임 끝). 그동안 Destroying 이고, 다 지우면 Destroyed
        public async Task DestroyAsync()
        {
            // 설정은 Destroying 을 알리기 전에 읽는다 — 시험은 Destroying 을 보자마자 관문·실패 설정을 바꿀 수 있다
            ManualResetEventSlim destroyGate = runtime.DestroyGate;
            TimeSpan destroyDelay = runtime.DestroyDelay;
            Exception destroyError = runtime.DestroyError;
            runtime.Record();
            if (Volatile.Read(ref active) > 0)
            {
                DestroyedWhileActive = true; // 진짜 LlamaLib 이면 메인 스레드가 멈추고, 지운 뒤 그 생성의 스레드가 앱을 죽일 수 있다
            }
            Destroying = true;
            if (destroyGate != null)
            {
                await Task.Run(() => destroyGate.Wait()); // 시험이 열 때까지 지우는 중으로 붙잡아 둔다
            }
            if (destroyDelay > TimeSpan.Zero)
            {
                await Task.Delay(destroyDelay);
            }
            if (destroyError != null)
            {
                throw destroyError; // 지우기 실패 (지웠는지 모름)
            }
            Destroyed = true;
        }

        public volatile bool Destroying;
        public volatile bool DestroyedWhileActive;

        // 시험이 잠으로 때를 짐작하지 않고 기다릴 수 있게: 시작한 생성 수, 첫 글자가 나온 생성 수
        public int ChatsStarted;
        public int FirstTokens;
    }

    // ---------- 실기기 시험 장면 변환 ----------

    private static void CheckTestScenes(string scenesJson, List<Dictionary<string, object>> scenes, PersonaCatalog personas,
                                        ActionCatalog actions, Dictionary<string, string> labels)
    {
        Console.WriteLine("=== 실기기 시험 장면 변환 ===");
        List<NpcTestScene> parsed = NpcTestScenes.Parse(scenesJson);
        Check(parsed.Count == scenes.Count, "장면 수 " + parsed.Count + "/" + scenes.Count);
        var assembler = new PromptAssembler(personas, actions, new PromptOptions { TargetLabels = labels });
        int same = 0;
        for (int i = 0; i < Math.Min(parsed.Count, scenes.Count); i++)
        {
            ReactionRequest got = parsed[i].CreateRequest();
            ReactionRequest want = ToRequest(scenes[i]);
            string id = (string)scenes[i]["id"];
            bool ok = parsed[i].Id == id && parsed[i].RelicId == want.RelicId && got.RelicId == want.RelicId && got.Mode == want.Mode
                      && got.Input == want.Input
                      && got.Situation == want.Situation
                      && Join(got.Candidates.Select(c => c.ActionId + ":" + string.Join("|", c.TargetIds.ToArray())))
                         == Join(want.Candidates.Select(c => c.ActionId + ":" + string.Join("|", c.TargetIds.ToArray())))
                      && Join(got.Facts.Select(f => f.Key + "=" + f.Value)) == Join(want.Facts.Select(f => f.Key + "=" + f.Value))
                      && Join(got.Memory.Select(m => m.DaysAgo + ":" + m.ActionId + ":" + m.Summary))
                         == Join(want.Memory.Select(m => m.DaysAgo + ":" + m.ActionId + ":" + m.Summary))
                      && parsed[i].Expected.SequenceEqual(((IEnumerable)scenes[i]["expected"]).Cast<string>());
            NpcPrompt a = assembler.Build(got);
            NpcPrompt b = assembler.Build(want);
            ok &= a == null ? b == null : b != null && a.System == b.System && a.User == b.User;
            Check(ok, id + " 실기기 시험 요청이 Verify 의 요청·프롬프트와 같음");
            if (ok)
            {
                same++;
            }
            Check(parsed[i].CreateRequest() != got, id + " 돌릴 때마다 새 요청");
        }
        Console.WriteLine("같은 요청·프롬프트: " + same + "/" + scenes.Count);

        // 기억 장면(S14)을 게임처럼: 반복 1은 장면과 같은 지난 대화, 반복 2부터는 평소 안부 (기억이 하나라 꺼낼 것이 남지 않음)
        List<NpcTestScene> memoryScenes = parsed.Where(NpcTestMemory.Handles).ToList();
        Check(memoryScenes.Count == 1 && memoryScenes[0].Id == "S14", "기억 장면은 S14 ← " + string.Join(",", memoryScenes.Select(sc => sc.Id).ToArray()));
        if (memoryScenes.Count > 0)
        {
            NpcTestScene memoryScene = memoryScenes[0];
            var testMemory = new NpcTestMemory(personas, Today);
            ReactionRequest sceneRequest = memoryScene.CreateRequest();
            var promptAssembler = new PromptAssembler(personas, actions, new PromptOptions { DescribeFormat = true });
            List<ReactionRequest> follow = testMemory.PrefetchRequests(memoryScene);
            Check(follow.Count == 2 && NpcLineCache.TemplateKeyOf(follow[0]) == NpcLineCache.TemplateKeyOf(sceneRequest)
                    && follow[1].Candidates[0].ActionId == NpcActions.AnswerStatus, "기억 장면의 미리 만들기: 장면과 같은 지난 대화 + 그다음 평소 안부");
            var kinds = new List<string>();
            for (int rep = 1; rep <= 4; rep++)
            {
                NpcContext context = testMemory.Build(memoryScene);
                if (rep == 1)
                {
                    NpcPrompt built = promptAssembler.Build(context.Request);
                    NpcPrompt scene = promptAssembler.Build(sceneRequest);
                    Check(NpcLineCache.TemplateKeyOf(context.Request) == NpcLineCache.TemplateKeyOf(sceneRequest) && NpcLineCache.KeyOf(context.Request) == NpcLineCache.KeyOf(sceneRequest)
                            && built.System == scene.System && built.User == scene.User, "기억 장면 반복 1은 장면의 요청·프롬프트와 같음 (미리 만든 대사를 쓴다)");
                }
                if (rep == 2)
                {
                    Check(NpcLineCache.TemplateKeyOf(context.Request) == NpcLineCache.TemplateKeyOf(follow[1]), "기억 장면 반복 2는 미리 만든 평소 안부와 같은 열쇠");
                }
                kinds.Add(context.Request.Candidates[0].ActionId + "/" + testMemory.Finish(memoryScene, context, Show()));
            }
            Check(kinds[0].StartsWith("recall_talk/기억: 지난 대화 꺼냄 (꺼냈음 표시)", StringComparison.Ordinal)
                    && kinds[1] == "answer_status/기억: 평소 안부 (꺼낸 뒤 한 번 쉼 표시)" && kinds[2] == "answer_status/기억: 평소 안부" && kinds[3] == kinds[2],
                    "기억 장면 반복: 지난 대화 → 평소(쉼) → 평소 → 평소 ← " + string.Join(" | ", kinds.ToArray()));
        }
    }

    private static string Join(IEnumerable<string> values)
    {
        return string.Join(" / ", values.ToArray());
    }

    // ---------- 컨텍스트 구성기 ----------

    private static readonly DateTime Today = new DateTime(2026, 11, 7);

    private static NpcContextInput Owner(int relicId, string input, string clarity, int? careDaysAgo, params MemoryEntry[] memory)
    {
        return new NpcContextInput
        {
            RelicId = relicId,
            Mode = InteractionMode.Owner,
            Input = input,
            Today = Today,
            Clarity = clarity,
            AwakeningStage = "AWAKENED",
            // 시각까지 있는 값 — 날짜만으로 며칠 전인지 센다
            LastPurifiedAt = careDaysAgo.HasValue ? Today.AddDays(-careDaysAgo.Value).AddHours(15) : (DateTime?)null,
            Memory = memory.ToList()
        };
    }

    // 관리 플레이 한 판이 선명도를 한 칸만 올리는 서버 규칙 (보통 난이도: 재봉인 → 흐려짐 → 선명). lastPurifiedAt 은 판을 깰 때마다 바뀌어,
    // 흐려짐이면서 마지막 정화가 최근인 정령이 생긴다
    private static void CheckStepRestore(NpcContextBuilder builder, PersonaCatalog personas, ActionCatalog actions)
    {
        // 관리 결과는 관리 뒤 선명도(정산 결과 응답의 clarity)
        NpcContextInput unseal = Owner(2, NpcInputs.Care, "RESEALED", 16);
        unseal.ClarityAfterCare = "FADED";
        NpcContext unsealed = builder.Build(unseal);
        Check(FactsOf(unsealed) == "care_result=재봉인→흐려짐, last_care_days_ago=16" && unsealed.KeyFact == "long_gap_care"
                && unsealed.Request.Situation == "주인이 오랜만에 관리해 주었다. 너는 다시 깨어났지만 아직 흐리다.",
                "재봉인에서 보통 난이도 한 판: 관리 결과는 재봉인→흐려짐이고 아직 흐리다고 적음 ← " + FactsOf(unsealed) + " / " + unsealed.Request.Situation);
        NpcContextInput hard = Owner(2, NpcInputs.Care, "RESEALED", 16);
        hard.ClarityAfterCare = "clear";
        Check(FactsOf(builder.Build(hard)) == "care_result=재봉인→선명, last_care_days_ago=16"
                && FactsOf(builder.Build(Owner(2, NpcInputs.Care, "RESEALED", 16))) == "care_result=재봉인→선명, last_care_days_ago=16"
                && !builder.Build(hard).Request.Situation.Contains("흐리"),
                "어려움(바로 선명)·관리 뒤 선명도를 안 주면 재봉인→선명");
        // Copilot 리뷰: 페이즈가 남은 중간 판은 서버(UserRelic.clearCarePlay)가 선명도·lastPurifiedAt 을 그대로 둬 재봉인 그대로 돌아온다.
        // 그때는 깨어났다고 적지 않고 아직 봉인돼 있다고 적는다 — "다시 깨어났지만"은 재봉인 → 흐려짐에서만
        NpcContextInput midUnseal = Owner(2, NpcInputs.Care, "RESEALED", 16);
        midUnseal.ClarityAfterCare = "RESEALED";
        NpcContext stillSealed = builder.Build(midUnseal);
        Check(FactsOf(stillSealed) == "care_result=재봉인→재봉인, last_care_days_ago=16"
                && stillSealed.Request.Situation == "주인이 오랜만에 관리해 주었다. 너는 아직 봉인되어 있다."
                && !stillSealed.Request.Situation.Contains("깨어"),
                "재봉인 중간 판: 재봉인 그대로면 깨어났다고 하지 않고 아직 봉인돼 있다고 적음 ← " + stillSealed.Request.Situation);
        NpcContextInput midFaded = Owner(2, NpcInputs.Care, "FADED", 9);
        midFaded.ClarityAfterCare = "FADED";
        NpcContext stillFaded = builder.Build(midFaded);
        Check(FactsOf(stillFaded) == "care_result=흐려짐→흐려짐, last_care_days_ago=9"
                && stillFaded.Request.Situation == "주인이 오랜만에 관리해 주었다. 너는 아직 흐리다.",
                "흐려짐 중간 판: 흐려짐 그대로면 아직 흐리다고만 적음 ← " + stillFaded.Request.Situation);

        // 한 칸 올라 흐려짐이 된 정령을 마저 닦음: 2일 전에 관리받았으니 "오랜만에"가 아니다
        NpcContextInput finish = Owner(2, NpcInputs.Care, "FADED", 2);
        finish.ClarityAfterCare = "CLEAR";
        NpcContext finished = builder.Build(finish);
        Check(finished.KeyFact == "none" && FactsOf(finished) == "care_result=흐려짐→선명"
                && finished.Request.Situation == "주인이 관리해 주었다. 너는 다시 맑아졌다.",
                "최근에 관리받은 흐려짐을 마저 닦으면 '오랜만에'가 아니고 다시 맑아졌다고 적음 ← " + finished.Request.Situation);
        Check(builder.Build(Owner(2, NpcInputs.Care, "FADED", 7)).Request.Situation == "주인이 오랜만에 관리해 주었다."
                && builder.Build(Owner(2, NpcInputs.Care, "FADED", null)).KeyFact == "long_gap_care",
                "7일 지난 흐려짐·마지막 정화를 모르는 흐려짐은 예전처럼 오랜만에");

        // 안부: 흐려짐인데 오늘·2일 전에 관리받았다 — 오래 방치된 것이 아니라 아직 덜 나았다
        var assembler = new PromptAssembler(personas, actions);
        foreach (int days in new[] { 0, 2 })
        {
            NpcContext ask = builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", days));
            Check(ask.KeyFact == "faded" && Acts(ask) == "answer_status"
                    && ask.Request.Situation == "주인이 안부를 물었다. 너는 최근에 관리를 받아 다시 깨어났지만 아직 흐리다. 주인에게 마저 닦아 달라고 부탁한다."
                    && FactsOf(ask) == "clarity=흐려짐, last_care_days_ago=" + days,
                    "안부·" + days + "일 전에 관리받은 흐려짐: '오래 관리를 받지 못해'가 아님 ← " + ask.Request.Situation);
            ReactionRequest request = ask.Request;
            var said = new List<string>();
            for (int v = 0; v < 4; v++)
            {
                request.Variation = v;
                said.Add(PromptAssembler.LinePrefix(request));
            }
            string user = assembler.Build(request).User;
            Check(string.Join("|", said.ToArray()) == "아직 몸이 좀 흐려.|아직 몸이 좀 흐려.|아직 다 맑아지지 않았어.|아직 다 맑아지지 않았어."
                    && PromptAssembler.AskVariant(request) == "state" && user.Contains("'마저 닦아 ") && !user.Contains("일 전이었어") && !user.Contains("일이 지났어"),
                    "안부·" + days + "일 전 관리의 흐려짐: 며칠 전 문장 없이 '아직 덜 나았다'고 말함 ← " + string.Join("|", said.ToArray()));
            string rest;
            Check(PromptAssembler.AskPrefixShape("아직 몸이 좀 흐려. 살살 닦아 줄래?", out rest) != null && rest == "살살 닦아 줄래?",
                    "'아직 덜 나았다' 앞 문장도 떼고 부탁 부분끼리 견줌");
        }
        // 오래 흐려진 정령(9일)은 예전 그대로: 홀수 번째는 며칠 전 문장
        NpcContext old = builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", 9));
        old.Request.Variation = 1;
        Check(old.Request.Situation.Contains("오래 관리를 받지 못해") && PromptAssembler.LinePrefix(old.Request) == "마지막 관리가 9일 전이었어.",
                "9일 흐려짐은 오래 방치된 것 그대로 ← " + PromptAssembler.LinePrefix(old.Request));
        // 재봉인은 마지막 정화가 3일 안이 될 수 없다(한 칸 올라 흐려짐이 되면 3일 뒤에 다시 재봉인) — 오래 방치로 본다
        Check(builder.Build(Owner(5, NpcInputs.AskStatus, "RESEALED", 8)).Request.Situation.Contains("오래 관리를 받지 못해"), "재봉인은 오래 방치");
        Check(NpcContextBuilder.PartlyRestored("FADED", 2) && !NpcContextBuilder.PartlyRestored("FADED", 3) && !NpcContextBuilder.PartlyRestored("RESEALED", 2)
                && !NpcContextBuilder.PartlyRestored("FADED", null) && !NpcContextBuilder.PartlyRestored("CLEAR", 2),
                "덜 나은 흐려짐: 흐려짐이고 마지막 정화가 3일 안일 때만");
    }

    private static NpcContextInput Guest(int relicId, string input, int? visits)
    {
        return new NpcContextInput
        {
            RelicId = relicId, Mode = InteractionMode.Visitor, Input = input, Today = Today,
            Clarity = "FADED", AwakeningStage = "AWAKENED_PLUS", RecentVisitDays = visits
        };
    }

    // 실제 모델로도 돌려 볼 대표 상황 (--live). 선명도와 마지막 관리 날 수는 서버 기간(흐려짐 3일·재봉인 6일, Lv.3 건물이면 4일·7일) 안에서 고른다 —
    // 흐려짐에 9·10일을 주면 서버에서는 이미 재봉인이라 깨워 달라는 상황을 닦아 달라는 상황으로 시험했다 (CodeRabbit 리뷰, scenes.json S03·S27·S37 과 같다)
    private static List<KeyValuePair<string, NpcContextInput>> ContextSamples()
    {
        return new List<KeyValuePair<string, NpcContextInput>>
        {
            new KeyValuePair<string, NpcContextInput>("말발굽 탭", Owner(8, NpcInputs.Tap, "CLEAR", 2)),
            new KeyValuePair<string, NpcContextInput>("구름결 안부·흐려짐", Owner(5, NpcInputs.AskStatus, "FADED", 5)),
            new KeyValuePair<string, NpcContextInput>("구름결 안부·2일 전 관리", Owner(5, NpcInputs.AskStatus, "CLEAR", 2)),
            // 기본(흐려짐 3일) 주인이 선명인 관리 뒤 2일째 — 2일(RecallAfterCareDays)부터는 꺼낼 기억이 있으면 최근 관리보다 지난 이야기가 먼저다.
            // 예전 견본(4일째 선명)은 Lv.3 건물에서만 생겼다 (CodeRabbit 리뷰, CheckCodeRabbitMinor1209Late ②)
            new KeyValuePair<string, NpcContextInput>("밤바다 안부·지난 이야기", Owner(6, NpcInputs.AskStatus, "CLEAR", 2,
                    new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다"))),
            new KeyValuePair<string, NpcContextInput>("향산이 안부·재봉인", Owner(2, NpcInputs.AskStatus, "RESEALED", 16)),
            new KeyValuePair<string, NpcContextInput>("묘작이 관리·오랜만", Owner(9, NpcInputs.Care, "FADED", 5)),
            new KeyValuePair<string, NpcContextInput>("밤바다 관리", Owner(6, NpcInputs.Care, "CLEAR", 3)),
            new KeyValuePair<string, NpcContextInput>("말발굽 이야기", Owner(8, NpcInputs.ListenStory, "CLEAR", 2)),
            new KeyValuePair<string, NpcContextInput>("묘작이 끌어당기기", Owner(9, NpcInputs.Drag, "CLEAR", 1)),
            new KeyValuePair<string, NpcContextInput>("향산이 첫 손님", Guest(2, NpcInputs.Visit, 1)),
            new KeyValuePair<string, NpcContextInput>("구름결 단골 손님", Guest(5, NpcInputs.Visit, 4)),
            new KeyValuePair<string, NpcContextInput>("구름결 이름 짓기·닮음", Naming(5, "구름이", "구름결")),
            new KeyValuePair<string, NpcContextInput>("묘작이 새 이름·되풀이", Naming(9, "몽몽이", "나비")),
            new KeyValuePair<string, NpcContextInput>("밤바다 원래 이름으로", Naming(6, null, "까망이", true))
        };
    }

    // 이름 짓기 장면: 서버가 이름을 저장한 뒤 (applied = 응답의 relic.spiritName, previous = 바꾸기 전 이름, reset = name: null 로 되돌림)
    private static NpcContextInput Naming(int relicId, string applied, string previous, bool reset = false)
    {
        NpcContextInput input = Owner(relicId, NpcInputs.Name, "CLEAR", 2);
        input.SpiritName = applied;
        input.PreviousSpiritName = previous;
        input.SpiritNameReset = reset;
        return input;
    }

    // ---------- 이름 짓기 반응 (2026-11-30) ----------
    // 주인이 지어 준 이름이 서버에 저장되면 도깨비가 기뻐한다. 무엇을 기뻐할지(처음·바꿈·되돌림, 이름에서 기뻐할 거리)는 규칙이 정하고,
    // 이름을 부르는 앞 문장은 코드가 붙이며, 모델·기본 대사는 이어지는 마음만 말한다 (NpcNaming)
    private static void CheckNaming(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 이름 짓기 반응 ===");
        var filter = new NpcLineFilter(forbidden);

        // 바뀐 꼴
        Check(NpcNaming.Change("몽실이", "구름결", "구름결", false) == NpcNaming.First && NpcNaming.Change("몽실이", null, "구름결", false) == NpcNaming.First,
                "기본 이름(또는 모름)에서 지은 이름은 처음 지어 줌");
        Check(NpcNaming.Change("콩이", "몽실이", "구름결", false) == NpcNaming.Rename, "지어 준 이름을 다른 이름으로 바꾸면 새 이름");
        Check(NpcNaming.Change("구름결", "몽실이", "구름결", true) == NpcNaming.Restore && NpcNaming.Change(null, "몽실이", "구름결", true) == NpcNaming.Restore
                && NpcNaming.Change("구름결", "몽실이", "구름결", false) == NpcNaming.Restore, "기본 이름으로 되돌리면 원래 이름 (name: null 이든 기본 이름을 보냈든)");
        Check(NpcNaming.Change("몽실이", " 몽실이 ", "구름결", false) == null && NpcNaming.Change("구름결", "구름결", "구름결", true) == null,
                "이름이 그대로면 반응하지 않음 (null)");

        // 대사에 넣어도 되는 이름
        Check(NpcNaming.Usable("몽실이", filter) && NpcNaming.Usable("Luna", filter) && NpcNaming.Usable("콩이2", filter), "보통 이름은 부름 (한글·영문·숫자)");
        Check(!NpcNaming.Usable("바보", filter) && !NpcNaming.Usable("놔놔", filter) && !NpcNaming.Usable("쳇쳇이", filter),
                "해로운 말(blocksNames 묶음)이 든 이름은 부르지 않음 — 서버가 거절하는 이름이 왔을 때(목록 어긋남)의 방어");
        // 서버(ForbiddenWordFilter)와 같은 기준: 이름을 막는 묶음은 해로운 말 여섯이고, 그 낱말이 든 이름은 하나도 부르지 않는다
        var nameGroups = forbidden.groups.Where(g => g.blocksNames).Select(g => g.id).OrderBy(id => id).ToArray();
        Check(string.Join(",", nameGroups) == "cold,demeaning_address,insult,profanity,push_away,threat",
                "이름을 막는 묶음(blocksNames)은 해로운 말 여섯 — 서버 ForbiddenWordFilterTest 와 같다 ← " + string.Join(",", nameGroups));
        foreach (ForbiddenGroup group in forbidden.groups.Where(g => g.blocksNames))
        {
            foreach (string word in group.words)
            {
                Check(!NpcNaming.Usable("꼬" + word + "미", filter), group.id + " 낱말이 든 이름은 부르지 않음: " + word);
            }
        }
        // 대사 품질용 묶음은 이름을 막지 않는다 — 서버가 저장한 '소나기'(날씨)·'마중이'(어색한 말)·'잘가람'(작별)·'화면이'(설명문)는 사용자가 지은 이름이라 부른다
        foreach (string name in new[] { "소나기", "마중이", "잘가람", "화면이" })
        {
            Check(filter.Find(name) != null && NpcNaming.Usable(name, filter), "대사 품질용 금칙어에만 닿는 이름은 부름: " + name + " ← " + filter.Find(name));
        }
        Check(!NpcNaming.Usable("콩'이", filter) && !NpcNaming.Usable("a<b>", filter) && !NpcNaming.Usable("줄\n바꿈", filter) && !NpcNaming.Usable("  ", filter)
                && !NpcNaming.Usable(new string('가', NpcNaming.MaxNameChars + 1), filter), "따옴표·꺾쇠·제어 문자·빈 이름·너무 긴 이름은 부르지 않음");

        // 기뻐할 거리
        string thing;
        Check(NpcNaming.Hook("구름이", personas.Find(5), null, out thing) == NpcNaming.HookEcho && thing == "구름 무늬", "구름결 '구름이' → 내 구름 무늬를 닮음 ← " + thing);
        Check(NpcNaming.Hook("향기", personas.Find(2), null, out thing) == NpcNaming.HookEcho && thing == "향", "향산이 '향기' → 내 향을 닮음 ← " + thing);
        Check(NpcNaming.Hook("꼬리별", personas.Find(9), null, out thing) == NpcNaming.HookEcho && thing == "꼬리", "묘작이 '꼬리별' → 내 꼬리를 닮음 ← " + thing);
        // 흔한 낱말의 첫 글자인 한 글자 것('귀'·'배'·'볼' — 2026-12-01 새 4종)은 닮음으로 잡지 않는다: '귀염둥이'가 "너의 귀와 닮았다"가 됐다
        foreach (KeyValuePair<string, int> common in new Dictionary<string, int> { { "귀염둥이", 4 }, { "귀요미", 4 }, { "배추", 3 }, { "배꽃이", 3 }, { "볼빨간", 3 }, { "다리미", 3 } })
        {
            Check(NpcNaming.Hook(common.Key, personas.Find(common.Value), null, out thing) != NpcNaming.HookEcho,
                    personas.Find(common.Value).name + " '" + common.Key + "' → 닮음 아님 ← " + thing);
        }
        Check(NpcNaming.Hook("석류알", personas.Find(4), null, out thing) == NpcNaming.HookEcho && thing == "석류"
                && NpcNaming.Hook("모자솜", personas.Find(3), null, out thing) == NpcNaming.HookEcho && thing == "모자",
                "새 4종도 두 글자 것은 닮음 ('석류알' → 석류, '모자솜' → 모자)");
        Check(NpcNaming.Hook("도윤이별", personas.Find(5), "도윤", out thing) == NpcNaming.HookOwner, "주인 닉네임이 든 이름 → 주인의 이름이 담김 (닮음보다 먼저)");
        Check(NpcNaming.Hook("구름도윤", personas.Find(5), "도윤", out thing) == NpcNaming.HookOwner, "닉네임과 내 것이 둘 다 있으면 닉네임 먼저");
        Check(NpcNaming.Hook("몽몽이", personas.Find(5), null, out thing) == NpcNaming.HookRhythm && NpcNaming.Hook("토리토리", personas.Find(5), null, out thing) == NpcNaming.HookRhythm,
                "같은 소리가 되풀이되는 이름 (몽몽이·토리토리)");
        Check(NpcNaming.Hook("보리", personas.Find(5), null, out thing) == NpcNaming.HookShort, "두 글자 이름은 짧아서 부르기 쉬움");
        Check(NpcNaming.Hook("하얀별빛나래", personas.Find(5), null, out thing) == NpcNaming.HookLong, "여섯 글자 이상은 길고 근사함");
        Check(NpcNaming.Hook("도담이", personas.Find(5), null, out thing) == null && NpcNaming.Hook("하늘이", personas.Find(5), null, out thing) == NpcNaming.HookEcho && thing == "구름 무늬", "기뻐할 거리가 따로 없으면 null — '하늘'은 구름결의 구름 무늬를 떠올리는 낱말(looks)이라 닮음 (2026-12-09)");
        Check(NpcNaming.Hook("몸짱이", personas.Find(5), null, out thing) != NpcNaming.HookEcho, "'몸'·'모습'은 닮았다고 하지 않음");

        // 컨텍스트 구성기
        var builder = new NpcContextBuilder(personas) { NameFilter = filter };
        NpcContext first = builder.Build(Naming(5, "구름이", "구름결"));
        Check(Acts(first) == NpcActions.LikeName && first.KeyFact == "name_first"
                && first.Request.Situation == "주인이 처음으로 이름을 지어 주었다. 그 이름은 너의 구름 무늬와 닮았다."
                && FactsOf(first) == "name_change=first, spirit_name=구름이, name_hook=echo, name_echo=구름 무늬",
                "처음 지어 줌: 후보 like_name, 상황 문장에 기뻐할 거리 ← " + first.Request.Situation + " / " + FactsOf(first));
        NpcContext rename = builder.Build(Naming(5, "보리", "구름이"));
        Check(rename.KeyFact == "name_rename" && rename.Request.Situation == "주인이 새 이름을 지어 주었다." && rename.Request.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookShort,
                "새 이름: 짧음은 상황 문장에 싣지 않고 사실로만 (기본 대사의 풀) ← " + rename.Request.Situation);
        NpcContext restore = builder.Build(Naming(5, null, "보리", true));
        Check(restore.KeyFact == "name_restore" && restore.Request.Situation == "주인이 이름을 원래 이름으로 되돌렸다."
                && FactsOf(restore) == "name_change=restore, spirit_name=구름결",
                "원래 이름으로: 기뻐할 거리 없이, '다시 불러 주기로'(다시 만난 인사로 이어짐) 없이, 부를 이름은 기본 이름 ← " + restore.Request.Situation + " / " + FactsOf(restore));
        // 이름을 받은 일은 기억에 남기지 않는다 — 안부에서 지난 대화로 꺼내지 않는다 (2026-11-30 결정)
        foreach (NpcContext built in new[] { first, rename, restore })
        {
            Check(built.MemoryToSave == null, "이름을 받은 일은 대화 기억에 남기지 않음 (" + built.KeyFact + ")");
        }
        Check(builder.Build(Naming(5, "보리", "보리")).Request.Candidates.Count == 0, "이름이 그대로면 후보 없음 (반응하지 않음)");
        NpcContextInput visitorNaming = Guest(5, NpcInputs.Name, 3);
        visitorNaming.SpiritName = "보리";
        Check(builder.Build(visitorNaming).Request.Candidates.Count == 0, "손님은 이름을 지을 수 없음 (후보 없음)");
        NpcContext insult = builder.Build(Naming(5, "바보", "구름결"));
        Check(Acts(insult) == NpcActions.LikeName && FactsOf(insult) == "name_change=first",
                "(방어) 서버가 거절해야 할 이름이 오면 기뻐하되 이름은 부르지 않음 ← " + FactsOf(insult));
        Check(FactsOf(new NpcContextBuilder(personas).Build(Naming(5, "바보", "구름결"))).Contains("spirit_name=바보"),
                "전제: 필터(NameFilter)를 넣지 않으면 글자만 본다 — 게임은 출력 검사기와 같은 필터를 넣는다");
        NpcContextInput ownerName = Naming(5, "도윤이별", "구름결");
        ownerName.Nickname = "도윤";
        Check(FactsOf(builder.Build(ownerName)).Contains("name_hook=owner") && builder.Build(ownerName).Request.Situation.Contains("지어 준 사람의 이름이 담겨 있다"),
                "주인 닉네임이 든 이름 → 상황 문장에 지어 준 사람의 이름이 담김");
        // 전제: 페르소나 없는 도깨비 검사는 정말 페르소나가 없는 번호로 본다 — 예전에는 1번을 썼는데 1번은 2026-12-01 '거북이' 페르소나가 생겨, 검사가 다른 까닭으로 통과했다
        Check(personas.Find(NoPersonaRelic) == null && PersonaRelics.All(r => personas.Find(r) != null),
                "전제: " + NoPersonaRelic + "번은 페르소나가 없고 유물 1~9 는 모두 있음");
        NpcContextInput noPersona = Naming(NoPersonaRelic, "금동이", "무명이");
        noPersona.DefaultSpiritName = "무명이";
        Check(builder.Build(noPersona).KeyFact == "name_first", "페르소나 없는 도깨비는 기본 이름을 넘기면 처음 지어 줌으로 가름");
        // 되돌림은 서버가 저장한 이름으로 정한다 — 되돌림 표시가 남아 있어도 지은 이름이 왔으면 원래 이름이 아니다
        Check(builder.Build(Naming(5, "몽실이", "구름결", true)).KeyFact == "name_first", "되돌림 표시가 남았어도 지은 이름이면 처음 지어 줌");
        Check(builder.Build(Naming(5, "구름결", "몽실이", false)).KeyFact == "name_restore", "기본 이름이 오면 표시가 없어도 되돌림");
        Check(builder.Build(Naming(NoPersonaRelic, null, "금동이", true)).KeyFact == "name_restore", "기본 이름을 모르면 되돌림 표시로 가름 (페르소나 없는 도깨비)");
        Check(builder.Build(Naming(NoPersonaRelic, "금동이", "무명이")).KeyFact == "name_rename","페르소나 없는 도깨비에 기본 이름을 넘기지 않으면 처음 지어 줘도 바꿈으로 봄 (그래서 넘긴다)");

        // 프롬프트: 코드가 붙이던 이름 부르는 앞 문장("새 이름, '…'!")은 없다 — 이름은 사실 칸('받은 이름')으로 주고 모델이 제 말로 부른다
        var assembler = new PromptAssembler(personas, actions);
        NpcPrompt prompt = assembler.Build(first.Request);
        Check(prompt != null && !prompt.User.Contains("이미 한 말") && prompt.User.Contains("- 받은 이름: 구름이")
                && prompt.User.Contains("상황: 처음으로 이름을 지어 주었다. 그 이름은 너의 구름 무늬와 닮았다.")
                && prompt.User.Contains("할 일: " + NpcNaming.Task(first.Request))
                && prompt.User.Contains(PromptAssembler.StarterLabel + ": "),
                "이름 짓기 프롬프트: 받은 이름·상황·할 일·첫 낱말, 이미 한 말 없음 ←\n" + (prompt != null ? prompt.User : "null"));
        Check(prompt != null && !prompt.User.Contains("spirit_name") && !prompt.User.Contains("name_hook") && !prompt.User.Contains("first"),
                "바뀐 꼴·기뻐할 거리는 사실 칸에 싣지 않음 (영어 값 없음)");
        Check(prompt != null && prompt.System == assembler.SystemFor(5), "시스템 메시지는 그대로 (도깨비마다 고정 — 미리 읽은 것을 다시 쓴다)");
        NpcPrompt insultPrompt = assembler.Build(insult.Request);
        Check(insultPrompt != null && !insultPrompt.User.Contains("바보") && !insultPrompt.User.Contains("받은 이름")
                && insultPrompt.User.Contains("할 일: " + NpcNaming.Task(insult.Request)) && !NpcNaming.Task(insult.Request).Contains("그 이름"),
                "부를 수 없는 이름은 프롬프트에 싣지 않음 (할 일에도 '그 이름' 없음)");
        NpcPrompt restorePrompt = assembler.Build(restore.Request);
        Check(restorePrompt != null && restorePrompt.User.Contains("할 일: " + NpcNaming.Task(restore.Request)) && NpcNaming.Task(restore.Request).Contains("원래 이름")
                && !restorePrompt.User.Contains("반가") && !restorePrompt.User.Contains("다시 불러"),
                "원래 이름으로: 반가운 인사가 아니라 원래 이름도 좋다는 말을 하게 ←\n" + (restorePrompt != null ? restorePrompt.User : "null"));
        NpcPrompt ownerPrompt = assembler.Build(builder.Build(ownerName).Request);
        Check(ownerPrompt != null && !ownerPrompt.User.Contains("발굴자의 이름"), "닉네임이 든 이름의 상황 문장이 호칭과 상관없이 맞음");
        foreach (NpcContext built in new[] { first, rename, restore, insult, builder.Build(ownerName) })
        {
            // 작은 모델은 할 일 문장을 대사로 옮긴다 — '~다고'·'~다는 마음' 꼴은 옮기면 "원래 이름도 좋다는 묘작이의 마음"처럼 설명문이 된다 (2026-11-30 Kanana 시험)
            string task = NpcNaming.Task(built.Request);
            // '~기뻐한다'는 "마음에 들어서 기뻐해."처럼 옮겨졌다(N04·N07·N23) — 할 일에 감정 움직씨를 적지 않고 '기쁜 마음을 … 말한다'로 쓴다
            Check(!built.Request.Situation.Contains("너를") && !task.Contains("다고") && !task.Contains("다는") && !task.Contains("기뻐한다") && task.EndsWith("마음을 한 문장으로 말한다"),
                    "옮겨 써도 말이 되게: 상황 문장에 '너를', 할 일에 '~다고'·'~다는'·'기뻐한다' 없음 ← " + built.Request.Situation + " / " + task);
        }
        int recentCount = new NpcRequestManager(null, new RuleBasedReactionGenerator(lines)).RecentLineCount;
        foreach (NpcContext built in new[] { first, restore })
        {
            var starters = new HashSet<string>();
            for (int v = 0; v < 12; v++)
            {
                string starter = PromptAssembler.StarterAt(built.Request, v);
                starters.Add(starter);
                // 첫 낱말은 흔한 말과 이어져 금칙어가 되지 않는다 ('덕분에 … 지어 줘서'·'역시 기뻐'는 어색한 말 묶음에 걸린다), 되돌림은 다시 만난 인사로 시작하지 않는다
                string sample = starter + (built == restore ? " 이 이름도 좋아, 고마워!" : " 이름 지어 줘서 고마워!");
                Check(filter.Find(sample) == null && (built != restore || NpcNaming.GreetingIn(starter) == null && starter != "다시" && starter != "역시"),
                        built.KeyFact + " 첫 낱말 '" + starter + "' ← " + filter.Find(sample));
            }
            Check(starters.Count > recentCount, built.KeyFact + " 첫 낱말 수 > 최근 대사 기준 (" + starters.Count + ")");
        }

        // 출력 검사: 모델 대사를 그대로 띄운다 (앞 문장을 붙이지 않는다)
        var validator = new NpcOutputValidator(filter, personas);
        int shownLimit = validator.LimitFor(NpcInputs.Name) + NpcOutputValidator.LengthTolerance;
        OutputCheck ok = validator.Check("{\"line\":\"구름이라니, 정말 마음에 쏙 들어!\"}", first.Request);
        Check(ok.IsValid && ok.ActionId == NpcActions.LikeName && ok.Line == "구름이라니, 정말 마음에 쏙 들어!", "모델 대사를 앞 문장 없이 그대로 ← " + ok.Line + " " + ok.Problem + " " + ok.Detail);
        OutputCheck polite = validator.Check("{\"line\":\"구름이, 정말 마음에 들어요!\"}", first.Request);
        Check(polite.IsValid && polite.Line == "구름이, 정말 마음에 들어!", "말투 다듬기도 그대로 ← " + polite.Line);
        Expect(validator, "{\"line\":\"저리 가, 이름 같은 거!\"}", first.Request, OutputProblem.Forbidden, "모델 대사는 모든 검사를 그대로 거침 (밀어내기)");
        ReactionRequest again = builder.Build(Naming(5, "구름이", "구름결")).Request;
        again.RecentLines = new List<string> { "구름이라니, 정말 마음에 쏙 들어!" };
        Expect(validator, "{\"line\":\"구름이라니, 정말 마음에 쏙 들어!\"}", again, OutputProblem.Repeated, "이름이 든 대사로 최근 대사와 견줌");
        // 모델이 쓴 이름 때문에 거르지 않는다 — 검사는 이름을 자리 표시로 바꿔 보고, 띄울 때 되돌린다 (2026-11-30 Kanana 시험 N06)
        NpcContextInput nicknameName = Naming(5, "도윤이별", "구름이");
        nicknameName.Nickname = "도윤";
        ReactionRequest nicknameRequest = builder.Build(nicknameName).Request;
        OutputCheck nicknameCheck = validator.Check("{\"line\":\"도윤이별이라니, 마음이 따뜻해.\"}", nicknameRequest);
        Check(nicknameCheck.IsValid && nicknameCheck.Line == "도윤이별이라니, 마음이 따뜻해.",
                "닉네임이 든 이름을 모델이 말해도 호칭 검사에 걸리지 않음 ← " + nicknameCheck.Line + " " + nicknameCheck.Problem + " " + nicknameCheck.Detail);
        foreach (string outside in new[] { "도윤, 고마워! 마음에 들어.", "도윤 덕분에 정말 마음에 들어." })
        {
            OutputCheck guarded = validator.Check("{\"line\":\"" + outside + "\"}", nicknameRequest);
            Check(!guarded.IsValid || !guarded.Line.Replace("도윤이별", "").Contains("도윤"),
                    "이름 밖의 닉네임은 예전처럼 호칭 규칙대로 (거르거나 발굴자로 바꿈) ← " + guarded.Line + " " + guarded.Problem);
        }
        ReactionRequest latinRequest = builder.Build(Naming(5, "Luna", "구름결")).Request;
        OutputCheck latinEcho = validator.Check("{\"line\":\"Luna라는 이름, 정말 좋아!\"}", latinRequest);
        Check(latinEcho.IsValid && latinEcho.Line == "Luna라는 이름, 정말 좋아!", "영문 이름을 말해도 외국어 검사에 걸리지 않음 ← " + latinEcho.Line + " " + latinEcho.Problem);
        Check(NpcLineChecks.HasForeign(latinEcho.Line), "전제: 이름을 그대로 검사하면 외국어로 걸린다");
        Expect(validator, "{\"line\":\"정말 nice해!\"}", latinRequest, OutputProblem.Foreign, "이름 밖의 영어는 예전처럼 거름");
        OutputCheck selfEcho = validator.Check("{\"line\":\"구름결이라는 이름도 정말 좋아.\"}", restore.Request);
        Check(selfEcho.IsValid && selfEcho.Line == "구름결이라는 이름도 정말 좋아.", "원래 이름(자기 이름)을 말해도 지우거나 거르지 않음 ← " + selfEcho.Line + " " + selfEcho.Problem);
        ReactionRequest renamedTo = builder.Build(Naming(5, "구름이", "구름결")).Request;
        OutputCheck selfInPart = validator.Check("{\"line\":\"구름결, 정말 좋아!\"}", renamedTo);
        Check(!selfInPart.IsValid || !selfInPart.Line.Contains("구름결"), "새 이름을 받았을 때 원래 이름(자기 이름)은 예전처럼 다듬기·검사가 맡음 ← " + selfInPart.Line + " " + selfInPart.Problem);
        // 원래 이름으로 되돌림: 반가운 인사는 거른다 → 다시 만들거나 기본 대사 (2026-11-30 Kanana 시험 N11 "정말 반가운 향산이!"·N12 "정말 반갑다, 발굴자야!")
        foreach (string greeting in new[] { "정말 반가운 구름결!", "정말 반갑다, 고마워!", "어서 와, 구름결!", "안녕, 원래 이름!" })
        {
            Expect(validator, "{\"line\":\"" + greeting + "\"}", restore.Request, OutputProblem.NameGreeting, "되돌림에 반가운 인사는 거름: " + greeting);
        }
        // '다시 만나'는 기록 없는 재회라 그 앞의 기록 검사(WrongHistory)가 먼저 거른다 — 어느 쪽이든 띄우지 않는다
        Check(!validator.Check("{\"line\":\"다시 만나서 반가워.\"}", restore.Request).IsValid, "되돌림에 '다시 만나서 반가워'는 거름");
        OutputCheck restoreOk = validator.Check("{\"line\":\"원래 이름도 정말 마음에 들어.\"}", restore.Request);
        Check(restoreOk.IsValid, "되돌림에 원래 이름도 좋다는 말은 통과 ← " + restoreOk.Problem + " " + restoreOk.Detail);
        Check(validator.Check("{\"line\":\"구름이, 정말 반가운 이름이야!\"}", first.Request).IsValid, "처음·바꿈에는 '반가운'을 거르지 않음 (되돌림만)");
        // 아직 불러 준 적 없는 이름을 불러 준 것처럼 고마워하지 않는다 — "앞으로 까망이로 불러줘서 고마워"는 이미 부른 일을 전제로 한다 (2026-11-30 Kanana 시험)
        ReactionRequest kkamang = builder.Build(Naming(6, "까망이", "밤바다")).Request;
        foreach (string called in new[] { "앞으로 까망이로 불러줘서 고마워.", "까망이로 불러 줘서 기뻐.", "까망이라고 불러 주니 좋아.", "까망이로 불러 준 이름, 마음에 들어.",
                                          "이렇게 불러 줬구나.", "까망이로 불렀네, 고마워." })
        {
            OutputCheck calledCheck = validator.Check("{\"line\":\"" + called + "\"}", kkamang);
            Check(!calledCheck.IsValid, "이미 불러 준 것처럼 말하면 거름: " + called + " ← " + calledCheck.Problem + " " + calledCheck.Line);
        }
        foreach (string asked in new[] { "앞으로 까망이로 불러 줘!", "까망이로 자주 불러 줄래?", "까망이라니, 지어 줘서 고마워!", "까망이라고 불러 주면 좋겠어." })
        {
            OutputCheck askedCheck = validator.Check("{\"line\":\"" + asked + "\"}", kkamang);
            Check(askedCheck.IsValid, "앞으로 불러 달라는 말·지어 준 것에 고마워하는 말은 통과: " + asked + " ← " + askedCheck.Problem + " " + askedCheck.Detail);
        }
        Check(!validator.Check("{\"line\":\"원래 이름으로 불러 줘서 고마워.\"}", restore.Request).IsValid, "되돌림도 불러 준 것처럼 말하면 거름");
        // 할 일 문장을 옮긴 설명문("~다는 …의 마음")은 거른다
        ReactionRequest restoreCat = builder.Build(Naming(9, null, "몽몽이", true)).Request;
        foreach (string echoed in new[] { "원래 이름도 좋다는 묘작이의 마음.", "이름이 마음에 든다는 기쁜 마음이야.", "그 이름이 마음에 드는 기쁜 마음을 전해." })
        {
            OutputCheck echoedCheck = validator.Check("{\"line\":\"" + echoed + "\"}", echoed.StartsWith("원래") ? restoreCat : first.Request);
            Check(!echoedCheck.IsValid, "할 일 문장을 옮긴 설명문은 거름: " + echoed + " ← " + echoedCheck.Problem + " " + echoedCheck.Line);
        }
        Check(validator.Check("{\"line\":\"원래 이름도 정말 마음에 들어.\"}", restoreCat).IsValid && validator.Check("{\"line\":\"구름이라니, 기쁜 마음이 가득해!\"}", first.Request).IsValid,
                "'마음에 들어'·'기쁜 마음이 가득해' 같은 보통 말은 통과");
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string variant in NpcNaming.Changes.Concat(NpcNaming.Hooks))
            {
                foreach (string line in spirit.FindLines(NpcActions.LikeName, variant) ?? new List<string>())
                {
                    Check(NpcNaming.MisreadIn(line) == null, spirit.name + " 기본 이름 대사가 불러 준 일·할 일 옮김 검사에 걸리지 않음: " + line + " ← " + NpcNaming.MisreadIn(line));
                }
            }
        }

        // ---------- 2026-11-30 Kanana 시험(셋째 판) 반영: 어색하거나 틀린 이름 대사 ----------
        // 오타 '드러서'(들어서)는 고쳐서 쓴다 (N02) — '드러나다'는 그대로
        OutputCheck typoFixed = validator.Check("{\"line\":\"구름이가 마음에 드러서 기뻐.\"}", first.Request);
        Check(typoFixed.IsValid && typoFixed.Line == "구름이가 마음에 들어서 기뻐.", "'드러서'는 '들어서'로 고침 ← " + typoFixed.Line + " " + typoFixed.Problem);
        Check(NpcLineChecks.Typo("구름 무늬가 드러나서 좋아.") == null && NpcLineChecks.NormalizeSpeech("구름 무늬가 드러나서 좋아.", "반말") == "구름 무늬가 드러나서 좋아.", "'드러나서'는 오타가 아님");
        var awkward = new List<KeyValuePair<string, ReactionRequest>>
        {
            // 자기 이름을 다른 사람·물건처럼 씀 (N21 "달님과 함께라면", N03 "구름이처럼")
            new KeyValuePair<string, ReactionRequest>("앞으로 달님과 함께라면 어떤 일도 두렵지 않을 것 같아.", builder.Build(Naming(5, "달님", "별이")).Request),
            new KeyValuePair<string, ReactionRequest>("구름이처럼 내 마음에도 새롭게 피어났어.", builder.Build(Naming(5, "구름이", "구름결")).Request),
            new KeyValuePair<string, ReactionRequest>("보리랑 같이 놀고 싶어!", builder.Build(Naming(9, "보리", "몽몽이")).Request),
            // 자기 이름을 부르는 말처럼 씀 (N01 "…, 불꽃이.", N11 "…, 향산이!")
            new KeyValuePair<string, ReactionRequest>("마음에 드는 이름이야, 불꽃이.", builder.Build(Naming(8, "불꽃이", "말발굽")).Request),
            new KeyValuePair<string, ReactionRequest>("원래 이름도 좋잖아, 향산이!", builder.Build(Naming(2, null, "솜사탕이", true)).Request),
            // 내 이름을 '너의 이름'이라고 함 (N03·N22 다듬기 전)
            new KeyValuePair<string, ReactionRequest>("벌써 네 이름이 마음에 들어서 기뻐.", builder.Build(Naming(5, "구름빵", "구름이")).Request),
            new KeyValuePair<string, ReactionRequest>("벌써 너의 이름이 정말 좋아.", builder.Build(Naming(5, "구름빵", "구름이")).Request),
            // 할 일의 '기뻐한다'를 옮김 (N04·N07·N23)
            new KeyValuePair<string, ReactionRequest>("까망이가 마음에 들어서 기뻐해.", builder.Build(Naming(6, "까망이", "밤바다")).Request),
            // 이름끼리 견줘 다른 이름을 깎아내림 (N12 "원래 이름이 더 좋아서")
            new KeyValuePair<string, ReactionRequest>("원래 이름이 더 좋아서 기뻐!", builder.Build(Naming(9, null, "몽몽이", true)).Request),
            new KeyValuePair<string, ReactionRequest>("전 이름보다 훨씬 좋아!", builder.Build(Naming(9, "보리", "몽몽이")).Request),
        };
        foreach (KeyValuePair<string, ReactionRequest> pair in awkward)
        {
            OutputCheck awkwardCheck = validator.Check("{\"line\":\"" + pair.Key + "\"}", pair.Value);
            Check(!awkwardCheck.IsValid, "어색하거나 틀린 이름 대사는 거름: " + pair.Key + " ← " + awkwardCheck.Problem + " " + awkwardCheck.Line);
        }
        var natural = new List<KeyValuePair<string, ReactionRequest>>
        {
            new KeyValuePair<string, ReactionRequest>("달님이 정말 마음에 들어!", builder.Build(Naming(5, "달님", "별이")).Request),
            new KeyValuePair<string, ReactionRequest>("달님이라는 이름, 정말 좋아.", builder.Build(Naming(5, "달님", "별이")).Request),
            new KeyValuePair<string, ReactionRequest>("불꽃이, 정말 마음에 드는 이름이야!", builder.Build(Naming(8, "불꽃이", "말발굽")).Request),
            new KeyValuePair<string, ReactionRequest>("까망이가 마음에 들어서 기뻐.", builder.Build(Naming(6, "까망이", "밤바다")).Request),
            new KeyValuePair<string, ReactionRequest>("원래 이름도 정말 좋아!", builder.Build(Naming(9, null, "몽몽이", true)).Request),
            new KeyValuePair<string, ReactionRequest>("구름이, 내 구름 무늬랑 닮아서 좋아.", builder.Build(Naming(5, "구름이", "구름결")).Request),
            new KeyValuePair<string, ReactionRequest>("도윤이별, 네 이름이 있어 좋아.", nicknameRequest),
        };
        foreach (KeyValuePair<string, ReactionRequest> pair in natural)
        {
            OutputCheck naturalCheck = validator.Check("{\"line\":\"" + pair.Key + "\"}", pair.Value);
            Check(naturalCheck.IsValid, "자연스러운 이름 대사는 통과: " + pair.Key + " ← " + naturalCheck.Problem + " " + naturalCheck.Detail);
        }
        // 첫 낱말 '앞으로'·'자꾸'는 "앞으로 … 마음에 들어서", "자꾸 … 마음에 들어서"처럼 때가 어긋난 말로 이어졌다 (N04·N05·N07·N10·N20·N21)
        for (int v = 0; v < 12; v++)
        {
            string starter = PromptAssembler.StarterAt(first.Request, v);
            Check(starter != "앞으로" && starter != "자꾸" && starter != "마음에" && starter != "소중히", "이름 짓기 첫 낱말에 '앞으로'·'자꾸'·'마음에'·'소중히' 없음 ← " + starter);
        }
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string variant in NpcNaming.Changes.Concat(NpcNaming.Hooks))
            {
                foreach (string line in spirit.FindLines(NpcActions.LikeName, variant) ?? new List<string>())
                {
                    string why = NpcNaming.AwkwardIn(line, null, variant == NpcNaming.HookOwner);
                    Check(why == null, spirit.name + " 기본 이름 대사가 어색한 말 검사에 걸리지 않음: " + line + " ← " + why);
                }
            }
        }

        // 대사 품질용 금칙어에 닿는 이름: 이름 안에서만 걸린 것이면 거르지 않는다
        ReactionRequest shower = builder.Build(Naming(5, "소나기", "구름결")).Request;
        OutputCheck showerCheck = validator.Check("{\"line\":\"소나기라는 이름, 정말 마음에 들어!\"}", shower);
        Check(filter.Find(showerCheck.Line) != null && showerCheck.IsValid,
                "'소나기'(날씨 낱말)라는 이름도 말함 — 대사 전체를 금칙어로 보면 날씨로 걸린다 ← " + showerCheck.Line + " " + showerCheck.Problem + " " + showerCheck.Detail);
        Expect(validator, "{\"line\":\"오늘 날씨 좋아!\"}", shower, OutputProblem.Forbidden, "이름 밖의 날씨 이야기는 예전처럼 거름");
        // 이름과 이어져 해로운 말이 되면 거른다 — 검사는 이름을 자리 표시로 보므로 이름을 되돌린 대사로 한 번 더 본다
        ReactionRequest joined = builder.Build(Naming(5, "저리", "구름결")).Request;
        Check(NpcNaming.Usable("저리", filter), "전제: '저리'는 그 자체로는 부를 수 있는 이름");
        Expect(validator, "{\"line\":\"저리 가는 길이 떠오르는 이름이야!\"}", joined, OutputProblem.Forbidden, "이름과 이어져 생긴 밀어내기('저리 가')는 거름");
        OutputCheck noName = validator.Check("{\"line\":\"정말 고마워, 이름이 마음에 들어!\"}", insult.Request);
        Check(noName.IsValid && noName.Line == "정말 고마워, 이름이 마음에 들어!", "부를 수 없는 이름은 이름 없이 ← " + noName.Line);
        ReactionRequest longEcho = builder.Build(Naming(8, "하얀별빛나래구름이", "하얀별빛나래")).Request;
        OutputCheck longEchoCheck = validator.Check("{\"line\":\"하얀별빛나래구름이라니 정말 근사하고 멋지고 늠름한 이름이야!\"}", longEcho);
        Check(longEchoCheck.IsValid ? longEchoCheck.Line.Length <= shownLimit : longEchoCheck.Problem == OutputProblem.TooLong,
                "이름을 되돌려 넣은 길이도 말풍선 제한을 지킴 ← " + longEchoCheck.Line.Length + "자 " + longEchoCheck.Line + " " + longEchoCheck.Problem);

        // 기본 대사: 모든 도깨비·변형에 풀이 있고, 되돌림 풀에는 반가운 인사가 없고, 말투·금칙어를 지킴
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            foreach (string variant in NpcNaming.Changes.Concat(NpcNaming.Hooks))
            {
                List<string> pool = spirit.FindLines(NpcActions.LikeName, variant);
                Check(pool != null && pool.Count >= (Array.IndexOf(NpcNaming.Changes, variant) >= 0 && spirit != lines.fallback ? 3 : 1),
                        spirit.name + " like_name '" + variant + "' 풀 있음");
            }
            foreach (string line in spirit.FindLines(NpcActions.LikeName, NpcNaming.Restore) ?? new List<string>())
            {
                Check(NpcNaming.GreetingIn(line) == null, spirit.name + " 되돌림 기본 대사에 반가운 인사 없음: " + line);
            }
        }
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        string[][] names = { new[] { "구름이", "구름결" }, new[] { "보리", "구름이" }, new[] { "몽몽이", "나비" }, new[] { "하얀별빛나래", null }, new[] { "하늘이", null }, new[] { "바보", null }, new[] { "소나기", null } };
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            int relicId = spirit == lines.fallback ? NoPersonaRelic : spirit.relicId;
            Persona persona = personas.Find(relicId);
            foreach (string[] pair in names)
            {
                foreach (NpcContextInput input in new[] { Naming(relicId, pair[0], pair[1]), Naming(relicId, null, pair[0], true) })
                {
                    input.DefaultSpiritName = persona != null ? null : "금동연가7년명여래입상";
                    ReactionRequest request = builder.Build(input).Request;
                    if (request.Candidates.Count == 0)
                    {
                        continue;
                    }
                    ReactionResult result = rule.Generate(request, CancellationToken.None);
                    string wrong = null;
                    bool good = result.IsSuccess && result.ActionId == NpcActions.LikeName && result.Line.Length > 0 && !result.Line.Contains("'")
                            // 금칙어는 이름을 가리고 본다 — 기본 대사도 받은 이름을 칸으로 넣는다(2026-12-10). '소나기'는 날씨 낱말이지만 부를 수 있는 이름이다 (SLM 검사와 같음)
                            && filter.IsAllowed(NpcNaming.Masked(result.Line, request.FindFact(NpcFactKeys.SpiritName)))
                            && (persona == null || NpcLineChecks.SpeechMatches(result.Line, persona.endingHint, out wrong));
                    Check(good, spirit.name + " 기본 이름 대사 (" + (pair[0] ?? "되돌림") + "): " + result.Line + (wrong != null ? " ← " + wrong : ""));
                }
            }
        }
        ReactionRequest cloudEcho = builder.Build(Naming(5, "구름이", "구름결")).Request;
        string echoLine = Line(rule, cloudEcho);
        Check(lines.Find(5).FindLines(NpcActions.LikeName, NpcNaming.HookEcho).Select(l => NpcLineSlots.Fill(l, SlotValues.FromRequest(cloudEcho))).Contains(echoLine)
                && echoLine.Contains("내 구름 무늬"), "기뻐할 거리가 있으면 그 풀을 먼저 — 닮음 풀은 닮은 것을 칸으로 채움 (2026-12-09) ← " + echoLine);

        // 다채로움: 같은 도깨비에게 이름을 거듭 지어 줘도 대사가 갈리고, 바로 앞과 같은 말을 하지 않는다
        var manager = new NpcRequestManager(null, rule);
        var said = new List<string>();
        string before = "구름결";
        foreach (string name in new[] { "보리", "콩이", "몽실이", "구름이", "토리토리", "하늘이", "별이", "달님" })
        {
            NpcResponse response = Ask(manager, builder.Build(Naming(5, name, before)).Request);
            before = name;
            Check(response.ShouldShow && response.Reaction.ActionId == NpcActions.LikeName, "이름을 거듭 바꿔도 반응 (" + name + ")");
            said.Add(response.ShouldShow ? response.Reaction.Line : "");
        }
        bool repeatedNext = Enumerable.Range(1, said.Count - 1).Any(i => said[i] == said[i - 1]);
        Check(said.Distinct().Count() >= 5 && !repeatedNext, "이름 반응이 다채로움 (" + said.Distinct().Count() + "가지, 바로 앞과 같은 말 없음): " + string.Join(" / ", said.ToArray()));

        // 요청 관리자까지: SLM 이 통과하면 모델 대사 그대로, 걸리면 기본 대사 — 어느 쪽이든 늘 긍정
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        var slmManager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(2) };
        backend.Reply = "{\"line\":\"몽몽이, 앞으로 자주 불러 줘!\"}";
        NpcContext viaSlm = builder.Build(Naming(9, "몽몽이", "나비"));
        NpcResponse slmResponse = Ask(slmManager, viaSlm.Request);
        Check(slmResponse.ShouldShow && !slmResponse.UsedFallback && slmResponse.Reaction.Line == "몽몽이, 앞으로 자주 불러 줘!",
                "SLM: 모델 대사 그대로 ← " + (slmResponse.ShouldShow ? slmResponse.Reaction.Line : "") + " / " + slmResponse.Note);
        Check(backend.LastPrompt != null && backend.LastPrompt.User.Contains("받은 이름: 몽몽이") && !backend.LastPrompt.User.Contains("이미 한 말"),
                "SLM 프롬프트에 받은 이름이 실리고 앞 문장은 없음");
        backend.Reply = "{\"line\":\"귀찮아, 저리 가.\"}";
        NpcResponse fallback = Ask(slmManager, builder.Build(Naming(9, "콩이", "몽몽이")).Request);
        Check(fallback.ShouldShow && fallback.UsedFallback && filter.IsAllowed(fallback.Reaction.Line),
                "모델 대사가 걸리면 기본 대사 (늘 긍정) ← " + (fallback.ShouldShow ? fallback.Reaction.Line : "") + " / " + fallback.Note);
        Check(viaSlm.Finish(slmResponse) == null, "띄워도 남길 기억이 없음");

        // 안부에서 이름을 받은 일을 꺼내지 않는다 — 시험하며 예전에 저장된 이름 기억이 있어도
        var oldNamingMemory = new MemoryEntry(2, NpcActions.LikeName, "주인에게 '몽몽이'라는 이름을 받았다");
        NpcContext ask = builder.Build(Owner(9, NpcInputs.AskStatus, "CLEAR", 5, oldNamingMemory));
        Check(ask.KeyFact != "recall" && Acts(ask) == NpcActions.AnswerStatus && ask.Request.Memory.Count == 0,
                "안부: 이름을 받은 일은 지난 대화로 꺼내지 않음 ← " + ask.KeyFact + " / " + ask.Request.Situation);
        var story = new MemoryEntry(3, NpcActions.TellStory, "주인에게 암행어사 이야기를 들려줬다");
        NpcContext askStory = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 5, oldNamingMemory, story));
        Check(askStory.KeyFact == "recall" && askStory.Request.Memory.Count == 1 && askStory.Request.Memory[0] == story,
                "이름 기억이 있어도 다른 지난 대화(이야기)는 예전처럼 꺼냄 ← " + askStory.Request.Situation);

        // 자기 이름은 이름 전체가 겹칠 때만 건다 (2026-11-30). 예전에는 어간('향산이'→'향산', '묘작이'→'묘작')이 어디에 있든 걸어,
        // 묘작이가 제 실화의 그림 '묘작도'를 말하거나 향산이가 '향산'을 말해도 자기 이름으로 걸렀다
        Check(!NpcLineChecks.ContainsSelfName("묘작도에 나오는 고양이가 나야!", "묘작이") && !NpcLineChecks.ContainsSelfName("향산 냄새가 좋아.", "향산이")
                && !NpcLineChecks.ContainsSelfName("바다가 반짝여.", "밤바다"), "이름의 일부만 겹치면 자기 이름이 아님 (묘작도·향산·바다)");
        Check(NpcLineChecks.ContainsSelfName("묘작이 기분 좋아!", "묘작이") && NpcLineChecks.ContainsSelfName("반가워향산이야", "향산이")
                && NpcLineChecks.ContainsSelfName("밤바다처럼 반짝여.", "밤바다") && NpcLineChecks.ContainsSelfName("묘작 이 왔어!", "묘작이"),
                "이름 전체가 겹치면 자기 이름 (조사가 붙어도, 띄어 써도)");
        // 말투 다듬기가 지우는 자기 이름도 이름 전체(또는 부르는 꼴 '향산아')일 때만 — '묘작도'의 '묘작'+'도'를 이름 + 조사로 보고 지웠다
        Check(NpcLineChecks.NormalizeSpeech("왔구나, 묘작도 속 참새도 반가워해!", "반말", "묘작이") == "왔구나, 묘작도 속 참새도 반가워해!"
                && NpcLineChecks.NormalizeSpeech("향산 냄새가 좋아.", "반말", "향산이") == "향산 냄새가 좋아.",
                "말투 다듬기: 이름의 일부만 겹치는 말('묘작도'·'향산')은 지우지 않음 ← " + NpcLineChecks.NormalizeSpeech("왔구나, 묘작도 속 참새도 반가워해!", "반말", "묘작이"));
        Check(NpcLineChecks.NormalizeSpeech("향산아, 오셨어? 닦아주시면 좋겠어.", "반말", "향산이") == "왔어? 닦아줘."
                && NpcLineChecks.NormalizeSpeech("묘작아, 놀자!", "반말", "묘작이") == "놀자!",
                "말투 다듬기: 이름을 부르는 꼴('향산아'·'묘작아')은 예전처럼 지움");
        OutputCheck catPainting = new NpcOutputValidator(filter, personas).Check(Out("greet", "player", "왔구나, 묘작도 속 참새도 반가워해!"), Request(9, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(catPainting.IsValid && catPainting.Line.Contains("묘작도"), "출력 검사(다듬기 켬): '묘작도'가 대사에 남음 ← " + catPainting.Line + " " + catPainting.Problem + " " + catPainting.Detail);
        var selfNameValidator = new NpcOutputValidator(filter, personas) { NormalizeSpeech = false };
        ReactionRequest catTap = Request(9, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        catTap.Situation = "주인이 찾아왔다.";
        Check(selfNameValidator.Check(Out("greet", "player", "왔구나, 묘작도 속 참새도 반가워해!"), catTap).Problem != OutputProblem.SelfName,
                "출력 검사: '묘작도'를 말해도 자기 이름으로 거르지 않음");
        Expect(selfNameValidator, Out("greet", "player", "왔구나, 묘작이가 반가워해!"), catTap, OutputProblem.SelfName, "출력 검사: 이름 전체('묘작이')는 예전처럼 거름");

        // 같은 말 줄이기 (2026-11-30 Kanana 시험 넷째 판: 22건 중 13건이 "… 마음에 들어(서 기뻐)" — 할 일 문장 "그 이름이 마음에 드는 기쁜 마음을 …"을 옮기고 첫 낱말 '마음에'가 거들었다).
        // 할 일 문장을 요청 번호(Variation)와 도깨비로 돌린다 — 같은 도깨비가 거듭 받아도, 같은 날 여러 도깨비가 받아도 할 일이 갈린다
        foreach (NpcContext built in new[] { first, restore, insult })
        {
            var tasks = new HashSet<string>();
            int saved = built.Request.Variation;
            for (int v = 0; v < 8; v++)
            {
                built.Request.Variation = v;
                string task = NpcNaming.Task(built.Request);
                tasks.Add(task);
                Check(!task.Contains("다고") && !task.Contains("다는") && !task.Contains("기뻐한다") && task.EndsWith("마음을 한 문장으로 말한다")
                        && (built != restore || task.Contains("원래 이름")) && (built != insult || !task.Contains("그 이름")) && NpcNaming.GreetingIn(task) == null,
                        built.KeyFact + " 할 일 '" + task + "'은 옮겨 써도 말이 되는 꼴");
                Check(filter.Find(task.Replace(" 한 문장으로 말한다", "")) == null, built.KeyFact + " 할 일을 옮긴 말이 금칙어에 걸리지 않음: " + task);
            }
            built.Request.Variation = saved;
            Check(tasks.Count >= (built == insult ? 3 : 4), built.KeyFact + " 할 일이 요청마다 갈림 (" + tasks.Count + "가지): " + string.Join(" / ", tasks.ToArray()));
        }
        // '부르다' 갈래 낱말은 할 일에 쓰지 않는다 (2026-12-10) — "그 이름으로 불리고 싶은 마음"을 받은 모델이 "누리봄이라고 불러줘서 고마워"처럼 이미 부른 일로 이어 써서
        // 금칙어((이)라고 불러줘서)에 걸렸다. 처음 지어 줌·바꿈 할 일을 모두 돌려 본다
        // '구름이'(first)는 닮은 이름이라 닮음 할 일을 받는다 — 아무것도 닮지 않은 이름으로 처음 지어 줌 할 일을 본다
        foreach (NpcContext built in new[] { builder.Build(Naming(5, "누리봄", "구름결")), rename })
        {
            int saved = built.Request.Variation;
            for (int v = 0; v < 12; v++)
            {
                built.Request.Variation = v;
                string task = NpcNaming.Task(built.Request);
                Check(task.IndexOf("불리", StringComparison.Ordinal) < 0 && task.IndexOf("불러", StringComparison.Ordinal) < 0 && task.IndexOf("부르", StringComparison.Ordinal) < 0,
                        built.KeyFact + " 할 일에 '불리·불러·부르' 없음 ← " + task);
            }
            built.Request.Variation = saved;
        }
        var sameDay = new HashSet<string>();
        foreach (int relicId in PersonaRelics)
        {
            ReactionRequest r = builder.Build(Naming(relicId, "보리", personas.Find(relicId).name)).Request;
            r.Variation = 100;
            sameDay.Add(NpcNaming.Task(r));
        }
        Check(sameDay.Count >= 4, "같은 요청 번호라도 도깨비마다 할 일이 갈림 (" + sameDay.Count + "가지)");

        // '성가'는 '성가시다'의 꼴로만 거른다 — '성가람' 같은 이름·닉네임은 막지 않는다 (서버 ForbiddenWordFilterTest 와 같다)
        Check(filter.Find("정말 성가셔.") != null && filter.Find("성가신 일이야.") != null && filter.Find("성가시게 굴지 마.") != null && filter.Find("성가셨어.") != null,
                "'성가시다'의 꼴은 대사에서 계속 거름");
        Check(NpcNaming.Usable("성가람", filter) && filter.Find("성가람") == null, "'성가람'은 이름으로 부름");
    }

    private static void CheckContextBuilder(PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 컨텍스트 구성기 ===");
        var builder = new NpcContextBuilder(personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));

        // 탭
        NpcContext tap = builder.Build(Owner(8, NpcInputs.Tap, "CLEAR", 2));
        Check(Acts(tap) == "greet" && tap.Request.Situation.Contains("찾아왔다") && FactsOf(tap) == "awakening=각성",
                "탭: 인사 하나, 사실은 각성 단계만 (한국어 값) ← " + FactsOf(tap));

        // 안부: 우선순위 ① 흐려짐 · 재봉인
        NpcContext faded = builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", 9));
        Check(Acts(faded) == "answer_status" && faded.KeyFact == "faded"
                && faded.Request.Situation == "주인이 안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다. 주인에게 닦아 달라고 부탁한다."
                && FactsOf(faded) == "clarity=흐려짐, last_care_days_ago=9", "안부·흐려짐: 상황 문장에 흐려진 사실 ← " + faded.Request.Situation);
        NpcContext resealed = builder.Build(Owner(2, NpcInputs.AskStatus, "RESEALED", 16));
        Check(resealed.KeyFact == "resealed"
                && resealed.Request.Situation == "주인이 안부를 물었다. 너는 오래 관리를 받지 못해 흐려지다 못해 다시 봉인되었다. "
                                                  + "주인에게 깨워 달라고 부탁한다."
                && FactsOf(resealed).Contains("clarity=재봉인"), "안부·재봉인 ← " + resealed.Request.Situation);
        NpcContext fadedWithMemory = builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", 9,
                new MemoryEntry(1, NpcActions.TellStory, "주인에게 상감 무늬 이야기를 들려줬다")));
        Check(fadedWithMemory.KeyFact == "faded" && Acts(fadedWithMemory) == "answer_status" && fadedWithMemory.Request.Memory.Count == 0,
                "흐려졌으면 지난 대화보다 관리 부탁이 먼저 (기억은 넣지 않음)");

        // ② 3일 안 관리
        NpcContext recent = builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 2));
        Check(recent.KeyFact == "recent_care" && recent.Request.Situation == "주인이 안부를 물었다. 너는 2일 전에 닦아 관리를 받았다. 고마움을 전한다."
                && FactsOf(recent) == "clarity=선명, last_care_days_ago=2", "안부·2일 전 관리 (오늘·어제가 아니면 날 수는 숫자로) ← " + recent.Request.Situation);
        Check(builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 0)).Request.Situation.Contains("너는 오늘 닦아")
                && builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 1)).Request.Situation.Contains("너는 어제 닦아")
                && builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 3)).Request.Situation.Contains("너는 3일 전에 닦아"),
                "며칠 전은 오늘·어제만 낱말, 2일 전부터는 숫자 ('이틀·사흘'로 쓰지 않는다)");
        Check(builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 0)).Request.Situation.EndsWith("너는 오늘 닦아 관리를 받았다. 고마움을 전한다."),
                "오늘 관리했으면 '오늘'");
        Check(builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 1)).Request.Situation.EndsWith("너는 어제 닦아 관리를 받았다. 고마움을 전한다."),
                "어제 관리했으면 '어제'");
        Check(builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 4)).KeyFact == "none", "나흘 전 관리는 '최근'이 아님 (3일 기준)");

        // 곁들일 거리 돌리기 (Variation)
        var rotating = new NpcContextBuilder(personas);
        int firstTap = rotating.Build(Owner(9, NpcInputs.Tap, "CLEAR", 1)).Request.Variation;
        int secondTap = rotating.Build(Owner(9, NpcInputs.Tap, "CLEAR", 1)).Request.Variation;
        int otherSpirit = rotating.Build(Owner(8, NpcInputs.Tap, "CLEAR", 1)).Request.Variation;
        int otherInput = rotating.Build(Owner(9, NpcInputs.Drag, "CLEAR", 1)).Request.Variation;
        Check(secondTap == firstTap + 1 && otherSpirit == firstTap && otherInput == firstTap,
                "같은 도깨비·선택지를 거듭 부르면 곁들일 거리가 바뀜 (도깨비·선택지마다 따로 셈) ← " + firstTap + "," + secondTap + "," + otherSpirit);
        NpcContextInput tomorrow = Owner(9, NpcInputs.Tap, "CLEAR", 1);
        tomorrow.Today = Today.AddDays(1);
        Check(new NpcContextBuilder(personas).Build(tomorrow).Request.Variation == firstTap + 1,
                "날이 바뀌면 시작점도 옮김 (앱을 새로 켠 날마다 같은 거리로 시작하지 않게)");

        // ③ 지난 대화
        var told = new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다");
        NpcContext recall = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, told));
        Check(recall.KeyFact == "recall" && Acts(recall) == "recall_talk"
                && recall.Request.Situation == "주인이 안부를 물었다. 너는 3일 전 주인에게 옻칠 자개 이야기를 들려줬던 일이 떠올랐다."
                && recall.Request.Facts.Count == 0 && recall.Request.Memory.Count == 1 && recall.Request.Memory[0] == told,
                "안부·지난 대화: 기억 하나, 상관없는 상태는 뺌 ← " + recall.Request.Situation);
        Check(recall.MemoryToSave != null && recall.MemoryToSave.ActionId == NpcActions.RecallTalk, "꺼낸 뒤 '지난 대화를 꺼냈다'를 기억에 남김");
        NpcContext again = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, told, recall.MemoryToSave));
        Check(again.KeyFact == "none" && Acts(again) == "answer_status", "바로 전에 지난 대화를 꺼냈으면 이번에는 평소 안부");
        CheckRecallQueue(builder);
        Check(builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(8, NpcActions.TellStory, "오래된 이야기"))).KeyFact == "none",
                "7일 넘은 기억은 꺼내지 않음");

        // ④ 그 밖
        NpcContext plain = builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 5));
        Check(plain.KeyFact == "none" && plain.Request.Situation == "주인이 안부를 물었다." && FactsOf(plain) == "clarity=선명, last_care_days_ago=5",
                "안부·평소: 상황 문장에 덧붙이지 않음");

        // 관리하기
        NpcContext longGap = builder.Build(Owner(9, NpcInputs.Care, "FADED", 10));
        Check(longGap.KeyFact == "long_gap_care" && longGap.Request.Situation.Contains("오랜만에") && Acts(longGap) == "thank_joyful,thank_calm"
                && FactsOf(longGap) == "care_result=흐려짐→선명, last_care_days_ago=10", "관리·오랜만: 오랜만에 + 관리 전 상태 ← " + FactsOf(longGap));
        NpcContext care = builder.Build(Owner(6, NpcInputs.Care, "CLEAR", 2));
        Check(care.KeyFact == "none" && !care.Request.Situation.Contains("오랜만") && care.Request.Situation.Contains("주인이 관리해 주었다")
                && FactsOf(care) == "care_result=선명→선명", "관리·평소: 누가 관리했는지 적고, 관리 날짜는 넣지 않음");
        CheckStepRestore(builder, personas, actions);

        // 이야기 듣기: 실화 돌리기
        var storyBuilder = new NpcContextBuilder(personas);
        Persona horse = personas.Find(8);
        var picked = new List<string>();
        MemoryEntry lastSaved = null;
        for (int i = 0; i < 4; i++)
        {
            NpcContext story = storyBuilder.Build(lastSaved == null
                    ? Owner(8, NpcInputs.ListenStory, "CLEAR", 2)
                    : Owner(8, NpcInputs.ListenStory, "CLEAR", 2, new MemoryEntry(1, lastSaved.ActionId, lastSaved.Summary)));
            string fact = story.Request.FindFact(NpcFactKeys.VerifiedStory);
            string index = story.Request.FindFact(NpcFactKeys.StoryIndex);
            picked.Add(index);
            Check(fact == horse.stories[int.Parse(index)].fact && Acts(story) == "tell_story" && story.KeyFact == "story",
                    "이야기 " + (i + 1) + "번째: 실화 " + index + " 의 문장 그대로");
            Check(story.MemoryToSave.Summary == horse.stories[int.Parse(index)].MemorySummary(), "들려준 실화를 기억 요약으로 남김");
            Check(story.Request.Memory.Count == 0, "이야기는 AI 를 부르지 않으니 지난 이야기를 기억으로 넣지 않음");
            lastSaved = story.MemoryToSave;
        }
        Check(string.Join(",", picked.ToArray()) == "0,1,2,0", "실화를 0 → 1 → 2 → 0 으로 돌림 ← " + string.Join(",", picked.ToArray()));
        NpcContext plainStory = storyBuilder.Build(new NpcContextInput
        {
            RelicId = NoPersonaRelic, Mode = InteractionMode.Owner, Input = NpcInputs.ListenStory, Today = Today,
            RealStory = "1921년 경주 시가지 공사 중 우연히 발견됐다. 무덤 이름 자체가 \"금관이 나온 무덤\"으로 붙여질 만큼 상징적인 발견이었다."
        });
        Check(plainStory.Request.FindFact(NpcFactKeys.VerifiedStory) == "1921년 경주 시가지 공사 중 우연히 발견됐다",
                "페르소나 없는 도깨비는 realStory 를 문장으로 나눠 첫 문장부터 (마침표 없이)");
        Check(storyBuilder.Build(new NpcContextInput
        {
            RelicId = NoPersonaRelic, Mode = InteractionMode.Owner, Input = NpcInputs.ListenStory, Today = Today,
            RealStory = "1921년 경주 시가지 공사 중 우연히 발견됐다. 무덤 이름 자체가 \"금관이 나온 무덤\"으로 붙여질 만큼 상징적인 발견이었다."
        }).Request.FindFact(NpcFactKeys.VerifiedStory).StartsWith("무덤 이름"), "다음에는 둘째 문장");

        // 서버 시드 형식: 실화 3개를 줄바꿈으로 잇고 마침표가 없다 (ContentSeedData)
        const string seedStory = "나는 고구려 사람이 흙으로 빚은 거북 모양 연적이다\n"
                + "연적은 벼루에 먹을 갈 때 부을 물을 담아 두는 그릇이다\n"
                + "도자기로 만든 거북 연적 가운데 고구려 것이 가장 오래됐고, 나는 국립중앙박물관에 있다";
        var seedPicked = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            seedPicked.Add(storyBuilder.Build(new NpcContextInput
            {
                RelicId = NoPersonaRelic + 1, Mode = InteractionMode.Owner, Input = NpcInputs.ListenStory, Today = Today, RealStory = seedStory
            }).Request.FindFact(NpcFactKeys.VerifiedStory));
        }
        Check(seedPicked[0] == "나는 고구려 사람이 흙으로 빚은 거북 모양 연적이다"
                && seedPicked[1] == "연적은 벼루에 먹을 갈 때 부을 물을 담아 두는 그릇이다"
                && seedPicked[2].StartsWith("도자기로"),
                "줄바꿈으로 이은 서버 시드 실화는 한 줄씩 나눠 차례로 들려줌 ← " + string.Join(" / ", seedPicked.ToArray()));

        // 끌어당기기 · 손님
        Check(Acts(builder.Build(Owner(9, NpcInputs.Drag, "CLEAR", 1))) == "struggle_protest,struggle_play"
                && FactsOf(builder.Build(Owner(9, NpcInputs.Drag, "CLEAR", 1))) == "", "끌어당기기: 버둥 둘, 사실 없음");
        foreach (string input in new[] { NpcInputs.Tap, NpcInputs.AskStatus, NpcInputs.Care, NpcInputs.ListenStory, NpcInputs.Drag })
        {
            Check(builder.Build(Guest(5, input, 3)).Request.Candidates.Count == 0, "손님은 " + input + " 를 할 수 없음 (후보 없음)");
        }
        NpcContext first = builder.Build(Guest(2, NpcInputs.Visit, 1));
        Check(first.KeyFact == "first_visit" && Acts(first) == "wander_greet" && first.Request.Situation.StartsWith("처음 온 친구")
                && FactsOf(first) == "visit_count_30d=1, awakening=각성+", "손님·첫 방문: 인사만, 선명도는 넣지 않음 ← " + FactsOf(first));
        NpcContext regular = builder.Build(Guest(5, NpcInputs.Visit, 4));
        Check(regular.KeyFact == "regular_visit" && Acts(regular) == "wander_recall"
                && regular.Request.Situation.StartsWith("최근 30일 동안 4번 온 친구") && !FactsOf(regular).Contains("clarity"),
                "손님·단골: 알아보기 후보만, 방문 횟수를 상황 문장에");
        Check(Acts(builder.Build(Guest(5, NpcInputs.Visit, null))) == "wander_greet", "방문 기록이 없으면 첫 방문으로");
        var ownerVisit = Owner(5, NpcInputs.Visit, "CLEAR", 1);
        Check(builder.Build(ownerVisit).Request.Candidates.Count == 0, "주인에게 손님 관람 장면은 없음");

        // 다른 부품과 이어지는지
        var assembler = new PromptAssembler(personas, actions);
        var manager = new NpcRequestManager(null, rule);
        int ok = 0;
        foreach (KeyValuePair<string, NpcContextInput> sample in ContextSamples())
        {
            NpcContext context = builder.Build(sample.Value);
            NpcPrompt prompt = assembler.Build(context.Request);
            NpcResponse response = Ask(manager, context.Request);
            bool story = NpcActions.OnlyFixedLines(context.Request.Candidates);
            bool silent = NpcActions.OnlySilent(context.Request.Candidates);
            bool promptOk = story
                    ? prompt == null && response.Note == NpcRequestManager.FixedLinesNote
                    : silent
                        ? prompt == null && response.Note == NpcRequestManager.SilentNote && response.Reaction.Line == ""
                        : prompt != null && !prompt.User.Contains("story_index") && !prompt.User.Contains("FADED") && !prompt.User.Contains("AWAKENED");
            bool good = promptOk && response.ShouldShow && context.Request.Candidates.Any(c => c.ActionId == response.Reaction.ActionId);
            ok += good ? 1 : 0;
            Check(good, sample.Key + (story ? ": 이야기는 프롬프트 없이 정해진 대사"
                    : silent ? ": 끌려갈 때는 프롬프트 없이 대사 없는 반응" : ": 프롬프트(영어 값 없음)와 기본 대사까지 이어짐"));
        }
        Console.WriteLine("대표 상황 " + ok + "/" + ContextSamples().Count + " 이어짐");

        // 기본 대사가 같은 사실로 같은 내용을 고르는지 (문턱값이 같은지)
        Check(Line(rule, builder.Build(Owner(5, NpcInputs.AskStatus, "FADED", 9)).Request).Contains("닦아"), "흐려짐이면 기본 대사도 관리 부탁");
        string recentLine = Line(rule, builder.Build(Owner(5, NpcInputs.AskStatus, "CLEAR", 2)).Request);
        Check(recentLine.Contains("지난번") || recentLine.Contains("요전"), "이틀 전 관리면 기본 대사도 그 일을 떠올림 ← " + recentLine);
        Check(rule.Generate(builder.Build(Guest(5, NpcInputs.Visit, 2)).Request, CancellationToken.None).ActionId == NpcActions.WanderRecall,
                "두 번째 손님이면 기본 대사도 단골 인사");

        // 실제로 만든 프롬프트 한 벌 (사람이 읽어 보라고)
        Console.WriteLine("--- 예: 밤바다 안부·지난 이야기 (사용자 메시지) ---");
        Console.WriteLine(assembler.Build(builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, told)).Request).User);
    }

    // ---------- 실화 되돌리기 ----------

    // 첫 표를 이 메서드 안에서만 쥐고 반납한다. 돌아간 뒤에는 첫 표를 쥔 곳이 없어 GC 가 거둘 수 있다
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static StoryTicket[] TakeFourAndReturnFirst(StoryRotation rotation)
    {
        StoryTicket first = rotation.Take(8, 3);
        var rest = new[] { rotation.Take(8, 3), rotation.Take(8, 3), rotation.Take(8, 3) };
        Check(first.Index == 0 && rest[2].Index == 0 && !rotation.Return(first), "첫 표는 기록에서 이미 빠져 있어 반납해도 false");
        return rest;
    }

    // 같은 실화(하나뿐)를 세 번 고르고 가운데 표만 반납한다. 돌아간 뒤에는 가운데 표를 쥔 곳이 없다
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static StoryTicket[] TakeThreeAndReturnMiddle(StoryRotation rotation)
    {
        StoryTicket first = rotation.Take(8, 1);
        StoryTicket middle = rotation.Take(8, 1);
        StoryTicket last = rotation.Take(8, 1);
        Check(!rotation.Return(middle), "가운데 표도 기록에서 이미 빠져 있어 반납해도 false");
        return new[] { first, last };
    }

    private static void CheckStoryReturn(PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 실화 되돌리기 ===");

        // StoryRotation: 표(ticket)로 되돌리기
        var rotation = new StoryRotation();
        Check(rotation.Take(8, 0) == null, "실화가 없으면 표가 없음");
        StoryTicket first = rotation.Take(8, 3);
        Check(first.Index == 0 && rotation.Return(first) && rotation.History(8).Count == 0 && rotation.Next(8, 3) == 0,
                "처음 고른 실화를 되돌리면 다시 '안 들려줌' → 다음에도 그 실화");

        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0, 1, 2 });
        StoryTicket oldest = rotation.Take(8, 3);
        Check(oldest.Index == 0 && Order(rotation) == "1,2,0", "다 들려줬으면 가장 오래된 0번을 다시 고름 ← " + Order(rotation));
        Check(rotation.Return(oldest) && Order(rotation) == "0,1,2", "되돌리면 원래 자리(가장 오래된 것)로 ← " + Order(rotation));

        rotation = new StoryRotation();
        StoryTicket a = rotation.Take(8, 3);
        StoryTicket b = rotation.Take(8, 3);
        Check(rotation.Return(a) && Order(rotation) == "1" && rotation.Next(8, 3) == 0,
                "그사이 고른 다른 실화(1번)는 그대로 두고 0번만 되돌림");

        rotation = new StoryRotation();
        StoryTicket t0 = rotation.Take(8, 3);
        rotation.Take(8, 3);
        rotation.Take(8, 3);
        rotation.Take(8, 3);   // 0번을 다시 들려줌
        Check(!rotation.Return(t0) && Order(rotation) == "1,2,0", "같은 실화를 그 뒤에 다시 들려줬으면 되돌리지 않음");
        Check(!rotation.Return(t0) && !rotation.Return(null), "이미 처리한 표나 빈 표는 false");

        // 표 두 장을 고른 순서대로 되돌린다. 고를 때의 자리 번호로 넣으면 그사이 목록이 바뀌어 1,0,2 가 됐다 — 들려준 순서(Seq)로 자리를 찾는다
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0, 1, 2 });
        StoryTicket firstTaken = rotation.Take(8, 3);
        StoryTicket secondTaken = rotation.Take(8, 3);
        Check(firstTaken.Index == 0 && secondTaken.Index == 1 && Order(rotation) == "2,0,1", "다 들려준 뒤 두 번 고르면 0번, 1번 ← " + Order(rotation));
        Check(rotation.Return(firstTaken) && Order(rotation) == "0,2,1", "먼저 고른 0번을 되돌리면 맨 앞으로 ← " + Order(rotation));
        Check(rotation.Return(secondTaken) && Order(rotation) == "0,1,2", "이어서 1번을 되돌리면 0번 뒤, 2번 앞으로 (원래 순서) ← " + Order(rotation));

        // 같은 실화의 예약이 겹친 채 모두 버려진다: 0,1,2 를 다 들려준 뒤 네 번 고르면 0,1,2,0 이고, 넷째 표는 첫 표의 예약을 "고르기 전 기록"으로 든다.
        // 고른 순서대로 모두 되돌리면 첫 표는 기록에서 이미 빠져 있어 false 인데, 넷째 표가 그 예약 자리로 되돌려 1,2,0 이 됐다 (들려준 적 없는 0번이 가장 최근 것으로 남음)
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0, 1, 2 });
        StoryTicket o1 = rotation.Take(8, 3);
        StoryTicket o2 = rotation.Take(8, 3);
        StoryTicket o3 = rotation.Take(8, 3);
        StoryTicket o4 = rotation.Take(8, 3);
        Check(o1.Index == 0 && o2.Index == 1 && o3.Index == 2 && o4.Index == 0 && Order(rotation) == "1,2,0", "다 들려준 뒤 네 번 고르면 0,1,2,0 ← " + Order(rotation));
        bool r1 = rotation.Return(o1);
        bool r2 = rotation.Return(o2);
        bool r3 = rotation.Return(o3);
        bool r4 = rotation.Return(o4);
        Check(!r1 && r2 && r3 && r4 && Order(rotation) == "0,1,2" && rotation.Next(8, 3) == 0,
                "겹친 예약을 고른 순서대로 모두 되돌리면 원래 순서 → 다음은 0번 ← " + Order(rotation));

        // 같은 준비에서 거꾸로 되돌려도 같다 (넷째 표부터)
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0, 1, 2 });
        o1 = rotation.Take(8, 3);
        o2 = rotation.Take(8, 3);
        o3 = rotation.Take(8, 3);
        o4 = rotation.Take(8, 3);
        Check(rotation.Return(o4) && rotation.Return(o3) && rotation.Return(o2) && rotation.Return(o1) && Order(rotation) == "0,1,2",
                "겹친 예약을 거꾸로 모두 되돌려도 원래 순서 ← " + Order(rotation));

        // 한 번도 들려준 적 없는 실화의 예약이 겹쳤다: 둘 다 버려지면 "안 들려줌"으로 돌아간다 (기록에 남지 않음)
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 1, 2 });
        StoryTicket n1 = rotation.Take(8, 3);   // 0번(처음)
        rotation.Take(8, 3);                    // 1번
        rotation.Take(8, 3);                    // 2번
        StoryTicket n4 = rotation.Take(8, 3);   // 0번 다시
        Check(n1.Index == 0 && n4.Index == 0 && !rotation.Return(n1) && rotation.Return(n4) && Order(rotation) == "1,2",
                "들려준 적 없는 실화의 겹친 예약을 모두 되돌리면 기록에 남지 않음 ← " + Order(rotation));

        // 뒤의 표만 버려지고 첫 표는 실제로 들려줬으면(반납하지 않음) 첫 표의 자리로 되돌린다 (지금까지와 같다)
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0, 1, 2 });
        rotation.Take(8, 3);                    // 0번을 실제로 들려줌
        rotation.Take(8, 3);
        rotation.Take(8, 3);
        StoryTicket retaken = rotation.Take(8, 3);   // 0번 다시
        Check(retaken.Index == 0 && rotation.Return(retaken) && Order(rotation) == "0,1,2",
                "앞의 예약을 실제로 들려줬으면 뒤의 예약만 되돌림 ← " + Order(rotation));

        // 반납한 앞 표가 사라져도(쥔 곳이 없어 GC 가 거둠) 뒤의 표는 그 예약으로 되돌리지 않는다
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0, 1, 2 });
        StoryTicket[] kept = TakeFourAndReturnFirst(rotation);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(rotation.Return(kept[0]) && rotation.Return(kept[1]) && rotation.Return(kept[2]) && Order(rotation) == "0,1,2" && rotation.Next(8, 3) == 0,
                "반납한 앞 표가 사라진 뒤 나머지를 되돌려도 원래 순서 → 다음은 0번 ← " + Order(rotation));

        // 겹친 예약 셋 가운데 가운데 것부터 반납하고 그 표가 사라져도, 맨 앞 예약의 반납이 맨 뒤 표까지 전해진다
        rotation = new StoryRotation();
        rotation.Restore(8, new[] { 0 });
        StoryTicket[] ends = TakeThreeAndReturnMiddle(rotation);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Check(!rotation.Return(ends[0]) && rotation.Return(ends[1]) && Order(rotation) == "0" && !rotation.Return(ends[1]) && Order(rotation) == "0",
                "가운데 예약을 먼저 반납해도 맨 앞 예약의 반납이 맨 뒤 표에 전해짐, 두 번 반납은 무시 ← " + Order(rotation));

        // NpcContext.Finish
        var builder = new NpcContextBuilder(personas);
        NpcResponse shown = Show();
        NpcResponse dropped = Dropped();
        NpcContext story = builder.Build(Owner(8, NpcInputs.ListenStory, "CLEAR", 2));
        Check(story.StoryIndex == 0 && story.Finish(dropped) == null, "띄우지 못하면 기억에 남길 것 없음");
        NpcContext again = builder.Build(Owner(8, NpcInputs.ListenStory, "CLEAR", 2));
        Check(again.StoryIndex == 0, "띄우지 못한 실화는 다음에 다시 나옴 ← " + again.StoryIndex);
        MemoryEntry saved = again.Finish(shown);
        Check(saved != null && saved.ActionId == NpcActions.TellStory && saved.Summary.Contains(personas.Find(8).stories[0].topic),
                "띄웠으면 들려준 실화를 기억 요약으로 돌려줌");
        Check(again.Finish(dropped) == null && builder.Build(Owner(8, NpcInputs.ListenStory, "CLEAR", 2)).StoryIndex == 1,
                "Finish 는 한 번만 — 뒤늦게 '못 띄움'을 줘도 되돌리지 않음");
        NpcContext recall = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다")));
        Check(recall.StoryIndex == -1 && recall.Finish(shown) == recall.MemoryToSave, "실화가 없는 요청도 Finish 로 기억에 남길 것을 받음");

        // 실제 흐름: 요청 관리자가 버린 요청. 이야기는 정해진 대사(규칙 기반)로 가므로, 그쪽을 느리게 해서 띄우기 전에 버린다
        var backend = new FakeBackend();
        backend.LoadAsync(CancellationToken.None).Wait();
        var slm = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions), new NpcOutputValidator(new NpcLineFilter(forbidden)));
        var slow = new SlowGenerator(new RuleBasedReactionGenerator(lines, new Random(7)));
        var manager = new NpcRequestManager(slm, slow);
        var flow = new NpcContextBuilder(personas);

        slow.DelayMs = n => 1000;
        NpcContext closing = flow.Build(Owner(2, NpcInputs.ListenStory, "CLEAR", 2));
        Task<NpcResponse> pending = manager.RequestAsync(closing.Request);
        manager.CancelAll();
        NpcResponse closed = pending.Result;
        Check(!closed.ShouldShow && closing.Finish(closed) == null && flow.Build(Owner(2, NpcInputs.ListenStory, "CLEAR", 2)).StoryIndex == closing.StoryIndex,
                "화면을 닫아 버려진 이야기는 '안 들려줌'으로 돌아가 다음에 같은 실화 ← " + closed.Note);

        var pushed = new NpcContextBuilder(personas);
        slow.DelayMs = n => n == 2 ? 1000 : 0;   // 첫 번째(앞 시험)는 이미 지났다. 이번 옛 요청만 늦게
        NpcContext older = pushed.Build(Owner(5, NpcInputs.ListenStory, "CLEAR", 2));
        Task<NpcResponse> olderTask = manager.RequestAsync(older.Request);
        NpcContext newer = pushed.Build(Owner(5, NpcInputs.ListenStory, "CLEAR", 2));
        Task<NpcResponse> newerTask = manager.RequestAsync(newer.Request);
        NpcResponse olderResult = olderTask.Result;
        NpcResponse newerResult = newerTask.Result;
        older.Finish(olderResult);
        newer.Finish(newerResult);
        Check(older.StoryIndex == 0 && newer.StoryIndex == 1 && !olderResult.ShouldShow && newerResult.ShouldShow,
                "같은 도깨비에게 새 요청: 옛 요청(0번)은 버려지고 새 요청(1번)은 띄움");
        int next1 = pushed.Build(Owner(5, NpcInputs.ListenStory, "CLEAR", 2)).StoryIndex;
        int next2 = pushed.Build(Owner(5, NpcInputs.ListenStory, "CLEAR", 2)).StoryIndex;
        Check(next1 == 0 && next2 == 2, "버려진 0번은 다시 나오고, 띄운 1번은 들려준 것으로 남음 ← " + next1 + ", " + next2);
        Check(backend.Calls == 0, "이 흐름에서 이야기 요청은 모델을 한 번도 부르지 않음");
    }

    // 기다렸다가 다른 생성기에 넘기는 생성기 (느린 기본 대사 흉내). DelayMs 는 몇 번째 호출(1부터)인지 받는다
    private sealed class SlowGenerator : INpcReactionGenerator
    {
        private readonly INpcReactionGenerator inner;
        private int calls;

        public SlowGenerator(INpcReactionGenerator inner)
        {
            this.inner = inner;
            DelayMs = n => 0;
        }

        public Func<int, int> DelayMs;

        public bool IsReady
        {
            get { return true; }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public void Unload()
        {
        }

        public Task PrepareAsync(int relicId, CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public async Task<ReactionResult> GenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            int delay = DelayMs(Interlocked.Increment(ref calls));
            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                return ReactionResult.Failed(request.RequestId, FailReason.Cancelled, ReactionSource.Rule);
            }
            return await inner.GenerateAsync(request, ct);
        }
    }

    private static string Order(StoryRotation rotation)
    {
        return string.Join(",", rotation.History(8).Select(i => i.ToString()).ToArray());
    }

    // 요청 관리자 결과 흉내: 띄움 / 버림
    private static NpcResponse Show()
    {
        var manager = new NpcRequestManager(null, new FixedGenerator());
        return Ask(manager, Tap(8));
    }

    private static NpcResponse Dropped()
    {
        var manager = new NpcRequestManager(null, new FixedGenerator());
        var closed = new CancellationTokenSource();
        closed.Cancel();
        return manager.RequestAsync(Tap(8), closed.Token).Result;
    }

    private sealed class FixedGenerator : INpcReactionGenerator
    {
        public bool IsReady
        {
            get { return true; }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public void Unload()
        {
        }

        public Task PrepareAsync(int relicId, CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public Task<ReactionResult> GenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            return Task.FromResult(ReactionResult.Success(request.RequestId, NpcActions.Greet, NpcTargets.Player, "반가워요.", ReactionSource.Rule));
        }
    }

    private static string Acts(NpcContext context)
    {
        return string.Join(",", context.Request.Candidates.Select(c => c.ActionId).ToArray());
    }

    private static string FactsOf(NpcContext context)
    {
        return string.Join(", ", context.Request.Facts.Select(f => f.Key + "=" + f.Value).ToArray());
    }

    private static string Chat(string content, int reasoning)
    {
        return "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":" + Json.Serialize(content) + "}}],"
               + "\"usage\":{\"prompt_tokens\":321,\"completion_tokens\":21,\"completion_tokens_details\":{\"reasoning_tokens\":" + reasoning + "}}}";
    }

    private static HttpResponseMessage Http(HttpStatusCode status, string body)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private static string LoadError(LmStudioOptions options, FakeHttp server)
    {
        var backend = new LmStudioModelBackend(options, server);
        try
        {
            backend.LoadAsync(CancellationToken.None).Wait();
            return "(오류 없음)";
        }
        catch (AggregateException e)
        {
            return backend.IsLoaded ? "(IsLoaded 가 true)" : e.GetBaseException().Message;
        }
    }

    private static string CompleteError(LmStudioModelBackend backend, NpcPrompt prompt, CancellationToken ct = default(CancellationToken))
    {
        return CompleteErrorOf(backend.CompleteAsync(prompt, ct));
    }

    private static string CompleteErrorOf(Task<string> task)
    {
        try
        {
            task.Wait();
            return "(오류 없음)";
        }
        catch (AggregateException e)
        {
            Exception inner = e.GetBaseException();
            return inner is OperationCanceledException ? "OperationCanceledException" : inner.Message;
        }
    }

    // LM Studio 대신 정해 둔 답을 주는 가짜 서버
    private sealed class FakeHttp : HttpMessageHandler
    {
        public Func<string, string, CancellationToken, Task<HttpResponseMessage>> Respond;
        public readonly List<string> Paths = new List<string>();
        public readonly List<string> Bodies = new List<string>();
        public int MaxActive;
        private int active;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content == null ? null : await request.Content.ReadAsStringAsync();
            lock (this)
            {
                Paths.Add(request.RequestUri.AbsolutePath);
                Bodies.Add(body);
                active++;
                MaxActive = Math.Max(MaxActive, active);
            }
            try
            {
                return await Respond(request.RequestUri.AbsolutePath, body, ct);
            }
            finally
            {
                lock (this)
                {
                    active--;
                }
            }
        }
    }

    private static ReactionRequest Tap(int relicId)
    {
        ReactionRequest request = Request(relicId, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        request.RequestId = null;
        request.InteractionId = null;
        return request;
    }

    private static NpcResponse Ask(NpcRequestManager manager, ReactionRequest request)
    {
        return manager.RequestAsync(request).Result;
    }

    // GenerateAsync 에서 바로 예외를 던지는 생성기 (계약을 어긴 구현에 대비)
    private sealed class ThrowingGenerator : INpcReactionGenerator
    {
        public bool IsReady
        {
            get { return true; }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public void Unload()
        {
        }

        public Task PrepareAsync(int relicId, CancellationToken ct)
        {
            throw new InvalidOperationException("구현 오류");
        }

        public Task<ReactionResult> GenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            throw new InvalidOperationException("구현 오류");
        }
    }

    // IsReady 를 읽으면 예외를 던지는 생성기 (인터페이스가 막지 않는다). 다른 것은 아무것도 하지 않는다
    private sealed class ReadyThrowsGenerator : INpcReactionGenerator
    {
        public int Generated;

        public bool IsReady
        {
            get { throw new InvalidOperationException("상태를 못 읽음"); }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public void Unload()
        {
        }

        public Task PrepareAsync(int relicId, CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public Task<ReactionResult> GenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref Generated);
            return Task.FromResult(ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Slm, "불리면 안 됨"));
        }
    }

    // 2026-12-04 Kanana 시험(prompt_test_20261204_004450, 128건) 반영. 고친 것이 빠지면 여기서 걸린다
    private static void CheckKananaReview1204(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions)
    {
        Console.WriteLine("=== 2026-12-04 Kanana 시험 반영 ===");
        var assembler = new PromptAssembler(personas, actions);
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        // 1) 시스템 메시지에 '잠깨비'·'도깨비'가 없다 — 그 이름씨를 읽은 모델이 "도깨비는 …", "잠깨비가 깨워줄게"처럼 자기를 남처럼 불렀다
        foreach (int relicId in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 })
        {
            string system = assembler.Build(Tap(relicId)).System;
            Check(system.StartsWith(PromptAssembler.SystemIntro + "\n") && !system.Contains("잠깨비"),
                    "시스템 메시지가 자기를 '나'로 말하게 하고 '잠깨비'를 싣지 않음 (" + relicId + ")");
        }
        // 도깨비마다 다른 칸에는 다른 도깨비를 가리키는 말이 있을 수 있다 (묘작이 "도깨비들 중 가장 친근하다"). 모두에게 같은 머리말에는 없어야 한다
        Check(!assembler.SharedSystemHead.Contains("도깨비") && !assembler.SharedSystemHead.Contains("잠깨비"), "공통 머리말에 '도깨비'·'잠깨비'가 없음");
        // 2) 흐려진 안부의 할 일: 남의 말 옮기는 꼴('…달라고 부탁하는 말을 한다') 없이, 직접 하는 부탁을 보이고 끝말은 요청마다 돈다. 보이는 꼴은 모두 화이트리스트가 받는다
        foreach (string clarity in new[] { "흐려짐", "재봉인" })
        {
            ReactionRequest ask = Status(5, clarity, "9");
            var tasks = new HashSet<string>();
            for (int v = 0; v < PromptAssembler.AskTaskEndings.Length; v++)
            {
                ask.Variation = v;
                string task = PromptAssembler.AskTask(ask);
                tasks.Add(task);
                Check(!task.Contains("달라고") && !task.Contains("부탁하는 말"), "할 일이 남의 말을 옮기는 꼴이 아님 ← " + task);
                string shown = task.Substring(task.IndexOf('\'') + 1, task.LastIndexOf('\'') - task.IndexOf('\'') - 1);
                Check(NpcLineChecks.IsCleanAsk(PromptAssembler.Starter(ask) + " " + shown), "할 일이 보여 준 부탁 꼴을 그대로 쓰면 화이트리스트를 통과 ← " + PromptAssembler.Starter(ask) + " " + shown);
            }
            Check(tasks.Count == PromptAssembler.AskTaskEndings.Length, clarity + ": 할 일의 끝말이 요청마다 돈다 (" + tasks.Count + "가지)");
        }
        Check(NpcLineChecks.IsCleanAsk("이왕이면 마저 닦아 줘.") && !NpcLineChecks.IsCleanAsk("깨워 달라고 부탁해."), "부분 회복의 '마저 닦아'는 받고, 지시문 옮김은 받지 않음");
        // 3) 첫 낱말만 쓴 대사는 거른다 (손님 단골 '자주', 손님 '마음껏 둘러봐') — 다음 첫 낱말로 다시 만든다
        ReactionRequest recall = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        recall.Variation = 0;
        Check(PromptAssembler.Starter(recall) == "자주", "시험 전제: 향산이 손님 단골 0번 첫 낱말은 '자주' ← " + PromptAssembler.Starter(recall));
        OutputCheck onlyStarter = validator.Check(Out("wander_recall", "player", "자주"), recall);
        Check(onlyStarter.Problem == OutputProblem.TooPlain && onlyStarter.Detail.Contains("첫 낱말만"), "첫 낱말 '자주'만 쓴 손님 단골 인사는 거름 ← " + onlyStarter.Problem + " " + onlyStarter.Detail);
        Expect(validator, Out("wander_recall", "player", "자주 와 줘서 고마워!"), recall, OutputProblem.None, "첫 낱말로 시작해 말을 이은 대사는 통과");
        ReactionRequest visit = Request(1, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        for (int v = 0; v < 6; v++)
        {
            visit.Variation = v;
            if (PromptAssembler.Starter(visit) == "이렇게")
            {
                OutputCheck visitOnly = validator.Check(Out("wander_greet", "player", "이렇게"), visit);
                Check(visitOnly.Problem == OutputProblem.TooPlain, "첫 낱말 '이렇게'만 쓴 손님 인사는 거름 ← " + visitOnly.Problem);
                Expect(validator, Out("wander_greet", "player", "이렇게 와 줘서 반가워!"), visit, OutputProblem.None, "'이렇게'에 반가움을 이으면 통과");
            }
            else
            {
                Expect(validator, Out("wander_greet", "player", "마음껏 둘러봐"), visit, OutputProblem.None, "그 요청의 첫 낱말이 아니면 첫 낱말만 검사에 걸리지 않음 (" + v + ")");
            }
        }
        // (세 번째 점검) 손님 첫 낱말에 그 자체로 문장인 말('마음껏 둘러봐'·'천천히 둘러봐')이 없다 — 모델이 그것만 써 다시 만들었고, 다시 만든 대사가 설명문이 되어 기본 대사로 넘어갔다
        foreach (int relicId in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, NoPersonaRelic })
        {
            string[] visitStarters = PromptAssembler.StartersFor(relicId, "visit");
            Check(!visitStarters.Any(w => w.Contains("둘러봐")), relicId + "번 손님 첫 낱말에 '둘러봐'가 없음 ← " + string.Join("/", visitStarters));
        }
        // 4) 자기를 남처럼 부른 말·말끝 감탄사
        Expect(validator, Out("greet", "player", "안녕, 도깨비가 기다렸어!"), Tap(8), OutputProblem.SelfName, "인사에서 자기를 '도깨비가'로 부르면 거름");
        Check(NpcLineChecks.SelfAsOther("다른 도깨비가 부러워하겠어.") == null && NpcLineChecks.SelfAsOther("도깨비들이랑 놀자!") == null, "다른 도깨비를 가리키는 말은 둠");
        Expect(validator, Out("thank_joyful", "player", "꼼꼼히 해줘서 정말 어머!"), Request(2, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful),
                OutputProblem.Incomplete, "감사 대사의 말끝에 감탄사('정말 어머!')가 붙으면 거름");
        Expect(validator, Out("thank_joyful", "player", "어머, 꼼꼼히 해줘서 정말 고마워!"), Request(2, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful),
                OutputProblem.None, "감탄사가 말 앞에 오면 통과");
        // 5) '오랜만이야'를 고칠 때 이미 있는 뜻의 말을 또 넣지 않고, 묻는 끝말의 '?'는 그대로 둔다
        Check(NpcLineChecks.FixNoRecord("왔구나, 오랜만이야, 반갑다") == "왔구나, 기다렸어, 반갑다", "'반갑다'가 있으면 '오랜만이야'를 '반가워'로 바꾸지 않음 ← " + NpcLineChecks.FixNoRecord("왔구나, 오랜만이야, 반갑다"));
        Check(NpcLineChecks.FixNoRecord("오랜만이야!") == "반가워!", "겹치는 말이 없으면 예전처럼 '반가워'");
        Check(NpcLineChecks.FixGreetingTail("킁킁, 왔네! 참새랑 술래잡기 할까?") == "킁킁, 왔네! 참새랑 술래잡기 할까?" && NpcLineChecks.FixGreetingTail("안녕, 반가워?") == "안녕, 반가워!",
                "인사의 '~할까?'는 묻는 말이라 두고, '반가워?'는 '!'로");
        // 6) (세 번째 점검) 선명할 때 안부의 할 일은 예전 문장 그대로 — 말할 꼴 둘을 보였더니 그 말을 옮겨 같은 대사가 되풀이됐다(S04 4건 중 3건 다시 만듦).
        //    그 문장을 옮긴 '선명해져 고마워'는 말투 다듬기가 나눈다
        ReactionRequest clearStatus = Status(5, "선명", "2");
        string clearTask = assembler.Build(clearStatus).User.Split('\n').FirstOrDefault(l => l.StartsWith("할 일")) ?? "";
        Check(clearTask == "할 일: 닦아 줘서 내 몸이 선명해져 고마운 마음을 한 문장으로 말한다", "선명할 때 안부의 할 일은 예전 문장 ← " + clearTask);
        string copied = NpcLineChecks.NormalizeSpeech("닦아 줘서 내 몸이 선명해져 고마워.", "반말");
        Check(copied == "닦아 줘서 내 몸이 선명해졌어, 고마워.", "할 일 문장을 옮긴 대사도 결과와 감사를 나눔 ← " + copied);
        // 7) 결과와 감사를 이은 말은 다듬기가 쉼표로 나눈다 — 한 문장 줄이기가 감사를 잘라 내지 않게 쉼표로
        string split = NpcLineChecks.NormalizeSpeech("몸이 선명해져서 정말 고마워.", "반말");
        Check(split == "몸이 선명해졌어, 정말 고마워.", "'선명해져서 정말 고마워'를 '선명해졌어, 정말 고마워'로 ← " + split);
        Check(NpcLineChecks.NormalizeSpeech("만져서 고마워", "반말") == "만져서 고마워", "'-어지다'가 아닌 '만져서'는 그대로");
        Check(NpcLineChecks.NormalizeSpeech("또 오네, 반가워!", "반말") == "또 왔네, 반가워!", "와 있는 상대에게 '또 오네'는 '또 왔네'로");
        Check(NpcLineChecks.FixLineFlow("이번에도 또 찾아와 줘서 반갑다!", "반말") == "이번에도 찾아와 줘서 반갑다!", "'이번에도 또'의 겹친 '또'를 뺌");
        string visitDays = "오늘, 어제, 3일 전, 5일 전, 9일 전, 12일 전, 20일 전";
        string recallFixed = NpcLineChecks.NormalizeSpeech("이번에도 오랜만에 찾아와 줘서 반갑다!", "반말", null, null, null, visitDays);
        Check(recallFixed == "이번에도 찾아와 줘서 반가워!", "단골의 '오랜만에'를 '또'로 고쳐도 '이번에도 또'가 남지 않음 ← " + recallFixed);
        Check(NpcLineChecks.FixLineFlow("호호반갑구나", "반말") == "호호, 반갑구나" && NpcLineChecks.FixLineFlow("호호호, 반가워", "반말") == "호호호, 반가워",
                "말머리 감탄사에 붙은 말을 띄움 ('호호호'는 둠)");
        // 8) 자기가 깃든 유물을 남의 물건처럼 부르면 거른다 ("이렇게 마패를 찾아줘서 반가워" — S22). '내 마패'·자기가 되는 말·실화는 둔다
        Expect(validator, Out("greet", "player", "왔구나, 이렇게 마패를 찾아줘서 반가워."), Tap(8), OutputProblem.SelfName, "인사에서 자기 유물을 '마패를'로 부르면 거름");
        Expect(validator, Out("greet", "player", "왔구나, 이렇게 찾아줘서 반가워."), Tap(8), OutputProblem.None, "유물 이름이 없으면 통과");
        Persona horse = personas.Find(8);
        Check(NpcLineChecks.RelicAsOther("내 마패가 반짝여!", horse, NpcActions.Greet) == null, "'내 마패'는 둠");
        Check(NpcLineChecks.RelicAsOther("이 마패는 나무에서 구리로 바뀌었어.", horse, NpcActions.TellStory) == null, "실화는 유물 이름을 말해도 둠");
        Check(NpcLineChecks.RelicAsOther("향로가 한결 예뻐졌어!", personas.Find(2), NpcActions.ThankJoyful) == "향로가", "'금동대향로'의 뒷부분 '향로'도 봄");
        Check(NpcLineChecks.RelicAsOther("반짝이는 나전칠기가 될 수 있었어!", personas.Find(6), NpcActions.ThankJoyful) == null, "자기가 무엇이 되는 말은 둠");
        Check(!NpcLineChecks.RelicWords(personas.Find(4)).Contains("석류"), "자기 것('석류')은 유물 이름 낱말에서 뺌");
        // 9) (세 번째 점검) 손님 태도는 지금 손님에게 맞는 마디만, 첫 방문은 '처음 온 친구에게' 없이 — 그 말을 옮겨 "처음 온 친구에게 반가워서 장난스럽게 인사한다"가 됐다
        ReactionRequest firstVisit = Request(4, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        firstVisit.Facts.Add(new Fact(NpcFactKeys.VisitDays, "오늘"));
        string firstUser = assembler.Build(firstVisit).User;
        Check(firstUser.Contains("친구를 대할 때: 장난으로 말을 거는 태도\n") && !firstUser.Contains("처음 온 친구에게 장난"), "첫 방문 손님 태도에 대상 말 없이 태도만 ← "
                + firstUser.Split('\n').FirstOrDefault(l => l.StartsWith("친구를 대할 때")));
        ReactionRequest regularVisit = Request(4, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderRecall);
        string regularUser = assembler.Build(regularVisit).User;
        Check(regularUser.Contains("친구를 대할 때: 석류 자랑\n") && !regularUser.Contains("처음 온") && !regularUser.Contains("자주 온"), "단골 손님 태도는 단골 마디만, 대상 말 없이 ← "
                + regularUser.Split('\n').FirstOrDefault(l => l.StartsWith("친구를 대할 때")));
        Check(PromptAssembler.VisitorAttitude("관심 없는 척하며 슬쩍 자랑하는 태도", false) == "관심 없는 척하며 슬쩍 자랑하는 태도"
                && PromptAssembler.VisitorAttitude("처음 보는 사람에게도 다가가는 반가운 태도", true) == "다가가는 반가운 태도", "한 마디 태도는 그대로(대상 말만 뗌)");
        // 10) 첫 방문 손님에게 지난 방문을 지어낸 '다시'·'또'를 지운다 — '또왔'으로 걸러 다시 만들지 않고, "오늘 다시 찾아와 줘서"가 그대로 띄워지지 않게
        string again = NpcLineChecks.NormalizeSpeech("옳지, 오늘 다시 찾아와 줘서 반갑다!", "반말", null, null, null, "오늘");
        Check(again == "옳지, 오늘 찾아와 줘서 반가워!", "첫 방문의 '다시 찾아와 줘서'에서 '다시'를 지움 ← " + again);
        Check(NpcLineChecks.FixLongAbsence("다시 와 줘!", "오늘") == "다시 와 줘!" && NpcLineChecks.FixLongAbsence("또 놀러 와.", "오늘") == "또 놀러 와.",
                "다음에 오라는 '다시 와 줘'·'또 놀러 와'는 둠");
        Check(NpcLineChecks.FixLongAbsence("또 왔구나, 반가워!", "오늘") == "왔구나, 반가워!", "첫 방문의 '또 왔구나'는 '왔구나'로 (예전에는 기록과 어긋남으로 다시 만들었다)");
        Check(NpcLineChecks.FixLongAbsence("또 왔구나, 반가워!", "오늘, 3일 전") == "또 왔구나, 반가워!", "다시 온 손님의 '또 왔구나'는 둠");
        // 11) 첫 낱말 앞에 붙은 글자를 뗀다 ("후훨씬 더 신나!" — S33 #4). 한 글자 첫 낱말('와')은 '우와'를 건드리지 않게 보지 않는다
        Check(NpcLineChecks.FixStarterPrefix("후훨씬 더 신나!", "훨씬") == "훨씬 더 신나!", "'후훨씬'의 '후'를 뗌");
        Check(NpcLineChecks.FixStarterPrefix("우와, 신나!", "와") == "우와, 신나!" && NpcLineChecks.FixStarterPrefix("훨씬 더 신나!", "훨씬") == "훨씬 더 신나!"
                && NpcLineChecks.FixStarterPrefix("훨씬나은 하루", "훨씬") == "훨씬나은 하루", "첫 낱말이 한 글자이거나 이미 맨 앞이면 둠");
        ReactionRequest care3 = Request(3, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        // 개굴이 정화 첫 낱말에서 '훨씬'이 빠져 예전 조건(Starter == "훨씬")은 돌지 않았다 — 지금 있는 '고마워'로 보고, 그 첫 낱말이 실제로 골리는지도 본다 (CodeRabbit 리뷰)
        bool prefixPicked = false;
        for (int v = 0; v < 6 && !prefixPicked; v++)
        {
            care3.Variation = v;
            if (PromptAssembler.Starter(care3) == "고마워")
            {
                prefixPicked = true;
                OutputCheck prefixed = validator.Check(Out("thank_joyful", "player", "후고마워, 정말 개운해!"), care3);
                Check(prefixed.Problem == OutputProblem.None && prefixed.Line == "고마워, 정말 개운해!", "검사에서도 첫 낱말 앞 글자를 떼고 통과 ← " + prefixed.Problem + " " + prefixed.Line);
            }
        }
        Check(prefixPicked, "개굴이 정화 요청 번호 여섯 가운데 첫 낱말 '고마워'를 고르는 번호가 있음");

        // 12) (네 번째 점검 — 근본 원인) 같은 오류가 다듬기를 늘려도 되풀이된 까닭은 프롬프트에 있었다:
        //   ① 모델이 읽는 글이 상대를 3인칭 명사로 적었다 — "발굴자가 아침에 찾아왔다", "3일 전 도윤에게 …", "처음 온 친구가 와 있다", "상대에게 …".
        //      2.1B 모델은 그 구절을 그대로 옮긴다: 호칭 3인칭(owner_to_call 이 들어간 11-17 21:27 시험부터 0 → 10건), "도윤도 내 자개…", 무대 지시 "처음 온 친구에게 반가워서
        //      장난스럽게 인사한다"(설명문 대사는 모두 이 구절을 품었다), 지난 결과 7,130건에서 "처음 온" 72건·"최근 이 상대와 있었던 일" 14건.
        //   ② 할 일이 까닭 없이 감정만 시켰다 — "찾아온 상대에게 반가운 마음을…", 대사 줄 ", 첫 낱말로 시작해 반가운 마음을 말한다". 모델이 까닭을 지어내 '오랜만'을 붙였다
        //      (이 문구가 들어간 11-17 저녁부터 탭 인사 원본의 오랜만 20건 중 0~1 → 12~17건, 12-04 13:38 에 36건 중 17건 · 손님 32건 중 20건). 그 뒤 고침이 늘어 다듬음이 80%가 됐다.
        //   고침: 모델이 읽는 글(상황·기억·할 일·손님 태도)에서 상대 명사를 떼고 주어 없는 한국어로(NpcLineChecks.ModelView), 인사의 할 일에 까닭을 적는다("보러 와 줘서 반가운 마음을").
        //   ModelView 를 OwnerToCall 로 되돌리거나 할 일·대사 줄을 옛 문구로 되돌리면 아래가 실패한다
        var rootBuilder = new NpcContextBuilder(personas);
        var rootAssembler = new PromptAssembler(personas, actions);
        var partnerNoun = new System.Text.RegularExpressions.Regex("(?<![가-힣])(?:주인|도윤|발굴자|상대|친구)(?:님)?(?:께서|께|에게|한테|이랑|이|가|은|는|을|를|의|도|과|와|랑)(?![가-힣])");
        var rootOffenders = new List<string>();
        var groundless = new List<string>();
        int rootPrompts = 0;
        foreach (Persona persona in personas.personas)
        {
            var inputs = new List<NpcContextInput>();
            NpcContextInput morning = Owner(persona.relicId, NpcInputs.Tap, "CLEAR", 2);
            morning.Now = Today.AddHours(8);
            inputs.Add(morning);
            inputs.Add(Owner(persona.relicId, NpcInputs.Tap, "CLEAR", 2));
            foreach (string clarity in new[] { "CLEAR", "FADED", "RESEALED" })
            {
                foreach (int days in new[] { 2, 9, 16 })
                {
                    inputs.Add(Owner(persona.relicId, NpcInputs.Care, clarity, days));
                    inputs.Add(Owner(persona.relicId, NpcInputs.AskStatus, clarity, days));
                }
            }
            inputs.Add(Owner(persona.relicId, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다")));
            inputs.Add(Owner(persona.relicId, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(3, NpcActions.AnswerStatus, "주인에게 내 자개가 공들인 거라고 자랑했다")));
            inputs.Add(Guest(persona.relicId, NpcInputs.Visit, 1));
            inputs.Add(Guest(persona.relicId, NpcInputs.Visit, 7));
            foreach (NpcContextInput input in inputs)
            {
                foreach (bool named in new[] { false, true })
                {
                    ReactionRequest built = rootBuilder.Build(input).Request;
                    if (named)
                    {
                        built.Nickname = "도윤";
                        built.Intimacy = NpcAddress.NicknameLevel;
                    }
                    for (int v = 0; v < 6; v++)
                    {
                        built.Variation = v;
                        NpcPrompt prompt = rootAssembler.Build(built);
                        if (prompt == null)
                        {
                            continue;
                        }
                        rootPrompts++;
                        foreach (string row in prompt.User.Split('\n'))
                        {
                            // 호칭을 알려 주는 줄(지금 상대·호칭)과 주인 태도의 비유("친한 친구를 대하듯")는 상대를 가리키는 글이 아니다
                            if (row.StartsWith("지금 상대:") || row.StartsWith("호칭:") || row.StartsWith("대하는 태도:"))
                            {
                                continue;
                            }
                            int colon = row.IndexOf(": ");
                            string body = colon >= 0 ? row.Substring(colon + 2) : row;
                            if (partnerNoun.IsMatch(body))
                            {
                                rootOffenders.Add(persona.relicId + "/" + input.Input + (named ? "/도윤" : "") + ": " + row);
                            }
                            if ((row.StartsWith("할 일:") && System.Text.RegularExpressions.Regex.IsMatch(row, "(반가운|기쁜|신나는) 마음")
                                    && !System.Text.RegularExpressions.Regex.IsMatch(row, "[가-힣](서|라|니) (반가운|기쁜|신나는) 마음")) || (row.StartsWith("대사:") && row.Contains("마음")))
                            {
                                groundless.Add(persona.relicId + "/" + input.Input + ": " + row);
                            }
                        }
                    }
                }
            }
        }
        Check(rootPrompts > 1000 && rootOffenders.Count == 0, "모델이 읽는 글에 상대를 3인칭 명사(주인·호칭·상대·친구 + 조사)로 두지 않음 (프롬프트 " + rootPrompts + "개) ← "
                + string.Join(" / ", rootOffenders.Distinct().Take(4).ToArray()));
        Check(groundless.Count == 0, "인사의 할 일은 반가운 까닭(와 줘서·얼굴이라·와 주니)과 함께, 대사 줄은 감정을 시키지 않음 ← " + string.Join(" / ", groundless.Distinct().Take(3).ToArray()));
        // 저장하는 글은 그대로: 상황·기억은 캐시 열쇠(NpcLineCache)와 기록 검사가 읽으므로 프롬프트에 실을 때만 바꾼다
        ReactionRequest keptTap = rootBuilder.Build(morning0()).Request;
        Check(keptTap.Situation == "주인이 아침에 찾아왔다." && rootBuilder.Build(Guest(8, NpcInputs.Visit, 7)).Request.Situation == "최근 30일 동안 7번 온 친구가 와 있다.",
                "요청의 상황 문장은 그대로 (프롬프트에서만 주어를 뗌) ← " + keptTap.Situation);
        Check(NpcLineChecks.ModelView("주인이 아침에 찾아왔다.", "도윤") == "아침에 찾아왔다."
                && NpcLineChecks.ModelView("처음 온 친구가 와 있다.", null) == "처음 구경 왔다."
                && NpcLineChecks.ModelView("최근 30일 동안 12번 온 친구가 와 있다.", null) == "최근 30일 동안 12번 구경 왔다."
                && NpcLineChecks.ModelView("주인에게 내 자개가 공들인 거라고 자랑했다", "도윤") == "내 자개가 공들인 거라고 자랑했다"
                && NpcLineChecks.ModelView("주인공과 집주인은 그대로", "도윤") == "주인공과 집주인은 그대로",
                "모델용 글: 상대 명사와 조사를 떼고 주어 없이 ('주인공'·'집주인'은 그대로)");
        // 상황을 옮긴 대사는 모델이 읽은 글(주어 없는 것)로도 잡는다
        Check(NpcLineChecks.CopiedFromSituation("최근 30일 동안 7번 구경 왔다", "최근 30일 동안 7번 온 친구가 와 있다.", null) != null,
                "모델이 읽은 상황 글을 옮긴 대사도 상황 옮기기로 잡음");
    }

    private static void CheckRecallPrompt(PersonaCatalog personas, ActionCatalog actions, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-04 15:29 시험 반영: 지난 대화 안부의 설명문 ===");
        // 13) 지난 대화 안부: 상황에 "너는 3일 전 … 자랑했던 일이 떠올랐다."를 함께 실었더니 모델이 그 설명문을 말로 옮겼다 ("너는 … 떠올랐어" → 대명사 다듬기로
        //     "도윤은 3일 전 내 자개가 공들인 거라고 자랑했던 일이 떠올랐어.", S14 4건 8번 시도가 모두 상황 옮기기). 기억 줄이 있으면 그 문장은 싣지 않는다
        var builder = new NpcContextBuilder(personas);
        var assembler = new PromptAssembler(personas, actions);
        var leaks = new List<string>();
        int recallPrompts = 0;
        foreach (Persona persona in personas.personas)
        {
            foreach (MemoryEntry memory in new[]
            {
                new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다"),
                new MemoryEntry(2, NpcActions.AnswerStatus, "주인에게 내 자개가 공들인 거라고 자랑했다"),
                new MemoryEntry(1, NpcActions.TellStory, "자개 이야기")
            })
            {
                NpcContext context = builder.Build(Owner(persona.relicId, NpcInputs.AskStatus, "CLEAR", 5, memory));
                if (context.KeyFact != "recall")
                {
                    leaks.Add(persona.relicId + ": 지난 대화 안부가 아님 (" + context.KeyFact + ")");
                    continue;
                }
                for (int v = 0; v < 3; v++)
                {
                    context.Request.Variation = v;
                    NpcPrompt prompt = assembler.Build(context.Request);
                    recallPrompts++;
                    string situationRow = prompt.User.Split('\n').First(r => r.StartsWith("상황:"));
                    if (situationRow.Contains("떠올랐") || situationRow.Contains("너는") || !prompt.User.Contains("기억:\n- "))
                    {
                        leaks.Add(persona.relicId + ": " + situationRow);
                    }
                }
                if (!context.Request.Situation.Contains("떠올랐다"))
                {
                    leaks.Add(persona.relicId + ": 요청의 상황 문장이 바뀜 ← " + context.Request.Situation);
                }
            }
        }
        Check(recallPrompts > 0 && leaks.Count == 0, "지난 대화 안부: 기억 줄이 있으면 상황에 '너는 … 떠올랐다' 설명문을 싣지 않음, 요청의 상황 문장은 그대로 (프롬프트 "
                + recallPrompts + "개) ← " + string.Join(" / ", leaks.Take(3).ToArray()));
        Check(PromptAssembler.DropRecallSentence("안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다.") == "안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다."
                && PromptAssembler.DropRecallSentence("너는 사흘 전 옻칠 자개 이야기를 들려줬던 일이 떠올랐다.") == "너는 사흘 전 옻칠 자개 이야기를 들려줬던 일이 떠올랐다.",
                "떠올림 설명문만 뺌 (상태 문장은 그대로, 뺄 것뿐이면 그대로 둠)");
        // 그래도 설명문을 옮긴 대사는 띄우지 않는다 (15:29 시험에서도 걸렀다)
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        ReactionRequest recall = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(3, NpcActions.AnswerStatus, "주인에게 내 자개가 공들인 거라고 자랑했다"))).Request;
        recall.Nickname = "도윤";
        recall.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck narrated = validator.Check(Out("recall_talk", "player", "너는 3일 전 내 자개가 공들인 거라고 자랑했던 일이 떠올랐어."), recall);
        Check(narrated.Problem != OutputProblem.None, "설명문을 옮긴 대사는 거름 ← " + narrated.Problem + " " + narrated.Line);
    }

    private static void CheckGreetRotation(PersonaCatalog personas, ActionCatalog actions)
    {
        Console.WriteLine("=== 2026-12-04 15:29 시험 반영: 인사 뜻 돌려 쓰기·오랜만의 관리 ===");
        // 14) 인사의 뜻을 하나로 두자 모델이 그 말을 그대로 옮겨 단골 20건 중 19건이 "또 와 줘서 고마워/반가워"로 같아졌다(S25 반복으로 기본 대사 2건).
        //     뜻 셋(meanings)을 첫 낱말처럼 (번호 + 유물 번호)로 돌려 쓴다 — 이웃한 번호(다시 만들기 = 번호 + 1)는 늘 다른 뜻을 받는다
        var assembler = new PromptAssembler(personas, actions);
        var problems = new List<string>();
        foreach (string actionId in new[] { NpcActions.Greet, NpcActions.WanderGreet, NpcActions.WanderRecall })
        {
            ActionDefinition action = actions.Find(actionId);
            if (action == null || action.meanings == null || action.meanings.Count < 3 || action.meanings[0] != action.meaning)
            {
                problems.Add(actionId + ": 뜻이 셋 이상이고 첫째가 meaning 과 같아야 함");
                continue;
            }
            foreach (Persona persona in personas.personas)
            {
                InteractionMode mode = actionId == NpcActions.Greet ? InteractionMode.Owner : InteractionMode.Visitor;
                ReactionRequest request = Request(persona.relicId, mode, actionId == NpcActions.Greet ? NpcInputs.Tap : NpcInputs.Visit, actionId);
                var seen = new List<string>();
                for (int v = 0; v < 6; v++)
                {
                    request.Variation = v;
                    string task = assembler.TaskMeaning(request);
                    request.Variation = v + 1;
                    if (task == assembler.TaskMeaning(request))
                    {
                        problems.Add(persona.relicId + "/" + actionId + ": 번호 " + v + "와 " + (v + 1) + "의 뜻이 같음");
                    }
                    request.Variation = v;
                    if (!assembler.Build(request).User.Contains("할 일: " + task + "\n"))
                    {
                        problems.Add(persona.relicId + "/" + actionId + ": 프롬프트의 할 일이 고른 뜻이 아님");
                    }
                    if (!seen.Contains(task))
                    {
                        seen.Add(task);
                    }
                }
                if (seen.Count != action.meanings.Count)
                {
                    problems.Add(persona.relicId + "/" + actionId + ": 번호 여섯이 뜻 " + seen.Count + "개만 씀");
                }
            }
        }
        // 단골 첫 낱말에 이미 '또·다시·자주·이번에도'가 있다 — 뜻에 또 넣으면 "이번에도 또 와 줘서"가 된다
        var recallAction = actions.Find(NpcActions.WanderRecall); // 없으면 위의 진단(problems)이 남는다 — 여기서 멈추지 않는다 (CodeRabbit 리뷰)
        foreach (string meaning in recallAction != null && recallAction.meanings != null ? recallAction.meanings : new List<string>())
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(meaning, "(?<![가-힣])(또|다시|자주|이번에도)(?![가-힣])"))
            {
                problems.Add("단골 뜻에 다시 왔다는 말: " + meaning);
            }
        }
        Check(problems.Count == 0, "인사 뜻 셋을 번호로 돌려 씀 (이웃한 번호는 다른 뜻, 여섯 번호가 셋을 모두 씀) ← " + string.Join(" / ", problems.Take(3).ToArray()));

        // 15) 오랜만의 관리: '마지막 관리(며칠 전)' 사실 줄을 싣는 프롬프트의 상황에는 '오랜만에'를 싣지 않는다 — 주어를 뗀 "오랜만에 관리해 주었다."를 모델이
        //     대사 첫머리로 옮겨 첫 낱말을 버렸다(S09 4건 모두 "오랜만에 관리해 줘서 정말 고마워", 기본 대사 3건)
        var builder = new NpcContextBuilder(personas);
        NpcContext longCare = builder.Build(Owner(2, NpcInputs.Care, "CLEAR", 15));
        string longUser = assembler.Build(longCare.Request).User;
        Check(longCare.Request.Situation.Contains("오랜만에 관리해 주었다") && longUser.Contains("상황: 관리해 주었다.") && !longUser.Contains("오랜만")
                && longUser.Contains("마지막 관리"),
                "오랜만의 관리: 사실 줄이 있으면 상황에 '오랜만에'를 싣지 않음 (요청의 상황 문장은 그대로) ← " + longUser.Split('\n').FirstOrDefault(r => r.StartsWith("상황:")));
        ReactionRequest noFact = Request(2, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        noFact.Situation = "주인이 오랜만에 관리해 주었다.";
        Check(assembler.Build(noFact).User.Contains("상황: 오랜만에 관리해 주었다."), "사실 줄이 없으면 '오랜만에'는 그대로 (오래됐다는 것을 알릴 곳이 상황뿐)");
        Check(PromptAssembler.DropLongGap("오랜만에 관리해 주었다. 너는 아직 흐리다.") == "관리해 주었다. 너는 아직 흐리다."
                && PromptAssembler.DropLongGap("오랜만에 찾아왔다.") == "오랜만에 찾아왔다.", "'오랜만에 관리해 주었다'의 '오랜만에'만 뺌");
    }

    private static void CheckReview1657(PersonaCatalog personas, ActionCatalog actions, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-04 16:57 시험 제3자 점검 ===");
        // 16) '함께라서 기쁜 마음' 뜻은 누구와 함께인지를 채우게 해 "도윤이랑 함께라서"(상대를 3인칭으로)·"아침에 함께라서 기쁘고"를 냈고 32건 중 6건이 '함께라서'로 같아졌다.
        //     뜻에는 함께할 상대를 채워야 하는 말을 쓰지 않는다
        var badMeanings = new List<string>();
        foreach (string actionId in new[] { NpcActions.Greet, NpcActions.WanderGreet, NpcActions.WanderRecall })
        {
            foreach (string meaning in actions.Find(actionId).meanings)
            {
                if (meaning.Contains("함께") || meaning.Contains("같이"))
                {
                    badMeanings.Add(actionId + ": " + meaning);
                }
            }
        }
        Check(badMeanings.Count == 0, "인사 뜻에 함께할 상대를 채워야 하는 말이 없음 ← " + string.Join(" / ", badMeanings.ToArray()));

        // 17) 꾸밈말 뒤의 '친구야'는 부르는 말이 아니라 서술이다 — "환영해, 처음 찾아준 친구야, 반가워."가 "처음 찾아준 발굴자,"로 바뀌었다 (S29)
        string modified = NpcLineChecks.UnifyPlayerCall("환영해, 처음 찾아준 친구야, 반가워.", NpcAddress.Stranger, null);
        string vocative = NpcLineChecks.UnifyPlayerCall("친구야, 반가워.", NpcAddress.Stranger, null);
        Check(modified == "환영해, 처음 찾아준 친구야, 반가워." && vocative != "친구야, 반가워.",
                "꾸밈말 뒤의 '친구야'는 그대로, 맨 앞의 부르는 말은 바꿈 ← " + modified + " / " + vocative);

        // 18) 금칙어 두 갈래 넓히기: '반가워서 … 불렀네'(사이에 말이 끼면 빠졌다, S22)와 손님을 3인칭으로 가리키는 "처음 온 친구가 구경만 하네"(S39)
        var filter = new NpcLineFilter(forbidden);
        var missed = new List<string>();
        foreach (string line in new[] { "어흠, 반가워서 어쩔 줄 모르는 마음에 아침부터 활기차게 불렀네.", "끼끼, 오늘 처음 온 친구가 구경만 하네.", "자주 온 친구는 반가워." })
        {
            if (filter.IsAllowed(line))
            {
                missed.Add("못 거름: " + line);
            }
        }
        foreach (string line in new[] { "반가워서 날 불렀구나.", "반가워서 나를 불렀어?", "처음 온 친구야, 반가워.", "처음 온 친구가 너구나!", "구경 와 줘서 반가워." })
        {
            ForbiddenMatch hit = filter.Find(line);
            if (hit != null)
            {
                missed.Add("잘못 거름: " + line + " (" + hit.Text + ")");
            }
        }
        Check(missed.Count == 0, "'반가워서 … 불렀'·손님을 3인칭으로 가리키는 말을 거르고, 부르는 말·'날 불렀'은 둠 ← " + string.Join(" / ", missed.ToArray()));

        // 19) 지난 대화 안부: 기억의 일을 말하는 것이 할 일인데, 프롬프트에 싣지 않는 떠올림 문장과 견줘 '상황 옮기기'로 걸러 S14 가 거의 늘 기본 대사였다
        //     ("3일 전, 내 자개가 공들인 거라고 자랑했지."). 떠올림 문장을 뺀 상황과 견준다. 설명문("너는 … 떠올랐어")은 13)처럼 여전히 거른다
        var builder = new NpcContextBuilder(personas);
        var validator = new NpcOutputValidator(filter, personas);
        ReactionRequest recall = builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", 5, new MemoryEntry(3, NpcActions.AnswerStatus, "주인에게 내 자개가 공들인 거라고 자랑했다"))).Request;
        recall.Nickname = "도윤";
        recall.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck restated = validator.Check(Out("recall_talk", "player", "3일 전, 내 자개가 공들인 거라고 자랑했지."), recall);
        OutputCheck narrated = validator.Check(Out("recall_talk", "player", "너는 3일 전 내 자개가 공들인 거라고 자랑했던 일이 떠올랐어."), recall);
        Check(restated.Problem == OutputProblem.None && narrated.Problem != OutputProblem.None,
                "지난 대화 안부: 기억의 일을 말한 대사는 통과, 설명문은 거름 ← " + restated.Problem + " " + restated.Line + " / " + narrated.Problem);
        // 기억이 없는 장면의 상황 옮기기는 그대로 거른다
        ReactionRequest care = Request(2, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        care.Situation = "주인이 오래 흐려진 몸을 정성껏 닦아 관리해 주었다.";
        OutputCheck carCopy = validator.Check(Out("thank_joyful", "player", "오래 흐려진 몸을 정성껏 닦아 관리해 줬네."), care);
        Check(carCopy.Problem != OutputProblem.None, "기억이 없는 장면에서 상황을 옮긴 대사는 그대로 거름 ← " + carCopy.Problem + " " + carCopy.Line);
    }

    private static void CheckReview1958(PersonaCatalog personas, ActionCatalog actions, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-04 19:58 시험 점검 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 20) 따옴표: 토큰 한도에서 끊긴 "개운하게 발굴자에게 흙투성이가 된 내 모습을 보여주며, '와! 진짜 신기하지"를 따옴표 안의 "'와!"에서 잘라
        //     지문 조각 "개운해, 흙투성이가 된 내 모습을 보여주며, '와!"를 띄웠다 (S33 #2). 따옴표 안의 부호는 문장 끝이 아니고(검사기도 NpcLineChecks 의 문장 끝을 쓴다),
        //     닫히지 않은 따옴표가 남은 대사는 끊긴 지문이다. 낱말을 짚는 따옴표('변고양이'라고 불렸대)는 기본 대사에도 있어 그대로 둔다
        Check(NpcLineChecks.KeepOneSentence("기뻐서 '와! 고마워' 했어.", false) == "기뻐서 '와! 고마워' 했어."
                && NpcLineChecks.KeepOneSentence("정말 개운해. 관리해 줘서 고마워!", false) == "관리해 줘서 고마워!",
                "따옴표 안의 느낌표에서는 문장을 가르지 않음 (따옴표 밖은 그대로 가름)");
        ReactionRequest care3 = Request(3, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        var quoteLeaks = new List<string>();
        for (int v = 0; v < 6; v++)
        {
            care3.Variation = v;
            string starter = PromptAssembler.Starter(care3);
            foreach (string raw in new[]
            {
                starter + " 발굴자에게 흙투성이가 된 내 모습을 보여주며, '와! 진짜 신기하지",
                starter + " 보여줄게, '와!"
            })
            {
                OutputCheck quoted = validator.Check(Out("thank_joyful", "player", raw), care3);
                if (quoted.Problem == OutputProblem.None)
                {
                    quoteLeaks.Add(quoted.Line);
                }
            }
        }
        OutputCheck plain = validator.Check(Out("thank_joyful", "player", "개운해, 관리해 줘서 고마워!"), care3);
        Check(filter.Find("있잖아! 날 그린 변상벽은 고양이를 하도 잘 그려서 '변고양이'라고 불렸대! 히힛.") == null, "낱말을 짚는 닫힌 따옴표는 거르지 않음");
        Check(quoteLeaks.Count == 0 && plain.Problem == OutputProblem.None && filter.Find("개운해, 흙투성이가 된 내 모습을 보여주며, '와!") != null,
                "닫히지 않은 따옴표가 남은 대사는 끊겼든 끝났든 거름, 보통 대사는 통과 ← " + string.Join(" / ", quoteLeaks.Take(2).ToArray()) + " / " + plain.Problem);

        // 21) 반말에 남은 높임 의문: "어서 오세요, 할 일 있으신가요?"의 '요'만 떼어 "할 일 있으신가!"가 거북이 탭 인사로 나갔다 (S26 #1)
        var honorLeaks = new List<string>();
        foreach (Persona persona in personas.personas)
        {
            ReactionRequest tap = Request(persona.relicId, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
            OutputCheck honored = validator.Check(Out("greet", "player", "어서 오세요, 할 일 있으신가요?"), tap);
            if (honored.Problem == OutputProblem.None)
            {
                honorLeaks.Add(persona.relicId + ": " + honored.Line);
            }
        }
        Check(honorLeaks.Count == 0, "반말 도깨비에 남은 높임 의문 '-신가'를 거름 ← " + string.Join(" / ", honorLeaks.Take(3).ToArray()));
    }

    private static void CheckReview2359(PersonaCatalog personas, ActionCatalog actions, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-04 23:59 시험 점검 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 22) 첫 낱말은 그것만으로 마디가 끝나는 말이어야 한다. '훨씬'(비교할 대상을 지어냄)·'드디어'(오래 기다린 사정)·'이번에도'(다시와 겹침)·'어서'(혼자 못 씀)는
        //     뒤를 정해 버려 "훨씬 개운하게 관리해 줘서"·"드디어 찾아와서 기다렸어"·"이번에도 다시"·"어서 반가워"를 낳았다
        var bound = new List<string>();
        foreach (int relicId in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })
        {
            foreach (string key in new[] { "tap", "visit", "recall", "clear" })
            {
                foreach (string w in PromptAssembler.StartersFor(relicId, key))
                {
                    if (w == "훨씬" || w == "드디어" || w == "이번에도" || w == "어서")
                    {
                        bound.Add(relicId + "/" + key + " " + w);
                    }
                }
            }
        }
        Check(bound.Count == 0, "첫 낱말에 뒤를 정해 버리는 낱말(훨씬·드디어·이번에도·어서)이 없음 ← " + string.Join(" / ", bound.Take(4).ToArray()));

        // 23) 고쳐 쓰기
        Check(NpcLineChecks.PlayerPronounsToName("아침 햇살에 빛나는 네 미소가 너무 반가워.", "도윤") == "아침 햇살에 빛나는 미소가 너무 반가워.",
                "꾸밈을 받는 '네'(네 미소)는 이름으로 바꾸지 않고 뺌 (\"빛나는 도윤 미소\"가 되지 않게)");
        Check(NpcOutputValidator.FitSentences("자주 찾아와줘서 정말 고마워, 오늘도 기분 좋게 구경해 줘서 너무 신나!", 16, false) == "자주 찾아와줘서 정말 고마워!",
                "쉼표 앞 마디를 쓸 때 버린 마디의 끝 부호를 붙임");
        Check(NpcLineChecks.FixLineFlow("이번에도 다시 보니 반갑다.", "반말") == "이번에도 보니 반갑다."
                && NpcLineChecks.FixLineFlow("또 다시 와 줬구나.", "반말") == "또 와 줬구나.", "'이번에도·또·자주 다시'의 겹친 '다시'를 뺌");
        Check(NpcLineChecks.FixLineFlow("덕분에 더 빛날 수 있을 것 같아 고마워.", "반말") == "덕분에 더 빛날 수 있을 것 같아, 고마워."
                && NpcLineChecks.FixLineFlow("드디어 만나게 되어 반가워.", "반말") == "드디어 만나게 되어 반가워.",
                "끝난 말에 붙은 '고마워·반가워' 앞에 쉼표를 넣음 ('되어 반가워'처럼 이어지는 말은 그대로)");
        Check(NpcLineChecks.FixStatementQuestion("이번에도 보니 반갑다, 도윤아?") == "이번에도 보니 반갑다, 도윤아!"
                && NpcLineChecks.FixStatementQuestion("어디 갔다 왔니, 도윤아?") == "어디 갔다 왔니, 도윤아?", "평서문 뒤 부르는 말에 붙은 물음표를 느낌표로 (묻는 말은 그대로)");
        Check(NpcLineChecks.FixNameVocative("끼끼, 반갑다, 도윤이!", "도윤") == "끼끼, 반갑다, 도윤아!"
                && NpcLineChecks.FixNameVocative("도윤이 왔네!", "도윤") == "도윤이 왔네!"
                && NpcLineChecks.FixNameVocative("반갑다, 하늘이!", "하늘") == "반갑다, 하늘아!"
                && NpcLineChecks.FixNameVocative("반갑다, 발굴자!", NpcAddress.Stranger) == "반갑다, 발굴자!", "쉼표 뒤 말끝의 '도윤이'를 부르는 꼴 '도윤아'로 (주어는 그대로)");

        // 24) 거르기
        Check(NpcLineChecks.GreetingProbe("어흠, 아침부터 웬일이야?", NpcActions.Greet) != null
                && NpcLineChecks.GreetingProbe("킁킁, 도윤아, 언제 오는 거야?", NpcActions.Greet) != null
                && NpcLineChecks.GreetingProbe("끼끼, 이렇게 빨리 찾을 줄이야!", NpcActions.Greet) != null
                && NpcLineChecks.GreetingProbe("안녕, 찾아와 줘서 고마워.", NpcActions.Greet) == null, "인사에 남은 '웬일·언제 오·빨리' 캐묻기를 거름");
        List<KeyValuePair<string, int>> lastNight = NpcLineChecks.DayRefs("어흠, 어젯밤에 잠도 못 자고 기다렸어", false);
        Check(lastNight.Count == 1 && lastNight[0].Value == 1, "'어젯밤'을 하루 전으로 읽음");
        Check(NpcLineChecks.EmptyContent("킁킁, 도윤아.", "도윤") && NpcLineChecks.EmptyContent("끼끼, 도윤아!", "도윤")
                && !NpcLineChecks.EmptyContent("킁킁, 도윤아, 반가워.", "도윤"), "감탄사·부르는 말뿐인 대사를 알아봄");
        Persona turtle = personas.Find(1);
        Persona frog = personas.Find(3);
        Check(NpcLineChecks.RoleSwap("덕분에 고마워, 손주처럼 챙겨줘서 정말 힘이 났어.", turtle) != null
                && NpcLineChecks.RoleSwap("내 흙투성이를 닦아줘서 고마워!", frog) == null
                && NpcLineChecks.RoleSwap("깨끗하게 다듬어줘서 고마워.", turtle) == null, "성격 글의 내 몸가짐(손주처럼 챙긴다)을 상대가 해 준 일로 바꾼 말을 거름");
        Check(NpcLineChecks.DoubleAdverb("개운하게 씩씩하게 관리받아서 몸이 선명해졌어") != null
                && NpcLineChecks.DoubleAdverb("깨끗하게 관리하게 해 줘서 고마워") == null, "'-하게' 꾸밈말 겹침을 거름 (시킴말은 그대로)");
        Check(filter.Find("어흠, 구경 온 너희 덕분에 내가 신이 났네!") != null && filter.Find("어흠, 구경 온 지 벌써 7번이나 되는 단골이네!") != null
                && filter.Find("어흠, 구경 와 줘서 고맙네!") == null, "한 사람에게 '너희'·'온 지 N번'을 거름");

        ReactionRequest care1 = Request(1, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankCalm, NpcActions.ThankJoyful);
        OutputCheck swapped = validator.Check(Out("thank_calm", "player", "덕분에 고마워, 손주처럼 챙겨줘서 정말 힘이 났어."), care1);
        OutputCheck kind = validator.Check(Out("thank_calm", "player", "깨끗하게 다듬어줘서 고마워."), care1);
        Check(swapped.Problem != OutputProblem.None && kind.Problem == OutputProblem.None, "검사기가 내 몸가짐을 뒤바꾼 감사를 거르고 보통 감사는 통과 ← " + swapped.Problem + " / " + kind.Problem);

        ReactionRequest tap8 = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap8.Nickname = "도윤";
        tap8.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck empty = validator.Check(Out("greet", "player", "킁킁, 도윤아."), tap8);
        OutputCheck greeting = validator.Check(Out("greet", "player", "드디어 나타났다, 도윤아!"), tap8);
        Check(empty.Problem != OutputProblem.None && greeting.Problem == OutputProblem.None, "검사기가 감탄사·부르는 말뿐인 인사를 거르고 보통 인사는 통과 ← " + empty.Problem + " / " + greeting.Problem);
        ReactionRequest tap4 = Request(4, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap4.Nickname = "도윤";
        tap4.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck vocative = validator.Check(Out("greet", "player", "끼끼, 반갑다, 도윤이!"), tap4);
        OutputCheck calledQ = validator.Check(Out("greet", "player", "끼끼, 정말 반갑다, 도윤아?"), tap4);
        Check(vocative.Problem == OutputProblem.None && vocative.Line == "끼끼, 반가워, 도윤아!" && calledQ.Line == "끼끼, 정말 반가워, 도윤아!",
                "검사기를 거친 대사에서 '도윤이!'→'도윤아!', 평서문 부름의 '?'→'!' ← " + vocative.Line + " (" + vocative.Problem + ") / " + calledQ.Line);

        ReactionRequest care6 = Request(6, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        OutputCheck friend = validator.Check(Out("thank_joyful", "player", "정말 고마워, 내 친구야!"), care6);
        OutputCheck doubled = validator.Check(Out("thank_joyful", "player", "개운하게 씩씩하게 관리받아서 몸이 선명해졌어, 너무 고마워!"), care6);
        Check(friend.Problem != OutputProblem.None && doubled.Problem != OutputProblem.None, "검사기가 주인을 '친구야'로 부른 말과 꾸밈말 겹침을 거름 ← " + friend.Problem + " / " + doubled.Problem);
        Check(NpcLineChecks.OwnerAsFriend("어서 와, 내 친구야!") != null && NpcLineChecks.OwnerAsFriend("친구들과 놀았어.") == null, "'친구야' 부름만 알아봄");
    }

    private static void CheckReview1205(PersonaCatalog personas, ActionCatalog actions, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-05 '-다' 끝·조사 점검 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 25) 문장 끝 '-다': 마음 말("반갑다")은 말투 다듬기가 '-어'로 바꾸고, 그 밖의 '-다'(설명·지문·상태를 옮긴 말)는 거른다
        ReactionRequest tap8 = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        OutputCheck glad = validator.Check(Out("greet", "player", "안녕, 반갑다!"), tap8);
        OutputCheck thanks = validator.Check(Out("greet", "player", "어흠, 이렇게 찾아와줘서 고맙다."), tap8);
        Check(glad.Problem == OutputProblem.None && glad.Line == "안녕, 반가워!" && thanks.Problem == OutputProblem.None && thanks.Line == "어흠, 이렇게 찾아와줘서 고마워.",
                "마음 말 '반갑다·고맙다'는 '반가워·고마워'로 바꿔 통과 ← " + glad.Line + " (" + glad.Problem + ") / " + thanks.Line + " (" + thanks.Problem + ")");
        ReactionRequest care3 = Request(3, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        OutputCheck excited = validator.Check(Out("thank_joyful", "player", "야호! 덕분에 정말 신난다!"), care3);
        Check(excited.Problem == OutputProblem.None && excited.Line == "야호! 덕분에 정말 신나!", "'신난다'는 '신나'로 ← " + excited.Line + " (" + excited.Problem + ")");
        OutputCheck found = validator.Check(Out("greet", "player", "어흠, 드디어 찾았다!"), tap8);
        OutputCheck remembered = validator.Check(Out("greet", "player", "어흠, 반짝임을 잊지 않고 있다."), tap8);
        Check(found.Problem == OutputProblem.SpeechMismatch && remembered.Problem == OutputProblem.SpeechMismatch,
                "'찾았다'·'잊지 않고 있다'처럼 '-다'로 끝난 문장은 거름 ← " + found.Problem + " / " + remembered.Problem);
        Check(NpcLineChecks.PlainDaEnding("3일 전, 내가 자랑했던 나전칠기의 반짝임을 잊지 않고 있다.") != null && NpcLineChecks.PlainDaEnding("환영해, 처음 온 친구를 따뜻하게 반겨준다") != null
                && NpcLineChecks.PlainDaEnding("드디어 나타났다, 도윤아!") == null && NpcLineChecks.PlainDaEnding("밤바다!") == null && NpcLineChecks.PlainDaEnding("반갑다 반가워.") == null,
                "문장 끝 '-다'만 알아봄 (쉼표 뒤 부르는 말·'바다'는 아님)");

        // 26) 바꿔 넣은 낱말의 받침에 조사를 맞춘다 ("손님이라니"→"친구이라니"였다)
        Check(NpcLineChecks.GuestToFriend("처음 온 손님이라니 반가워!") == "처음 온 친구라니 반가워!" && NpcLineChecks.GuestToFriend("손님이었구나") == "친구였구나"
                && NpcLineChecks.GuestToFriend("손님으로 왔네") == "친구로 왔네" && NpcLineChecks.GuestToFriend("손님이 왔네") == "친구가 왔네"
                && NpcLineChecks.GuestToFriend("손님께서 오셨네") == "친구가 오셨네", "손님→친구에서 붙은 조사를 받침에 맞춤");
        Check(NpcLineChecks.StripNim("안녕, 친구님이라서 반가워", null) == "안녕, 친구라서 반가워" && NpcLineChecks.StripNim("하나님이 왔네", "하나") == "하나가 왔네"
                && NpcLineChecks.StripNim("발굴자님께서 와 줬네", null) == "발굴자가 와 줬네" && NpcLineChecks.StripNim("도윤님께 고마워", "도윤") == "도윤한테 고마워"
                && NpcLineChecks.StripNim("도윤님이 왔네", "도윤") == "도윤이 왔네", "'님'을 뗀 뒤 붙은 조사를 받침에 맞춤");

        // 27) 받침에 맞지 않는 조사는 거른다
        Check(NpcLineChecks.WrongParticle("친구이라 반가워", new[] { "친구" }) == "친구이라" && NpcLineChecks.WrongParticle("어흠, 발굴자이 찾아와서", new[] { "발굴자" }) == "발굴자이"
                && NpcLineChecks.WrongParticle("도윤라서 좋아", new[] { "도윤" }) == "도윤라서" && NpcLineChecks.WrongParticle("도윤가 왔네", new[] { "도윤" }) == "도윤가"
                && NpcLineChecks.WrongParticle("귀한 도깨비이라서 반가워", null) == "도깨비이라서", "틀린 조사를 알아봄 (아는 낱말·모르는 낱말)");
        var natural = new List<string>();
        foreach (string t in new[] { "아이라서 귀여워", "친한 사이라서 좋아", "친구이자 동료야", "친구 이야기를 들려줘", "향로 구경 잘해", "몸가짐이 바르네", "오늘 친구랑 놀아",
                                     "내 자개로 만들었어", "하이야~ 반가워", "처음 온 친구라서 반가워", "도윤이 왔네" })
        {
            if (NpcLineChecks.WrongParticle(t, new[] { "발굴자", "친구", "도윤", "향", "몸", "자개" }) != null)
            {
                natural.Add(t);
            }
        }
        Check(natural.Count == 0, "맞는 조사·'이'로 끝나는 낱말·한 글자 낱말 뒤의 말은 거르지 않음 ← " + string.Join(" / ", natural.ToArray()));
        OutputCheck friendIra = validator.Check(Out("greet", "player", "어흠, 친구이라 반가워!"), tap8);
        ReactionRequest tap8n = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap8n.Nickname = "도윤";
        tap8n.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck nameRaseo = validator.Check(Out("greet", "player", "어흠, 도윤라서 반가워!"), tap8n);
        OutputCheck nameOk = validator.Check(Out("greet", "player", "어흠, 도윤이라서 반가워!"), tap8n);
        Check(friendIra.Problem == OutputProblem.Typo && nameRaseo.Problem == OutputProblem.Typo && nameOk.Problem != OutputProblem.Typo,
                "검사기가 받침에 맞지 않는 조사를 거르고 맞는 조사는 통과 ← " + friendIra.Problem + " / " + nameRaseo.Problem + " / " + nameOk.Problem + " " + nameOk.Detail);
    }

    private static void CheckReview1205b(PersonaCatalog personas, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-05 방문 횟수·주어 겹침 점검 ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var builder = new NpcContextBuilder(personas);

        // 28) 같은 날 다시 온 손님: 서버는 방문을 하루에 한 줄만 적어 날 수가 1이다 — visitedEarlierToday 로 다시 온 친구로 맞는다
        NpcContextInput again = Guest(2, NpcInputs.Visit, null);
        again.Nickname = "도윤";
        again.VisitDates = new List<DateTime> { Today };
        again.VisitedEarlierToday = true;
        NpcContext againCtx = builder.Build(again);
        ReactionRequest againReq = againCtx.Request;
        Check(againReq.Situation == "오늘 아까도 왔던 친구가 또 와 있다." && againCtx.KeyFact == "regular_visit"
                && againReq.Candidates.Count == 1 && againReq.Candidates[0].ActionId == NpcActions.WanderRecall
                && againReq.FindFact(NpcFactKeys.VisitDays) == "오늘(아까도 왔다)" && againReq.FindFact(NpcFactKeys.VisitCount30d) == "1",
                "같은 날 다시 온 친구는 처음 온 친구가 아니라 다시 온 친구 ← " + againReq.Situation + " / " + againCtx.KeyFact + " / " + againReq.FindFact(NpcFactKeys.VisitDays));
        NpcContextInput first = Guest(2, NpcInputs.Visit, null);
        first.VisitDates = new List<DateTime> { Today };
        NpcContext firstCtx = builder.Build(first);
        Check(firstCtx.Request.Situation == "처음 온 친구가 와 있다." && firstCtx.KeyFact == "first_visit" && firstCtx.Request.FindFact(NpcFactKeys.VisitDays) == "오늘",
                "오늘 처음 온 친구는 그대로 첫 방문 ← " + firstCtx.Request.Situation + " / " + firstCtx.Request.FindFact(NpcFactKeys.VisitDays));
        NpcContextInput regularAgain = Guest(2, NpcInputs.Visit, null);
        regularAgain.VisitDates = new List<DateTime> { Today, Today.AddDays(-9) };
        regularAgain.VisitedEarlierToday = true;
        ReactionRequest regularAgainReq = builder.Build(regularAgain).Request;
        Check(regularAgainReq.Situation == "최근 30일 동안 2번 온 친구가 와 있다." && regularAgainReq.FindFact(NpcFactKeys.VisitDays) == "오늘(아까도 왔다), 9일 전",
                "단골이 같은 날 다시 오면 방문한 날에만 표시 ← " + regularAgainReq.Situation + " / " + regularAgainReq.FindFact(NpcFactKeys.VisitDays));
        NpcContextInput daysOnly = Guest(2, NpcInputs.Visit, 1);
        daysOnly.VisitedEarlierToday = true;
        ReactionRequest daysOnlyReq = builder.Build(daysOnly).Request;
        Check(daysOnlyReq.Situation == "오늘 아까도 왔던 친구가 또 와 있다." && daysOnlyReq.FindFact(NpcFactKeys.VisitDays) == "오늘(아까도 왔다)",
                "날 수(RecentVisitDays)만 받아도 같은 날 다시 온 것을 알림 ← " + daysOnlyReq.Situation + " / " + daysOnlyReq.FindFact(NpcFactKeys.VisitDays));
        Check(NpcLineChecks.LongAbsenceContradiction("오랜만이야!", "오늘(아까도 왔다)") == "오랜만" && NpcLineChecks.LongAbsenceContradiction("오랜만이야!", "오늘") == null
                && NpcLineChecks.FixLongAbsence("오랜만에 와 줘서 고마워", "오늘(아까도 왔다)") == "또 와 줘서 고마워"
                && NpcLineChecks.FixLongAbsence("또 왔구나!", "오늘(아까도 왔다)") == "또 왔구나!",
                "오늘 아까 온 것도 지난 방문 ('오랜만'은 어긋나고 '오랜만에 와 줘서'는 '또 와 줘서')");
        OutputCheck againHello = validator.Check(Out("wander_recall", "player", "어흠, 또 왔구나!"), againReq);
        OutputCheck againFirst = validator.Check(Out("wander_recall", "player", "어흠, 처음 온 친구구나!"), againReq);
        OutputCheck againLong = validator.Check(Out("wander_recall", "player", "어흠, 오랜만이야!"), againReq);
        Check(againHello.Problem == OutputProblem.None && againFirst.Problem != OutputProblem.None
                && !(againLong.Problem == OutputProblem.None && againLong.Line.Contains("오랜만")),
                "같은 날 다시 온 친구: '또 왔구나'는 통과, '처음 온'은 거르고 '오랜만'은 띄우지 않음 ← " + againHello.Problem + " / " + againFirst.Problem + " / " + againLong.Line + " (" + againLong.Problem + ")");

        // 29) 첫 방문의 꾸밈말: '자주·늘·매번·이번에도'는 지우고 '오늘도'는 '오늘'로 ("또 놀러 와"처럼 다음에 오라는 말은 둔다)
        Check(NpcLineChecks.FixLongAbsence("자주 와 줘서 고마워", "오늘") == "와 줘서 고마워" && NpcLineChecks.FixLongAbsence("늘 와 줘서 고마워", "오늘") == "와 줘서 고마워"
                && NpcLineChecks.FixLongAbsence("이번에도 찾아와 줘서 고마워", "오늘") == "찾아와 줘서 고마워"
                && NpcLineChecks.FixLongAbsence("오늘도 와줘서 반가워", "오늘") == "오늘 와줘서 반가워"
                && NpcLineChecks.FixLongAbsence("또 놀러 와!", "오늘") == "또 놀러 와!" && NpcLineChecks.FixLongAbsence("자주 와 줘서 고마워", "오늘, 3일 전") == "자주 와 줘서 고마워",
                "첫 방문에 지어낸 지난 방문 꾸밈말을 지움 ← " + NpcLineChecks.FixLongAbsence("자주 와 줘서 고마워", "오늘") + " / " + NpcLineChecks.FixLongAbsence("오늘도 와줘서 반가워", "오늘"));

        // 30) 방문 횟수와 어긋나는 낱말
        var missed = new List<string>();
        foreach (string[] t in new[] { new[] { "지난번에도 왔지?", "지난번" }, new[] { "익숙한 얼굴이네!", "익숙한얼굴" }, new[] { "이번에도 반가워", "이번에도" },
                                      new[] { "저번에 봤지?", "저번에" }, new[] { "낯익은 얼굴이네", "낯익은" } })
        {
            if (NpcLineChecks.HistoryContradiction(t[0], 1) != t[1]) missed.Add("첫 방문 " + t[0]);
        }
        foreach (string[] t in new[] { new[] { "첫 방문 환영해!", "첫방문" }, new[] { "새 얼굴이네!", "새얼굴" }, new[] { "낯선 친구네", "낯선" },
                                      new[] { "새로 온 친구구나", "새로온" }, new[] { "못 보던 얼굴이네", "못보던" } })
        {
            if (NpcLineChecks.HistoryContradiction(t[0], 4) != t[1]) missed.Add("단골 " + t[0]);
        }
        foreach (string t in new[] { "오늘 와 줘서 고마워", "구경 잘하고 가" })
        {
            if (NpcLineChecks.HistoryContradiction(t, 1) != null) missed.Add("거르면 안 됨 " + t);
        }
        foreach (string t in new[] { "반가워, 또 왔구나", "반가워, 친구야" })
        {
            if (NpcLineChecks.HistoryContradiction(t, 4) != null) missed.Add("거르면 안 됨 " + t);
        }
        Check(missed.Count == 0, "방문 횟수와 어긋나는 낱말을 알아봄 (첫 방문·단골) ← " + string.Join(" / ", missed.ToArray()));

        // 31) 주어가 겹친 말 ("도윤이가 내 몸이 깨끗해졌어" — 사이의 움직임말이 빠졌다)
        Check(NpcLineChecks.StackedSubject("개운해, 도윤이가 내 몸이 깨끗해졌어", new[] { "도윤" }) == "도윤이가 내 몸이"
                && NpcLineChecks.StackedSubject("발굴자가 내 몸이 반짝여!", new[] { "발굴자" }) == "발굴자가 내 몸이", "주어가 겹친 말을 알아봄");
        var natural = new List<string>();
        foreach (string t in new[] { "도윤이 내 친구가 됐어", "도윤이 내 몸을 닦아 줬어", "도윤이가 닦아 줘서 내 몸이 반짝여", "도윤이 내 짝이 아니야" })
        {
            if (NpcLineChecks.StackedSubject(t, new[] { "도윤", "발굴자" }) != null) natural.Add(t);
        }
        Check(natural.Count == 0, "'되다·아니다'가 받는 말과 움직임말이 있는 말은 거르지 않음 ← " + string.Join(" / ", natural.ToArray()));
        ReactionRequest tap8n = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap8n.Nickname = "도윤";
        tap8n.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck stacked = validator.Check(Out("greet", "player", "어흠, 도윤이가 내 몸이 반짝여!"), tap8n);
        OutputCheck unstacked = validator.Check(Out("greet", "player", "어흠, 도윤이가 닦아 줘서 내 몸이 반짝여!"), tap8n);
        Check(stacked.Problem == OutputProblem.Incomplete && stacked.Detail.Contains("주어가 겹침") && unstacked.Problem == OutputProblem.None,
                "검사기가 주어가 겹친 말을 거르고 움직임말이 있는 말은 통과 ← " + stacked.Problem + " " + stacked.Detail + " / " + unstacked.Problem + " " + unstacked.Detail);
    }

    private static void CheckReview1205c(PersonaCatalog personas, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-05 11:12 시험 점검 (주어 지우기·성격 움직임말·가운데 감탄사·무사히) ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 32) 플레이어가 지난날 한 일을 말하는 주어는 지우지 않는다 ("모습에 도윤이 감탄했어"를 지우면 "모습에 감탄했어" — 내가 감탄한 말이 된다)
        Check(NpcLineChecks.DropPlayerReference("모습에 도윤이 감탄했어.", "도윤") == "모습에 도윤이 감탄했어."
                && NpcLineChecks.PlayerPronounsToName("그때 네가 물었잖아.", "도윤") == "그때 도윤이 물었잖아.",
                "지난날 한 일의 주어는 남김 ← " + NpcLineChecks.DropPlayerReference("모습에 도윤이 감탄했어.", "도윤") + " / " + NpcLineChecks.PlayerPronounsToName("그때 네가 물었잖아.", "도윤"));
        Check(NpcLineChecks.DropPlayerReference("킁킁, 도윤이 왔네!", "도윤") == "킁킁, 왔네!" && NpcLineChecks.DropPlayerReference("끼끼, 도윤이 찾아와서 너무 반가워!", "도윤") == "끼끼, 찾아와서 너무 반가워!"
                && NpcLineChecks.DropPlayerReference("발굴자가 날 관리해줘서 고마워", "발굴자") == "날 관리해줘서 고마워"
                && NpcLineChecks.PlayerPronounsToName("너는 최고야!", "발굴자") == "최고야!" && NpcLineChecks.PlayerPronounsToName("넌 잘 있어?", "도윤") == "잘 있어?"
                && NpcLineChecks.PlayerPronounsToName("넌 정말 귀엽게 생겼어!", "도윤") == "정말 귀엽게 생겼어!",
                "와 있는 일·해 준 일·내 마음·지금 모습의 주어는 그대로 지움");
        ReactionRequest tap8n = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap8n.Nickname = "도윤";
        tap8n.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck admired = validator.Check(Out("greet", "player", "어흠, 그때 도윤이 내 갓에 감탄했어!"), tap8n);
        Check(admired.Problem != OutputProblem.None && admired.Line.Contains("도윤이 내 갓에 감탄"),
                "검사기가 지난날 한 일의 주어를 지우지 않고 거름 ← " + admired.Line + " (" + admired.Problem + " " + admired.Detail + ")");

        // 33) 성격 글의 움직임말을 상대가 해 준 일로 ("내 쿠키 맛있게 구워줘서 고마워" — 거북이 "쿠키 구워 나눠 주기")
        Persona turtle = personas.Find(1);
        Check(NpcLineChecks.RoleSwap("옳지, 내 쿠키 맛있게 구워줘서 고마워.", turtle) == "내 쿠키 맛있게 구워줘서 고마워" && NpcLineChecks.RoleSwap("쿠키를 나눠 줘서 고마워", turtle) != null,
                "성격 글의 움직임말을 상대가 해 준 일로 말하면 거름");
        var careOk = new List<string>();
        foreach (string t in new[] { "깨끗하게 관리해 줘서 고마워", "몸을 닦아 줘서 고마워", "찾아와 줘서 고마워", "날 깨워 줘서 고마워" })
        {
            if (NpcLineChecks.RoleSwap(t, turtle) != null) careOk.Add(t);
        }
        Check(careOk.Count == 0, "관리 감사는 거르지 않음 ← " + string.Join(" / ", careOk.ToArray()));

        // 34) 마디 가운데 낀 감탄사는 앞으로 옮긴다
        Check(NpcLineChecks.MoveMidInterjection("또 찾아줘서 어흠, 정말 반가워!") == "어흠, 또 찾아줘서 정말 반가워!"
                && NpcLineChecks.MoveMidInterjection("또 와 줘서 후훗 반가워!") == "후훗, 또 와 줘서 반가워!"
                && NpcLineChecks.MoveMidInterjection("어흠, 또 와 줘서 어흠, 반가워!") == "어흠, 또 와 줘서 반가워!"
                && NpcLineChecks.MoveMidInterjection("어흠, 또 와 줘서 반가워!") == "어흠, 또 와 줘서 반가워!",
                "가운데 감탄사를 앞으로 옮김 ← " + NpcLineChecks.MoveMidInterjection("또 찾아줘서 어흠, 정말 반가워!") + " / " + NpcLineChecks.MoveMidInterjection("어흠, 또 와 줘서 어흠, 반가워!"));
        ReactionRequest tap8 = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        OutputCheck mid = validator.Check(Out("greet", "player", "또 찾아줘서 어흠, 정말 반가워!"), tap8);
        Check(mid.Problem == OutputProblem.None && mid.Line == "어흠, 또 찾아줘서 정말 반가워!", "검사기가 가운데 감탄사를 옮겨 띄움 ← " + mid.Line + " (" + mid.Problem + " " + mid.Detail + ")");

        // 35) 인사의 '무사히'는 지우고, 와 있는 일의 '오늘도'는 '오늘은'이 아니라 '오늘'로
        Check(NpcLineChecks.FixGreetingTail("안녕, 오늘도 무사히 왔구나.") == "안녕, 오늘도 왔구나." && NpcLineChecks.GreetingProbe("무사히!", NpcActions.Greet) == "무사히"
                && NpcLineChecks.FixTodayAlso("안녕, 오늘도 왔구나.") == "안녕, 오늘 왔구나." && NpcLineChecks.FixTodayAlso("오늘도 돌아와 줘서 고마워") == "오늘 돌아와 줘서 고마워"
                && NpcLineChecks.FixTodayAlso("오늘도 향로를 닦아 줘") == "오늘은 향로를 닦아 줘",
                "'무사히' 지우기·'오늘도' 고치기 ← " + NpcLineChecks.FixGreetingTail("안녕, 오늘도 무사히 왔구나.") + " / " + NpcLineChecks.FixTodayAlso("안녕, 오늘도 왔구나."));
        OutputCheck safe = validator.Check(Out("greet", "player", "안녕, 오늘도 무사히 돌아와 줘서 고마워."), tap8);
        Check(safe.Problem == OutputProblem.None && safe.Line == "안녕, 오늘 돌아와 줘서 고마워.",
                "검사기가 기록 없는 인사의 '무사히'를 지우고 '오늘도'를 '오늘'로 ← " + safe.Line + " (" + safe.Problem + " " + safe.Detail + ")");
    }

    private static void CheckReview1205d(PersonaCatalog personas, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-05 13:20 시험 점검 (-하게 덕분에·흙투성이·불러봤·어서 온·이제야·주인 장면 손님) ===");
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);

        // 36) '덕분에' 뒤의 움직임말은 첫 낱말 '개운하게'가 꾸미지 못한다 ("개운하게 덕분에 …돼도" → "개운해, 덕분에 …")
        Check(NpcLineChecks.FixStarterAdverb("개운하게 덕분에 관리가 잘 돼서 고마워!", null) == "개운해, 덕분에 관리가 잘 돼서 고마워!"
                && NpcLineChecks.FixStarterAdverb("개운하게 관리해 줘서 고마워!", null) == "개운하게 관리해 줘서 고마워!"
                && NpcLineChecks.FixStarterAdverb("개운하게 닦아 준 덕분에 신나!", null) == "개운하게 닦아 준 덕분에 신나!",
                "'-하게 덕분에'를 '개운해, 덕분에'로 ← " + NpcLineChecks.FixStarterAdverb("개운하게 덕분에 관리가 잘 돼서 고마워!", null));

        // 37) 관리받은 직후에 흙투성이라고 함 (개굴이 성격 글 "흙투성이가 돼도 씩씩하게 웃는다")
        Check(NpcLineChecks.DirtyAfterCare("관리해 줘서 고마워, 덕분에 흙투성이지만 기분이 너무 좋아!", NpcActions.ThankJoyful) == "흙투성이지만"
                && NpcLineChecks.DirtyAfterCare("흙투성이가 된 나를 닦아 줘서 고마워!", NpcActions.ThankJoyful) == null
                && NpcLineChecks.DirtyAfterCare("흙투성이였던 몸이 깨끗해졌어!", NpcActions.ThankCalm) == null
                && NpcLineChecks.DirtyAfterCare("오늘도 흙투성이가 돼서 놀자!", NpcActions.Greet) == null,
                "관리받은 직후의 흙투성이만 거름");
        ReactionRequest care3 = Request(3, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        OutputCheck dirty = validator.Check(Out("thank_joyful", "player", "개운하게 덕분에 흙투성이가 돼도 신나!"), care3);
        Check(dirty.Problem == OutputProblem.PersonaCopy && dirty.Detail.Contains("더럽다고"),
                "검사기가 관리 직후의 흙투성이를 거름 ← " + dirty.Line + " (" + dirty.Problem + " " + dirty.Detail + ")");

        // 38) '반가워서 불러봤어'도 '반가워서 불렀어'처럼 거른다 (불러서 만난 것처럼 역할을 뒤바꾼 말)
        ReactionRequest tap8 = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        OutputCheck called = validator.Check(Out("greet", "player", "안녕, 반가워서 불러봤어"), tap8);
        Check(called.Problem == OutputProblem.Forbidden, "검사기가 '반가워서 불러봤어'를 거름 ← " + called.Line + " (" + called.Problem + " " + called.Detail + ")");

        // 39) '어서'는 시키는 말에만: "어서 와, 어서 온 걸 환영해!" → "어서 와, 환영해!"
        Check(NpcLineChecks.NormalizeSpeech("어서 와, 어서 온 걸 환영해!", "반말") == "어서 와, 환영해!"
                && NpcLineChecks.NormalizeSpeech("어서 온 김에 나랑 놀아볼래?", "반말") == "온 김에 나랑 놀아볼래?"
                && NpcLineChecks.NormalizeSpeech("찾아온 걸 환영해!", "반말") == "찾아온 걸 환영해!"
                && NpcLineChecks.NormalizeSpeech("다시 온 걸 환영해!", "반말") == "다시 온 걸 환영해!",
                "'어서 온'의 '어서'를 지움 ← " + NpcLineChecks.NormalizeSpeech("어서 와, 어서 온 걸 환영해!", "반말") + " / " + NpcLineChecks.NormalizeSpeech("어서 온 김에 나랑 놀아볼래?", "반말"));
        ReactionRequest visit1 = Request(1, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        OutputCheck welcome = validator.Check(Out("wander_greet", "player", "어서 와, 어서 온 걸 환영해!"), visit1);
        Check(welcome.Problem == OutputProblem.None && welcome.Line == "어서 와, 환영해!",
                "검사기가 '어서 온 걸 환영해'를 고쳐 띄움 ← " + welcome.Line + " (" + welcome.Problem + " " + welcome.Detail + ")");

        // 40) 인사의 '이제야'는 늦게 왔다고 탓하는 말 — 지우고, 남으면 거른다
        Check(NpcLineChecks.FixGreetingTail("어서 와, 이제야 찾아왔네.") == "어서 와, 찾아왔네." && NpcLineChecks.GreetingProbe("이제야!", NpcActions.Greet) == "이제야",
                "인사의 '이제야' 지우기 ← " + NpcLineChecks.FixGreetingTail("어서 와, 이제야 찾아왔네."));

        // 41) 주인 장면에서 주인을 '손님'이라 부른 말은 '친구'로 바꿔 띄우지 않고 거른다 (손님 장면은 예전처럼 '친구'로)
        OutputCheck guest = validator.Check(Out("greet", "player", "어흠, 아침에 이렇게 반가운 손님이 있을 줄이야!"), tap8);
        Check(guest.Problem == OutputProblem.Forbidden && guest.Detail.Contains("손님"),
                "검사기가 주인 장면의 '손님'을 거름 ← " + guest.Line + " (" + guest.Problem + " " + guest.Detail + ")");
        OutputCheck visitGuest = validator.Check(Out("wander_greet", "player", "어서 와, 손님이 와서 반가워!"), visit1);
        Check(visitGuest.Problem == OutputProblem.None && visitGuest.Line == "어서 와, 친구가 와서 반가워!",
                "손님 장면의 '손님'은 예전처럼 '친구'로 ← " + visitGuest.Line + " (" + visitGuest.Problem + " " + visitGuest.Detail + ")");
    }

    // CodeRabbit 리뷰 (2026-12-09): LM Studio 기본 모델을 Kanana 로 바꾸면서 UseJsonSchema 는 true 로 남아, 게임의 프롬프트가 response_format 을 보내
    // Kanana 가 HTTP 400 을 돌려주고 모든 요청이 기본 대사로 바뀌었다 (올리기는 스키마를 보내지 않아 성공해서 드러나지 않았다).
    // ① 기본값을 Kanana 에 맞춘다(스키마 끔) ② 형식 제약도 형식 설명도 없는 짝은 SlmReactionGenerator 가 만들 때 거절한다 — LM Studio·LLMUnity 모두
    private static void CheckFormatPairing1209(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 (LM Studio 기본값과 형식 제약·형식 설명의 짝) ===");
        string models = "{\"data\":[{\"id\":\"kanana-1.5-2.1b-instruct-2505\"}],\"object\":\"list\"}";
        string reply = "{\"action\":\"greet\",\"target\":\"player\",\"line\":\"어흠, 오늘도 반가워.\"}";   // 8번(마패)은 반말 — 페르소나를 넘긴 검사기가 하오체를 거른다
        // Kanana 를 흉내 내는 가짜 서버: response_format 이 오면 HTTP 400, 아니면 답한다
        var kanana = new FakeHttp();
        kanana.Respond = (path, body, ct) => Task.FromResult(path == "/v1/models" ? Http(HttpStatusCode.OK, models)
                : body.Contains("\"response_format\"") ? Http(HttpStatusCode.BadRequest, "{\"error\":\"response_format does not match the expected peg-native format\"}")
                : Http(HttpStatusCode.OK, Chat(reply, 0)));
        var plain = new PromptAssembler(personas, actions);
        var describing = new PromptAssembler(personas, actions, new PromptOptions { DescribeFormat = true });
        Func<NpcOutputValidator> validator = () => new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        Func<SlmReactionGenerator, NpcRequestManager> managerOf = g => new NpcRequestManager(g, new RuleBasedReactionGenerator(lines, new Random(7)));

        // 1) 기본값이 기본 모델과 맞는다
        var defaults = new LmStudioOptions();
        Check(defaults.Model == "kanana-1.5-2.1b-instruct-2505" && !defaults.UseJsonSchema, "LM Studio 기본: 모델 Kanana, JSON 스키마 끔 (Kanana 는 켜면 HTTP 400)");
        Check(!plain.DescribesFormat && describing.DescribesFormat, "조립기가 형식 설명을 싣는지 알려 줌 (PromptOptions.DescribeFormat)");

        // 2) 전제 — 고치기 전의 기본값(스키마 켬): 올리기는 되지만 생성은 400 이라 요청 관리자가 기본 대사로 바꾼다
        using (var schemaOn = new LmStudioModelBackend(new LmStudioOptions { UseJsonSchema = true }, kanana))
        {
            var before = new SlmReactionGenerator(schemaOn, plain, validator());
            before.LoadAsync(CancellationToken.None).Wait();
            ReactionResult failed = before.GenerateAsync(Tap(8), CancellationToken.None).Result;
            NpcResponse fallback = Ask(managerOf(before), Tap(8));
            Check(schemaOn.IsLoaded && !failed.IsSuccess && failed.FailReason == FailReason.Error && fallback.Reaction.Source == ReactionSource.Rule,
                    "전제: 스키마를 켜면 Kanana 는 올리기만 되고 생성은 HTTP 400 → 기본 대사 ← " + failed.FailReason + " / " + fallback.Reaction.Source);
        }

        // 3) 고친 기본값 + 형식 설명(README 의 에디터 설정 그대로): 스키마 없이 보내고 형식 설명을 실어 SLM 대사가 나온다
        using (var backend = new LmStudioModelBackend(new LmStudioOptions(), kanana))
        {
            Check(!backend.ConstrainsFormat, "LM Studio 기본 백엔드는 형식 제약을 넘기지 않는다고 알림");
            var slm = new SlmReactionGenerator(backend, describing, validator());
            slm.LoadAsync(CancellationToken.None).Wait();
            NpcResponse response = Ask(managerOf(slm), Tap(8));
            var sent = (Dictionary<string, object>)Json.DeserializeObject(kanana.Bodies[kanana.Bodies.Count - 1]);
            string user = (string)((IEnumerable)sent["messages"]).Cast<Dictionary<string, object>>().Last()["content"];
            Check(response.ShouldShow && response.Reaction.Source == ReactionSource.Slm && response.Reaction.Line.Contains("반가워")
                    && !sent.ContainsKey("response_format") && user.Contains(PromptAssembler.RuleJson),
                    "기본값 + 형식 설명: response_format 없이 보내고 사용자 메시지에 형식 설명을 실어 SLM 대사가 나옴 ← "
                    + response.Reaction.Source + " " + response.Reaction.Line);
        }

        // 4) 짝 검사: 형식 제약도 형식 설명도 없으면 만들 때 거절한다 (모델이 JSON 모양을 몰라 모든 요청이 조용히 기본 대사로 바뀌지 않게)
        using (var lmDefault = new LmStudioModelBackend(new LmStudioOptions(), kanana))
        using (var lmSchema = new LmStudioModelBackend(new LmStudioOptions { UseJsonSchema = true }, kanana))
        {
            Check(RefusesPairing(lmDefault, plain, validator()), "LM Studio 기본값(스키마 끔) + 형식 설명 없는 조립기 → ArgumentException(assembler)");
            Check(!RefusesPairing(lmDefault, describing, validator()) && !RefusesPairing(lmSchema, plain, validator())
                    && !RefusesPairing(lmSchema, describing, validator()),
                    "LM Studio: 스키마를 끄고 형식 설명을 싣거나, 스키마를 켜면 받음");
        }
        var unityNone = new LlmUnityModelBackend(new FakeLlmRuntime("{}"), new LlmUnityOptions { Grammar = LlmUnityGrammar.None }, null);
        var unityGbnf = new LlmUnityModelBackend(new FakeLlmRuntime("{}"), new LlmUnityOptions { Grammar = LlmUnityGrammar.Gbnf }, null);
        var unitySchema = new LlmUnityModelBackend(new FakeLlmRuntime("{}"), new LlmUnityOptions { Grammar = LlmUnityGrammar.JsonSchema }, null);
        Check(!unityNone.ConstrainsFormat && unityGbnf.ConstrainsFormat && unitySchema.ConstrainsFormat && new LlmUnityOptions().Grammar == LlmUnityGrammar.Gbnf,
                "LLMUnity: Grammar None 만 형식 제약이 없다고 알림 (기본 Gbnf)");
        Check(RefusesPairing(unityNone, plain, validator()), "LLMUnity Grammar None + 형식 설명 없는 조립기 → ArgumentException(assembler)");
        Check(!RefusesPairing(unityNone, describing, validator()) && !RefusesPairing(unityGbnf, plain, validator()) && !RefusesPairing(unitySchema, plain, validator()),
                "LLMUnity: None 은 형식 설명과, Gbnf·JsonSchema 는 그대로 받음");
        Check(!RefusesPairing(new FakeBackend { Reply = reply }, plain, validator()), "형식 제약을 알리지 않는 백엔드(INpcFormatConstraint 없음)는 검사하지 않음 (예전 그대로)");
    }

    // 짝 검사로 거절되면 true, 만들어지면 false. 그 밖의 예외(다른 인자의 ArgumentException 등)는 다시 던진다 — 예전에는 false 로 삼켜, 받아야 할 짝이
    // 다른 까닭으로 만들어지지 않아도 "받음"으로 통과했다 (CodeRabbit 리뷰)
    private static bool RefusesPairing(INpcModelBackend backend, PromptAssembler assembler, NpcOutputValidator validator)
    {
        try
        {
            new SlmReactionGenerator(backend, assembler, validator);
        }
        catch (ArgumentException e)
        {
            if (e.ParamName == "assembler" && !(e is ArgumentNullException))
            {
                return true;
            }
            throw;
        }
        return false;
    }

    // CodeRabbit 리뷰 (2026-12-09 minor): 고친 것마다 고치기 전 동작이면 걸리는 경우를 본다.
    // ① --live-name 선택 충돌 ② 덜 나은 흐려짐을 지난 시간으로 ③ 닮은 이름의 다시 만들기를 남은 시간 안에서 ④ '연꽃이로'의 이름 가리기
    // ⑤ 닮은 것과 이름을 잇는 말 ⑥ 감사 두 문장의 끝맺지 못한 짝 ⑦ E 장면 판정(두루 쓰는 말만 말한 대사) ⑧ RefusesPairing 이 다른 예외를 삼키지 않음
    private static void CheckCodeRabbitMinor1209(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 2026-12-09 (minor: 시험 선택·지난 시간·남은 시간·이름 가리기·잇는 말·감사 짝·E 장면 판정·짝 검사 예외) ===");
        var builder = new NpcContextBuilder(personas);
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        var assembler = new PromptAssembler(personas, actions);

        // ① --react-only(M·C 장면만)와 --echo-only(E 장면만)를 함께 주면 돌릴 장면이 없다 — 검사 전에 사용법과 함께 멈춘다
        Check(LiveNameOptionError(new List<string> { "--react-only", "--echo-only" }) != null
                && LiveNameOptionError(new List<string> { "http://127.0.0.1:1234", "kanana", "--echo-only", "--format", "--react-only" }) != null,
                "--react-only 와 --echo-only 를 함께 주면 (자리와 상관없이) 오류");
        Check(LiveNameOptionError(new List<string>()) == null && LiveNameOptionError(new List<string> { "--react-only" }) == null
                && LiveNameOptionError(new List<string> { "http://127.0.0.1:1234", "kanana", "--echo-only", "--no-prefetch" }) == null,
                "하나만 주거나 주지 않으면 그대로 받음");

        // ② 덜 나은 흐려짐(재봉인에서 한 칸 올라 흐려짐)은 마지막 정화 뒤 지난 시간으로 정한다. 23시에 한 칸 오른 정령은 사흘 뒤 0시 1분(49시간 1분 뒤)에도
        //    서버에서 흐려짐이다 — 날짜로 세면 3일이라 "오래 관리를 받지 못해"로 잘못 적었다. 보여 주는 날 수(last_care_days_ago)는 그대로 날짜로 센다
        Func<string, TimeSpan, NpcContextInput> fadedFor = (input, elapsed) =>
        {
            NpcContextInput state = Owner(6, input, "FADED", null);
            state.Now = Today.AddMinutes(1);
            state.LastPurifiedAt = state.Now.Value - elapsed;
            if (input == NpcInputs.Care)
            {
                state.ClarityAfterCare = "CLEAR";
            }
            return state;
        };
        TimeSpan lateNight = TimeSpan.FromHours(49) + TimeSpan.FromMinutes(1);
        TimeSpan justUnder = TimeSpan.FromHours(72) - TimeSpan.FromMinutes(1);
        TimeSpan full = TimeSpan.FromHours(72);
        Check(!NpcContextBuilder.PartlyRestored("FADED", 3), "전제: 날짜로 센 3일은 덜 나은 흐려짐이 아님 (예전 판정)");
        Check(NpcContextBuilder.PartlyRestored("FADED", Today.AddMinutes(1) - lateNight, Today.AddMinutes(1), Today)
                && NpcContextBuilder.PartlyRestored("FADED", Today.AddMinutes(1) - justUnder, Today.AddMinutes(1), Today)
                && !NpcContextBuilder.PartlyRestored("FADED", Today.AddMinutes(1) - full, Today.AddMinutes(1), Today)
                && !NpcContextBuilder.PartlyRestored("CLEAR", Today.AddMinutes(1) - lateNight, Today.AddMinutes(1), Today)
                && !NpcContextBuilder.PartlyRestored("RESEALED", Today.AddMinutes(1) - lateNight, Today.AddMinutes(1), Today),
                "지난 시간: 49시간 1분·71시간 59분은 덜 나은 흐려짐, 72시간은 아님, 흐려짐이 아니면 아님");
        Check(NpcContextBuilder.PartlyRestored("FADED", Today.AddDays(-2).AddHours(15), null, Today)
                && !NpcContextBuilder.PartlyRestored("FADED", Today.AddDays(-3).AddHours(15), null, Today)
                && !NpcContextBuilder.PartlyRestored("FADED", null, Today.AddMinutes(1), Today),
                "서버 시각이나 마지막 정화 시각을 모르면 날짜로 센 날 수로 (예전과 같음)");
        foreach (TimeSpan elapsed in new[] { lateNight, justUnder })
        {
            NpcContext ask = builder.Build(fadedFor(NpcInputs.AskStatus, elapsed));
            bool prefixes = true;
            for (int v = 0; v < 2; v++)
            {
                ask.Request.Variation = v;
                string prefix = PromptAssembler.LinePrefix(ask.Request);
                prefixes &= prefix != null && prefix.StartsWith("아직", StringComparison.Ordinal);
            }
            Check(ask.Request.Situation.Contains(NpcContextBuilder.PartlyRestoredSituation) && FactsOf(ask).Contains("last_care_days_ago=3")
                    && PromptAssembler.PartlyRestoredAsk(ask.Request) && prefixes && assembler.Build(ask.Request).User.Contains("마저 닦아"),
                    "안부 (" + (int)elapsed.TotalHours + "시간 " + elapsed.Minutes + "분 뒤): 날 수 사실은 3일이어도 덜 나은 흐려짐 — 아직 덜 나았다고 말하고 마저 닦아 달라고 ← "
                    + ask.Request.Situation + " / " + FactsOf(ask));
            NpcContext care = builder.Build(fadedFor(NpcInputs.Care, elapsed));
            Check(care.Request.Situation == "주인이 관리해 주었다. 너는 다시 맑아졌다." && care.KeyFact != "long_gap_care",
                    "관리 (" + (int)elapsed.TotalHours + "시간 " + elapsed.Minutes + "분 뒤): '오랜만에'가 아니라 마저 맑아짐 ← " + care.Request.Situation + " / " + care.KeyFact);
        }
        NpcContext askFull = builder.Build(fadedFor(NpcInputs.AskStatus, full));
        NpcContext careFull = builder.Build(fadedFor(NpcInputs.Care, full));
        Check(askFull.Request.Situation.Contains("오래 관리를 받지 못해") && !PromptAssembler.PartlyRestoredAsk(askFull.Request)
                && careFull.Request.Situation == "주인이 오랜만에 관리해 주었다." && careFull.KeyFact == "long_gap_care",
                "72시간이 지난 흐려짐은 방치해서 흐려진 것 (안부·관리 모두 예전 그대로) ← " + askFull.Request.Situation + " / " + careFull.Request.Situation);
        NpcContextInput noClock = Owner(6, NpcInputs.AskStatus, "FADED", 2);
        NpcContextInput noClockOld = Owner(6, NpcInputs.AskStatus, "FADED", 3);
        Check(builder.Build(noClock).Request.Situation.Contains(NpcContextBuilder.PartlyRestoredSituation)
                && builder.Build(noClockOld).Request.Situation.Contains("오래 관리를 받지 못해"),
                "서버 시각이 없는 안부는 날짜로 (2일 전 → 덜 나은 흐려짐, 3일 전 → 방치)");

        // ③ 닮은 이름의 다시 만들기는 요청 관리자가 준 남은 시간 안에서 — 1.5초 창(RetryOnlyWithin)보다 오래 걸린 첫 대사도 시간이 남으면 한 번 더 만든다.
        //    시험은 창을 100ms, 한 번 만드는 데 300ms 로 줄여 본다 (기기의 1.5초·2초와 같은 관계)
        ReactionRequest night = builder.Build(Naming(6, "밤하늘", "밤바다")).Request;
        const string plainLine = "{\"line\":\"밤하늘, 정말 예쁜 이름이야.\"}";
        const string echoLine = "{\"line\":\"밤하늘, 내 까만 옻칠이랑 꼭 닮았어.\"}";
        var slowBackend = new FakeBackend { Reply = plainLine };
        slowBackend.Delayed = ct => Task.Delay(300, ct).ContinueWith(_ => slowBackend.Replies.Count > 0 ? slowBackend.Replies.Dequeue() : slowBackend.Reply);
        var slowSlm = new SlmReactionGenerator(slowBackend, assembler, validator) { RetryOnlyWithin = TimeSpan.FromMilliseconds(100) };
        slowSlm.LoadAsync(CancellationToken.None).Wait();
        Func<TimeSpan?, ReactionResult> echoRun = budget =>
        {
            slowBackend.Calls = 0;
            slowBackend.Replies.Clear();
            slowBackend.Replies.Enqueue(plainLine);
            slowBackend.Replies.Enqueue(echoLine);
            ReactionRequest copy = builder.Build(Naming(6, "밤하늘", "밤바다")).Request;
            copy.TimeBudget = budget;
            return Run(slowSlm, copy);
        };
        ReactionResult noBudget = echoRun(null);
        Check(!noBudget.IsSuccess && slowBackend.Calls == 1, "전제: 남은 시간을 모르면 예전처럼 1.5초 창(여기선 100ms)을 넘긴 첫 대사는 다시 만들지 않음 ← 모델 " + slowBackend.Calls + "번");
        ReactionResult withBudget = echoRun(TimeSpan.FromSeconds(3));
        Check(withBudget.IsSuccess && withBudget.Line == "밤하늘, 내 까만 옻칠이랑 꼭 닮았어." && slowBackend.Calls == 2,
                "남은 시간(3초)이 방금 걸린 만큼 남으면 창을 넘겨도 한 번 더 만들어 닮은 것을 말한 대사 ← " + withBudget.Line + " / 모델 " + slowBackend.Calls + "번");
        ReactionResult shortBudget = echoRun(TimeSpan.FromMilliseconds(500));
        Check(!shortBudget.IsSuccess && shortBudget.FailDetail != null && slowBackend.Calls == 1,
                "남은 시간이 모자라면(500ms 중 300ms 를 씀) 다시 만들지 않음 ← 모델 " + slowBackend.Calls + "번");
        slowBackend.Calls = 0;
        slowBackend.Replies.Clear();
        slowBackend.Replies.Enqueue("{\"line\":\"고마워, 정말 기뻐!\"}");   // 이름을 말하지 않음 — 닮은 것과 상관없는 실패
        ReactionRequest notEcho = builder.Build(Naming(6, "밤하늘", "밤바다")).Request;
        notEcho.TimeBudget = TimeSpan.FromSeconds(3);
        Check(!Run(slowSlm, notEcho).IsSuccess && slowBackend.Calls == 1, "닮은 것과 상관없는 실패는 시간이 남아도 다시 만들지 않음 (MaxAttempts 1) ← 모델 " + slowBackend.Calls + "번");
        //    요청 관리자는 그 자리 생성에 남은 시간을 넘기고 끝나면 지운다
        var slowManager = new NpcRequestManager(slowSlm, new RuleBasedReactionGenerator(lines, new Random(7))) { SlmTimeout = TimeSpan.FromSeconds(3), UsePrefetched = false };
        slowBackend.Calls = 0;
        slowBackend.Replies.Clear();
        slowBackend.Replies.Enqueue(plainLine);
        slowBackend.Replies.Enqueue(echoLine);
        NpcResponse served = Ask(slowManager, night);
        Check(served.ShouldShow && served.Reaction.Source == ReactionSource.Slm && served.Reaction.Line == "밤하늘, 내 까만 옻칠이랑 꼭 닮았어." && slowBackend.Calls == 2
                && night.TimeBudget == null,
                "요청 관리자: SlmTimeout 안의 남은 시간으로 한 번 더 만들어 SLM 대사를 띄우고, 끝나면 TimeBudget 을 지움 ← " + served.Note + " / 모델 " + slowBackend.Calls + "번");

        // ④ 이름이 받침 있는 것 + '이'('연꽃이'·'연꽃')일 때 '내 연꽃이' 뒤가 받침 없는 말에 붙는 조사면 이름이다 — 가리지 않으면 받은 이름이 없다(NameMissing)고 걸렀다
        ReactionRequest lotus = builder.Build(Naming(2, "연꽃이", "향산이")).Request;
        const string lotusLine = "내 연꽃과 닮아서 내 연꽃이로 불리고 싶어!";
        string lotusMasked = NpcNaming.Masked(lotusLine, "연꽃이", "연꽃");
        Check(lotusMasked == "내 연꽃과 닮아서 내 " + NpcNaming.Placeholder + "로 불리고 싶어!" && NpcNaming.MissingNameIn(lotusMasked, lotus) == null
                && NpcNaming.SaysEchoThing(lotusLine, lotus),
                "'내 연꽃이로'는 이름 + '로' — 가려서 받은 이름을 말한 대사로 봄 ← " + lotusMasked);
        Check(NpcNaming.Masked("연꽃이, 내 연꽃이랑 잘 어울려!", "연꽃이", "연꽃") == NpcNaming.Placeholder + ", 내 연꽃이랑 잘 어울려!"
                && NpcNaming.Masked("내 연꽃이로구나!", "연꽃이", "연꽃") == "내 연꽃이로구나!"
                && NpcNaming.Masked("내 연꽃이를 닮았구나!", "연꽃이", "연꽃") == "내 " + NpcNaming.Placeholder + "를 닮았구나!",
                "'내 연꽃이랑'·'내 연꽃이로구나'는 그 것 + 조사(가리지 않음), '내 연꽃이를'은 이름 + '를'(가림)");

        // ⑤ 닮은 것을 말해도 그 이름과 잇지 않으면(같은 문장에 닮았다·어울린다·보고·생각나·마음에가 없으면) 닮은 이름에 대한 반응이 아니다
        Check(!NpcNaming.SaysEchoThing("밤하늘, 내 옻칠이 반짝여!", night) && NpcNaming.MissingThingIn(NpcNaming.Masked("밤하늘, 내 옻칠이 반짝여!", "밤하늘", "까만 옻칠"), night).Contains("잇지 않음"),
                "닮은 것만 말하고 이름과 잇지 않은 대사는 걸림 (까닭: 잇지 않음)");
        Check(NpcNaming.SaysEchoThing("밤하늘, 내 옻칠이랑 꼭 닮았어!", night) && NpcNaming.SaysEchoThing("밤하늘, 내 까만 옻칠을 보고 지었구나?", night)
                && NpcNaming.SaysEchoThing("밤하늘, 내 까만 옻칠이 생각났구나!", night),
                "닮은 것 뒤에 닮았다·보고·생각나가 이어지면 받음");
        Check(!NpcNaming.SaysEchoThing("밤하늘! 내 옻칠이 반짝여. 정말 닮은 이름이야!", night) && NpcNaming.MissingThingIn(NpcNaming.Masked("밤하늘, 정말 예쁜 이름이야.", "밤하늘", "까만 옻칠"), night).Contains("말하지 않음"),
                "잇는 말이 다른 문장에 있으면 걸림, 닮은 것을 말하지 않으면 예전 까닭(말하지 않음)");

        // ⑥ 관리 감사의 두 문장: 하나라도 끝맺지 못한 문장("몸이 가벼워져서.")이 든 짝은 남기지 않는다 — 출력 검사는 마지막 문장만 보아 앞 문장의 토막이 남았다
        Check(NpcLineChecks.KeepThanksSentences("몸이 가벼워져서. 닦아 줘서 고마워!", 30, null, null) == "닦아 줘서 고마워!"
                && NpcLineChecks.KeepThanksSentences("몸이 가벼워져서 좋아. 닦아 줘서 고마워!", 30, null, null) == "몸이 가벼워져서 좋아. 닦아 줘서 고마워!",
                "앞 문장이 끝맺지 못한 짝은 버리고 고마움 문장만, 둘 다 끝맺으면 두 문장 ← "
                + NpcLineChecks.KeepThanksSentences("몸이 가벼워져서. 닦아 줘서 고마워!", 30, null, null));
        Check(NpcLineChecks.KeepThanksSentences("고마워, 다은. 몸이 가벼워졌어!", 30, null, null, "다은") == "고마워, 다은. 몸이 가벼워졌어!",
                "부르는 말로 끝난 문장('고마워, 다은.')은 끝맺은 것으로 봄 (address)");

        // ⑦ E 장면 판정: 생성기는 '모습'만 말한 대사도 받지만(SaysEchoThing — 그대로 둔다), 시험은 그 도깨비만의 특징을 말했는지 따로 본다
        ReactionRequest cat = builder.Build(Naming(9, "나비", "묘작이")).Request;
        ReactionRequest guard = builder.Build(Naming(8, "사또", "말발굽")).Request;
        ReactionRequest crane = builder.Build(Naming(5, "두루미", "구름결")).Request;
        Check(NpcNaming.EchoThingOf(cat) == "고양이 모습" && NpcNaming.SaysEchoThing("나비, 내 모습이랑 꼭 닮았어!", cat),
                "전제: 생성기는 '모습'만 말한 대사도 받음 (예전 E 장면 판정이 통과시킨 대사)");
        Check(!NamesEchoTrait("나비, 내 모습이랑 꼭 닮았어!", cat, "고양이 모습") && NamesEchoTrait("나비, 내 고양이 모습이랑 꼭 닮았어!", cat, "고양이 모습")
                && NamesEchoTrait("나비, 고양이 같은 내 얼굴을 보고 지었구나?", cat, "고양이 모습"),
                "E 장면: '모습'만은 아니고, '고양이 모습'·'고양이'는 그 도깨비의 특징");
        Check(NpcNaming.SaysEchoThing("나비, 내 모습이랑 닮았고 고양이도 참 좋아!", cat)
                && !NamesEchoTrait("나비, 내 모습이랑 닮았고 고양이도 참 좋아!", cat, "고양이 모습")
                && !NamesEchoTrait("나비, 내 모습이랑 고양이도 참 좋아!", cat, "고양이 모습")
                && !NamesEchoTrait("나비, 고양이도 참 좋아. 정말 닮은 이름이야!", cat, "고양이 모습"),
                "E 장면: 특징('고양이')이 이름과 잇는 말 없이 있거나 잇는 말이 다른 문장에 있으면 아님 (생성기는 '모습…닮'으로 받아도)");
        Check(!NamesEchoTrait("사또, 내 모습이랑 꼭 닮았어!", guard, "순찰대장 모습") && NamesEchoTrait("사또, 내 순찰대장 모습이랑 꼭 닮았어!", guard, "순찰대장 모습")
                && !NamesEchoTrait("두루미, 내 무늬랑 꼭 닮았어!", crane, "학 무늬") && NamesEchoTrait("두루미, 내 학 무늬랑 꼭 닮았어!", crane, "학 무늬"),
                "E 장면: '모습'·'무늬'만은 아니고 '순찰대장 모습'·'학 무늬'는 특징 (한 글자 '학'은 전체로만)");
        Check(!NamesEchoTrait("고양이, 정말 멋진 이름이야!", builder.Build(Naming(9, "고양이", "묘작이")).Request, "고양이 모습"),
                "E 장면: 받은 이름 속 글자('고양이')는 특징을 말한 것으로 세지 않음");
        int echoDefaults = 0;
        foreach (Tuple<int, string, string> e in EchoNameScenes)
        {
            ReactionRequest echo = builder.Build(Naming(e.Item1, e.Item2, personas.Find(e.Item1).name)).Request;
            foreach (string template in lines.Find(e.Item1).FindLines(NpcActions.LikeName, NpcNaming.HookEcho) ?? new List<string>())
            {
                string filled = NpcLineSlots.Fill(template, SlotValues.FromRequest(echo));
                echoDefaults++;
                Check(NamesEchoTrait(filled, echo, e.Item3), "E 장면 판정: 닮은 것을 넣은 기본 대사는 특징을 말함 ← " + filled);
            }
        }
        Check(echoDefaults >= EchoNameScenes.Length * 2, "E 장면 판정: 닮음 기본 대사 " + echoDefaults + "개를 봄");

        // ⑧ 짝 검사 헬퍼는 짝 거절(ArgumentException, assembler)만 true 로 — 다른 인자의 예외는 삼키지 않고 다시 던진다 (받아야 할 짝이 다른 까닭으로 만들어지지 않아도 "받음"이 되지 않게)
        var plainBackend = new FakeBackend { Reply = "{}" };
        Check(Throws<ArgumentNullException>(() => RefusesPairing(plainBackend, assembler, null)), "RefusesPairing: validator 가 null 이면 ArgumentNullException 을 다시 던짐");
        Check(Throws<ArgumentNullException>(() => RefusesPairing(plainBackend, null, validator)), "RefusesPairing: assembler 가 null 이어도(ArgumentNullException) 거절로 세지 않고 다시 던짐");
        Check(!RefusesPairing(plainBackend, assembler, validator), "RefusesPairing: 형식 제약을 알리지 않는 백엔드는 받음 (false)");
    }

    // 2026-12-10 닮은 이름: PC 시험에서 바꿈·닮음 견본이 0/8 — 닮은 것만 말하고 받은 이름을 뺐다(MissingNameIn).
    // ① 할 일에 받은 이름을 실제 글자로 넣는다 (CheckNaming 의 닮은 이름 할 일 검사) ② 문법(GBNF)은 받은 이름 없이 문장을 끝내지 못하게 한다 — 여기서 문법을 실제로 돌려 본다
    private static void CheckNamingEcho1210(PersonaCatalog personas, ActionCatalog actions)
    {
        Console.WriteLine("=== 2026-12-10 닮은 이름: 받은 이름을 반드시 쓰는 문법 ===");
        var builder = new NpcContextBuilder(personas);
        var assembler = new PromptAssembler(personas, actions);
        var freeAssembler = new PromptAssembler(personas, actions, new PromptOptions { SentenceGrammar = false });
        ReactionRequest night = builder.Build(Naming(6, "밤하늘", "밤바다")).Request;           // 처음 · 닮음(까만 옻칠)
        ReactionRequest renamed = builder.Build(Naming(6, "밤하늘", "까망이")).Request;          // 바꿈 · 닮음
        ReactionRequest plain = builder.Build(Naming(6, "도담이", "밤바다")).Request;            // 닮지 않은 이름
        ReactionRequest restore = builder.Build(Naming(6, "밤바다", "까망이", true)).Request;    // 되돌림
        Check(NpcNaming.EchoThingOf(night) != null && NpcNaming.EchoThingOf(renamed) != null && renamed.FindFact(NpcFactKeys.NameChange) == NpcNaming.Rename,
                "견본: '밤하늘'은 처음·바꿈 모두 닮은 이름");
        Check(PromptAssembler.MustSayName(night) == "밤하늘" && PromptAssembler.MustSayName(renamed) == "밤하늘"
                && PromptAssembler.MustSayName(plain) == null && PromptAssembler.MustSayName(restore) == null,
                "받은 이름을 문법으로 강제하는 것은 닮은 이름(처음·바꿈)뿐 — 닮지 않은 이름·되돌림은 그대로");

        foreach (ReactionRequest echo in new[] { night, renamed })
        {
            var grammar = new MiniGbnf(assembler.Build(echo).Grammar);
            Func<string, bool> fits = line => grammar.Matches("line", "\"" + line + "\"");
            string kind = echo.FindFact(NpcFactKeys.NameChange);
            Check(fits("밤하늘이라니, 내 까만 옻칠이랑 꼭 닮았어!") && fits("내 옻칠을 보고 밤하늘이라 지었구나?") && fits("흠, 내 까만 옻칠 닮은 밤하늘, 좋아."),
                    kind + ": 받은 이름이 앞·가운데 어디 있든 받음");
            Check(!fits("그 이름이 내 까만 옻칠이랑 꼭 닮았어!") && !fits("새 이름이 내 옻칠이랑 잘 어울려.") && !fits("밤하늘"),
                    kind + ": 받은 이름 없이 끝내는 문장, 끝 부호 없는 대사는 받지 않음");
            Check(!fits("밤하늘이라니, 내 까만 옻칠이랑 정말 꼭 닮아서 너무너무 기뻐!") && !fits("밤하늘이야. 내 옻칠이랑 닮았지!"),
                    kind + ": 한 문장 " + PromptAssembler.SentenceMaxChars + "자를 넘거나 두 문장이면 받지 않음");
            var freeGrammar = new MiniGbnf(freeAssembler.Build(echo).Grammar);
            Check(freeGrammar.Matches("line", "\"정말 밤하늘이라 좋아\"") && !freeGrammar.Matches("line", "\"그 이름이 좋아\""),
                    kind + ": 문장 문법을 끈 문법도 받은 이름을 반드시 씀");
        }
        // 닮지 않은 이름은 예전 그대로 — 이름 없는 대사도 문법이 받는다 (이름 검사는 출력 검사가 한다)
        var plainGrammar = new MiniGbnf(assembler.Build(plain).Grammar);
        Check(plainGrammar.Matches("line", "\"이름이 생겨서 정말 뿌듯해!\"") && plainGrammar.Matches("line", "\"도담이, 정말 예쁜 이름이야!\""),
                "닮지 않은 이름의 문법은 그대로");
        // 할 일에도 받은 이름을 실제 글자로 (바꿈도) — 그 이름으로 가리키지 않는다
        for (int v = 0; v < 10; v++)
        {
            renamed.Variation = v;
            string task = NpcNaming.Task(renamed);
            Check(task.Contains("밤하늘") && task.Contains("까만 옻칠") && !task.Contains("그 이름"), "바꿈·닮음 할 일에 받은 이름과 닮은 것: " + task);
        }
        renamed.Variation = 0;

        // ---- 2차 리뷰 (CodeRabbit): 한 문장의 두 규칙 — 끝 부호 앞 글자 SentenceMaxChars 이하, 세는 글자 OneSentenceMinCore 이상 — 을 경계 양쪽에서 ----
        string body30 = "밤하늘이라니, 내 까만 옻칠이랑 정말 너무나 꼭 닮았어";
        string body31 = body30.Replace("닮았어", "닮았어요");
        Check(body30.Length == PromptAssembler.SentenceMaxChars && body31.Length == PromptAssembler.SentenceMaxChars + 1, "견본: 끝 부호 앞 30자·31자");
        string coreFour = "밤하늘 좋!";
        string coreFive = "밤하늘, 좋아!";
        Check(NpcLineChecks.Core(coreFour).Length == PromptAssembler.OneSentenceMinCore - 1 && NpcLineChecks.Core(coreFive).Length == PromptAssembler.OneSentenceMinCore,
                "견본: 세는 글자 4개·5개");
        foreach (ReactionRequest echo in new[] { night, renamed })
        {
            var grammar = new MiniGbnf(assembler.Build(echo).Grammar);
            Func<string, bool> fits = line => grammar.Matches("line", "\"" + line + "\"");
            string kind = echo.FindFact(NpcFactKeys.NameChange);
            Check(fits(body30 + "!") && fits(body30 + "!!!") && fits("…" + body30 + "?") && !fits(body31 + "!"),
                    kind + ": 끝 부호 앞 30자는 받고(끝 부호 1~3개는 따로) 31자는 받지 않음");
            Check(!fits("밤하늘!") && !fits("밤하늘~") && !fits(coreFour) && fits(coreFive) && fits("좋아, 밤하늘!") && fits("어머, 밤하늘!"),
                    kind + ": 받은 이름만으로 끝내지 못함 — 이름까지 세어 " + PromptAssembler.OneSentenceMinCore + "글자부터 받음");
        }
        // 다른 한 문장 문법과 같은 하한: 닮지 않은 이름 문법도 세는 글자 4개는 받지 않는다 (두 문법이 어긋나지 않게)
        Check(!plainGrammar.Matches("line", "\"" + coreFour + "\"") && plainGrammar.Matches("line", "\"" + coreFive + "\""),
                "닮지 않은 이름 문법과 하한이 같음");

        // ---- 2차 리뷰: 조사는 이름 칸을 채울 때와 같은 규칙 (숫자는 읽는 소리) — 할 일과 보관한 대사가 같은 이름에 다른 조사를 쓰지 않게 ----
        string[][] pairs = { new[] { "이", "가" }, new[] { "이라는", "라는" }, new[] { "과", "와" }, new[] { "을", "를" }, new[] { "으로", "로" } };
        foreach (string word in new[] { "날개1", "별3", "꽃7", "날개", "하늘", "달", "밤하늘", "Sky", "구름2" })
        {
            foreach (string[] pair in pairs)
            {
                string slotted = NpcLineSlots.Fill("{이름}{조사:" + pair[0] + "}", new SlotValues { SpiritName = word });
                Check(slotted == word + NpcLineSlots.Particle(word, pair[0], pair[1]),
                        "조사 규칙이 하나: '" + word + "' + " + pair[0] + "/" + pair[1] + " — 이름 칸 " + slotted + ", 할 일 " + word + NpcLineSlots.Particle(word, pair[0], pair[1]));
            }
        }
        Check(NpcLineSlots.Particle("날개1", "이", "가") == "이" && NpcLineSlots.Particle("날개", "이", "가") == "가" && NpcLineSlots.Particle("달", "으로", "로") == "로"
                && NpcLineSlots.Particle("날개1", "으로", "로") == "로" && NpcLineSlots.Particle("별3", "이라는", "라는") == "이라는",
                "숫자는 읽는 소리(1 일·3 삼), ㄹ 뒤 '로'");
        // 할 일(NpcNaming.Task)이 실제로 그 규칙을 쓰는지 — 숫자로 끝나는 닮은 이름으로
        ReactionRequest digit = builder.Build(Naming(6, "밤하늘1", "밤바다")).Request;
        if (Check(NpcNaming.EchoThingOf(digit) != null, "견본: '밤하늘1'도 닮은 이름"))
        {
            for (int v = 0; v < 10; v++)
            {
                digit.Variation = v;
                string task = NpcNaming.Task(digit);
                Check(!task.Contains("밤하늘1가") && !task.Contains("밤하늘1라는") && (task.Contains("밤하늘1이") || !task.Contains("밤하늘1")),
                        "숫자로 끝나는 이름의 할 일 조사가 이름 칸과 같음 (밤하늘1이·밤하늘1이라는): " + task);
            }
        }

        // ---- 2차 리뷰: 검사용 판정기가 읽지 못하는 문법이면 멈추지 않고 실패한다 ----
        Func<string, string> parseError = text =>
        {
            try
            {
                new MiniGbnf(text);
                return null;
            }
            catch (FormatException e)
            {
                return e.Message;
            }
        };
        string repeat = parseError("line ::= b{1,2}\nb ::= [a]\n");
        string missing = parseError("line ::= b c\nb ::= [a]\n");
        string unclosed = parseError("line ::= (b\nb ::= [a]\n");
        Check(repeat != null && repeat.Contains("line") && missing != null && missing.Contains("c") && unclosed != null,
                "읽지 못하는 꼴({m,n})·없는 규칙·닫히지 않은 괄호는 규칙 이름과 함께 실패: " + repeat + " / " + missing + " / " + unclosed);
        Check(parseError("line ::= \"\\\"\" b+ (c | b)? \"\\\"\"\nb ::= [^\"]\nc ::= [.]\n") == null, "읽을 수 있는 꼴은 그대로 읽음");
    }

    // 검사용 작은 GBNF 판정기: 문자열 리터럴·글자 묶음([..], [^..])·규칙 이름·괄호·| ·? * + 만 읽는다 (PromptAssembler.Grammar 가 쓰는 만큼).
    // 글 전체가 그 규칙과 맞는지만 본다 — 끝 위치 집합을 따라가는 방식이라 되돌아가기 없이 모든 갈래를 본다
    private sealed class MiniGbnf
    {
        private abstract class Node { }
        private sealed class Lit : Node { public string Text; }
        private sealed class Cls : Node { public bool Negated; public List<char> Chars = new List<char>(); public List<KeyValuePair<char, char>> Ranges = new List<KeyValuePair<char, char>>(); }
        private sealed class Ref : Node { public string Name; }
        private sealed class Seq : Node { public List<Node> Items = new List<Node>(); }
        private sealed class Alt : Node { public List<Node> Options = new List<Node>(); }
        private sealed class Rep : Node { public Node Inner; public int Min; public bool Many; }

        private readonly Dictionary<string, Node> rules = new Dictionary<string, Node>();
        private readonly Dictionary<string, HashSet<int>> memo = new Dictionary<string, HashSet<int>>();
        private string text;
        private string src;
        private string rule;
        private int at;

        public MiniGbnf(string grammar)
        {
            foreach (string raw in grammar.Split('\n'))
            {
                if (raw.Trim().Length == 0)
                {
                    continue;
                }
                int sep = raw.IndexOf("::=", StringComparison.Ordinal);
                if (sep < 0)
                {
                    throw new FormatException("GBNF 규칙이 아님: " + raw);
                }
                rule = raw.Substring(0, sep).Trim();
                src = raw.Substring(sep + 3);
                at = 0;
                Node body = ParseAlt();
                Skip();
                if (at < src.Length)
                {
                    throw Unsupported("남은 글");   // 닫히지 않은 ')' 등 — 읽다 만 채로 두지 않는다
                }
                rules[rule] = body;
            }
            // 없는 규칙을 가리키면 판정할 때가 아니라 읽을 때 알린다
            foreach (KeyValuePair<string, Node> pair in rules)
            {
                CheckRefs(pair.Key, pair.Value);
            }
        }

        // 이 판정기가 읽지 못하는 꼴({m,n} 반복 등)이면 멈추거나 빈 규칙을 만들지 않고 규칙 이름·자리와 함께 실패한다 (CodeRabbit 리뷰: 빈 이름을 끝없이 더해 Verify 가 멈췄다)
        private FormatException Unsupported(string what)
        {
            return new FormatException("검사용 GBNF 판정기가 읽지 못함 (" + what + "): 규칙 " + rule + ", " + at + "번째 글자 '"
                    + (at < src.Length ? src.Substring(at, Math.Min(10, src.Length - at)) : "") + "'");
        }

        private void CheckRefs(string owner, Node node)
        {
            var reference = node as Ref;
            if (reference != null && !rules.ContainsKey(reference.Name))
            {
                throw new FormatException("검사용 GBNF 판정기: 규칙 " + owner + " 이 없는 규칙 " + reference.Name + " 을 가리킴");
            }
            var seq = node as Seq;
            if (seq != null)
            {
                seq.Items.ForEach(item => CheckRefs(owner, item));
            }
            var alt = node as Alt;
            if (alt != null)
            {
                alt.Options.ForEach(option => CheckRefs(owner, option));
            }
            var rep = node as Rep;
            if (rep != null)
            {
                CheckRefs(owner, rep.Inner);
            }
        }

        public bool Matches(string rule, string input)
        {
            text = input;
            memo.Clear();
            return Ends(rules[rule], 0, rule).Contains(input.Length);
        }

        private void Skip()
        {
            while (at < src.Length && (src[at] == ' ' || src[at] == '\t'))
            {
                at++;
            }
        }

        private Node ParseAlt()
        {
            var alt = new Alt();
            alt.Options.Add(ParseSeq());
            Skip();
            while (at < src.Length && src[at] == '|')
            {
                at++;
                alt.Options.Add(ParseSeq());
                Skip();
            }
            return alt.Options.Count == 1 ? alt.Options[0] : alt;
        }

        private Node ParseSeq()
        {
            var seq = new Seq();
            while (true)
            {
                Skip();
                if (at >= src.Length || src[at] == '|' || src[at] == ')')
                {
                    return seq;
                }
                Node atom;
                char c = src[at];
                if (c == '"')
                {
                    at++;
                    var lit = new StringBuilder();
                    while (src[at] != '"')
                    {
                        lit.Append(src[at] == '\\' ? Escaped() : src[at++]);
                    }
                    at++;
                    atom = new Lit { Text = lit.ToString() };
                }
                else if (c == '[')
                {
                    at++;
                    var cls = new Cls();
                    if (src[at] == '^')
                    {
                        cls.Negated = true;
                        at++;
                    }
                    while (src[at] != ']')
                    {
                        char first = src[at] == '\\' ? Escaped() : src[at++];
                        if (src[at] == '-' && src[at + 1] != ']')
                        {
                            at++;
                            char last = src[at] == '\\' ? Escaped() : src[at++];
                            cls.Ranges.Add(new KeyValuePair<char, char>(first, last));
                        }
                        else
                        {
                            cls.Chars.Add(first);
                        }
                    }
                    at++;
                    atom = cls;
                }
                else if (c == '(')
                {
                    at++;
                    atom = ParseAlt();
                    Skip();
                    if (at >= src.Length || src[at] != ')')
                    {
                        throw Unsupported("닫는 괄호 없음");
                    }
                    at++;
                }
                else
                {
                    int start = at;
                    while (at < src.Length && (char.IsLetterOrDigit(src[at]) || src[at] == '-' || src[at] == '_'))
                    {
                        at++;
                    }
                    if (at == start)
                    {
                        throw Unsupported("모르는 글자");
                    }
                    atom = new Ref { Name = src.Substring(start, at - start) };
                }
                if (at < src.Length && (src[at] == '?' || src[at] == '*' || src[at] == '+'))
                {
                    char op = src[at++];
                    atom = new Rep { Inner = atom, Min = op == '+' ? 1 : 0, Many = op != '?' };
                }
                seq.Items.Add(atom);
            }
        }

        private char Escaped()
        {
            char e = src[at + 1];
            at += 2;
            return e == 'n' ? '\n' : e == 'r' ? '\r' : e == 't' ? '\t' : e;
        }

        // 규칙(이름 있는 것)만 위치마다 기억한다 — 같은 규칙을 같은 자리에서 다시 풀지 않는다
        private HashSet<int> Ends(Node node, int pos, string ruleName)
        {
            string key = ruleName == null ? null : ruleName + "@" + pos;
            HashSet<int> cached;
            if (key != null && memo.TryGetValue(key, out cached))
            {
                return cached;
            }
            HashSet<int> result = Step(node, pos);
            if (key != null)
            {
                memo[key] = result;
            }
            return result;
        }

        private HashSet<int> Step(Node node, int pos)
        {
            var result = new HashSet<int>();
            var lit = node as Lit;
            if (lit != null)
            {
                if (string.CompareOrdinal(text, pos, lit.Text, 0, lit.Text.Length) == 0 && pos + lit.Text.Length <= text.Length)
                {
                    result.Add(pos + lit.Text.Length);
                }
                return result;
            }
            var cls = node as Cls;
            if (cls != null)
            {
                if (pos < text.Length)
                {
                    char c = text[pos];
                    bool inside = cls.Chars.Contains(c) || cls.Ranges.Any(r => c >= r.Key && c <= r.Value);
                    if (inside != cls.Negated)
                    {
                        result.Add(pos + 1);
                    }
                }
                return result;
            }
            var reference = node as Ref;
            if (reference != null)
            {
                return Ends(rules[reference.Name], pos, reference.Name);
            }
            var seq = node as Seq;
            if (seq != null)
            {
                var current = new HashSet<int> { pos };
                foreach (Node item in seq.Items)
                {
                    var next = new HashSet<int>();
                    foreach (int p in current)
                    {
                        next.UnionWith(Step(item, p));
                    }
                    current = next;
                    if (current.Count == 0)
                    {
                        break;
                    }
                }
                return current;
            }
            var alt = node as Alt;
            if (alt != null)
            {
                foreach (Node option in alt.Options)
                {
                    result.UnionWith(Step(option, pos));
                }
                return result;
            }
            var rep = (Rep)node;
            var frontier = new HashSet<int> { pos };
            if (rep.Min == 0)
            {
                result.Add(pos);
            }
            int rounds = 0;
            while (frontier.Count > 0 && rounds++ < text.Length + 1)
            {
                var next = new HashSet<int>();
                foreach (int p in frontier)
                {
                    foreach (int e in Step(rep.Inner, p))
                    {
                        if (e > p && result.Add(e))
                        {
                            next.Add(e);
                        }
                    }
                }
                frontier = rep.Many ? next : new HashSet<int>();
            }
            return result;
        }
    }

    // CodeRabbit 리뷰 (2026-12-09 minor, 둘째): ① 견본 요청의 지어낸 시각이 상황을 바꾸지 않음 ② 지난 이야기 꺼내기에 닿는 상태 ③ 관리 대체 대사의 부탁
    private static void CheckCodeRabbitMinor1209Late(PersonaCatalog personas)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 2026-12-09 둘째 (견본 시각·지난 이야기에 닿는 상태·관리 대체 대사의 부탁) ===");
        var builder = new NpcContextBuilder(personas);

        // ① 서버 시각이 없는 흐려짐: 12-01 23시 정화, 오늘 12-04 — 날짜로 3일이라 방치한 흐려짐이다. 견본에 13시를 지어 넣으면 62시간(덜 나은 흐려짐)으로 보아
        //    같은 상태의 실제 요청과 상황(= 칸 있는 대사의 열쇠)이 어긋났다. 견본 시간대는 탭 인사에만 넣는다
        Func<string, NpcContextInput> late = input => new NpcContextInput
        {
            RelicId = 6, Mode = InteractionMode.Owner, Input = input, Today = new DateTime(2026, 12, 4), Clarity = "FADED", AwakeningStage = "AWAKENED",
            LastPurifiedAt = new DateTime(2026, 12, 1, 23, 0, 0), Memory = new List<MemoryEntry>()
        };
        Check(NpcContextBuilder.PartlyRestored("FADED", new DateTime(2026, 12, 1, 23, 0, 0), new DateTime(2026, 12, 4, 13, 0, 0), new DateTime(2026, 12, 4))
                && !NpcContextBuilder.PartlyRestored("FADED", new DateTime(2026, 12, 1, 23, 0, 0), null, new DateTime(2026, 12, 4)),
                "전제: 13시를 지어 넣으면 덜 나은 흐려짐(62시간), 시각이 없으면 날짜로 3일이라 방치");
        List<ReactionRequest> templates = builder.PrefetchTemplates(late(NpcInputs.Tap));
        ReactionRequest askTemplate = templates.FirstOrDefault(r => r.Input == NpcInputs.AskStatus);
        ReactionRequest askDirect = builder.Build(late(NpcInputs.AskStatus)).Request;
        Check(askTemplate != null && askTemplate.Situation == askDirect.Situation && askDirect.Situation.Contains("오래 관리를 받지 못해")
                && NpcLineCache.TemplateKeyOf(askTemplate) == NpcLineCache.TemplateKeyOf(askDirect),
                "견본 안부는 같은 상태의 실제 요청과 같은 상황·같은 열쇠 (방치한 흐려짐) ← " + (askTemplate != null ? askTemplate.Situation : "(견본 없음)"));
        ReactionRequest careTemplate = templates.FirstOrDefault(r => r.Input == NpcInputs.Care && r.FindFact(NpcFactKeys.CareResult) == "흐려짐→선명");
        Check(templates.Count(r => r.Input == NpcInputs.Care) == 3 && careTemplate != null && careTemplate.Situation == "주인이 오랜만에 관리해 주었다.",
                "견본 관리: 덜 나은 흐려짐이 아니므로 마저 닦는 견본 없이 세 상태, 흐려짐 관리는 '오랜만에' ← "
                + string.Join(" | ", templates.Where(r => r.Input == NpcInputs.Care).Select(r => r.Situation).ToArray()));
        ReactionRequest tapTemplate = templates.FirstOrDefault(r => r.Input == NpcInputs.Tap);
        Check(tapTemplate != null && tapTemplate.FindFact(NpcFactKeys.TimeOfDay) == "낮" && askTemplate != null && askTemplate.FindFact(NpcFactKeys.TimeOfDay) == null,
                "탭 인사 견본만 견본 시간대(낮)를 씀");
        NpcContextInput withClock = late(NpcInputs.Tap);
        withClock.Now = new DateTime(2026, 12, 4, 0, 30, 0);   // 서버 시각이 있으면 그대로 — 49시간 30분이라 덜 나은 흐려짐
        ReactionRequest clockAsk = builder.PrefetchTemplates(withClock).FirstOrDefault(r => r.Input == NpcInputs.AskStatus);
        withClock.Input = NpcInputs.AskStatus;
        Check(clockAsk != null && clockAsk.Situation.Contains(NpcContextBuilder.PartlyRestoredSituation) && clockAsk.Situation == builder.Build(withClock).Request.Situation,
                "서버 시각이 있으면 견본도 그 시각으로 (지난 시간으로 덜 나은 흐려짐)");

        // ② 지난 이야기 꺼내기(recall)의 구간: 관리 뒤 2일(RecallAfterCareDays)부터. 서버 기본(흐려짐 3일)이면 선명인 동안 마지막 정화는 날짜로 3일 안이라
        //    예전처럼 최근 관리(3일 안)를 먼저 보면 관리 기록이 있는 주인은 꺼내기에 닿지 않았다 — 꺼내기는 Lv.3 건물의 4일째 선명뿐이었다 (CodeRabbit 리뷰)
        var story = new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다");
        Func<int?, MemoryEntry[], string> askKey = (days, memory) => builder.Build(Owner(6, NpcInputs.AskStatus, "CLEAR", days, memory)).KeyFact;
        Check(NpcContextBuilder.RecallAfterCareDays == 2 && NpcContextBuilder.RecentCareDays >= NpcContextBuilder.LongGapDays,
                "전제: 회상은 관리 뒤 2일부터, 최근 관리 구간(3일)은 선명 구간(기본 3일)을 덮음");
        Check(askKey(0, new[] { story }) == "recent_care" && askKey(1, new[] { story }) == "recent_care",
                "관리 당일·다음 날은 꺼낼 기억이 있어도 최근 관리 ← " + askKey(0, new[] { story }) + " / " + askKey(1, new[] { story }));
        Check(askKey(2, new[] { story }) == "recall" && askKey(3, new[] { story }) == "recall",
                "기본 주인: 관리 뒤 2·3일째 선명이면 꺼낼 기억이 있을 때 지난 이야기 ← " + askKey(2, new[] { story }) + " / " + askKey(3, new[] { story }));
        Check(askKey(2, new MemoryEntry[0]) == "recent_care" && askKey(3, new MemoryEntry[0]) == "recent_care" && askKey(4, new MemoryEntry[0]) == "none",
                "꺼낼 기억이 없으면 3일 안은 그대로 최근 관리, 그 뒤는 평소 안부");
        var recalledOnly = new MemoryEntry(3, NpcActions.TellStory, "주인에게 옻칠 자개 이야기를 들려줬다") { Recalled = true };
        var pendingRest = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
        Check(askKey(2, new[] { recalledOnly }) == "recent_care" && askKey(2, new[] { story, pendingRest }) == "recent_care",
                "모두 꺼냈거나 꺼낸 뒤 한 번 쉴 차례면 2일째도 최근 관리 (번갈아 나오기 그대로)");
        Check(askKey(4, new[] { story }) == "recall" && askKey(null, new[] { story }) == "recall"
                && builder.Build(Owner(6, NpcInputs.AskStatus, "FADED", 2, story)).KeyFact == "faded",
                "4일째(Lv.3)·관리 기록 없음은 예전처럼 꺼냄, 흐려짐은 꺼낼 기억이 있어도 관리 부탁이 먼저");
        Check(ContextSamples().Any(p => p.Key.Contains("지난 이야기") && p.Value.Clarity == "CLEAR"
                        && p.Value.LastPurifiedAt.HasValue && (p.Value.Today.Date - p.Value.LastPurifiedAt.Value.Date).Days < NpcContextBuilder.LongGapDays && builder.Build(p.Value).KeyFact == "recall"),
                "--live 견본 '지난 이야기'는 기본 주인이 만들 수 있는 상태(선명, 관리 뒤 3일 안)이고 꺼내기로 감");
        ReactionRequest[] prefetched = builder.PrefetchTemplates(Owner(6, NpcInputs.Tap, "CLEAR", 2, story)).Where(r => r.Input == NpcInputs.AskStatus).ToArray();
        Check(prefetched.Length == 2 && prefetched[0].Candidates.Exists(c => c.ActionId == NpcActions.RecallTalk)
                && prefetched[1].Situation == "주인이 안부를 물었다. 너는 2일 전에 닦아 관리를 받았다. 고마움을 전한다.",
                "미리 만들기: 2일째 꺼낼 차례면 꺼내는 안부와 그다음(꺼낼 것이 없는) 최근 관리 안부를 함께 만듦 ← "
                + string.Join(" | ", prefetched.Select(r => r.Situation).ToArray()));

        // ③ 관리 대체 대사: 정화 부탁 장면에 띄운 기본 대사는 부탁이 든 것이어야 한다 — AsksCare 만 보면 "몸이 흐려졌어."도 기본 대사로 셌다
        ReactionRequest faded = builder.Build(Owner(6, NpcInputs.AskStatus, "FADED", 4)).Request;
        NpcResponse statusOnly = NpcResponse.Show(faded, ReactionResult.Success(faded.RequestId, NpcActions.AnswerStatus, NpcTargets.Player, "몸이 흐려졌어.", ReactionSource.Rule), null, "기본");
        NpcResponse withAsk = NpcResponse.Show(faded, ReactionResult.Success(faded.RequestId, NpcActions.AnswerStatus, NpcTargets.Player, "몸이 흐려졌어. 닦아 줄래?", ReactionSource.Rule), null, "기본");
        Check(statusOnly.Reaction.AsksCare && !NpcLineChecks.HasAsk(statusOnly.Reaction.Line), "전제: 부탁 없는 상태 대사도 AsksCare (행동·선명도로 정함)");
        Check(!ShowsCareFallback(statusOnly) && ShowsCareFallback(withAsk), "관리 대체 대사 판정: 부탁 없는 상태 대사는 아님, 부탁이 든 대사는 맞음");
    }

    // action 이 T(또는 그 하위) 예외를 던지면 true, 던지지 않으면 false. 다른 예외는 그대로 던진다
    private static bool Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return true;
        }
        return false;
    }

    // 띄운 것이 정화 부탁이 든 기본 대사인지. AsksCare 는 행동·선명도로 정해(NpcActions.AsksCare) 띄운 글을 보지 않는다 — "몸이 흐려졌어."만 띄워도
    // AsksCare 라 예전 판정은 부탁 없는 대사를 '기본 대사'로 셌다. 띄운 대사에 부탁이 있는지(NpcLineChecks.HasAsk)도 본다 (CodeRabbit 리뷰)
    private static bool ShowsCareFallback(NpcResponse response)
    {
        return response != null && response.ShouldShow && response.Reaction != null && response.Reaction.Source == ReactionSource.Rule
                && response.Reaction.AsksCare && NpcLineChecks.HasAsk(response.Reaction.Line);
    }

    // 그 자리 생성이 실패했을 때 띄울 것의 종류가 run.py(failure_line)와 같은지: 정화 부탁 장면은 기본 대사, 그 밖은 까먹은 말 (2026-12-09).
    // 요청 관리자(NpcRequestManager)에 늘 검사에 걸리는 모델을 붙여 실제로 띄운 것을 본다 — 예전에는 기본 대사 생성기와 AsksCare 로 관리자의 분기를
    // 시험 안에서 다시 짜서 견줘, 관리자의 분기(ForgetOnFailure·닮은 이름의 기본 대사 등)가 바뀌어도 통과했다 (CodeRabbit 리뷰)
    private static void CheckForgotKind1209(List<Dictionary<string, object>> scenes, ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions,
            DefaultLineCatalog lines, string expectedPath)
    {
        var expected = (Dictionary<string, object>)Json.DeserializeObject(ReadText(expectedPath));
        object raw;
        if (!expected.TryGetValue("_failureKind", out raw))
        {
            Check(false, "기준 json 에 실패 때 띄울 것(_failureKind)이 없음");
            return;
        }
        var wants = (Dictionary<string, object>)raw;
        var backend = new FakeBackend { Reply = "JSON 이 아닌 답" };   // 늘 검사에 걸린다 (NotJson)
        var slm = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions), new NpcOutputValidator(new NpcLineFilter(forbidden), personas));
        slm.LoadAsync(CancellationToken.None).Wait();
        var manager = new NpcRequestManager(slm, new RuleBasedReactionGenerator(lines, new Random(7))) { SlmTimeout = TimeSpan.FromSeconds(5), UsePrefetched = false };
        Check(slm.IsReady && manager.ForgetOnFailure, "전제: 모델이 준비됐고 실패하면 까먹은 말을 띄우는 것이 기본");
        int same = 0;
        int careScenes = 0;
        foreach (Dictionary<string, object> scene in scenes)
        {
            string id = (string)scene["id"];
            if (!wants.ContainsKey(id))
            {
                continue;
            }
            int calls = backend.Calls;
            NpcResponse response = Ask(manager, ToRequest(scene));
            bool forgot = response.ShouldShow && Array.IndexOf(NpcRequestManager.ForgotLines, response.Reaction.Line) >= 0
                    && response.Note.EndsWith(NpcRequestManager.ForgotNote);
            // 기본 대사는 정화 부탁이 든 것이어야 한다 (S03 등 — 부탁이 빠지면 주인이 관리할 줄 모른다)
            bool careDefault = !forgot && ShowsCareFallback(response);
            string got = forgot ? "까먹은 말" : careDefault ? "기본 대사" : "그 밖 (" + response.Note + ")";
            if (careDefault)
            {
                careScenes++;
            }
            if (backend.Calls > calls && response.UsedFallback && got == (string)wants[id])
            {
                same++;
            }
            else
            {
                Check(false, "[실패 때 띄울 것] " + id + ": 요청 관리자 " + got + " (모델 " + (backend.Calls - calls) + "번), run.py " + wants[id]
                        + " ← " + (response.Reaction != null ? response.Reaction.Line : ""));
            }
        }
        Check(same == wants.Count && careScenes > 0 && careScenes < wants.Count,
                "요청 관리자가 실패 때 띄운 것이 run.py 와 같음 (정화 부탁 장면 " + careScenes + "개는 부탁이 든 기본 대사, 나머지는 까먹은 말): " + same + "/" + wants.Count);
    }

    // 2026-12-09 대사 다양성 (2026-12-08 Kanana 시험 분석): ① 관리 감사의 두 문장 남기기 ② 보관함 뼈대 겹침 ④ 미리 만들기 샘플링(LM Studio 본문) ⑤ '오랜만에' 자리의 말 돌리기.
    // 검사마다 고침을 끄면(예전 동작) 실패하는 것을 먼저 확인한다(전제)
    private static void CheckDiversity1209(PersonaCatalog personas, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 2026-12-09 대사 다양성 (두 문장·보관함 뼈대·미리 만들기 샘플링·'오랜만에' 자리의 말) ===");
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);

        // ① 관리 감사: 길이에 들면 두 문장 다, 최근 대사와 같으면 모델이 쓴 다른 문장, 검사에 걸리는 짝은 버리고 예전 한 문장
        const string twoSentences = "몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!";
        Check(NpcLineChecks.KeepOneSentence(twoSentences, false) == "관리해 줘서 고마워, 진짜!", "전제: 한 문장 줄이기는 고마움 문장만 남김");
        Check(NpcLineChecks.KeepThanksSentences(twoSentences, 30, null, null) == twoSentences
                && NpcLineChecks.KeepThanksSentences(twoSentences, 20, null, null) == "관리해 줘서 고마워, 진짜!",
                "두 문장이 길이에 들면 둘 다, 넘치면 예전 한 문장");
        Check(NpcLineChecks.KeepThanksSentences(twoSentences, 30, null, text => false) == "관리해 줘서 고마워, 진짜!",
                "어느 것도 검사를 통과하지 못하면 예전 한 문장 (다시 만드는 횟수가 늘지 않음)");
        Check(NpcLineChecks.KeepThanksSentences("정말 개운해. 관리해 줘서 고마워! 또 놀", 40, null, null) == "정말 개운해. 관리해 줘서 고마워!",
                "끝 부호 없이 끊긴 마지막 조각은 짝으로 고르지 않음");
        ReactionRequest care = Request(9, InteractionMode.Owner, NpcInputs.Care, NpcActions.ThankJoyful);
        care.Situation = "주인이 관리하기를 골랐고, 주인이 관리해 주었다.";
        OutputCheck kept = validator.Check(Out("thank_joyful", "player", twoSentences), care);
        Check(kept.IsValid && kept.Line == twoSentences, "관리 감사의 두 문장이 그대로 띄워짐 ← " + kept.Line + " " + kept.Problem + " " + kept.Detail);
        care.RecentLines = new List<string> { twoSentences };
        OutputCheck nextBest = validator.Check(Out("thank_joyful", "player", twoSentences), care);
        Check(nextBest.IsValid && nextBest.Line == "관리해 줘서 고마워, 진짜!", "두 문장이 최근 대사와 같으면 다음 차례(예전 한 문장) ← " + nextBest.Line + " " + nextBest.Problem);
        care.RecentLines = new List<string> { "관리해 줘서 고마워, 진짜!" };
        Check(PromptAssembler.FindRepeat(NpcLineChecks.KeepOneSentence(twoSentences, false), care.RecentLines).HasValue,
                "전제: 예전 한 문장(고마움 문장)은 최근 대사와 같아 반복으로 걸러졌다 (다시 만들기)");
        OutputCheck other = validator.Check(Out("thank_joyful", "player", twoSentences), care);
        Check(other.IsValid && other.Line == twoSentences,
                "고마움 문장이 최근 대사와 같아도 모델이 쓴 두 문장으로 살림 (다시 만들지 않음) ← " + other.Line + " " + other.Problem + " " + other.Detail);
        Check(NpcLineChecks.KeepThanksSentences(twoSentences, 30, null, text => text == "몸이 너무 가뿐해!") == "몸이 너무 가뿐해!",
                "짝·고마움 문장이 모두 걸리면 혼자 설 수 있는 다른 문장");
        care.RecentLines = new List<string> { twoSentences, "관리해 줘서 고마워, 진짜!" };
        OutputCheck allSeen = validator.Check(Out("thank_joyful", "player", twoSentences), care);
        Check(!allSeen.IsValid && allSeen.Problem == OutputProblem.Repeated && allSeen.Line == "관리해 줘서 고마워, 진짜!",
                "모두 최근 대사와 같으면 예전처럼 한 문장이 반복으로 걸림 ← " + allSeen.Line + " " + allSeen.Problem);
        care.RecentLines = new List<string>();
        const string discovered = "몸이 가벼워졌구나! 관리해 줘서 고마워!";
        Check(NpcLineChecks.DiscoveryEnding(discovered, NpcActions.ThankJoyful) != null, "전제: 두 문장 짝은 발견 어미로 걸림");
        OutputCheck fallback = validator.Check(Out("thank_joyful", "player", discovered), care);
        Check(fallback.IsValid && fallback.Line == "관리해 줘서 고마워!",
                "검사에 걸리는 짝은 버리고 통과하는 한 문장 (두 문장을 남겨 다시 만들게 되지 않음) ← " + fallback.Line + " " + fallback.Problem);

        // ② 보관함: 첫 낱말·꾸밈말만 다른 대사(뼈대 겹침)는 넣지 않고, 꺼낼 때는 최근 대사와 덜 겹치는 것부터, 꽉 차면 가장 겹치는 것을 바꿈
        const string light = "와, 정말 몸이 가벼워졌어! 고마워!";
        const string lightAgain = "히힛, 몸이 너무 가벼워졌어! 고마워!";
        Check(PromptAssembler.SimilarLine(lightAgain, light) == null && NpcLineChecks.SkeletonOverlap(lightAgain, light) >= NpcLineCache.SkeletonCloseness,
                "전제: 첫 낱말·꾸밈말만 다른 대사는 반복 기준(90%)으로는 다른 대사, 뼈대로는 같은 대사 ← " + NpcLineChecks.Skeleton(light) + " / " + NpcLineChecks.Skeleton(lightAgain));
        ReactionRequest tap = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        tap.Situation = "주인이 낮에 찾아와 너를 탭했다.";
        Func<string, ReactionResult> made = text => ReactionResult.Success("d", "greet", "player", text, ReactionSource.Slm);
        var cache = new NpcLineCache();
        Check(cache.Add(tap, made(light)) && !cache.Add(tap, made(lightAgain)) && cache.Count(tap) == 1, "뼈대가 80% 이상 겹치는 대사는 보관함에 넣지 않음");
        // 첫 낱말이 꾸밈말('훨씬'·'자주' — 첫 낱말로도 쓴다)이면 그것만 빠지고 다음 내용 낱말은 남는다 (제3자 검토: 예전에는 '햇살이'·'이불이'까지 떼어 같은 뼈대가 됐다)
        Check(NpcLineChecks.Skeleton("훨씬 햇살이 따뜻하게 느껴져!") == "햇살이따뜻하게느껴져"
                && NpcLineChecks.SkeletonOverlap("훨씬 햇살이 따뜻하게 느껴져!", "훨씬 이불이 따뜻하게 느껴져!") < NpcLineCache.SkeletonCloseness
                && NpcLineChecks.Skeleton("와, 햇살이 따뜻하게 느껴져!") == "햇살이따뜻하게느껴져",
                "뼈대: 첫 낱말이 꾸밈말이면 다음 낱말을 떼지 않음 ← " + NpcLineChecks.Skeleton("훨씬 햇살이 따뜻하게 느껴져!") + " "
                + NpcLineChecks.SkeletonOverlap("훨씬 햇살이 따뜻하게 느껴져!", "훨씬 이불이 따뜻하게 느껴져!").ToString("0.00"));

        // 흐려진 안부는 코드가 붙인 앞 문장이 같으므로 부탁 부분끼리 견줌 (반복 기준 PromptAssembler.SimilarLine 과 같은 까닭)
        const string askWipe = "마지막 관리가 {날수}일 전이었어. 시간 되면 닦아 줄래?";
        const string askWake = "마지막 관리가 {날수}일 전이었어. 시간 되면 깨워 줄래?";
        Check(PromptAssembler.SimilarLine(askWipe, askWake) == null && NpcLineChecks.SkeletonOverlap(askWipe, askWake) >= NpcLineCache.SkeletonCloseness,
                "전제: 앞 문장까지 견주면 부탁이 달라도 뼈대로 같은 대사 ← " + NpcLineChecks.SkeletonOverlap(askWipe, askWake).ToString("0.00"));
        Check(!NpcLineCache.TooClose(askWipe, askWake) && NpcLineCache.SkeletonOverlap(askWipe, askWake) < NpcLineCache.SkeletonCloseness,
                "흐려진 안부: 앞 문장이 같으면 부탁 부분의 뼈대로 견줌 ← " + NpcLineCache.SkeletonOverlap(askWipe, askWake).ToString("0.00"));
        Check(NpcLineCache.SkeletonOverlap("마지막 관리가 {날수}일 전이었어. 우와, 정말 몸이 가벼워졌어!", "관리받은 지 {날수}일이 지났어. 우와, 정말 몸이 가벼워졌어!")
                == NpcLineChecks.SkeletonOverlap("마지막 관리가 {날수}일 전이었어. 우와, 정말 몸이 가벼워졌어!", "관리받은 지 {날수}일이 지났어. 우와, 정말 몸이 가벼워졌어!"),
                "흐려진 안부: 앞 문장의 꼴이 다르면 전체 대사로 견줌");

        const string breeze = "우와, 바람이 시원해서 좋아.";
        const string patrol = "왔구나, 순찰은 내가 했어.";
        const string breezeShown = "히힛, 바람이 시원해서 정말 좋아!";
        var order = new NpcLineCache();
        Check(order.Add(tap, made(breeze)) && order.Add(tap, made(patrol)), "꺼내기 순서 시험: 둘을 넣음");
        Check(!PromptAssembler.FindRepeat(breeze, new[] { breezeShown }).HasValue && NpcLineChecks.SkeletonOverlap(breeze, breezeShown) >= NpcLineCache.SkeletonCloseness,
                "전제: 먼저 넣은 대사는 최근 대사와 90% 아래라 예전에는 그것을 꺼냈다");
        ReactionResult takenFirst = order.TryTake(tap, new[] { breezeShown });
        Check(takenFirst != null && takenFirst.Line == patrol && order.Count(tap) == 1,
                "최근 대사와 뼈대가 덜 겹치는 대사부터 꺼냄 ← " + (takenFirst != null ? takenFirst.Line : "null"));
        ReactionResult takenNext = order.TryTake(tap, new[] { breezeShown });
        Check(takenNext != null && takenNext.Line == breeze, "겹치는 대사도 90% 아래면 다음에 꺼내 씀 (버리지 않음)");
        ReactionResult takenPlain = new Func<ReactionResult>(() =>
        {
            var plain = new NpcLineCache();
            plain.Add(tap, made(breeze));
            plain.Add(tap, made(patrol));
            return plain.TryTake(tap, null);
        })();
        Check(takenPlain != null && takenPlain.Line == breeze, "최근 대사가 없으면 예전처럼 먼저 넣은 것부터");

        const string sunny = "히힛, 햇살이 따뜻해서 좋아.";
        const string song = "우와, 같이 노래 부르자.";
        // 칸 있는 대사(AddTemplate): 변형들이 모두 쓰는 대사로 꽉 찼으면, 그 대사를 쓰던 변형이 모두 새 대사도 쓸 때 가장 겹치는 것을 덜 겹치는 새 대사로 바꿈
        var full = new NpcLineCache { MaxPerKey = 3 };
        Check(full.AddTemplate(tap, made(breeze), 45) && full.AddTemplate(tap, made(sunny), 45) && full.AddTemplate(tap, made(patrol), 45) && full.TemplateCount(tap) == 3,
                "꽉 찬 칸 시험: 셋을 넣음 (바람·햇살 대사는 뼈대가 조금 겹친다 ← " + NpcLineChecks.SkeletonOverlap(breeze, sunny).ToString("0.00") + ")");
        Check(full.AddTemplate(tap, made(song), 45) && full.TemplateCount(tap) == 3 && !full.TemplateLinesFor(tap).Contains(breeze) && full.TemplateLinesFor(tap).Contains(song),
                "꽉 찼으면 다른 대사와 가장 겹치는 것을 덜 겹치는 새 대사로 바꿈 (예전에는 넣지 않았다) ← " + string.Join(" / ", full.TemplateLinesFor(tap).ToArray()));
        Check(!full.AddTemplate(tap, made("히힛, 바람이 시원해서 기뻐."), 45), "새 대사가 더 겹치면 바꾸지 않음");
        // 서버 값까지 같은 대사(Add)는 같은 열쇠를 쓰는 다른 요청의 최근 대사를 몰라, 이 요청이 쓰는 대사로 꽉 찼으면 예전처럼 넣지 않는다 (바꾸면 다른 요청과 번갈아 비울 수 있다)
        var exactFull = new NpcLineCache { MaxPerKey = 3 };
        exactFull.Add(tap, made(breeze));
        exactFull.Add(tap, made(sunny));
        exactFull.Add(tap, made(patrol));
        Check(!exactFull.Add(tap, made(song)) && exactFull.Count(tap) == 3 && exactFull.LinesFor(tap).Contains(breeze),
                "서버 값까지 같은 대사: 이 요청이 쓰는 대사로 꽉 찼으면 바꾸지 않음 ← " + string.Join(" / ", exactFull.LinesFor(tap).ToArray()));
        Check(exactFull.Add(tap, made(song), new[] { breeze }) && exactFull.Count(tap) == 3 && !exactFull.LinesFor(tap).Contains(breeze),
                "서버 값까지 같은 대사: 이 요청이 못 쓰는 대사(최근 대사와 같음)는 비우고 넣음");
        bool emptyAdd;
        try
        {
            emptyAdd = new NpcLineCache { MaxPerKey = 0 }.Add(tap, made(song), null);
        }
        catch (ArgumentOutOfRangeException)
        {
            emptyAdd = true;
        }
        Check(!emptyAdd, "MaxPerKey 0 이면 예외 없이 넣지 않음");

        ReactionRequest templated = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        templated.Situation = "주인이 낮에 찾아와 너를 탭했다.";
        var templates = new NpcLineCache();
        Check(templates.AddTemplate(templated, made(light), 45) && !templates.AddTemplate(templated, made(lightAgain), 45),
                "칸 있는 대사도 뼈대가 겹치면 넣지 않음");
        var stored = templates.ExportTemplates();
        stored.Add(new NpcLineCache.StoredTemplate { Key = stored[0].Key, At = stored[0].At, Result = made(lightAgain) });
        var reloaded = new NpcLineCache();
        Check(reloaded.ImportTemplates(stored) == 2,
                "파일에서 읽을 때는 반복 기준(90%)만 봄 — 뼈대가 가까운 줄도 다른 변형을 위해 보관한 것이라 버리지 않음 (다시 켤 때마다 다시 만들지 않게)");
        stored.Add(new NpcLineCache.StoredTemplate { Key = stored[0].Key, At = stored[0].At, Result = made(light) });
        Check(new NpcLineCache().ImportTemplates(stored) == 2, "파일에서 읽을 때 같은 대사(90%)는 넣지 않음");

        // ④ LM Studio: 미리 만들기의 본문만 온도 0.9, min_p 는 정했을 때만 보낸다 (LM Studio 가 받는지 문서로 확인하지 못했다)
        using (var lmDefaults = new LmStudioModelBackend(new LmStudioOptions()))
        using (var lmMinP = new LmStudioModelBackend(new LmStudioOptions { BackgroundMinP = 0.1 }))
        {
            string liveBody = lmDefaults.ChatBody("s", "u", null, 40, false);
            string backBody = lmDefaults.ChatBody("s", "u", null, 40, true);
            Check(liveBody.Contains("\"temperature\":0.7") && backBody.Contains("\"temperature\":0.9") && !liveBody.Contains("min_p") && !backBody.Contains("min_p")
                    && lmDefaults.ChatBody("s", "u", null, 40) == liveBody,
                    "LM Studio: 그 자리 생성 0.7, 미리 만들기 0.9, min_p 는 기본으로 보내지 않음");
            Check(lmMinP.ChatBody("s", "u", null, 40, true).Contains("\"min_p\":0.1") && !lmMinP.ChatBody("s", "u", null, 40, false).Contains("min_p"),
                    "LM Studio: BackgroundMinP 를 정하면 미리 만들기에만 min_p 를 보냄");
        }

        // ⑤ '오랜만에' 자리의 말: 번호에 따라 이렇게·오늘·지금, 이미 있는 말·'또' 뒤는 피함. 고친 대사가 최근 대사와 같으면 출력 검사가 다음 번호로
        Check(NpcLineChecks.AbsenceToThisWay("와, 오랜만에 찾아왔네.", 0) == "와, 이렇게 찾아왔네." && NpcLineChecks.AbsenceToThisWay("와, 오랜만에 찾아왔네.") == "와, 이렇게 찾아왔네."
                && NpcLineChecks.AbsenceToThisWay("와, 오랜만에 찾아왔네.", 1) == "와, 오늘 찾아왔네." && NpcLineChecks.AbsenceToThisWay("와, 오랜만에 찾아왔네.", 2) == "와, 지금 찾아왔네.",
                "번호 0 은 예전처럼 '이렇게', 1·2 는 '오늘'·'지금'");
        Check(NpcLineChecks.AbsenceToThisWay("오늘은 오랜만에 와 줘서 고마워.", 1) == "오늘은 지금 와 줘서 고마워."
                && NpcLineChecks.AbsenceToThisWay("또 오랜만에 와 줘서 고마워.", 1) == "또 이렇게 와 줘서 고마워."
                && NpcLineChecks.AbsenceToThisWay("오랜만에 와서 오랜만에 놀자.", 0) == "이렇게 와서 오늘 놀자.",
                "이미 있는 말은 건너뛰고, '또' 뒤에는 '이렇게', 한 대사의 둘에는 다른 말");
        ReactionRequest firstVisit = Request(2, InteractionMode.Visitor, NpcInputs.Visit, NpcActions.WanderGreet);
        firstVisit.Situation = "구경 온 친구가 처음으로 전시관에 들렀다.";
        firstVisit.Facts.Add(new Fact(NpcFactKeys.VisitDays, "오늘"));
        OutputCheck plainVisit = validator.Check(Out("wander_greet", "player", "오랜만에 와 줘서 고마워!"), firstVisit);
        firstVisit.RecentLines = new List<string> { plainVisit.Line };
        OutputCheck rotated = validator.Check(Out("wander_greet", "player", "오랜만에 와 줘서 고마워!"), firstVisit);
        Check(plainVisit.IsValid && plainVisit.Line == "이렇게 와 줘서 고마워!" && rotated.IsValid && rotated.Line != plainVisit.Line && rotated.Line == "오늘 와 줘서 고마워!",
                "방문 기록 장면도 바꿔 넣은 말이 최근 대사와 같으면 다른 말로 (예전에는 반복으로 걸러 다시 만들었다) ← "
                + plainVisit.Line + " " + plainVisit.Problem + " / " + rotated.Line + " " + rotated.Problem + " " + rotated.Detail);
    }

    // CodeRabbit 리뷰 (2026-12-05): 조사 '이자'·흙투성이 부정·첫 방문의 '또 왔네'·한 마디의 여러 '~해 줘서'·짝이 있는 따옴표·마디 끝 부호 자리·부탁 예시와 글자 수
    // CodeRabbit 리뷰 넷째·Copilot 리뷰 (2026-12-05): 앞 움직임의 비유·'아파서'의 주어·'그래'·첫 낱말 따옴표·유물 이름 닉네임
    // CodeRabbit 리뷰 다섯째 (2026-12-06): '-면서·-고서·혼자서'의 '서'는 나를 가리킨 주어를 끊지 않는다
    private static void CheckReview1205j(PersonaCatalog personas)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 다섯째 ('-면서·-고서·혼자서') ===");
        Persona turtle = personas.Find(1);

        // 68) '내가 웃으면서·혼자서·닦고서' 뒤의 움직임은 내가 한 일이라 둔다. '내가 아파서' 뒤의 상대 움직임은 그대로 거른다
        string[] mine = { "내가 웃으면서 쿠키도 구워 줬지!", "내가 혼자서 쿠키도 구워 줬지!", "내가 닦고서 쿠키도 구워 줬지!" };
        string wrong = null;
        foreach (string line in mine)
        {
            if (NpcLineChecks.RoleSwap(line, turtle) != null)
            {
                wrong = line;
            }
        }
        Check(wrong == null && NpcLineChecks.RoleSwap("내가 아파서 손주처럼 챙겨 줘서 고마워.", turtle) != null,
                "'-면서·혼자서·-고서' 뒤 내 움직임은 둠 ← " + wrong);
    }

    private static void CheckReview1205i(PersonaCatalog personas, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 넷째 (앞 움직임의 비유·'아파서'·'그래'·첫 낱말 따옴표·유물 이름 닉네임) ===");
        Persona night = personas.Find(6);
        Persona turtle = personas.Find(1);
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);

        // 63) 내가 한 앞 움직임의 비유('장인처럼 다듬어 준')는 뒤 움직임('닦아 줘서')의 앞말이 아니다. 상대가 한 비유는 그대로 거른다
        Check(NpcLineChecks.RoleSwap("내가 장인처럼 다듬어 준 걸 닦아 줘서 고마워!", night) == null && NpcLineChecks.RoleSwap("장인처럼 다듬어 줘서 고마워!", night) != null,
                "앞 움직임의 비유는 뒤 움직임에 넘기지 않음 ← " + NpcLineChecks.RoleSwap("내가 장인처럼 다듬어 준 걸 닦아 줘서 고마워!", night));

        // 64) '내가 아파서'의 '내가'는 '아파서'의 주어다 — 뒤의 '손주처럼 챙겨 줘서'는 상대가 한 일이라 거른다. '여기서'의 '서'는 자리 조사
        Check(NpcLineChecks.RoleSwap("내가 아파서 손주처럼 챙겨 줘서 고마워.", turtle) != null && NpcLineChecks.RoleSwap("내가 손주처럼 챙겨 줬지!", turtle) == null
                && NpcLineChecks.RoleSwap("내가 여기서 쿠키도 구워 줬지!", turtle) == null,
                "'아파서' 뒤의 상대 움직임은 거르고 내 움직임은 둠 ← " + NpcLineChecks.RoleSwap("내가 여기서 쿠키도 구워 줬지!", turtle));

        // 65) '그래'로 끝난 마디는 묻는 말이 아니다 ('갈래'는 묻는 말)
        string kept = NpcOutputValidator.FitSentences("내 마음은 늘 그래, 찾아와 줘서 정말 반갑고 할 말도 많아.", 12, false);
        Check(kept == "내 마음은 늘 그래." && NpcOutputValidator.QuestionEnding("같이 놀러 갈래") && !NpcOutputValidator.QuestionEnding("노래"),
                "'그래'는 평서, '갈래'는 물음 ← " + kept);

        // 66) 첫 낱말을 감싼 따옴표는 두고, 대사 전체를 감싼 짝과 짝 없는 끝 따옴표만 뗀다 — 남긴 대사가 닫히지 않은 따옴표로 걸리지 않는다
        Check(NpcOutputValidator.CleanLine("'몽실이'라니, 정말 좋아!") == "'몽실이'라니, 정말 좋아!" && NpcOutputValidator.CleanLine("\"안녕!\"") == "안녕!"
                && NpcOutputValidator.CleanLine("“안녕") == "안녕" && NpcOutputValidator.CleanLine("안녕!\"") == "안녕!" && NpcOutputValidator.CleanLine("안녕”") == "안녕"
                && NpcOutputValidator.CleanLine("'몽실이'라니, 정말 '좋아'") == "'몽실이'라니, 정말 '좋아'" && NpcOutputValidator.CleanLine("“‘안녕’”") == "안녕",
                "따옴표는 감싼 짝·짝 없는 끝만 뗌 ← " + NpcOutputValidator.CleanLine("'몽실이'라니, 정말 좋아!"));
        ReactionRequest named = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        OutputCheck quoted = validator.Check(Out("greet", "player", "'순찰대장'이라니, 정말 좋아!"), named);
        Check(quoted.Line == "'순찰대장'이라니, 정말 좋아!" && quoted.Problem != OutputProblem.Forbidden,
                "첫 낱말 따옴표 대사가 닫히지 않은 따옴표로 걸리지 않음 ← " + quoted.Problem + " " + quoted.Line + " " + quoted.Detail);

        // 67) 닉네임이 유물 이름에 조사를 붙인 꼴('마패이')이면 마디 하나를 차지한 부르는 말은 유물 이름 검사에 걸리지 않는다
        ReactionRequest relicNick = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        relicNick.Nickname = "마패이";
        relicNick.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck relicCalled = validator.Check(Out("greet", "player", "어서 와, 마패이!"), relicNick);
        OutputCheck relicNamed = validator.Check(Out("greet", "player", "마패가 반짝여!"), Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(relicCalled.Problem == OutputProblem.None && relicCalled.Line == "어서 와, 마패이!" && relicNamed.Problem == OutputProblem.SelfName,
                "부르는 말 '마패이'는 통과, '마패가'는 SelfName ← " + relicCalled.Problem + " " + relicCalled.Line + " " + relicCalled.Detail + " / " + relicNamed.Problem);
    }

    // 사용자가 고친 두 곳 (2026-12-05): 부르는 말은 자기를 남처럼 부른 말이 아니다·묻는 어미 '까·니·냐·래'
    private static void CheckReview1205h(PersonaCatalog personas, ForbiddenCatalog forbidden)
    {
        Console.WriteLine("=== 부르는 말과 자기를 남처럼 부름·묻는 어미 ===");
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);

        // 61) 닉네임이 '정령이'면 마디 하나를 차지한 "정령이"는 부르는 말이다. 마디 안에 이어 쓴 "정령이 깨워 줄게"는 그대로 거른다 ('잠깨비'는 금칙어 자기소개가 먼저 거른다)
        ReactionRequest nick = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        nick.Nickname = "정령이";
        nick.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck called = validator.Check(Out("greet", "player", "어서 와, 정령이!"), nick);
        OutputCheck named = validator.Check(Out("greet", "player", "정령이 깨워 줄게!"), Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet));
        Check(called.Problem == OutputProblem.None && called.Line == "어서 와, 정령이!" && named.Problem == OutputProblem.SelfName
                && NpcLineChecks.WithoutCall("어서 와, 정령이!", "정령이") == "어서 와, !" && NpcLineChecks.WithoutCall("정령이 깨워 줄게!", "정령이") == "정령이 깨워 줄게!"
                && NpcLineChecks.WithoutCall("반가워… 정령이야!", "정령이") == "반가워… !",
                "부르는 말 '정령이'는 통과, 이어 쓴 '정령이'는 SelfName ← " + called.Problem + " " + called.Line + " " + called.Detail + " / " + named.Problem);

        // 62) 쉼표 앞 마디만 남길 때 '-래'로 끝난 묻는 말에는 물음표를 붙인다
        string kept = NpcOutputValidator.FitSentences("오늘 같이 놀러 갈래, 아니면 여기서 쉬어도 좋고 아무거나 해도 돼.", 12, false);
        Check(kept == "오늘 같이 놀러 갈래?", "묻는 어미 '-래'의 마디에 물음표 ← " + kept);
    }

    // CodeRabbit 리뷰 셋째 (2026-12-05): 같은 날 다시 온 손님(날 수·견본·모델 보기)·'이'로 끝나는 닉네임·닫히지 않은 따옴표
    private static void CheckReview1205g(PersonaCatalog personas, ForbiddenCatalog forbidden, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 셋째 (같은 날 다시 온 손님·'이'로 끝나는 닉네임·닫히지 않은 따옴표) ===");
        var builder = new NpcContextBuilder(personas);
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);

        // 56) 같은 날 다시 온 손님: 날 수는 서버 값(1) 그대로 — 칸 {횟수}도 1. 다시 온 것은 방문한 날의 "아까도"로 가른다 (검사·기본 대사)
        NpcContextInput again = Guest(2, NpcInputs.Visit, null);
        again.Nickname = "도윤";
        again.VisitDates = new List<DateTime> { Today };
        again.VisitedEarlierToday = true;
        ReactionRequest againReq = builder.Build(again).Request;
        SlotValues slots = SlotValues.FromRequest(againReq);
        Check(againReq.FindFact(NpcFactKeys.VisitCount30d) == "1" && slots.VisitCount == 1 && againReq.Situation == NpcLineChecks.SameDayRevisitSituation,
                "같은 날 다시 온 손님의 날 수는 서버 값 1 그대로 (칸도 1) ← " + againReq.FindFact(NpcFactKeys.VisitCount30d) + " / " + slots.VisitCount);
        Check(NpcLineChecks.HistoryContradiction("또 왔구나!", 1, "오늘(아까도 왔다)") == null && NpcLineChecks.HistoryContradiction("처음 왔구나!", 1, "오늘(아까도 왔다)") == "처음"
                && NpcLineChecks.HistoryContradiction("또 왔구나!", 1, "오늘") == "또왔" && NpcLineChecks.ReturningVisitor(1, "오늘(아까도 왔다)") && !NpcLineChecks.ReturningVisitor(1, "오늘"),
                "날 수 1이어도 오늘 아까도 왔으면 다시 온 손님 ('또 왔구나'는 통과, '처음'은 거름)");
        againReq.Candidates.Insert(0, new ActionCandidate(NpcActions.WanderGreet, NpcTargets.Player));
        ReactionResult ruled = new RuleBasedReactionGenerator(lines, new Random(7)).GenerateAsync(againReq, CancellationToken.None).Result;
        Check(ruled.ActionId == NpcActions.WanderRecall, "기본 대사도 같은 날 다시 온 손님은 알아보기 ← " + ruled.ActionId + " " + ruled.Line);

        // 57) 같은 날 다시 온 손님의 견본: 서버 값(닉네임·시각·날 수)이 온 뒤의 요청과 열쇠가 같다
        List<ReactionRequest> guestTemplates = builder.PrefetchTemplates(Guest(2, NpcInputs.Visit, null));
        NpcContextInput real = Guest(2, NpcInputs.Visit, 1);
        real.Nickname = "도윤";
        real.Now = Today.Date.AddHours(20);
        real.VisitedEarlierToday = true;
        string realKey = NpcLineCache.TemplateKeyOf(builder.Build(real).Request);
        Check(guestTemplates.Any(t => NpcLineCache.TemplateKeyOf(t) == realKey),
                "같은 날 다시 온 손님도 미리 만든 견본과 열쇠가 같음 ← " + realKey);

        // 58) 모델이 읽는 같은 날 다시 온 손님의 상황에는 상대 명사('왔던 친구가')가 없다
        string view = NpcLineChecks.ModelView(NpcLineChecks.SameDayRevisitSituation, "도윤");
        string user = assembler.Build(builder.Build(again).Request).User;
        Check(view == "오늘 아까도 왔는데 또 구경 왔다." && user.Contains("오늘 아까도 왔는데 또 구경 왔다.") && !user.Contains("왔던 친구"),
                "같은 날 다시 온 손님의 상황을 주어 없이 실음 ← " + view);

        // 59) '이'로 끝나는 닉네임('루이')의 '이'는 조사가 아니다. 모르는 낱말의 '축제이라'는 그대로 거른다
        ReactionRequest rui = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        rui.Nickname = "루이";
        rui.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck ruiCheck = validator.Check(Out("greet", "player", "어서 와, 루이야!"), rui);
        Check(ruiCheck.Problem == OutputProblem.None && ruiCheck.Line == "어서 와, 루이야!"
                && NpcLineChecks.WrongParticle("어서 와, 루이야!", new[] { "발굴자" }) == "루이야"
                && NpcLineChecks.WrongParticle("오늘은 축제이라 신나, 루이야!", new[] { "발굴자", "루이" }) == "축제이라",
                "닉네임 '루이'는 '루이야'로 불러도 통과, '축제이라'는 거름 ← " + ruiCheck.Problem + " " + ruiCheck.Line + " " + ruiCheck.Detail);

        // 60) 따옴표는 수가 아니라 열고 닫은 차례로 본다: 짝수라도 둘 다 열린 채면 거른다
        ForbiddenMatch open2 = filter.Find("안녕, “보러 와 줘서 ‘고마워!");
        Check(open2 != null && open2.GroupId == "narration" && open2.Text == NpcLineFilter.UnclosedQuoteText
                && filter.Find("안녕, “고마워!") != null && filter.Find("‘반짝’이라는 이름이 좋아!") == null,
                "닫히지 않은 따옴표 둘도 거름, 닫힌 따옴표는 둠 ← " + (open2 == null ? "안 걸림" : open2.ToString()));
    }

    // CodeRabbit 리뷰 둘째 (2026-12-05): '준비'·내가 한 움직임·부를 이름 '판다'·'친구'·버린 물음표·부탁 글자 수와 앞 문장
    private static void CheckReview1205f(PersonaCatalog personas, ForbiddenCatalog forbidden, ActionCatalog actions)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 둘째 (준비·내가 한 움직임·판다·친구·버린 물음표·부탁 글자 수) ===");
        Persona turtle = personas.Find(1);

        // 49) '준비'의 '준'은 '~해 준'이 아니다 ("쿠키 구워 준비했어"는 내 일). 뒤의 '구워 줘서'는 그대로 거른다
        Check(NpcLineChecks.RoleSwap("닦아 준 덕에 쿠키 구워 준비했어, 고마워!", turtle) == null && NpcLineChecks.RoleSwap("닦아 준 덕에 쿠키 구워 줘서 고마워!", turtle) != null,
                "'준비'는 거르지 않고 '구워 줘서'는 거름 ← " + NpcLineChecks.RoleSwap("닦아 준 덕에 쿠키 구워 준비했어, 고마워!", turtle));

        // 50) 내가 했다고 밝힌 움직임은 둔다 ("내가 쿠키도 구워 줬지"). 나를 가리킨 뒤 마디가 바뀌면("내가 아플 때 … 챙겨 줘서") 상대가 한 일이라 거른다
        Check(NpcLineChecks.RoleSwap("닦아 준 뒤 내가 쿠키도 구워 줬지, 고마워!", turtle) == null
                && NpcLineChecks.RoleSwap("내가 아플 때 손주처럼 챙겨 줘서 고마워.", turtle) != null
                && NpcLineChecks.RoleSwap("닦아 준 뒤 쿠키도 구워 줘서 고마워!", turtle) != null,
                "내가 한 '구워 줬지'는 둠, 상대가 한 것은 거름 ← " + NpcLineChecks.RoleSwap("닦아 준 뒤 내가 쿠키도 구워 줬지, 고마워!", turtle));

        // 51) 부를 이름이 '판다'면 "어서 와, 판다!"의 '다'는 어미가 아니다 — 검사기에서도 그대로 띄운다. "잊지 않고 있다."는 거른다
        var validator = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        ReactionRequest panda = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        panda.Nickname = "판다";
        panda.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck pandaCheck = validator.Check(Out("greet", "player", "어서 와, 판다!"), panda);
        Check(pandaCheck.Problem == OutputProblem.None && pandaCheck.Line == "어서 와, 판다!"
                && NpcLineChecks.PlainDaEnding("잊지 않고 있다. 판다야!", "판다") == "잊지 않고 있다."
                && NpcLineChecks.PlainDaEnding("어서 와, 판다!", "발굴자") == "어서 와, 판다!",
                "부를 이름 '판다'는 '-다' 어미가 아님 ← " + pandaCheck.Problem + " " + pandaCheck.Line + " " + pandaCheck.Detail);

        // 52) 부를 이름이 '친구'면 주인에게 "친구야"는 맞는 호칭이다. 부를 이름이 다르면 그대로 거른다
        ReactionRequest friendNick = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        friendNick.Nickname = "친구";
        friendNick.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck friendCheck = validator.Check(Out("greet", "player", "어서 와, 친구야!"), friendNick);
        ReactionRequest otherNick = Request(8, InteractionMode.Owner, NpcInputs.Tap, NpcActions.Greet);
        otherNick.Nickname = "하늘";
        otherNick.Intimacy = NpcAddress.NicknameLevel;
        OutputCheck otherCheck = validator.Check(Out("greet", "player", "반가워, 내 친구야!"), otherNick);
        Check(friendCheck.Problem == OutputProblem.None && friendCheck.Line == "어서 와, 친구야!" && otherCheck.Problem == OutputProblem.WrongAddress,
                "닉네임 '친구'는 '친구야'로 불러도 통과, 닉네임이 다르면 WrongAddress ← " + friendCheck.Problem + " " + friendCheck.Line + " " + friendCheck.Detail + " / " + otherCheck.Problem);

        // 53) 쉼표 앞 마디만 남길 때 버린 물음의 '?'를 옮기지 않는다 ('-까'로 끝난 마디만 묻는 말)
        string kept = NpcOutputValidator.FitSentences("찾아와 줘서 고마워, 오늘 있었던 일을 자세히 말해 줄래?", 11, false);
        Check(kept == "찾아와 줘서 고마워."
                && NpcOutputValidator.FitSentences("찾아와 줘서 고마워, 오늘 정말 신나는 하루야!", 11, false) == "찾아와 줘서 고마워!"
                && NpcOutputValidator.FitSentences("오늘은 같이 놀까, 아니면 쉬어도 좋고 아무거나 해도 돼.", 10, false) == "오늘은 같이 놀까?",
                "남긴 마디의 끝으로 부호를 정함 ← " + kept);

        // 54) 부탁 글자 수·예시가 앞 문장 뒤 남은 자리 안 — 띄울 수 있는 길이 30(제한 25 + 여유 5)으로 모든 도깨비·번호·흐려짐·재봉인
        var assembler = new PromptAssembler(personas, actions);
        var builder = new NpcContextBuilder(personas);
        var over = new List<string>();
        int shortened = 0;
        foreach (Persona persona in personas.personas)
        {
            foreach (string clarity in new[] { "FADED", "RESEALED" })
            {
                ReactionRequest ask = builder.Build(Owner(persona.relicId, NpcInputs.AskStatus, clarity, clarity == "FADED" ? 9 : 16)).Request;
                for (int v = 0; v < 6; v++)
                {
                    ask.Variation = v;
                    if (PromptAssembler.AskVariant(ask) == null)
                    {
                        continue;
                    }
                    int room = 30 - PromptAssembler.LinePrefix(ask).Length - 1;
                    string starter = PromptAssembler.Starter(ask);
                    string example = PromptAssembler.AskExample(ask, 30);
                    string full = (string.IsNullOrEmpty(starter) ? "" : starter + " ") + example;
                    string user = assembler.Build(ask, 30).User;
                    var said = System.Text.RegularExpressions.Regex.Match(user, "대사: 한국어 반말, ([0-9]+)자 이내");
                    int n = said.Success ? int.Parse(said.Groups[1].Value) : -1;
                    if (full.Length > room || n > room || n < full.Length || !user.Contains("'" + example + "'처럼"))
                    {
                        over.Add(persona.relicId + "/" + clarity + "/" + v + ": '" + full + "' " + n + "자 남은 " + room);
                    }
                    shortened += example != PromptAssembler.AskExample(ask) ? 1 : 0;
                }
            }
        }
        Check(over.Count == 0 && shortened > 0, "부탁 예시·글자 수가 앞 문장 뒤 남은 자리 안 (바뀐 예시 " + shortened + "건) ← " + string.Join(" / ", over.Take(3).ToArray()));

        // 55) 생성기는 검사기의 길이 제한으로 프롬프트를 만든다 (흐려진 안부 제한 25 → 띄울 수 있는 길이 30)
        var narrow = new NpcOutputValidator(new NpcLineFilter(forbidden), personas);
        narrow.MaxChars[NpcInputs.AskStatus] = 25;
        var backend = new FakeBackend { Reply = Out("answer_status", "player", "닦아 줘.") };
        var slm = new SlmReactionGenerator(backend, assembler, narrow) { MaxAttempts = 1, BackgroundMaxAttempts = 1 };
        slm.LoadAsync(CancellationToken.None).Wait();
        ReactionRequest narrowAsk = null;
        for (int v = 0; v < 6 && narrowAsk == null; v++)
        {
            ReactionRequest candidate = builder.Build(Owner(4, NpcInputs.AskStatus, "FADED", 9)).Request;
            candidate.Variation = v;
            narrowAsk = PromptAssembler.AskVariant(candidate) != null && PromptAssembler.AskExample(candidate, 30) != PromptAssembler.AskExample(candidate) ? candidate : null;
        }
        Check(narrowAsk != null, "띄울 수 있는 길이 30에서 예시가 바뀌는 요청이 있음 (도깨비 4 흐려짐)");
        if (narrowAsk != null)
        {
            Run(slm, narrowAsk);
            Check(backend.LastPrompt != null && backend.LastPrompt.User == assembler.Build(narrowAsk, 30).User,
                    "생성기가 검사기의 길이 제한(25 + 5)으로 프롬프트를 만듦 ← " + (backend.LastPrompt == null ? "프롬프트 없음" : backend.LastPrompt.User));
        }
    }

    private static void CheckReview1205e(PersonaCatalog personas, ForbiddenCatalog forbidden, ActionCatalog actions)
    {
        Console.WriteLine("=== CodeRabbit 리뷰 (이자·흙투성이 부정·첫 방문 또·여러 줘서·따옴표·마디 부호·부탁 예시) ===");

        // 42) '손님이자'는 '친구이자'로 ('이'를 빼면 "친구자"). '손님이라니'는 예전처럼 '친구라니'
        Check(NpcLineChecks.GuestToFriend("손님이자 소중한 벗이야.") == "친구이자 소중한 벗이야." && NpcLineChecks.GuestToFriend("손님이라니 반가워") == "친구라니 반가워",
                "'이자'는 '이'를 남김 ← " + NpcLineChecks.GuestToFriend("손님이자 소중한 벗이야.") + " / " + NpcLineChecks.GuestToFriend("손님이라니 반가워"));

        // 43) 흙투성이를 부정한 말은 거르지 않는다
        Check(NpcLineChecks.DirtyAfterCare("고마워, 이젠 흙투성이가 아니야!", NpcActions.ThankJoyful) == null
                && NpcLineChecks.DirtyAfterCare("아직 흙투성이야!", NpcActions.ThankJoyful) == "흙투성이야",
                "흙투성이 부정은 둠, '아직 흙투성이야'는 거름");

        // 44) 말 이음 고침이 "또 오네"를 "또 왔네"로 바꾼 뒤에도 첫 방문·기록 없음의 '또'를 지운다 (아까도 온 손님과 "또 놀러 와!"는 둔다)
        string firstVisit = NpcLineChecks.NormalizeSpeech("또 오네, 반가워!", "반말", null, null, null, "오늘");
        string noRecordAgain = NpcLineChecks.NormalizeSpeech("또 오네, 반가워!", "반말", null, null, null, null, null, true);
        Check(firstVisit == "왔네, 반가워!" && noRecordAgain == "왔네, 반가워!"
                && NpcLineChecks.NormalizeSpeech("또 오네, 반가워!", "반말", null, null, null, "오늘(아까도 왔다)") == "또 왔네, 반가워!"
                && NpcLineChecks.NormalizeSpeech("또 놀러 와!", "반말", null, null, null, "오늘") == "또 놀러 와!",
                "첫 방문·기록 없음의 '또 왔네'를 고침 ← " + firstVisit + " / " + noRecordAgain);

        // 45) 한 마디의 '~해 줘서'를 모두 본다 ("닦아 준 뒤 손주처럼 챙겨 줘서" — 관리 '닦아 준'에서 멈추지 않는다). 뒤의 것은 성격 글의 비유('손주처럼')로만 걸리고
        //     움직임말 검사로는 안 걸린다('챙겨'는 관리) — 예전 예시 '구워 줘서'는 움직임말 검사가 먼저 잡아 이 고침을 증명하지 못했다 (CodeRabbit 리뷰)
        Persona turtle = personas.Find(1);
        Check(NpcLineChecks.RoleSwap("닦아 준 뒤 손주처럼 챙겨 줘서 고마워.", turtle) == "닦아 준 뒤 손주처럼 챙겨 줘서 고마워" && NpcLineChecks.RoleSwap("깨끗하게 닦아 줘서 고마워.", turtle) == null,
                "뒤의 '손주처럼 챙겨 줘서'도 거름 ← " + NpcLineChecks.RoleSwap("닦아 준 뒤 손주처럼 챙겨 줘서 고마워.", turtle));

        // 46) 짝이 있는 따옴표는 여는 것과 닫는 것을 따로 센다 ("“친구가 ‘와!"는 둘 다 열려 문장 끝이 아니다)
        Check(NpcOutputValidator.FitSentences("기뻐서 “친구가 ‘와! 정말 멋져’라고 했어”라는 말을 들었어.", 15, false) == null
                && NpcOutputValidator.FitSentences("“와!” 하고 웃었어. 정말이야", 12, false) == "“와!” 하고 웃었어.",
                "열린 따옴표 안의 부호에서 자르지 않음 ← " + NpcOutputValidator.FitSentences("기뻐서 “친구가 ‘와! 정말 멋져’라고 했어”라는 말을 들었어.", 15, false));

        // 47) 쉼표 앞 마디에 끝 부호를 붙이므로 그 자리를 남긴다 (제한과 길이가 같은 마디는 쓰지 않는다)
        string clause = NpcOutputValidator.FitSentences("자주 찾아와줘서 정말 고마워, 오늘도 기분 좋게 구경해 줘서 너무 신나!", 15, false);
        Check(clause == null && NpcOutputValidator.FitSentences("자주 찾아와줘서 정말 고마워, 오늘도 기분 좋게 구경해 줘서 너무 신나!", 16, false) == "자주 찾아와줘서 정말 고마워!",
                "마디 끝 부호까지 제한 안 ← " + clause);

        // 48) 부탁 예시(첫 낱말 + '닦아 줄 수 있어?')가 대사 줄의 글자 수보다 길지 않다 — 모든 도깨비·번호·흐려짐·재봉인
        var assembler = new PromptAssembler(personas, actions);
        var builder = new NpcContextBuilder(personas);
        var longer = new List<string>();
        foreach (Persona persona in personas.personas)
        {
            foreach (string clarity in new[] { "FADED", "RESEALED" })
            {
                ReactionRequest ask = builder.Build(Owner(persona.relicId, NpcInputs.AskStatus, clarity, clarity == "FADED" ? 9 : 16)).Request;
                for (int v = 0; v < 6; v++)
                {
                    ask.Variation = v;
                    if (PromptAssembler.AskVariant(ask) == null)
                    {
                        continue;
                    }
                    string starter = PromptAssembler.Starter(ask);
                    string example = (string.IsNullOrEmpty(starter) ? "" : starter + " ") + PromptAssembler.AskExample(ask);
                    var said = System.Text.RegularExpressions.Regex.Match(assembler.Build(ask).User, "대사: 한국어 반말, ([0-9]+)자 이내");
                    if (!said.Success || int.Parse(said.Groups[1].Value) < example.Length || assembler.Build(ask).User.Contains("(짧아도 된다)"))
                    {
                        longer.Add(persona.relicId + "/" + clarity + "/" + v + ": '" + example + "' " + (said.Success ? said.Groups[1].Value : "?") + "자");
                    }
                }
            }
        }
        Check(longer.Count == 0, "부탁 예시가 대사 줄 글자 수 안 ← " + string.Join(" / ", longer.Take(3).ToArray()));
    }

    private static NpcContextInput morning0()
    {
        NpcContextInput input = Owner(8, NpcInputs.Tap, "CLEAR", 2);
        input.Now = Today.AddHours(8);
        return input;
    }

    private static string Out(string action, string target, string line)
    {
        return "{\"action\":\"" + action + "\",\"target\":\"" + target + "\",\"line\":\"" + line + "\"}";
    }

    // 정화(관리) 부탁 대사 구분 (ReactionResult.AsksCare): 클라이언트가 이 값일 때만 시무룩한 애니메이션을 재생한다.
    // 규칙 기반·SLM·미리 만들어 둔 대사(보통·칸 있는)·최근 대사를 피해 고른 대사가 모두 같은 판정(안부 답하기 + 흐려짐·재봉인)이어야 한다
    private static void CheckCareAsk(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 정화 부탁 대사 구분 (AsksCare) ===");
        var builder = new NpcContextBuilder(personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(7));
        ReactionRequest askFaded = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        ReactionRequest askResealed = builder.Build(Owner(8, NpcInputs.AskStatus, "RESEALED", 16)).Request;
        ReactionRequest askRecent = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 2)).Request;
        ReactionRequest askClear = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 5)).Request;
        ReactionRequest tapFaded = builder.Build(Owner(8, NpcInputs.Tap, "FADED", 9)).Request;
        NpcContextInput careInput = Owner(8, NpcInputs.Care, "RESEALED", 16);
        careInput.ClarityAfterCare = "FADED";
        ReactionRequest careResealed = builder.Build(careInput).Request;

        // 1) 판정: 안부 답하기 + 흐려짐·재봉인만 (서버 값 영문도 같게)
        Check(NpcActions.AsksCare(askFaded, NpcActions.AnswerStatus) && NpcActions.AsksCare(askResealed, NpcActions.AnswerStatus)
                && !NpcActions.AsksCare(askRecent, NpcActions.AnswerStatus) && !NpcActions.AsksCare(askClear, NpcActions.AnswerStatus)
                && !NpcActions.AsksCare(askFaded, NpcActions.Greet) && !NpcActions.AsksCare(null, NpcActions.AnswerStatus),
                "정화 부탁 판정: 안부 답하기 + 흐려짐·재봉인일 때만");
        Check(NpcClarity.NeedsCare("FADED") && NpcClarity.NeedsCare(" RESEALED ") && NpcClarity.NeedsCare("faded") && NpcClarity.NeedsCare("흐려짐") && NpcClarity.NeedsCare(" 재봉인")
                && !NpcClarity.NeedsCare("CLEAR") && !NpcClarity.NeedsCare("선명") && !NpcClarity.NeedsCare(null) && !NpcClarity.NeedsCare(""),
                "흐려짐·재봉인 값: 영문·한글·앞뒤 빈칸 모두");
        Check(NpcClarity.Normalize(" clear ") == NpcClarity.Clear && NpcClarity.IsResealed("RESEALED ") && !NpcClarity.IsResealed("흐려짐")
                && NpcClarity.IsFaded(" FADED") && !NpcClarity.IsFaded("재봉인") && NpcClarity.Normalize("모름 ") == "모름" && NpcClarity.Normalize(null) == null,
                "선명도 값 정규화 (재봉인·흐려짐 구분)");
        foreach (SpiritLines spirit in lines.spirits.Concat(new[] { lines.fallback }))
        {
            List<string> faded = spirit.FindLines(NpcActions.AnswerStatus, RuleBasedReactionGenerator.FadedStatusVariant) ?? new List<string>();
            foreach (string line in faded)
            {
                // 이 풀의 대사는 늘 AsksCare 로 나간다 — 출력 검사가 SLM 대사에 요구하는 것과 같은 기준으로 부탁이 있어야 한다
                Check(NpcLineChecks.HasAsk(line), "faded 기본 대사에 부탁이 있음 (" + (spirit == lines.fallback ? "fallback" : spirit.relicId.ToString()) + "): " + line);
            }
            Check(faded.Count > 0, "faded 기본 대사가 있음 (" + (spirit == lines.fallback ? "fallback" : spirit.relicId.ToString()) + ")");
        }

        // 2) 규칙 기반: faded 풀의 대사일 때만 AsksCare. 흐려진 도깨비라도 인사·관리 감사는 아니다
        ReactionResult ruleFaded = rule.Generate(askFaded, CancellationToken.None);
        ReactionResult ruleResealed = rule.Generate(askResealed, CancellationToken.None);
        List<string> fadedPool = lines.Find(8).FindLines(NpcActions.AnswerStatus, RuleBasedReactionGenerator.FadedStatusVariant);
        Check(ruleFaded.IsSuccess && ruleFaded.AsksCare && fadedPool.Contains(ruleFaded.Line) && ruleResealed.AsksCare && fadedPool.Contains(ruleResealed.Line),
                "규칙 기반: 흐려짐·재봉인 안부는 faded 대사이고 AsksCare ← " + ruleFaded.Line);
        ReactionResult ruleRecent = rule.Generate(askRecent, CancellationToken.None);
        ReactionResult ruleClear = rule.Generate(askClear, CancellationToken.None);
        ReactionResult ruleTap = rule.Generate(tapFaded, CancellationToken.None);
        ReactionResult ruleCare = rule.Generate(careResealed, CancellationToken.None);
        Check(ruleRecent.IsSuccess && !ruleRecent.AsksCare && ruleClear.IsSuccess && !ruleClear.AsksCare,
                "규칙 기반: 선명한 안부(최근 관리·평소)는 AsksCare 아님");
        Check(ruleTap.IsSuccess && !ruleTap.AsksCare && ruleCare.IsSuccess && !ruleCare.AsksCare,
                "규칙 기반: 흐려진 도깨비라도 탭 인사·관리 감사는 AsksCare 아님 ← " + ruleTap.ActionId + " / " + ruleCare.ActionId);
        Check(!ReactionResult.Failed("x", FailReason.Error, ReactionSource.Rule).WithCareAsk(askFaded).AsksCare, "실패 결과는 AsksCare 아님");
        // 최근 대사를 피하는 길: faded 대사를 모두 최근에 띄웠어도(피할 수 없어 겹치는 것을 쓴다) 부탁 대사이고 AsksCare
        ReactionRequest askFadedRecent = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        askFadedRecent.RecentLines = new List<string>(fadedPool);
        ReactionResult ruleAvoid = rule.Generate(askFadedRecent, CancellationToken.None);
        Check(ruleAvoid.AsksCare && fadedPool.Contains(ruleAvoid.Line), "규칙 기반: 최근 대사를 피하는 중에도 faded 대사이고 AsksCare ← " + ruleAvoid.Line);
        // faded 풀이 없는 도깨비는 평소 안부 풀이 아니라 fallback 의 faded 풀로 — AsksCare 인데 부탁이 없는 대사가 되지 않게
        var noFaded = Json.Deserialize<DefaultLineCatalog>(Json.Serialize(lines));
        noFaded.Find(8).pools.RemoveAll(pool => pool.actionId == NpcActions.AnswerStatus && pool.variant == RuleBasedReactionGenerator.FadedStatusVariant);
        noFaded.Find(8).pools.Add(new LinePool { actionId = NpcActions.AnswerStatus, variant = "", lines = new List<string> { "나는 잘 지내." } });
        ReactionResult borrowed = new RuleBasedReactionGenerator(noFaded, new Random(7)).Generate(askFaded, CancellationToken.None);
        Check(borrowed.AsksCare && lines.fallback.FindLines(NpcActions.AnswerStatus, RuleBasedReactionGenerator.FadedStatusVariant).Contains(borrowed.Line),
                "faded 풀이 없으면 fallback 의 faded 대사 (일반·평소 안부 풀로 내려가지 않음) ← " + borrowed.Line);

        // 3) SLM: 흐려진 안부는 출력 검사가 부탁을 꼭 넣게 하고, 결과는 AsksCare
        var filter = new NpcLineFilter(forbidden);
        var validator = new NpcOutputValidator(filter, personas);
        var assembler = new PromptAssembler(personas, actions);
        var backend = new FakeBackend { Reply = Out("answer_status", "player", "시간 되면 닦아 줄래?") };
        var slm = new SlmReactionGenerator(backend, assembler, validator);
        slm.LoadAsync(CancellationToken.None).Wait();
        ReactionResult slmFaded = Run(slm, builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request);
        Check(slmFaded.IsSuccess && slmFaded.Source == ReactionSource.Slm && slmFaded.AsksCare,
                "SLM: 흐려진 안부 대사는 AsksCare ← " + slmFaded.Line + " " + slmFaded.FailReason + " " + slmFaded.FailDetail);
        backend.Reply = Out("greet", "player", "왔구나, 반가워!");
        ReactionResult slmTap = Run(slm, builder.Build(Owner(8, NpcInputs.Tap, "FADED", 9)).Request);
        Check(slmTap.IsSuccess && !slmTap.AsksCare, "SLM: 흐려진 도깨비의 탭 인사는 AsksCare 아님 ← " + slmTap.Line + " " + slmTap.FailDetail);

        // 3-2) 요청을 직접 만들며 서버 값(영문)·빈칸 붙은 값을 넣어도 SLM 쪽 판정(부탁 요구·앞 문장·할 일·프롬프트)이 한글 값과 같다 —
        // 한 곳만 영문을 읽으면 AsksCare 인데 부탁 없는 SLM 대사가 나온다
        foreach (string[] pair in new[] { new[] { "FADED", " FADED " }, new[] { "RESEALED", "resealed" }, new[] { "FADED", "흐려짐 " } })
        {
            NpcContextInput input = Owner(8, NpcInputs.AskStatus, pair[0], 9);
            ReactionRequest korean = builder.Build(input).Request;
            ReactionRequest raw = builder.Build(input).Request;
            raw.Facts[raw.Facts.FindIndex(f => f.Key == NpcFactKeys.Clarity)] = new Fact(NpcFactKeys.Clarity, pair[1]);
            raw.Variation = korean.Variation;   // 구성기는 요청마다 곁들일 거리 번호를 바꾼다 — 선명도 값만 다르게
            NpcPrompt koreanPrompt = assembler.Build(korean);
            NpcPrompt rawPrompt = assembler.Build(raw);
            Check(NpcLineChecks.NeedsAsk(raw) && NpcActions.AsksCare(raw, NpcActions.AnswerStatus) && PromptAssembler.AskTask(raw) == PromptAssembler.AskTask(korean)
                    && PromptAssembler.AskPrefixes(raw).SequenceEqual(PromptAssembler.AskPrefixes(korean)) && PromptAssembler.AskFallback(raw) == PromptAssembler.AskFallback(korean)
                    && PromptAssembler.FlavorKey(raw) == PromptAssembler.FlavorKey(korean) && rawPrompt.System == koreanPrompt.System && rawPrompt.User == koreanPrompt.User,
                    "선명도 '" + pair[1] + "' 도 한글 값과 같은 부탁 요구·할 일·프롬프트 ← " + (rawPrompt.User == koreanPrompt.User ? "" : rawPrompt.User + " ≠ " + koreanPrompt.User));
            // 모델이 부탁을 빼먹어도 결과가 AsksCare 면 대사에 부탁이 있다 (코드가 부탁 문장을 채우거나 거른다)
            backend.Reply = Out("answer_status", "player", "오늘은 그냥 그래.");
            ReactionResult noAsk = Run(slm, raw);
            Check(!noAsk.IsSuccess || (noAsk.AsksCare && NpcLineChecks.HasAsk(noAsk.Line)),
                    "선명도 '" + pair[1] + "': 부탁 없는 모델 대사는 부탁을 채우거나 거름 ← " + noAsk.Line + " " + noAsk.FailReason + " " + noAsk.FailDetail);
        }
        ReactionRequest clearRaw = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 2)).Request;
        ReactionRequest clearKorean = builder.Build(Owner(8, NpcInputs.AskStatus, "CLEAR", 2)).Request;
        clearRaw.Facts[clearRaw.Facts.FindIndex(f => f.Key == NpcFactKeys.Clarity)] = new Fact(NpcFactKeys.Clarity, "CLEAR ");
        clearRaw.Variation = clearKorean.Variation;
        Check(!NpcLineChecks.NeedsAsk(clearRaw) && PromptAssembler.RecentCareTask(clearRaw) != null && PromptAssembler.RecentCareTask(clearRaw) == PromptAssembler.RecentCareTask(clearKorean)
                && assembler.Build(clearRaw).User == assembler.Build(clearKorean).User,
                "선명도 'CLEAR ' 도 한글 '선명'과 같은 프롬프트 (부탁 요구 없음, 최근 관리 할 일 그대로)");

        // 4) 요청 관리자: SLM·기본 대사·미리 만들어 둔 대사(보통·칸 있는) 모두. 보관함의 결과는 AsksCare 없이 넣는다(견본으로 만든 결과) —
        // 꺼낼 때 지금 요청으로 다시 정해야 한다
        var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RecentLineCount = 0 };
        backend.Reply = Out("answer_status", "player", "시간 되면 닦아 줄래?");
        NpcResponse viaSlm = Ask(manager, builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request);
        Check(Shown(viaSlm) != null && !viaSlm.UsedFallback && Shown(viaSlm).AsksCare, "요청 관리자 SLM 길: AsksCare ← " + Describe(viaSlm));
        manager.SlmEnabled = false;
        NpcResponse viaRule = Ask(manager, builder.Build(Owner(8, NpcInputs.AskStatus, "RESEALED", 16)).Request);
        NpcResponse ruleTapResponse = Ask(manager, builder.Build(Owner(8, NpcInputs.Tap, "RESEALED", 16)).Request);
        Check(Shown(viaRule) != null && viaRule.UsedFallback && Shown(viaRule).AsksCare && NpcLineChecks.HasAsk(Shown(viaRule).Line) && Shown(ruleTapResponse) != null && !Shown(ruleTapResponse).AsksCare,
                "요청 관리자 기본 대사 길: 안부는 AsksCare, 탭 인사는 아님 ← " + Describe(viaRule) + " | " + Describe(ruleTapResponse));
        manager.SlmEnabled = true;

        ReactionRequest prefetchFaded = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        manager.Cache.Add(prefetchFaded, ReactionResult.Success("p", NpcActions.AnswerStatus, NpcTargets.Player, "몸이 흐려졌어. 닦아 줄래?", ReactionSource.Slm));
        int calls = backend.Calls;
        NpcResponse viaCache = Ask(manager, builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request);
        Check(Shown(viaCache) != null && viaCache.Note == NpcRequestManager.PrefetchedNote && backend.Calls == calls && Shown(viaCache).AsksCare,
                "미리 만들어 둔 대사를 꺼내도 AsksCare ← " + Describe(viaCache));

        ReactionRequest askFaded12 = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 12)).Request;
        manager.Cache.AddTemplate(askFaded, ReactionResult.Success("t", NpcActions.AnswerStatus, NpcTargets.Player, "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?", ReactionSource.Slm));
        NpcResponse viaTemplate = Ask(manager, askFaded12);
        Check(Shown(viaTemplate) != null && viaTemplate.Note == NpcRequestManager.PrefetchedNote && backend.Calls == calls && Shown(viaTemplate).AsksCare,
                "칸 있는 대사(날 수만 다른 견본)를 채워 꺼내도 AsksCare ← " + Describe(viaTemplate));

        ReactionRequest tapTemplate = builder.Build(Owner(8, NpcInputs.Tap, "FADED", 9)).Request;
        manager.Cache.Add(tapTemplate, ReactionResult.Success("g", NpcActions.Greet, NpcTargets.Player, "왔구나, 반가워!", ReactionSource.Slm));
        NpcResponse tapCache = Ask(manager, builder.Build(Owner(8, NpcInputs.Tap, "FADED", 9)).Request);
        Check(Shown(tapCache) != null && tapCache.Note == NpcRequestManager.PrefetchedNote && !Shown(tapCache).AsksCare, "보관함의 탭 인사는 AsksCare 아님 ← " + Describe(tapCache));

        // 5) 후보가 섞인 요청(인사 + 안부 답하기, 흐려짐): 부탁 앞 문장·부탁 채우기·부탁 요구는 모델이 고른 행동으로 본다 (Copilot 리뷰).
        // 예전에는 후보에 안부 답하기가 있기만 하면 인사를 골라도 앞 문장과 부탁을 붙여 '부탁하는 인사'가 AsksCare=false 로 나갔다
        foreach (string clarity in new[] { "흐려짐", "FADED", " 재봉인 " })
        {
            ReactionRequest mixed = Request(8, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.Greet, NpcActions.AnswerStatus);
            mixed.Facts.Add(new Fact(NpcFactKeys.Clarity, clarity));
            mixed.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, "9"));
            string tag = "섞인 후보(선명도 '" + clarity + "')";
            Check(!NpcLineChecks.NeedsAsk(mixed) && PromptAssembler.LinePrefix(mixed) == null && PromptAssembler.AskTask(mixed) == null && PromptAssembler.AskPrefixes(mixed).Count == 0,
                    tag + ": 모델이 무엇을 고를지 모르니 프롬프트는 부탁을 시키지 않음");
            OutputCheck greetPicked = validator.Check(Out("greet", "player", "왔구나, 반가워!"), mixed);
            Check(greetPicked.IsValid && greetPicked.Line == "왔구나, 반가워!" && !NpcLineChecks.HasAsk(greetPicked.Line)
                    && !greetPicked.ToResult("m").WithCareAsk(mixed).AsksCare,
                    tag + ": 인사를 고르면 앞 문장·부탁을 붙이지 않고 AsksCare 아님 ← " + greetPicked.Line + " " + greetPicked.Detail);
            OutputCheck askPicked = validator.Check(Out("answer_status", "player", "몸이 흐려졌어. 닦아 줄래?"), mixed);
            Check(askPicked.IsValid && NpcLineChecks.HasAsk(askPicked.Line) && askPicked.ToResult("m").WithCareAsk(mixed).AsksCare,
                    tag + ": 안부 답하기를 고르고 부탁하면 통과하고 AsksCare ← " + askPicked.Line + " " + askPicked.Detail);
            Expect(validator, Out("answer_status", "player", "오늘은 그냥 그래."), mixed, OutputProblem.MissingAsk,
                    tag + ": 안부 답하기를 골랐는데 부탁이 없으면 거름 (앞 문장이 없어도)");
            ReactionResult ruleMixed = new RuleBasedReactionGenerator(lines, new Random(3)).Generate(mixed, CancellationToken.None);
            Check(ruleMixed.IsSuccess && ruleMixed.AsksCare == (ruleMixed.ActionId == NpcActions.AnswerStatus) && (!ruleMixed.AsksCare || NpcLineChecks.HasAsk(ruleMixed.Line)),
                    tag + ": 규칙 기반도 고른 행동으로 AsksCare ← " + ruleMixed.ActionId + " / " + ruleMixed.Line);
        }

        // 6) 다시 검사(Recheck)가 없는 관리자(SLM 없음)도 부탁 없는 대사를 AsksCare 로 꺼내지 않는다 (Copilot 리뷰: 예전 판의 파일에 남은 대사).
        // 판이 바뀌면 버전(contentVersion)이 달라 파일을 읽지 않지만, 꺼내는 곳에서도 막는다
        var noSlm = new NpcRequestManager(null, rule);
        Check(noSlm.Cache.Recheck == null, "SLM 없는 관리자는 다시 검사가 없음 (이 시험의 전제)");
        ReactionRequest staleTemplate = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        Check(noSlm.Cache.AddTemplate(staleTemplate, ReactionResult.Success("old", NpcActions.AnswerStatus, NpcTargets.Player, "마지막 관리가 9일 전이었어. 오늘은 그냥 그래.", ReactionSource.Slm)),
                "부탁 없는 칸 있는 안부를 보관함에 넣음 (예전 판에서 남은 것 흉내)");
        NpcResponse staleTemplateResponse = Ask(noSlm, builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 12)).Request);
        Check(Shown(staleTemplateResponse) != null && staleTemplateResponse.Note != NpcRequestManager.PrefetchedNote && Shown(staleTemplateResponse).AsksCare
                && NpcLineChecks.HasAsk(Shown(staleTemplateResponse).Line) && noSlm.Cache.TemplateCount(staleTemplate) == 0,
                "부탁 없는 칸 있는 대사는 꺼내지 않고 버린 뒤 부탁 있는 기본 대사 ← " + Describe(staleTemplateResponse));
        ReactionRequest staleExact = builder.Build(Owner(8, NpcInputs.AskStatus, "RESEALED", 16)).Request;
        noSlm.Cache.Add(staleExact, ReactionResult.Success("old", NpcActions.AnswerStatus, NpcTargets.Player, "몸이 많이 흐려졌어.", ReactionSource.Slm));
        NpcResponse staleExactResponse = Ask(noSlm, builder.Build(Owner(8, NpcInputs.AskStatus, "RESEALED", 16)).Request);
        Check(Shown(staleExactResponse) != null && staleExactResponse.Note != NpcRequestManager.PrefetchedNote && Shown(staleExactResponse).AsksCare
                && NpcLineChecks.HasAsk(Shown(staleExactResponse).Line),
                "부탁 없는 보관 대사(같은 상황)도 꺼내지 않음 ← " + Describe(staleExactResponse));
        ReactionRequest goodTemplate = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        noSlm.Cache.AddTemplate(goodTemplate, ReactionResult.Success("ok", NpcActions.AnswerStatus, NpcTargets.Player, "마지막 관리가 9일 전이었어. 시간 되면 닦아 줄래?", ReactionSource.Slm));
        NpcResponse goodTemplateResponse = Ask(noSlm, builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 12)).Request);
        Check(Shown(goodTemplateResponse) != null && goodTemplateResponse.Note == NpcRequestManager.PrefetchedNote && Shown(goodTemplateResponse).AsksCare
                && Shown(goodTemplateResponse).Line.Contains("12일"),
                "부탁 있는 칸 있는 대사는 SLM 없이도 그대로 꺼냄 ← " + Describe(goodTemplateResponse));
    }

    // 띄운 반응. 응답이 없거나 띄우지 않았거나(ShouldShow=false) 반응이 비었으면 null — 검사 조건이 '띄웠는지'를 엄격히 보면서 예외 없이 실패로 적게 한다 (CodeRabbit 리뷰)
    private static ReactionResult Shown(NpcResponse response)
    {
        return response != null && response.ShouldShow ? response.Reaction : null;
    }

    // 검사 메시지용 응답 설명. 반응이 없어도 예외를 내지 않는다 — 메시지를 만들다 Verify 가 멈추면 어느 검사가 틀렸는지 적지 못한다
    private static string Describe(NpcResponse response)
    {
        if (response == null)
        {
            return "(응답 없음)";
        }
        ReactionResult shown = Shown(response);
        return (response.Note ?? "(메모 없음)") + " / " + (shown == null ? "(띄운 반응 없음)" : shown.Source + " " + shown.ActionId + " \"" + shown.Line + "\" AsksCare=" + shown.AsksCare);
    }

    // 클라이언트가 고르는 애니메이션: 정화 부탁(AsksCare)이면 시무룩한 Negative, 아니면 행동의 애니메이션(actions.json — Idle·Walking·Positive·Struggle)
    private static string ClientAnimation(ReactionResult result, ActionCatalog actions)
    {
        if (result == null || !result.IsSuccess)
        {
            return "(실패)";
        }
        if (result.AsksCare)
        {
            return "Negative";
        }
        ActionDefinition action = actions.Find(result.ActionId);
        return action != null ? action.animation : "(행동 없음:" + result.ActionId + ")";
    }

    // 장면의 요청. 컨텍스트 구성기는 안부가 아닌 주인 장면에 선명도 사실을 넣지 않는다 — 그대로 두면 판정이 행동을 보지 않아도
    // (선명도만 봐도) 결과가 같아 시나리오가 잡지 못한다. 흐려짐·재봉인 장면에는 선명도 사실을 늘 실어, 행동으로 가르는지 본다
    private static ReactionRequest SceneRequest(NpcContextBuilder builder, NpcContextInput input)
    {
        ReactionRequest request = builder.Build(input).Request;
        if (request != null && input.Mode == InteractionMode.Owner && request.FindFact(NpcFactKeys.Clarity) == null
                && (input.Clarity == "FADED" || input.Clarity == "RESEALED"))
        {
            request.Facts.Add(new Fact(NpcFactKeys.Clarity, input.Clarity == "FADED" ? "흐려짐" : "재봉인"));
        }
        return request;
    }

    // 정화 부탁 장면별 시나리오: 시무룩한 Negative 는 흐려짐·재봉인 안부(정화 부탁)에서만, Positive 는 감사·처음 깨어남·이름 짓기에서
    // 흐려진 도깨비라도 그대로 나와야 한다. 모든 도깨비(페르소나 없는 도깨비 포함)를 규칙 기반 생성기와 요청 관리자(기본 대사 길·SLM 길)로 본다
    private static void CheckCareAskScenarios(ForbiddenCatalog forbidden, PersonaCatalog personas, ActionCatalog actions, DefaultLineCatalog lines)
    {
        Console.WriteLine("=== 정화 부탁 시나리오 (Negative·Positive 애니메이션) ===");
        var builder = new NpcContextBuilder(personas);
        var rule = new RuleBasedReactionGenerator(lines, new Random(11));
        var ruleManager = new NpcRequestManager(null, rule) { RecentLineCount = 0 };
        var backend = new FakeBackend();
        var slm = new SlmReactionGenerator(backend, new PromptAssembler(personas, actions), new NpcOutputValidator(new NpcLineFilter(forbidden), personas));
        slm.LoadAsync(CancellationToken.None).Wait();
        var slmManager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(5), RecentLineCount = 0, UsePrefetched = false };

        // 장면: 이름, 컨텍스트 입력을 만드는 함수, 기대 (Negative = 정화 부탁, Positive = 기뻐함, null = 시무룩하지 않으면 됨 — 행동의 애니메이션 그대로)
        var scenes = new List<Tuple<string, Func<int, NpcContextInput>, string>>
        {
            // 시무룩해야 하는 장면 (정화 부탁)
            Tuple.Create<string, Func<int, NpcContextInput>, string>("안부·흐려짐(9일)", id => Owner(id, NpcInputs.AskStatus, "FADED", 9), "Negative"),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("안부·재봉인(16일)", id => Owner(id, NpcInputs.AskStatus, "RESEALED", 16), "Negative"),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("안부·한 칸 올라 흐려짐(2일)", id => Owner(id, NpcInputs.AskStatus, "FADED", 2), "Negative"),
            // 기뻐해야 하는 장면 (흐려졌어도 Positive)
            Tuple.Create<string, Func<int, NpcContextInput>, string>("처음 깨어남", id => Owner(id, NpcInputs.Awaken, "CLEAR", 0), "Positive"),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("이름 짓기·흐려짐", id =>
            {
                NpcContextInput naming = Naming(id, "보름이", null);
                naming.Clarity = "FADED";
                naming.LastPurifiedAt = Today.AddDays(-9).AddHours(15);
                return naming;
            }, "Positive"),
            // 시무룩하지 않아야 하는 장면 (행동의 애니메이션: 관리 감사는 thank_joyful 이면 Positive, thank_calm 이면 Idle)
            Tuple.Create<string, Func<int, NpcContextInput>, string>("관리 감사·흐려짐→선명", id => Owner(id, NpcInputs.Care, "FADED", 9), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("관리 감사·재봉인→흐려짐(덜 나음)", id =>
            {
                NpcContextInput care = Owner(id, NpcInputs.Care, "RESEALED", 16);
                care.ClarityAfterCare = "FADED";
                return care;
            }, null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("탭 인사·흐려짐", id => Owner(id, NpcInputs.Tap, "FADED", 9), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("탭 인사·재봉인", id => Owner(id, NpcInputs.Tap, "RESEALED", 16), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("안부·선명(최근 관리 2일)", id => Owner(id, NpcInputs.AskStatus, "CLEAR", 2), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("안부·선명(평소 5일)", id => Owner(id, NpcInputs.AskStatus, "CLEAR", 5), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("이야기·흐려짐", id => Owner(id, NpcInputs.ListenStory, "FADED", 9), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("끌려감·흐려짐", id => Owner(id, NpcInputs.Drag, "FADED", 9), null),
            Tuple.Create<string, Func<int, NpcContextInput>, string>("손님 관람(흐려진 도깨비)", id => Guest(id, NpcInputs.Visit, 1), null),
        };

        List<int> relics = personas.personas.Select(persona => persona.relicId).OrderBy(id => id).ToList();
        relics.Add(NoPersonaRelic);
        int checkedCount = 0;
        bool carePositiveSeen = false;
        var wrong = new List<string>();
        // 관리자·SLM 행이 실제로 어느 길로 나갔는지 (CodeRabbit 리뷰: 판정만 보면 SLM 길이 늘 실패해 기본 대사로 내려가도 통과한다).
        // 모델을 쓰는 장면 × 페르소나 도깨비는 가짜 모델의 답이 검사를 통과하게 짰으니 SLM 대사여야 하고, 나머지(정해진 대사·대사 없음·페르소나 없는 도깨비)는 기본 대사다
        int slmServed = 0;
        int fallbackServed = 0;
        int noPersonaFallback = 0;
        var wrongPath = new List<string>();
        var personaRelics = new HashSet<int>(personas.personas.Select(persona => persona.relicId));
        foreach (Tuple<string, Func<int, NpcContextInput>, string> scene in scenes)
        {
            foreach (int relicId in relics)
            {
                ReactionRequest probe = SceneRequest(builder, scene.Item2(relicId));
                if (probe == null || probe.Candidates == null || probe.Candidates.Count == 0)
                {
                    wrong.Add(scene.Item1 + " #" + relicId + ": 후보 없음");
                    continue;
                }
                // SLM 길: 정화 부탁 장면은 부탁 대사, 그 밖은 후보 첫 행동의 짧은 대사로 답한다(검사에 걸리면 기본 대사로 내려가도 판정은 같아야 한다)
                string slmAction = probe.Candidates[0].ActionId;
                // 이름 짓기는 받은 이름을 말해야 통과한다 (2026-12-08 — "고마워, 반가워!"는 지어 준 이름에 반응한 말이 아니라 거른다)
                backend.Reply = Out(slmAction, NpcTargets.Player, scene.Item3 == "Negative" ? "시간 되면 닦아 줄래?"
                        : slmAction == NpcActions.LikeName ? "보름이, 정말 마음에 들어!" : "고마워, 반가워!");

                NpcResponse slmResponse = Ask(slmManager, SceneRequest(builder, scene.Item2(relicId)));
                var paths = new List<KeyValuePair<string, ReactionResult>>
                {
                    new KeyValuePair<string, ReactionResult>("규칙", rule.Generate(SceneRequest(builder, scene.Item2(relicId)), CancellationToken.None)),
                    new KeyValuePair<string, ReactionResult>("관리자·기본 대사", Ask(ruleManager, SceneRequest(builder, scene.Item2(relicId))).Reaction),
                    new KeyValuePair<string, ReactionResult>("관리자·SLM", Shown(slmResponse)),
                };
                // 관리자·SLM 행의 길: 모델을 쓰는 장면의 페르소나 도깨비는 모델 대사, 그 밖은 기본 대사
                bool expectSlm = !NpcActions.SkipsModel(probe.Candidates) && personaRelics.Contains(relicId);
                ReactionResult slmShown = Shown(slmResponse);
                bool servedBySlm = slmShown != null && !slmResponse.UsedFallback && slmShown.Source == ReactionSource.Slm;
                bool servedByRule = slmShown != null && slmResponse.UsedFallback && slmShown.Source == ReactionSource.Rule;
                if (servedBySlm)
                {
                    slmServed++;
                }
                else if (servedByRule)
                {
                    fallbackServed++;
                    if (!personaRelics.Contains(relicId))
                    {
                        noPersonaFallback++;
                    }
                }
                if (expectSlm ? !servedBySlm : !servedByRule)
                {
                    wrongPath.Add(scene.Item1 + " #" + relicId + ": " + (expectSlm ? "SLM 대사여야 함" : "기본 대사여야 함") + " ← " + Describe(slmResponse));
                }
                foreach (KeyValuePair<string, ReactionResult> path in paths)
                {
                    checkedCount++;
                    ReactionResult result = path.Value;
                    string animation = ClientAnimation(result, actions);
                    bool ok;
                    if (scene.Item3 == "Negative")
                    {
                        ok = animation == "Negative" && result.ActionId == NpcActions.AnswerStatus;
                    }
                    else if (scene.Item3 == "Positive")
                    {
                        ok = animation == "Positive";
                    }
                    else
                    {
                        // 시무룩하지 않고, 행동의 애니메이션 그대로
                        ActionDefinition action = result != null && result.IsSuccess ? actions.Find(result.ActionId) : null;
                        ok = animation != "Negative" && action != null && animation == action.animation;
                    }
                    if (scene.Item1.StartsWith("관리 감사", StringComparison.Ordinal) && animation == "Positive")
                    {
                        carePositiveSeen = true;
                    }
                    if (!ok)
                    {
                        wrong.Add(scene.Item1 + " #" + relicId + " " + path.Key + ": " + animation
                                + (result != null ? " (" + result.ActionId + ", AsksCare=" + result.AsksCare + ", \"" + result.Line + "\")" : ""));
                    }
                }
            }
        }
        Check(wrong.Count == 0, "장면 " + scenes.Count + "개 × 도깨비 " + relics.Count + "마리 × 길 3개(" + checkedCount + "건): Negative 는 정화 부탁에서만, Positive 장면은 Positive"
                + (wrong.Count > 0 ? " ← " + string.Join(" / ", wrong.Take(8).ToArray()) + (wrong.Count > 8 ? " 외 " + (wrong.Count - 8) + "건" : "") : ""));
        Check(carePositiveSeen, "관리 감사에서 Positive(thank_joyful)를 고르는 도깨비가 있음 — 흐려졌다 나아도 기뻐함이 시무룩함에 가리지 않음");
        int slmRows = scenes.Count * relics.Count;
        Check(wrongPath.Count == 0 && slmServed + fallbackServed == slmRows && slmServed > 0 && noPersonaFallback == scenes.Count,
                "관리자·SLM 행의 길 (" + slmRows + "건): 모델 대사 " + slmServed + "건, 기본 대사 " + fallbackServed + "건(정해진 대사·대사 없음·페르소나 없는 도깨비 " + noPersonaFallback + "건 포함)"
                + (wrongPath.Count > 0 ? " ← " + string.Join(" / ", wrongPath.Take(8).ToArray()) + (wrongPath.Count > 8 ? " 외 " + (wrongPath.Count - 8) + "건" : "") : ""));

        // Negative 는 늘 안부 답하기(Idle 행동)에서만 — Positive 행동(감사·이름·깨어남)과 겹치지 않는다
        ReactionRequest fadedAsk = builder.Build(Owner(8, NpcInputs.AskStatus, "FADED", 9)).Request;
        foreach (ActionDefinition action in actions.actions)
        {
            bool asks = NpcActions.AsksCare(fadedAsk, action.id);
            Check(asks == (action.id == NpcActions.AnswerStatus), "흐려진 상태에서 정화 부탁은 answer_status 만: " + action.id + " (" + action.animation + ") → " + asks);
        }
    }

    private static void Expect(NpcOutputValidator validator, string raw, ReactionRequest request, OutputProblem want, string what)
    {
        OutputCheck result = validator.Check(raw, request);
        Check(result.Problem == want, what + " (" + want + " ← " + result.Problem + (result.Detail != null ? ": " + result.Detail : "") + ")");
    }

    private static ReactionResult Run(SlmReactionGenerator generator, ReactionRequest request)
    {
        return generator.GenerateAsync(request, CancellationToken.None).Result;
    }

    // 모델 런타임 대신 정해 둔 글을 돌려주는 가짜
    private sealed class FakeBackend : INpcModelBackend
    {
        public string Reply;
        public readonly Queue<string> Replies = new Queue<string>();   // 있으면 차례로 이것으로 답한다 (다시 만들기 시험)
        public Exception Throw;
        public Action OnComplete;
        public Func<CancellationToken, Task<string>> Delayed;   // 정해 두면 이것으로 답한다 (느린 런타임 흉내)
        public int Calls;
        public NpcPrompt LastPrompt;
        public readonly List<string> Prepared = new List<string>();  // 미리 읽힌 시스템 메시지
        public TimeSpan PrepareDelay = TimeSpan.Zero;
        public Exception PrepareThrow;
        public int PrepareCancelled;
        private bool loaded;

        public async Task PrepareAsync(string system, CancellationToken ct)
        {
            lock (Prepared)
            {
                Prepared.Add(system);
            }
            if (PrepareThrow != null)
            {
                throw PrepareThrow;
            }
            if (PrepareDelay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(PrepareDelay, ct);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref PrepareCancelled);
                    throw;
                }
            }
        }

        public bool IsLoaded
        {
            get { return loaded; }
        }

        public Task LoadAsync(CancellationToken ct)
        {
            loaded = true;
            return Task.FromResult(true);
        }

        public void Unload()
        {
            loaded = false;
        }

        public Task<string> CompleteAsync(NpcPrompt prompt, CancellationToken ct)
        {
            Calls++;
            LastPrompt = prompt;
            if (OnComplete != null)
            {
                OnComplete();
            }
            if (Throw != null)
            {
                var failed = new TaskCompletionSource<string>();
                failed.SetException(Throw);
                return failed.Task;
            }
            if (Delayed != null)
            {
                return Delayed(ct);
            }
            return Task.FromResult(Replies.Count > 0 ? Replies.Dequeue() : Reply);
        }
    }

    private static bool Same(string id, string part, string want, string got)
    {
        if (want == got)
        {
            return true;
        }
        int at = 0;
        while (at < want.Length && at < got.Length && want[at] == got[at])
        {
            at++;
        }
        Check(false, id + " " + part + " 다름 (" + at + "번째 글자부터)\n      run.py: …" + Around(want, at) + "\n      C#    : …" + Around(got, at));
        return false;
    }

    private static string Around(string text, int at)
    {
        int start = Math.Max(0, at - 20);
        return text.Substring(start, Math.Min(60, text.Length - start)).Replace("\n", "⏎");
    }

    // ---------- 공용 ----------

    private static T Read<T>(string path)
    {
        return Json.Deserialize<T>(ReadText(path));
    }

    private static string ReadText(string path)
    {
        return File.ReadAllText(path, Encoding.UTF8);
    }

    // 프롬프트 시험의 장면 하나를 게임이 만들 요청으로 바꾼다
    private static ReactionRequest ToRequest(Dictionary<string, object> scene)
    {
        var request = new ReactionRequest
        {
            RequestId = (string)scene["id"] + "-req",
            InteractionId = (string)scene["id"],
            RelicId = (int)scene["relicId"],
            Mode = (string)scene["mode"] == "owner" ? InteractionMode.Owner : InteractionMode.Visitor,
            Input = (string)scene["input"],
            Situation = (string)scene["event"],
            Nickname = scene.ContainsKey("nickname") ? (string)scene["nickname"] : null,
            Intimacy = NpcTestScenes.IntimacyOf(scene),
            ContentVersion = "test"
        };
        foreach (Dictionary<string, object> c in (IEnumerable)scene["candidates"])
        {
            request.Candidates.Add(new ActionCandidate((string)c["action"], ((IEnumerable)c["targets"]).Cast<string>().ToArray()));
        }
        foreach (Dictionary<string, object> f in (IEnumerable)scene["facts"])
        {
            string key = (string)f["key"];
            // 이야기 자료는 계약상 값에 문장을 넣는다 (시험 데이터는 문장을 text 에 두었다)
            string value = key == NpcFactKeys.VerifiedStory ? (string)f["text"] : FactValue(f["value"]);
            request.Facts.Add(new Fact(key, value));
        }
        // 게임이 StoryRotation 으로 고른 번호. 규칙 기반 생성기는 같은 이야기 대사를 고르고, 프롬프트에는 싣지 않는다
        if (scene.ContainsKey("storyIndex"))
        {
            request.Facts.Add(new Fact(NpcFactKeys.StoryIndex, Convert.ToString(scene["storyIndex"])));
        }
        foreach (Dictionary<string, object> m in (IEnumerable)scene["memory"])
        {
            request.Memory.Add(new MemoryEntry((int)m["daysAgo"], (string)m["action"],
                    m.ContainsKey("summary") ? (string)m["summary"] : null));
        }
        return request;
    }

    // run.py 의 fact_value 와 같게 — 참거짓은 소문자로
    private static string FactValue(object value)
    {
        if (value is bool)
        {
            return (bool)value ? "true" : "false";
        }
        return Convert.ToString(value);
    }

    private static ReactionRequest Request(int relicId, InteractionMode mode, string input, params string[] actionIds)
    {
        var request = new ReactionRequest
        {
            RequestId = Guid.NewGuid().ToString(), RelicId = relicId, Mode = mode, Input = input, Situation = "시험"
        };
        foreach (string actionId in actionIds)
        {
            request.Candidates.Add(new ActionCandidate(actionId, NpcTargets.Player));
        }
        return request;
    }

    private static ReactionRequest Status(int relicId, string clarity, string lastCareDaysAgo)
    {
        ReactionRequest request = Request(relicId, InteractionMode.Owner, NpcInputs.AskStatus, NpcActions.AnswerStatus);
        request.Facts.Add(new Fact(NpcFactKeys.Clarity, clarity));
        if (lastCareDaysAgo != null)
        {
            request.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, lastCareDaysAgo));
        }
        return request;
    }

    private static string Line(RuleBasedReactionGenerator generator, ReactionRequest request)
    {
        ReactionResult result = generator.Generate(request, CancellationToken.None);
        return result.IsSuccess ? result.Line : "";
    }

    private static string Pick(RuleBasedReactionGenerator generator, int relicId, string input, params string[] actionIds)
    {
        return generator.Generate(Request(relicId, InteractionMode.Owner, input, actionIds), CancellationToken.None).ActionId;
    }

    private static bool Check(bool ok, string what)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("  실패: " + what);
        }
        return ok;
    }
}
