using System;
using System.Collections.Generic;
using System.Globalization;

namespace Jamkkaebi.Npc
{
    /// <summary>NpcContextBuilder가 대사 요청을 만들 때 받는 입력 양식</summary>
    public sealed class NpcContextInput
    {
        public NpcContextInput()
        {
            Memory = new List<MemoryEntry>();
        }

        public int RelicId { get; set; }

        public InteractionMode Mode { get; set; }

        public string Input { get; set; }

        /// <summary>오늘 날짜. GET /api/exhibition 응답의 today(서버 GameClock, KST 자정 기준)를 쓴다. 기기 시계를 쓰지 않는다.</summary>
        public DateTime Today { get; set; }

        /// <summary>내 전시관 spirits[].clarity</summary>
        public string Clarity { get; set; }

        /// <summary>spirits[].awakeningStage (AWAKENED · AWAKENED_PLUS · FULLY_AWAKENED).</summary>
        public string AwakeningStage { get; set; }

        /// <summary>
        /// 마지막으로 정화(관리 플레이 포함)에 성공한 시각 — 내 전시관 spirits[].lastPurifiedAt. 관리하기면 이번 관리 <b>전</b> 값이다.
        /// 서버는 판을 깰 때마다 이 값을 바꾸고 선명도는 따로 둔 기준 시각으로 센다. 그래서 재봉인에서 보통 난이도로 한 판 깨 흐려짐이 된 정령은
        /// 흐려짐이면서 이 값이 최근이다(3일 안). 흐려짐·재봉인이라고 늘 오래 방치된 것이 아니다.
        /// </summary>
        public DateTime? LastPurifiedAt { get; set; }

        /// <summary>
        /// 관리하기에서만 쓴다: 이번 관리 <b>뒤</b> 선명도. 정산 결과 응답(PurificationResultResponse)의 clarity 를 그대로 넘긴다.
        /// 보통 난이도는 한 칸만 오른다(재봉인 → 흐려짐 → 선명), 어려움·쉬움은 선명. 페이즈가 남은 중간 판은 서버(UserRelic.clearCarePlay)가
        /// 선명도·lastPurifiedAt 을 그대로 둬 관리 전과 같은 값(재봉인 → 재봉인, 흐려짐 → 흐려짐)이 온다. 비우면 선명으로 본다.
        /// </summary>
        public string ClarityAfterCare { get; set; }

        /// <summary>
        /// 주인이 이 도깨비를 관리한(관리 플레이 성공) 누적 횟수. 작업대·정화 응답의 careCount 를 그대로 넘긴다. 모르면 null.
        /// 주인 장면의 친밀도는 이 횟수로 정한다(3·7·12·20번을 채울 때마다 한 단계, NpcAddress.IntimacyOf). 손님 장면에서는 쓰지 않는다.
        /// </summary>
        public int? CareCount { get; set; }

        /// <summary>친구 전시관의 recentVisitDays (지금 열람 포함, 첫 방문이면 1). VisitDates 를 주면 그것으로 센다.</summary>
        public int? RecentVisitDays { get; set; }

        /// <summary>
        /// 서버 시각(KST, 시·분 포함). 탭 인사에 지금 시간대(새벽·아침·오전·낮·저녁·밤)를 말하게 하는 데 쓴다. 기기 시계를 쓰지 않는다.
        /// 없으면 시간대 이야기를 하지 않는다.
        /// </summary>
        public DateTime? Now { get; set; }

        /// <summary>지금 상대의 닉네임 (서버). 주인 장면은 주인, 손님 장면은 구경 온 친구. 없으면 늘 '발굴자'로 부른다.</summary>
        public string Nickname { get; set; }

        /// <summary>
        /// 지금 상대가 최근 30일에 방문한 날들 (서버의 방문 기록, 지금 방문을 포함해도 된다). 같은 날 여러 번이면 하루로 센다.
        /// 주인 장면은 GET /api/exhibition 의 recentVisitDates(주인이 내 전시관을 연 날), 손님 장면은 친구 전시관의 recentVisitDates(그 친구가 내 전시관에 온 날)를 그대로 넘긴다.
        /// 손님 장면의 호칭 단계는 이 날 수로 정한다(3·7·12·20번을 채울 때마다 한 단계, NpcAddress.VisitorLevelOf). 주인 장면의 친밀도는 CareCount 로 정하고 이 기록은 쓰지 않는다.
        /// 3단계(12번)부터 닉네임으로 부르고, 0~2단계는 '발굴자'로 부른다.
        /// 대사에는 이 날짜 그대로 "N일 전"이 들어간다.
        /// </summary>
        public List<DateTime> VisitDates { get; set; }

        /// <summary>
        /// 손님 장면: 이 친구가 오늘 이미 내 전시관에 왔었는지 (친구 전시관 응답의 visitedEarlierToday 를 그대로 넘긴다).
        /// 서버는 방문을 하루에 한 줄만 적어 같은 날 다시 와도 recentVisitDays·recentVisitDates 가 늘지 않는다 — 이 값이 없으면 같은 날 두 번째 관람이 "처음 온 친구"가 된다(2026-12-05).
        /// 참이면 방문한 날에 "오늘(아까도 왔다)"를 싣고, 30일 동안 온 날이 오늘 하루뿐이면 단골처럼 알아보기로 맞는다.
        /// </summary>
        public bool VisitedEarlierToday { get; set; }

        /// <summary>기기에 저장한 대화 기억</summary>
        public List<MemoryEntry> Memory { get; set; }

        /// <summary>페르소나가 없는 도깨비의 realStory (기본값).</summary>
        public string RealStory { get; set; }

        /// <summary>
        /// 이름 짓기(Input = NpcInputs.Name)에서만 쓴다: 서버가 저장한 이름 — PATCH /api/relics/{relicId}/spirit-name 응답의 relic.spiritName.
        /// 서버 금칙어 검사(공통 금칙어의 해로운 말 포함)를 통과한 뒤의 값이다. 기본 이름으로 되돌렸으면 기본 이름이 온다.
        /// </summary>
        public string SpiritName { get; set; }

        /// <summary>이름 짓기에서만 쓴다: 바꾸기 전에 보이던 이름 (작업대·상세의 relic.spiritName). 이름이 같으면 반응하지 않는다.</summary>
        public string PreviousSpiritName { get; set; }

        /// <summary>
        /// 이름 짓기에서만 쓴다: 요청을 name = null 로 보내 기본 이름으로 되돌렸는지. 되돌렸는지는 저장된 이름이 기본 이름인지로 가르고,
        /// 이 값은 기본 이름을 모를 때(페르소나 없는 도깨비에 DefaultSpiritName 을 넘기지 않음)와 SpiritName 이 비었을 때만 쓴다.
        /// </summary>
        public bool SpiritNameReset { get; set; }

        /// <summary>
        /// 이름 짓기에서만 쓴다: 기본 이름(서버 RelicCard·작업대·전시관 응답의 spiritDefaultName). 비우면 페르소나 이름을 쓴다(서버 시드와 같다).
        /// 처음 지어 준 것인지(바꾸기 전이 기본 이름)·원래 이름으로 되돌렸는지 가르는 데 쓴다 — 지금은 아홉 도깨비(유물 1~9) 모두 페르소나 이름과 같다. 페르소나가 없는 도깨비는 넘기지 않으면 처음 지어 줘도 '새 이름으로 바꿈'으로 본다.
        /// </summary>
        public string DefaultSpiritName { get; set; }
    }

    /// <summary>컨텍스트 구성기가 만든 것.</summary>
    public sealed class NpcContext
    {
        /// <summary>요청 관리자에 넘길 요청. 후보가 비어 있으면 띄울 반응이 없는 상황이다(버림).</summary>
        public ReactionRequest Request { get; internal set; }

        /// <summary>
        /// 상황 문장에 넣은 가장 중요한 사실이 무엇이었는지.
        /// faded · resealed · recent_care · recall · long_gap_care · story · first_visit · regular_visit · name_first · name_rename · name_restore · none
        /// </summary>
        public string KeyFact { get; internal set; }

        /// <summary>반응을 띄운 뒤 대화 기억에 남길 것. 없으면 null.</summary>
        public MemoryEntry MemoryToSave { get; internal set; }

        /// <summary>
        /// 반응을 띄우면 꺼냈음(<see cref="MemoryEntry.Recalled"/>)을 true 로 바꿀 기억 — 입력(NpcContextInput.Memory)에 있던 그 기억이다. 없으면 null.
        /// 지난 대화를 꺼낸 안부는 그 기억, 지난 대화를 꺼낸 다음 안부는 그때 남긴 "지난 일을 다시 이야기했다" 기억이다.
        /// <see cref="Finish"/> 가 띄웠으면 이 객체의 값을 true 로 바꾸고, 못 띄웠으면 이 값을 null 로 비운다.
        /// 그래서 게임은 Finish 뒤에 이 값이 null 이 아니면 저장소의 같은 기억에 Recalled = true 를 저장하면 된다.
        /// </summary>
        public MemoryEntry MemoryToMark { get; internal set; }

        private StoryRotation rotation;
        private StoryTicket story;
        private int finished;

        // 이 요청을 만든 구성기와 입력(베낀 것) — 띄운 뒤 기억이 바뀌면 구성기가 그 도깨비의 다음 안부를 미리 만들게 한다 (NpcContextBuilder.PrefetchTo, 2026-12-10)
        internal NpcContextBuilder Builder;
        internal NpcContextInput Source;

        /// <summary>이 요청에 담긴 실화 번호. 이야기 듣기가 아니거나 자료가 없으면 -1.</summary>
        public int StoryIndex
        {
            get { return story != null ? story.Index : -1; }
        }

        /// <summary>
        /// 요청 관리자의 결과로 마무리한다. 요청 하나에 한 번 부른다.
        /// <list type="bullet">
        /// <item>반응을 띄웠으면 대화 기억에 남길 것을 돌려주고, <see cref="MemoryToMark"/> 의 꺼냈음 표시를 true 로 바꾼다.</item>
        /// <item>띄우지 못했으면 이 요청에 고른 실화를 "안 들려줌"으로 되돌리고 null.</item>
        /// </list>
        /// 두 번째부터는 아무것도 하지 않고 null 을 돌려준다.
        /// </summary>
        public MemoryEntry Finish(NpcResponse response)
        {
            if (System.Threading.Interlocked.Exchange(ref finished, 1) == 1)
            {
                return null;
            }
            if (response == null || !response.ShouldShow)
            {
                if (story != null)
                {
                    rotation.Return(story);
                }
                MemoryToMark = null;   // 못 띄웠으면 표시하지 않는다 — 게임이 이 값을 보고 저장하지 않게
                return null;
            }
            if (MemoryToMark != null)
            {
                MemoryToMark.Recalled = true;
            }
            if (Builder != null && (MemoryToSave != null || MemoryToMark != null))
            {
                // 기억이 바뀌었다(들려준 이야기를 남김·지난 대화를 꺼냄·꺼낸 뒤 한 번 쉼) — 다음 안부가 다른 상황이 된다. 게임이 PrefetchTemplates 를 다시 부르지 않아도
                // 그 안부를 줄에 넣는다 (2026-12-10 기기 로그: 이야기를 들은 지 7분 뒤의 안부가 미리 만든 것 없이 그 자리에서 만들다 시간 초과 → 까먹은 말)
                Builder.MemoryChanged(this);
            }
            return MemoryToSave;
        }

        internal void HoldStory(StoryRotation storyRotation, StoryTicket ticket)
        {
            rotation = storyRotation;
            story = ticket;
        }
    }

