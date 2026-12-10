using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Jamkkaebi.Npc
{
    /// <summary>
    /// 이름 짓기 반응의 규칙. 주인이 지어 준 이름이 서버의 금칙어 검사를 통과해 저장되면(PATCH /api/relics/{relicId}/spirit-name 성공 — 서버는 공통 금칙어 중
    /// 해로운 말(blocksNames 묶음)이 든 이름을 거절한다), 도깨비가 그 이름을 받아 기뻐하는 말을 한다.
    /// 목적은 다른 반응과 같다 — 주인이 도깨비에게 정이 들게 하는 것. 어떤 이름이든 밀어내거나 평가하지 않고 기뻐한다.
    ///
    /// <para>무엇을 말할지는 AI 가 아니라 이 규칙이 정한다 (작은 모델은 이름에서 기뻐할 거리를 스스로 찾지 못한다).</para>
    /// <list type="bullet">
    /// <item>바뀐 꼴(<see cref="Change"/>): 처음 지어 줌 · 새 이름으로 바꿈 · 원래 이름으로 되돌림. 이름이 그대로면 반응하지 않는다.</item>
    /// <item>기뻐할 거리(<see cref="Hook"/>): 주인의 닉네임이 들어 있음 · 내 것(ownThings)이나 생김새·성격(looks)을 닮음 · 소리가 되풀이됨 · 짧음 · 긺.</item>
    /// <item>닮은 이름이면 그 닮은 것과 이름을 잇는 할 일(EchoTasks)을 주고, 닮은 것을 말한 대사만 쓴다(<see cref="MissingThingIn"/>, 2026-12-09) —
    /// 미리 만든 것은 닮은 것 칸이 있는 견본만(NpcLineCache), 모델은 말하지 않으면 한 번 더 만들고(SlmReactionGenerator) 그래도 아니면 닮은 것을 넣은 기본 대사.
    /// 아무것도 닮지 않은 이름에는 도깨비의 것을 싣지 않고 미리 만든 보통 대사를 쓴다.</item>
    /// <item>이름은 모델이 제 말로 부른다(프롬프트의 '받은 이름'). 2026-11-30 Kanana 시험에서 모델은 거의 늘 이름을 스스로 넣었고, 코드가 붙이던 앞 문장("새 이름, '…'!")은
    /// 같은 이름을 두 번 말하게 해 어색했다 — 그래서 뺐다. 검사는 그 이름을 자리 표시(<see cref="Placeholder"/>)로 바꿔 보고 띄울 때 되돌린다.</item>
    /// <item>원래 이름으로 되돌리면 반가운 인사("다시 만나서 반가워")가 아니라 원래 이름도 좋다는 마음을 말한다 — 인사 낱말은 출력 검사가 거른다(<see cref="GreetingIn"/>).</item>
    /// <item>이름을 지어 준 일 자체에 반응한다(2026-12-08): 할 일·첫 낱말에 고마움을 주지 않고, 받은 이름을 입에 올리지 않은 대사(<see cref="MissingNameIn"/>)와
    /// 이름을 빼면 고맙다는 말뿐인 대사(<see cref="ThanksOnlyIn"/>)는 거른다 — 관리 감사("고마워, 덕분에 맑아졌어")와 구분되지 않았다.</item>
    /// <item>이름을 받은 일은 대화 기억에 남기지 않는다 — 안부에서 지난 대화로 꺼내지 않는다(2026-11-30 결정).</item>
    /// <item>서버가 저장한 이름은 부른다. 날씨·작별 같은 대사 품질용 금칙어에 닿는 이름('소나기')도 사용자가 지은 이름이라 부른다.
    /// 부르지 않는 것(<see cref="Usable"/>)은 서버와 목록이 어긋나 해로운 말이 든 이름이 왔을 때, 따옴표·꺾쇠·제어 문자가 있을 때뿐이다 — 그때도 이름 없이 기뻐한다.</item>
    /// </list>
    /// </summary>
    public static class NpcNaming
    {
        public const string First = "first";
        public const string Rename = "rename";
        public const string Restore = "restore";

        public const string HookOwner = "owner";     // 이름에 주인의 닉네임이 들어 있다
        public const string HookEcho = "echo";       // 이름이 도깨비의 것(ownThings: 구름 무늬·자개·꼬리…)이나 생김새·성격(looks: '밤' → 까만 옻칠)을 닮았다
        public const string HookRhythm = "rhythm";   // 같은 소리가 되풀이된다 (몽몽이·토리토리)
        public const string HookShort = "short";     // 두 글자
        public const string HookLong = "long";       // 여섯 글자 이상

        /// <summary>바뀐 꼴 셋과 기뻐할 거리 다섯 — 기본 대사(default_lines.json 의 like_name)는 이 변형마다 풀을 둔다.</summary>
        public static readonly string[] Changes = { First, Rename, Restore };
        public static readonly string[] Hooks = { HookOwner, HookEcho, HookRhythm, HookShort, HookLong };

        /// <summary>대사에 넣는 이름의 최대 글자 수. 서버는 2~10자만 받는다(UserRelic.SPIRIT_NAME_MAX_LENGTH) — 그보다 길면 이상한 값이라 부르지 않는다.</summary>
        public const int MaxNameChars = 20;

        /// <summary>이 글자 수 이상이면 긴 이름이다.</summary>
        public const int LongNameChars = 6;

        /// <summary>
        /// 출력 검사가 모델 대사 안의 이름 대신 쓰는 자리 표시. 사용자가 지은 이름이 검사에 들어가면 닉네임이 든 이름은 호칭 검사에, 영문 이름은 외국어 검사에,
        /// 원래 이름(자기 이름)은 자기 이름 지우기에 걸린다 (2026-11-30 Kanana 시험 N06). 검사는 이 낱말로 바꿔 보고, 띄울 때 이름으로 되돌린다.
        /// 대사에 나올 일이 없는 드문 우리말 낱말이다(금칙어·말투 규칙에 닿지 않는다).
        /// </summary>
        public const string Placeholder = "도래솔";

        // 이름을 대사에 넣지 않는 글자: 서식 태그로 읽히는 꺾쇠, 줄을 깨는 제어 문자(서버 NameCharacters 와 같은 갈래), 따옴표·역슬래시.
        // 따옴표는 대사가 이름을 감싸는 데 쓰고(칸 만들기가 이름 뒤의 따옴표를 건너뛴다), 역슬래시·따옴표는 작은 모델이 JSON 에 제대로 이스케이프하지 못한다
        private const string BlockedChars = "'\"‘’“”`<>\\";

        // 닮았다고 하기 어려운 것 — 상대의 것일 수도 있고, 거의 모든 이름이 닮았다고 하게 된다.
        // '귀'·'배'·'볼'(석류동이·개굴이, 2026-12-01)은 흔한 낱말의 첫 글자라 이름 속 글자로는 그 것인지 가를 수 없다: 석류동이 '귀염둥이'·'귀요미', 개굴이 '배추'·'배꽃'·'볼빨간'이
        // "그 이름은 너의 귀와 닮았다"가 됐다. '다리'(개굴이)는 '다리미'·건너는 다리처럼 다른 뜻이 흔해 같이 뺀다(대사의 NpcLineChecks.HomonymThings 와 같은 까닭). 이름은 띄어 쓰지 않아 낱말 끝(대사의 NpcLineChecks.OwnThingEnd)으로도 가르지 못해 닮음에서만 뺀다 — 대사의 '내 귀'·'내 배' 고치기는 그대로
        private static readonly HashSet<string> NotEchoed = new HashSet<string> { "몸", "모습", "귀", "배", "볼", "다리" };

        // 원래 이름으로 되돌렸을 때 쓰지 않는 반가운 인사 (다시 만난 것처럼 들린다). 띄어쓰기를 지운 대사에서 찾는다
        private static readonly Regex Greeting = new Regex("반갑|반가|어서와|안녕|다시만나|보고싶었", RegexOptions.CultureInvariant);

        /// <summary>
        /// 바뀐 꼴. 이름이 그대로면(같은 이름을 다시 저장) null — 반응하지 않는다.
        /// </summary>
        /// <param name="applied">서버가 저장한 이름 (응답 relic.spiritName — 주인이 지은 이름, 기본 이름으로 되돌렸으면 기본 이름)</param>
        /// <param name="previous">바꾸기 전에 보이던 이름. 모르면 null</param>
        /// <param name="defaultName">기본 이름 (서버 spiritDefaultName — 페르소나 이름과 같다). 모르면 null</param>
        /// <param name="reset">요청을 name = null 로 보내 기본 이름으로 되돌렸는지. 기본 이름을 알면 쓰지 않는다 — 서버가 저장한 이름이 기본 이름인지로 가른다
        /// (화면에 남은 되돌림 표시와 함께 지은 이름이 와도 '원래 이름'이라고 하지 않게). 기본 이름을 모를 때만 이 표시로 가른다</param>
        public static string Change(string applied, string previous, string defaultName, bool reset)
        {
            string original = Clean(defaultName);
            string now = Clean(applied) ?? (reset ? original : null);
            string before = Clean(previous);
            if (now != null && now == before)
            {
                return null;
            }
            if (original != null ? now != null && now == original : reset)
            {
                return Restore;
            }
            if (now == null)
            {
                return null;
            }
            return before == null || before == original ? First : Rename;
        }

        /// <summary>
        /// 대사에 넣어도 되는 이름인지: 비어 있지 않고, MaxNameChars 자 이하이고, 따옴표·꺾쇠·역슬래시·제어 문자가 없고, 공통 금칙어의 해로운 말(blocksNames 묶음 —
        /// 서버가 이름을 거절하는 것과 같은 묶음)에 걸리지 않는다. 서버가 같은 묶음으로 거절하므로 서버를 거쳐 온 이름은 보통 통과한다 — 이 검사는 목록이 어긋났을 때의 방어다.
        /// 대사 품질용 묶음(날씨·작별·설명문…)은 보지 않는다. filter 가 null 이면 글자만 본다.
        /// </summary>
        public static bool Usable(string name, NpcLineFilter filter)
        {
            string clean = Clean(name);
            if (clean == null || clean.Length > MaxNameChars)
            {
                return false;
            }
            foreach (char c in clean)
            {
                if (char.IsControl(c) || BlockedChars.IndexOf(c) >= 0 || c == (char)0x2028 || c == (char)0x2029)
                {
                    return false;
                }
            }
            return filter == null || filter.FindInName(clean) == null;
        }

        /// <summary>
        /// 그 이름에서 기뻐할 거리 하나 (이 순서로 처음 맞는 것): 주인의 닉네임이 들어 있음 → 도깨비의 것을 닮음 → 같은 소리가 되풀이됨 → 두 글자 → 여섯 글자 이상.
        /// 없으면 null. 닮은 것이면 thing 에 그 것("구름 무늬")을 담는다.
        /// </summary>
        public static string Hook(string name, Persona persona, string nickname, out string thing)
        {
            thing = null;
            string clean = Clean(name);
            if (clean == null)
            {
                return null;
            }
            string compact = clean.Replace(" ", "");
            string owner = Clean(nickname);
            if (owner != null && owner.Replace(" ", "").Length >= 2 && compact.Contains(owner.Replace(" ", "")))
            {
                return HookOwner;
            }
            thing = EchoedThing(compact, persona);
            if (thing != null)
            {
                return HookEcho;
            }
            if (HasRhythm(compact))
            {
                return HookRhythm;
            }
            int length = CodePoints(compact);
            if (length == 2)
            {
                return HookShort;
            }
            return length >= LongNameChars ? HookLong : null;
        }

        /// <summary>이름 짓기 요청에서 부르는 이름 (spirit_name 사실). 이름 짓기가 아니거나 부르지 않는 이름이면 null.</summary>
        public static string SpokenName(ReactionRequest request)
        {
            return IsNaming(request) ? Clean(request.FindFact(NpcFactKeys.SpiritName)) : null;
        }

        /// <summary>이름 짓기 반응 요청인지 (후보가 like_name).</summary>
        public static bool IsNaming(ReactionRequest request)
        {
            return request != null && request.Candidates != null
                    && request.Candidates.Exists(c => c != null && c.ActionId == NpcActions.LikeName);
        }

        /// <summary>
        /// 처음 지어 준 이름에 대한 반응인지 (2026-12-10). 한 도깨비에게 한 번 쓰고 끝나는 상황이다 — 쓴 뒤에는 그 상황의 대사를 다시 채우지 않고,
        /// 남은 대사와 미리 만들기도 지운다(NpcRequestManager). 원래 이름으로 되돌린 뒤 다시 지어 주면 또 '처음'이지만, 그때는 로딩의 미리 만들기가 다시 만든다.
        /// </summary>
        public static bool IsFirstNaming(ReactionRequest request)
        {
            return IsNaming(request) && request.FindFact(NpcFactKeys.NameChange) == First;
        }

        /// <summary>원래 이름으로 되돌린 반응인지.</summary>
        public static bool IsRestore(ReactionRequest request)
        {
            return IsNaming(request) && request.FindFact(NpcFactKeys.NameChange) == Restore;
        }

        /// <summary>대사에 든 반가운 인사 낱말 (되돌림에서 거른다). 없으면 null.</summary>
        public static string GreetingIn(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            Match match = Greeting.Match(NpcLineFilter.Normalize(line));
            return match.Success ? match.Value : null;
        }

        // 아직 불러 준 적 없는 이름을 불러 준 것처럼 말하는 꼴 ("앞으로 까망이로 불러줘서 고마워" — 2026-11-30 Kanana 시험). 주인은 이름을 지어 줬을 뿐 아직 부르지 않았다.
        // 앞으로 불러 달라는 말("불러 줘", "불러 줄래", "불러 주면", "불러준다니")은 통과. 띄어쓰기를 지운 대사에서 찾는다
        private static readonly Regex CalledBefore = new Regex("불러(?:줘서|주어서|주니|줬|주었|주셔|주신)|불러준(?!다)|불렀", RegexOptions.CultureInvariant);

        // 할 일 문장을 옮긴 설명문 ("원래 이름도 좋다는 묘작이의 마음" — 2026-11-30 Kanana 시험). '~다는 …마음'은 말하는 사람이 제 마음을 남 얘기하듯 적은 꼴이다.
        // '마음에 들어'·'기쁜 마음이 가득해'는 통과
        // '기뻐해'·'기뻐한다'는 할 일의 감정 움직씨를 옮겨 제 기분을 남 얘기하듯 말한 꼴이다 (N04 "까망이가 마음에 들어서 기뻐해.")
        // 할 일의 감정 낱말 + '마음'도 옮긴 것이다 ("이 이름도 소중한 마음을 담아 줘서" — 다섯째 판 N12, 할 일 "원래 이름도 소중한 마음을 …"). '기쁜'·'고마운 마음'은 흔한 말이라 뺀다
        private static readonly Regex TaskEcho = new Regex("다는[^.!?…~,]{0,8}마음|드는기쁜마음|생긴기쁜마음|마음을한문장|기뻐(?:해|한다)(?=[.!?…~,]|$)"
                + "|(?:설레는|신나는|싶은|편안한|소중한|뿌듯한|즐거운)마음", RegexOptions.CultureInvariant);   // 뿌듯한·즐거운: 2026-12-08 할 일에 넣은 감정 낱말

        // 제 기분을 설명문(해라체 '-ㄴ다/-는다')으로 말한 꼴 ("…맴돌며 설렘을 느낀다." — 다섯째 판 N15). '좋다!'·'근사하다!'(그림씨)는 말로 하는 감탄이라 통과.
        // 마침표·말줄임으로 끝나거나 부호 없이 끝날 때만 본다 — 느낌표·물결로 끝나는 "와, 신난다!"·"새 이름이라 설렌다!"는 말로 하는 감탄이다 (Copilot 리뷰)
        private static readonly Regex NarrationEnd = new Regex("(?:[" + NpcLineFilter.NieunFinal + "]|는)다(?=[.…]*(?:\\s|$))", RegexOptions.CultureInvariant);

        // 이름을 받는 쪽을 뒤바꾼 말 ("받는 사람의 정성이 느껴져서" — 넷째·다섯째 판 N06·N07). 이름을 받는 쪽은 도깨비 자신이고 지어 준 쪽이 상대다
        private static readonly Regex Receiver = new Regex("받는사람|받은사람|받는분|받은분", RegexOptions.CultureInvariant);

        // 자기 이름을 남처럼 부르려는 말 ("소중히 콩이2를 부르고 싶어" — 다섯째 판 N14). 상대에게 그 이름으로 불러 달라는 말("불러 줘")은 통과
        // 자기 이름을 화제(은·는)로 세워 제 마음을 남 얘기하듯 말한 꼴 ("익숙한 묘작이는 원래 이름을 지켜줘서 고마워" — 일곱째 판 N12). 되돌림에서는 받은 이름이 자기 이름이라 잦다.
        // 이름을 설명하는 말("보리는 정말 예쁜 이름이야")·좋아하는 대상으로 쓴 말("보리가 마음에 들어서 기뻐")은 통과
        private static readonly Regex NameAsTopicFeeling = new Regex(Placeholder + "(?:은|는)[^.!?…~,]{0,20}(?:고마워|고마운|기뻐|기쁘|설레|신나|행복)", RegexOptions.CultureInvariant);

        private static readonly Regex SelfCall = new Regex(Placeholder + "(?:을|를)?부르(?:고|면|는|며)", RegexOptions.CultureInvariant);

        /// <summary>제 기분을 설명문으로 말한 곳 (이름 짓기 대사의 '-ㄴ다/-는다'). 없으면 null.</summary>
        public static string NarrationIn(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            Match match = NarrationEnd.Match(line);
            return match.Success ? match.Value : null;
        }

        // 자기 이름을 다른 사람·물건처럼 쓴 꼴 (N21 "달님과 함께라면", N03 "구름이처럼"). 이름은 자리 표시(Placeholder)로 바꿔 둔 대사에서 찾는다
        private static readonly Regex NameAsCompanion = new Regex(Placeholder + "(?:과|와|이랑|랑|하고|처럼|같이)", RegexOptions.CultureInvariant);

        // 꾸밈말: 뜻을 보태기만 하고 말을 끝내지 않는 낱말 — 정도·때·태도의 부사와 '예쁜·새' 같은 매김말. 술어('기뻐'·'좋아')는 넣지 않는다.
        // 두 검사가 이 한 목록으로 '내용이 없는 낱말'을 가른다: 고마워뿐(ThanksFiller)은 이것만 곁들인 고마움을 내용 없는 말로 보고,
        // 이름을 알리는 말(NameAsCall)은 알리는 말과 이름 사이에 이것만 있을 때 '이다'로 본다. 검사마다 목록을 따로 두면 한쪽에만 낱말이 늘어 판정이 어긋난다
        private const string Modifiers = "이제부터|오늘부터|지금부터|앞으로|이제|이젠|정말|진짜|너무|참|많이|무척|벌써|역시|바로|원래|다시|그냥|꼭|드디어"
                + "|예쁜|멋진|좋은|고운|근사한|새|이|그";

        // 자기 이름을 부르는 말처럼 쓴 꼴 (N01 "마음에 드는 이름이야, 불꽃이.", N11 "원래 이름도 좋잖아, 향산이!") — 문장 끝의 ', 이름' 이나 '이름아·이름야'.
        // 문장 앞의 "불꽃이, 정말 마음에 들어!"는 이름을 들어 보이는 말이라 통과.
        // 이름을 알리는 말("내 이름은 보리야!"·"난 보리야." — 받침 없는 이름의 '야'는 '이다')도 통과 — 받침 있는 이름("별빛이야")과 같게 (Copilot 리뷰)
        private static readonly Regex NameAsCall = new Regex(",\\s*" + Placeholder + "(?:아|야)?\\s*[.!?~…]*\\s*$|"
                + "(?<!(?:(?:이름(?:은|이)|나는|난|내가)(?:\\s*(?:" + Modifiers + "))*\\s*|이름\\s*))" + Placeholder + "(?:아|야)(?=[\\s,.!?~…]|$)",
                RegexOptions.CultureInvariant);
        // ↑ 알리는 말: '이름은/이름이/나는/난/내가' 뒤에 꾸밈말(Modifiers)만 오고 이름이 온다 — "내 이름은 역시 묘작이야"·"난 이제 진짜 보리야".
        //   알리는 말과 이름 사이는 낱말의 갈래로 본다. 바로 앞만 보면 '역시'가 낀 알리는 말을 부르는 말로 걸렀고 (Copilot 리뷰), 같은 마디의 아무 글이나 받으면
        //   술어로 말이 끝난 뒤의 부름("난 정말 기뻐 보리야!")까지 알리는 말로 보았다 (CodeRabbit 리뷰). 조사 없는 '이름'은 바로 앞일 때만 ("새 이름 보리야")

        // 내 이름을 상대의 이름이라고 한 꼴 (N03·N22 "벌써 너의 이름…", "벌써 네 이름이…" — 다듬기가 '너의'를 지워 "벌써 이름, …" 토막이 남았다).
        // 이름에 주인의 닉네임이 든 거리(owner)면 "네 이름이 들어 있어"가 맞는 말이라 보지 않는다
        private static readonly Regex YourName = new Regex("(?:^|[\\s,.!?~…])(?:너의|네|니)\\s*이름", RegexOptions.CultureInvariant);

        // 이름끼리 견줘 다른 이름을 깎아내린 꼴 (N12 "원래 이름이 더 좋아서 기뻐! … 원래가 더 좋아~"). 주인이 지었던 이름도, 원래 이름도 주인과 도깨비의 것이다
        // '이름(이·은·가·는) 더'·'이름보다'만 본다 — 가까이 있는 '더'("새 이름이 생기니 더 기뻐!")는 견줌이 아니다 (Copilot 리뷰)
        private static readonly Regex NameCompare = new Regex("(?:원래|전|예전|옛|새|이|그)이름(?:이|은|가|는)?더|이름보다|원래가더|원래게더", RegexOptions.CultureInvariant);

        /// <summary>
        /// 이름 짓기 대사에서 이름을 잘못 쓴 곳과 그 갈래 (없으면 null): 자기 이름을 남처럼(NameMisuse) · 부르는 말처럼(NameMisuse) · 상대의 이름이라고(WrongSubject) ·
        /// 이름끼리 견줌(NameCompare). name 은 그 대사에 쓰인 이름(모르면 null — 이름을 보는 검사는 건너뛴다), ownerHook 은 이름에 주인의 닉네임이 들었는지.
        /// </summary>
        public static string NameMisuseIn(string line, string name, bool ownerHook, out OutputProblem problem, string echoThing = null)
        {
            problem = OutputProblem.None;
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            string masked = Masked(line, name, echoThing);
            string core = NpcLineFilter.Normalize(masked);
            Match match;
            if (Clean(name) != null && (match = NameAsCompanion.Match(core)).Success)
            {
                problem = OutputProblem.NameMisuse;
                return "자기 이름을 남처럼 씀 '" + match.Value.Replace(Placeholder, name) + "'";
            }
            if (Clean(name) != null && (match = NameAsCall.Match(masked)).Success)
            {
                problem = OutputProblem.NameMisuse;
                return "자기 이름을 부르는 말처럼 씀 '" + match.Value.Replace(Placeholder, name).Trim() + "'";
            }
            if (Clean(name) != null && (match = NameAsTopicFeeling.Match(core)).Success)
            {
                problem = OutputProblem.NameMisuse;
                return "자기 이름을 화제로 세워 제 마음을 남 얘기하듯 말함 '" + match.Value.Replace(Placeholder, name) + "'";
            }
            if (Clean(name) != null && (match = SelfCall.Match(core)).Success)
            {
                problem = OutputProblem.NameMisuse;
                return "자기 이름을 남처럼 부르려 함 '" + match.Value.Replace(Placeholder, name) + "'";
            }
            if ((match = Receiver.Match(core)).Success)
            {
                problem = OutputProblem.WrongSubject;
                return "이름을 받는 쪽을 뒤바꿈 '" + match.Value + "' (받는 쪽은 나다)";
            }
            // 이름을 가린 대사로 본다 — 지은 이름 '네이름'을 "네 이름"으로 읽었다 (CodeRabbit 리뷰)
            if (!ownerHook && (match = YourName.Match(masked)).Success)
            {
                problem = OutputProblem.WrongSubject;
                return "내 이름을 상대의 이름이라고 함 '" + match.Value.Trim() + "'";
            }
            if ((match = NameCompare.Match(core)).Success)
            {
                problem = OutputProblem.NameCompare;
                return "이름끼리 견줌 '" + match.Value + "'";
            }
            return null;
        }

        /// <summary>이름 짓기 대사의 어색한 곳 전부를 한 번에 (기본 대사 검사용): 불러 준 일 · 할 일 옮김 · 이름 잘못 씀. 없으면 null. 이름은 가리고 본다(Masked).</summary>
        public static string AwkwardIn(string line, string name, bool ownerHook)
        {
            OutputProblem ignored;
            string masked = Masked(line, name);
            return MisreadIn(masked) ?? NarrationIn(masked) ?? NameMisuseIn(line, name, ownerHook, out ignored);
        }

        /// <summary>
        /// 대사 속 이름을 자리 표시(<see cref="Placeholder"/>)로 가린 글. 이름은 사용자가 지은 것이라 대사를 보는 검사에 넣지 않는다 — 이름 밖의 모델의 말은 그대로 본다.
        /// 이름이 없으면(null·빈 글) 그대로.
        /// <para>echoThing: 닮음 거리의 닮은 것(사실 name_echo). 있으면 나의 것을 가리키는 말("내 날개")은 이름이 아니라 그 것이라 가리지 않는다 — 이름이 닮은 것과
        /// 같으면('날개') "날개, 내 날개랑 닮아서 좋아!"의 둘째 '날개'까지 가려 "내 도래솔랑"을 남처럼 쓴 이름으로 보았다 (Copilot 리뷰).
        /// '내 …'를 건너뛰는 것은 이름이 닮은 것 안에 들어 있을 때('날개'·'날개'·'구름'·'구름 무늬')뿐이다 — 그때만 '내 이름'이 그 것을 가리킬 수 있다.
        /// 이름이 닮은 것보다 길면('날개별'·'날개') "내 날개별이 마음에 들어!"의 '날개별'은 이름이다. 건너뛰면 이름이 있는데도 받은 이름이 없다(NameMissing)고 걸렀다 (CodeRabbit 리뷰).
        /// 다만 받침 있는 것 + '이'('연꽃이'·'연꽃')는 "내 연꽃이랑"이 그 것 + 조사라 건너뛴다 (2026-12-09). 그 뒤가 받침 없는 말에 붙는 조사(<see cref="NameOnlyParticle"/>)면
        /// 그 것 + 조사가 될 수 없어 이름이다 — "내 연꽃이로 불리고 싶어!"의 '연꽃이로'는 이름 + '로'라 가린다(CodeRabbit 리뷰).</para>
        /// </summary>
        public static string Masked(string line, string name, string echoThing = null)
        {
            string clean = Clean(name);
            if (string.IsNullOrEmpty(line) || clean == null)
            {
                return line;
            }
            string thing = Clean(echoThing);
            if (thing != null && thing.Replace(" ", "").Contains(clean.Replace(" ", "")))
            {
                return NpcLineChecks.Cached("(?<!(?:내|나의)\\s*)" + Regex.Escape(clean)).Replace(line, Placeholder);
            }
            if (thing != null && ThingWithI(clean, thing))
            {
                // '내 …' 뒤라도 받침 없는 말에 붙는 조사가 바로 이어지면 이름이다 ('연꽃이로'·'연꽃이를' — 그 것이면 '연꽃으로'·'연꽃을')
                string escaped = Regex.Escape(clean);
                return NpcLineChecks.Cached("(?<!(?:내|나의)\\s*)" + escaped + "|" + escaped + "(?=" + NameOnlyParticle + ")").Replace(line, Placeholder);
            }
            return line.Replace(clean, Placeholder);
        }

        // 이름이 받침 있는 닮은 것 + '이'('연꽃' → '연꽃이')면 "내 연꽃이랑"은 그 것('연꽃' + 이랑)이다 (2026-12-09) — 이름으로 가리면 닮은 것을 말하지 않은 대사로 보았다
        private static bool ThingWithI(string name, string thing)
        {
            string bare = thing.Replace(" ", "");
            return NpcLineSlots.HasFinal(bare) && name.Replace(" ", "") == bare + "이";
        }

        // '…이'로 끝나는 이름 바로 뒤에 오면 그 이름 + 조사로만 읽히는 조사 — 받침 없는 말에 붙는 꼴이라 받침 있는 것 + '이'(주격·'이랑'·'이야'…)로는 읽히지 않는다 (CodeRabbit 리뷰).
        // '로구나'는 그 것 + '이로구나'(이다)라 뺀다
        private const string NameOnlyParticle = "(?:로(?!구나)|가|는|를|와|의|도|만|에게|한테|처럼)";

        /// <summary>이미 불러 준 것처럼 말한 곳. 없으면 null.</summary>
        public static string CalledBeforeIn(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            Match match = CalledBefore.Match(NpcLineFilter.Normalize(line));
            return match.Success ? match.Value : null;
        }

        /// <summary>할 일 문장을 옮긴 설명문인 곳. 없으면 null.</summary>
        public static string TaskEchoIn(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            Match match = TaskEcho.Match(NpcLineFilter.Normalize(line));
            return match.Success ? match.Value : null;
        }

        /// <summary>
        /// 이름 짓기 대사가 받은 이름을 말하는지. 자리 표시(<see cref="Placeholder"/>)는 <b>이 요청에 가린 이름이 있을 때만</b> 이름이다(nameMasked).
        /// 부를 수 없는 이름(<see cref="Usable"/>이 아님)은 가리지 않아, 모델이 쓴 낱말 '도래솔'이 그대로 남는다 — 그것을 이름으로 보아 받은 이름도 '이름'이라는 말도 없는
        /// "도래솔, 소리가 참 좋아!"가 통과했다 (CodeRabbit 리뷰). 자리 표시를 이름으로 읽는 곳(받은 이름 없음 · 고마워뿐 · 반응 고르기 · 보관함)은 모두 이 판정을 거친다.
        /// </summary>
        private static bool SaysName(string maskedLine, bool nameMasked)
        {
            return nameMasked && !string.IsNullOrEmpty(maskedLine) && NpcLineFilter.Normalize(maskedLine).Contains(Placeholder);
        }

        /// <summary>이 요청의 대사에서 받은 이름을 자리 표시로 가리는지 (출력 검사·보관함이 가리는 조건과 같다: 부르는 이름이 있을 때).</summary>
        private static bool NameMasked(ReactionRequest request)
        {
            return SpokenName(request) != null;
        }

        /// <summary>
        /// 이름을 지어 준 일에 반응하지 않은 대사의 까닭 (없으면 null, 2026-12-08). maskedLine 은 받은 이름을 자리 표시(<see cref="Placeholder"/>)로 가린 대사다.
        /// <list type="bullet">
        /// <item>처음 지어 줌·바꿈이고 부를 수 있는 이름이면 그 이름을 입에 올려야 한다 — 플레이어가 친 이름에 반응했다는 것이 드러나는 유일한 자리다.
        /// '이름'이라는 말만으로는 미리 정해 둔 대사("새 이름 좋아!")와 다를 바가 없다.</item>
        /// <item>되돌림(받은 이름이 원래 이름)·부를 수 없는 이름은 그 이름이나 '이름'이라는 말이 있으면 된다. 부를 수 없는 이름은 가리지 않으므로 '이름'이라는 말이어야 한다.</item>
        /// </list>
        /// 이름 짓기 요청이 아니면 null.
        /// </summary>
        public static string MissingNameIn(string maskedLine, ReactionRequest request)
        {
            if (!IsNaming(request) || string.IsNullOrEmpty(maskedLine))
            {
                return null;
            }
            bool named = NameMasked(request);
            if (SaysName(maskedLine, named))
            {
                return null;
            }
            if (named && !IsRestore(request))
            {
                return "받은 이름 '" + SpokenName(request) + "'을(를) 말하지 않음 — 지어 준 이름에 반응한 말이 아니다";
            }
            return NpcLineFilter.Normalize(maskedLine).Contains("이름") ? null : "이름 이야기가 없음 — 이름을 지어 준 일에 반응한 말이 아니다";
        }

        // 이름을 빼면 고맙다는 말뿐인 꼴 ("몽실이, 고마워!", "예쁜 이름 지어 줘서 정말 고마워") — 관리 감사("정성껏 닦아 줘서 고마워")와 같은 꼴이다.
        // 낱말(띄어 쓴 마디) 단위로 본다 (2026-12-09). 예전에는 띄어쓰기를 먼저 지운 글에서 이름 뒤 조사를 걷어, 조사가 다음 낱말의 첫 글자를 먹었고
        // ("보리 이름 지어 줘서 고마워" → '도래솔이름…'의 '이'), 걷는 조사·고맙다는 꼴을 하나씩 늘어놓아 빠진 것('로'·'감사해')마다 고마워뿐을 놓쳤다 (Copilot 리뷰).
        // ① 낱말로 나눈다: 한글이 아닌 글자에서 나누되 따옴표·괄호는 낱말 안에 두고 지운다 ("'몽실이'라는"은 한 낱말 '도래솔라는')
        // ② 이름이 든 낱말은 이름을 빼고 남은 것이 격조사·인용 조사뿐이면(NameCaseParticle) 통째로 뺀다 — 이름에 붙은 문법 표지일 뿐 말한 내용이 아니다.
        //    '이라니'·'이야'·'이네'처럼 이름에 대한 느낌을 싣는 끝은 남긴다 ("보리라니, 지어 줘서 고마워!"·"이제 내 이름은 몽실이야, 고마워"는 통과)
        // ③ 남은 낱말이 꾸밈말(Modifiers)·감탄사·'이름'·'지어/돌려 줘서'와, 고맙다는 말('고마'·'고맙'·'감사'로 시작하는 낱말 — 끝은 도깨비 말투마다 달라 줄기로 본다)뿐이고
        //    고맙다는 말이 하나라도 있으면 걸린다 — 곁들이는 말이 고맙다는 말 뒤에 와도("고마워, 정말!") 반응의 내용이 없기는 같다 (Copilot 리뷰)
        // ③' 플레이어를 부르는 말(호칭 '발굴자'·닉네임)도 이름처럼 뺀다 — 부르는 말일 뿐 반응의 내용이 아니다 (Copilot 리뷰: "보리라는 이름, 고마워, 발굴자!")
        // ④ 이름 아닌 말의 띄어쓰기에 기대지 않는다 — 낱말 안에서도 곁들이는 말과 고맙다는 말이 붙어 있으면 나눠 본다("이름지어줘서"·"정말고마워").
        //    작은 모델은 띄어쓰기를 자주 빼먹어, 띄어 쓴 꼴만 알면 띄어쓰기를 뺀 같은 말("보리, 이름지어줘서 정말 고마워!")을 놓쳤다 (CodeRabbit 리뷰).
        //    이름의 경계는 ②의 낱말 단위 그대로라 이름 뒤 조사가 '이름'의 '이'를 먹지 않는다
        private static readonly Regex NameCaseParticle = new Regex(
                "^(?:이|가|은|는|을|를|과|와|의|에|에게|한테|께|에서|으로|로|이랑|랑|하고|처럼|같이|보다|까지|부터|도|만|이라는|라는|이란|란|이라고|라고)?(?:도|는|만)?$",
                RegexOptions.CultureInvariant);
        // ③의 곁들이는 말 한 마디. 다른 마디를 이어 붙인 꼴('와아' = '와'+'아')은 따로 두지 않는다 — 마디는 띄어쓰기 없이도 이어 읽는다(OnlyThanks)
        private const string ThanksFiller = "(?:" + Modifiers + "|와|오|아|우와"
                + "|호호|히힛|히히|헤헤|킁킁|끼끼|어흠|아이고|후훗|야호|앗|어머|흐흥|흠|저기"   // 흠·저기: 밤바다·구름결의 이름 짓기 첫 낱말 (PromptAssembler.NameInterjections)
                + "|이름(?:을|도|으로)?|(?:지어|돌려|되돌려) ?(?:줘서|주어서|준 ?것|준 ?거|준))";
        // 고맙다는 말: '고마운/감사한 마음(을) 전할게'처럼 이어지는 말까지 한 덩어리로, 아니면 그 줄기로 시작하는 한 낱말(끝은 네 글자까지 — 띄어 쓰지 않은 "고마워정말좋아"를 삼키지 않게).
        // 낱말 끝(띄어쓰기·글 끝)에서만 끝난다
        private const string ThanksWord = "(?:(?:고마운|감사한) ?마음(?:을|이)?(?: ?(?:전할게|담아|가득해|이야|뿐이야))?|(?:고마|고맙|감사)[가-힣]{0,4})";
        private static readonly Regex FillerPiece = new Regex("^" + ThanksFiller + "$", RegexOptions.CultureInvariant);
        private static readonly Regex ThanksPiece = new Regex("^" + ThanksWord + "$", RegexOptions.CultureInvariant);
        // 마디 하나의 최대 글자 수 (띄어쓰기 포함). 위 두 꼴의 가장 긴 것('감사한 마음을 뿐이야' 12자)보다 넉넉하게
        private const int MaxPieceChars = 20;
        private const string WordQuotes = "\"'‘’“”「」『』《》〈〉()";

        // 고마워뿐을 볼 때 플레이어를 부르는 말(호칭)을 잠시 바꿔 두는 낱말. 대사에 나올 일이 없는 드문 낱말이다(자리 표시와 다르다)
        private const string AddressMark = "누리벗";
        // 호칭 뒤에 붙어도 부르는 말일 뿐인 끝: 부르는 말(아·야·님). 격조사·인용 조사는 이름과 같다(NameCaseParticle)
        private static readonly Regex AddressVocative = new Regex("^(?:님)?(?:아|야)?$", RegexOptions.CultureInvariant);

        /// <summary>
        /// 이름을 빼면 고맙다는 말뿐인 대사면 그 대사 (없으면 null). maskedLine 은 받은 이름을 자리 표시로 가린 대사다.
        /// 요청에서 가린 이름이 있는지(<see cref="NameMasked"/>)와 플레이어를 부르는 말(<see cref="AddressWords"/>)을 읽는다 — 부르는 말은 이름처럼 반응의 내용이 아니다.
        /// "보리라는 이름, 고마워, 발굴자!"는 '발굴자'가 남아 고마워뿐으로 보이지 않았다 (Copilot 리뷰).
        /// </summary>
        public static string ThanksOnlyIn(string maskedLine, ReactionRequest request)
        {
            return ThanksOnlyIn(maskedLine, NameMasked(request), AddressWords(request));
        }

        /// <summary>
        /// 요청 없이 본다 (견본·시험). nameMasked: 자리 표시가 가린 이름인지 (<see cref="SaysName"/>) — 아니면 '도래솔'도 모델이 쓴 낱말이라 빼지 않는다.
        /// 부르는 말은 친밀하지 않은 상대의 호칭('발굴자')만 안다 — 견본의 호칭 칸은 그것으로 채운다(<see cref="NpcLineSlots.FillNeutral"/>).
        /// </summary>
        public static string ThanksOnlyIn(string maskedLine, bool nameMasked)
        {
            return ThanksOnlyIn(maskedLine, nameMasked, new[] { NpcAddress.Stranger });
        }

        // 요청의 플레이어를 부르는 말: 친밀하지 않은 상대의 호칭과 닉네임 (어느 쪽으로 불렀든 부르는 말이다 — 호칭이 맞는지는 다른 검사가 본다)
        private static string[] AddressWords(ReactionRequest request)
        {
            string nickname = request == null ? null : Clean(request.Nickname);
            return nickname == null ? new[] { NpcAddress.Stranger } : new[] { NpcAddress.Stranger, nickname };
        }

        private static string ThanksOnlyIn(string maskedLine, bool nameMasked, string[] addresses)
        {
            if (string.IsNullOrEmpty(maskedLine))
            {
                return null;
            }
            // 부르는 말은 글자로 찾아 바꿔 둔다 — 닉네임에 한글이 아닌 글자가 들면 낱말로 나눈 뒤에는 찾지 못한다. 긴 것부터 (닉네임이 '발굴자'를 품을 수 있다)
            string text = maskedLine;
            var sorted = new List<string>(addresses);
            sorted.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string address in sorted)
            {
                if (!string.IsNullOrEmpty(address))
                {
                    text = text.Replace(address, AddressMark);
                }
            }
            var words = new List<string>();
            var word = new System.Text.StringBuilder();
            foreach (char c in text + " ")
            {
                if (IsHangul(c))
                {
                    word.Append(c);
                }
                else if (WordQuotes.IndexOf(c) < 0 && word.Length > 0)
                {
                    string w = word.ToString();
                    word.Length = 0;
                    if (w.StartsWith(AddressMark, StringComparison.Ordinal))
                    {
                        string rest = w.Substring(AddressMark.Length);
                        if (AddressVocative.IsMatch(rest) || NameCaseParticle.IsMatch(rest))
                        {
                            continue; // 부르는 말뿐인 낱말 ("발굴자", "도윤아", "발굴자에게")
                        }
                    }
                    w = w.Replace(AddressMark, "");
                    if (!nameMasked)
                    {
                        words.Add(w);
                        continue;
                    }
                    if (w.Contains(Placeholder) && NameCaseParticle.IsMatch(w.Replace(Placeholder, "")))
                    {
                        continue; // 이름 + 조사뿐인 낱말
                    }
                    words.Add(w.Replace(Placeholder, ""));
                }
            }
            words.RemoveAll(w => w.Length == 0);
            return words.Count > 0 && OnlyThanks(string.Join(" ", words.ToArray())) ? maskedLine.Trim() : null;
        }

        /// <summary>
        /// 낱말들(띄어쓰기로 이은 글)이 곁들이는 말과 고맙다는 말로만 되어 있고 고맙다는 말이 하나 이상인지 — 차례는 상관없다("고마워, 정말!"도 고마워뿐이다, Copilot 리뷰).
        /// <para>정규식 하나로 '(곁들이는 말)* 고맙다는 말'을 보면, 같은 글을 마디로 나누는 길이 여럿일 때('와아' = '와아'·'와'+'아') 맞지 않는 글에서 그 길을 모두 되짚어
        /// 글 길이에 지수로 늘었다 — 모델이 낸 "와아와아…"가 보관함 잠금을 쥔 채 멈췄다 (Copilot 리뷰). 그래서 자리마다 닿을 수 있는지만 적어 가며 한 번 훑는다:
        /// 나누는 길이 몇이든 한 자리는 한 번만 보므로 글 길이 × 마디 길이(<see cref="MaxPieceChars"/>)를 넘지 않는다. 낱말 목록이 늘어도 그대로다.</para>
        /// </summary>
        private static bool OnlyThanks(string text)
        {
            int n = text.Length;
            // reach[i]: text[0..i) 를 마디로 다 나눌 수 있는지 — 1 이면 고맙다는 말 없이, 2 면 고맙다는 말을 지나
            var reach = new int[n + 1];
            reach[0] = 1;
            for (int i = 0; i < n; i++)
            {
                if (reach[i] == 0)
                {
                    continue;
                }
                if (text[i] == ' ')
                {
                    reach[i + 1] |= reach[i]; // 마디 사이의 띄어쓰기
                    continue;
                }
                for (int end = i + 1; end <= n && end - i <= MaxPieceChars; end++)
                {
                    string piece = text.Substring(i, end - i);
                    if (FillerPiece.IsMatch(piece))
                    {
                        reach[end] |= reach[i];
                    }
                    if ((end == n || text[end] == ' ') && ThanksPiece.IsMatch(piece))
                    {
                        reach[end] |= 2;
                    }
                }
            }
            return (reach[n] & 2) != 0;
        }

        /// <summary>
        /// 이름 짓기 대사가 <b>이 요청에서</b> 이름을 지어 준 일에 반응하지 않는지 (<see cref="MissingNameIn"/>·<see cref="ThanksOnlyIn"/>). maskedLine 은 받은 이름을 가린 대사다.
        /// 같은 열쇠의 다른 요청에도 그런지는 <see cref="NotReactingToAnyName"/> 이 견본으로 가린다 — 이 요청의 이름을 채운 글로는 가를 수 없다.
        /// </summary>
        public static bool NotReacting(string maskedLine, ReactionRequest request)
        {
            return IsNaming(request) && (ThanksOnlyIn(maskedLine, request) != null || MissingNameIn(maskedLine, request) != null);
        }

        /// <summary>
        /// 칸 있는 견본이 같은 보관함 열쇠의 <b>어느 이름에도</b> 반응하지 않는지 — 보관함이 버릴지(어느 요청에도 못 씀)와 둘지(이 요청에만 못 씀)를 가른다.
        /// 버려야 할 지난 대사가 남아 새 대사를 겹친다고 막지 않게 버리고 (Copilot 리뷰), 다른 이름에는 쓸 수 있는 견본은 두어야 한다.
        /// <para>요청의 이름을 받지 않는다 — 판정이 이름 값에 달리면 '모든 요청'에 대한 답이 아니다. 이름 '날개'를 채운 "내 날개가 마음에 들어!"는 닮은 것('내 날개')이라
        /// 가리지 않아 받은 이름이 없다고 보지만, 같은 견본에 '날개별'을 채우면 이름을 말한다 — 채운 글로 가르면 '날개별'에게 쓸 견본까지 버렸다 (CodeRabbit 리뷰).</para>
        /// <para>neutralLine: 견본의 칸을 모두 정해 둔 값으로 채운 글(<see cref="NpcLineSlots.FillNeutral"/> — 이름 칸은 자리 표시, 호칭 칸은 '발굴자'). 판정이 견본의 글에만 달려
        /// 어느 요청이 물어도 같다. withNameSlot: 견본에 이름 칸이 있는지 — 이름은 견본의 칸으로 알고 글에서 찾지 않는다.
        /// 이름 칸이 있으면 어떤 이름이든 그 이름을 말하므로 고마워뿐일 때만 걸린다. 없으면(칸 없는 지난 대사) 고마워뿐이거나 '이름'이라는 말도 없을 때 걸린다 —
        /// '이름'만 말한 대사는 부를 수 없는 이름(이름 칸이 없어 같은 열쇠다)에는 맞는 말이다.</para>
        /// </summary>
        public static bool NotReactingToAnyName(string neutralLine, bool withNameSlot)
        {
            if (string.IsNullOrEmpty(neutralLine))
            {
                return true;
            }
            if (ThanksOnlyIn(neutralLine, withNameSlot) != null)
            {
                return true;
            }
            return !withNameSlot && !NpcLineFilter.Normalize(neutralLine).Contains("이름");
        }

        /// <summary>
        /// 이름 짓기 대사를 한 문장으로 줄일 때 남길 문장. kept 는 한 문장 줄이기(<see cref="NpcLineChecks.KeepOneSentence"/>)가 고른 것이다 — 그것은 고마움이 든 문장을 남겨
        /// "구름이, 소리가 참 좋아! 이름 지어 줘서 고마워!"에서 둘째 문장을 골랐고, 그 문장은 받은 이름이 없어(NameMissing) 첫 문장까지 버려졌다 (CodeRabbit 리뷰).
        /// kept 가 이름을 지어 준 일에 반응한 말(<see cref="MissingNameIn"/>·<see cref="ThanksOnlyIn"/>을 통과)이면 그대로, 아니면 앞에서부터 처음 반응한 문장
        /// (짧으면 한 문장 줄이기처럼 이웃 문장과 함께), 그런 문장이 없으면 kept. line·kept 는 받은 이름을 자리 표시로 가린 대사다. 이름 짓기가 아니면 kept.
        /// </summary>
        public static string KeepReactingSentence(string line, string kept, ReactionRequest request)
        {
            if (!IsNaming(request) || string.IsNullOrEmpty(line) || ReactsToName(kept, request))
            {
                return kept;
            }
            List<string> sentences = NpcLineChecks.Sentences(line);
            if (sentences.Count <= 1)
            {
                return kept;
            }
            for (int i = 0; i < sentences.Count; i++)
            {
                string candidate = sentences[i];
                if (NpcLineChecks.Core(candidate).Length < 5)
                {
                    candidate = i > 0 ? sentences[i - 1] + " " + candidate : candidate + " " + sentences[1];
                }
                if (ReactsToName(candidate, request))
                {
                    return candidate;
                }
            }
            return kept;
        }

        private static bool ReactsToName(string maskedLine, ReactionRequest request)
        {
            return !string.IsNullOrEmpty(maskedLine) && !NotReacting(maskedLine, request);
        }

        /// <summary>이름 짓기 대사가 상황을 잘못 읽은 곳(이미 불러 준 것처럼 말함 · 할 일 문장을 옮김). 없으면 null. 기본 대사도 이 검사를 지킨다(Verify).</summary>
        public static string MisreadIn(string line)
        {
            return CalledBeforeIn(line) ?? TaskEchoIn(line);
        }

        /// <summary>
        /// 상황 문장. 작은 모델은 상황 문장을 거의 그대로 옮기므로 짧게, 옮겨도 말이 되게 쓴다. 이름은 적지 않는다(사실 칸의 '받은 이름').
        /// '너를'은 쓰지 않는다 — 모델이 "너를 …"으로 옮기면 다듬기가 지워 토막이 남았다(탭·관리 상황 문장과 같은 까닭, 2026-11-27).
        /// 되돌림은 '다시 불러 주기로 했다'고 쓰지 않는다 — "다시 불러 줘서 반가워"처럼 다시 만난 인사로 이어졌다(2026-11-30 Kanana 시험 N11·N12).
        /// <para>짧음·긺·되풀이는 상황 문장에 싣지 않는다 (2026-11-30): 미리 만든 대사를 상황별로 하나만 두려면 이 셋이 보통과 같은 열쇠여야 하고,
        /// 그러려면 이 셋의 말(짧아서 부르기 쉽다…)이 대사에 들어가면 안 된다. 기본 대사는 name_hook 사실로 그 풀을 그대로 쓴다. 닉네임·닮음은 싣는다.</para>
        /// </summary>
        public static string Situation(string change, string hook, string thing)
        {
            string head = change == Restore ? "주인이 이름을 원래 이름으로 되돌렸다."
                    : change == Rename ? "주인이 새 이름을 지어 주었다."
                    : "주인이 처음으로 이름을 지어 주었다.";
            string why = HookSentence(hook, thing);
            return why == null ? head : head + " " + why;
        }

        /// <summary>
        /// 할 일 한 줄 (프롬프트). 작은 모델은 할 일 문장을 대사로 옮기므로 옮겨도 말이 되게 쓴다.
        /// <list type="bullet">
        /// <item>"원래 이름도 좋다는 마음을 한 문장으로 말한다"는 "원래 이름도 좋다는 묘작이의 마음"처럼 설명문으로 옮겨졌다 ('~다고'를 옮긴 11-27 과 같은 갈래).</item>
        /// <item>"그 이름이 마음에 들어서 기뻐한다"는 "까망이가 마음에 들어서 기뻐해."처럼 제 기분을 남 얘기하듯 옮겨졌다 (N04·N07·N23).</item>
        /// </list>
        /// 그래서 감정 움직씨를 적지 않고 '… 마음을 한 문장으로 말한다'로 쓴다 (2026-11-30 Kanana 시험 둘째·셋째 판).
        /// <para>할 일은 요청 번호(Variation)와 도깨비로 돌린다 — 하나만 두자 22건 중 13건이 그 문장을 옮긴 "… 마음에 들어(서 기뻐)"였다 (넷째 판).
        /// 꼴마다 옮겨도 말이 되게 쓴다: "그 이름을 받아 설레는 마음" → "그 이름을 받아 설레", "그 이름을 자랑하고 싶은 마음" → "그 이름을 자랑하고 싶어".
        /// 곁들일 거리·첫 낱말을 돌리는 것과 같은 까닭이다(PromptAssembler.Starter). 미리 만든 대사의 열쇠에는 할 일이 없어, 한 열쇠에 여러 꼴의 대사가 모인다.</para>
        /// </summary>
        public static string Task(ReactionRequest request)
        {
            if (!IsNaming(request))
            {
                return null;
            }
            string change = request.FindFact(NpcFactKeys.NameChange);
            string thing = EchoThingOf(request);
            if (thing != null && change != Restore && SpokenName(request) != null)
            {
                // 닮은 이름 (2026-12-09 세 번째): 보통 할 일("그 이름으로 불리고 싶은 마음")을 주면 상황 문장의 닮은 것을 두고 "사또라 불리고 싶어"처럼
                // 이름에만 반응했다 (E 장면 17건 중 15건). 닮은 것과 이름을 잇는 할 일을 준다 — "내 분홍빛 몸을 보니 복숭아가 생각났어?"
                // 2026-12-10: 할 일에 받은 이름도 닮은 것처럼 실제 글자로 넣는다 (EchoTasks 의 {4}~{6})
                int at = ((request.Variation + request.RelicId) % EchoTasks.Length + EchoTasks.Length) % EchoTasks.Length;
                string name = SpokenName(request);
                return string.Format(EchoTasks[at], thing, Josa(thing, "을", "를"), Josa(thing, "이", "가"), Josa(thing, "과", "와"),
                        name, Josa(name, "이", "가"), Josa(name, "이라는", "라는"));
            }
            string[] tasks = change == Restore ? RestoreTasks
                    : SpokenName(request) == null ? UnnamedTasks
                    : change == Rename ? RenameTasks : FirstTasks;
            int pick = ((request.Variation + request.RelicId) % tasks.Length + tasks.Length) % tasks.Length;
            return tasks[pick];
        }

        // 할 일은 '이름을 지어 준 일' 자체에 반응하게 쓴다 (2026-12-08). 예전 여섯 가지는 기쁜·설레는·고마운 마음처럼 감정만 달라, 모델이 "정말 고마워, 기뻐!"처럼
        // 관리 감사와 같은 꼴로 말해 플레이어가 지은 이름에 반응했는지 드러나지 않았다. 그래서
        // ① '지어 줘서 고마운 마음'은 뺐다 — 관리 감사("닦아 줘서 고마워")와 같은 꼴이다. 고마움은 이름 이야기에 곁들일 수 있어도 할 일로 주지 않는다
        // ② 이름이 생겼다·내 이름이 됐다는 일, 그 이름의 소리·어울림처럼 '이름'에만 있는 거리를 준다. 모두 '그 이름'·'내 이름'으로 이름을 가리켜, 옮겨 써도 받은 이름이 들어간다
        //    (출력 검사가 받은 이름이 없는 대사를 거른다 — MissingNameIn)
        // ③ 처음 지어 줌과 바꿈을 가른다 — "처음으로 내 이름이 생겨"는 바꿈에 맞지 않는다
        // 옮겨 써도 말이 되게 쓴다: "이제 그 이름이 내 이름이 되어 뿌듯한 마음" → "이제 몽실이가 내 이름이 되어 뿌듯해", "그 이름의 소리가 좋아 즐거운 마음" → "몽실이, 소리가 좋아 즐거워".
        // '그 이름으로 불리고 싶은 마음'은 뺐다 (2026-12-10) — 모델이 "누리봄이라고 불러줘서 고마워"처럼 이미 부른 일로 이어 써서 금칙어((이)라고 불러줘서)·
        // CalledBefore 에 걸렸다(PC 시험 처음·보통 이름 1/8). '부르다' 갈래 낱말(불리·불러·부르)은 할 일에 쓰지 않고, 이름을 자랑하고 싶은 마음으로 바꿨다
        private static readonly string[] FirstTasks =
        {
            "이제 그 이름이 내 이름이 되어 뿌듯한 마음을 한 문장으로 말한다",
            "처음으로 내 이름이 생겨 설레는 마음을 한 문장으로 말한다",
            "그 이름이 나와 잘 어울려 신나는 마음을 한 문장으로 말한다",
            "그 이름의 소리가 좋아 즐거운 마음을 한 문장으로 말한다",
            "그 이름을 자랑하고 싶은 마음을 한 문장으로 말한다",
            "그 이름을 오래 아끼고 싶은 마음을 한 문장으로 말한다"
        };

        private static readonly string[] RenameTasks =
        {
            "이제 그 이름이 내 새 이름이 되어 설레는 마음을 한 문장으로 말한다",
            "새로 받은 그 이름이 나와 잘 어울려 신나는 마음을 한 문장으로 말한다",
            "그 이름의 소리가 좋아 즐거운 마음을 한 문장으로 말한다",
            "새 이름이 그 이름이라 뿌듯한 마음을 한 문장으로 말한다",
            "그 이름을 자랑하고 싶은 마음을 한 문장으로 말한다",
            "그 이름을 오래 아끼고 싶은 마음을 한 문장으로 말한다"
        };

        // 닮은 이름의 할 일 (2026-12-09 세 번째): 닮은 것({0})과 그 이름을 잇는다 — 보고 떠올렸는지 궁금함·닮아 뿌듯함·이름을 들으니 생각남·마음에 들어 지어 준 것 같음·어울림.
        // 다른 할 일처럼 '…마음을 한 문장으로 말한다' 꼴이다 — 옮겨 써도 말이 된다 ("내 분홍빛 몸을 보고 복숭아를 떠올렸어?")
        // {1}·{2}·{3} 은 닮은 것 뒤의 을/를·이/가·과/와. 미리 만든 대사는 닮은 것 칸으로 보관하므로 '보고·보니·떠올·생각·마음에·닮·어울' 가까이로 잇는 말만 준다
        // (NpcLineSlots.ThingResembles — "내 쿠키가 맛있었구나"는 다른 것을 닮은 이름에 채우면 어긋난다)
        // {4} 는 받은 이름, {5}·{6} 은 그 뒤의 이/가·(이)라는 (2026-12-10). 예전에는 닮은 것만 실제 글자로 넣고 이름은 '그 이름'으로 가리켜, 할 일을 옮긴 대사가
        // "그 이름이 내 구름 무늬랑 꼭 닮아 뿌듯해"처럼 닮은 것만 말하고 받은 이름을 빼 MissingNameIn 에 걸렸다(PC 시험 바꿈·닮음 0/8). 둘 다 실제 글자로 넣어 옮기기만 해도 둘 다 들어간다.
        // 미리 만든 견본은 견본 이름으로 만들고 이름 칸으로 보관한다 — 할 일은 열쇠에 없다
        private static readonly string[] EchoTasks =
        {
            "내 {0}{1} 보고 {4}{6} 이름을 떠올렸는지 궁금한 마음을 한 문장으로 말한다",
            "{4}{5} 내 {0}{3} 꼭 닮아 뿌듯한 마음을 한 문장으로 말한다",
            "{4}{6} 이름을 들으니 내 {0}{2} 생각나 기쁜 마음을 한 문장으로 말한다",
            "내 {0}{2} 마음에 들어 {4}{6} 이름을 지어 준 것 같아 뿌듯한 마음을 한 문장으로 말한다",   // '반가운'은 인사로 이어진다 (GreetingIn)
            "{4}{5} 내 {0}{3} 잘 어울려 신나는 마음을 한 문장으로 말한다"
        };

        // 원래 이름으로 되돌림: 반가운 인사가 아니라 원래 이름도 좋다는 마음 ('다시'는 다시 만난 인사로 이어져 쓰지 않는다).
        // '원래 이름으로 돌려 줘서 고마운 마음'은 뺐다 (2026-12-08) — 첫 지어 줌·바꿈과 같은 까닭(관리 감사와 같은 꼴)
        private static readonly string[] RestoreTasks =
        {
            "원래 이름이 마음에 드는 기쁜 마음을 한 문장으로 말한다",
            "익숙한 원래 이름이 편안한 마음을 한 문장으로 말한다",
            "원래 이름도 소중한 마음을 한 문장으로 말한다",
            "원래 이름이 역시 내 이름 같아 뿌듯한 마음을 한 문장으로 말한다"
        };

        // 부를 수 없는 이름 — '그 이름'을 가리키지 않는다. '이름'이라는 말은 들어간다 (MissingNameIn)
        private static readonly string[] UnnamedTasks =
        {
            "이름이 생긴 기쁜 마음을 한 문장으로 말한다",
            "새 이름을 받아 설레는 마음을 한 문장으로 말한다",
            "앞으로 불릴 이름이 생겨 뿌듯한 마음을 한 문장으로 말한다"
        };

        // ---------- 기뻐할 거리 ----------

        private static string HookSentence(string hook, string thing)
        {
            switch (hook)
            {
                // '주인의 이름'으로 적으면 프롬프트가 호칭으로 바꿔 "발굴자의 이름이 담겨 있다"가 된다 — 친밀하지 않은 상대는 '발굴자'로 부르지만 그것이 그 사람의 이름은 아니다
                case HookOwner: return "그 이름에는 지어 준 사람의 이름이 담겨 있다.";
                case HookEcho: return thing == null ? null : "그 이름은 너의 " + thing + Josa(thing, "과", "와") + " 닮았다.";
                default: return null;   // 짧음·긺·되풀이는 상황 문장에 싣지 않는다 (Situation)
            }
        }

        /// <summary>닮은 이름(처음·바꿈의 닮음 거리)이면 그 닮은 것 ("까만 옻칠"), 아니면 null.</summary>
        public static string EchoThingOf(ReactionRequest request)
        {
            if (!IsNaming(request) || request.FindFact(NpcFactKeys.NameHook) != HookEcho)
            {
                return null;
            }
            return Clean(request.FindFact(NpcFactKeys.NameEcho));
        }

        /// <summary>대사(이름을 가리지 않은 것)가 닮은 이름의 닮은 것을 말했는지. 닮은 이름이 아니면 true. 받은 이름 속 글자는 세지 않는다.</summary>
        public static bool SaysEchoThing(string line, ReactionRequest request)
        {
            string thing = EchoThingOf(request);
            return thing == null || (!string.IsNullOrEmpty(line) && MissingThingIn(Masked(line, SpokenName(request), thing), request) == null);
        }

        // 조사는 이름 칸을 채울 때와 같은 규칙으로 고른다 (NpcLineSlots.Particle — 숫자는 읽는 소리, ㄹ 뒤 '로'). 따로 두면 할 일과 보관한 대사의 조사가 어긋났다
        private static string Josa(string word, string withFinal, string withoutFinal)
        {
            return NpcLineSlots.Particle(word, withFinal, withoutFinal);
        }

        /// <summary>
        /// 닮은 이름(닮음 거리)인데 대사가 그 닮은 것을 말하지 않으면 그 까닭 (없으면 null, 2026-12-09). maskedLine 은 받은 이름을 자리 표시로 가린 대사다 —
        /// 이름 속 글자('구름이'의 '구름')는 닮은 것을 말한 것으로 세지 않는다. 닮은 것 전체("까만 옻칠")나 그 두 글자 이상 낱말('옻칠'), 한 글자로 된 것('갓')을 말하고,
        /// 그 뒤 가까이(같은 문장)에 그 이름과 잇는 말(<see cref="NpcLineSlots.ThingLinkWords"/> — 닮았다·어울린다·보고·생각나·마음에)이 있어야 한다.
        /// "밤하늘, 내 옻칠이 반짝여!"는 닮은 것만 말하고 이름과 잇지 않아 걸린다 — "밤하늘, 내 옻칠이랑 꼭 닮았어!"는 된다 (CodeRabbit 리뷰).
        /// 닮은 이름에는 닮은 것을 말한 대사만 띄운다 (2026-12-09 세 번째) — "밤하늘, 정말 예쁜 이름이야!"는 어느 도깨비의 어느 이름에나 할 말이다.
        /// 모델이 말하지 않으면 한 번 더 만들고(SlmReactionGenerator), 그래도 아니면 닮은 것을 칸으로 넣은 기본 대사를 띄운다(까먹은 말이 아니다 — NpcRequestManager).
        /// 보관함은 닮은 것 칸이 있는 견본만 쓴다(NpcLineCache).
        /// 닮음이 아니면(보통·짧음·긺·되풀이·닉네임·되돌림) null.
        /// </summary>
        public static string MissingThingIn(string maskedLine, ReactionRequest request)
        {
            if (!IsNaming(request) || request.FindFact(NpcFactKeys.NameHook) != HookEcho || string.IsNullOrEmpty(maskedLine))
            {
                return null;
            }
            string thing = Clean(request.FindFact(NpcFactKeys.NameEcho));
            if (thing == null)
            {
                return null;
            }
            string core = NpcLineFilter.Normalize(maskedLine);
            var words = new List<string> { NpcLineFilter.Normalize(thing) };
            foreach (string part in thing.Split(' '))
            {
                if (part.Length >= 2)
                {
                    words.Add(NpcLineFilter.Normalize(part));
                }
            }
            bool mentioned = false;
            foreach (string word in words)
            {
                if (!core.Contains(word))
                {
                    continue;
                }
                mentioned = true;
                // 닮은 것만 말하고 그 이름과 잇지 않은 대사("밤하늘, 내 옻칠이 반짝여!")는 그 이름에 대한 반응이 아니다 — 닮은 것 뒤 가까이(같은 문장)에 잇는 말이 있어야 한다 (CodeRabbit 리뷰)
                if (NpcLineChecks.Cached(Regex.Escape(word) + "[^.!?…~]{0,8}?" + NpcLineSlots.ThingLinkWords).IsMatch(core))
                {
                    return null;
                }
            }
            return mentioned
                    ? "닮은 것 '" + thing + "'을(를) 말했지만 그 이름과 잇지 않음(닮았다·어울린다·보고·생각나…) — 그 이름에 대한 반응이 아니다"
                    : "닮은 것 '" + thing + "'을(를) 말하지 않음 — 그 도깨비다운 말이 아니다";
        }

        // 이름에 든 도깨비의 것. 두 글자 이상인 낱말("구름 무늬"의 '구름')이나 한 글자로 된 것 전체('향'·'털')가 이름에 있으면 그 것 ("구름 무늬").
        // 없으면 생김새·성격(looks) 가운데 이름에 그 낱말이 든 첫 것 ('밤바다'에게 '밤' → "까만 옻칠", '봉이'에게 '공주' → "아가씨 몸가짐", 2026-12-09).
        // 제 것의 이름을 그대로 쓴 이름을 먼저 본다 — '리본'은 봉이의 "리본"이지 "비취 리본"이 아니다
        private static string EchoedThing(string compact, Persona persona)
        {
            if (persona == null)
            {
                return null;
            }
            return OwnThingIn(compact, persona) ?? LookIn(compact, persona);
        }

        private static string LookIn(string compact, Persona persona)
        {
            if (persona.looks == null)
            {
                return null;
            }
            foreach (PersonaLook look in persona.looks)
            {
                if (look == null || string.IsNullOrEmpty(look.thing) || look.words == null)
                {
                    continue;
                }
                foreach (string word in look.words)
                {
                    if (!string.IsNullOrEmpty(word) && compact.Contains(word.Replace(" ", "")))
                    {
                        return look.thing.Trim();
                    }
                }
            }
            return null;
        }

        private static string OwnThingIn(string compact, Persona persona)
        {
            if (persona.ownThings == null)
            {
                return null;
            }
            foreach (string own in persona.ownThings)
            {
                if (string.IsNullOrEmpty(own) || NotEchoed.Contains(own.Trim()))
                {
                    continue;
                }
                string whole = own.Trim();
                if (whole.Length == 1)
                {
                    if (compact.Contains(whole))
                    {
                        return whole;
                    }
                    continue;
                }
                foreach (string part in whole.Split(' '))
                {
                    if (part.Length >= 2 && compact.Contains(part))
                    {
                        return whole;
                    }
                }
            }
            return null;
        }

        // 같은 글자가 잇달아 오거나(몽몽이·콩콩) 두 글자 묶음이 되풀이된다(토리토리)
        private static bool HasRhythm(string compact)
        {
            for (int i = 0; i + 1 < compact.Length; i++)
            {
                if (compact[i] == compact[i + 1] && IsHangul(compact[i]))
                {
                    return true;
                }
            }
            for (int i = 0; i + 3 < compact.Length; i++)
            {
                if (compact[i] == compact[i + 2] && compact[i + 1] == compact[i + 3] && IsHangul(compact[i]) && IsHangul(compact[i + 1]))
                {
                    return true;
                }
            }
            return false;
        }

        // ---------- 공용 ----------

        private static string Clean(string value)
        {
            if (value == null)
            {
                return null;
            }
            string trimmed = value.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }

        private static bool IsHangul(char c)
        {
            return c >= '가' && c <= '힣';
        }

        private static int CodePoints(string text)
        {
            int count = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (!char.IsLowSurrogate(text[i]))
                {
                    count++;
                }
            }
            return count;
        }
    }
}
