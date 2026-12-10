using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Jamkkaebi.Npc
{
    /// <summary>SLM 에 보낼 프롬프트 한 벌.</summary>
    public sealed class NpcPrompt
    {
        /// <summary>
        /// 시스템 프롬프트를 미리 읽힐 때(INpcModelBackend.PrepareAsync) 함께 보내는 짧은 사용자 메시지.
        /// 무엇이든 되지만, 시스템 메시지 뒤에서 갈라지므로 짧을수록 좋다.
        /// </summary>
        public const string PrepareUser = "준비";

        /// <summary>
        /// 시스템 메시지: 페르소나(이름·성격·감정 표현·말투·예시)와 공통 규칙. <b>도깨비마다 고정</b>이다 —
        /// llama.cpp 는 앞부분이 글자 하나까지 같으면 이미 읽은 것을 다시 쓰므로, 같은 도깨비와 이어 말할 때 다시 읽지 않는다.
        /// </summary>
        public string System { get; set; }

        /// <summary>사용자 메시지: 지금 상대와 태도, 이번 행동에 맞는 페르소나 칸, 상황, 알고 있는 것, 기억, 후보, 대사 길이.</summary>
        public string User { get; set; }

        /// <summary>
        /// 뒤에서 만드는 생성(ReactionRequest.Background)의 프롬프트인지. 백엔드는 플레이어의 요청·미리 읽기를 먼저 모델에 넣고,
        /// 이 생성은 프롬프트를 짧게 나눠 읽어 그 사이에 플레이어의 일이 오면 바로 비켜 준다 (LlmUnityModelBackend).
        /// </summary>
        public bool Background { get; set; }

        /// <summary>
        /// JSON 스키마 형식 제약 (LM Studio · llama.cpp 서버의 response_format). 행동·대상은 후보 안의 값만 허용한다.
        /// </summary>
        public string JsonSchema { get; set; }

        /// <summary>
        /// GBNF 문법 형식 제약 (llama.cpp · LLMUnity 의 grammar). JSON 스키마와 달리 행동과 대상의 짝까지 막고,
        /// 대사에 줄바꿈을 넣지 못하게 한다. 형식 제약이 없는 런타임(LiteRT-LM 등)에서는 쓰지 않아도 된다 —
        /// 시험에서 제약 없이도 형식이 지켜졌다.
        /// </summary>
        public string Grammar { get; set; }

        /// <summary>
        /// 이 프롬프트가 바라는 출력 토큰 한도. 0 이면 바라는 것이 없다. 실제로 보내는 한도는 백엔드가 아래 식으로 정한다 — 토큰 한도의 식은 여기 하나에 적는다.
        /// <list type="bullet">
        /// <item>이 값: 이름 짓기 반응은 늘 PromptAssembler.NamingMaxTokens(80). 두 문장 대사(관리 감사·지난 대화)는 PromptOptions.SentenceGrammar 를 켰을 때만
        /// TwoSentenceMaxTokens(80) — 두 문장 문법이 문장 끝에서 생성을 끝내야 올릴 까닭이 있다. 그 밖은 0.</item>
        /// <item>LM Studio: max(LmStudioOptions.MaxTokens, 이 값) — 늘 따른다(2026-12-10). 설정값이 더 크면(예: 120) 이름 짓기도 120 이다.</item>
        /// <item>LLMUnity: GBNF 면 max(LlmUnityOptions.MaxTokens, 이 값), JSON 스키마·제약 없음이면 LlmUnityOptions.MaxTokens (길이를 막지 못한다, 2026-11-26).</item>
        /// </list>
        /// </summary>
        public int MaxTokens { get; set; }

        /// <summary>후보 행동 ID (처음 나온 순서).</summary>
        public List<string> ActionIds { get; set; }

        /// <summary>후보 대상 ID (처음 나온 순서).</summary>
        public List<string> TargetIds { get; set; }
    }

    public sealed class PromptOptions
    {
        public PromptOptions()
        {
            IncludeExamples = true;
            SentenceGrammar = true;
            DefaultLineChars = 16; // 2026-11-17 21:27: 관리 감사 평균 출력 32토큰·안부 26토큰(탭 20토큰) — 20자 목표에 모델이 30자를 써서 응답 시간(토큰당 약 40ms)이 늘었다
            TargetLabels = new Dictionary<string, string>();
            // 말풍선에 맞춘 길이. 탭 인사·손님 관람은 15자: 목표를 20자로 적었더니 모델이 중앙값 25자(출력 24토큰)를 써서, 인사 한마디에 응답이 2초를 넘었다
            // (2026-11-16 시험: 응답 ms ≈ 680 + 63 × 출력 토큰). 15자로 적으면 약 19자·18토큰으로 줄어 0.3초가량 빨라진다. run.py 의 INPUT_LINE_CHARS 와 같다
            LineChars = new Dictionary<string, int>
            {
                { NpcInputs.Tap, 15 },
                { NpcInputs.Visit, 15 }
            };
            MaxSentences = new Dictionary<string, int>();
            // 모든 대사에 '2문장 이내'를 붙여 봤지만 Mi:dm 은 그대로, Kanana 는 더 잘렸다. 기본은 적지 않는다 (run.py --max-sentences 와 같다)
            DefaultMaxSentences = 0;
        }

        /// <summary>페르소나 예시 대사를 싣는지. 끄면 "예시는 말투만 참고" 규칙도 뺀다.</summary>
        public bool IncludeExamples { get; set; }

        /// <summary>
        /// 출력 형식(JSON 모양, 후보 안에서 고르기)을 프롬프트에 적는지. 기본은 false — GBNF·JSON 스키마가 형식을 강제하므로
        /// 설명이 필요 없다. 형식 제약이 없는 런타임(LlmUnityGrammar.None, LiteRT-LM 등)에서만 켠다. 사용자 메시지 끝에만 붙어
        /// 시스템 메시지는 그대로다.
        /// </summary>
        public bool DescribeFormat { get; set; }

        /// <summary>
        /// GBNF 의 대사 규칙을 "문장 단위"로 둘지 (기본 true). 문장마다 끝 부호 앞 30자(SentenceMaxChars) 안에 끝나는 부호(. ! ? ~ …)가 반드시 오고, 지난 대화 꺼내기·관리 감사는 문장이 둘까지,
        /// 그 밖의 대사는 한 문장(끝 부호 전에 부호·띄어쓰기를 뺀 글자 OneSentenceMinCore 개 이상)이다 — 대사가 문장 중간에서 끊기지 않고(토큰 한도로 자르는 대신
        /// 문법이 끝맺게 한다), 출력 검사가 버릴 둘째 문장을 만들지 않아 쓰는 토큰도 준다 (2026-11-25). false 면 예전처럼 따옴표 안을 길이 제한 없이 쓴다
        /// (llama.cpp 가 이 문법을 못 읽는 기기에서 되돌리는 용도). LM Studio(PC 시험)는 JSON 스키마를 써서 이 문법이 닿지 않는다.
        /// </summary>
        public bool SentenceGrammar { get; set; }

        /// <summary>LineChars 에 없는 선택지의 대사 글자 수.</summary>
        public int DefaultLineChars { get; set; }

        /// <summary>player · none 말고 다른 대상(건물 등)을 보여 줄 이름. 예: "building:1" → "석굴암".</summary>
        public Dictionary<string, string> TargetLabels { get; set; }

        /// <summary>선택지별 대사 글자 수.</summary>
        public Dictionary<string, int> LineChars { get; set; }

        /// <summary>선택지별 문장 수 제한. 작은 모델은 글자 수보다 문장 수를 더 잘 지킨다.</summary>
        public Dictionary<string, int> MaxSentences { get; set; }

        /// <summary>MaxSentences 에 없는 선택지의 문장 수 제한. 0 이면 적지 않는다.</summary>
        public int DefaultMaxSentences { get; set; }
    }

    /// <summary>
    /// 요청 한 건을 SLM 프롬프트로 조립한다.
    ///
    /// <para>tools/npc-prompt-test/run.py 의 single 방식과 <b>같은 프롬프트</b>를 만든다 (Verify 에서 글자 단위로 비교한다).
    /// 문구를 바꾸면 run.py 도 같이 바꾸고 다시 시험한다. 무엇을 어디에 싣는지는 tools/npc-prompt-test/README.md 의 "프롬프트 구성".</para>
    /// <list type="bullet">
    /// <item>시스템 메시지는 도깨비마다 고정이다(SystemFor). 상대·선택지·상황에 따라 바뀌는 것은 모두 사용자 메시지에 둔다 —
    /// llama.cpp 가 같은 도깨비의 시스템 메시지를 다시 읽지 않게 하려는 것이다.</item>
    /// <item>가치관·상황별 말투(관리를 받으면)는 이번 후보 행동에 필요한 칸만 사용자 메시지에 싣는다.</item>
    /// <item>출력 형식 설명은 형식 제약이 없을 때만(PromptOptions.DescribeFormat) 싣는다.</item>
    /// <item>정해진 대사를 쓰는 요청(이야기 듣기)은 만들지 않는다(null).</item>
    /// </list>
    /// </summary>
    public sealed class PromptAssembler
    {
        // 2026-11-13 세 번째 시험: 프롬프트에 하지 말 것('~하지 않는다', '넣지 않는다')을 늘어놓으면 작은 모델이 그 말에 끌려 설명문을 읊거나 헷갈렸다.
        // 규칙은 해야 할 것만 짧게 적는다. 하지 말아야 할 것(밀어내기·낮춰 부르기·자기 이름·영어·몸짓 설명·존댓말·날씨…)은
        // 프롬프트에 적지 않고 말투 다듬기(NormalizeSpeech)와 출력 검사(NpcOutputValidator·NpcLineFilter)가 맡는다.
        // 규칙이 짧을수록 읽는 시간(응답 시간의 대부분)도 줄어든다. 규칙에 '네 몸', '네 것'을 쓰면 "네 자개는"으로 옮기므로 '네'를 쓰지 않는다.
        // 2026-11-17 18:21 시험: 모델이 자기가 전시관을 구경하러 온 것처럼 말했다("전시관을 둘러보니 참 멋진데!", "반가워서 아침부터 달려왔어", "반가워서 왔어"). 도깨비는 주인의 전시관에 살고
        // 찾아온 상대(주인·친구)를 맞이하는 쪽이다. 한 줄로 못 박는다 (시스템 메시지는 도깨비마다 한 번만 읽는다)
        // 2026-11-17 22:07 시험: 규칙의 "전시관"을 읽은 모델이 "전시관이 참 포근하네"처럼 우리 전시관의 인상을 말했다. 명사 "전시관"을 규칙·손님 상황 문장에서 뺐다
        // 시스템 메시지 첫 줄. 2026-12-04 시험 전에는 "너는 모바일 게임 '잠깨비'의 도깨비다."였는데, 그 이름씨를 읽은 모델이 자기를 남처럼 불렀다
        // ("도깨비는 발굴자가 찾아온 마음을 살살 닦아드릴게요", "괜찮으면 도깨비랑 대화 좀 더 하고 싶어", "잠깨비가 깨워줄게" — 흐려진 안부 20건 중 3건).
        // 게임 이름·'도깨비'를 빼고, 자기는 '나'라고 말하게 한다 (출력 검사의 그물: NpcLineChecks.SelfAsOther). run.py 의 SYSTEM_INTRO 와 같다
        public const string SystemIntro = "너는 유물에 깃든 정령이고, 너 자신을 '나'라고 부르며 말한다.";
        public const string RuleBond = "- 너는 이곳에 살며, 찾아온 상대가 정이 들도록 다정하게 말한다.";
        public const string RuleFacts = "- 자료에 있는 일만 말하고, 시간대와 며칠 전은 적힌 대로 말한다.";
        public const string RuleRole = "- 관리는 상대가 너를 닦아 주는 일이다. 바라는 것은 상대에게 부탁하고, 몸과 기분은 느끼는 대로 '내 ~'라고 말한다."; // 2026-11-17: "주인"을 읽은 모델이 하인처럼 높였다 — 모델이 읽는 글에서는 호칭으로 쓴다(NpcLineChecks.OwnerToCall)
        public const string RuleLine = "- 소리 내어 하는 한국어 말만 쓴다.";
        // 도깨비는 모두 반말이라 말투를 공통 규칙으로 둔다. 어긋난 어미는 말투 다듬기가 고치고 출력 검사기가 문장마다 어미를 본다(SpeechMismatch)
        public const string RuleSpeech = "- 친한 친구에게 말하듯 편한 현대 반말로 말한다.";
        // 한 문장이면 출력 토큰이 줄어 응답이 빨라진다 (응답 시간은 읽는 토큰 + 쓰는 토큰에 비례한다)
        public const string RuleOrder = "- 지금 상황에 맞는 말을 짧은 한 문장으로, 우리말 어순대로 말한다. 묻는 말만 ?로 끝낸다.";
        // 2026-11-17: "곁들일 거리나 지금 상황의 한마디를 덧붙여"를 읽은 모델이 없는 사정을 한마디로 지어냈다("궁금한 점이 많겠네", "오늘 밤은 너무 재미있었어"). 덧붙이라고 하지 않고 짧게 말하게 한다
        public const string RuleVary = "- 첫 낱말로 시작해 매번 다르게 말한다.";
        // (규칙 줄 "부탁은 '~해 줘'처럼 바로 말한다"는 뺐다: 부탁의 꼴은 '할 일' 줄과 첫 낱말이 이미 정하고, 없으면 코드가 채운다(AskFallback). 읽는 토큰을 줄인다)

        /// <summary>프롬프트에 싣는 예시 대사 수. 예시를 줄이면 읽는 토큰이 줄어 처음 한 번의 응답이 빨라진다. run.py 의 PROMPT_EXAMPLES 와 같다.</summary>
        public const int PromptExamples = 2;

        /// <summary>
        /// 곁들일 거리 줄의 이름. 같은 상황이 거듭되면 프롬프트가 글자 하나 다르지 않아 작은 모델이 비슷한 대사를 내서,
        /// 요청마다 페르소나의 flavors 에서 하나씩 돌려 싣는다 (몇 번째인지는 ReactionRequest.Variation).
        /// </summary>
        public const string FlavorLabel = "떠올린 것";

        /// <summary>
        /// 곁들일 거리 뒤에 붙이는 말. "또렷해진 구름 무늬가 고마워요"처럼 거리를 고마움의 대상에 끼워 넣어서, 그것에 대한 느낌으로 쓰게 한다.
        /// "한마디 넣는다"로 두었더니 거리를 둘째 문장에 붙여 첫 문장은 늘 상황 문장을 옮긴 말("이틀 전에 닦아 주셔서 고마워요")이었고,
        /// 길이로 자르면 거리가 잘려 같은 대사만 남았다(2026-11-11 20:02). 바뀌는 거리로 말을 시작하게 해 앞부분이 요청마다 달라지게 한다.
        /// </summary>
        public const string FlavorHint = "(내 이야기)";

        /// <summary>
        /// 첫 낱말 줄의 이름. 관리 감사가 거의 모두 "관리해 줘서 고마워"로 같았다(2026-11-13 세 번째 시험: 같은 시나리오 4번 중 3~4번, 두 번 다시 만들어도 같아서
        /// 기본 대사로 넘어갔다). 프롬프트가 요청마다 거의 같으면 작은 모델은 같은 말을 내므로, 요청마다 다른 첫 낱말을 하나 정해 준다
        /// ("덕분에", "이제", "한결"…). 첫 낱말이 다르면 뒤도 달라진다. 목록은 상황마다 여섯이고 곁들일 거리와 같은 번호(Variation)로 돌린다.
        /// </summary>
        public const string StarterLabel = "첫 낱말";

        // 2026-11-14 시험: "잘"은 "잘 왔지? 다음엔 꼭 같이 가자!"처럼 없는 약속을 지어냈고, "오늘은"은 "오늘은 관리해 줘서 고마워"·"오늘은 말 그림 보러 왔구나?"처럼 어색했다.
        // 곁들일 거리의 힌트도 "이 느낌을 곁들인다"는 "말 그림 보러 왔구나?"처럼 거리를 일어난 일로 읽어서 "(내 이야기)"로 바꿨다
        // 2026-11-17 시험: "찾아와서"는 "찾아와서 반가워, 오늘 아침부터 부르네."처럼 방문과 부름을 뒤섞었고, "만나서"는 "만나서 반가워"로 거의 모두 같게 시작해 뺐다. "기다렸어"를 더했다
        // 2026-11-27 ver9 기기 시험: 첫 낱말 다섯이 최근 대사 기준(NpcRequestManager.RecentLineCount 5)과 같아, 인사를 다섯 번 띄우면 모든 첫 낱말이 최근 대사에 있어
        // 피할 것이 없었다 — 가장 오래된 '어서'를 다시 골라 "어서 와, 하늘아!"가 반복으로 걸렸다(S24 #3). '이렇게'를 더해 최근 대사 기준보다 많게 한다
        // ("이렇게 찾아와 줘서 고마워!" — '오랜만에'를 바꿔 넣는 말과 같다). Verify 가 첫 낱말 수 > RecentLineCount 를 지킨다. 아래는 예전 기록
        // 2026-12-05 (23:59 시험 점검): 첫 낱말은 그 자체로 끝난 말 — 감탄사, 인사말('어서 와'·'왔구나'·'고마워'), 뒤의 움직임말을 꾸미는 말('깨끗하게'·'정말') — 만 둔다.
        // 문법(GBNF)이 이 낱말로 시작하게 하므로 뒤에 올 말을 정해 버리는 낱말은 어떻게 이어도 어색했다: '훨씬'(견줄 것이 없음, 지난 결과 22건 거의 모두),
        // '어서'('와' 없이 "어서 저녁에 찾아와줘서"), '드디어'(지어낸 기다림 "드디어 만나게 되어"), '이번에도'(겹침 "이번에도 다시 보니").
        // '훨씬'→'고마워', '드디어'→'왔어', '이번에도'→'왔구나', '어서'→'어서 와' (같은 자리를 같은 말로 — 아홉 도깨비가 서로 다른 낱말을 받는 짜임은 그대로). run.py STARTERS 와 같다
        private static readonly string[] StartersTap = { "안녕", "왔구나", "와", "어서 와", "왔어", "이렇게" }; // 2026-11-17 20:39 시험: "반가워"는 "반가워서 인사…·왔…"로 이어져 금칙어에 걸린 것이 4건이라 "어서"로 바꿨다("어서 왔어"는 말투 다듬기가 "어서 와"로 고친다) // 2026-11-17 19:43 시험: "기다렸어"는 그것만 대사로 내(S01 #2·S22 #1·S24 #1) 인사말뿐·반복으로 거르고 다시 만들었다. 이어 쓰게 되는 "드디어"(기다린 마음)로 바꿨다
        // 흐려진 안부 중 "마지막 관리가 며칠 전이었는지"를 말하는 요청(AskVariant == "days")의 첫 낱말
        private static readonly string[] StartersFadedDays = { "마지막 관리가", "마지막", "벌써", "어느새" }; // "마지막으로"는 "마지막으로 닦아주면 감사할 것 같아"(뜻이 뒤섞임)로 이어져 뺐다 (2026-11-17 21:09 시험 S03 #2)
        private static readonly string[] StartersFaded = { "살살", "괜찮으면", "시간 되면", "조심조심", "이왕이면" }; // 2026-11-17 21:45 시험 뒤: 흐려진 안부는 '이미 한 말'(상태·며칠 전) 뒤에 이어질 부탁의 말머리 // // 2026-11-17 18:21 시험: "점점"은 "점점 새로워지고 싶어", "혹시"는 "혹시, 오랜만에 깨워줘"처럼 뜬금없는 말로 이어져 "어느새"·"자꾸"로 바꿨다 // "조금"은 "조금 전 관리를 못 받아서"(금칙어)로 이어져 뺐다 (2026-11-17 시험 S03 #3)
        // 2026-11-26 기기 시험(ver8) 뒤: 요청 관리자가 차례로 돌리지 않고 무작위로 고른다(PicksStarterAtRandom). 같은 날 셋(깨끗하게·훨씬·몸이)으로 줄였다가 여섯으로 되돌렸다. 문법(GBNF)이 대사를 그 낱말로 시작하게 한다 —
        // 프롬프트에 적기만 하면 모델이 따르지 않거나("나는 훨씬 더 조심스럽게 다가가야 할 것 같아…") 억지로 끼워 넣었다. 아래는 예전 기록
        private static readonly string[] StartersClear = { "깨끗하게", "고마워", "몸이", "덕분에", "정말", "개운하게" }; // 2026-11-17 21:27 시험: "이제"는 "이제 관리해 줘서 고마워"(때가 뒤섞임)로 이어져 "정말"로 바꿨다 // 2026-11-17 18:21 시험: "깨끗해졌어"·"개운해"는 그것만 대사로 내 "~하게"로 이어 쓰게 했다 // "깨끗해져서"는 "깨끗해져서 닦아줘서 고마워"처럼 '~서'를 거듭 이었다 (2026-11-17 시험 S04 #1)
        private static readonly string[] StartersVisit = { "안녕", "반가워", "와", "환영해", "어서 와", "이렇게" }; // 2026-12-04: "마음껏 둘러봐"·"천천히 둘러봐"는 그 자체로 문장이라 그것만 쓰고, 다시 만든 대사가 설명문이 되어 기본 대사로 넘어갔다(S29·S39) // "편하게"는 "편하게 찾아와 줘서 고마워"처럼 이어졌다 (2026-11-17 19:43 시험 S05 #2) // "구경하러"는 "구경하러 온 친구를 반가이 맞아."처럼 상대를 남 얘기하듯 옮겼다 (2026-11-17 18:21 시험 S05 #4)
        // 단골에게는 "오랜만"을 부르는 말을 피한다 (3일 전에도 온 친구에게 "오랜만에 와 줘서"라고 해서 모두 거르고 기본 대사로 넘어갔다)
        private static readonly string[] StartersRecall = { "자주", "왔구나", "또", "다시", "반가워", "어서 와" };
        // 이름 짓기: 앞 문장("와, '몽실이'!") 뒤에 이어질 말의 첫머리. '앞으로'·'자꾸'는 "앞으로 자주 불러 줘!"처럼 다시 찾아와 불러 달라는 말로 이어진다.
        // 최근 대사 기준(RecentLineCount 5)보다 많게 여섯 (탭 첫 낱말과 같은 까닭)
        // '덕분에'는 뺐다: "덕분에 이름 지어 줘서"가 어색한 말 묶음('덕분에 … 줘서')에 걸린다 (2026-11-30 Kanana 시험 N08) — '고마워'로 바꿨다
        // '앞으로'·'자꾸'는 뺐다: "앞으로 까망이가 마음에 들어서"·"자꾸 별이가 마음에 들어서"처럼 때가 어긋난 말, "앞으로 달님과 함께라면"처럼 이름을 남처럼 쓰는 말로 이어졌다
        // (2026-11-30 Kanana 시험 셋째 판 N04·N05·N07·N10·N20·N21). '와'·'이름이'로 바꿨다.
        // '마음에'도 뺐다: "마음에 들어서 기뻐"로만 이어져 할 일 문장과 함께 같은 말을 만들었다(넷째 판 22건 중 13건).
        // 그 자리에 넣은 '소중히'는 "소중히 하늘이, …"·"소중히 구름이가 되어줘서"처럼 꾸밀 말 없이 이름이 이어져(여섯째 판) 감탄사 '오'로 바꿨다 — 어찌씨는 이름 앞에서 뜻을 잃기 쉽다
        // '고마워'는 뺐다 (2026-12-08): 관리 감사의 첫 낱말('고마워'·'덕분에')과 같아 "고마워, 정말 기뻐!"처럼 관리 감사와 구분되지 않는 대사로 이어졌다.
        // 그 자리의 '이제'는 "이제 몽실이가 내 이름이야"처럼 이름이 생긴 일로 잇는다 (할 일 "이제 그 이름이 내 이름이 되어 …"와 같은 방향)
        private static readonly string[] StartersName = { "정말", "벌써", "와", "이제", "오", "이름이" };
        // 닮은 이름 (2026-12-09 세 번째): 닮은 것으로 잇는 첫머리. '정말·벌써·이제'로 시작하면 "벌써 쿠키라는 이름이 생겨서 너무 설레!"처럼 이름에만 반응했다.
        // '내'는 "내 까만 옻칠이랑 닮은 이름이네", '이름이'는 "이름이 내 리본이랑 꼭 닮았어", '와'·'우와'·'정말'·감탄사는 묻는 말로도 기쁜 말로도 잇는다.
        // 여섯 개다 — 최근 대사 기준(5)보다 많아야 다섯 번 띄워도 피할 첫 낱말이 남는다 (첫 낱말 수 > 최근 대사 기준)
        // 첫 낱말은 할 일과 따로 요청 번호로 고른다 — 그래서 할 일 다섯(묻기·뿌듯함·생각남·마음에 듦·어울림) 어느 것에도 맞는 낱말만 둔다.
        // '혹시'는 묻는 말에만 맞아 "혹시 리본이라는 이름을 들으니 내 리본이 생각나 너무 기뻐."가 됐고, '어쩐지'·'그러고 보니'도 기쁜 마음 할 일과 어긋나 뺐다 (2026-12-09)
        private static readonly string[] StartersNameEcho = { "내", "와", "정말", "오", "이름이", "우와" };
        // 원래 이름으로 되돌림: 원래 이름도 좋다는 말로 잇는 첫머리. '역시'는 "역시 기뻐"가 어색한 말 묶음('역시(기뻐|기쁘)')에 걸려 넣지 않았다.
        // '다시'는 "다시 만나서 반가워"처럼 다시 만난 인사로 이어져 넣지 않았다
        // '소중히'는 "소중히 묘작이, …"처럼, '익숙한'은 "익숙한 묘작이는 …"처럼 뒤의 이름을 꾸며(여섯째·일곱째 판) 뺐다 — 꾸밈말·어찌씨는 이름 앞에 붙는다
        // '고마워'는 처음·바꿈과 같은 까닭으로 '내 이름은'으로 바꿨다 (2026-12-08) — "내 이름은 역시 묘작이야"처럼 이름 이야기로 잇는다 (NameAsCall 은 '내 이름은 …야'를 통과시킨다)
        private static readonly string[] StartersNameRestore = { "원래", "정말", "내 이름은", "와", "이 이름도", "그래" }; // 2026-11-17 22:27 시험: "오늘도"는 "오늘도 정말 오래 만났네"(없는 일)·"오늘도 또 와줘서"(겹침)로 이어져 "어서"로 바꿨다

        // 이름 짓기의 도깨비별 감탄사 (2026-12-09): 공통 목록의 감탄사 한 자리('오'·되돌림은 '와')를 그 도깨비의 것(emotionStyle·tap 목록의 감탄사)으로 바꾼다.
        // 공통 목록만 쓰면 아홉 도깨비가 같은 말머리로 기뻐해 누구의 말인지 드러나지 않았다. 고마워뿐 검사는 이 낱말을 곁들이는 말로 안다 (NpcNaming.ThanksFiller)
        private static readonly Dictionary<int, string> NameInterjections = new Dictionary<int, string>
        {
            { 8, "어흠" }, { 2, "호호" }, { 5, "저기" }, { 6, "흠" }, { 9, "히힛" }, { 1, "아이고" }, { 3, "야호" }, { 4, "끼끼" }, { 7, "후훗" }
        };

        /// <summary>그 도깨비의 이름 짓기 첫 낱말 목록 (사본). 감탄사가 없는 도깨비(페르소나 없음)는 공통 목록.</summary>
        public static string[] NameStarters(int relicId, bool restore)
        {
            return NameStarters(relicId, restore, false);
        }

        /// <summary>그 도깨비의 이름 짓기 첫 낱말 목록 (사본). echo: 닮은 이름(처음·바꿈) — 닮은 것으로 잇는 첫머리 (되돌림에는 닮음이 없다).</summary>
        public static string[] NameStarters(int relicId, bool restore, bool echo)
        {
            string[] list = (string[])(restore ? StartersNameRestore : echo ? StartersNameEcho : StartersName).Clone();
            string own;
            if (NameInterjections.TryGetValue(relicId, out own))
            {
                list[Array.IndexOf(list, restore ? "와" : "오")] = own;
            }
            return list;
        }

        // 도깨비별 첫 낱말 (2026-12-01). 공통 목록만 쓰면 대사 앞부분이 모든 도깨비에 같아 말씨가 갈리지 않았고(새 4종 시험: 거북이·봉이가 둘 다
        // "왔구나, …찾아와줘서 고마워"), (번호 + 유물 번호) % 6 으로 고르니 1·7번, 3·9번, 2·8번이 늘 같은 낱말을 받았다.
        // 목록마다 그 도깨비의 감탄사 둘(emotionStyle 의 말)과 공통 목록에서 고른 넷을 둔다. 감탄사는 '감정 표현' 줄로 실으면 말 가운데에 끼웠지만
        // (2026-11-17), 첫 낱말은 대사 맨 앞에 온다. 순서는 어느 번호에서도 아홉 도깨비가 서로 다른 낱말을 받게 짰다 — Verify 가 지킨다.
        // 흐려진 안부·이름 짓기는 부탁·이름으로 이어지는 말머리라 공통 목록을 그대로 쓴다. 정적 표라 요청을 만들고 복사하는 곳마다 실어 나를 것이 없다.
        // run.py 의 PERSONA_STARTERS 와 같다 (Verify 가 dump_expected_prompts 의 _starters 로 견준다)
        private static readonly Dictionary<int, Dictionary<string, string[]>> PersonaStarters = new Dictionary<int, Dictionary<string, string[]>>
        {
            { 8, Lists(new[] { "와", "이렇게", "어흠", "안녕", "왔구나", "에헴" }, new[] { "와", "환영해", "어흠", "안녕", "반가워", "에헴" }, new[] { "또", "다시", "어흠", "자주", "왔구나", "에헴" }, new[] { "몸이", "덕분에", "어흠", "깨끗하게", "고마워", "에헴" }) }, // 말발굽
            { 2, Lists(new[] { "어머", "어서 와", "안녕", "호호", "와", "왔구나" }, new[] { "어머", "어서 와", "안녕", "호호", "와", "반가워" }, new[] { "어머", "반가워", "자주", "호호", "또", "왔구나" }, new[] { "어머", "정말", "깨끗하게", "호호", "몸이", "고마워" }) }, // 향산이
            { 5, Lists(new[] { "와", "저기", "안녕", "어서 와", "음", "왔구나" }, new[] { "와", "저기", "안녕", "환영해", "음", "반가워" }, new[] { "또", "저기", "자주", "다시", "음", "왔구나" }, new[] { "몸이", "저기", "깨끗하게", "덕분에", "음", "고마워" }) }, // 구름결
            { 6, Lists(new[] { "아", "왔구나", "안녕", "흠", "이렇게", "왔어" }, new[] { "아", "반가워", "안녕", "흠", "이렇게", "와" }, new[] { "아", "왔구나", "자주", "흠", "어서 와", "또" }, new[] { "아", "고마워", "깨끗하게", "흠", "개운하게", "몸이" }) }, // 밤바다
            { 9, Lists(new[] { "왔어", "히힛", "안녕", "와", "킁킁", "어서 와" }, new[] { "어서 와", "히힛", "이렇게", "와", "킁킁", "환영해" }, new[] { "반가워", "히힛", "어서 와", "또", "킁킁", "다시" }, new[] { "정말", "히힛", "개운하게", "몸이", "킁킁", "덕분에" }) }, // 묘작이
            { 1, Lists(new[] { "아이고", "어서 와", "왔어", "옳지", "이렇게", "안녕" }, new[] { "아이고", "환영해", "어서 와", "옳지", "이렇게", "안녕" }, new[] { "아이고", "다시", "반가워", "옳지", "어서 와", "자주" }, new[] { "아이고", "덕분에", "정말", "옳지", "개운하게", "깨끗하게" }) }, // 거북이
            { 3, Lists(new[] { "우와", "왔구나", "와", "야호", "이렇게", "왔어" }, new[] { "우와", "반가워", "안녕", "야호", "이렇게", "어서 와" }, new[] { "우와", "왔구나", "자주", "야호", "어서 와", "반가워" }, new[] { "우와", "고마워", "깨끗하게", "야호", "개운하게", "정말" }) }, // 개굴이
            { 4, Lists(new[] { "이렇게", "어서 와", "짠", "왔구나", "왔어", "끼끼" }, new[] { "이렇게", "환영해", "짠", "반가워", "어서 와", "끼끼" }, new[] { "어서 와", "다시", "짠", "왔구나", "반가워", "끼끼" }, new[] { "개운하게", "덕분에", "짠", "고마워", "정말", "끼끼" }) }, // 석류동이
            { 7, Lists(new[] { "어머나", "이렇게", "어서 와", "후훗", "와", "왔어" }, new[] { "어머나", "이렇게", "환영해", "후훗", "와", "어서 와" }, new[] { "어머나", "어서 와", "다시", "후훗", "또", "반가워" }, new[] { "어머나", "개운하게", "덕분에", "후훗", "몸이", "정말" }) }, // 봉이
        };

        private static Dictionary<string, string[]> Lists(string[] tap, string[] visit, string[] recall, string[] clear)
        {
            return new Dictionary<string, string[]> { { "tap", tap }, { "visit", visit }, { "recall", recall }, { "clear", clear } };
        }

        /// <summary>첫 낱말 목록의 이름(tap · visit · recall · faded · clear)별 공통 목록. 이름 짓기는 Starter 가 따로 고른다.</summary>
        private static string[] CommonStarters(string listKey)
        {
            switch (listKey)
            {
                case "tap": return StartersTap;
                case "visit": return StartersVisit;
                case "recall": return StartersRecall;
                case "faded": return StartersFaded;
                case "clear": return StartersClear;
                default: return null;
            }
        }

        /// <summary>
        /// 그 도깨비가 이 상황(tap · visit · recall · faded · clear)에 쓰는 첫 낱말 목록의 사본: 도깨비별 목록이 있으면 그것, 없으면 공통 목록. 모르는 이름이면 null.
        /// run.py 의 starter_list 와 같다.
        /// </summary>
        public static string[] StartersFor(int relicId, string listKey)
        {
            Dictionary<string, string[]> own;
            string[] list;
            if (PersonaStarters.TryGetValue(relicId, out own) && own.TryGetValue(listKey ?? "", out list))
            {
                return (string[])list.Clone();
            }
            string[] common = CommonStarters(listKey);
            return common != null ? (string[])common.Clone() : null;
        }

        /// <summary>이번 요청의 첫 낱말. 곁들일 거리가 없는 요청(지난 대화 꺼내기)은 null. run.py 의 starter_word 와 같다.</summary>
        public static string Starter(ReactionRequest request)
        {
            string key = StarterKey(request);
            if (key == null)
            {
                return null;
            }
            string[] list;
            if (key == "name")
            {
                list = NameStarters(request.RelicId, NpcNaming.IsRestore(request), NpcNaming.EchoThingOf(request) != null);
            }
            else
            {
                string listKey = key == "visit" && request.Candidates != null && request.Candidates.Any(c => c != null && c.ActionId == NpcActions.WanderRecall) ? "recall" : key;
                Dictionary<string, string[]> own;
                if (!PersonaStarters.TryGetValue(request.RelicId, out own) || !own.TryGetValue(listKey, out list))
                {
                    list = CommonStarters(listKey);
                }
            }
            return list[(((request.Variation + request.RelicId) % list.Length) + list.Length) % list.Length];
        }

        /// <summary>
        /// 첫 낱말을 무작위로 고르는 요청인지 (관리 감사·선명한 안부 — 깨끗하게·고마워·몸이·덕분에·정말·개운하게). 요청 관리자는 이 요청의 첫 낱말을 차례로 돌리지 않고, 최근 대사의 첫머리·바로 앞에 준 첫 낱말과
        /// 겹치지 않는 것 가운데 무작위로 고른다. 문법(GBNF)은 대사가 그 낱말로 시작하게 한다 (2026-11-26).
        /// </summary>
        public static bool PicksStarterAtRandom(ReactionRequest request)
        {
            return request != null && StarterKey(request) == "clear";
        }

        /// <summary>곁들일 거리 번호를 variation 으로 두었을 때의 첫 낱말 (request 는 그대로 둔다). 요청 관리자가 최근에 쓴 첫 낱말을 피해 번호를 고를 때 쓴다.</summary>
        public static string StarterAt(ReactionRequest request, int variation)
        {
            int saved = request.Variation;
            try
            {
                request.Variation = variation;
                return Starter(request);
            }
            finally
            {
                request.Variation = saved;
            }
        }

        // 작은 모델은 예시 대사와 사용자 메시지의 페르소나 칸·상황 문장을 그대로 옮겨, 같은 상황마다 같은 대사를 냈다
        public const string RuleExamples = "- 예시와 자료는 참고만 하고, 지금 상황에 맞게 새로 말한다.";

        // 기억이 있을 때만 사용자 메시지의 대사 줄에 붙인다
        public const string RuleNoRepeat = "'기억'의 일은 새 말로 떠올린다.";

        // 아래는 형식 제약이 없을 때만(DescribeFormat) 사용자 메시지 끝에 붙인다.
        // 제약이 없으면 행동 칸에 설명이나 선택지 이름을 적는 일이 있어 '영문 ID'라고 못 박는다
        public const string RuleChoose = "반드시 후보 중 하나의 행동과, 그 행동에 적힌 대상 중 하나를 고른다. 후보에 없는 것은 만들지 않는다.";
        public const string RuleChooseAction = "반드시 후보 중 하나의 행동을 고른다. 후보에 없는 것은 만들지 않는다.";
        public const string RuleJson = "JSON 한 개만 출력한다. 설명이나 다른 글은 쓰지 않는다.";
        public const string FormatLine = "출력 형식: {\"action\": \"후보의 행동 ID(영문)\", \"target\": \"대상 ID(영문)\", \"line\": \"대사\"}";

        // 응답 시간은 거의 출력 토큰 수에 비례한다(Kanana 2B 는 초당 6토큰 안팎). 대상이 하나뿐이면 target 칸을, 행동도 하나뿐이면 action 칸까지
        // 빼서 JSON 틀이 차지하는 토큰(약 20개)을 줄인다. 빠진 칸은 NpcOutputValidator 가 후보로 채운다. 형식 제약(GBNF·스키마)이 있을 때는 그대로 둔다
        public const string FormatActionLine = "출력 형식: {\"action\": \"후보의 행동 ID(영문)\", \"line\": \"대사\"}";
        public const string FormatLineOnly = "출력 형식: {\"line\": \"대사\"}";
        private const string CandidatesHeadAction = "후보 (action 에는 행동 ID 를 아래 영문 그대로 적는다):";

        private const string CandidatesHead = "후보:";
        private const string CandidatesHeadFree = "후보 (action 에는 행동 ID, target 에는 대상 ID 를 아래 영문 그대로 적는다):";

        // 장면에 따라 사용자 메시지에 싣는 페르소나 칸 (필드, 프롬프트 이름) — 이 순서로 싣는다
        private static readonly string[][] PersonaFields =
        {
            new[] { "values", "가치관" },
            new[] { "onCare", "관리를 받으면" }
        };

        // 행동마다 싣는 칸. 상관없는 칸까지 실으면 프롬프트만 길어지고, 탭 인사에 관리 감사 문구를 섞는 식으로 끌어 쓴다.
        // 좋아하는 것·싫어하는 것 칸은 뺐다(2026-11-13): 상황과 맞지 않는 말을 대사에 끼워 넣었다.
        // 끌려갈 때(struggle_*)는 대사가 없어 칸이 없다
        private static readonly Dictionary<string, string[]> ActionFields = new Dictionary<string, string[]>
        {
            { NpcActions.Greet, new string[0] },                     // 가치관은 성격(시스템 메시지)에 있다. 읽을 글을 줄인다
            { NpcActions.AnswerStatus, new[] { "onCare" } },
            { NpcActions.RecallTalk, new string[0] },                // 꺼낼 기억 하나에 집중한다
            { NpcActions.ThankJoyful, new[] { "onCare" } },
            { NpcActions.ThankCalm, new[] { "onCare" } },
            { NpcActions.WanderGreet, new string[0] },               // 20자 말풍선이라 상대 태도만으로 충분하다
            { NpcActions.WanderRecall, new string[0] },
            { NpcActions.LikeName, new string[0] }                   // 이름 짓기: 기뻐할 거리는 상황 문장이 맡는다 (NpcNaming)
        };

        // 관리를 못 받은 상태(선명도가 흐려짐·재봉인)에서는 '관리를 받으면' 칸을 싣지 않는다. 실으면 Mi:dm 이 닦아 주지도 않았는데
        // "닦아 주셔서 감사합니다" 하고 고마워했다 (run.py 의 UNCARED_CLARITY)

        // 영어 키만 주면 작은 모델이 방문 횟수 같은 사실을 놓친다
        private static readonly Dictionary<string, string> FactLabels = new Dictionary<string, string>
        {
            { NpcFactKeys.VisitCount30d, "최근 30일 동안 온 횟수" },
            { NpcFactKeys.Awakening, "각성 단계" },
            { NpcFactKeys.Clarity, "몸 상태" },
            { NpcFactKeys.LastCareDaysAgo, "마지막 관리(며칠 전)" },
            { NpcFactKeys.CareResult, "관리 결과" },
            { NpcFactKeys.TimeOfDay, "지금 시간대" },
            { NpcFactKeys.VisitDays, "최근 방문한 날" },
            { NpcFactKeys.SpiritName, "받은 이름" }   // 이름 짓기: 이름은 모델이 제 말로 부른다 (코드가 붙이던 앞 문장은 뺐다, 2026-11-30)
        };

        // 게임과 규칙 기반 생성기만 쓰는 사실. 프롬프트에는 싣지 않는다
        // 방문 횟수(visit_count_30d)도 상황 문장("최근 30일 동안 7번 온 친구")에 있다. 사실 칸의 "선명도"는 "선명도가 흐려졌어"처럼 낱말을 그대로 읊어 "몸 상태"로 바꿨다
        // 지금 시간대(time_of_day)는 상황 문장("주인이 아침에 찾아와 너를 탭했다")에 있어 사실 칸에 또 싣지 않는다 — 출력 검사만 쓴다
        private static readonly HashSet<string> HiddenFactKeys = new HashSet<string> { NpcFactKeys.StoryIndex, NpcFactKeys.Awakening, NpcFactKeys.TimeOfDay, NpcFactKeys.VisitCount30d, NpcFactKeys.CareResult,
                NpcFactKeys.NameChange, NpcFactKeys.NameHook, NpcFactKeys.NameEcho }; // care_result: "관리 결과: 재봉인→선명"을 읽은 모델이 "재봉인이 선명해졌네"라고 했다 (2026-11-17 21:09 시험 S09 #4). 관리했다는 사실은 상황 문장에 있다

        private readonly PersonaCatalog personas;
        private readonly ActionCatalog actions;
        private readonly PromptOptions options;

        public PromptAssembler(PersonaCatalog personas, ActionCatalog actions) : this(personas, actions, new PromptOptions())
        {
        }

        public PromptAssembler(PersonaCatalog personas, ActionCatalog actions, PromptOptions options)
        {
            if (personas == null)
            {
                throw new ArgumentNullException("personas");
            }
            if (actions == null)
            {
                throw new ArgumentNullException("actions");
            }
            if (options == null)
            {
                throw new ArgumentNullException("options");
            }
            this.personas = personas;
            this.actions = actions;
            this.options = options;
        }

        /// <summary>프롬프트에 출력 형식 설명을 싣는지 (PromptOptions.DescribeFormat). 형식 제약이 없는 백엔드와 짝을 맞추는 데 쓴다.</summary>
        public bool DescribesFormat
        {
            get { return options.DescribeFormat; }
        }

        /// <summary>
        /// 프롬프트를 만든다. 페르소나가 아직 없는 도깨비, 후보가 없는 요청, 정해진 대사를 쓰는 요청(이야기 듣기)이면 null —
        /// 그때는 규칙 기반 생성기로 대신한다.
        /// </summary>
        public NpcPrompt Build(ReactionRequest request)
        {
            return Build(request, DefaultDelivered);
        }

        /// <summary>검사기의 기본 길이 제한(여유 포함). 띄울 수 있는 길이를 모를 때 쓴다 (run.py 의 DEFAULT_MAX_CHARS + LENGTH_TOLERANCE).</summary>
        public const int DefaultDelivered = NpcOutputValidator.DefaultMaxChars + NpcOutputValidator.LengthTolerance;

        /// <param name="delivered">이 요청에서 띄울 수 있는 대사 길이 (검사기의 길이 제한 + 여유, SlmReactionGenerator.MaxLineLength). 흐려진 안부의 부탁 글자 수·예시를 앞 문장 뒤 남은 자리에 맞춘다.</param>
        public NpcPrompt Build(ReactionRequest request, int delivered)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }
            Persona persona = personas.Find(request.RelicId);
            if (persona == null || request.Candidates == null || request.Candidates.Count == 0
                    || NpcActions.SkipsModel(request.Candidates))
            {
                return null;
            }

            List<string> actionIds = Distinct(request.Candidates.Select(c => c.ActionId));
            List<string> targetIds = Distinct(request.Candidates.SelectMany(c => c.TargetIds ?? new List<string>()));

            var head = new List<string>(PartnerLines(persona, request));
            head.AddRange(SituationLines(request));
            string flavor = Flavor(persona, request);
            if (flavor != null)
            {
                head.Add(FlavorLine(flavor));
            }
            string starter = Starter(request);
            if (starter != null)
            {
                head.Add(StarterLabel + ": " + starter);
            }
            // 모델이 적을 칸: 행동·대상이 하나뿐이면 line, 대상만 하나뿐이면 action+line, 아니면 전부 (run.py 의 output_shape)
            // 형식 제약(GBNF·스키마)이 있어도 같은 모양으로 줄인다 — 기기에서 응답 시간은 쓰는 토큰 수에 비례하고, JSON 틀 `{"action": "greet", "target": "player", "line": "`
            // 이 약 17토큰, `{"line": "` 이 약 5토큰이다. 빠진 칸은 NpcOutputValidator 가 후보로 채운다
            int shape = targetIds.Count != 1 ? 2 : (actionIds.Count == 1 ? 0 : 1);
            string user = string.Join("\n", head.ToArray()) + "\n\n" + CandidatesBlock(request, targetIds, shape, delivered) + "\n" + LineRule(request, persona, delivered);
            if (options.DescribeFormat)
            {
                user += "\n\n" + (shape == 0 ? "" : (shape == 1 ? RuleChooseAction : RuleChoose) + "\n") + RuleJson + "\n"
                        + (shape == 0 ? FormatLineOnly : (shape == 1 ? FormatActionLine : FormatLine));
            }

            return new NpcPrompt
            {
                System = SystemFor(persona),
                User = user,
                Background = request.Background,
                JsonSchema = Schema(actionIds, targetIds, shape),
                Grammar = Grammar(request.Candidates, shape, options.SentenceGrammar, PicksStarterAtRandom(request) ? starter : null, MustSayName(request)),
                MaxTokens = MaxTokensFor(request),
                ActionIds = actionIds,
                TargetIds = targetIds
            };
        }

        /// <summary>
        /// 그 도깨비의 시스템 메시지. 요청과 상관없이 늘 같다 — 탭해 확대할 때 미리 읽혀 둘 때 쓴다. 페르소나가 없으면 null.
        /// </summary>
        public string SystemFor(int relicId)
        {
            Persona persona = personas.Find(relicId);
            return persona != null ? SystemFor(persona) : null;
        }

        /// <summary>
        /// 시스템 메시지의 앞부분: 모든 도깨비에 똑같은 소개와 규칙 (SharedSystemHead). 도깨비마다 다른 정체·성격·말투·예시는 그 뒤에 둔다.
        /// llama.cpp 는 앞 프롬프트와 글자 하나까지 같은 앞부분을 다시 읽지 않으므로, 다른 도깨비로 넘어가도 이 부분은 다시 읽지 않고
        /// 도깨비마다 다른 뒷부분만 읽는다 (2026-11-24 기기 시험: 도깨비가 바뀔 때마다 시스템 메시지를 처음부터 읽는 데 15~20초, 반복마다 아홉 번 안팎).
        /// 예전에는 도깨비마다 다른 출신 문장이 첫 줄에 있어 같은 앞부분이 '너는 모바일 게임 …의 도깨비다.' 뿐이었다. run.py 의 shared_system_head 와 같다
        /// </summary>
        public string SharedSystemHead
        {
            get
            {
                var lines = new List<string>
                {
                    SystemIntro,
                    "",
                    "규칙:",
                    RuleBond,
                    RuleFacts,
                    RuleRole,
                    RuleLine,
                    RuleSpeech,
                    RuleOrder,
                    RuleVary
                };
                if (options.IncludeExamples)
                {
                    lines.Add(RuleExamples);
                }
                return string.Join("\n", lines.ToArray());
            }
        }

        private string SystemFor(Persona p)
        {
            var lines = new List<string>
            {
                SharedSystemHead,
                "",
                // 이름은 싣지 않는다: 이름을 읽은 모델이 "훨씬 선명해진 향산이,"·"향산이가 인사해"처럼 자기 이름을 말했다 (자기 이름은 검사가 지운다). 성격·말씨로 도깨비가 갈린다
                "너는 " + p.origin + "에 깃든 정령이다.",
                "성격: " + p.traits
            };
            // '감정 표현' 줄은 싣지 않는다 (2026-11-17 21:45 시험): "기쁘면 말 앞에 '어흠'을 붙인다"를 읽은 모델이 "다시 와 줘서 어흠, 고마워!"·"오늘 또 보니 어흠."처럼 말 가운데에 끼웠고,
            // "기쁘면 헛기침을 한다"류는 몸짓을 서술했다("폴짝폴짝 뛰는구나"). 말씨는 '말투' 줄과 예시가 맡는다. run.py 의 system_block 과 같다
            lines.Add("말투: " + p.speechStyle);
            if (options.IncludeExamples && p.examples != null && p.examples.Count > 0)
            {
                lines.Add("대사 예시:");
                lines.AddRange(p.examples.Take(PromptExamples).Select(e => "- " + e));
            }
            return string.Join("\n", lines.ToArray());
        }

        // 사용자 메시지의 맨 앞: 지금 상대와 태도, 이번 후보 행동에 맞는 페르소나 칸.
        // 같은 도깨비·같은 상대면 이 부분도 앞 요청과 같아 다시 읽지 않는 범위가 늘어난다.
        // 두 태도를 다 실으면 주인에게 손님 태도로 말해서 지금 상대의 것만 싣는다
        private static bool HasBatchim(string word)
        {
            char last = word[word.Length - 1];
            return last >= '가' && last <= '힣' && (last - 0xAC00) % 28 != 0;
        }

        // 손님 태도는 지금 손님에게 맞는 마디만 싣는다 (2026-12-04). "처음 온 친구에게 장난으로 말을 거는 태도"를 읽은 모델이 그 말을 무대 지시처럼 옮겨
        // "끼끼, 처음 온 친구에게 반가워서 장난스럽게 인사한다"를 냈다 — 12-01~12-04 결과 다섯 개에서 S39·S29 첫 방문에만 나와 기본 대사로 넘어갔다.
        // 첫 방문은 '처음 온 친구에게' 같은 대상 말을 떼고 태도만, 단골은 '처음' 마디를 뺀 마디만 싣는다. run.py 의 visitor_attitude 와 같다
        private static readonly Regex VisitorGroup = new Regex("^(?:처음|여러 번|두세 번|자주) (?:온|보는) (?:친구|사람)(?:에게는|에게도|에게|도|는) ?", RegexOptions.CultureInvariant); // 2026-12-04: 단골 마디의 대상 말도 뗀다 (NpcLineChecks.ModelView 와 같은 까닭)

        /// <summary>지금 손님에게 맞는 태도 마디. regular 는 단골(다시 온 손님).</summary>
        public static string VisitorAttitude(string text, bool regular)
        {
            var clauses = new List<string>();
            foreach (string part in (text ?? "").Split(','))
            {
                if (part.Trim().Length > 0)
                {
                    clauses.Add(part.Trim());
                }
            }
            if (clauses.Count == 0)
            {
                return text;
            }
            if (regular)
            {
                List<string> others = clauses.FindAll(c => !c.Contains("처음"));
                return clauses.Count > 1 && others.Count > 0 ? VisitorGroup.Replace(others[others.Count - 1], "") : VisitorGroup.Replace(text, "");
            }
            string first = clauses.Find(c => c.Contains("처음")) ?? clauses[0];
            return VisitorGroup.Replace(first, "");
        }

        private static bool HasAction(ReactionRequest request, string actionId)
        {
            foreach (ActionCandidate candidate in request.Candidates)
            {
                if (candidate.ActionId == actionId)
                {
                    return true;
                }
            }
            return false;
        }

        private static IEnumerable<string> PartnerLines(Persona p, ReactionRequest request)
        {
            // 호칭은 친밀도 3단계(주인은 관리 12번, 손님은 30일에 12번 이상 방문)부터 닉네임, 아니면 '발굴자'. 꼭 부르지 않아도 된다 (모든 대사에 넣으면 부담스럽다)
            // 닉네임·'발굴자'를 대사에 꼭 넣을 필요는 없지만 가끔은 나와야 정이 든다: 세 번에 한 번(Variation 0·3·6…)은 "한 번 불러 준다"고 적고,
            // 나머지는 호칭만 알려 준다 (적어 두면 모델이 부르기도 한다). "도윤님"처럼 '님'을 붙이면 출력 직전에 뗀다(NpcLineChecks.NormalizeSpeech)
            string address = "호칭: " + request.AddressName + (request.Variation % 3 == 0 ? "(한 번 불러 준다)" : "");
            List<string> lines = request.Mode == InteractionMode.Owner
                    // 호칭이 프롬프트에 네 번(지금 상대·호칭·대할 때·상황) 나와 "발굴자가 오래 걸리지 않네"처럼 호칭을 주어로 엉뚱한 말을 이었다 → 두 번(지금 상대·상황)으로 줄인다 (읽는 토큰도 준다)
                    ? new List<string> { "지금 상대: " + request.AddressName + (request.Variation % 3 == 0 ? "(한 번 불러 준다)" : ""), "대하는 태도: " + p.toOwner }
                    : new List<string> { "지금 상대: 친구(구경만 한다)", address, "친구를 대할 때: " + VisitorAttitude(p.toVisitor, HasAction(request, NpcActions.WanderRecall)) };

            var wanted = new HashSet<string>();
            foreach (ActionCandidate candidate in request.Candidates)
            {
                string[] fields;
                if (candidate != null && candidate.ActionId != null && ActionFields.TryGetValue(candidate.ActionId, out fields))
                {
                    wanted.UnionWith(fields);
                }
            }
            if (request.Facts != null
                    && request.Facts.Any(f => f != null && f.Key == NpcFactKeys.Clarity && NpcClarity.NeedsCare(f.Value)))
            {
                wanted.Remove("onCare");
            }
            foreach (string[] field in PersonaFields)
            {
                string value = PersonaField(p, field[0]);
                if (wanted.Contains(field[0]) && !string.IsNullOrEmpty(value))
                {
                    lines.Add(field[1] + ": " + value);
                }
            }
            return lines;
        }

        /// <summary>
        /// 곁들일 거리 목록의 이름 (run.py 의 flavor_key 와 같다). 탭·손님 관람은 그 선택지, 관리하기와 선명한 안부는 clear,
        /// 흐려진 안부는 faded. 지난 대화 꺼내기는 그 기억 하나에 집중하도록 싣지 않는다(null). 끌려갈 때는 대사가 없어 거리도 없다.
        /// </summary>
        // 2026-11-17 21:09 시험: "떠올린 것: 구름 무늬" 줄을 읽은 모델이 상황과 상관없는 거리로 말했다("이제 구름 무늬처럼 부드럽게 도윤 안부에 답해 줄게", "이제 구름 무늬를 떠올리니, 오랜만에…").
        // 다양성은 첫 낱말이 맡으므로 곁들일 거리 줄은 싣지 않는다 (되돌리려면 true). run.py 의 FLAVORS_ENABLED 와 같다
        public const bool FlavorsEnabled = false;

        public static string FlavorKey(ReactionRequest request)
        {
            if (!FlavorsEnabled)
            {
                return null;
            }
            // 탭 인사·손님 관람에는 곁들일 거리를 싣지 않는다 (2026-11-14 시험: "반가워서 내 말 그림 줬어"처럼 거리를 일어난 일로 읽어 엉뚱한 말을 했다).
            // 이 둘의 다양성은 첫 낱말(Starter)이 맡는다
            return StarterKey(request) == "tap" || StarterKey(request) == "visit" ? null : StarterKey(request);
        }

        // 첫 낱말 목록의 이름: tap · visit · faded · clear. 지난 대화 꺼내기·끌어당기기는 null
        private static string StarterKey(ReactionRequest request)
        {
            switch (request.Input)
            {
                case NpcInputs.Tap: return "tap";
                case NpcInputs.Visit: return "visit";
                case NpcInputs.Care: return "clear";
                case NpcInputs.Name: return NpcNaming.IsNaming(request) ? "name" : null;
                case NpcInputs.AskStatus:
                    if (request.Candidates == null || !request.Candidates.Any(c => c != null && c.ActionId == NpcActions.AnswerStatus))
                    {
                        return null;
                    }
                    return NpcClarity.NeedsCare(request.FindFact(NpcFactKeys.Clarity)) ? "faded" : "clear";
                default: return null;
            }
        }

        /// <summary>사용자 메시지에 싣는 곁들일 거리 한 줄. 예: "떠올린 것: 구름 무늬 (어울릴 때만 …)".</summary>
        public static string FlavorLine(string flavor)
        {
            return FlavorLabel + ": " + flavor + " " + FlavorHint;
        }

        // 이번 요청의 곁들일 거리. Variation 번째 것을 돌려 가며 쓴다 (목록 길이로 나눈 나머지). 없으면 null
        private static string Flavor(Persona p, ReactionRequest request)
        {
            if (AskVariant(request) == "days")
            {
                return null; // 며칠 전만 말하는 요청에 '흐려진 몸'류 거리를 실으면 상태를 섞어 말한다
            }
            List<string> items = p.flavors != null ? p.flavors.For(FlavorKey(request)) : null;
            if (items == null || items.Count == 0)
            {
                return null;
            }
            int index = ((request.Variation % items.Count) + items.Count) % items.Count;
            return items[index];
        }

        private static string PersonaField(Persona p, string key)
        {
            switch (key)
            {
                case "values": return p.values;
                case "onCare": return p.onCare;
                default: return null;
            }
        }

        // 탭 상황 문장의 시간대("주인이 아침에 찾아와 너를 불렀다")는 세 번에 한 번(Variation 0·3·6…)만 싣는다. 늘 싣자 탭 인사 12건 중 9건이 "오늘 아침부터 …"로 시작했고
        // ("오늘 아침부터 왜 부르는지 궁금하네", "반가워, 오늘 아침부터 부르시니 정말 반가워" — 2026-11-16 시험 S01·S22~S24) 반복·어색한 말의 가장 큰 원인이었다. run.py 의 event_text 와 같다
        private static readonly Regex TapTime = new Regex("(?:새벽|아침|오전|낮|저녁|밤)에 (?=찾아왔다)", RegexOptions.CultureInvariant); // 2026-11-27: 상황 문장에서 '너를 보러'를 뺐다

        private static readonly Regex AskSentence = new Regex("주인에게 [^.]*달라고 부탁한다\\.", RegexOptions.CultureInvariant);

        // 흐려진 안부의 '이미 한 말'(2026-11-17 21:45 시험 뒤): 사실 문장은 서버 값으로 코드가 만들어 대사 앞에 두고, 모델은 이어서 부탁하는 한 문장만 쓴다.
        // 사실을 모델에 맡기자 "마지막 관리가 16일 전이라서, 이제는 스스로를 닦아야 해"처럼 없는 설정을 지어냈다. 요청마다 번갈아(Variation 짝수 = 상태, 홀수 = N일 전) 한 사실만 말한다.
        // run.py 의 ask_prefix 와 같다
        public const int AskLineChars = 12;

        public static string LinePrefix(ReactionRequest request)
        {
            string variant = AskVariant(request);
            if (variant == null)
            {
                return null;
            }
            int pick = ((request.Variation / 2) % 2 + 2) % 2;
            if (variant == "days")
            {
                string n = request.FindFact(NpcFactKeys.LastCareDaysAgo);
                return pick == 0 ? "마지막 관리가 " + n + "일 전이었어." : "관리받은 지 " + n + "일이 지났어.";
            }
            if (PartlyRestoredAsk(request))
            {
                return pick == 0 ? "아직 몸이 좀 흐려." : "아직 다 맑아지지 않았어.";
            }
            bool resealed = NpcClarity.IsResealed(request.FindFact(NpcFactKeys.Clarity));
            return resealed ? (pick == 0 ? "몸이 흐려지다 못해 봉인됐어." : "다시 봉인될 만큼 흐려졌어.") : (pick == 0 ? "몸이 흐려졌어." : "몸이 많이 흐려졌어.");
        }

        /// <summary>
        /// 재봉인에서 한 칸 올라 흐려짐이 된 정령의 안부인지 (사실 칸이 흐려짐이고 마지막 관리가 3일 안). NpcContextBuilder.PartlyRestored 와 같다.
        /// 방금 관리받았으므로 "몸이 흐려졌어"(나빠졌다)·"마지막 관리가 0일 전이었어"가 아니라 아직 덜 나았다고 말한다. run.py 의 partly_restored_ask 와 같다.
        /// 문맥 조립은 지난 시간으로 정해(23시 → 사흘 뒤 0시 1분은 날짜로 3일) 날 수 사실만으로는 모자라므로, 상황 문장에 덜 나은 흐려짐 문장
        /// (NpcContextBuilder.PartlyRestoredSituation)이 있어도 덜 나은 흐려짐으로 본다 (CodeRabbit 리뷰).
        /// </summary>
        public static bool PartlyRestoredAsk(ReactionRequest request)
        {
            if (!NpcLineChecks.NeedsAsk(request) || !NpcClarity.IsFaded(request.FindFact(NpcFactKeys.Clarity)))
            {
                return false;
            }
            if (request.Situation != null && request.Situation.Contains(NpcContextBuilder.PartlyRestoredSituation))
            {
                return true;
            }
            int days;
            return int.TryParse(request.FindFact(NpcFactKeys.LastCareDaysAgo), out days) && days >= 0 && days < NpcContextBuilder.LongGapDays;
        }

        /// <summary>이 요청이 쓸 수 있는 '이미 한 말'(코드가 정한 앞 문장) 전부. 최근 대사에서 앞 문장을 떼어 부탁 부분끼리 견줄 때 쓴다. 흐려진 안부가 아니면 빈 목록.</summary>
        public static List<string> AskPrefixes(ReactionRequest request)
        {
            var list = new List<string>();
            if (!NpcLineChecks.NeedsAsk(request))
            {
                return list;
            }
            string n = request.FindFact(NpcFactKeys.LastCareDaysAgo);
            if (n != null)
            {
                list.Add("마지막 관리가 " + n + "일 전이었어.");
                list.Add("관리받은 지 " + n + "일이 지났어.");
            }
            list.Add("몸이 흐려졌어.");
            list.Add("몸이 많이 흐려졌어.");
            list.Add("몸이 흐려지다 못해 봉인됐어.");
            list.Add("다시 봉인될 만큼 흐려졌어.");
            list.Add("아직 몸이 좀 흐려.");
            list.Add("아직 다 맑아지지 않았어.");
            return list;
        }

        // 흐려진 안부의 '이미 한 말' 꼴 전부 — 날 수는 어느 값이든(다른 날 띄운 최근 대사), 칸('{날수}')이어도 맞는다. LinePrefix·AskPrefixes 와 같은 문장이다
        private static readonly Regex AnyAskPrefix = new Regex(
                "^(?:마지막 관리가 (?:[0-9]+|\\{날수\\})일 전이었어\\.|관리받은 지 (?:[0-9]+|\\{날수\\})일이 지났어\\.|몸이 흐려졌어\\.|몸이 많이 흐려졌어\\.|몸이 흐려지다 못해 봉인됐어\\.|다시 봉인될 만큼 흐려졌어\\."
                + "|아직 몸이 좀 흐려\\.|아직 다 맑아지지 않았어\\.)\\s*",
                RegexOptions.CultureInvariant);

        /// <summary>
        /// 대사 앞의 '이미 한 말'(흐려진 안부의 상태·며칠 전 문장)을 날 수와 상관없이 뗀다. 없으면 그대로. 요청 관리자가 첫 낱말을 고를 때
        /// 최근 대사의 부탁 말머리("몸이 흐려졌어. 살살 닦아 줄래?"의 '살살')를 보려고 쓴다.
        /// </summary>
        public static string StripAnyAskPrefix(string line)
        {
            return string.IsNullOrEmpty(line) ? line : AnyAskPrefix.Replace(line, "", 1);
        }

        private static readonly Regex AskDays = new Regex("(?:[0-9]+|\\{날수\\})일", RegexOptions.CultureInvariant);

        /// <summary>
        /// 흐려진 안부 대사의 '이미 한 말'(코드가 붙인 앞 문장)의 꼴과 뒤의 부탁 부분. 날 수는 '{날수}일'로 바꿔 꼴을 견준다 (9일 전·12일 전은 같은 꼴).
        /// 앞 문장이 없으면 null 이고 rest 는 대사 그대로.
        /// </summary>
        public static string AskPrefixShape(string line, out string rest)
        {
            rest = line;
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            Match match = AnyAskPrefix.Match(line);
            if (!match.Success)
            {
                return null;
            }
            rest = line.Substring(match.Length);
            return AskDays.Replace(match.Value.Trim(), "{날수}일");
        }

        /// <summary>
        /// 두 대사가 같은 대사인지 (NpcLineChecks.Similar 의 이유 글, 아니면 null). 흐려진 안부 대사는 <b>앞 문장까지 포함한 전체 대사</b>로 본다:
        /// 앞 문장의 꼴이 같으면 부탁 부분끼리 견주고(앞 문장은 코드가 쓴 같은 글이라, 전체로 견주면 앞부분만 같아도 '시작이 같음'으로 걸린다),
        /// 꼴이 다르거나 한쪽에만 있으면 전체 대사끼리 견준다 — "몸이 흐려졌어. 살살 닦아 줄래?"와 "마지막 관리가 9일 전이었어. 살살 닦아 줄래?"는 다른 대사다.
        /// <para>2026-11-24 기기 시험: 부탁 부분만 견주자 첫 낱말 다섯 × '닦아/깨워 줄래' 정도라 최근 대사 10개에 금방 다 걸려, 재봉인 안부(S12)가 다섯 판 모두
        /// 반복 2~4에서 '반복'으로 실패했다. 그렇다고 모델을 건너뛰고 기본 대사로 가면 그 상황의 기본 대사가 둘뿐이라 같은 대사가 더 잦아진다.
        /// 흐려진 안부가 아닌 대사는 Similar 와 같다.</para>
        /// </summary>
        public static string SimilarLine(string a, string b)
        {
            string restA;
            string restB;
            string shapeA = AskPrefixShape(a, out restA);
            string shapeB = AskPrefixShape(b, out restB);
            return shapeA != null && shapeA == shapeB ? NpcLineChecks.Similar(restA, restB) : NpcLineChecks.Similar(a, b);
        }

        /// <summary>최근 대사 중 같은 대사(SimilarLine)가 있으면 (그 대사, 이유), 없으면 null. NpcLineChecks.FindSimilar 에 흐려진 안부의 앞 문장 처리를 더한 것.</summary>
        public static KeyValuePair<string, string>? FindRepeat(string line, IEnumerable<string> recent)
        {
            if (recent == null)
            {
                return null;
            }
            foreach (string other in recent)
            {
                string why = SimilarLine(line, other);
                if (why != null)
                {
                    return new KeyValuePair<string, string>(other, why);
                }
            }
            return null;
        }

        /// <summary>곁들일 거리 번호를 variation 으로 두었을 때의 '이미 한 말' (request 는 그대로 둔다). 흐려진 안부가 아니면 null.</summary>
        public static string LinePrefixAt(ReactionRequest request, int variation)
        {
            int saved = request.Variation;
            try
            {
                request.Variation = variation;
                return LinePrefix(request);
            }
            finally
            {
                request.Variation = saved;
            }
        }

        /// <summary>대사 앞의 '이미 한 말'을 뗀다. 없으면 그대로.</summary>
        public static string StripAskPrefix(string line, List<string> prefixes)
        {
            if (!string.IsNullOrEmpty(line) && prefixes != null)
            {
                foreach (string prefix in prefixes)
                {
                    if (line.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        return line.Substring(prefix.Length).Trim();
                    }
                }
            }
            return line;
        }

        /// <summary>흐려진 안부의 '할 일' 줄. 재봉인은 깨워 달라고, 흐려짐은 닦아 달라고 이어 부탁한다. 흐려진 안부가 아니면 null.</summary>
        public static string AskTask(ReactionRequest request)
        {
            return AskTask(request, DefaultDelivered);
        }

        /// <param name="delivered">띄울 수 있는 대사 길이 (AskExample).</param>
        public static string AskTask(ReactionRequest request, int delivered)
        {
            if (AskVariant(request) == null)
            {
                return null;
            }
            // 2026-12-04 시험: "이어서 깨워 달라고 부탁하는 말을 한다"(남의 말을 옮기는 꼴)를 읽은 모델이 그 줄을 그대로 옮겼다("깨워 달라고 부탁해.", "시간 되면 깨워 달라고 부탁하는 말을 한다").
            // 부탁을 받는 쪽으로 읽고 "닦아줄게"·"닦아드릴게요"처럼 거꾸로 말하기도 했다. 흐려진 안부 20건 중 19건이 출력 검사(IsCleanAsk)를 못 넘어 코드가 부탁을 채웠다.
            // 상대에게 직접 하는 말의 꼴을 보여 준다. 한 꼴만 보이면 모든 부탁이 그 끝말이어서, 요청 번호로 끝말을 돌린다(첫 낱말과 같은 번호). 꼴은 모두 IsCleanAsk 가 받는다. run.py 의 ask_task 와 같다
            return "첫 낱말에 이어, '" + AskExample(request, delivered) + "'처럼 직접 부탁한다"; // 2026-12-04: '상대에게'를 뺐다 — 모델은 상대를 가리키는 3인칭 구절을 옮긴다 (NpcLineChecks.ModelView 와 같은 까닭)
        }

        /// <summary>할 일 줄이 보여 주는 부탁 꼴 ('닦아 줄래?'). 끝말은 요청 번호로 돌린다. run.py 의 ask_example 과 같다.</summary>
        public static string AskExample(ReactionRequest request)
        {
            return AskExample(request, DefaultDelivered);
        }

        /// <summary>
        /// 첫 낱말을 붙인 꼴이 앞 문장 뒤 남은 자리(AskRoom)를 넘으면 다음 끝말로 넘어가 드는 첫 것을 쓴다 — 예시를 따라 쓴 부탁이 앞 문장 뒤에서 잘려
        /// 사실 문장만 남으면 부탁 없음으로 거르고 다시 만들었다 (CodeRabbit 리뷰). 어느 것도 안 들면 가장 짧은 끝말을 쓴다. run.py 의 ask_example 과 같다.
        /// </summary>
        public static string AskExample(ReactionRequest request, int delivered)
        {
            string verb = NpcClarity.IsResealed(request.FindFact(NpcFactKeys.Clarity)) ? "깨워" : PartlyRestoredAsk(request) ? "마저 닦아" : "닦아";
            int start = (((request.Variation + request.RelicId) % AskTaskEndings.Length) + AskTaskEndings.Length) % AskTaskEndings.Length;
            int? room = AskRoom(request, delivered);
            string starter = Starter(request);
            int lead = string.IsNullOrEmpty(starter) ? 0 : starter.Length + 1;
            string shortest = AskTaskEndings[0];
            for (int k = 0; k < AskTaskEndings.Length; k++)
            {
                string ending = AskTaskEndings[(start + k) % AskTaskEndings.Length];
                if (room == null || lead + verb.Length + 1 + ending.Length <= room.Value)
                {
                    return verb + " " + ending;
                }
            }
            foreach (string ending in AskTaskEndings)
            {
                shortest = ending.Length < shortest.Length ? ending : shortest;
            }
            return verb + " " + shortest;
        }

        /// <summary>
        /// 흐려진 안부에서 모델의 부탁 문장이 쓸 수 있는 글자 수: 띄울 수 있는 길이(delivered)에서 코드가 붙이는 앞 문장과 이음 띄어쓰기를 뺀 것.
        /// 흐려진 안부가 아니면 null. run.py 의 ask_room 과 같다.
        /// </summary>
        public static int? AskRoom(ReactionRequest request, int delivered)
        {
            string prefix = LinePrefix(request);
            return prefix == null ? (int?)null : delivered - prefix.Length - 1;
        }

        /// <summary>흐려진 안부의 '할 일' 줄에 보여 주는 부탁 끝말. run.py 의 ASK_TASK_ENDINGS 와 같다.</summary>
        public static readonly string[] AskTaskEndings = { "줄래?", "줘.", "주면 좋겠어.", "줄 수 있어?" };

        /// <summary>
        /// 최근 관리를 떠올리는 안부(선명하고 마지막 관리가 RecentCareDays 일 안, S04)의 '할 일' 줄. 그 밖의 요청은 null (행동의 뜻을 쓴다). run.py 의 recent_care_task 와 같다.
        /// <para>2026-11-26 기기 시험(ver8): 행동의 뜻 "상황에 적힌 내 이야기를 한 문장으로 말한다"만 주자 무엇을 말할지 몰라 "나는 훨씬 더 조심스럽게 다가가야 할 것 같아…"처럼
        /// 목적 없는 말을 했고, 안부 장면 가운데 실패가 가장 많았다(16번 중 5번 기본 대사). 말할 거리 둘(닦아 준 일 덕분에 지금 내 몸이 선명함 · 그래서 고마움)을 정해 준다.
        /// 며칠 전은 상황 문장에 있어 여기서 또 말하게 하지 않는다 — 16자에 날·상태·고마움을 다 넣으려다 길어진다</para>
        /// </summary>
        public static string RecentCareTask(ReactionRequest request)
        {
            if (request.Candidates == null || request.Candidates.Count != 1 || request.Candidates[0] == null
                    || request.Candidates[0].ActionId != NpcActions.AnswerStatus || NpcLineChecks.NeedsAsk(request))
            {
                return null;
            }
            // '내 몸이 선명하다'고 말하게 하므로 선명하다고 적힌 요청만 (선명도를 모르면 지어내지 않게 행동의 뜻을 쓴다)
            if (NpcClarity.Normalize(request.FindFact(NpcFactKeys.Clarity)) != NpcClarity.Clear)
            {
                return null;
            }
            int days;
            if (!int.TryParse(request.FindFact(NpcFactKeys.LastCareDaysAgo), out days) || days < 0 || days > RuleBasedReactionGenerator.RecentCareDays)
            {
                return null;
            }
            // 2026-11-27: 예전 문장("…선명하다고 말하며 고마워하는…")의 '~다고'를 모델이 그대로 옮겼다("정말 덕분에 지금 내 몸이 선명하다고 해, 고마워.",
            // "덕분에 지금 내 몸이 선명하다고 전해줘서 정말 고마워." — ver9 기기·PC 시험 S04 #3). 작은 모델은 할 일 문장을 옮겨 쓰므로, 옮겨 써도 그대로 말이 되는 꼴로 적는다
            // 2026-12-04: 말할 꼴 둘('닦아 줘서 고마워'·'몸이 선명해졌어')을 보였더니 그 말을 그대로 옮겨 같은 대사가 되풀이됐다(S04 4건 중 3건 반복으로 다시 만듦, S32 기본 대사).
            // 이 문장으로 되돌리고, 옮겨 쓴 '선명해져 고마워'는 말투 다듬기(NpcLineChecks.FixLineFlow)가 '선명해졌어, 고마워'로 나눈다
            return "닦아 줘서 내 몸이 선명해져 고마운 마음을 한 문장으로 말한다";
        }

        // 모델이 부탁을 빼먹거나 사실을 또 말하면 코드가 부탁 문장을 채운다 (2026-11-17 22:07 시험). run.py 의 ASK_FALLBACKS·ask_fallback 과 같다
        private static readonly string[] AskFallbacks = { "살살 {v} 줄래?", "시간 되면 {v} 줄래?", "조심조심 {v} 줘.", "괜찮으면 {v} 줄래?", "이왕이면 {v} 줘." };

        /// <summary>
        /// 코드의 부탁 문장(AskFallback 의 꼴들) 중, 앞 문장(linePrefix)을 붙인 전체 대사가 최근 대사와 겹치지 않고 maxLength 안에 드는 첫 것 (요청 번호에서부터 돌린다).
        /// 다 겹치거나 길면 null. 출력 검사가 흐려진 안부의 반복을 기본 대사로 넘기지 않고 이것으로 바꾼다 — 바꾼 대사도 출력 검사의 길이 제한을 지키게 maxLength 를 넘긴다.
        /// run.py 의 ask_fallback_avoiding 과 같다.
        /// </summary>
        public static string AskFallbackAvoiding(ReactionRequest request, string linePrefix, IEnumerable<string> recent, int maxLength)
        {
            List<string> candidates = AskFallbackCandidates(request, linePrefix, recent, maxLength);
            return candidates.Count > 0 ? candidates[0] : null;
        }

        /// <summary>
        /// AskFallbackAvoiding 이 고를 수 있는 부탁 문장 전부 (고르는 차례대로). 출력 검사는 이것을 차례로 모든 검사에 넣어 보고 통과한 첫 것을 쓴다.
        /// run.py 의 ask_fallback_candidates 와 같다.
        /// </summary>
        public static List<string> AskFallbackCandidates(ReactionRequest request, string linePrefix, IEnumerable<string> recent, int maxLength)
        {
            var candidates = new List<string>();
            string verb = NpcClarity.IsResealed(request.FindFact(NpcFactKeys.Clarity)) ? "깨워" : "닦아";
            int n = AskFallbacks.Length;
            int start = (((request.Variation + request.RelicId) % n) + n) % n;
            for (int k = 0; k < n; k++)
            {
                string ask = AskFallbacks[(start + k) % n].Replace("{v}", verb);
                string full = linePrefix + " " + ask;
                if (full.Length <= maxLength && !FindRepeat(full, recent).HasValue)
                {
                    candidates.Add(ask);
                }
            }
            return candidates;
        }

        public static string AskFallback(ReactionRequest request)
        {
            string verb = NpcClarity.IsResealed(request.FindFact(NpcFactKeys.Clarity)) ? "깨워" : "닦아";
            int n = AskFallbacks.Length;
            return AskFallbacks[(((request.Variation + request.RelicId) % n) + n) % n].Replace("{v}", verb);
        }

        public static string EventText(ReactionRequest request)
        {
            string situation = request.Situation ?? "";
            if (request.Input == NpcInputs.Tap && ((request.Variation % 3) + 3) % 3 != 0)
            {
                return TapTime.Replace(situation, "");
            }
            if (AskVariant(request) != null)
            {
                return "주인이 찾아왔다."; // '너를 보러'는 뺐다 (2026-11-27, 탭 상황 문장과 같다). (22:07 시험: "안부를 물었다"를 읽은 모델이 "혹시 안부를 물어봐줘?"로 되받았다) 사실은 '이미 한 말'(LinePrefix)로 코드가 말한다 — 상황 문장에 두면 모델이 사실을 다시 풀어 쓴다
            }
            return situation;
        }

        /// <summary>
        /// 흐려진 안부 요청이 말할 사실: "state"(몸이 흐려졌다) · "days"(마지막 관리가 N일 전). 흐려진 안부가 아니면 null.
        /// "마지막 관리가 9일 전이었어. 닦아 줄래?"에 "흐려져서"까지 넣으면 어색해져서(2026-11-17 20:39 시험 뒤) 요청마다 번갈아(Variation 짝수 = 상태, 홀수 = 며칠 전) 한 사실만 프롬프트에 싣는다.
        /// 마지막 관리 사실이 없으면 늘 상태. run.py 의 ask_variant 와 같다.
        /// </summary>
        public static string AskVariant(ReactionRequest request)
        {
            if (!NpcLineChecks.NeedsAsk(request))
            {
                return null;
            }
            // 한 칸 올라 흐려짐이 된 정령은 며칠 전 문장을 쓰지 않는다 — "마지막 관리가 0일 전이었어"·"관리받은 지 2일이 지났어"는 방치된 것처럼 들린다
            return ((request.Variation % 2) + 2) % 2 == 1 && request.FindFact(NpcFactKeys.LastCareDaysAgo) != null && !PartlyRestoredAsk(request) ? "days" : "state";
        }

        // 지난 대화 안부의 상황 문장 "너는 3일 전 … 자랑했던 일이 떠올랐다."는 '기억' 줄과 같은 일을 도깨비 속을 풀어 쓴 설명문으로 한 번 더 적는다. 2026-12-04 15:29 시험 S14:
        // 모델이 그 설명문을 말로 옮겨("너는 3일 전 … 떠올랐어") '너는'이 호칭으로 바뀐 "도윤은 3일 전 … 떠올랐어"가 됐고, 4건 8번 시도가 모두 상황 옮기기로 걸렸다.
        // 기억 줄을 싣는 프롬프트에서는 이 문장을 뺀다. 요청의 상황 문장(캐시 열쇠·상황 옮기기 검사)은 그대로다. run.py 의 drop_recall_sentence 와 같다
        private static readonly Regex RecallSentence = new Regex(" ?너는 [^.:]*일이 떠올랐다(?:: [^.]*)?\\.", RegexOptions.CultureInvariant);

        // 오랜만의 관리 상황 "오랜만에 관리해 주었다."는 '마지막 관리(며칠 전)' 사실 줄과 같은 것을 그대로 말이 되는 마디로 한 번 더 적는다. 2026-12-04 15:29 시험 S09:
        // 모델이 그 마디로 대사를 시작해("오랜만에 관리해 줘서 정말 고마워.") 첫 낱말을 버렸고, 네 번 모두 같아 세 번이 기본 대사가 됐다. 사실 줄을 싣는 프롬프트에서는 뺀다.
        // run.py 의 drop_long_gap 과 같다
        private static readonly Regex LongGap = new Regex("(?<![가-힣])오랜만에 (?=관리해 주었다)", RegexOptions.CultureInvariant);

        public static string DropLongGap(string text)
        {
            return LongGap.Replace(text ?? "", "");
        }

        public static string DropRecallSentence(string text)
        {
            string dropped = RecallSentence.Replace(text ?? "", "").Trim();
            return dropped.Length > 0 ? dropped : text;
        }

        private IEnumerable<string> SituationLines(ReactionRequest request)
        {
            // '고른 선택지' 줄은 상황 문장과 겹치고, Mi:dm 이 '탭'을 'tap' 으로 옮겨 행동 칸에 적어서 싣지 않는다
            string call = request.Mode == InteractionMode.Owner ? request.AddressName : null;
            string situation = NpcLineChecks.ModelView(EventText(request), call);
            if (request.Memory != null && request.Memory.Count > 0)
            {
                situation = DropRecallSentence(situation);
            }
            string variant = AskVariant(request);
            List<Fact> facts = (request.Facts ?? new List<Fact>())
                    .Where(f => f != null && !HiddenFactKeys.Contains(f.Key ?? "")
                            && !(variant != null && (f.Key == NpcFactKeys.LastCareDaysAgo || f.Key == NpcFactKeys.Clarity))) // 상황 문장에 이미 있어 둘 다 뺀다 (읽는 토큰 감소)
                    .ToList();
            if (facts.Any(f => f.Key == NpcFactKeys.LastCareDaysAgo))
            {
                situation = DropLongGap(situation);
            }
            var lines = new List<string> { "상황: " + situation };
            string prefix = LinePrefix(request);
            if (prefix != null)
            {
                lines.Add("이미 한 말: " + prefix);
            }

            if (facts.Count > 0)
            {
                lines.Add("알고 있는 것:");
                foreach (Fact fact in facts)
                {
                    // 선명도는 한글 값으로 싣는다 — 요청을 직접 만들며 서버 값(FADED)을 넣어도 작은 모델이 뜻을 놓치지 않게 (NpcClarity)
                    string value = fact.Key == NpcFactKeys.Clarity ? NpcClarity.Normalize(fact.Value) : fact.Value;
                    lines.Add("- " + Label(FactLabels, fact.Key) + ": " + (value ?? ""));
                }
            }

            if (request.Memory != null && request.Memory.Count > 0)
            {
                lines.Add("기억:");
                foreach (MemoryEntry memory in request.Memory)
                {
                    string when = memory.DaysAgo == 0 ? "오늘" : memory.DaysAgo + "일 전";
                    // 대사 원문이 아니라 요약을 싣는다. 원문을 주면 작은 모델이 그대로 다시 읊는다
                    string what = !string.IsNullOrEmpty(memory.Summary) ? memory.Summary : Meaning(memory.ActionId);
                    lines.Add("- " + when + ": " + NpcLineChecks.ModelView(what, call));
                }
            }
            return lines;
        }

        // 'player(주인)'처럼 붙여 쓰면 형식 제약이 없을 때 그 모양 그대로 대상 칸에 적는다. ID와 뜻을 따로 보여 준다.
        // 어느 칸에 무엇을 적을지는 형식 제약이 없을 때만 말한다
        // shape: 0 = line 만, 1 = action+line, 2 = 전부(대상 칸·'대상 ID 뜻' 줄 포함)
        private string CandidatesBlock(ReactionRequest request, List<string> targetIds, int shape, int delivered)
        {
            if (shape == 0)
            {
                // 행동이 하나뿐이면 고를 것이 없다 — 후보 목록 대신 할 일 한 줄 (행동 ID 도 대상 줄도 싣지 않는다)
                return "할 일: " + (AskTask(request, delivered) ?? RecentCareTask(request) ?? NpcNaming.Task(request) ?? TaskMeaning(request));
            }
            string head = shape == 2 ? (options.DescribeFormat ? CandidatesHeadFree : CandidatesHead) : (options.DescribeFormat ? CandidatesHeadAction : CandidatesHead);
            var lines = new List<string> { head };
            foreach (ActionCandidate candidate in request.Candidates)
            {
                string targets = string.Join(", ", (candidate.TargetIds ?? new List<string>()).ToArray());
                lines.Add("- " + candidate.ActionId + ": " + Meaning(candidate.ActionId) + (shape == 2 ? " / 대상: " + targets : ""));
            }
            if (shape == 2)
            {
                lines.Add("대상 ID 뜻: " + string.Join(", ", targetIds.Select(t => t + " = " + TargetLabel(t, request.Mode)).ToArray()));
            }
            return string.Join("\n", lines.ToArray());
        }

        /// <summary>이 글자 수 이하면 대사 줄에 "(짧아도 된다)"를 적지 않는다. run.py 의 SHORT_LINE_CHARS 와 같다.</summary>
        public const int ShortLineChars = 15;

        // 대사 줄. 작은 모델은 글자 수를 잘 못 세서, 문장 수를 같이 주면 길이를 더 잘 지킨다 (MaxSentences)
        private string LineRule(ReactionRequest request, Persona persona, int delivered)
        {
            int chars;
            if (request.Input == null || !options.LineChars.TryGetValue(request.Input, out chars))
            {
                chars = options.DefaultLineChars;
            }
            int sentences;
            if (request.Input == null || !options.MaxSentences.TryGetValue(request.Input, out sentences))
            {
                sentences = options.DefaultMaxSentences;
            }
            // 글자 수만 적으면 그 길이를 채우려고 말을 덧붙여서, 짧아도 된다고 함께 적는다. 다만 15자 이하(탭 인사·손님 관람)에는 적지 않는다 —
            // "짧게 말한다"·"(짧아도 된다)"를 읽은 모델이 첫 낱말만 대사로 냈다("기다렸어", "왔구나", "와, 도윤!" — 2026-11-17 시험 S01·S22~S24 에서 인사말뿐·반복으로 거르고 다시 만들었다)
            bool ask = NpcLineChecks.NeedsAsk(request);
            if (ask)
            {
                chars = Math.Min(chars, AskLineChars); // 모델은 이어지는 부탁 한 문장만 쓴다
                // 할 일 줄이 보여 주는 부탁 꼴(첫 낱말 + 예시)이 적은 글자 수보다 길면 그 길이까지 적는다 — "시간 되면 닦아 줄 수 있어?"(16자)를 보이며
                // "12자 이내"라고 해 예시와 제한이 어긋났다 (CodeRabbit 리뷰). 길이 검사는 출력 검사의 제한으로 하므로 바뀌지 않는다. run.py 의 line_rule 과 같다
                // 다만 코드가 붙이는 앞 문장 뒤에 남은 자리(AskRoom)를 넘게 적지 않는다 — 넘친 부탁은 잘려 사실 문장만 남는다 (CodeRabbit 리뷰). 예시는 그 자리에 드는 것을 고른다
                int? room = AskRoom(request, delivered);
                if (AskVariant(request) != null && room != null)
                {
                    string starter = Starter(request);
                    chars = Math.Min(Math.Max(chars, (string.IsNullOrEmpty(starter) ? "" : starter + " ").Length + AskExample(request, delivered).Length), room.Value);
                }
            }
            // 부탁 문장에는 "(짧아도 된다)"를 적지 않는다 (예전처럼 — 위에서 15자를 넘어도)
            string rule = "대사: 한국어 반말, " + chars + "자 이내" + (sentences > 0 ? ", " + sentences + "문장 이내" : "") + (ask || chars <= ShortLineChars ? "" : "(짧아도 된다)");
            // 첫 낱말을 줄 바로 옆에서 다시 말해 준다: 시스템 규칙과 '첫 낱말' 줄만으로는 모델이 따르지 않아 감사가 "관리해 줘서 고마워"로 거듭 같았다(S07·S09·S13·S25 반복)
            // 15자 이하(탭 인사·손님 관람)는 첫 낱말에서 멈추지 않게 "이어 말한다"고 적는다 ("기다렸어"·"안녕"만 낸 대사가 인사말뿐으로 걸렸다). "마음을 전하는 한 문장"은
            // "반가워서 불렀어"·"반가워서 뛰어나왔어"처럼 '반가워서 ~'로 잇게 해서 뺐다 (2026-11-17 19:43 시험 S22)
            if (Starter(request) != null)
            {
                // 2026-12-04: 짧은 인사에 붙이던 ", 첫 낱말로 시작해 반가운 마음을 말한다"는 까닭 없는 감정이라 '오랜만'을 지어내게 했다 (11-17 저녁 이 줄이 들어간 뒤 탭 인사 원본의
                // '오랜만' 20건 중 0~1 → 12~17건). 이을 방향은 할 일이 까닭과 함께 준다("보러 와 줘서 반가운 마음을"). run.py 의 line_rule 과 같다
                rule += NpcLineChecks.NeedsAsk(request) ? ", 첫 낱말로 시작" : ", 첫 낱말로 시작하는 한 문장";
            }
            // 흐려진 안부 9건 중 4건이 닦아 달라는 부탁을 빼먹었다(MissingAsk). 끝을 "닦아 줘"로 맺게 했더니 토막 난 말("깨워줘 닦아 줘")이, "'닦아 줄래?'로 부탁한다"로 했더니 모든 대사가
            // "…닦아 줄래?"로 끝나 같아 보였다(2026-11-17 18:21·19:43 시험). 끝말을 정해 주지 않고 바라는 마음만 말하게 한다 — 닦아 달라는 말이 들어가기만 하면 출력 검사(HasAsk)가 통과시킨다
            if (NpcLineChecks.NeedsAsk(request))
            {
                // "며칠 전"이라고 적었더니 모델이 그 낱말을 그대로 옮겼다("마지막 관리가 며칠 전이라"). 서버가 주는 값 N 으로 채워 적는다
                rule += ", 부탁 한 문장";
            }
            // 말투 다짐 줄(speechReminder)은 공통 규칙 RuleSpeech 과 겹쳐 뺐다 (2026-11-13)
            if (request.Memory != null && request.Memory.Count > 0)
            {
                rule += ". " + RuleNoRepeat;
            }
            return rule;
        }

        // '할 일' 한 줄에 싣는 뜻. 뜻이 여럿(meanings)인 행동(인사 셋)은 첫 낱말처럼 (번호 + 유물 번호)로 돌려 쓴다 — 뜻이 하나면 모델이 그 말을 그대로 옮겨
        // 장면마다 같은 대사가 됐다 (2026-12-04 15:29 시험: 단골 20건 중 19건 '또 와 줘서…', S25 반복으로 기본 대사 2건). run.py 의 task_meaning 과 같다
        public string TaskMeaning(ReactionRequest request)
        {
            string actionId = request.Candidates[0].ActionId;
            ActionDefinition action = actions.Find(actionId);
            if (action == null || action.meanings == null || action.meanings.Count == 0)
            {
                return Meaning(actionId);
            }
            int count = action.meanings.Count;
            return action.meanings[(((request.Variation + request.RelicId) % count) + count) % count];
        }

        private string Meaning(string actionId)
        {
            ActionDefinition action = actions.Find(actionId);
            return action != null ? action.meaning : actionId;
        }

        private string TargetLabel(string targetId, InteractionMode mode)
        {
            if (targetId == NpcTargets.Player)
            {
                return mode == InteractionMode.Owner ? "주인" : "친구";
            }
            if (targetId == NpcTargets.None)
            {
                return "대상 없음";
            }
            return Label(options.TargetLabels, targetId);
        }

        private static string Label(Dictionary<string, string> labels, string key)
        {
            string label;
            return key != null && labels.TryGetValue(key, out label) ? label : key;
        }

        private static List<string> Distinct(IEnumerable<string> values)
        {
            var result = new List<string>();
            foreach (string value in values)
            {
                if (!result.Contains(value))
                {
                    result.Add(value);
                }
            }
            return result;
        }

        // shape: 0 = line 만, 1 = action+line, 2 = 전부 (run.py 의 schema_for_shape 와 같다)
        private static string Schema(List<string> actionIds, List<string> targetIds, int shape)
        {
            if (shape == 0)
            {
                return "{\"type\":\"object\",\"properties\":{\"line\":{\"type\":\"string\"}},\"required\":[\"line\"]}";
            }
            if (shape == 1)
            {
                return "{\"type\":\"object\",\"properties\":{"
                       + "\"action\":{\"type\":\"string\",\"enum\":" + JsonArray(actionIds) + "},"
                       + "\"line\":{\"type\":\"string\"}},"
                       + "\"required\":[\"action\",\"line\"]}";
            }
            return "{\"type\":\"object\",\"properties\":{"
                   + "\"action\":{\"type\":\"string\",\"enum\":" + JsonArray(actionIds) + "},"
                   + "\"target\":{\"type\":\"string\",\"enum\":" + JsonArray(targetIds) + "},"
                   + "\"line\":{\"type\":\"string\"}},"
                   + "\"required\":[\"action\",\"target\",\"line\"]}";
        }

        private static string JsonArray(IEnumerable<string> values)
        {
            return "[" + string.Join(",", values.Select(v => "\"" + JsonEscape(v) + "\"").ToArray()) + "]";
        }

        private static string JsonEscape(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        /// <summary>
        /// 행동마다 그 행동의 대상만 허용하는 GBNF. 대사(line)는 따옴표·역슬래시·줄바꿈을 빼고 받는다.
        /// </summary>
        /// <summary>
        /// 문장 하나에서 <b>끝 부호 앞</b> 글자 수의 기준 (띄어쓰기·쉼표 포함). 끝 부호(. ! ? ~ … 。) 1~3개는 이 수에 넣지 않는다 — "밤하늘이라니, 내 까만 옻칠이랑 꼭 닮았어"(30자)
        /// 뒤의 "!"는 따로다. 이를 넘기 전에 문법이 끝 부호를 내게 한다. 프롬프트의 "20자 이내"보다 넉넉하다.
        /// <para>생성 길이를 줄이는 기준이지 띄울 길이의 상한은 아니다 — 띄울 길이는 출력 검사가 지킨다(NpcOutputValidator 의 길이 제한). 받은 이름을 반드시 쓰는 문법(MustSayRules)은
        /// 끝 부호 앞 글자를 정확히 이 수까지 받는다. 첫 낱말·글자 수 하한을 펼치는 다른 한 문장 문법은 그 사이의 쉼표·띄어쓰기(s)를 이 수 밖에서 몇 글자 더 받는다.</para>
        /// </summary>
        public const int SentenceMaxChars = 30;

        /// <summary>
        /// 한 문장만 쓰는 대사(지난 대화 꺼내기·관리 감사 말고)가 끝 부호 전에 써야 하는 글자 수 (부호·띄어쓰기를 뺀 것, NpcLineChecks.Core).
        /// 출력 검사의 한 문장 줄이기(NpcLineChecks.KeepOneSentence)가 첫 문장이 이보다 짧으면 둘째 문장과 함께 남기는 기준과 같다.
        /// </summary>
        public const int OneSentenceMinCore = 5;

        /// <summary>
        /// 두 문장까지 쓰는 대사(관리 감사·지난 대화)의 출력 토큰 한도 (NpcPrompt.MaxTokens). 문장 문법이 허용하는 가장 긴 대사(문장 둘 × SentenceMaxChars 30자 + 끝 부호)와
        /// JSON 틀을 글자마다 한 토큰으로 쳐도 넘지 않는 수다.
        /// <para>2026-11-26 기기 시험(ver8) S08: 기본 한도 40 에서 둘째 문장이 끊겨("…정말~ 고마") 앞 문장 "…정말~"만 남았다. 문법이 문장 끝에서 따옴표를 닫아 생성을 스스로 끝내므로,
        /// 한도를 올려도 40 안에 끝나는 대사는 그대로이고 <b>40 에서 잘렸을 대사만</b> 끝까지 쓴다 — 잘린 뒤 다시 만드는 것(생성 한 번 더, 폰에서 10초 안팎)보다 싸다.
        /// 한 문장 대사(30자 + 끝 부호)는 40 안에 끝나 그대로 둔다.</para>
        /// </summary>
        public const int TwoSentenceMaxTokens = 80;

        /// <summary>
        /// 이름 짓기 반응(like_name)의 출력 토큰 한도 (NpcPrompt.MaxTokens, 2026-12-10). 한 문장이지만 문장 문법을 켜든 끄든 이 한도를 준다.
        /// PC LM Studio 시험에서 이름 견본이 기본 40 에서 첫 문장이 끝나기 전에 끊겨 남길 문장이 없었고(처음·보통 이름 1/8 통과), 잇달아 세 번 실패해 미리 만들기가 그만두었다.
        /// 받은 이름(드문 글자가 많다)·닮은 것·감정이 한 문장에 모여 다른 한 문장 대사보다 토큰이 많다. 문장 문법을 쓰면 문장 끝에서 생성이 끝나 40 안에 끝나는 대사는 그대로이고,
        /// 문법이 없으면(LM Studio) 길이를 막지 못하지만 출력 검사가 끝난 문장까지만 쓴다. 이름 반응은 드물게 만들어 폰의 생성 시간이 늘 늘지는 않는다.
        /// 두 문장 대사의 한도와 같은 값이다 — 같은 까닭(끊긴 뒤 다시 만드는 것보다 싸다)이다.
        /// </summary>
        public const int NamingMaxTokens = TwoSentenceMaxTokens;

        // 이 요청의 출력 토큰 한도 (NpcPrompt.MaxTokens). 0 이면 백엔드의 기본값
        private int MaxTokensFor(ReactionRequest request)
        {
            if (NpcNaming.IsNaming(request))
            {
                return NamingMaxTokens;
            }
            return options.SentenceGrammar && AllowsTwoSentences(request.Candidates) ? TwoSentenceMaxTokens : 0;
        }

        // 지난 대화 꺼내기·관리 감사는 두 문장까지 쓴다 (출력 검사가 둘째 문장을 버리지 않는 대사). 후보에 하나라도 있으면 그렇다
        private static bool AllowsTwoSentences(List<ActionCandidate> candidates)
        {
            return candidates != null && candidates.Any(c => c != null
                    && (c.ActionId == NpcActions.RecallTalk || c.ActionId == NpcActions.ThankCalm || c.ActionId == NpcActions.ThankJoyful));
        }

        // 받은 이름을 반드시 쓰는 한 문장 (MustSayName)의 규칙. 한 문장의 두 규칙을 다른 한 문장 문법과 똑같이 지킨다 (2026-12-10 CodeRabbit 리뷰 — 처음 짠 것은
        // 이름만 강제하고 글자 수 하한을 빠뜨려 "밤하늘!"로 끝낼 수 있었다):
        //   ① 끝 부호 앞의 글자(띄어쓰기·쉼표 포함, 끝 부호는 빼고)가 SentenceMaxChars 이하 — 다른 한 문장 문법의 SentenceChain 과 같은 셈이다
        //   ② 출력 검사가 세는 글자(NpcLineChecks.Core — 부호·띄어쓰기를 뺀 것)가 OneSentenceMinCore 이상. 이름의 글자도 센다
        // 상태 (k = 이름 말고 더 쓸 수 있는 글자, m = 더 채워야 하는 세는 글자):
        //   np{k}m{m} (이름 전) ::= 이름 (이름 뒤 상태 k, m - 이름의 세는 글자) | k np{k-1}m{m-1} | sp np{k-1}m{m}
        //   na{k}m{m} (이름 뒤, m > 0) ::= k na{k-1}m{m-1} | sp na{k-1}m{m}  ·  m = 0 이면 nc{k}? (아무 글자 0~k 개)
        // 채울 수 없는 상태(남은 글자 < 채울 글자)는 만들지 않는다. 이름을 쓰기 전에는 끝 부호가 오지 못한다
        private static void MustSayRules(StringBuilder grammar, string sayLiteral, string mustSay)
        {
            int room = Math.Max(0, SentenceMaxChars - mustSay.Length);
            int nameCore = NpcLineChecks.Core(mustSay).Length;
            var rules = new StringBuilder();
            var made = new HashSet<string>();
            Func<int, int, string> after = null;
            Func<int, int, string> before = null;
            after = (k, m) =>
            {
                if (m <= 0)
                {
                    return k > 0 ? "nc" + k + "?" : "";
                }
                if (k < m)
                {
                    return null;
                }
                string name = "na" + k + "m" + m;
                if (made.Add(name))
                {
                    var options = new List<string> { "k " + after(k - 1, m - 1) };
                    string sep = after(k - 1, m);
                    if (sep != null)
                    {
                        options.Add("sp " + sep);
                    }
                    rules.Append(name).Append(" ::= ").Append(string.Join(" | ", options.Select(o => o.Trim()).ToArray())).Append("\n");
                }
                return name;
            };
            var known = new Dictionary<string, string>();   // 이름 전 상태마다 규칙 이름 (채울 수 없으면 null) — 같은 상태를 다시 풀지 않는다
            before = (k, m) =>
            {
                string name = "np" + k + "m" + m;
                string cached;
                if (known.TryGetValue(name, out cached))
                {
                    return cached;
                }
                var options = new List<string>();
                string tail = after(k, Math.Max(0, m - nameCore));
                if (tail != null)
                {
                    options.Add((sayLiteral + " " + tail).Trim());
                }
                if (k > 0)
                {
                    string core = before(k - 1, Math.Max(0, m - 1));
                    if (core != null)
                    {
                        options.Add("k " + core);
                    }
                    string sep = before(k - 1, m);
                    if (sep != null)
                    {
                        options.Add("sp " + sep);
                    }
                }
                if (options.Count == 0)
                {
                    known[name] = null;
                    return null;
                }
                known[name] = name;
                rules.Append(name).Append(" ::= ").Append(string.Join(" | ", options.ToArray())).Append("\n");
                return name;
            };
            string start = before(room, OneSentenceMinCore);
            grammar.Append("one ::= \"…\"? ").Append(start ?? sayLiteral).Append(" term term? term?\n");
            grammar.Append(rules);
            for (int k = 1; k <= room; k++)
            {
                grammar.Append("nc").Append(k).Append(" ::= b").Append(k > 1 ? " nc" + (k - 1) + "?" : "").Append("\n");
            }
            grammar.Append("sp ::= [ \\t,·'‘’“”]\n");   // 세지 않는 글자 (b 가운데 k 가 아닌 것 — NpcLineChecks.Core 가 빼는 띄어쓰기·쉼표·따옴표)
        }

        // 문장 규칙: 글자(끝 부호 아닌 것)를 1~length 개 쓴다. GBNF 의 반복 범위({m,n})를 못 읽는 런타임에서도 돌게
        // 선택 항목을 중첩해 펼친다: b (b (b …)?)? . 끝 부호(. ! ? ~ …) 1~3개는 부르는 쪽이 붙인다. 맨 앞의 '…'는 허용한다 (밤바다 "…고마워.")
        private static string SentenceChain(int length)
        {
            string chain = "b";
            for (int i = 1; i < length; i++)
            {
                chain = "b (" + chain + ")?";
            }
            return chain;
        }

        /// <summary>
        /// 문법(GBNF)이 대사 안에 반드시 쓰게 할 받은 이름: 닮은 이름(처음·바꿈의 닮음 거리)이고 부를 수 있는 이름이면 그 이름, 아니면 null (2026-12-10).
        /// 닮은 이름은 닮은 것과 받은 이름을 둘 다 말해야 해서(NpcNaming.MissingThingIn·MissingNameIn) 작은 모델이 받은 이름을 자주 뺐다 (PC 시험 바꿈·닮음 0/8).
        /// 할 일에 이름을 실제 글자로 넣어 통과율을 올리고(NpcNaming.Task), 문법을 쓰는 기기에서는 이름 없이 문장을 끝내지 못하게 막는다.
        /// 이름의 자리는 정하지 않는다 — 첫머리에 묶으면 첫 낱말('내'·'이름이' …)과 어긋난다. 미리 만들 때는 견본 이름이다(이름 칸으로 보관한다)
        /// <para>문법은 받은 이름의 <b>글자</b>가 나오는지만 본다 — 이름이 닮은 것 + '이'인 꼴('연꽃이' · 닮은 것 '연꽃')이면 "내 연꽃이랑"의 '연꽃이'로도 채워진다.
        /// 그것이 이름인지 닮은 것 + 조사인지는 출력 검사가 가른다(NpcNaming.Masked · MissingNameIn). 문법은 이름 빠짐을 줄이는 받침이고, 판정은 출력 검사 하나다.</para>
        /// </summary>
        internal static string MustSayName(ReactionRequest request)
        {
            if (NpcNaming.EchoThingOf(request) == null || NpcNaming.IsRestore(request))
            {
                return null;
            }
            string name = NpcNaming.SpokenName(request);
            return string.IsNullOrEmpty(name) || name.IndexOf('"') >= 0 || name.IndexOf('\\') >= 0 ? null : name;
        }

        // lead: 대사가 반드시 이 낱말로 시작한다 (관리 감사·선명한 안부의 첫 낱말, PicksStarterAtRandom). null 이면 아무 말로나 시작한다.
        // 2026-11-26: 프롬프트의 "첫 낱말로 시작"만으로는 모델이 "나는 훨씬 더 …"처럼 따르지 않았다. 문법이 그 낱말을 먼저 쓰게 하고 모델은 뒤를 잇는다
        // mustSay: 대사 어딘가에 반드시 이 글(받은 이름)을 쓴다 (MustSayName, 2026-12-10). lead 가 있으면 쓰지 않는다(이름 짓기는 첫 낱말을 문법으로 정하지 않는다)
        private static string Grammar(List<ActionCandidate> candidates, int shape, bool sentenceGrammar, string lead, string mustSay)
        {
            string leadLiteral = string.IsNullOrEmpty(lead) ? null : GbnfLiteral(lead);
            string sayLiteral = string.IsNullOrEmpty(mustSay) || leadLiteral != null ? null : GbnfLiteral(mustSay);
            var grammar = new StringBuilder();
            if (shape == 0)
            {
                // 행동·대상이 하나뿐: {"line": "…"} 만 쓴다 (빠진 칸은 검사기가 후보로 채운다)
                grammar.Append("root ::= \"{\" ws \"\\\"line\\\"\" ws \":\" ws line ws \"}\"\n");
            }
            else if (shape == 1)
            {
                // 대상이 하나뿐: {"action": "…", "line": "…"}
                var actionIds = new List<string>();
                foreach (ActionCandidate candidate in candidates)
                {
                    if (!actionIds.Contains(candidate.ActionId))
                    {
                        actionIds.Add(candidate.ActionId);
                    }
                }
                grammar.Append("root ::= \"{\" ws \"\\\"action\\\"\" ws \":\" ws action ws \",\" ws \"\\\"line\\\"\" ws \":\" ws line ws \"}\"\n");
                grammar.Append("action ::= ").Append(string.Join(" | ", actionIds.Select(GbnfString).ToArray())).Append("\n");
            }
            else
            {
                var pairs = new List<string>();
                foreach (ActionCandidate candidate in candidates)
                {
                    List<string> targets = candidate.TargetIds ?? new List<string>();
                    string targetRule = targets.Count == 0
                            ? GbnfString(NpcTargets.None)
                            : "(" + string.Join(" | ", targets.Select(GbnfString).ToArray()) + ")";
                    pairs.Add(GbnfString(candidate.ActionId) + " ws \",\" ws \"\\\"target\\\"\" ws \":\" ws " + targetRule);
                }
                grammar.Append("root ::= \"{\" ws \"\\\"action\\\"\" ws \":\" ws pair ws \",\" ws \"\\\"line\\\"\" ws \":\" ws line ws \"}\"\n");
                grammar.Append("pair ::= ").Append(string.Join(" | ", pairs.Select(p => "(" + p + ")").ToArray())).Append("\n");
            }
            if (sentenceGrammar && AllowsTwoSentences(candidates))
            {
                // 지난 대화 꺼내기·관리 감사: 끝 부호로 끝나는 문장 하나, 또는 둘. 부호가 오기 전에는 따옴표를 닫지 못하므로 문장 중간에서 끊기지 않는다.
                // 출력 검사가 줄이지 않거나(기억의 내용이 뒤 문장에 있을 수 있다) 고마움이 든 문장을 골라 남겨서(뒤 문장일 수 있다) 둘째 문장을 버리지 않는다
                if (leadLiteral != null)
                {
                    // 첫 문장은 첫 낱말 뒤로 이어 쓴다 (첫 낱말까지 SentenceMaxChars 안)
                    grammar.Append("line ::= \"\\\"\" first ( \" \" sentence )? \"\\\"\"\n");
                    grammar.Append("first ::= ").Append(leadLiteral).Append(" ").Append(SentenceChain(Math.Max(1, SentenceMaxChars - lead.Length))).Append(" term term? term?\n");
                }
                else
                {
                    grammar.Append("line ::= \"\\\"\" sentence ( \" \" sentence )? \"\\\"\"\n");
                }
                grammar.Append("sentence ::= \"…\"? ").Append(SentenceChain(SentenceMaxChars)).Append(" term term? term?\n");
                grammar.Append("b ::= [^\"\\\\\\n\\r.!?~…。]\n");
                grammar.Append("term ::= [.!?~…。]\n");
            }
            else if (sentenceGrammar)
            {
                // 그 밖의 대사는 한 문장만 쓰고, 끝 부호 전에 부호·띄어쓰기를 뺀 글자를 OneSentenceMinCore(5)개 이상 쓴다 (2026-11-25).
                // 예전에는 문장을 둘까지 쓰게 해, 출력 검사가 첫 문장만 남기고 버린 둘째 문장(실기기 모델 대사 247개 중 약 88개, 중앙값 13자 ≈ 1.5~2초)을 만드는 데 시간을 썼다.
                // 첫 문장이 너무 짧으면(5글자 미만) 출력 검사가 둘째 문장과 함께 남기므로, 첫 문장을 그만큼은 쓰게 해 "왔구나!"에서 멈추지 않고 "왔구나, 하늘아!"처럼 잇게 한다.
                // 따옴표는 끝 부호 뒤에만 닫혀 모델이 스스로 생성을 끝낸다 — 도중에 멈추라고 하지 않으므로 읽는 중 취소의 결함(LlamaLib 2.0.5)도 건드리지 않는다
                grammar.Append("line ::= \"\\\"\" one \"\\\"\"\n");
                if (sayLiteral != null)
                {
                    MustSayRules(grammar, sayLiteral, mustSay);
                }
                else if (leadLiteral != null)
                {
                    // 첫 낱말 뒤에 글자를 이어 OneSentenceMinCore 를 채운다 (첫 낱말의 글자도 센다, 적어도 한 글자는 잇는다)
                    int more = Math.Max(1, OneSentenceMinCore - NpcLineChecks.Core(lead).Length);
                    grammar.Append("one ::= ").Append(leadLiteral);
                    for (int i = 0; i < more; i++)
                    {
                        grammar.Append(" s k");
                    }
                    grammar.Append(" (").Append(SentenceChain(Math.Max(1, SentenceMaxChars - lead.Length - more))).Append(")? term term? term?\n");
                }
                else
                {
                    grammar.Append("one ::= \"…\"?");
                    for (int i = 0; i < OneSentenceMinCore; i++)
                    {
                        grammar.Append(i == 0 ? " k" : " s k");
                    }
                    grammar.Append(" (").Append(SentenceChain(SentenceMaxChars - OneSentenceMinCore)).Append(")? term term? term?\n");
                }
                // 출력 검사가 세는 글자 (NpcLineChecks.Core 가 빼는 부호·띄어쓰기가 아닌 것). '。'도 끝 부호다 — 글자(k·b)에 두면 "왔구나。 정말 반가워!"처럼
                // 한 문장 안에 문장 끝이 들어가 NpcLineChecks.SentenceEnds 가 두 문장으로 나눴다 (CodeRabbit 리뷰)
                grammar.Append("k ::= [^\"\\\\\\n\\r.!?~…。 \\t,·'‘’“”]\n");
                grammar.Append("s ::= [ \\t,·'‘’“”]? [ \\t]?\n");          // 그 사이의 쉼표·띄어쓰기 ("안녕, 하늘아")
                grammar.Append("b ::= [^\"\\\\\\n\\r.!?~…。]\n");
                grammar.Append("term ::= [.!?~…。]\n");
            }
            else
            {
                grammar.Append(leadLiteral != null ? "line ::= \"\\\"\" " + leadLiteral + " char* \"\\\"\"\n"
                        : sayLiteral != null ? "line ::= \"\\\"\" char* " + sayLiteral + " char* \"\\\"\"\n"   // 받은 이름을 반드시 쓴다 (MustSayName)
                        : "line ::= \"\\\"\" char+ \"\\\"\"\n");
                grammar.Append("char ::= [^\"\\\\\\n\\r]\n");
            }
            grammar.Append("ws ::= [ \\t]*\n");
            return grammar.ToString();
        }

        // 대사 안에 그대로 쓰는 GBNF 리터럴 (첫 낱말): 몸이 → "몸이". 대사에는 따옴표·역슬래시가 오지 않으므로(문법이 막는다) 그런 낱말은 받지 않는다
        private static string GbnfLiteral(string text)
        {
            if (text.IndexOf('"') >= 0 || text.IndexOf('\\') >= 0)
            {
                throw new ArgumentException("첫 낱말에 따옴표·역슬래시를 쓸 수 없다: " + text);
            }
            return "\"" + text + "\"";
        }

        // GBNF 안에서 JSON 문자열 하나를 그대로 내는 리터럴: "\"greet\""
        private static string GbnfString(string value)
        {
            string escaped = value.Replace("\\", "\\\\\\\\").Replace("\"", "\\\\\\\"");
            return "\"\\\"" + escaped + "\\\"\"";
        }
    }
}