    /// <summary>
    /// 컨텍스트 구성기. 게임 상태(NpcContextInput)를 반응 요청(ReactionRequest)으로 바꾼다.
    /// 무엇을 AI 에게 보여 줄지는 AI 가 아니라 이 규칙이 정한다 — 작은 모델은 목록에서 중요한 사실을 스스로 고르지 못한다.
    ///
    /// <para>하는 일</para>
    /// <list type="number">
    /// <item>후보 정하기: 선택지와 상대(주인/손님)에 맞는 행동만 넣는다. 손님은 도깨비를 건드릴 수 없어 관람(visit)만 된다.</item>
    /// <item>가장 중요한 사실 하나를 상황 문장에 직접 적는다. 안부 묻기는 흐려짐·재봉인 → 3일 안 관리 → 지난 대화 → 없음 순서로 본다.</item>
    /// <item>사실(Facts)은 이번 상황과 관련된 것만, 한국어 값으로 넣는다. 손님 장면에는 선명도를 넣지 않는다.</item>
    /// <item>대화 기억은 이번 행동과 관련된 것만 넣는다 (지난 대화 꺼내기는 그 기억 하나).</item>
    /// <item>이야기 듣기는 StoryRotation 으로 실화를 돌려 가며 골라 verified_story · story_index 를 넣는다. 이야기는 AI 를 부르지 않고
    /// 규칙 기반 생성기가 그 번호의 이야기 대사를 쓴다.</item>
    /// </list>
    /// 문턱값은 규칙 기반 생성기와 같다(3일, 2번). 그래서 AI 가 실패해 기본 대사로 넘어가도 같은 내용으로 대답한다.
    /// </summary>
    public sealed class NpcContextBuilder
    {
        /// <summary>이 일수 안에 관리를 받았으면 안부에서 그 관리를 떠올린다 (규칙 기반 생성기와 같다).</summary>
        public const int RecentCareDays = RuleBasedReactionGenerator.RecentCareDays;

        /// <summary>
        /// 관리 뒤 이 일수부터는 꺼낼 지난 대화가 있으면 안부에서 최근 관리보다 먼저 꺼낸다 (2026-12-09). 그보다 이르면(오늘·어제) 최근 관리를 떠올린다.
        /// 서버 기본 흐려짐이 3일이라 선명인 동안 마지막 관리는 늘 3일(RecentCareDays) 안이다 — 최근 관리를 먼저 보면 관리 기록이 있는 주인은 지난 대화를 듣지 못했다.
        /// </summary>
        public const int RecallAfterCareDays = 2;

        /// <summary>최근 30일에 이만큼 이상 온 손님은 단골이다 (규칙 기반 생성기와 같다).</summary>
        public const int RegularVisitorDays = RuleBasedReactionGenerator.RegularVisitorDays;

        /// <summary>관리 전 이만큼 지났으면 "오랜만에" 관리한 것이다. 서버에서 3일이 지나면 흐려진다 (ClarityPolicy.fadedAfter 기본 3일).</summary>
        public const int LongGapDays = 3;

        /// <summary>
        /// 서버에서 선명도 기준 시각 뒤 이만큼 지나면 재봉인된다 (ClarityPolicy.resealedAfter 기본 6일). 3일(LongGapDays)이 지나면 흐려진다.
        /// 기준 시각은 마지막 정화 시각과 다르다 — 재봉인에서 한 칸 올라 흐려짐이 되면 기준 시각은 "지금 - 3일"이라, 마지막 정화 뒤 3일이면 다시 재봉인된다.
        /// </summary>
        public const int ResealedAfterDays = 6;

        /// <summary>이 일수 안의 대화 기억만 꺼낸다.</summary>
        public const int RecallWindowDays = 7;

        private readonly PersonaCatalog personas;
        private readonly StoryRotation stories;

        // 도깨비·상대·선택지마다 이번 앱 실행에서 몇 번째 요청인지. 곁들일 거리를 돌리는 데 쓴다 (Variation)
        private readonly Dictionary<string, int> turns = new Dictionary<string, int>();
        private readonly object turnsGate = new object();

        public NpcContextBuilder(PersonaCatalog personas) : this(personas, new StoryRotation())
        {
        }

        /// <param name="stories">들려준 실화 기록. 규칙 기반 생성기에도 같은 것을 넘기면 기록을 함께 쓴다.</param>
        public NpcContextBuilder(PersonaCatalog personas, StoryRotation stories)
        {
            if (personas == null)
            {
                throw new ArgumentNullException("personas");
            }
            if (stories == null)
            {
                throw new ArgumentNullException("stories");
            }
            this.personas = personas;
            this.stories = stories;
            IncludeNamingInPrefetch = true; // 2026-12-10: 이름 짓기도 로딩 때부터 미리 만든다 (PrefetchTemplates)
            IncludeGuestInPrefetch = true;  // 2026-12-10: 손님 관람도 로딩 때부터 (배치 안 된 도깨비는 모델이 놀 때만 — NpcRequestManager.SetDisplayedRelics)
        }

        /// <summary>
        /// 이름 짓기에서 지어 준 이름을 대사에 넣어도 되는지 볼 공통 금칙어 필터 (NpcNaming.Usable — 해로운 말 묶음만 본다). 게임은 출력 검사기와 같은 필터를 넣는다.
        /// 서버가 같은 묶음으로 이름을 거절하므로 보통은 걸리지 않는다 — 서버와 목록이 어긋났을 때 해로운 이름을 입에 올리지 않게 하는 방어다. null 이면 글자(따옴표·꺾쇠·제어 문자)만 본다.
        /// </summary>
        public NpcLineFilter NameFilter { get; set; }

        /// <summary>
        /// 게임의 입력으로 요청을 만든다. 주인 장면이면 이 입력을 이 도깨비의 상태를 본 것(관측)으로 적는다 — 기억이 바뀐 뒤의 안부 견본(PrefetchTo)이 이 값을 쓴다.
        /// </summary>
        public NpcContext Build(NpcContextInput input)
        {
            return Compose(input, true);
        }

        // 요청을 만든다. observe 면 게임의 입력이다 — 관측 차례를 매겨 아는 상태에 적고, 마무리(Finish)가 그 상태를 고칠 수 있게 구성기를 붙인다.
        // 구성기가 지은 견본(미리 만들기·이름 짓기 견본·기억이 바뀐 뒤의 안부)은 관측이 아니다: 견본 값(13시·닉네임 '다온'·관리 전 견본 선명도)이나
        // 늦게 끝난 마무리의 옛 값을 새 차례로 적으면, 그 뒤에 본 실제 상태를 덮었다 (Copilot 리뷰 — 오래된 흐려짐이 새 차례를 달고 선명을 덮음)
        private NpcContext Compose(NpcContextInput input, bool observe)
        {
            if (input == null)
            {
                throw new ArgumentNullException("input");
            }
            var request = new ReactionRequest
            {
                RelicId = input.RelicId,
                Mode = input.Mode,
                Input = input.Input,
                ContentVersion = personas.contentVersion,
                Variation = NextVariation(input)
            };
            bool owner = input.Mode == InteractionMode.Owner;
            var context = new NpcContext { Request = request, KeyFact = "none", Source = Copy(input) };
            if (observe)
            {
                context.Builder = this;
                Observe(input, false);
            }

            // 친밀도: 주인이 이 도깨비를 관리한 누적 횟수가 3·7·12·20번을 채울 때마다 한 단계 (게임의 IntimacyPolicy 와 같은 기준).
            // 손님은 관리하지 않으므로 최근 30일 방문한 날 수로 같은 단계를 매긴다. 3단계부터 닉네임으로 부르고, 0~2단계(또는 닉네임 없음)는 '발굴자'
            request.Nickname = CleanNickname(input.Nickname);
            request.Intimacy = owner ? NpcAddress.IntimacyOf(input.CareCount) : NpcAddress.VisitorLevelOf(VisitCount(input));

            if (input.Input == NpcInputs.Visit)
            {
                if (!owner)
                {
                    Visit(input, context);
                }
                return context;
            }
            if (!owner)
            {
                // 손님은 도깨비를 건드릴 수 없다. 후보가 없으면 요청 관리자가 아무것도 띄우지 않는다
                request.Situation = "손님은 너를 건드릴 수 없다.";
                return context;
            }

            switch (input.Input)
            {
                case NpcInputs.Tap:
                    // 서버 시각의 시간대를 주인이 탭한 때로 녹인다 ("주인이 아침에 너를 탭했다"). 별도 문장으로 "인사에 시간대를 곁들인다"고 했더니
                    // "오늘 아침이라 반가워"처럼 시간대를 반가운 이유로 말하고, "아침에 일찍 찾아뵈었어"처럼 주체를 바꿨다(2026-11-13 시험 S01).
                    // 탭한 때로 적으면 "아침에 찾아줘서 반가워"처럼 자연스럽게 나온다. '화면이 너에게 가까이 다가왔다'는 "화면이 가까워져서"로 옮겨 뺐다
                    if (input.Now.HasValue)
                    {
                        string when = TimeOfDay(input.Now.Value);
                        // 2026-11-17 20:39 시험: "너를 불렀다"를 읽은 모델이 부른 쪽을 뒤바꿔("발굴자를 불러서 반가워") 말했다. 주인이 도깨비를 '보러 찾아왔다'고 적어 방문한 쪽이 주인임을 분명히 한다
                        // ('찾아와'를 넣어 방문한 쪽이 주인임을 분명히 한다 ("아침에 날 깨워줘서", "아침부터 반갑게 맞이해줘서"처럼 주체가 뒤바뀐 말을 줄인다)
                        // 2026-11-27 ver9 기기 시험: "너를 보러 찾아왔다"의 '너를'(프롬프트에서는 도깨비)을 모델이 플레이어에게 하는 말로 옮겨("드디어 너를 보러 저녁에 찾아왔구나",
                        // "드디어 너를 찾았네") 다듬기가 지우면 "드디어 보러 저녁에 찾아왔구나"·"드디어 찾았네" 같은 토막이 남았다. '너를 보러'를 빼고 찾아온 쪽만 적는다
                        request.Situation = "주인이 " + when + "에 찾아왔다.";
                        request.Facts.Add(new Fact(NpcFactKeys.TimeOfDay, when));
                    }
                    else
                    {
                        request.Situation = "주인이 찾아왔다.";
                    }
                    AddAwakening(input, request);
                    Candidates(request, NpcActions.Greet);
                    break;
                case NpcInputs.AskStatus:
                    AskStatus(input, context);
                    break;
                case NpcInputs.Care:
                    Care(input, context);
                    break;
                case NpcInputs.ListenStory:
                    Story(input, context);
                    break;
                case NpcInputs.Drag:
                    // 끌려갈 때는 대사를 띄우지 않는다: 두 후보 모두 대사 없는 행동(NpcActions.IsSilent)이라 모델을 부르지 않고
                    // 규칙 기반 생성기가 행동 하나를 골라 빈 대사로 돌려준다 (이 상황 문장은 프롬프트에 실리지 않는다)
                    request.Situation = "주인이 너를 손가락으로 끌어당겨 다른 자리로 옮기고 있다.";
                    Candidates(request, NpcActions.StruggleProtest, NpcActions.StrugglePlay);
                    break;
                case NpcInputs.Name:
                    Name(input, context);
                    break;
                case NpcInputs.Awaken:
                    // 처음 깨어남 (S-9, 2026-12-01): 최초 정화를 마친 도깨비를 전시관에서 처음 탭했을 때. 관리 감사(care)는 "오랜만에 관리해 주었다"는 상황이라
                    // 처음 만난 사이에 맞지 않아 따로 둔다. 정해진 대사(thank_awaken 풀)만 써서 이 상황 문장은 프롬프트에 실리지 않는다.
                    // 대화 기억에 남기지 않는다(관리 감사와 같다) — 안부에서 "처음 깨어났을 때"를 지난 대화로 꺼내지 않는다
                    request.Situation = "주인이 정화해 준 덕에 처음 깨어났다.";
                    context.KeyFact = "awaken";
                    Candidates(request, NpcActions.ThankAwaken);
                    break;
                default:
                    request.Situation = "";
                    break;
            }
            return context;
        }

