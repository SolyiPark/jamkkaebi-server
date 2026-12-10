using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Jamkkaebi.Npc
{
    /// <summary>출력 검사에서 걸린 이유. 검사하는 순서대로 적었다.</summary>
    public enum OutputProblem
    {
        None,
        NotJson,        // JSON 객체를 찾지 못했거나 읽을 수 없다
        UnknownAction,  // 행동이 후보에 없다
        TargetMismatch, // 대상이 고른 행동의 대상이 아니다
        EmptyLine,      // 대사가 없다
        Newline,        // 대사에 줄바꿈이 있다
        TooLong,        // 첫 문장부터 길이 제한을 넘는다 (또는 토큰 한도에서 끊겼는데 끝난 문장이 없다)
        Forbidden,      // 대사가 공통 금칙어에 걸린다
        Foreign,        // 영문·가나·한자가 섞였다 (영어, 행동 ID 를 그대로 적음)
        Typo,           // 오타 ("쏟었군", "할께", "ㅋㅋ", "만먹었는지")
        MissingAsk,     // 흐려진 안부에 닦아 달라는 부탁이 없다 ("조금 흐려졌어. 마지막 관리는 9일 전이었어.")
        Incomplete,     // 문장이 끝나지 않았다 ("관리해 줘서", 끝의 '히힛!'을 뗀 뒤 이어 주는 말로 끝남)
        SelfName,       // 자기 이름 전체를 말한다 ("반갑게요, 향산이") — 이름의 일부만 겹치는 말('묘작도')은 아니다. 페르소나를 받은 검사기만 본다
        SpeechMismatch, // 그 도깨비의 어미로 끝나지 않는 문장이 있다 (존댓말·반말 섞기) — 페르소나를 받은 검사기만 본다
        TooPlain,       // 인사 행동의 대사가 인사말뿐이다 ("안녕!", "안녕.") — 부호를 뺀 글자가 MinGreetingCore 보다 적다. 페르소나를 받은 검사기만 본다
        InnerRepeat,    // 한 대사 안에서 같은 말을 되풀이한다 ("고마워, 관리해줘서 고마워") — 페르소나를 받은 검사기만 본다
        WrongHistory,   // 기록과 어긋난다 (단골에게 "처음 온 친구", 첫 방문에 "또 왔구나", 기록 없는 주인에게 "오랜만이야")
        SituationCopy,  // 상황 문장을 그대로 옮겼다 ("주인이 너를 탭했다. 화면이 너에게 가까이 다가왔다.")
        PersonaCopy,    // 페르소나 설명문을 옮겼다 ("가장 친한 동료처럼 반긴다") — 페르소나를 받은 검사기만 본다
        WrongTime,      // 지금 시간대와 어긋난다 (낮인데 "좋은 밤", 자료에 시간대가 없는데 "오늘 밤")
        WrongAddress,   // 호칭이 규칙과 다르다 (친밀한데 '발굴자', 친밀하지 않은데 닉네임)
        WrongSubject,   // 주체가 어긋난다 (자기 것을 '내 ~' 없이 구경하듯 말함: "자개가 정말 공들여 만든 거네") — 페르소나를 받은 검사기만 본다
        Repeated,       // 그 도깨비가 최근에 띄운 대사(request.RecentLines)와 같다
        NameGreeting,   // 원래 이름으로 되돌렸는데 반가운 인사를 한다 ("다시 만나서 반가워") — 원래 이름도 좋다는 말을 해야 한다 (NpcNaming.GreetingIn)
        CalledBefore,   // 이름 짓기: 아직 불러 준 적 없는 이름을 불러 준 것처럼 말한다 ("앞으로 까망이로 불러줘서 고마워") (NpcNaming.CalledBeforeIn)
        TaskCopy,       // 이름 짓기: 할 일 문장을 설명문으로 옮겼다 ("원래 이름도 좋다는 묘작이의 마음", "…마음에 들어서 기뻐해.") (NpcNaming.TaskEchoIn)
        NameMisuse,     // 이름 짓기: 자기 이름을 남처럼("달님과 함께라면")·부르는 말처럼("…, 불꽃이.") 썼다 (NpcNaming.NameMisuseIn)
        NameCompare,    // 이름 짓기: 이름끼리 견줘 다른 이름을 깎아내렸다 ("원래 이름이 더 좋아서") (NpcNaming.NameMisuseIn)
        Narration,      // 이름 짓기: 제 기분을 설명문으로 말했다 ("설렘을 느낀다.") (NpcNaming.NarrationIn)
        NameMissing,    // 이름 짓기: 받은 이름(되돌림·부를 수 없는 이름이면 '이름'이라는 말)이 대사에 없다 ("정말 기뻐, 고마워!") — 무엇에 반응하는지 드러나지 않는다 (NpcNaming.MissingNameIn)
        ThanksOnly,     // 이름 짓기: 이름을 빼면 고맙다는 말뿐이다 ("몽실이, 고마워!", "이름 지어 줘서 고마워") — 관리 감사와 구분되지 않는다 (NpcNaming.ThanksOnlyIn)
        EchoMissing     // 이름 짓기: 닮은 이름인데 닮은 것("까만 옻칠")을 말하지 않는다 ("사또라 불리고 싶어") — 출력 검사가 아니라 SLM 생성기가 본다 (NpcNaming.MissingThingIn, 2026-12-09)
    }

    /// <summary>모델 출력 한 건의 검사 결과.</summary>
    public sealed class OutputCheck
    {
        /// <summary>대사를 다듬어서(어미·'오랜만'·호칭·한 문장 줄이기) 그대로 쓴 경우 Note 에 붙는 말. 거른 것이 아니다.</summary>
        public const string SpeechFixNote = "대사를 다듬어 바로 씀";

        /// <summary>흐려진 안부의 부탁 부분이 최근 대사와 같아, 버리지 않고 코드의 부탁 문장으로 바꿔 쓴 경우 Note 에 붙는 말 (뒤에 겹친 최근 대사).</summary>
        public const string AskReplacedNote = "부탁이 최근 대사와 같아 코드의 부탁 문장으로 바꿈";

        internal OutputCheck(OutputProblem problem, string detail, string actionId, string targetId, string line)
                : this(problem, detail, actionId, targetId, line, line, false)
        {
        }

        internal OutputCheck(OutputProblem problem, string detail, string actionId, string targetId, string line,
                             string fullLine, bool truncated)
        {
            Problem = problem;
            Detail = detail;
            ActionId = actionId;
            TargetId = targetId;
            Line = line;
            FullLine = fullLine;
            Truncated = truncated;
        }

        public OutputProblem Problem { get; private set; }

        /// <summary>걸린 이유를 사람이 읽게 적은 것. 통과하면 null.</summary>
        public string Detail { get; private set; }

        public string ActionId { get; private set; }
        public string TargetId { get; private set; }

        /// <summary>띄울 대사. 앞뒤 공백과 따옴표를 걷어 내고, 길면 제한 안에 드는 앞 문장들만 남긴 것.</summary>
        public string Line { get; private set; }

        /// <summary>모델이 낸 대사 전체 (자르기 전). 자르지 않았으면 Line 과 같다.</summary>
        public string FullLine { get; private set; }

        /// <summary>출력 토큰 한도에서 대사 중간에 끊겼는지. 끊겼으면 끝난 문장까지만 Line 에 남는다.</summary>
        public bool Truncated { get; private set; }

        /// <summary>
        /// 검사 전에 어미를 그 도깨비 말투로 고쳤으면 고치기 전 대사 (모델이 쓴 그대로, 자르기 전). 고치지 않았으면 null.
        /// Line · FullLine 은 고친 뒤의 대사다.
        /// </summary>
        public string LineBeforeSpeechFix { get; internal set; }

        /// <summary>
        /// 한 문장 줄이기가 남긴 문장마다 그 문장의 고치기 전 글 (남긴 문장과 같은 차례, NpcOutputValidator.SourcesOfKept). 한 문장 줄이기가 뒤 문장을 남기면
        /// LineBeforeSpeechFix 의 앞 문장과 Line 이 서로 다른 문장이라, 고치기 전 글을 보는 검사(이름을 잘못 씀)가 버린 문장을 보았다 (Copilot 리뷰).
        /// 문장마다 따로 두어, 길이에 맞춰 뒤 문장을 더 잘라도 띄우는 문장의 것만 고른다. 고치지 않았으면 null.
        /// </summary>
        internal List<string> KeptSourcesBeforeSpeechFix { get; set; }

        /// <summary>대사를 문장 단위로 잘라 냈는지.</summary>
        public bool Trimmed
        {
            get { return IsValid && Line != FullLine; }
        }

        public bool IsValid
        {
            get { return Problem == OutputProblem.None; }
        }

        /// <summary>통과하면 Success(잘라 냈거나 어미를 고쳤으면 Note 에 적는다), 아니면 Failed(InvalidOutput). 출처는 Slm.</summary>
        public ReactionResult ToResult(string requestId)
        {
            if (!IsValid)
            {
                return ReactionResult.Failed(requestId, FailReason.InvalidOutput, ReactionSource.Slm, Problem + ": " + Detail);
            }
            string note = !Trimmed ? null
                    : (Truncated ? "토큰 한도에서 끊긴 대사를 끝난 문장까지만 씀" : "긴 대사를 문장 단위로 잘라 씀")
                      + " (" + FullLine.Length + "자 → " + Line.Length + "자)";
            if (LineBeforeSpeechFix != null)
            {
                // 거른 것이 아니라 다듬어서 바로 쓴 것이다 (어미뿐 아니라 '오랜만'·호칭·한 문장 줄이기도 포함). 예전 문구 "어미를 말투에 맞게 고침"은
                // 다듬기만 해도 붙어 거른 이유처럼 읽혔다 (2026-11-18). 다시 만든 것은 "앞 시도 n번 거름"으로 따로 적힌다.
                // 고친 뒤 코드가 앞 문장·부탁을 붙이거나 바꾸기도 해서(흐려진 안부) 고치기 전 대사만 적으면 최종 대사와 전혀 달라 보였다 (2026-11-18 기기 시험 S03). 최종 대사를 함께 적는다
                string fix = SpeechFixNote + " ('" + LineBeforeSpeechFix + "' → '" + Line + "')";
                note = note == null ? fix : note + "; " + fix;
            }
            if (Detail != null)
            {
                // 통과한 대사에 붙은 설명 (흐려진 안부의 부탁을 코드의 부탁 문장으로 바꾼 것 등). 기기 시험 CSV 의 메모에서 보인다
                note = note == null ? Detail : note + "; " + Detail;
            }
            return ReactionResult.Success(requestId, ActionId, TargetId, Line, ReactionSource.Slm, note);
        }
    }

    /// <summary>
    /// SLM 출력 검사. 모델이 낸 글을 읽어 아래를 차례로 확인하고, 하나라도 걸리면 화면에 띄우지 않는다.
    /// <list type="number">
    /// <item>JSON: 앞뒤 잡글·생각(&lt;think&gt;)·코드 블록이 있어도 JSON 객체 하나를 찾아 읽는다. 출력 토큰 한도에서
    /// 대사 문자열 안에서 끊겼으면 닫아서 읽고, 끝나지 않은 마지막 조각은 버린다.</item>
    /// <item>후보 포함: 행동이 후보에 있고, 대상이 <b>그 행동의</b> 대상 중 하나다.</item>
    /// <item>말투 다듬기: 페르소나 카탈로그를 받았으면, 아래 검사 전에 흔한 어미를 그 도깨비 말투로 고친다
    /// (NpcLineChecks.NormalizeSpeech — "고마워요" → 반말 "고마워", "모시겠습니다" → 하오체 "모시겠소"). NormalizeSpeech 로 끈다.</item>
    /// <item>대사: 비어 있지 않고, 줄바꿈이 없고, 길이 제한 안이다. 길면 다 버리지 않고 제한 안에 드는 앞 문장들만 남긴다
    /// (작은 모델은 두세 문장을 써서 넘기는 일이 많다). 첫 문장부터 넘치면 TooLong.</item>
    /// <item>금칙어: 띄울 대사(자른 뒤)가 공통 금칙어(NpcLineFilter)에 걸리지 않는다. 상황 설명문·몸짓 설명도 금칙어 묶음이 거른다.</item>
    /// <item>외국어: 영문·가나·한자가 없다 (NpcLineChecks.HasForeign).</item>
    /// <item>오타·끝맺음: 오타(NpcLineChecks.Typo)가 없고 문장이 이어 주는 말·조사로 끝나지 않는다(IncompleteEnding). 끝의 의성어("히힛!")는
    /// 말투 다듬기가 먼저 뗀다.</item>
    /// <item>기록: 손님 장면은 방문 횟수와, 주인 장면은 대화 기억·마지막 관리 사실이 없으면 '오랜만' 같은 말을 하지 않는다
    /// (NpcLineChecks.HistoryContradiction · NoRecordContradiction).</item>
    /// <item>상황 옮기기: 상황 문장의 한 구절을 그대로 옮기지 않는다 (NpcLineChecks.CopiedFromSituation).</item>
    /// <item>자기 이름·어미: 페르소나 카탈로그를 받았으면, 자기 이름을 말하지 않고 문장마다 그 도깨비의 어미(endingHint)로 끝난다
    /// (존댓말·반말 섞기를 막는다, NpcLineChecks.SpeechMatches).</item>
    /// <item>반복: 그 도깨비가 최근에 띄운 대사(request.RecentLines)와 같지 않다 (PromptAssembler.SimilarLine — 흐려진 안부는 코드가 붙인 앞 문장까지 포함한 전체 대사로 본다). 요청 관리자가 채운다.
    /// 흐려진 안부의 부탁 부분만 겹치면 거르지 않고 코드의 부탁 문장 중 겹치지 않는 것으로 바꾼다 (AskReplacedNote).</item>
    /// </list>
    /// 프롬프트 규칙만으로는 작은 모델이 이름·어미·반복을 지키지 않아서(2026-11-11 시험) 검사로 강제한다. 걸리면 SLM 생성기가
    /// 곁들일 거리를 바꿔 다시 생성하고(MaxAttempts), 그래도 걸리면 요청 관리자가 기본 대사로 대신한다.
    /// 길이 제한과 자르는 규칙은 tools/npc-prompt-test/run.py 의 길이OK 판정(fit_sentences)과 같다 (기본 40자, 손님 관람 25자).
    /// 프롬프트에 적는 길이(30·20자)보다 조금 넉넉하다 — 작은 모델은 글자 수를 정확히 세지 못한다.
    /// </summary>
    public sealed class NpcOutputValidator
    {
        /// <summary>인사 행동의 대사는 부호를 뺀 글자가 이 수보다 적으면 인사말뿐이라 거른다. run.py 의 MIN_GREETING_CORE 와 같다.</summary>
        public const int MinGreetingCore = 4;
        private static readonly string[] PlainCheckedActions = { "greet", "wander_greet", "thank_calm", "thank_joyful" };

        /// <summary>MaxChars 에 없는 선택지의 대사 길이 제한.</summary>
        public const int DefaultMaxChars = 40;

        private const string QuoteChars = "\"“”'‘’";

        // 이것 뒤에 공백이나 글 끝이 오면 문장이 끝난다. 점 두 개 이상(...)과 '…'는 말줄임이라 끝이 아니다
        private const string SentenceEnd = ".!?~。";

        // 문장 끝 뒤에 붙는 닫는 따옴표·괄호
        private const string SentenceClose = "\"'”’)]」』";

        private readonly NpcLineFilter filter;
        private readonly PersonaCatalog personas;

        /// <summary>자기 이름·어미 검사 없이 (형식·길이·금칙어·반복만). 게임은 페르소나를 받는 쪽을 쓴다.</summary>
        public NpcOutputValidator(NpcLineFilter filter) : this(filter, null)
        {
        }

        /// <param name="personas">주면 자기 이름과 어미(존댓말·반말 섞기)도 검사한다.</param>
        public NpcOutputValidator(NpcLineFilter filter, PersonaCatalog personas)
        {
            if (filter == null)
            {
                throw new ArgumentNullException("filter");
            }
            this.filter = filter;
            this.personas = personas;
            NormalizeSpeech = true;
            MaxChars = new Dictionary<string, int>
            {
                { NpcInputs.Visit, VisitMaxChars }
            };
        }

        /// <summary>선택지별 대사 길이 제한.</summary>
        public Dictionary<string, int> MaxChars { get; set; }

        /// <summary>그 선택지의 대사 길이 제한.</summary>
        /// <summary>
        /// 길이 제한에 두는 여유(글자). 실기기 시험(2026-11-12·14 Tab S9·S25 FE 48건 중 12건이 다시 만듦)에서 "26자(제한 25)"처럼 한두 글자 넘었다고 거르고 다시 만들어
        /// 한 번에 10~15초가 더 들었다. 말풍선에 한두 글자 더 들어가는 것은 문제가 아니라 제한에 이만큼 여유를 둔다. run.py 의 LENGTH_TOLERANCE 와 같다.
        /// </summary>
        public const int LengthTolerance = 5;

        /// <summary>손님 관람의 기본 대사 길이 제한 (MaxChars 의 기본).</summary>
        public const int VisitMaxChars = 25;

        /// <summary>
        /// 기본 설정(MaxChars 를 바꾸지 않음)에서 그 입력의 띄울 대사 길이 한도(여유 포함). 모델 생성기가 없을 때 요청 관리자가, 규칙 기반 생성기가 칸을 채운 대사에 쓴다 —
        /// 길이 제한이 이 검사기 안에만 있어, 칸(이름)을 채운 기본 대사와 모델 없는 관리자의 꺼내기는 제한 없이 띄웠다 (Copilot 리뷰)
        /// </summary>
        public static int DefaultDeliveredFor(string input)
        {
            return (input == NpcInputs.Visit ? VisitMaxChars : DefaultMaxChars) + LengthTolerance;
        }

        public int LimitFor(string input)
        {
            int limit;
            return input != null && MaxChars != null && MaxChars.TryGetValue(input, out limit) ? limit : DefaultMaxChars;
        }

        // 모델이 쓴 대사를 잘라 맞출 길이
        private int FitLimitFor(ReactionRequest request)
        {
            return LimitFor(request.Input) + LengthTolerance;
        }

        /// <summary>
        /// 검사 전에 흔한 어미를 그 도깨비 말투로 고치는지 (NpcLineChecks.NormalizeSpeech, 기본 켬). 페르소나를 받은 검사기만 고친다.
        /// 끄면 모델이 쓴 그대로 검사한다 (run.py --no-normalize).
        /// </summary>
        public bool NormalizeSpeech { get; set; }

        public OutputCheck Check(string raw, ReactionRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }
            string said;
            List<string> keptSaid;
            // 이름 짓기: 모델이 제 말에 넣은 이름은 자리 표시로 바꿔 검사하고(Inspect — 읽은 대사 값에서만) 띄울 때 되돌린다 (NpcNaming.Placeholder)
            string spoken = NpcNaming.SpokenName(request);
            OutputCheck check = Inspect(raw, request, out said, out keptSaid, false);
            check.LineBeforeSpeechFix = said;
            check.KeptSourcesBeforeSpeechFix = keptSaid;
            if (spoken != null)
            {
                check = Unmasked(check, spoken, request);
            }
            return check.IsValid && NpcNaming.IsNaming(request) ? NameCheck(check, spoken, request) : check;
        }

        // 자리 표시를 이름으로 되돌린다. 이름이 자리 표시보다 길면 되돌린 대사를 길이에 맞춰 다시 줄인다
        private OutputCheck Unmasked(OutputCheck check, string name, ReactionRequest request)
        {
            Func<string, string> back = text => text == null ? null : text.Replace(NpcNaming.Placeholder, name);
            string line = back(check.Line);
            if (check.IsValid && line != check.Line)
            {
                int limit = FitLimitFor(request);
                string refit = FitSentences(line, limit, false);
                if (refit == null)
                {
                    return new OutputCheck(OutputProblem.TooLong, "이름을 넣으니 첫 문장부터 제한을 넘는다 (" + line.Length + "자, 제한 " + limit + "자)",
                            check.ActionId, check.TargetId, line, back(check.FullLine), check.Truncated);
                }
                line = refit;
            }
            var restored = new OutputCheck(check.Problem, back(check.Detail), check.ActionId, check.TargetId, line, back(check.FullLine), check.Truncated);
            restored.LineBeforeSpeechFix = back(check.LineBeforeSpeechFix);
            restored.KeptSourcesBeforeSpeechFix = check.KeptSourcesBeforeSpeechFix == null ? null : check.KeptSourcesBeforeSpeechFix.ConvertAll(text => back(text));
            return restored;
        }

        // 이름 짓기: 이름을 되돌린 대사로 한 번 더 본다.
        // ① 원래 이름으로 되돌렸으면 반가운 인사("다시 만나서 반가워")를 하지 않는다 — 다시 만난 것이 아니라 원래 이름도 좋다는 말을 한다 (NameGreeting)
        // ② 금칙어: 검사는 이름을 자리 표시로 바꿔 보았으므로, 이름과 이어져 생기는 해로운 말을 본다. 대사 품질용 금칙어(날씨·작별…)가 이름 안에서만 걸리면
        //    거르지 않는다 — 사용자가 지은 이름이다('소나기'는 날씨 이야기가 아니다)
        // ③ 반복: 최근에 띄운 대사는 이름이 든 대사다 — 되돌린 대사로 견준다
        // ④ 주인은 이름을 지어 줬을 뿐 아직 부르지 않았다 — 불러 준 것처럼 고마워하지 않는다 (CalledBefore). 할 일 문장을 옮긴 설명문도 거른다 (TaskCopy)
        // ⑥ 이름을 지어 준 일에 대한 반응이어야 한다 — 받은 이름이 없거나(NameMissing) 고맙다는 말뿐이면(ThanksOnly) 거른다
        private OutputCheck NameCheck(OutputCheck check, string spoken, ReactionRequest request)
        {
            // ①~④는 이름을 가린 대사로 본다 — 이름은 사용자가 지은 것이라 모델의 말이 아니다. 이름 '설레는마음'이 할 일 옮김(TaskCopy)에 걸렸다 (CodeRabbit 리뷰)
            string echoThing = request.FindFact(NpcFactKeys.NameEcho);
            string masked = NpcNaming.Masked(check.Line, spoken, echoThing);
            Func<string, string> shown = text => spoken == null ? text : text.Replace(NpcNaming.Placeholder, spoken);
            string greeting = NpcNaming.IsRestore(request) ? NpcNaming.GreetingIn(masked) : null;
            if (greeting != null)
            {
                return new OutputCheck(OutputProblem.NameGreeting, "원래 이름으로 되돌렸는데 반가운 인사 '" + shown(greeting) + "'", check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            string called = NpcNaming.CalledBeforeIn(masked);
            if (called != null)
            {
                return new OutputCheck(OutputProblem.CalledBefore, "아직 부르지 않은 이름을 불러 준 것처럼 말함 '" + shown(called) + "'", check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            string narrated = NpcNaming.NarrationIn(masked);
            if (narrated != null)
            {
                return new OutputCheck(OutputProblem.Narration, "제 기분을 설명문으로 말함 '" + shown(narrated) + "'", check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            string echoed = NpcNaming.TaskEchoIn(masked);
            if (echoed != null)
            {
                return new OutputCheck(OutputProblem.TaskCopy, "할 일 문장을 설명문으로 옮김 '" + shown(echoed) + "'", check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            // ⑤ 이름을 잘못 씀: 남처럼 · 부르는 말처럼 · 상대의 이름이라고 · 이름끼리 견줌. 다듬기 전 대사도 본다 — 다듬기가 "너의 이름"의 '너의'를 지우면 토막만 남아 보이지 않는다
            bool ownerHook = request.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookOwner;
            // 다듬기 전 대사는 띄우는 문장의 것만 본다 — 한 문장만 남기며 버린 문장("보리와 함께라면 좋겠어.")에 걸려 남긴 문장까지 거절됐다 (Copilot 리뷰).
            // 남긴 문장이 뒤 문장일 수 있어(KeepReactingSentence·고마움이 든 문장) 앞에서부터 세지 않고, 남긴 문장마다의 고치기 전 글(KeptSourcesBeforeSpeechFix)을 본다.
            // 그 가운데 띄우는 문장 수만큼만 — 길이에 맞춰 뒤 문장을 더 잘랐을 수 있다. 문장 수는 가린 대사로 센다: 남긴 문장도 가린 대사에서 나눴고,
            // 이름 속 부호('해! 달')를 문장 끝으로 세면 버린 문장의 고치기 전 글까지 읽는다
            string beforeFix = ShownSources(check.KeptSourcesBeforeSpeechFix, NpcLineChecks.Sentences(masked).Count);
            foreach (string text in new[] { check.Line, beforeFix })
            {
                OutputProblem misuse;
                string misused = NpcNaming.NameMisuseIn(text, spoken, ownerHook, out misuse, echoThing);
                if (misused != null)
                {
                    return new OutputCheck(misuse, misused, check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
                }
            }
            // ⑥ 이름을 지어 준 일에 대한 반응인지 (2026-12-08): 받은 이름을 입에 올리고(되돌림·부를 수 없는 이름이면 '이름'이라는 말), 이름을 빼면 고맙다는 말뿐이 아니다.
            //    "정말 기뻐, 고마워!"·"몽실이, 고마워!"는 관리 감사("고마워, 덕분에 맑아졌어")와 구분되지 않아, 플레이어가 지은 이름에 반응했는지 드러나지 않았다
            string missing = NpcNaming.MissingNameIn(masked, request);
            if (missing != null)
            {
                return new OutputCheck(OutputProblem.NameMissing, missing, check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            string thanksOnly = NpcNaming.ThanksOnlyIn(masked, request);
            if (thanksOnly != null)
            {
                return new OutputCheck(OutputProblem.ThanksOnly, "이름을 빼면 고맙다는 말뿐 '" + shown(thanksOnly) + "'", check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            if (spoken == null)
            {
                return check;
            }
            string name = NpcLineFilter.Normalize(spoken);
            foreach (ForbiddenMatch match in filter.FindAll(check.Line))
            {
                if (match.BlocksNames || name.IndexOf(match.Text, StringComparison.Ordinal) < 0)
                {
                    return new OutputCheck(OutputProblem.Forbidden, "금칙어 " + match + " (이름을 넣은 대사)", check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
                }
            }
            KeyValuePair<string, string>? same = PromptAssembler.FindRepeat(check.Line, request.RecentLines);
            if (same.HasValue)
            {
                return new OutputCheck(OutputProblem.Repeated, "최근 대사 '" + same.Value.Key + "' 와 같음 (" + same.Value.Value + ")",
                        check.ActionId, check.TargetId, check.Line, check.FullLine, check.Truncated);
            }
            return check;
        }

        // 띄우는 문장(남긴 문장 가운데 앞의 count 문장)의 고치기 전 글. sources 는 남긴 문장마다의 고치기 전 글이다(SourcesOfKept). 같은 글이 거듭되면 한 번. 없으면 null
        private static string ShownSources(List<string> sources, int count)
        {
            if (sources == null || count <= 0)
            {
                return null;
            }
            var shown = new List<string>();
            for (int k = 0; k < sources.Count && k < count; k++)
            {
                if (!string.IsNullOrEmpty(sources[k]) && !shown.Contains(sources[k]))
                {
                    shown.Add(sources[k]);
                }
            }
            return shown.Count == 0 ? null : string.Join(" ", shown.ToArray());
        }

        // 흐려진 안부의 부탁 문장 하나를 모델이 쓴 것처럼 검사에 넣을 JSON (앞 문장은 검사기가 다시 붙인다).
        // 값은 모델 출력을 읽어 푼 것이라 JSON 으로 다시 이스케이프한다 — 대상 ID 에 역슬래시가 있으면("case\part") 그대로 붙였을 때 '\p' 가 잘못된 이스케이프라 바꾼 부탁이 모두 걸렸다
        private static string AskJson(string action, string target, string ask)
        {
            return "{\"action\": " + JsonString(action) + ", \"target\": " + JsonString(target) + ", \"line\": " + JsonString(ask) + "}";
        }

        private static string JsonString(string value)
        {
            var text = new System.Text.StringBuilder("\"");
            foreach (char c in value ?? "")
            {
                if (c == '"' || c == '\\')
                {
                    text.Append('\\').Append(c);
                }
                else if (c < ' ')
                {
                    text.Append("\\u").Append(((int)c).ToString("x4"));
                }
                else
                {
                    text.Append(c);
                }
            }
            return text.Append('"').ToString();
        }

        /// <summary>
        /// 이름을 가린 대사(line)를 <b>띄울 대사의 길이로</b> 자른다(이름 짓기). 이름이 없으면 그대로 자른다. 첫 문장부터 넘치면 null.
        /// 가린 대사로 길이를 재면 이름 길이만큼 달라 — 짧은 이름('보리')은 화면에 들어가는 대사가 TooLong 으로, 긴 이름('하얀별빛나래구름이')은 화면에서 잘려 나갈
        /// 둘째 문장까지 남아 그 문장의 금칙어로 거절됐다 (CodeRabbit 리뷰 두 건).
        /// 문장은 가린 대사에서 나눈다 — 이름을 되돌린 뒤 나누면 이름 속 부호('해! 달')를 문장 끝으로 보아 이름 조각("해!")만 남았다 (Copilot 리뷰).
        /// 그래서 가린 대사의 문장 끝 가운데, 되돌린 길이가 제한 안에 드는 가장 긴 앞부분을 고른다.
        /// </summary>
        private static string FitShown(string line, int limit, bool truncated, string spoken)
        {
            if (string.IsNullOrEmpty(line))
            {
                return line;
            }
            if (spoken == null)
            {
                return FitSentences(line, limit, truncated);
            }
            int candidate = line.Length;
            while (candidate > 0)
            {
                string fitted = FitSentences(line, candidate, truncated);
                if (fitted == null)
                {
                    return null;
                }
                if (fitted.Replace(NpcNaming.Placeholder, spoken).Length <= limit)
                {
                    return fitted;
                }
                candidate = fitted.Length - 1;
            }
            return null;
        }

        // 반복 검사에 넣을 글: 길이에 맞춰 줄인 대사 (줄이지 못하면 그대로)
        private static string Comparable(string line, int limit, bool truncated)
        {
            string fitted = string.IsNullOrEmpty(line) ? null : FitSentences(line, limit, truncated);
            return fitted ?? line;
        }

        // 닉네임이 든 이름의 반응에서 말투 다듬기가 지우지 않게 잠시 바꿔 두는 '네 이름' (대사에 나올 일이 없는 드문 낱말)
        private const string OwnerNameToken = "솔뫼누리";
        private const string GuestHit = "손님"; // demeaning_address 묶음의 '손님'·'손님아' (run.py GUEST_HIT)
        private static readonly System.Text.RegularExpressions.Regex YourNameWords = new System.Text.RegularExpressions.Regex(
                "(?<![가-힣])(?:너의|네|니)\\s*이름", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

        // 말투 다듬기 → 한 문장 줄이기 → 인사 끝·'오늘도'·자기 솜씨 고치기 (run.py 의 evaluate 앞부분과 같다)
        // keptSources: 남긴 문장마다 그 문장의 고치기 전 글 (OutputCheck.KeptSourcesBeforeSpeechFix)
        // thanksUsable·fitLimit: 관리 감사의 남길 문장 고르기(NpcLineChecks.KeepThanksSentences)에 준다 — 고른 문장이 출력 검사의 나머지를 통과하는지, 띄울 길이 제한
        private static string SpeechFixed(string line, string action, ReactionRequest request, Persona persona, bool noRecord, int noRecordVariant,
                Func<string, bool> thanksUsable, int fitLimit, out List<string> keptSources)
        {
            string source = line;
            // 닉네임이 든 이름(owner)의 반응: "네 이름이 들어 있어"의 '네'는 하려는 말 자체다 — 다듬기가 '네'를 호칭으로 바꿨다가 지워 "이름이 들어 있어서 더 좋아"가 됐다 (2026-11-30)
            bool keepYourName = NpcNaming.IsNaming(request) && request.FindFact(NpcFactKeys.NameHook) == NpcNaming.HookOwner;
            if (keepYourName)
            {
                line = YourNameWords.Replace(line, OwnerNameToken);
            }
            string fixedLine = NpcLineChecks.NormalizeSpeech(line, persona.endingHint != null ? persona.endingHint.label : null, persona.name,
                    persona.ownThings, request.Nickname, request.FindFact(NpcFactKeys.VisitDays), request.AddressName, noRecord, noRecordVariant);
            if (keepYourName)
            {
                fixedLine = fixedLine.Replace(OwnerNameToken, "네 이름");
            }
            keptSources = SourcesOfKept(source, fixedLine, fixedLine);
            // 상황에 맞는 한 문장으로 줄인다 (지난 대화 꺼내기는 기억의 내용이 뒤 문장에 있을 수 있어 건드리지 않는다)
            if (action != NpcActions.RecallTalk)
            {
                // 부탁 문장을 남길지는 모델이 고른 행동으로 본다 (정화 부탁 AsksCare 와 같은 판정)
                bool asksCare = NpcActions.AsksCare(request, action);
                // 이름 짓기: 고마움이 든 문장보다 이름을 지어 준 일에 반응한 문장을 남긴다 — 그 문장만 이름 검사(⑥)를 지난다 (CodeRabbit 리뷰)
                // 관리 감사는 두 문장까지 쓰는 행동이라, 길이에 들면 두 문장을 남기고 남긴 것이 최근 대사와 같으면 모델이 쓴 다른 문장으로 바꾼다 (KeepThanksSentences, 2026-12-09).
                // 다듬은 글(finish)은 아래의 자기 솜씨·'네 ○○' 고치기를 거친 것 — 길이·검사를 띄울 글로 본다
                string oneOrTwo = IsThanks(action)
                        ? NpcLineChecks.KeepThanksSentences(fixedLine, fitLimit,
                                text => NpcLineChecks.FixBareOwnThing(NpcLineChecks.FixCraftSpectator(text), persona.ownThings), thanksUsable, request.AddressName)
                        : NpcLineChecks.KeepOneSentence(fixedLine, asksCare);
                string kept = NpcNaming.KeepReactingSentence(fixedLine, oneOrTwo, request);
                keptSources = SourcesOfKept(source, fixedLine, kept);
                fixedLine = kept;
                // 인사 끝을 먼저 고친다: "오늘도 무사히 왔구나"의 '무사히'를 지워야 '오늘도'가 와 있는 일 앞에 붙어 '오늘'로 고쳐진다 (2026-12-05). run.py 와 같은 차례
                if (action == NpcActions.Greet || action == NpcActions.WanderGreet || action == NpcActions.WanderRecall)
                {
                    fixedLine = NpcLineChecks.FixGreetingTail(fixedLine);
                }
                if (asksCare || noRecord)
                {
                    fixedLine = NpcLineChecks.FixTodayAlso(fixedLine);
                }
            }
            if (action == NpcActions.ThankCalm || action == NpcActions.ThankJoyful || action == NpcActions.AnswerStatus || action == NpcActions.RecallTalk)
            {
                fixedLine = NpcLineChecks.FixBareOwnThing(NpcLineChecks.FixCraftSpectator(fixedLine), persona.ownThings);
            }
            if (action == NpcActions.RecallTalk)
            {
                fixedLine = NpcLineChecks.FixRecallFragment(fixedLine);
            }
            return fixedLine;
        }

        /// <summary>
        /// 남긴 문장(kept — fixedLine 의 문장들)마다 그 문장의 고치기 전 글 (남긴 문장과 같은 차례). 말투 다듬기는 대사 전체를 고쳐, 문장마다 어디서 왔는지 알려 주지 않는다.
        /// 그래서 <b>글자로</b> 잇는다(SourcePieces): 고치기 전 대사와 고친 대사의 글자를 차례를 지키며 가장 많이 겹치게 짝지어(가장 긴 공통 부분 수열), 고치기 전 글자는 많아야
        /// 한 고친 문장에만 간다. 예전에는 문장끼리 짝지으며 두 고친 문장이 같은 고치기 전 문장을 함께 가질 수 있어, "보리, 네 이름 소리가 정말 예뻐! 보리, 소리가 예쁩니다,
        /// 감사합니다!"에서 남긴 뒤 문장("보리, 소리가 예뻐!")이 버린 앞 문장을 고치기 전 글로 받아 '네 이름'에 걸렸다 (Copilot 리뷰). 그보다 앞에는 문장 수가 다르면 대사 전체를 주어
        /// 버린 문장("네 이름이 정말 예뻐!")을 읽고 거절했다 (CodeRabbit 리뷰).
        /// <list type="bullet">
        /// <item>다듬기가 고치기 전 문장 하나를 둘로 나눴으면 글자가 간 자리에서 나눠 앞 조각은 앞 문장에, 뒤 조각은 뒤 문장에 준다.</item>
        /// <item>글자가 하나도 이어지지 않은 고치기 전 문장은 그 자리의 통째로 새로 쓴 고친 문장(이어진 글자가 없는 문장)에 준다. 그런 문장이 없으면 다듬기가 지운 문장('히힛!')이라 아무 데도 주지 않는다 — 띄우지 않는다.</item>
        /// <item>fixedLine 에서 찾지 못한 남긴 문장은 고치기 전 대사 전체. 이은 글이 없는 고친 문장(다듬기가 새로 붙인 문장)은 빈 글 — 볼 고치기 전 글이 없다.</item>
        /// </list>
        /// </summary>
        internal static List<string> SourcesOfKept(string source, string fixedLine, string kept)
        {
            List<string> after = NpcLineChecks.Sentences(fixedLine);
            List<string>[] pieces = SourcePieces(NpcLineChecks.Sentences(source), after);
            var sources = new List<string>();
            int from = 0;
            foreach (string sentence in NpcLineChecks.Sentences(kept))
            {
                int at = after.IndexOf(sentence, from);
                if (at < 0)
                {
                    sources.Add(source);
                    continue;
                }
                from = at + 1;
                sources.Add(string.Join(" ", pieces[at].ToArray()));
            }
            return sources;
        }

        // 고친 문장(after)마다 그 문장으로 온 고치기 전 글 조각들 (고치기 전 차례대로). 글자(띄어쓰기·부호 빼고)를 차례를 지키며 가장 많이 짝짓고, 고치기 전 문장을
        // 그 글자가 간 고친 문장들에 나눠 준다 — 한 글자는 한 고친 문장에만 가므로, 버린 문장의 글이 남긴 문장의 고치기 전 글로 들어오지 않는다
        internal static List<string>[] SourcePieces(List<string> before, List<string> after)
        {
            var found = new List<KeyValuePair<int, string>>[after.Count]; // 고친 문장마다 (고치기 전 문장 번호, 조각)
            for (int j = 0; j < after.Count; j++)
            {
                found[j] = new List<KeyValuePair<int, string>>();
            }
            var s = new System.Text.StringBuilder();
            var sSentence = new List<int>();
            var sPos = new List<int>();
            for (int i = 0; i < before.Count; i++)
            {
                for (int p = 0; p < before[i].Length; p++)
                {
                    if (char.IsLetterOrDigit(before[i][p]))
                    {
                        s.Append(before[i][p]);
                        sSentence.Add(i);
                        sPos.Add(p);
                    }
                }
            }
            var t = new System.Text.StringBuilder();
            var tSentence = new List<int>();
            for (int j = 0; j < after.Count; j++)
            {
                foreach (char c in after[j])
                {
                    if (char.IsLetterOrDigit(c))
                    {
                        t.Append(c);
                        tSentence.Add(j);
                    }
                }
            }
            int n = s.Length;
            int m = t.Length;
            // lcs[i, j]: s[i..] 와 t[j..] 의 가장 긴 공통 부분 수열 길이
            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
            {
                for (int j = m - 1; j >= 0; j--)
                {
                    lcs[i, j] = s[i] == t[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
                }
            }
            var ownerOf = new int[n]; // 고치기 전 글자마다 간 고친 문장 (-1: 어디로도 가지 않음)
            var aligned = new int[after.Count]; // 고친 문장마다 이어진 글자 수
            for (int i = 0; i < n; i++)
            {
                ownerOf[i] = -1;
            }
            for (int i = 0, j = 0; i < n && j < m; )
            {
                if (s[i] == t[j])
                {
                    ownerOf[i] = tSentence[j];
                    aligned[tSentence[j]]++;
                    i++;
                    j++;
                }
                else if (lcs[i + 1, j] >= lcs[i, j + 1])
                {
                    i++;
                }
                else
                {
                    j++;
                }
            }
            var firstOwner = new int[before.Count];
            var lastOwner = new int[before.Count];
            int k = 0;
            for (int i = 0; i < before.Count; i++)
            {
                firstOwner[i] = -1;
                lastOwner[i] = -1;
                int start = k;
                while (k < n && sSentence[k] == i)
                {
                    k++;
                }
                // 이 문장의 글자가 간 고친 문장들(차례대로 — 짝은 차례를 지켜 섞이지 않는다)과, 그 문장으로 간 마지막 글자의 다음 글자 번호
                var owners = new List<int>();
                var cuts = new List<int>();
                for (int c = start; c < k; c++)
                {
                    if (ownerOf[c] < 0)
                    {
                        continue;
                    }
                    if (owners.Count == 0 || owners[owners.Count - 1] != ownerOf[c])
                    {
                        owners.Add(ownerOf[c]);
                        cuts.Add(c + 1);
                    }
                    else
                    {
                        cuts[cuts.Count - 1] = c + 1;
                    }
                }
                if (owners.Count == 0)
                {
                    continue;
                }
                firstOwner[i] = owners[0];
                lastOwner[i] = owners[owners.Count - 1];
                int textFrom = 0;
                for (int o = 0; o < owners.Count; o++)
                {
                    // 앞 조각은 문장 처음부터, 마지막 조각은 문장 끝까지. 사이는 다음 조각으로 간 글자 앞에서 나눈다 (이어지지 않은 글자는 뒤 조각에)
                    int textTo = o == owners.Count - 1 || cuts[o] >= k ? before[i].Length : sPos[cuts[o]];
                    string piece = before[i].Substring(textFrom, textTo - textFrom).Trim();
                    if (piece.Length > 0)
                    {
                        found[owners[o]].Add(new KeyValuePair<int, string>(i, piece));
                    }
                    textFrom = textTo;
                }
            }
            for (int i = 0; i < before.Count; i++)
            {
                if (firstOwner[i] >= 0 || before[i].Trim().Length == 0)
                {
                    continue;
                }
                // 글자가 하나도 이어지지 않은 문장: 앞뒤로 이어진 문장이 간 고친 문장 사이에서, 통째로 새로 쓴 고친 문장(이어진 글자 없음)에 준다. 없으면 다듬기가 지운 문장이라 버린다
                int low = -1;
                for (int p = i - 1; p >= 0 && low < 0; p--)
                {
                    low = lastOwner[p];
                }
                int high = -1;
                for (int p = i + 1; p < before.Count && high < 0; p++)
                {
                    high = firstOwner[p];
                }
                if (high < 0)
                {
                    high = after.Count;
                }
                var takers = new List<int>();
                for (int j = low + 1; j < high; j++)
                {
                    if (aligned[j] == 0)
                    {
                        takers.Add(j);
                    }
                }
                foreach (int j in takers)
                {
                    found[j].Add(new KeyValuePair<int, string>(i, before[i].Trim()));
                }
            }
            var pieces = new List<string>[after.Count];
            for (int j = 0; j < after.Count; j++)
            {
                found[j].Sort((a, b) => a.Key.CompareTo(b.Key)); // 고친 문장마다 고치기 전 문장 하나에서 조각 하나라 번호가 겹치지 않는다
                pieces[j] = found[j].ConvertAll(piece => piece.Value);
            }
            return pieces;
        }

        // said: 어미를 고쳤으면 고치기 전 대사, 아니면 null. keptSaid: 그 가운데 남긴 문장마다의 고치기 전 글 (OutputCheck.KeptSourcesBeforeSpeechFix, 고치지 않았으면 null).
        // replacingAsk: 흐려진 안부의 부탁을 바꿔 넣은 대사를 다시 검사하는 중 (또 바꾸지 않는다)
        private OutputCheck Inspect(string raw, ReactionRequest request, out string said, out List<string> keptSaid, bool replacingAsk)
        {
            said = null;
            keptSaid = null;
            Dictionary<string, object> json;
            string jsonError;
            bool truncated;
            if (!TryReadObject(raw, out json, out jsonError, out truncated))
            {
                return Fail(OutputProblem.NotJson, jsonError, null, null, null);
            }

            string action = Text(json, "action").Trim();
            string target = Text(json, "target").Trim();
            // 행동·대상이 하나뿐인 요청은 모델이 그 칸을 적지 않는다(PromptAssembler 의 출력 모양). 비어 있으면 후보로 채운다 (run.py 의 evaluate 와 같다)
            if (action.Length == 0 && request.Candidates != null && request.Candidates.Count == 1)
            {
                action = request.Candidates[0].ActionId;
            }
            if (target.Length == 0 && request.Candidates != null)
            {
                List<string> onlyTargets = new List<string>();
                foreach (ActionCandidate c in request.Candidates)
                {
                    if (c != null && c.ActionId == action && c.TargetIds != null)
                    {
                        foreach (string t in c.TargetIds)
                        {
                            if (!onlyTargets.Contains(t))
                            {
                                onlyTargets.Add(t);
                            }
                        }
                    }
                }
                if (onlyTargets.Count == 1)
                {
                    target = onlyTargets[0];
                }
                else if (onlyTargets.Count == 0 && HasCandidateWithoutTargets(request, action))
                {
                    target = NpcTargets.None; // 대상이 없는 행동(인사 등)은 'none' — 다른 후보에 대상이 있어도 모델이 target 칸을 비우면 이것으로 채운다
                }
            }
            string line = CleanLine(Text(json, "line"));
            // 이름 짓기: 대사 속 이름을 자리 표시로 (Check 가 되돌린다). 읽은 대사 값에서만 바꾼다 — 모델 출력 전체에서 바꾸면 이름이 JSON 키('line')나
            // 행동 ID('like_name')의 일부일 때('in'·'na' — 서버는 영문 이름도 받는다) 키·행동이 깨져 모든 대사가 거절됐다 (2026-12-01 점검)
            // 길이에 맞춰 자르는 것은 띄울 대사(이름을 되돌린 대사)로 한다(FitShown) — 가린 대사의 길이는 이름 길이만큼 다르다
            string spoken = NpcNaming.SpokenName(request);
            if (spoken != null)
            {
                line = NpcNaming.Masked(line, spoken, request.FindFact(NpcFactKeys.NameEcho));
            }
            string rawLine = line; // 말투 다듬기 전 (탓하는 말을 '네가'를 지우기 전에도 본다)
            Persona persona = personas != null ? personas.Find(request.RelicId) : null;
            // 주인 장면: 대화 기억도 마지막 관리 사실도 없는데 '오랜만'이라고 하면 지어낸 말이다
            bool hasRecord = (request.Memory != null && request.Memory.Count > 0)
                    || request.FindFact(NpcFactKeys.LastCareDaysAgo) != null
                    || request.FindFact(NpcFactKeys.VisitDays) != null;
            if (NormalizeSpeech && persona != null)
            {
                bool noRecord = NpcLineChecks.NoRecordApplies(request.Input == NpcInputs.Visit, hasRecord, request.Situation);
                // 첫 낱말 앞에 붙은 글자를 뗀다 ("후훨씬" → "훨씬", 2026-12-04 시험 S33 #4)
                string started = NpcLineChecks.FixStarterPrefix(line, PromptAssembler.Starter(request));
                List<string> keptSource;
                int fitLimit = FitLimitFor(request);
                // 관리 감사의 남길 문장: 아래 마지막 검사(내용·인사말뿐·첫 낱말뿐·대사 안 반복·최근 대사 반복)를 통과하는 것만 고른다 (ThanksPasses)
                Func<string, bool> thanksUsable = finished => ThanksPasses(finished, rawLine, action, target, truncated, spoken, fitLimit, request, persona);
                string fixedLine = SpeechFixed(started, action, request, persona, noRecord, 0, thanksUsable, fitLimit, out keptSource);
                // '오랜만'을 바꿔 넣은 말 때문에 최근 대사와 같아졌으면 다른 말을 넣는다 (늘 "반가워"면 다른 인사들이 같은 대사로 모인다, 2026-11-18 22:16 시험).
                // 기록 없는 장면의 인사말(NoRecordGreetings)과 꾸밈말 '오랜만에' 자리의 말(ThisWayWords — 방문 기록 장면도, 2026-12-09)을 같은 번호로 바꾼다.
                // 견주는 것은 길이에 맞춰 줄인 뒤의 대사(마지막 반복 검사와 같은 글)이고, 인사에 지어낸 사정이 남는 말은 건너뛴다 (CodeRabbit 리뷰)
                bool fixesAbsence = noRecord || request.FindFact(NpcFactKeys.VisitDays) != null;
                if (fixesAbsence && NpcLineChecks.HasLongAbsenceWord(line) && request.RecentLines != null && request.RecentLines.Count > 0
                        && NpcLineChecks.FindSimilar(AsShown(FitShown(fixedLine, fitLimit, truncated, spoken) ?? fixedLine, rawLine, action, request, persona, fitLimit), request.RecentLines).HasValue)
                {
                    for (int variant = 1; variant < NpcLineChecks.AbsenceVariants; variant++)
                    {
                        List<string> otherKept;
                        string other = SpeechFixed(started, action, request, persona, noRecord, variant, thanksUsable, fitLimit, out otherKept);
                        if (other == fixedLine)
                        {
                            continue; // 이 번호로도 같은 대사 (바꿔 넣을 '오랜만'이 그 말이 아니다)
                        }
                        string otherFitted = string.IsNullOrEmpty(other) ? other : FitShown(other, fitLimit, truncated, spoken);
                        if (otherFitted == null)
                        {
                            continue; // 길이에 맞지 않는 말은 고르면 뒤에서 TooLong 으로 걸린다 (CodeRabbit 리뷰)
                        }
                        // 인사말뿐이면 뒤에서 부르는 말이 붙는다 — 붙인 대사로 견주어야 "반가워!" → "반가워, 발굴자!"가 최근 대사와 같아지는 것을 미리 안다 (CodeRabbit 리뷰)
                        if (NpcLineChecks.GreetingProbe(otherFitted, action) == null
                                && !NpcLineChecks.FindSimilar(AsShown(otherFitted, rawLine, action, request, persona, fitLimit), request.RecentLines).HasValue)
                        {
                            fixedLine = other;
                            keptSource = otherKept;
                            break;
                        }
                    }
                }
                if (fixedLine != line)
                {
                    said = line;
                    keptSaid = keptSource;
                    line = fixedLine;
                }
            }

            // 흐려진 안부: 코드가 정한 사실 문장(이미 한 말) + 모델의 부탁 문장. 한 문장 줄이기는 모델이 쓴 부분에만 했다.
            // 모델이 안부 답하기를 골랐을 때만 붙이고 부탁을 채운다 — 다른 행동(인사)에 붙이면 부탁하는 인사인데 결과는 AsksCare 가 아니다 (Copilot 리뷰)
            string linePrefix = NpcActions.AsksCare(request, action) ? PromptAssembler.LinePrefix(request) : null;
            if (linePrefix != null && line.Length > 0)
            {
                // 모델의 부분에 부탁이 없거나 사실이 둘이면 거르고 다시 만들지 않고 코드가 부탁 문장을 채운다 (2026-11-17 22:07 시험)
                if (!NpcLineChecks.IsCleanAsk(line))
                {
                    line = PromptAssembler.AskFallback(request);
                }
                line = linePrefix + " " + line;
            }
            ActionCandidate candidate = null;
            if (request.Candidates != null)
            {
                foreach (ActionCandidate c in request.Candidates)
                {
                    if (c != null && c.ActionId == action)
                    {
                        candidate = c;
                        break;
                    }
                }
            }
            if (candidate == null)
            {
                return Fail(OutputProblem.UnknownAction, "후보에 없는 행동 '" + action + "'", action, target, line);
            }
            List<string> targets = candidate.TargetIds != null && candidate.TargetIds.Count > 0
                    ? candidate.TargetIds
                    : new List<string> { NpcTargets.None };
            if (!targets.Contains(target))
            {
                return Fail(OutputProblem.TargetMismatch,
                        "'" + action + "' 의 대상이 아닌 '" + target + "' (허용: " + string.Join(", ", targets.ToArray()) + ")",
                        action, target, line);
            }

            if (line.Length == 0)
            {
                return Fail(OutputProblem.EmptyLine, "대사가 비어 있다", action, target, line);
            }
            if (line.IndexOf('\n') >= 0 || line.IndexOf('\r') >= 0)
            {
                return Fail(OutputProblem.Newline, "대사에 줄바꿈이 있다", action, target, line);
            }
            int limit = FitLimitFor(request);
            string fitted = FitShown(line, limit, truncated, spoken);
            if (fitted == null)
            {
                int shownLength = spoken == null ? line.Length : line.Replace(NpcNaming.Placeholder, spoken).Length;
                string why = truncated
                        ? "토큰 한도에서 끊겼고 " + limit + "자 안에 끝난 문장이 없다 (" + shownLength + "자까지 나옴)"
                        : "첫 문장부터 제한을 넘는다 (" + shownLength + "자, 제한 " + limit + "자)";
                return new OutputCheck(OutputProblem.TooLong, why, action, target, line, line, truncated);
            }
            OutputCheck content = ContentCheck(fitted, rawLine, action, target, line, truncated, request, persona);
            if (content != null)
            {
                return content;
            }
            if (persona != null)
            {
                if (Array.IndexOf(PlainCheckedActions, action) >= 0 && NpcLineChecks.Core(fitted).Length < MinGreetingCore)
                {
                    // 인사("왔구나!", "어서 와.")는 버리지 않고 지금 상대를 부르는 말을 붙여 쓴다 — "왔구나, 하늘아!" (2026-11-26 기기 시험: 탭 인사 실패의 한 갈래).
                    // 붙인 대사도 아래의 반복 검사를 거친다. 감사(thank_*)는 붙여도 고마운 까닭이 없어 그대로 거른다
                    string called = CompletePlain(fitted, rawLine, action, request, persona, limit);
                    if (called == null)
                    {
                        return new OutputCheck(OutputProblem.TooPlain, "인사말뿐 '" + fitted + "'", action, target, fitted, line, truncated);
                    }
                    said = said ?? fitted; // 메모에 "다듬어 바로 씀 ('왔구나!' → '왔구나, 하늘아!')"로 남는다
                    if (line == fitted)
                    {
                        line = called; // 자르지 않은 대사면 붙인 것을 자른 것으로 적지 않는다 (잘랐으면 모델이 쓴 전체 대사를 그대로 둔다)
                    }
                    fitted = called;
                }
            }
            // 대사가 프롬프트의 첫 낱말뿐이다 (2026-12-04 시험: 첫 낱말 '자주'·'반가워'만 낸 손님 단골 인사, '마음껏 둘러봐'만 낸 손님 인사가 그대로 띄워졌다 — 할 일이 빠진 말).
            // 인사말뿐인 짧은 인사는 위에서 부르는 말을 붙이거나 걸렀다. 걸리면 SLM 생성기가 다음 첫 낱말로 다시 만든다. run.py 의 starter_only 와 같다
            string starter = persona != null ? PromptAssembler.Starter(request) : null;
            if (starter != null && NpcLineChecks.Core(fitted) == NpcLineChecks.Core(starter))
            {
                return new OutputCheck(OutputProblem.TooPlain, "첫 낱말만 씀 '" + fitted + "'", action, target, fitted, line, truncated);
            }
            string repeatedWord = persona != null ? NpcLineChecks.InnerRepeat(fitted) : null;
            if (repeatedWord != null)
            {
                return new OutputCheck(OutputProblem.InnerRepeat, "한 대사 안의 반복 '" + repeatedWord + "'", action, target, fitted, line, truncated);
            }
            // 흐려진 안부: 코드가 정한 앞 문장("마지막 관리가 9일 전이었어.")까지 포함한 전체 대사로 견준다 — 앞 문장이 같으면 부탁 부분끼리(앞 문장만 같아 거르던 것을 막는다),
            // 앞 문장이 다르면 전체끼리. 예전에는 늘 부탁 부분만 견주어, 앞 문장이 달라 다른 대사인데도 '반복'으로 걸렀다 (PromptAssembler.SimilarLine, 2026-11-24)
            KeyValuePair<string, string>? same = PromptAssembler.FindRepeat(fitted, request.RecentLines);
            if (same.HasValue && linePrefix != null && !replacingAsk)
            {
                // 흐려진 안부의 부탁 부분이 최근 대사와 같으면, 버리고 기본 대사로 넘어가는 대신 코드의 부탁 문장 중 최근 대사와 겹치지 않는 것으로 바꾼다 (2026-11-25).
                // 부탁은 첫 낱말 + '닦아/깨워 줄래' 꼴이라 모델이 써도 코드가 채운 것(AskFallback, 모델이 부탁을 빼먹었을 때 이미 쓰는 문장)과 다르지 않다.
                // 기본 대사로 넘어가면 그 상황의 기본 대사가 둘뿐이라 오히려 같은 대사가 잦다 (2026-11-25 PC 시험 S03 #4: 부탁 부분까지 같아 기본 대사).
                // 바꾼 대사는 모델이 쓴 것처럼 처음부터 모든 검사(길이·호칭·금칙어·반복…)를 다시 거쳐, 통과한 첫 것만 쓴다. 다 걸리면 반복으로 거른다.
                // 다듬기(LineBeforeSpeechFix)·자르기(FullLine)는 바꾼 대사의 것으로 두고, 모델이 쓴 대사와 겹친 최근 대사는 메모(Detail)에 따로 남긴다
                string modelLine = said ?? rawLine; // 모델이 쓴 그대로 (다듬기 전)
                foreach (string ask in PromptAssembler.AskFallbackCandidates(request, linePrefix, request.RecentLines, limit))
                {
                    string replacedSaid;
                    List<string> replacedKept;
                    OutputCheck replaced = Inspect(AskJson(action, target, ask), request, out replacedSaid, out replacedKept, true);
                    if (replaced.IsValid)
                    {
                        said = replacedSaid;
                        keptSaid = replacedKept;
                        return new OutputCheck(OutputProblem.None,
                                OutputCheck.AskReplacedNote + " ('" + modelLine + "' → '" + replaced.Line + "', 겹친 최근 대사 '" + same.Value.Key + "')",
                                replaced.ActionId, replaced.TargetId, replaced.Line, replaced.FullLine, truncated);   // 토큰 한도에 끊겼는지는 모델 출력의 것 (run.py 와 같다)
                    }
                }
            }
            if (same.HasValue)
            {
                return new OutputCheck(OutputProblem.Repeated, "최근 대사 '" + same.Value.Key + "' 와 같음 (" + same.Value.Value + ")",
                        action, target, fitted, line, truncated);
            }
            return new OutputCheck(OutputProblem.None, null, action, target, fitted, line, truncated);
        }

        private static bool IsThanks(string action)
        {
            return action == NpcActions.ThankCalm || action == NpcActions.ThankJoyful;
        }

        /// <summary>
        /// 관리 감사에서 남길 문장 후보(finished — 다듬기를 마친 글)가 Inspect 의 마지막 검사를 통과하는지. 검사는 Inspect 의 차례 그대로다:
        /// 길이 맞추기(FitShown) → 내용 검사(ContentCheck) → 인사말뿐(감사는 부르는 말을 붙이지 않아 걸린다) → 첫 낱말뿐 → 대사 안 반복 → 최근 대사 반복(FindRepeat).
        /// 후보마다 같은 앞 검사(JSON·행동·대상·빈 대사·줄바꿈)는 고르는 일과 상관없어 보지 않는다. run.py 의 evaluate 가 keep_thanks_sentences 에 주는 thanks_usable 과 같다.
        /// </summary>
        private bool ThanksPasses(string finished, string rawLine, string action, string target, bool truncated, string spoken, int limit, ReactionRequest request, Persona persona)
        {
            string fitted = FitShown(finished, limit, truncated, spoken);
            if (string.IsNullOrEmpty(fitted) || ContentCheck(fitted, rawLine, action, target, finished, truncated, request, persona) != null)
            {
                return false;
            }
            if (persona != null && Array.IndexOf(PlainCheckedActions, action) >= 0 && NpcLineChecks.Core(fitted).Length < MinGreetingCore)
            {
                return false;
            }
            string starter = persona != null ? PromptAssembler.Starter(request) : null;
            if (starter != null && NpcLineChecks.Core(fitted) == NpcLineChecks.Core(starter))
            {
                return false;
            }
            if (persona != null && NpcLineChecks.InnerRepeat(fitted) != null)
            {
                return false;
            }
            return !PromptAssembler.FindRepeat(fitted, request.RecentLines).HasValue;
        }

        /// <summary>
        /// 인사말뿐인 인사(greet·wander_greet)에 지금 상대를 부르는 말을 붙인 대사. 붙일 수 없거나, 붙인 대사가 부르는 말이 들여올 수 있는 문제에 걸리면 null.
        /// 붙인 대사는 모델이 쓴 대사와 같은 내용 검사(ContentCheck)를 모두 거친다: 금칙어('바보'), 호칭 규칙, 영문·가나·한자('Alice'), 자기 이름, 말투('셔니') 등.
        /// 바꿔 넣을 말 고르기(AsShown)와 마지막 검사가 같은 함수를 쓴다. run.py 의 complete_plain 과 같다 (CodeRabbit 리뷰).
        /// </summary>
        private string CompletePlain(string fitted, string rawLine, string action, ReactionRequest request, Persona persona, int limit)
        {
            if (action != NpcActions.Greet && action != NpcActions.WanderGreet)
            {
                return null; // 감사(thank_*)는 붙여도 고마운 까닭이 없어 그대로 거른다
            }
            if (!NpcLineChecks.IsGreetingWord(fitted))
            {
                return null; // 첫 낱말 토막("이렇게")에 붙이면 "이렇게, 발굴자!"가 된다 (2026-12-04)
            }
            string called = NpcLineChecks.CallPlain(fitted, request.AddressName, limit);
            // 붙인 대사도 모델이 쓴 대사와 같은 내용 검사(ContentCheck)를 모두 거친다 — 하나라도 걸리면 붙이지 않는다
            if (called == null || NpcLineChecks.Core(called).Length < MinGreetingCore || ContentCheck(called, rawLine, action, null, called, false, request, persona) != null)
            {
                return null;
            }
            return called;
        }

        // 마지막 반복 검사가 견줄 대사: 인사말뿐이면 부르는 말을 붙인 것 (붙일 수 없으면 그대로 — 뒤에서 인사말뿐으로 걸린다)
        private string AsShown(string fitted, string rawLine, string action, ReactionRequest request, Persona persona, int limit)
        {
            if (string.IsNullOrEmpty(fitted) || Array.IndexOf(PlainCheckedActions, action) < 0 || NpcLineChecks.Core(fitted).Length >= MinGreetingCore)
            {
                return fitted;
            }
            return CompletePlain(fitted, rawLine, action, request, persona, limit) ?? fitted;
        }

        /// <summary>
        /// 내보낼 대사(fitted)의 내용 검사: 발견 어미·인사 사정·금칙어·외국어·부탁·오타·끊긴 말·기록·상황 옮김·시간대·호칭·주체·페르소나 옮김·자기 이름·솜씨 칭찬·말투.
        /// 걸리면 그 결과, 통과하면 null. 모델이 쓴 대사와, 인사말뿐인 인사에 부르는 말을 붙인 대사(CompletePlain)가 <b>같은 검사</b>를 거치게 한 곳에 모았다 —
        /// 붙인 대사에 검사를 하나씩 더하다 보면 빠진 것이 생겼다 (CodeRabbit·Copilot 리뷰: 영문 닉네임 'Alice', 도깨비 이름과 같은 닉네임, 말투 검사가 막는 닉네임 '셔니').
        /// rawLine 은 말투 다듬기 전 대사 (탓하는 말·설명문은 다듬기 전에도 본다). run.py 의 content_problem 과 같다.
        /// </summary>
        private OutputCheck ContentCheck(string fitted, string rawLine, string action, string target, string line, bool truncated, ReactionRequest request, Persona persona)
        {
            string discovered = NpcLineChecks.DiscoveryEnding(fitted, action);
            if (discovered != null)
            {
                return new OutputCheck(OutputProblem.WrongSubject, "자기 이야기에 발견 어미(~구나) '" + discovered + "'", action, target, fitted, line, truncated);
            }
            string probe = NpcLineChecks.GreetingProbe(fitted, action);
            if (probe != null)
            {
                return new OutputCheck(OutputProblem.WrongHistory, "인사에 지어낸 사정·캐묻기 '" + probe + "' ← '" + fitted + "'", action, target, fitted, line, truncated);
            }
            ForbiddenMatch bad = filter.Find(fitted);
            if (bad == null && NormalizeSpeech)
            {
                // 말투 다듬기가 '네가'를 지우면 "네가 관리를 안 해줘서"의 탓하는 말이 문장으로 안 보인다 — 다듬기 전 대사로도 '지나친 퉁명스러움·무시' 묶음(cold)을 본다.
                // 설명문(narration)도 같다: "발굴자가 그림을 그리고 있다."에서 '발굴자가'를 지우면 주어가 없어 설명문 규칙에 안 걸린다. 다듬기 전 대사에서 걸린
                // 설명문이 내보낼 대사에 남아 있을 때만 거른다 (앞 문장만 남겨 그 문장이 빠졌으면 통과, CodeRabbit 리뷰)
                string fittedCore = NpcLineFilter.Normalize(fitted);
                foreach (ForbiddenMatch rawHit in filter.FindAll(rawLine))
                {
                    // 주인 장면에서 주인을 '손님'이라 부른 말도 다듬기 전 대사로 본다: 다듬기가 '손님'을 '친구'로 바꿔 "아침에 이렇게 반가운 친구가 있을 줄이야!"
                    // (2026-12-05 13:20 시험 S24 #1)가 띄워졌다. 손님→친구는 구경 온 친구를 부르는 손님 장면의 말이다. run.py 의 GUEST_HIT 과 같다
                    bool ownerAsGuest = request.Mode == InteractionMode.Owner && rawHit.GroupId == "demeaning_address" && rawHit.Text.StartsWith(GuestHit, StringComparison.Ordinal);
                    if (rawHit.GroupId == "cold" || ownerAsGuest || (rawHit.GroupId == "narration" && NpcLineChecks.NarrationKept(rawHit.Text, fittedCore)))
                    {
                        bad = rawHit;
                        break;
                    }
                }
            }
            if (bad != null)
            {
                return new OutputCheck(OutputProblem.Forbidden, "금칙어 " + bad, action, target, fitted, line, truncated);
            }
            if (NpcLineChecks.HasForeign(fitted))
            {
                return new OutputCheck(OutputProblem.Foreign, "영문·가나·한자가 섞임 '" + fitted + "'", action, target, fitted, line, truncated);
            }
            // 정화 부탁(AsksCare)으로 나갈 대사는 꼭 부탁을 담는다 — 고른 행동으로 본다. 후보가 섞여 프롬프트가 부탁을 시키지 않았어도(앞 문장 없음) 안부 답하기를 골랐으면 요구한다
            bool asksCare = NpcActions.AsksCare(request, action);
            if (asksCare && !NpcLineChecks.HasAsk(fitted))
            {
                return new OutputCheck(OutputProblem.MissingAsk, "닦아 달라는 부탁이 없다 '" + fitted + "'", action, target, fitted, line, truncated);
            }
            if (asksCare && NpcLineChecks.MixedAskFacts(fitted))
            {
                return new OutputCheck(OutputProblem.WrongHistory, "상태와 며칠 전을 함께 말함 '" + fitted + "'", action, target, fitted, line, truncated);
            }
            string typo = NpcLineChecks.Typo(fitted);
            if (typo != null)
            {
                return new OutputCheck(OutputProblem.Typo, "오타 '" + typo + "'", action, target, fitted, line, truncated);
            }
            // 문장 끝 '-다'와 받침에 맞지 않는 조사 (2026-12-05, run.py 의 plain_da_ending·wrong_particle 과 같은 자리)
            string plainDa = NpcLineChecks.PlainDaEnding(fitted, request.AddressName);
            if (plainDa != null)
            {
                return new OutputCheck(OutputProblem.SpeechMismatch, "'-다'로 끝난 문장 '" + plainDa + "'", action, target, fitted, line, truncated);
            }
            var nouns = new List<string> { NpcAddress.Stranger, "친구", request.AddressName, request.Nickname };
            if (persona != null)
            {
                nouns.Add(persona.name);
                if (persona.ownThings != null)
                {
                    nouns.AddRange(persona.ownThings);
                }
            }
            string particle = NpcLineChecks.WrongParticle(fitted, nouns);
            if (particle != null)
            {
                return new OutputCheck(OutputProblem.Typo, "조사가 받침과 맞지 않음 '" + particle + "'", action, target, fitted, line, truncated);
            }
            string stacked = NpcLineChecks.StackedSubject(fitted, nouns);
            if (stacked != null)
            {
                return new OutputCheck(OutputProblem.Incomplete, "주어가 겹침(사이의 말이 빠짐) '" + stacked + "'", action, target, fitted, line, truncated);
            }
            string dangling = NpcLineChecks.IncompleteEnding(fitted, request.AddressName);
            if (dangling != null)
            {
                return new OutputCheck(OutputProblem.Incomplete, "문장이 끝나지 않음 '" + dangling + "'", action, target, fitted, line, truncated);
            }
            // 부호를 뺀 글자가 MinGreetingCore 보다 짧은 말("어흠."·"발굴자!")은 뒤의 인사말뿐 검사(TooPlain)가 본다 (run.py 와 같다)
            if (NpcLineChecks.Core(fitted).Length >= MinGreetingCore && NpcLineChecks.EmptyContent(fitted, request.AddressName))
            {
                return new OutputCheck(OutputProblem.Incomplete, "감탄사·부르는 말뿐 '" + fitted + "'", action, target, fitted, line, truncated);
            }
            string doubled = NpcLineChecks.DoubleAdverb(fitted);
            if (doubled != null)
            {
                return new OutputCheck(OutputProblem.Typo, "꾸밈말이 겹침 '" + doubled + "'", action, target, fitted, line, truncated);
            }
            string conflict = RecordConflict(fitted, request);
            if (conflict != null)
            {
                return new OutputCheck(OutputProblem.WrongHistory, "기록과 어긋남 '" + conflict + "'", action, target, fitted, line, truncated);
            }
            // 지난 대화 안부는 떠올림 문장을 뺀 상황과 견준다 — 기억의 일을 말하는 것이 할 일이다 (S14 가 요약과 10자 넘게 같다고 거의 늘 기본 대사였다). run.py 의 game_problem 과 같다
            string situation = request.Memory != null && request.Memory.Count > 0 ? PromptAssembler.DropRecallSentence(request.Situation) : request.Situation;
            string copied = NpcLineChecks.CopiedFromSituation(fitted, situation, request.AddressName);
            if (copied != null)
            {
                return new OutputCheck(OutputProblem.SituationCopy, "상황 문장을 옮김 '" + copied + "'", action, target, fitted, line, truncated);
            }
            string timeWord = NpcLineChecks.TimeContradiction(fitted, request.FindFact(NpcFactKeys.TimeOfDay));
            if (timeWord != null)
            {
                return new OutputCheck(OutputProblem.WrongTime, "지금 시간대와 어긋남 '" + timeWord + "' (지금 시간대: "
                        + (request.FindFact(NpcFactKeys.TimeOfDay) ?? "알 수 없음") + ")", action, target, fitted, line, truncated);
            }
            string addressWord = NpcLineChecks.AddressContradiction(fitted, request.Nickname, request.Familiar);
            if (addressWord != null)
            {
                return new OutputCheck(OutputProblem.WrongAddress, "호칭이 규칙과 다름 '" + addressWord + "' (부를 이름: " + request.AddressName + ")",
                        action, target, fitted, line, truncated);
            }
            string friend = request.Mode == InteractionMode.Owner ? NpcLineChecks.OwnerAsFriend(fitted, request.AddressName) : null;
            if (friend != null)
            {
                return new OutputCheck(OutputProblem.WrongAddress, "호칭이 규칙과 다름 '" + friend + "' (부를 이름: " + request.AddressName + ")",
                        action, target, fitted, line, truncated);
            }
            string reversedCall = NpcLineChecks.ReversedCall(fitted, request.AddressName);
            if (reversedCall != null)
            {
                return new OutputCheck(OutputProblem.WrongSubject, "호칭 주체가 뒤바뀜 '" + reversedCall + "'", action, target, fitted, line, truncated);
            }
            string thirdPerson = NpcLineChecks.PlayerThirdPerson(fitted, request.AddressName);
            if (thirdPerson != null)
            {
                return new OutputCheck(OutputProblem.WrongSubject, "플레이어를 남 얘기하듯 부름 '" + thirdPerson + "'", action, target, fitted, line, truncated);
            }
            if (persona != null)
            {
                string personaCopy = NpcLineChecks.CopiedFromPersona(fitted, persona);
                if (personaCopy != null)
                {
                    return new OutputCheck(OutputProblem.PersonaCopy, "페르소나 설명문을 옮김 '" + personaCopy + "'", action, target, fitted, line, truncated);
                }
                string swapped = NpcLineChecks.RoleSwap(fitted, persona);
                if (swapped != null)
                {
                    return new OutputCheck(OutputProblem.PersonaCopy, "성격 글의 내 몸가짐을 상대가 해 준 일로 말함 '" + swapped + "'", action, target, fitted, line, truncated);
                }
                string dirty = NpcLineChecks.DirtyAfterCare(fitted, action);
                if (dirty != null)
                {
                    return new OutputCheck(OutputProblem.PersonaCopy, "관리받은 직후인데 더럽다고 함 '" + dirty + "'", action, target, fitted, line, truncated);
                }
                if (NpcLineChecks.ContainsSelfName(fitted, persona.name))
                {
                    return new OutputCheck(OutputProblem.SelfName, "자기 이름 '" + persona.name + "'", action, target, fitted, line, truncated);
                }
                // 부르는 말(닉네임 '정령이')은 자기를 남처럼 부른 말이 아니다 — 마디 하나를 차지한 부르는 말을 떼고 본다 (NpcLineChecks.WithoutCall)
                string otherSelf = NpcLineChecks.SelfAsOther(NpcLineChecks.WithoutCall(fitted, request.AddressName));
                if (otherSelf != null)
                {
                    return new OutputCheck(OutputProblem.SelfName, "자기를 남처럼 부름 '" + otherSelf + "'", action, target, fitted, line, truncated);
                }
                // 유물 이름 검사도 부르는 말을 떼고 본다 — 닉네임이 유물 이름에 조사를 붙인 꼴('마패이')이면 부르는 말이 걸렸다 (Copilot 리뷰)
                string relic = NpcLineChecks.RelicAsOther(NpcLineChecks.WithoutCall(fitted, request.AddressName), persona, action);
                if (relic != null)
                {
                    return new OutputCheck(OutputProblem.SelfName, "자기를 남처럼 부름 '" + relic + "'", action, target, fitted, line, truncated);
                }
                string late = NpcLineChecks.LateInterjection(fitted);
                if (late != null)
                {
                    return new OutputCheck(OutputProblem.Incomplete, "감탄사가 말끝에 붙음 '" + late + "'", action, target, fitted, line, truncated);
                }
                string subjectThing = NpcLineChecks.SubjectContradiction(fitted, persona.ownThings);
                if (subjectThing != null)
                {
                    return new OutputCheck(OutputProblem.WrongSubject, "주체가 어긋남 '" + subjectThing + "' (자기 것은 '내 " + subjectThing + "'처럼 말한다)",
                            action, target, fitted, line, truncated);
                }
                string praised = NpcLineChecks.CraftPraise(fitted, action);
                if (praised != null)
                {
                    return new OutputCheck(OutputProblem.WrongSubject, "자기 솜씨를 남의 것처럼 칭찬 '" + praised + "' (자기 것은 '내 ~'라고 말한다)",
                            action, target, fitted, line, truncated);
                }
                string wrong;
                if (!NpcLineChecks.SpeechMatches(fitted, persona.endingHint, out wrong))
                {
                    return new OutputCheck(OutputProblem.SpeechMismatch,
                            (persona.endingHint.label ?? "말투") + " 어미가 아닌 문장 '" + wrong + "'", action, target, fitted, line, truncated);
                }
            }
            return null;
        }

        private static bool HasCandidateWithoutTargets(ReactionRequest request, string action)
        {
            if (request.Candidates != null)
            {
                foreach (ActionCandidate c in request.Candidates)
                {
                    if (c != null && c.ActionId == action && (c.TargetIds == null || c.TargetIds.Count == 0))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// 대사가 방문·마지막 관리·기억 같은 실제 기록과 어긋나는지 (손님: 방문 횟수·최근 방문, 주인: 기록 없는 '오랜만', 며칠 전 낱말). 어긋나는 말이 없으면 null.
        /// 출력 검사와, 미리 만들어 둔 칸 있는 대사를 꺼낼 때(NpcLineCache.TryTakeTemplate)가 같은 기준을 쓴다.
        /// </summary>
        public static string RecordConflict(string line, ReactionRequest request)
        {
            bool hasRecord = (request.Memory != null && request.Memory.Count > 0)
                    || request.FindFact(NpcFactKeys.LastCareDaysAgo) != null
                    || request.FindFact(NpcFactKeys.VisitDays) != null;
            string conflict;
            if (request.Input == NpcInputs.Visit)
            {
                int visits;
                conflict = NpcLineChecks.HistoryContradiction(line,
                        int.TryParse(request.FindFact(NpcFactKeys.VisitCount30d), out visits) ? visits : (int?)null, request.FindFact(NpcFactKeys.VisitDays));
                if (conflict == null)
                {
                    // 3일 전에도 온 친구에게 "오랜만이야"
                    conflict = NpcLineChecks.LongAbsenceContradiction(line, request.FindFact(NpcFactKeys.VisitDays));
                }
            }
            else
            {
                conflict = hasRecord ? null : NpcLineChecks.NoRecordContradiction(line, request.Situation);
            }
            if (conflict == null)
            {
                // "이틀 전"·"어제"·"5일 전"은 자료(마지막 관리·방문한 날·기억·상황 문장)의 실제 기록에 있는 날일 때만 말한다
                conflict = NpcLineChecks.DayRefContradiction(line, RecordedDays(request));
            }
            return conflict;
        }

        // 자료에 적힌 실제 날수: 마지막 관리, 방문한 날, 대화 기억, 상황 문장에 나온 "N일 전"
        private static HashSet<int> RecordedDays(ReactionRequest request)
        {
            var days = new HashSet<int>();
            int last;
            if (int.TryParse(request.FindFact(NpcFactKeys.LastCareDaysAgo), out last))
            {
                days.Add(last);
            }
            foreach (KeyValuePair<string, int> reference in NpcLineChecks.DayRefs(request.FindFact(NpcFactKeys.VisitDays), true))
            {
                days.Add(reference.Value);
            }
            foreach (KeyValuePair<string, int> reference in NpcLineChecks.DayRefs(request.Situation, true))
            {
                days.Add(reference.Value);
            }
            if (request.Memory != null)
            {
                foreach (MemoryEntry memory in request.Memory)
                {
                    if (memory != null)
                    {
                        days.Add(memory.DaysAgo);
                    }
                }
            }
            return days;
        }

        /// <summary>
        /// 제한 안에 드는 앞 문장들만 남긴다. 첫 문장부터 넘치면 null. 끊긴 대사(truncated)는 끝나지 않은 마지막 조각을 버린다.
        /// run.py 의 fit_sentences 와 같다.
        /// </summary>
        public static string FitSentences(string line, int limit, bool truncated)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            List<int> ends = SentenceEnds(line);
            if (!truncated && (ends.Count == 0 || ends[ends.Count - 1] < line.TrimEnd().Length))
            {
                ends.Add(line.Length); // 문장 부호 없이 끝난 마지막 문장
            }
            string fitted = null;
            foreach (int end in ends)
            {
                string piece = line.Substring(0, end).TrimEnd();
                if (piece.Length > limit)
                {
                    break;
                }
                if (piece.Length > 0)
                {
                    fitted = piece;
                }
            }
            return fitted ?? FitClause(line, limit);
        }

        /// <summary>쉼표로 자른 앞 마디의 최소 글자 수 (부호·띄어쓰기를 뺀 글자).</summary>
        public const int ClauseMinChars = 5;

        private const string FinalEndings = "어아야워여요죠네군지까다래자";

        /// <summary>
        /// 첫 문장이 길이 제한을 넘을 때, 제한 안에 드는 가장 긴 앞 마디(쉼표 앞)가 끝난 말이면 그것만 쓴다. 없으면 null (TooLong).
        /// 끝난 말은 끝 글자가 어미(어·아·야·워·여·요·죠·네·군·지·까·다·래·자)이고 ClauseMinChars 글자 이상인 것이다.
        /// 다시 만드는 데 1.5~2초가 더 드는 것을 아끼려는 것이다. run.py 의 fit_clause 와 같다.
        /// </summary>
        private static string FitClause(string line, int limit)
        {
            for (int i = line.Length - 1; i > 0; i--)
            {
                if (line[i] != ',' && line[i] != '，')
                {
                    continue;
                }
                string piece = line.Substring(0, i).TrimEnd();
                // 끝 부호 한 글자를 붙이므로 그 자리를 남긴다 — 예전에는 제한과 길이가 같은 마디에 부호를 붙여 한 글자 넘쳤고, FitShown 이 같은 마디를 되풀이해 멈추지 않았다 (CodeRabbit 리뷰)
                if (piece.Length == 0 || piece.Length + 1 > limit)
                {
                    continue;
                }
                int core = 0;
                foreach (char c in piece)
                {
                    core += char.IsLetterOrDigit(c) ? 1 : 0;
                }
                if (NpcLineChecks.QuoteOpen(piece, piece.Length))
                {
                    continue; // 따옴표가 열린 채 끊긴 마디는 지문("인사하며 '오늘은 …")이다
                }
                if (core >= ClauseMinChars && FinalEndings.IndexOf(piece[piece.Length - 1]) >= 0)
                {
                    // 끝 부호를 붙인다: 버린 뒤 마디의 첫 끝 부호, 없으면 '.' (2026-12-04 23:59 시험: "자주 와줘서 고마워"가 부호 없이 띄워졌다). run.py 의 fit_clause 와 같다
                    char mark = '.';
                    for (int k = i; k < line.Length; k++)
                    {
                        if (".!?~".IndexOf(line[k]) >= 0)
                        {
                            mark = line[k];
                            break;
                        }
                    }
                    // 물음표는 남긴 마디의 끝으로 정한다. 묻는 어미(QuestionEnding)를 보며, 버린 물음의 ?를 평서문에 옮기지 않는다.
                    bool question = QuestionEnding(piece);
                    if (mark == '?' || question)
                    {
                        mark = question ? '?' : '.';
                    }
                    return piece + mark;
                }
            }
            return null;
        }

        // 문장이 끝나는 자리(끝 글자 다음 위치)들 — NpcLineChecks 와 한 규칙이다 (따옴표 안의 부호는 문장 끝이 아니다, 2026-12-04 19:58 시험 S33 #2)
        private static List<int> SentenceEnds(string line)
        {
            return NpcLineChecks.SentenceEnds(line);
        }

        private static OutputCheck Fail(OutputProblem problem, string detail, string action, string target, string line)
        {
            return new OutputCheck(problem, detail, action, target, line);
        }

        // run.py 의 clean_line 과 같다: 앞뒤 공백 → 따옴표 → 공백
        /// <summary>
        /// 마디가 묻는 어미로 끝났는지: '-까·-니·-냐', 그리고 받침 ㄹ 뒤의 '-래'("갈래·놀래·해 볼래"). "그래·노래"의 '래'는 묻는 말이 아니다 (CodeRabbit 리뷰).
        /// run.py 의 question_ending 과 같다.
        /// </summary>
        internal static bool QuestionEnding(string piece)
        {
            if (string.IsNullOrEmpty(piece))
            {
                return false;
            }
            char last = piece[piece.Length - 1];
            if ("까니냐".IndexOf(last) >= 0)
            {
                return true;
            }
            char before = piece.Length >= 2 ? piece[piece.Length - 2] : ' ';
            return last == '래' && before >= '가' && before <= '힣' && (before - 0xAC00) % 28 == 8;
        }

        /// <summary>
        /// 앞뒤 공백과 대사를 감싼 따옴표를 뗀다. 대사 전체를 감싼 짝("'안녕'")과 짝 없는 끝 따옴표("안녕!\"")만 떼고, 첫 낱말을 감싼 따옴표("'몽실이'라니, 정말 좋아!")는 둔다.
        /// 예전에는 앞뒤 따옴표를 따로 떼어 "몽실이'라니"가 됐고, 닫히지 않은 따옴표로 걸렸다 (Copilot 리뷰). run.py 의 clean_line 과 같다.
        /// </summary>
        internal static string CleanLine(string value)
        {
            string s = (value ?? "").Trim();
            while (s.Length > 0)
            {
                char first = s[0];
                char last = s[s.Length - 1];
                if (s.Length >= 2 && Encloses(s))
                {
                    s = s.Substring(1, s.Length - 2).Trim();
                }
                else if (QuoteChars.IndexOf(first) >= 0 && (first == '”' || first == '’' || (NpcLineChecks.QuoteOpen(s, s.Length) && !NpcLineChecks.QuoteOpen(s.Substring(1), s.Length - 1))))
                {
                    s = s.Substring(1).Trim();
                }
                else if (QuoteChars.IndexOf(last) >= 0 && (last == '“' || last == '‘' || (NpcLineChecks.QuoteOpen(s, s.Length) && !NpcLineChecks.QuoteOpen(s, s.Length - 1))
                        || (last == '”' && Count(s, '“') < Count(s, '”')) || (last == '’' && Count(s, '‘') < Count(s, '’'))))
                {
                    s = s.Substring(0, s.Length - 1).Trim();
                }
                else
                {
                    break;
                }
            }
            return s;
        }

        // text 의 첫 따옴표가 마지막 글자에서 닫히는지 ("'안녕'" → true, "'몽실이'라니, 정말 '좋아'" → false)
        private static bool Encloses(string text)
        {
            char first = text[0];
            if (first == '\'' || first == '"')
            {
                return text.IndexOf(first, 1) == text.Length - 1;
            }
            char close = first == '“' ? '”' : first == '‘' ? '’' : '\0';
            if (close == '\0')
            {
                return false;
            }
            int depth = 0;
            for (int i = 0; i < text.Length; i++)
            {
                depth += text[i] == first ? 1 : text[i] == close ? -1 : 0;
                if (depth == 0)
                {
                    return i == text.Length - 1;
                }
            }
            return false;
        }

        private static int Count(string text, char c)
        {
            int n = 0;
            foreach (char ch in text)
            {
                n += ch == c ? 1 : 0;
            }
            return n;
        }

        private static string Text(Dictionary<string, object> json, string key)
        {
            object value;
            if (!json.TryGetValue(key, out value) || value == null)
            {
                return "";
            }
            string text = value as string;
            return text ?? Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 생각 블록을 지우고, 처음 '{' 부터 마지막 '}' 까지를 JSON 객체로 읽는다. 읽지 못했는데 글이 문자열 안에서 끝났으면
        /// (출력 토큰 한도에서 끊김) 문자열과 객체를 닫아 다시 읽고 truncated 를 세운다. run.py 의 parse_json 과 같다.
        /// </summary>
        private static bool TryReadObject(string raw, out Dictionary<string, object> json, out string error, out bool truncated)
        {
            json = null;
            truncated = false;
            string text = StripThink(raw ?? "");
            int start = text.IndexOf('{');
            if (start < 0)
            {
                error = "JSON 객체가 없다";
                return false;
            }
            int end = text.LastIndexOf('}');
            error = "JSON 객체가 없다";
            if (end > start)
            {
                try
                {
                    json = MiniJson.ParseObject(text.Substring(start, end - start + 1));
                    error = null;
                    return true;
                }
                catch (FormatException e)
                {
                    error = "JSON 을 읽지 못했다: " + e.Message;
                }
            }
            string tail = text.Substring(start);
            if (!EndsInString(tail))
            {
                // 대사 문자열을 닫은 뒤 토큰 한도에서 끊겨 객체의 '}' 만 빠진 경우 ("…고마워요!\"" 로 끝남, 2026-11-14 시험 S08 #4)
                try
                {
                    json = MiniJson.ParseObject(tail.TrimEnd() + "}");
                    error = null;
                    return true;
                }
                catch (FormatException)
                {
                    return false;
                }
            }
            try
            {
                json = MiniJson.ParseObject(tail.TrimEnd('\\') + "\"}");
                error = null;
                truncated = true;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        // 글 끝이 JSON 문자열 안인지 (닫히지 않은 따옴표가 있는지)
        private static bool EndsInString(string text)
        {
            bool inside = false;
            bool escaped = false;
            foreach (char c in text)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = inside;
                }
                else if (c == '"')
                {
                    inside = !inside;
                }
            }
            return inside;
        }

        // 생각 모드를 끄지 못한 모델이 <think>…</think> 를 앞에 붙이는 경우. 닫히지 않았으면 끝까지 지운다
        private static string StripThink(string text)
        {
            while (true)
            {
                int open = text.IndexOf("<think>", StringComparison.Ordinal);
                if (open < 0)
                {
                    return text;
                }
                int close = text.IndexOf("</think>", open, StringComparison.Ordinal);
                text = close < 0 ? text.Substring(0, open) : text.Remove(open, close + "</think>".Length - open);
            }
        }
    }

    /// <summary>
    /// 모델 출력만 읽는 작은 JSON 파서. Unity 의 JsonUtility 는 필드가 정해진 클래스로만 읽고 잘못된 JSON 을 알려 주지 않아서 따로 둔다.
    /// 문자열 안의 날것 줄바꿈은 받아 두고(대사 검사에서 줄바꿈으로 거른다), 그 밖에는 표준 JSON 을 따른다.
    /// </summary>
    internal sealed class MiniJson
    {
        private readonly string s;
        private int i;

        private MiniJson(string text)
        {
            s = text;
        }

        public static Dictionary<string, object> ParseObject(string text)
        {
            var parser = new MiniJson(text);
            parser.SkipSpace();
            Dictionary<string, object> result = parser.ReadObject();
            parser.SkipSpace();
            if (parser.i != parser.s.Length)
            {
                throw new FormatException(parser.i + "번째 글자 뒤에 남은 글이 있다");
            }
            return result;
        }

        private object ReadValue()
        {
            SkipSpace();
            if (i >= s.Length)
            {
                throw new FormatException("값이 없다");
            }
            char c = s[i];
            switch (c)
            {
                case '{':
                    return ReadObject();
                case '[':
                    return ReadArray();
                case '"':
                    return ReadString();
                case 't':
                    ReadWord("true");
                    return true;
                case 'f':
                    ReadWord("false");
                    return false;
                case 'n':
                    ReadWord("null");
                    return null;
                default:
                    return ReadNumber();
            }
        }

        private Dictionary<string, object> ReadObject()
        {
            Expect('{');
            var result = new Dictionary<string, object>();
            SkipSpace();
            if (Peek() == '}')
            {
                i++;
                return result;
            }
            while (true)
            {
                SkipSpace();
                string key = ReadString();
                SkipSpace();
                Expect(':');
                result[key] = ReadValue();
                SkipSpace();
                if (Peek() == ',')
                {
                    i++;
                    continue;
                }
                Expect('}');
                return result;
            }
        }

        private List<object> ReadArray()
        {
            Expect('[');
            var result = new List<object>();
            SkipSpace();
            if (Peek() == ']')
            {
                i++;
                return result;
            }
            while (true)
            {
                result.Add(ReadValue());
                SkipSpace();
                if (Peek() == ',')
                {
                    i++;
                    continue;
                }
                Expect(']');
                return result;
            }
        }

        private string ReadString()
        {
            Expect('"');
            var builder = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"')
                {
                    return builder.ToString();
                }
                if (c != '\\')
                {
                    builder.Append(c);
                    continue;
                }
                if (i >= s.Length)
                {
                    break;
                }
                char e = s[i++];
                switch (e)
                {
                    case '"': builder.Append('"'); break;
                    case '\\': builder.Append('\\'); break;
                    case '/': builder.Append('/'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case 'u':
                        int code;
                        if (i + 4 > s.Length
                                || !int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            throw new FormatException("잘못된 \\u 이스케이프");
                        }
                        builder.Append((char)code);
                        i += 4;
                        break;
                    default:
                        throw new FormatException("잘못된 이스케이프 \\" + e);
                }
            }
            throw new FormatException("문자열이 닫히지 않았다");
        }

        private double ReadNumber()
        {
            int start = i;
            while (i < s.Length && "+-.0123456789eE".IndexOf(s[i]) >= 0)
            {
                i++;
            }
            double value;
            if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                throw new FormatException(start + "번째 글자에 알 수 없는 값");
            }
            return value;
        }

        private void ReadWord(string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0)
            {
                throw new FormatException(i + "번째 글자에 알 수 없는 값");
            }
            i += word.Length;
        }

        private void Expect(char c)
        {
            if (Peek() != c)
            {
                throw new FormatException(i + "번째 글자에 '" + c + "' 가 와야 한다");
            }
            i++;
        }

        private char Peek()
        {
            return i < s.Length ? s[i] : '\0';
        }

        private void SkipSpace()
        {
            while (i < s.Length && char.IsWhiteSpace(s[i]))
            {
                i++;
            }
        }
    }
}