        /// <summary>
        /// 미리 만들 요청들 (NpcRequestManager.Prefetch 에 넘긴다). 지금 상태(state)에서 곧 부를 가능성이 큰 선택지의 요청을 만든다:
        /// 주인 장면은 탭 인사 · 안부 묻기 · 관리하기(관리 뒤 반응, 지금 선명도가 관리 전 값), 손님 장면은 손님 관람.
        /// 이야기 듣기·끌어당기기는 모델을 쓰지 않아 넣지 않는다. state.Input 은 무시한다. 대화 기억을 저장하거나 이야기를 고르는 일은 하지 않는다.
        /// </summary>
        public List<ReactionRequest> PrefetchRequests(NpcContextInput state)
        {
            if (state == null)
            {
                throw new ArgumentNullException("state");
            }
            Observe(state, true);   // 게임의 지금 상태다 (state.Input 은 보지 않는다) — 그 상태로 지은 요청들은 관측이 아니다 (Compose)
            var requests = new List<ReactionRequest>();
            string[] inputs = state.Mode == InteractionMode.Owner
                    ? new[] { NpcInputs.Tap, NpcInputs.AskStatus, NpcInputs.Care }
                    : new[] { NpcInputs.Visit };
            foreach (string input in inputs)
            {
                var copy = new NpcContextInput
                {
                    RelicId = state.RelicId, Mode = state.Mode, Input = input, Today = state.Today, Clarity = state.Clarity,
                    ClarityAfterCare = input == NpcInputs.Care ? StepUp(state.Clarity) : null,   // 보통 난이도로 한 판 깬 뒤
                    AwakeningStage = state.AwakeningStage, LastPurifiedAt = state.LastPurifiedAt, RecentVisitDays = state.RecentVisitDays,
                    CareCount = state.CareCount, Now = state.Now, Nickname = state.Nickname, VisitDates = state.VisitDates, VisitedEarlierToday = state.VisitedEarlierToday, RealStory = state.RealStory,
                    Memory = state.Memory != null ? new List<MemoryEntry>(state.Memory) : new List<MemoryEntry>()
                };
                ReactionRequest request = Compose(copy, false).Request;
                if (request.Candidates.Count > 0 && !NpcActions.SkipsModel(request.Candidates))
                {
                    requests.Add(request);
                }
            }
            return requests;
        }

        /// <summary>
        /// <b>서버 값을 기다리지 않고</b> 미리 만들 요청들 (NpcRequestManager.PrefetchTemplate 에 넘긴다). 서버가 넘겨주는 값(시간대·닉네임·방문 횟수)은 견본으로 채운다:
        /// 시간대는 낮(state.Now 가 없으면 탭 인사만 Today 13시 — TemplateNow), 호칭은 '발굴자'(닉네임 없음), 손님 방문은 처음 온 친구(1번)·단골(3번)·같은 날 다시 온 친구(1번, 아까도 옴) 세 가지.
        /// 만든 대사에서 견본 값에 달린 말은 칸으로 남고(NpcLineSlots), 서버 값이 온 뒤의 요청이 그 칸에 실제 값을 넣어 완성한다.
        /// 주인 장면은 탭 인사, 선명도(state.Clarity)를 알면 안부 묻기·관리하기도. 손님 장면은 손님 관람. 선명도·마지막 관리·기억은 어떤 말을 할지 정하므로 견본이 아니라 state 의 값을 쓴다.
        /// 단 관리하기(정화)는 다음 정화 때 쓸 대사라 선명·흐려짐·재봉인 세 상태를 모두 만든다(CareSamples) — 주인 장면은 탭 인사·안부·정화 셋으로 5개.
        /// 지금 재봉인이거나 한 칸 올라 흐려짐이면, 마저 닦아 선명이 되는 정화도 만든다 — 6개.
        /// 안부가 지난 대화 꺼내기면 그다음 안부(꺼낸 뒤 한 번 쉬는 평소 안부)도 만든다 — 하나 더.
        /// 주인 장면이면 끝에 이름 짓기 견본(PrefetchNamingTemplates)도 붙인다 (2026-12-10, IncludeNamingInPrefetch — state.PreviousSpiritName 에 지금 이름을 넣는다).
        /// </summary>
        public List<ReactionRequest> PrefetchTemplates(NpcContextInput state)
        {
            if (state == null)
            {
                throw new ArgumentNullException("state");
            }
            Observe(state, true);   // 게임의 지금 상태다 (state.Input 은 보지 않는다). 견본(13시·견본 선명도·견본 닉네임)은 관측이 아니다 (Compose)
            var requests = new List<ReactionRequest>();
            var inputs = new List<string>();
            if (state.Mode == InteractionMode.Owner)
            {
                inputs.Add(NpcInputs.Tap);
                if (!string.IsNullOrEmpty(state.Clarity))
                {
                    inputs.Add(NpcInputs.AskStatus);
                    inputs.Add(NpcInputs.Care);
                }
            }
            else
            {
                inputs.Add(NpcInputs.Visit);
            }
            AddTemplates(state, inputs, requests);
            // 손님 관람도 로딩 때부터 (2026-12-10 기기 로그: 로딩에 넣지 않아 처음 관람은 늘 그 자리 생성 → 시간 초과 → 까먹은 말, 다음은 기본 대사).
            // 배치된 도깨비는 다른 상황처럼, 배치 안 된(도감에만 있는) 도깨비는 모델이 놀 때만 만든다 — 요청 관리자가 배치(SetDisplayedRelics)로 차례를 정한다
            if (IncludeGuestInPrefetch && state.Mode == InteractionMode.Owner)
            {
                requests.AddRange(PrefetchTemplates(GuestCopy(state)));
            }
            // 이름 짓기도 로딩 때부터 (2026-12-10): 이름 짓기 화면을 열 때 넣으면 폰(대사 하나에 수십 초)에서는 이름을 다 치기 전에 끝난 적이 없다.
            // 지금 이름(state.PreviousSpiritName — 작업대·상세의 relic.spiritName)이 기본 이름이거나 비었으면 처음 지어 줌 셋, 아니면 바꿈·되돌림.
            // 요청 관리자는 이것을 안부 묻기 뒤에 만들고(FillTier), 로딩 화면은 기다리지 않는다(WaitForPrefetchAsync)
            if (IncludeNamingInPrefetch && state.Mode == InteractionMode.Owner)
            {
                requests.AddRange(NamingTemplates(state));
            }
            // 꺼낼 지난 대화가 바뀌었으면(그 사이 꺼냈음 등) 남은 견본 작업을 줄에서 뺀다 (기억이 바뀐 뒤의 MemoryChanged 와 같다). 이 state 가 아니라 아는 상태로 가른다 —
            // 로딩 입력은 선명도·기억을 빼고 올 수 있어, 그 입력으로 지은 목록에 지난 대화가 없다고 줄의 작업을 빼면 다음 안부가 미리 만든 대사를 놓쳤다 (CodeRabbit 리뷰)
            NpcRequestManager to = PrefetchTo;
            if (to != null && state.Mode == InteractionMode.Owner)
            {
                NpcContextInput ask = KnownAskState(state.RelicId);
                if (ask != null)
                {
                    to.KeepRecalls(state.RelicId, AskStatusTemplates(ask));
                }
            }
            return requests;
        }

        // 그 상태·선택지들의 견본을 requests 에 더한다 (PrefetchTemplates · AskStatusTemplates)
        private void AddTemplates(NpcContextInput state, List<string> inputs, List<ReactionRequest> requests)
        {
            // 손님 방문은 처음 온 친구와 단골이 다른 후보(인사 / 알아보기)를 쓰므로 견본을 둘 만든다.
            // 같은 날 다시 온 친구도 상황 문장이 달라 열쇠가 다르다 — 견본이 없으면 그 손님은 늘 그 자리에서 모델을 돌렸다 (CodeRabbit 리뷰). 셋째 견본으로 만든다
            var visitSamples = new List<List<DateTime>>();
            var earlierToday = new List<bool>();
            if (state.Mode == InteractionMode.Owner)
            {
                visitSamples.Add(null);
                earlierToday.Add(false);
            }
            else
            {
                visitSamples.Add(new List<DateTime> { state.Today });
                earlierToday.Add(false);
                visitSamples.Add(new List<DateTime> { state.Today, state.Today.AddDays(-2), state.Today.AddDays(-5) });
                earlierToday.Add(false);
                visitSamples.Add(new List<DateTime> { state.Today });
                earlierToday.Add(true);
            }
            foreach (string input in inputs)
            {
                foreach (ClaritySample clarity in CareSamples(input, state))
                for (int sample = 0; sample < visitSamples.Count; sample++)
                {
                    List<DateTime> visits = visitSamples[sample];
                    var copy = new NpcContextInput
                    {
                        RelicId = state.RelicId, Mode = state.Mode, Input = input, Today = state.Today, Clarity = clarity.Before,
                        ClarityAfterCare = clarity.After,
                        AwakeningStage = state.AwakeningStage, LastPurifiedAt = clarity.LastPurifiedAt, RealStory = state.RealStory,
                        Now = TemplateNow(input, state),
                        Nickname = null,
                        VisitDates = visits,
                        VisitedEarlierToday = earlierToday[sample],
                        Memory = state.Memory != null ? new List<MemoryEntry>(state.Memory) : new List<MemoryEntry>()
                    };
                    NpcContext built = Compose(copy, false);
                    ReactionRequest request = built.Request;
                    if (request.Candidates.Count > 0 && !NpcActions.SkipsModel(request.Candidates))
                    {
                        requests.Add(request);
                    }
                    if (built.KeyFact == "recall")
                    {
                        // 지난 대화를 꺼낸 다음 안부는 평소 안부다(꺼낸 뒤 한 번 쉰다). 기억을 꺼내는 대사는 쓴 뒤 다시 만들지 않으므로
                        // 그다음 안부의 대사도 미리 만들어 둔다 — 기억이 없을 때와 같은 요청이다
                        copy.Memory = new List<MemoryEntry>();
                        ReactionRequest next = Compose(copy, false).Request;
                        if (next.Candidates.Count > 0 && !NpcActions.SkipsModel(next.Candidates))
                        {
                            requests.Add(next);
                        }
                    }
                }
            }
        }

        /// <summary>
        /// PrefetchTemplates 가 이름 짓기 견본(PrefetchNamingTemplates)도 넣는지. 기본 true (2026-12-10). 이름을 아는 상태를 넘긴다 —
        /// state.PreviousSpiritName 에 지금 이름(relic.spiritName)을, 기본 이름이 페르소나 이름과 다르면 state.DefaultSpiritName 도. 지금 이름을 비우면 처음 지어 줌 견본을 만든다.
        /// </summary>
        public bool IncludeNamingInPrefetch { get; set; }

        /// <summary>
        /// PrefetchTemplates 가 주인 장면이면 그 도깨비의 손님 관람 견본(처음 온 친구·단골·오늘 다시 온 친구, 셋)도 넣는지. 기본 true (2026-12-10).
        /// 배치 안 된 도깨비의 것도 넣는다 — 요청 관리자는 배치된 도깨비의 것을 다른 상황처럼, 배치 안 된 것은 모델이 놀 때만 만든다(NpcRequestManager.SetDisplayedRelics).
        /// </summary>
        public bool IncludeGuestInPrefetch { get; set; }

        /// <summary>
        /// 기억이 바뀐 뒤의 안부를 미리 만들 요청 관리자 (2026-12-10). 넣으면 <see cref="NpcContext.Finish"/> 가 대화 기억을 바꿀 때(들려준 이야기를 남김 · 지난 대화를 꺼냄 ·
        /// 꺼낸 뒤 한 번 쉼) 그 도깨비의 다음 안부 견본을 만들어 이 관리자의 줄에 넣는다(PrefetchTemplate). 게임은 시작할 때 한 번 <c>builder.PrefetchTo = manager</c> 를 넣으면 된다.
        /// <para>왜: 안부는 기억에 따라 상황(열쇠)이 바뀌는데 견본은 로딩 때의 기억으로만 만들었다 — 이야기를 들은 뒤의 안부(지난 대화 꺼내기)는 아무도 줄에 넣지 않아
        /// 모델이 놀고 있어도 만들지 않았고, 다시 채우지 않는 요청이라 느린 기기에서도 그 자리에서 만들다 늘 시간을 넘겼다(2026-12-10 기기 로그 1226초).</para>
        /// <para>다음 안부는 이 도깨비의 아는 상태로 만든다: 게임의 주인 장면 입력(Build · PrefetchTemplates · PrefetchRequests · PrefetchNamingTemplates)이 값마다 받은 차례로 적고,
        /// 빈 값은 앞의 값을 지우지 않는다(선명도와 마지막 관리는 따로). 관리 요청은 받을 때 서버가 준 관리 뒤 값(ClarityAfterCare · 그때 관리함)을 적는다.
        /// 기억이 바뀐 Finish 는 일어난 일(꺼냈음 · 새로 남김)만 아는 기억에 더한다 — 늦게 끝난 마무리도 그 뒤에 받은 상태를 되돌리지 않는다.
        /// 구성기가 지은 견본은 관측이 아니라 적지 않는다 (CodeRabbit · Copilot 리뷰).</para>
        /// <para>꺼낸 기억·더는 고르지 않는 기억의 견본 작업은 줄에서 뺀다(NpcRequestManager.KeepRecalls) — PrefetchTemplates 도 이 관리자가 있으면 그 상태가 꺼낼 것만 남긴다.</para>
        /// </summary>
        public NpcRequestManager PrefetchTo { get; set; }

        // 도깨비마다 아는 상태 — 주인 장면 입력(Build·PrefetchTemplates)과 마무리(관리 감사·기억이 바뀜)에서 배운 값. MemoryChanged 가 비어 있는 값을 채운다. knownGate 안에서 읽고 쓴다
        private readonly Dictionary<int, KnownState> known = new Dictionary<int, KnownState>();
        private readonly object knownGate = new object();
        private long observed; // 입력을 받은 차례 (Interlocked)

        // 아는 상태. 값마다 그 값을 본 차례(Observe 가 매긴다)를 함께 적는다 — 입력은 여러 스레드에서 오고, 예전에는 마무리(Finish)가 입력을 받은 뒤 한참 늦게 와
        // 차례 없이 덮으면 늦게 끝난 앞선 관리가 그 뒤에 본 선명함을 흐려짐으로 되돌렸다. 앞선 차례의 값은 버리고, 같거나 뒤의 차례면 쓴다 (CodeRabbit 리뷰)
        private sealed class KnownState
        {
            public readonly NpcContextInput Values;
            public long TodayAt, ClarityAt, PurifiedAt, AwakeningAt, CareCountAt, NicknameAt, RealStoryAt, MemoryAt;
            public DateTime MemoryDay; // 기억(Values.Memory)을 받은 날 — 기억의 DaysAgo 는 그날 기준이다
            // 기억을 본 적이 있는지 — 기억 목록을 넘긴 입력(비어 있어도 — 기억이 없는 도깨비다)이나 마무리가 더한 기억. Values.Memory 는 처음부터 빈 목록이라
            // 비었는지로는 '아직 모름'과 '기억 없음'을 가를 수 없다 (CodeRabbit 리뷰)
            public bool MemoryObserved;

            public KnownState(int relicId)
            {
                Values = new NpcContextInput { RelicId = relicId, Mode = InteractionMode.Owner };
            }
        }

        // 그 값을 at 차례에 본 것이 그 값의 마지막 차례보다 앞서지 않으면 차례를 적고 true (그 값을 쓴다)
        private static bool Fresh(ref long last, long at)
        {
            if (at < last)
            {
                return false;
            }
            last = at;
            return true;
        }

        // 게임의 입력을 관측한다: 차례를 매기고, 주인 장면이면 그 값을 아는 상태에 적는다 (Build · PrefetchTemplates · PrefetchRequests · PrefetchNamingTemplates).
        // snapshot 은 로딩 따위의 지금 상태다 — 그 Input 은 보지 않는다. 아는 상태에 쓰는 곳은 이것과 기억이 바뀐 마무리(MemoryChanged — 일어난 일을 더함) 뿐이다
        private void Observe(NpcContextInput input, bool snapshot)
        {
            long at = System.Threading.Interlocked.Increment(ref observed);
            if (input.Mode == InteractionMode.Owner)
            {
                Learn(input, at, snapshot);
            }
        }

        // 주인 장면 입력의 값을 at 차례에 본 것으로 배운다. 비어 있는 값은 덮지 않는다.
        // 관리 요청(snapshot 이 아닌 Input = 관리하기)은 서버가 관리 판을 마친 뒤에 오므로 관리 뒤 상태(AfterCare)를 그 차례로 적는다 — 예전에는 관리 감사를 Finish 할 때 적어,
        // 그 전에 끝난 이야기가 관리 전 흐려짐으로 다음 안부를 줄에 넣고, 관리 감사의 마무리는 아는 상태만 고쳐 '방금 관리받음' 안부를 넣지 않았다 (CodeRabbit 리뷰).
        // 로딩의 지금 상태(snapshot)는 Input 이 관리하기여도 그 선명도가 지금 값이다 — 관리 요청처럼 다루면 선명도를 적지 않거나 지어낸 관리 뒤 값을 적었다 (CodeRabbit 리뷰).
        // 선명도와 마지막 관리는 따로 본다 — 선명도만 넘긴 입력(이야기 요청 등)이 아는 마지막 관리를 지우면, 기억이 바뀐 뒤의 안부 견본이 '3일 안 관리' 대신
        // 지난 대화 꺼내기로 만들어져 다음 안부와 열쇠가 달랐다 (CodeRabbit 리뷰)
        private void Learn(NpcContextInput input, long at, bool snapshot)
        {
            lock (knownGate)
            {
                KnownState k = KnownLocked(input.RelicId);
                if (Fresh(ref k.TodayAt, at))
                {
                    k.Values.Today = input.Today;
                    k.Values.Now = input.Now;
                }
                if (!snapshot && input.Input == NpcInputs.Care)
                {
                    string clarity;
                    DateTime? purified;
                    AfterCare(input, out clarity, out purified);
                    if (Fresh(ref k.ClarityAt, at))
                    {
                        k.Values.Clarity = clarity;
                    }
                    if (purified.HasValue && Fresh(ref k.PurifiedAt, at))
                    {
                        k.Values.LastPurifiedAt = purified;
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(input.Clarity) && Fresh(ref k.ClarityAt, at))
                    {
                        k.Values.Clarity = input.Clarity;
                    }
                    if (input.LastPurifiedAt.HasValue && Fresh(ref k.PurifiedAt, at))
                    {
                        k.Values.LastPurifiedAt = input.LastPurifiedAt;
                    }
                }
                if (!string.IsNullOrEmpty(input.AwakeningStage) && Fresh(ref k.AwakeningAt, at))
                {
                    k.Values.AwakeningStage = input.AwakeningStage;
                }
                if (input.CareCount.HasValue && Fresh(ref k.CareCountAt, at))
                {
                    k.Values.CareCount = input.CareCount;
                }
                if (input.Nickname != null && Fresh(ref k.NicknameAt, at))
                {
                    k.Values.Nickname = input.Nickname;
                }
                if (input.RealStory != null && Fresh(ref k.RealStoryAt, at))
                {
                    k.Values.RealStory = input.RealStory;
                }
                if (input.Memory != null)
                {
                    // 빈 목록도 본 것이다(기억이 없는 도깨비). 다만 아는 기억을 지우지는 않는다 — 비어 있지 않을 때만 바꾼다
                    k.MemoryObserved = true;
                    if (input.Memory.Count > 0 && Fresh(ref k.MemoryAt, at))
                    {
                        k.Values.Memory = new List<MemoryEntry>(input.Memory);
                        k.MemoryDay = input.Today.Date;
                    }
                }
            }
        }

        // knownGate 안에서 부른다. 아는 기억을 day 기준으로 (DaysAgo 를 받은 날에서 지난 날만큼 더한다). 날이 같으면 같은 항목 객체 — Finish 가 바꾼 꺼냈음 표시가 보이게.
        // 다른 날이면 새 항목 — 게임의 MemoryEntry 를 바꾸지 않는다. 예전에는 받은 날의 나이 그대로 써, 로딩 때 7일 전이던 이야기가 다음 날 견본에서도 7일 전이라
        // 지난 대화로 꺼낼 기억(7일 안)을 잘못 골랐다 — 실제 다음 안부는 8일 전으로 보아 새 이야기를 꺼내 열쇠가 달랐다 (CodeRabbit 리뷰)
        private static List<MemoryEntry> KnownMemoryLocked(KnownState k, DateTime day)
        {
            if (k.Values.Memory == null)
            {
                return new List<MemoryEntry>();
            }
            int shift = (day.Date - k.MemoryDay).Days;
            var memory = new List<MemoryEntry>(k.Values.Memory.Count);
            foreach (MemoryEntry entry in k.Values.Memory)
            {
                memory.Add(entry == null || shift <= 0 ? entry
                        : new MemoryEntry(entry.DaysAgo + shift, entry.ActionId, entry.Summary) { Recalled = entry.Recalled });
            }
            return memory;
        }

        // knownGate 안에서 부른다. 그 도깨비의 아는 상태 (없으면 만든다)
        private KnownState KnownLocked(int relicId)
        {
            KnownState k;
            if (!known.TryGetValue(relicId, out k))
            {
                k = new KnownState(relicId);
                known[relicId] = k;
            }
            return k;
        }

        // 관리 감사 요청의 입력으로 본 관리 뒤 상태 (서버와 같다): 선명도는 ClarityAfterCare(비면 선명). 마지막 관리는 선명도가 바뀐 판이면 그때(Now, 없으면 Today),
        // 페이즈가 남은 중간 판(흐려짐·재봉인 그대로)이면 서버가 마지막 정화를 그대로 두므로 입력이 준 마지막 관리 그대로 — 모르면(null) 모른다.
        // 예전에는 중간 판에서 날짜를 적지 않아, 새 구성기에서 넘긴 어제 날짜를 버리고 '오래 관리 안 함'으로 다음 안부를 만들어 실제 안부(어제 관리)와 열쇠가 달랐다 (CodeRabbit 리뷰)
        private static void AfterCare(NpcContextInput care, out string clarity, out DateTime? lastPurifiedAt)
        {
            string before = Upper(care.Clarity);
            clarity = string.IsNullOrEmpty(care.ClarityAfterCare) ? "CLEAR" : Upper(care.ClarityAfterCare);
            bool unchanged = clarity == before && (clarity == "FADED" || clarity == "RESEALED");
            lastPurifiedAt = unchanged ? care.LastPurifiedAt : (care.Now ?? care.Today);
        }

        // NpcContext.Finish 가 기억을 바꾼 뒤 부른다: 기억에 일어난 일(꺼냈음 · 새로 남김)을 아는 기억에 더하고, 지금 아는 상태로 그 도깨비의 다음 안부 견본을
        // PrefetchTo 의 줄에 넣는다. 예외를 던지지 않는다 (Finish 는 게임의 마무리라 실패하면 안 된다).
        // 이 요청의 입력은 받을 때(Build) 그 차례로 이미 배웠다 — 마무리는 입력을 다시 적지 않고 일어난 일만 더한다. 예전에는 이 요청의 입력에 빈 값만 채워 견본을 지어,
        // 늦게 끝난 이야기 요청이 그 사이 받은 선명 대신 제 입력의 흐려짐으로 견본을 만들었고, 그 견본을 짓는 Build 가 흐려짐을 새 차례로 적어 선명을 덮었다 (Copilot 리뷰)
        internal void MemoryChanged(NpcContext context)
        {
            NpcRequestManager to = PrefetchTo;
            NpcContextInput source = context.Source;
            if (source == null || source.Mode != InteractionMode.Owner)
            {
                return;
            }
            try
            {
                NpcContextInput next;
                lock (knownGate)
                {
                    KnownState k = KnownLocked(source.RelicId);
                    if (context.MemoryToMark != null)
                    {
                        MarkRecalledLocked(k, context.MemoryToMark, source.Today);
                    }
                    if (context.MemoryToSave != null)
                    {
                        AddMemoryLocked(k, context.MemoryToSave, source.Today);   // 게임이 뒤에 붙이는 것과 같다
                    }
                    next = AskStateLocked(k);
                }
                if (to == null || string.IsNullOrEmpty(next.Clarity))
                {
                    return;   // 선명도를 모르면 안부 견본을 만들 수 없다 (PrefetchTemplates 와 같다)
                }
                List<ReactionRequest> templates = AskStatusTemplates(next);
                to.KeepRecalls(source.RelicId, templates);   // 꺼낸 기억·더는 고르지 않는 기억의 견본 작업은 줄에서 뺀다 (Copilot 리뷰)
                foreach (ReactionRequest template in templates)
                {
                    to.PrefetchTemplate(template);
                }
            }
            catch (Exception)
            {
                // 미리 만들지 못해도 마무리는 끝난다 — 그 안부는 쓸 때 그 자리에서 만들거나 기본 대사
            }
        }

        // 이 도깨비의 아는 상태로 지은 안부 입력. 선명도나 기억을 본 적이 없으면(꺼낼 지난 대화를 정할 수 없다) null
        private NpcContextInput KnownAskState(int relicId)
        {
            lock (knownGate)
            {
                KnownState k;
                if (!known.TryGetValue(relicId, out k) || string.IsNullOrEmpty(k.Values.Clarity) || !k.MemoryObserved)
                {
                    return null;
                }
                return AskStateLocked(k);
            }
        }

        // knownGate 안에서 부른다. 지금 아는 상태로 지은 안부 입력 — 기억이 바뀐 뒤의 안부 견본은 늦게 끝난 마무리여도 그 뒤에 본 상태로 짓는다
        private static NpcContextInput AskStateLocked(KnownState k)
        {
            NpcContextInput v = k.Values;
            return new NpcContextInput
            {
                RelicId = v.RelicId, Mode = InteractionMode.Owner, Input = NpcInputs.AskStatus, Today = v.Today, Now = v.Now, Clarity = v.Clarity,
                LastPurifiedAt = v.LastPurifiedAt, AwakeningStage = v.AwakeningStage, CareCount = v.CareCount, Nickname = v.Nickname, RealStory = v.RealStory,
                Memory = KnownMemoryLocked(k, v.Today)
            };
        }

        /// <summary>시험용: 그 도깨비의 아는 상태로 지은 안부 입력(기억이 바뀐 뒤의 안부 견본이 쓰는 것). 아는 것이 없으면 null. Verify 가 견본·늦은 마무리가 아는 상태를 바꾸지 않는지 본다. 게임에서는 쓰지 않는다.</summary>
        internal NpcContextInput KnownStateForTest(int relicId)
        {
            lock (knownGate)
            {
                KnownState k;
                return known.TryGetValue(relicId, out k) ? AskStateLocked(k) : null;
            }
        }

        // knownGate 안에서 부른다. 꺼낸 기억(mark — Finish 가 이미 꺼냈음으로 바꿨다, DaysAgo 는 markDay 기준)을 아는 기억에서도 꺼냈음으로. 같은 객체면 이미 바뀌었다.
        // 그 뒤에 받은 입력이 기억을 새 객체로 넘겼으면 같은 날·같은 일의 항목을 꺼냈음인 새 항목으로 갈아 끼운다 (게임의 항목은 바꾸지 않는다)
        private static void MarkRecalledLocked(KnownState k, MemoryEntry mark, DateTime markDay)
        {
            List<MemoryEntry> memory = k.Values.Memory;
            if (memory == null || memory.Exists(e => ReferenceEquals(e, mark)))
            {
                return;
            }
            int ago = mark.DaysAgo + (k.MemoryDay - markDay.Date).Days;
            int index = memory.FindIndex(e => e != null && !e.Recalled && e.ActionId == mark.ActionId && e.Summary == mark.Summary && e.DaysAgo == ago);
            if (index >= 0)
            {
                MemoryEntry found = memory[index];
                memory[index] = new MemoryEntry(found.DaysAgo, found.ActionId, found.Summary) { Recalled = true };
            }
        }

        // knownGate 안에서 부른다. 새로 남긴 기억(DaysAgo 는 day 기준)을 아는 기억에 더한다. 아는 기억의 날이 더 이르면 그 날로 옮긴 뒤 더한다
        private static void AddMemoryLocked(KnownState k, MemoryEntry entry, DateTime day)
        {
            k.MemoryObserved = true;
            if (k.Values.Memory == null || k.Values.Memory.Count == 0)
            {
                k.Values.Memory = new List<MemoryEntry> { entry };
                k.MemoryDay = day.Date;
                return;
            }
            if (k.Values.Memory.Exists(e => ReferenceEquals(e, entry)))
            {
                return;
            }
            if (day.Date > k.MemoryDay)
            {
                k.Values.Memory = KnownMemoryLocked(k, day);
                k.MemoryDay = day.Date;
            }
            int shift = (k.MemoryDay - day.Date).Days;
            k.Values.Memory.Add(shift == 0 ? entry : new MemoryEntry(entry.DaysAgo + shift, entry.ActionId, entry.Summary) { Recalled = entry.Recalled });
        }

        // 그 상태의 안부 견본 (PrefetchTemplates 의 안부 — 지난 대화를 꺼낼 차례면 그다음 평소 안부도)
        internal List<ReactionRequest> AskStatusTemplates(NpcContextInput state)
        {
            var requests = new List<ReactionRequest>();
            AddTemplates(state, new List<string> { NpcInputs.AskStatus }, requests);
            return requests;
        }

        // 주인 장면 입력으로 손님 관람 견본을 만들 입력 (같은 도깨비·같은 날. 손님 장면은 선명도·기억을 쓰지 않는다)
        private static NpcContextInput GuestCopy(NpcContextInput state)
        {
            return new NpcContextInput
            {
                RelicId = state.RelicId, Mode = InteractionMode.Visitor, Input = NpcInputs.Visit, Today = state.Today, Now = state.Now,
                AwakeningStage = state.AwakeningStage, RealStory = state.RealStory, DefaultSpiritName = state.DefaultSpiritName
            };
        }

        // 입력을 베낀다 (기억 목록은 새 목록, 기억 항목은 같은 객체 — Finish 가 바꾼 꺼냈음 표시가 보이게)
        private static NpcContextInput Copy(NpcContextInput input)
        {
            return new NpcContextInput
            {
                RelicId = input.RelicId, Mode = input.Mode, Input = input.Input, Today = input.Today, Clarity = input.Clarity, AwakeningStage = input.AwakeningStage,
                LastPurifiedAt = input.LastPurifiedAt, ClarityAfterCare = input.ClarityAfterCare, CareCount = input.CareCount, RecentVisitDays = input.RecentVisitDays,
                Now = input.Now, Nickname = input.Nickname, VisitDates = input.VisitDates != null ? new List<DateTime>(input.VisitDates) : null,
                VisitedEarlierToday = input.VisitedEarlierToday, Memory = input.Memory != null ? new List<MemoryEntry>(input.Memory) : new List<MemoryEntry>(),
                RealStory = input.RealStory, SpiritName = input.SpiritName, PreviousSpiritName = input.PreviousSpiritName, SpiritNameReset = input.SpiritNameReset,
                DefaultSpiritName = input.DefaultSpiritName
            };
        }

        /// <summary>
        /// 견본 요청의 서버 시각. 서버 시각이 있으면 그대로, 없으면 탭 인사에만 견본 시간대(Today 13시, 낮)를 넣는다.
        /// 서버 시각은 탭 인사의 시간대 말고도 덜 나은 흐려짐을 정하는 데 쓰인다(PartlyRestored — 시각이 있으면 지난 시간, 없으면 날짜로 센 날 수).
        /// 안부·관리 견본에 지어낸 13시를 넣으면 같은 상태의 실제 요청(서버 시각 없음 → 날짜)과 다른 상황을 골라, 상황이 남는 열쇠(NpcLineCache.TemplateKeyOf)가
        /// 어긋났다 — 12-01 23시 정화·12-04 흐려짐은 날짜로 3일(방치)인데 견본은 62시간(덜 나음)으로 만들었다 (CodeRabbit 리뷰)
        /// </summary>
        internal static DateTime? TemplateNow(string input, NpcContextInput state)
        {
            if (state.Now.HasValue)
            {
                return state.Now;
            }
            return input == NpcInputs.Tap ? state.Today.Date.AddHours(13) : (DateTime?)null;
        }

        /// <summary>
        /// 이름 짓기 반응을 <b>이름을 받기 전에</b> 미리 만들 요청들 (NpcRequestManager.PrefetchTemplate 에 넘긴다). 게임은 이름 짓기 화면(각성 리빌·정령 상세의 이름 수정)을
        /// 열 때도 부를 수 있지만, 2026-12-10 부터는 로딩의 PrefetchTemplates 가 주인 장면이면 이것도 넣는다(IncludeNamingInPrefetch) — 폰은 대사 하나에 수십 초라
        /// 화면을 열 때 넣으면 이름을 다 치기 전에 끝난 적이 없다. 요청 관리자는 이것을 안부 묻기 뒤에, 상황마다 2개(NpcRequestManager.NameTarget) 만든다.
        /// <list type="bullet">
        /// <item>견본 이름으로 만든다. 만든 대사의 이름은 {이름} 칸이 되고(NpcLineSlots), 열쇠(NpcLineCache.TemplateKeyOf)에는 이름이 없어 실제 이름이 오면 같은 꼴·거리의 대사를 채워 쓴다.</item>
        /// <item>거리 없음 · 짧음(두 글자) · 긺(여섯 글자 이상) · 되풀이 · 닉네임이 듦의 다섯 — 견본 이름이 그 거리가 되도록 골랐다. 닉네임이 든 이름은 견본 닉네임('다온')과
        /// 그것이 든 견본 이름('다온별')으로 만든다 — 이름 속 닉네임은 {이름} 칸이, 상대를 부르는 말은 {호칭} 칸이 맡아 실제 닉네임·이름으로 채운다.
        /// 닮음은 그 도깨비의 것마다 하나씩 만든다(구름 무늬·날개·머리장식…, 도깨비마다 4~5개) — 닮은 것이 상황 문장과 열쇠에 들어가 것마다 열쇠가 다르다.</item>
        /// <item>state.PreviousSpiritName(지금 보이는 이름)이 기본 이름이면 처음 지어 줌, 아니면 바꿈 다섯 + 원래 이름으로 되돌림 하나.</item>
        /// <item>페르소나 없는 도깨비는 모델을 쓰지 않아(늘 기본 대사) 없다. 닉네임·친밀도는 견본('발굴자')이다 — 열쇠에 없다.</item>
        /// </list>
        /// </summary>
        public List<ReactionRequest> PrefetchNamingTemplates(NpcContextInput state)
        {
            if (state == null)
            {
                throw new ArgumentNullException("state");
            }
            Observe(state, true);
            return NamingTemplates(state);
        }

        // 이름 짓기 견본 (PrefetchNamingTemplates · PrefetchTemplates). 관측하지 않는다 — 부른 쪽이 state 를 이미 관측했다
        private List<ReactionRequest> NamingTemplates(NpcContextInput state)
        {
            var requests = new List<ReactionRequest>();
            Persona persona = personas.Find(state.RelicId);
            if (persona == null || state.Mode != InteractionMode.Owner)
            {
                return requests;
            }
            string defaultName = !string.IsNullOrEmpty(state.DefaultSpiritName) ? state.DefaultSpiritName.Trim() : persona.name;
            string current = string.IsNullOrEmpty(state.PreviousSpiritName) || state.PreviousSpiritName.Trim().Length == 0 ? defaultName : state.PreviousSpiritName.Trim();
            // 상황별 하나 (2026-11-30): 보통(짧음·긺·되풀이도 같은 열쇠) · 닉네임이 듦 · 닮음(무엇을 닮았든 한 견본 — 닮은 것은 칸). 바꾸는 화면이면 되돌림 하나 더.
            // 예전에는 거리마다, 닮은 것마다 만들어 도깨비마다 10개 안팎이었다(PC 시험에서도 미리 만들기 5분 넘음). 쓰면 쓴 상황 하나만 다시 만든다(RefillAfterUse)
            // 견본 이름이 지금 이름과 같으면 같은 거리의 다음 견본 이름을 쓴다 — 같은 이름은 '그대로'(반응 없음)라 그 상황의 견본이 빠졌다 (CodeRabbit 리뷰).
            // 실제로 같은 이름을 다시 저장하면 반응하지 않는 것은 그대로다(NpcNaming.Change)
            foreach (string[] sample in NamingSamples)
            {
                for (int i = 2; i < sample.Length; i++)
                {
                    ReactionRequest made = NamingSample(state, sample[i], current, defaultName, sample[1], sample[0]);
                    if (made != null)
                    {
                        requests.Add(made);
                        break;
                    }
                }
            }
            // 닮음: 그 도깨비의 것 가운데 견본 이름이 닮음으로 잡히는 첫 것 하나로 만든다 (대사의 닮은 것은 {닮은것} 칸이 되어 실제로 닮은 것으로 채운다).
            // 견본 이름이 지금 이름과 같으면 다른 끝 글자로
            ReactionRequest echo = null;
            foreach (string own in persona.ownThings ?? new List<string>())
            {
                foreach (string suffix in EchoSampleSuffixes)
                {
                    echo = NamingSample(state, EchoSampleName(own, suffix), current, defaultName, null, NpcNaming.HookEcho);
                    if (echo != null)
                    {
                        break;
                    }
                }
                if (echo != null)
                {
                    requests.Add(echo);
                    break;
                }
            }
            if (current != defaultName)
            {
                NpcContext restore = Compose(NamingCopy(state, null, current, defaultName, true, null), false);
                if (restore.Request.Candidates.Count > 0)
                {
                    requests.Add(restore.Request);
                }
            }
            return requests;
        }

        // 미리 만들 견본: { 거리("" = 보통), 견본 닉네임(없으면 null), 견본 이름… }. 이름은 지금 이름과 같으면 다음 것을 쓴다.
        // 받침이 있고(조사를 받침 있는 꼴로 읽는다) 아홉 도깨비의 것을 닮지 않는 드문 이름이다 — 닮으면 NamingSample 이 거리가 달라 버리고 다음 견본을 쓴다
        private static readonly string[][] NamingSamples =
        {
            new[] { "", null, "누리봄", "하람솔" },
            new[] { NpcNaming.HookOwner, "다온", "다온별", "다온솔" }
        };

        // 닮음 견본 이름의 끝 글자 (지금 이름과 같으면 다음 것)
        private static readonly string[] EchoSampleSuffixes = { "솜", "별" };

        // 견본 이름 하나로 만든 이름 짓기 요청. 지금 이름과 같거나, 원래 이름으로 되돌린 것이 되거나, 거리(hook, "" = 없음)가 다르면 null
        private ReactionRequest NamingSample(NpcContextInput state, string name, string current, string defaultName, string nickname, string hook)
        {
            if (name == null || name == current)
            {
                return null;
            }
            ReactionRequest request = Compose(NamingCopy(state, name, current, defaultName, false, nickname), false).Request;
            bool fits = request.Candidates.Count > 0 && request.FindFact(NpcFactKeys.NameChange) != NpcNaming.Restore
                    && (request.FindFact(NpcFactKeys.NameHook) ?? "") == hook;
            return fits ? request : null;
        }

        // 닮음 견본 이름: 그 것의 두 글자 이상 낱말(한 글자로 된 것이면 그 글자) + 끝 글자('솜', 지금 이름과 같으면 '별') — 받침이 있어 조사를 받침 있는 꼴로 읽는다. 낱말이 없으면 null
        private static string EchoSampleName(string own, string suffix)
        {
            string whole = own == null ? "" : own.Trim();
            if (whole.Length == 0)
            {
                return null;
            }
            if (whole.Length == 1)
            {
                return whole + suffix;
            }
            foreach (string part in whole.Split(' '))
            {
                if (part.Length >= 2)
                {
                    return part + suffix;
                }
            }
            return null;
        }

        // nickname: 견본 닉네임 (닉네임이 든 이름의 견본만). 관리 횟수는 넘기지 않아 친밀하지 않은 상대('발굴자')로 만든다 — 열쇠에 친밀도가 없고, 부르는 말은 {호칭} 칸이다
        private static NpcContextInput NamingCopy(NpcContextInput state, string name, string current, string defaultName, bool reset, string nickname)
        {
            return new NpcContextInput
            {
                RelicId = state.RelicId, Mode = InteractionMode.Owner, Input = NpcInputs.Name, Today = state.Today, Now = state.Now, Clarity = state.Clarity,
                AwakeningStage = state.AwakeningStage, LastPurifiedAt = state.LastPurifiedAt, RealStory = state.RealStory,
                Nickname = nickname,
                SpiritName = name, PreviousSpiritName = current, DefaultSpiritName = defaultName, SpiritNameReset = reset,
                Memory = new List<MemoryEntry>()
            };
        }

        // 견본 하나: 관리 전 선명도, 마지막 정화 시각, 관리 뒤 선명도(관리하기만, 아니면 null)
        private sealed class ClaritySample
        {
            public ClaritySample(string before, DateTime? lastPurifiedAt, string after)
            {
                Before = before;
                LastPurifiedAt = lastPurifiedAt;
                After = after;
            }

            public string Before { get; private set; }

            public DateTime? LastPurifiedAt { get; private set; }

            public string After { get; private set; }
        }

        // 정화(관리)는 지금 상태가 아니라 <b>다음 정화 때의 상태</b>로 쓸 대사다. 다음 정화가 언제일지 모르므로 세 상태(선명·흐려짐·재봉인)를 모두 견본으로 만든다.
        // 날 수는 견본(1·5·8일)이고 대사에서는 {날수} 칸으로 남는다. 관리 뒤 선명도는 보통 난이도로 한 판 깬 값이다(재봉인 → 흐려짐, 흐려짐 → 선명) —
        // 어려움으로 재봉인에서 바로 선명이 되면 견본과 달라 그 자리에서 만든다.
        // 지금 재봉인이거나 한 칸 올라 흐려짐이면(PartlyRestored) 마저 닦는 정화(최근에 관리받은 흐려짐 → 선명)가 곧 온다 — 그 견본도 만든다.
        // 다른 선택지는 지금 상태 하나만 쓴다
        private static List<ClaritySample> CareSamples(string input, NpcContextInput state)
        {
            var samples = new List<ClaritySample>();
            if (input != NpcInputs.Care)
            {
                samples.Add(new ClaritySample(state.Clarity, state.LastPurifiedAt, null));
                return samples;
            }
            DateTime today = state.Today.Date;
            samples.Add(new ClaritySample("CLEAR", today.AddDays(-1), "CLEAR"));
            samples.Add(new ClaritySample("FADED", today.AddDays(-(LongGapDays + 2)), "CLEAR"));
            samples.Add(new ClaritySample("RESEALED", today.AddDays(-(ResealedAfterDays + 2)), "FADED"));
            string now = Upper(state.Clarity);
            if (now == "RESEALED" || PartlyRestored(now, state.LastPurifiedAt, state.Now, state.Today))
            {
                samples.Add(new ClaritySample("FADED", today, "CLEAR"));
            }
            return samples;
        }

        /// <summary>
        /// 흐려짐인데 마지막 정화가 3일(LongGapDays) 안인지: 재봉인에서 보통 난이도로 한 칸 올라 흐려짐이 된 정령이다.
        /// 오래 방치한 것이 아니라 아직 덜 나은 것이다 (방치해서 흐려지려면 마지막 정화 뒤 3일이 지나야 한다).
        /// 날짜로 센 날 수만 있을 때 쓴다 — 서버 시각을 알면 지난 시간으로 보는 아래 겹쳐 쓰기를 쓴다.
        /// </summary>
        public static bool PartlyRestored(string clarity, int? daysSinceCare)
        {
            return Upper(clarity) == "FADED" && daysSinceCare.HasValue && daysSinceCare.Value < LongGapDays;
        }

        /// <summary>
        /// 덜 나은 흐려짐인지를 마지막 정화 뒤 <b>지난 시간</b>으로 정한다 (CodeRabbit 리뷰). 서버는 선명도를 기준 시각 뒤 지난 시간(Duration)으로 정해,
        /// 23시에 한 칸 올라 흐려짐이 된 정령은 사흘 뒤 0시 1분(49시간 1분 뒤)에도 흐려짐이다 — 날짜로 세면 3일이라 오래 방치한 것으로 잘못 봤다.
        /// 한 칸 올라 흐려짐이 되면 재봉인까지 흐려짐 구간(6일 − 3일, Lv.3 건물이면 7일 − 4일)이 3일 남고, 방치해서 흐려지려면 마지막 정화 뒤 3일(Lv.3 은 4일)이
        /// 지나야 하므로 "흐려짐이고 마지막 정화 뒤 72시간이 안 지났다"면 덜 나은 것이다. 보여 주는 날 수(사실 last_care_days_ago·"N일 전")는 그대로 날짜로 센다.
        /// 서버 시각(now)이나 마지막 정화 시각을 모르면 날짜로 센 날 수로 본다 — 날짜로 2일 안이면 지난 시간도 3일이 안 되므로 덜 나은 것이 확실하다.
        /// </summary>
        public static bool PartlyRestored(string clarity, DateTime? lastPurifiedAt, DateTime? now, DateTime today)
        {
            if (!lastPurifiedAt.HasValue || !now.HasValue)
            {
                return PartlyRestored(clarity, DaysSince(lastPurifiedAt, today));
            }
            return Upper(clarity) == "FADED" && now.Value - lastPurifiedAt.Value < TimeSpan.FromDays(LongGapDays);
        }

        /// <summary>
        /// 덜 나은 흐려짐의 안부 상황 문장 가운데 상태 부분. PromptAssembler.PartlyRestoredAsk 가 이 문장으로도 덜 나은 흐려짐을 알아본다 —
        /// 지난 시간으로 정하면 날짜로 센 날 수(사실 칸)가 3일이어도 덜 나은 흐려짐일 수 있다 (CodeRabbit 리뷰). run.py 의 PARTLY_RESTORED_EVENT 와 같다.
        /// </summary>
        public const string PartlyRestoredSituation = "너는 최근에 관리를 받아 다시 깨어났지만 아직 흐리다.";

        // 보통 난이도로 한 판 깬 뒤의 선명도: 재봉인 → 흐려짐, 그 밖은 선명. 모르면 null(선명으로 본다)
        private static string StepUp(string clarity)
        {
            string value = Upper(clarity);
            if (string.IsNullOrEmpty(value))
            {
                return null;
            }
            return value == "RESEALED" ? "FADED" : "CLEAR";
        }

        // ---------- 선택지별 ----------

        private void AskStatus(NpcContextInput input, NpcContext context)
        {
            ReactionRequest request = context.Request;
            string clarity = Upper(input.Clarity);
            int? days = DaysSince(input.LastPurifiedAt, input.Today);
            string situation = "주인이 안부를 물었다.";
            // 지난 대화를 꺼낸 뒤 아직 안부를 평소대로 한 적이 없으면(가장 최근 recall_talk 에 표시가 없으면) 이번 안부는 평소대로 하고,
            // 띄운 뒤 그 recall_talk 에 표시해 한 번 쉰 것을 남긴다 — 안부마다 기억만 꺼내지 않고 선명도·관리 이야기도 하게 (①②④ 모두 쉰 것으로 친다)
            MemoryEntry rest = PendingRest(input.Memory);
            context.MemoryToMark = rest;

            if (clarity == "FADED" || clarity == "RESEALED")
            {
                // ① 흐려짐·재봉인: 관리를 부탁해야 하므로 가장 먼저 본다
                bool resealed = clarity == "RESEALED";
                // 재봉인은 "다시 봉인되었다"만 적으면 Gemma 가 관리를 부탁하지 않았다(0/3). 흐려진 끝에 봉인됐고 닦아 줘야
                // 깨어난다는 것까지 적으면 4/4 부탁했다. 흐려짐도 "흐려졌다"만 적으면 Mi:dm 이 상태만 말하고 부탁하지 않았다(0/3).
                // 며칠인지는 '오래'로 줄인다(며칠은 사실 칸에 있다). "9일 동안 관리를 못 받아 흐려졌어요."처럼 앞 문장이 길면
                // Kanana 의 부탁이 40자를 한 글자 넘겨 잘렸다(S03 0/3, 2026-11-11). 부탁을 이유보다 앞에 두는 것도 해 봤지만
                // Kanana 는 그래도 흐려진 이야기부터 했다. 작은 모델은 상황 문장을 그대로 옮기므로 '~서'로 잇지 않고 짧은 문장
                // 둘로 쓴다 ("~해 흐려져서, ~" 를 옮겨 "닦아 주셔서 선명해져서"처럼 '~서'가 겹쳤다)
                // 재봉인에서 한 칸 올라 흐려짐이 된 정령(PartlyRestored)은 방금 관리받았다 — "오래 관리를 받지 못해"가 아니라 아직 덜 나은 것으로 적는다.
                // 날짜는 적지 않는다(상황 문장은 미리 만든 대사의 열쇠라, 날짜가 들어가면 날마다 다른 열쇠가 된다. 날 수는 사실 칸에 있다)
                if (!resealed && PartlyRestored(clarity, input.LastPurifiedAt, input.Now, input.Today))
                {
                    request.Situation = situation + " " + PartlyRestoredSituation + " 주인에게 마저 닦아 달라고 부탁한다.";
                }
                else
                {
                    request.Situation = situation + " 너는 오래 관리를 받지 못해 "
                            + (resealed ? "흐려지다 못해 다시 봉인되었다. 주인에게 깨워 달라고 부탁한다."
                                        : "흐려졌다. 주인에게 닦아 달라고 부탁한다.");
                }
                context.KeyFact = resealed ? "resealed" : "faded";
                AddClarity(input, request);
                AddLastCare(days, request);
                Candidates(request, NpcActions.AnswerStatus);
                return;
            }
            // 관리 뒤 2일(RecallAfterCareDays)부터는 꺼낼 지난 대화가 있으면 최근 관리보다 먼저 꺼낸다 (2026-12-09). 서버 기본 흐려짐이 3일이 되며
            // 선명인 동안은 늘 3일 안이라, 최근 관리를 먼저 보면 관리 기록이 있는 주인은 지난 대화를 듣지 못했다 (CodeRabbit 리뷰). 꺼낼 것이 없으면 3일 안은 그대로 최근 관리
            MemoryEntry recall = rest == null ? RecallTarget(input.Memory) : null;
            bool recallFirst = recall != null && days.HasValue && days.Value >= RecallAfterCareDays;
            if (days.HasValue && days.Value <= RecentCareDays && !recallFirst)
            {
                // ② 최근 관리: 주인이 해 준 일을 떠올리게 한다. 일어난 일만 적으면 Mi:dm 이 "덕분에 더 맑아졌어요"처럼
                // 언제 무엇을 해 줬는지 빼고 고마워했다(S04 2/3). 고마워할 일을 적되, '주인이'를 넣으면 Kanana 가 주인에게
                // "주인이 닦아 관리해 주셔서"라고 그대로 옮겨서, 받은 쪽에서 쓴다 (도깨비는 닦이는 쪽이다). "받은 덕분에 선명해서
                // 고맙다"는 "닦아 주셔서 선명해져서 고마워요"로 옮겨 '~서'가 겹쳐서, 고마운 일 하나만 적는다(선명은 사실 칸에 있다)
                request.Situation = situation + " 너는 " + WhenAt(days.Value) + " 닦아 관리를 받았다. 고마움을 전한다.";
                context.KeyFact = "recent_care";
                AddClarity(input, request);
                AddLastCare(days, request);
                Candidates(request, NpcActions.AnswerStatus);
                return;
            }
            if (recall != null)
            {
                // ③ 지난 대화: 게임이 꺼내기로 정한다. 그 기억 하나만 주고, 상관없는 상태(선명도)는 뺀다. 띄우면 그 기억에 꺼냈음을 표시한다
                request.Situation = situation + " " + RecallSentence(recall);
                request.Memory.Add(recall);
                context.KeyFact = "recall";
                context.MemoryToMark = recall;
                context.MemoryToSave = new MemoryEntry(0, NpcActions.RecallTalk, "주인과 지난 일을 다시 이야기했다");
                Candidates(request, NpcActions.RecallTalk);
                return;
            }
            // ④ 그 밖: 평소 상태
            request.Situation = situation;
            AddClarity(input, request);
            AddLastCare(days, request);
            Candidates(request, NpcActions.AnswerStatus);
        }

        private static void Care(NpcContextInput input, NpcContext context)
        {
            ReactionRequest request = context.Request;
            string before = Upper(input.Clarity);
            string after = string.IsNullOrEmpty(input.ClarityAfterCare) ? "CLEAR" : Upper(input.ClarityAfterCare);
            int? days = DaysSince(input.LastPurifiedAt, input.Today);
            bool partly = PartlyRestored(before, input.LastPurifiedAt, input.Now, input.Today);
            // 흐려짐·재봉인이어도 한 칸 올라 흐려짐이 된 정령(partly)은 며칠 전에 관리받았다 — "오랜만에"가 아니다.
            // 지난 시간으로 덜 나은 흐려짐이면 날짜로는 3일이어도(23시 → 사흘 뒤 0시 1분) "오랜만에"가 아니다 (CodeRabbit 리뷰)
            bool longGap = !partly && ((days.HasValue && days.Value >= LongGapDays) || before == "FADED" || before == "RESEALED");

            // '너를'은 빼고 적는다 — 모델이 "너를 관리해 줘서"처럼 옮기면 다듬기가 지운다 (탭 상황 문장과 같은 까닭, 2026-11-27)
            string situation = longGap
                    ? "주인이 오랜만에 관리해 주었다."
                    : "주인이 관리해 주었다.";
            // 관리 결과 사실은 프롬프트에 싣지 않으므로(HiddenFactKeys) 다 낫지 않았으면 상황 문장에 적는다 — 적지 않으면 재봉인에서 흐려짐까지만 올랐는데
            // 다 나은 것처럼 고마워한다. 한 칸 올라 흐려짐이던 정령이 마저 선명해졌으면 그것도 적는다(선명 → 선명과 같은 프롬프트가 되지 않게)
            if (after == "RESEALED")
            {
                // 페이즈가 남은 중간 판: 서버가 재봉인 그대로 돌려준다 — 깨어났다고 적으면 정산 결과와 어긋난다 (Copilot 리뷰)
                situation += " 너는 아직 봉인되어 있다.";
            }
            else if (after != "CLEAR")
            {
                // "다시 깨어났지만"은 재봉인 → 흐려짐에서만. 흐려짐 그대로(중간 판)면 아직 흐리다고만 적는다
                situation += before == "RESEALED" ? " 너는 다시 깨어났지만 아직 흐리다." : " 너는 아직 흐리다.";
            }
            else if (partly)
            {
                situation += " 너는 다시 맑아졌다.";
            }
            request.Situation = situation;
            string result = string.IsNullOrEmpty(before) ? ClarityLabel(after) : ClarityLabel(before) + "→" + ClarityLabel(after);
            request.Facts.Add(new Fact(NpcFactKeys.CareResult, result));
            if (longGap)
            {
                context.KeyFact = "long_gap_care";
                AddLastCare(days, request);
            }
            Candidates(request, NpcActions.ThankJoyful, NpcActions.ThankCalm);
        }

        private void Story(NpcContextInput input, NpcContext context)
        {
            ReactionRequest request = context.Request;
            request.Situation = "주인이 이야기 듣기를 골랐다.";
            context.KeyFact = "story";
            Candidates(request, NpcActions.TellStory);

            Persona persona = personas.Find(input.RelicId);
            string fact = null;
            string summary = null;
            int index = -1;
            StoryTicket ticket = null;
            if (persona != null && persona.stories != null && persona.stories.Count > 0)
            {
                ticket = stories.Take(input.RelicId, persona.stories.Count);
                StoryPiece piece = persona.stories[ticket.Index];
                fact = piece.fact;
                summary = piece.MemorySummary();
            }
            else
            {
                List<string> sentences = Sentences(input.RealStory);
                if (sentences.Count > 0)
                {
                    ticket = stories.Take(input.RelicId, sentences.Count);
                    fact = sentences[ticket.Index];
                    summary = "주인에게 내 내력 이야기를 들려줬다";
                }
            }
            if (fact == null)
            {
                return; // 자료가 없으면 기본 이야기 대사로 대신된다
            }
            // 들려준 것으로 먼저 기록하고, 반응을 띄우지 못하면 context.Finish 가 되돌린다
            index = ticket.Index;
            context.HoldStory(stories, ticket);
            request.Facts.Add(new Fact(NpcFactKeys.VerifiedStory, fact));
            request.Facts.Add(new Fact(NpcFactKeys.StoryIndex, index.ToString(CultureInfo.InvariantCulture)));
            // 들려준 이야기는 기억에 남겨, 다음 안부에서 지난 대화로 꺼낼 수 있게 한다
            context.MemoryToSave = new MemoryEntry(0, NpcActions.TellStory, summary);
        }

        // 이름 짓기: 서버가 이름을 저장한 뒤. 무엇이 바뀌었는지(처음·바꿈·되돌림)와 그 이름에서 기뻐할 거리를 상황 문장에 적는다 (NpcNaming).
        // 이름은 상황 문장에 적지 않고 사실 칸('받은 이름')에 둔다 — 모델이 제 말로 부른다. 부를 수 없는 이름이면 spirit_name 을 넣지 않아 이름 없이 기뻐한다.
        // 이름을 받은 일은 대화 기억에 남기지 않는다 — 안부에서 지난 대화로 꺼내지 않는다 (2026-11-30 결정)
        private void Name(NpcContextInput input, NpcContext context)
        {
            ReactionRequest request = context.Request;
            Persona persona = personas.Find(input.RelicId);
            string defaultName = !string.IsNullOrEmpty(input.DefaultSpiritName) ? input.DefaultSpiritName : persona != null ? persona.name : null;
            string applied = !string.IsNullOrEmpty(input.SpiritName) ? input.SpiritName.Trim()
                    : input.SpiritNameReset && defaultName != null ? defaultName.Trim() : null;
            string change = NpcNaming.Change(applied, input.PreviousSpiritName, defaultName, input.SpiritNameReset);
            if (change == null)
            {
                // 같은 이름을 다시 저장했다 — 바뀐 것이 없어 반응하지 않는다 (후보 없음 → 요청 관리자가 아무것도 띄우지 않는다)
                request.Situation = "주인이 이름을 그대로 두었다.";
                return;
            }
            bool usable = NpcNaming.Usable(applied, NameFilter);
            string thing = null;
            // 되돌림은 원래 이름이 반가운 것 하나만 말한다 (원래 이름의 생김새를 기뻐할 거리로 삼으면 새 이름을 깎아내리는 말처럼 들릴 수 있다)
            string hook = usable && change != NpcNaming.Restore ? NpcNaming.Hook(applied, persona, request.Nickname, out thing) : null;
            // 아무것도 닮지 않은 이름에는 그 도깨비의 것을 싣지 않는다 (2026-12-09 결정) — 미리 만든 보통 대사를 그대로 쓴다.
            // 닮은 이름(ownThings·looks)만 그 것을 상황 문장에 싣고, 그 것을 말한 대사만 쓴다 (NpcNaming.MissingThingIn)
            request.Situation = NpcNaming.Situation(change, hook, thing);
            request.Facts.Add(new Fact(NpcFactKeys.NameChange, change));
            if (usable)
            {
                request.Facts.Add(new Fact(NpcFactKeys.SpiritName, applied));
            }
            if (hook != null)
            {
                request.Facts.Add(new Fact(NpcFactKeys.NameHook, hook));
            }
            if (thing != null)
            {
                request.Facts.Add(new Fact(NpcFactKeys.NameEcho, thing));
            }
            context.KeyFact = "name_" + change;
            Candidates(request, NpcActions.LikeName);
        }

        private static void Visit(NpcContextInput input, NpcContext context)
        {
            ReactionRequest request = context.Request;
            int visits = Math.Max(1, VisitCount(input) ?? 1);
            // 같은 날 다시 온 친구: 서버의 날 수는 1이라도 처음 온 것이 아니다 (2026-12-05: 같은 날 두 번째 관람에 "처음 온 친구"로 맞았다).
            // 날 수는 서버 값 그대로 둔다 — 2로 올리면 사실 visit_count_30d 와 칸 {횟수}(NpcLineSlots)가 "2번"이 된다 (CodeRabbit 리뷰). 다시 온 것은 방문한 날의 "아까도"가 알린다
            bool againToday = input.VisitedEarlierToday && visits < RegularVisitorDays;
            // 상황 문장은 짧게 둔다: "친구는 너를 건드릴 수 없고 구경만 한다. 너는 걸어 다니며 짧은 말풍선을 띄운다."를 달았더니 모델이 "너는 순찰을 돌며 친구에게 인사해."처럼
            // 옮겼고, 읽을 글도 길어졌다 (구경만 한다는 것은 프롬프트의 '지금 상대: 친구(구경만 한다)' 에 있다)
            // 2026-11-17 18:21 시험: "처음 온 친구가 전시관을 둘러보고 있다"를 읽은 모델이 자기가 구경하는 것처럼 말했다("전시관을 둘러보니 참 멋진데!"). '우리 전시관'으로 도깨비가 사는 곳임을 밝힌다
            const string watching = "";
            if (visits >= RegularVisitorDays || againToday)
            {
                request.Situation = (againToday ? NpcLineChecks.SameDayRevisitSituation : "최근 30일 동안 " + visits + "번 온 친구가 와 있다.") + watching; // 22:07 시험: "전시관"을 읽은 모델이 "전시관이 참 포근하네"처럼 전시관의 인상을 말해 명사를 뺐다
                context.KeyFact = "regular_visit";
                // 단골에게 인사 후보까지 주면 모델이 "처음 온 친구라서 반가워"라고 하는 인사를 골랐다(2026-11-12 11:45 시험, S13 말발굽 4번 중 2번).
                // 알아보기 하나만 두면 행동 칸도 빠져 출력 토큰이 줄어든다
                Candidates(request, NpcActions.WanderRecall);
            }
            else
            {
                request.Situation = "처음 온 친구가 와 있다." + watching;
                context.KeyFact = "first_visit";
                Candidates(request, NpcActions.WanderGreet);
            }
            // 선명도는 방치 상태라 손님에게 보여 주지 않는다
            request.Facts.Add(new Fact(NpcFactKeys.VisitCount30d, visits.ToString(CultureInfo.InvariantCulture)));
            // 방문 기록이 있으면 며칠 전에 왔는지 그대로 싣는다 — 대사의 "N일 전"은 이 기록과 같아야 한다 (출력 검사가 본다)
            string days = VisitDaysText(input);
            if (days != null)
            {
                request.Facts.Add(new Fact(NpcFactKeys.VisitDays, days));
            }
            AddAwakening(input, request);
        }

        // ---------- 시간대·호칭·방문 기록 ----------

        /// <summary>
        /// 서버 시각의 시간대: 새벽(0~5시) · 아침(5~9) · 오전(9~12) · 낮(12~17) · 저녁(17~21) · 밤(21~24).
        /// run.py 의 time_of_day 와 같다.
        /// </summary>
        public static string TimeOfDay(DateTime now)
        {
            int hour = now.Hour;
            return hour < 5 ? "새벽" : hour < 9 ? "아침" : hour < 12 ? "오전" : hour < 17 ? "낮" : hour < 21 ? "저녁" : "밤";
        }

        // 닉네임: 앞뒤 공백·줄바꿈·제어 문자를 없애고 20자로 자른다. 비면 null
        private static string CleanNickname(string nickname)
        {
            if (string.IsNullOrEmpty(nickname))
            {
                return null;
            }
            var builder = new System.Text.StringBuilder();
            foreach (char c in nickname)
            {
                if (!char.IsControl(c))
                {
                    builder.Append(c);
                }
            }
            string clean = builder.ToString().Trim();
            if (clean.Length > 20)
            {
                clean = clean.Substring(0, 20);
            }
            return clean.Length == 0 ? null : clean;
        }

        // 최근 30일(오늘 포함)의 방문한 날 수. 방문 기록(VisitDates)이 있으면 그것으로, 없으면 RecentVisitDays
        private static int? VisitCount(NpcContextInput input)
        {
            // 방문 기록(VisitDates)을 받았으면 비었거나 30일 밖이어도 그 날 수(0 포함)다. RecentVisitDays 는 기록을 안 주는 호출자용이다
            return input.VisitDates != null ? VisitDaysAgo(input).Count : input.RecentVisitDays;
        }

        // 방문한 날들을 며칠 전인지로 (0 = 오늘), 가까운 날부터, 같은 날은 하나. 30일 밖·미래는 뺀다
        private static List<int> VisitDaysAgo(NpcContextInput input)
        {
            var result = new List<int>();
            if (input.VisitDates != null)
            {
                foreach (DateTime date in input.VisitDates)
                {
                    int days = (input.Today.Date - date.Date).Days;
                    if (days >= 0 && days < 30 && !result.Contains(days))
                    {
                        result.Add(days);
                    }
                }
            }
            result.Sort();
            return result;
        }

        // "오늘, 3일 전, 9일 전" (가까운 10일까지). 기록이 없으면 null
        private static string VisitDaysText(NpcContextInput input)
        {
            List<int> ago = VisitDaysAgo(input);
            // 같은 날 다시 온 친구는 오늘이 방문한 날이고, 그 날에 아까도 왔다고 적는다 — 출력 검사가 "오랜만"을 지난 방문과 맞춰 본다 (NpcLineChecks.SameDayRevisitMark)
            if (input.VisitedEarlierToday && !ago.Contains(0))
            {
                ago.Insert(0, 0);
            }
            if (ago.Count == 0)
            {
                return null;
            }
            var parts = new List<string>();
            foreach (int days in ago.GetRange(0, Math.Min(10, ago.Count)))
            {
                parts.Add(days == 0 ? (input.VisitedEarlierToday ? "오늘(" + NpcLineChecks.SameDayRevisitMark + " 왔다)" : "오늘") : days == 1 ? "어제" : days + "일 전");
            }
            return string.Join(", ", parts.ToArray());
        }

        // ---------- 곁들일 거리 ----------

        // 같은 도깨비·상대·선택지로 거듭 부르면 1씩 늘어, 프롬프트 조립기가 곁들일 거리를 차례로 바꿔 싣는다.
        // 시작점은 날마다 옮긴다 — 실행할 때마다 0부터 세면, 앱을 새로 켠 날의 첫 인사가 늘 같은 거리로 시작한다
        private int NextVariation(NpcContextInput input)
        {
            string key = input.RelicId.ToString(CultureInfo.InvariantCulture) + ":" + input.Mode + ":" + input.Input;
            int turn;
            lock (turnsGate)
            {
                turns.TryGetValue(key, out turn);
                turns[key] = turn + 1;
            }
            int day = (int)(input.Today.Date.Ticks / TimeSpan.TicksPerDay % 1000);
            return day + turn;
        }

        // ---------- 지난 대화 ----------

        // 꺼낼 기억: 7일 안, 요약이 있고, 지난 대화 꺼내기 자신이 아니고, 아직 꺼내지 않은(Recalled false) 것 중 <b>가장 오래된 것</b>.
        // 먼저 들어온 기억부터 차례로 꺼낸다(Queue) — 새 이야기를 들려줘도 앞의 기억이 7일을 넘겨 빠지기 전에 차례가 온다.
        // 예전에는 꺼낸 기억을 표시하지 않아 늘 가장 최근 것만 골랐고, 같은 것을 다시 고르지 않으려고 꺼낸 뒤에는 새 이야기가 올 때까지 꺼내지 않았다
        private static MemoryEntry RecallTarget(List<MemoryEntry> memory)
        {
            List<MemoryEntry> recent = Recent(memory);
            for (int i = recent.Count - 1; i >= 0; i--)
            {
                MemoryEntry entry = recent[i];
                // 이름을 받은 일(like_name)은 꺼내지 않는다 — 이제는 남기지 않지만, 시험하며 저장된 것이 있어도 안부가 그 이야기를 하지 않게
                if (entry.ActionId != NpcActions.RecallTalk && entry.ActionId != NpcActions.LikeName && !entry.Recalled && !string.IsNullOrEmpty(entry.Summary))
                {
                    return entry;
                }
            }
            return null;
        }

        // 가장 최근에 지난 대화를 꺼낸 뒤 아직 한 번도 쉬지 않았으면 그때 남긴 recall_talk 기억, 아니면 null.
        // 가장 최근 기억만 보지 않는다 — 꺼낸 뒤 이야기를 들려줘 그 기억이 앞에 와도, 다음 안부는 쉬어야 한다.
        // 가장 최근 recall_talk 하나만 본다 — 표시 없이 저장된 옛 recall_talk 가 여럿이어도 한 번만 쉰다
        private static MemoryEntry PendingRest(List<MemoryEntry> memory)
        {
            foreach (MemoryEntry entry in Recent(memory))
            {
                if (entry.ActionId == NpcActions.RecallTalk)
                {
                    return entry.Recalled ? null : entry;
                }
            }
            return null;
        }

        // "주인에게 암행어사 이야기를 들려줬다" → "너는 2일 전 주인에게 암행어사 이야기를 들려줬던 일이 떠올랐다."
        private static string RecallSentence(MemoryEntry memory)
        {
            string summary = memory.Summary.Trim().TrimEnd('.');
            string when = WhenAgo(memory.DaysAgo);
            if (summary.EndsWith("다", StringComparison.Ordinal))
            {
                return "너는 " + when + " " + summary.Substring(0, summary.Length - 1) + "던 일이 떠올랐다.";
            }
            return "너는 " + when + " 있었던 일이 떠올랐다: " + summary + ".";
        }

        // 7일 안의 기억, 최근 것부터
        private static List<MemoryEntry> Recent(List<MemoryEntry> memory)
        {
            var recent = new List<MemoryEntry>();
            if (memory != null)
            {
                foreach (MemoryEntry entry in memory)
                {
                    if (entry != null && entry.DaysAgo >= 0 && entry.DaysAgo <= RecallWindowDays)
                    {
                        recent.Add(entry);
                    }
                }
            }
            // 같은 날이면 넣은 순서의 뒤쪽(나중 것)이 앞에 오게 한다
            var ordered = new List<MemoryEntry>();
            for (int days = 0; days <= RecallWindowDays; days++)
            {
                for (int i = recent.Count - 1; i >= 0; i--)
                {
                    if (recent[i].DaysAgo == days)
                    {
                        ordered.Add(recent[i]);
                    }
                }
            }
            return ordered;
        }

        // ---------- 사실 ----------

        private static void AddClarity(NpcContextInput input, ReactionRequest request)
        {
            if (!string.IsNullOrEmpty(input.Clarity))
            {
                request.Facts.Add(new Fact(NpcFactKeys.Clarity, ClarityLabel(Upper(input.Clarity))));
            }
        }

        private static void AddLastCare(int? days, ReactionRequest request)
        {
            if (days.HasValue)
            {
                request.Facts.Add(new Fact(NpcFactKeys.LastCareDaysAgo, days.Value.ToString(CultureInfo.InvariantCulture)));
            }
        }

        private static void AddAwakening(NpcContextInput input, ReactionRequest request)
        {
            if (!string.IsNullOrEmpty(input.AwakeningStage))
            {
                request.Facts.Add(new Fact(NpcFactKeys.Awakening, AwakeningLabel(Upper(input.AwakeningStage))));
            }
        }

        // 영어 값만 주면 작은 모델이 뜻을 놓친다. 프롬프트에는 한국어 값으로 넣는다 (선명도를 읽는 판정은 모두 NpcClarity 로 둘 다 읽는다)
        private static string ClarityLabel(string clarity)
        {
            return NpcClarity.Normalize(clarity);
        }

        private static string AwakeningLabel(string stage)
        {
            switch (stage)
            {
                case "AWAKENED": return "각성";
                case "AWAKENED_PLUS": return "각성+";
                case "FULLY_AWAKENED": return "완전 각성";
                default: return stage;
            }
        }

        // ---------- 공용 ----------

        private static void Candidates(ReactionRequest request, params string[] actionIds)
        {
            foreach (string actionId in actionIds)
            {
                request.Candidates.Add(new ActionCandidate(actionId, NpcTargets.Player));
            }
        }

        private static int? DaysSince(DateTime? at, DateTime today)
        {
            if (!at.HasValue)
            {
                return null;
            }
            return Math.Max(0, (today.Date - at.Value.Date).Days);
        }

        // 며칠 전: 오늘·어제만 낱말로, 2일 전부터는 숫자로 쓴다("2일 전"). 모델은 상황 문장의 날 수를 그대로 옮기는데, "이틀·사흘"처럼 한글로 주면
        // 대사에도 한글 날 수가 나와 미리 만든 대사의 날 수 칸({날수})으로 만들 수 없다 — 숫자로 주면 "2일 전"이 칸이 되어 다른 날 수에도 쓴다 (2026-11-18)
        private static string WhenAgo(int days)
        {
            switch (days)
            {
                case 0: return "오늘";
                case 1: return "어제";
                default: return days + "일 전";
            }
        }

        // 문장 앞에 붙는 때: "오늘", "어제", "2일 전에"
        private static string WhenAt(int days)
        {
            return days <= 1 ? WhenAgo(days) : WhenAgo(days) + "에";
        }

        private static string Upper(string value)
        {
            return value == null ? null : value.Trim().ToUpperInvariant();
        }

        // realStory 를 실화 하나씩으로 나눈다. 서버 시드는 실화 3개를 줄바꿈으로 잇는다 (마침표가 없다).
        // 줄바꿈이 없는 옛 글은 마침표로 나눈다. 끝의 마침표는 뗀다 (규칙 기반 생성기가 붙인다)
        private static List<string> Sentences(string text)
        {
            var sentences = new List<string>();
            if (string.IsNullOrEmpty(text))
            {
                return sentences;
            }
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                bool end = text[i] == '\n'
                        || (text[i] == '.' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1])));
                if (end)
                {
                    AddSentence(sentences, text.Substring(start, i - start));
                    start = i + 1;
                }
            }
            AddSentence(sentences, text.Substring(start));
            return sentences;
        }

        private static void AddSentence(List<string> sentences, string sentence)
        {
            string trimmed = sentence.Trim().TrimEnd('.');
            if (trimmed.Length > 0)
            {
                sentences.Add(trimmed);
            }
        }
    }
}
