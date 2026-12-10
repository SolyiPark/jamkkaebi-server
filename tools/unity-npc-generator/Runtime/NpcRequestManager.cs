using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Jamkkaebi.Npc
{
    /// <summary>NpcRequestManager.PrepareAsync(미리 읽기)가 어떻게 끝났는지.</summary>
    public enum NpcPrepareOutcome
    {
        /// <summary>SLM 을 쓰지 않거나, 모델이 준비되지 않았거나, 기기가 느려(NpcRequestManager.LiveTooSlow) 아무것도 하지 않았다.</summary>
        Skipped,
        /// <summary>같은 도깨비의 뒤에서 만들기에 맡겨 미리 읽지 않았다 (그 생성이 시스템 메시지를 읽는다 — 다 읽혔다는 뜻은 아니다).</summary>
        Deferred,
        /// <summary>모델에 미리 읽기를 넣어 끝까지 마쳤다 (이미 읽혀 있어 할 일이 없었던 것도 여기다).</summary>
        Completed,
        /// <summary>다른 도깨비의 요청·준비, Cancel, ct 로 멈췄다.</summary>
        Cancelled,
        /// <summary>백엔드가 실패했다. 다음 요청이 시스템 메시지부터 읽는다.</summary>
        Failed
    }

    /// <summary>로딩 화면의 미리 만들기 기다리기(NpcRequestManager.WaitForPrefetchAsync)가 끝난 까닭.</summary>
    public enum NpcPrefetchStop
    {
        /// <summary>아직 끝나지 않았다 (PrefetchProgressOf 로 읽은 진행률·기다리는 중에 알린 진행률).</summary>
        None,
        /// <summary>모든 상황에 쓸 수 있는 대사가 1개 이상 있다 (모델로 만드는 상황이 없어도 여기다).</summary>
        AllReady,
        /// <summary>기다리는 시간(기본 PrefetchWaitLimit 30초)이 넘었다. 남은 상황은 뒤에서 계속 만든다.</summary>
        TimedOut,
        /// <summary>빈 상황의 미리 만들기가 줄에 없다 — PrefetchTemplate 을 부르지 않았거나, 잇달아 실패해 그만뒀다. 더 기다려도 차지 않는다.</summary>
        NothingQueued,
        /// <summary>SLM 을 끈 기기·모델 없는 빌드라 만들지 않는다 (요청은 늘 기본 대사).</summary>
        SlmOff,
        /// <summary>모델이 멈췄다 (취소한 생성이 끝나지 않음). 앱을 다시 켤 때까지 만들지 못할 수 있다.</summary>
        Stalled,
        /// <summary>부르는 쪽이 ct 를 취소했다.</summary>
        Cancelled
    }

    /// <summary>
    /// 미리 만들기 진행률 (NpcRequestManager.PrefetchProgressOf · WaitForPrefetchAsync). 로딩 화면이 진행 막대를 그리고, 언제 넘어갈지 정한다.
    /// </summary>
    public sealed class NpcPrefetchProgress
    {
        /// <summary>모델로 만드는 상황 수. 넘긴 요청 가운데 모델을 쓰지 않는 것(이야기·끌려갈 때)·후보가 없는 것은 빼고, 같은 상황(보관함 열쇠)은 하나로 센다.</summary>
        public int Total { get; internal set; }

        /// <summary>그 가운데 지금 꺼내 쓸 수 있는 대사가 1개 이상 있는 상황 수 (요청 때 꺼낼 수 있는 것만 센다 — 최근 띄운 대사와 겹치는 것은 세지 않는다).</summary>
        public int Ready { get; internal set; }

        /// <summary>모든 상황에 1개 이상 있는지. Total 이 0 이면 true.</summary>
        public bool AllReady
        {
            get { return Ready >= Total; }
        }

        /// <summary>0~1. Total 이 0 이면 1.</summary>
        public float Fraction
        {
            get { return Total > 0 ? (float)Ready / Total : 1f; }
        }

        /// <summary>기다리기를 끝낸 까닭. 기다리는 중에 알린 진행률·PrefetchProgressOf 는 None.</summary>
        public NpcPrefetchStop Stop { get; internal set; }

        /// <summary>기다린 시간 (WaitForPrefetchAsync). PrefetchProgressOf 는 0.</summary>
        public TimeSpan Waited { get; internal set; }

        public override string ToString()
        {
            return "미리 만든 상황 " + Ready + "/" + Total + (Stop != NpcPrefetchStop.None ? " (" + Stop + ", " + (int)Waited.TotalMilliseconds + "ms)" : "");
        }
    }

    /// <summary>요청 관리자가 돌려주는 것. 띄울 반응이 있는지와, 왜 그렇게 됐는지.</summary>
    public sealed class NpcResponse
    {
        private NpcResponse()
        {
        }

        /// <summary>대사를 띄울지. false 면 아무것도 띄우지 않는다 (화면 종료·NPC 전환·새 요청으로 대체·후보 없음).</summary>
        public bool ShouldShow { get; private set; }

        /// <summary>
        /// 띄울 반응. ShouldShow 일 때만 있다. Source 로 SLM 이 만든 것인지 기본 대사인지 안다.
        /// <see cref="ReactionResult.AsksCare"/>(정화 부탁 대사인지)는 어느 길로 왔든(SLM·기본 대사·미리 만들어 둔 대사) 이 요청으로 정해 싣는다.
        /// </summary>
        public ReactionResult Reaction { get; private set; }

        /// <summary>SLM 을 불렀을 때 그 결과 (실패 이유 기록용). 부르지 않았으면 null.</summary>
        public ReactionResult SlmAttempt { get; private set; }

        /// <summary>어떻게 처리됐는지 사람이 읽는 설명. 로그와 평가용이다. 예: "SLM 시간 초과(3000ms) → 기본 대사".</summary>
        public string Note { get; private set; }

        /// <summary>SLM 대신 기본 대사(규칙 기반)로 응답했는지.</summary>
        public bool UsedFallback
        {
            get { return ShouldShow && Reaction.Source == ReactionSource.Rule; }
        }

        // 띄울 반응은 모두 여기를 지난다 — 정화 부탁 여부(AsksCare)를 이 요청으로 정하는 곳이 하나다. 보관함·파일에서 꺼낸 대사는
        // 다른 요청(견본)으로 만들었고 꺼낼 때 새로 만든 결과라 이 값이 없다
        internal static NpcResponse Show(ReactionRequest request, ReactionResult reaction, ReactionResult slmAttempt, string note)
        {
            return new NpcResponse { ShouldShow = true, Reaction = reaction.WithCareAsk(request), SlmAttempt = slmAttempt, Note = note };
        }

        internal static NpcResponse Discard(ReactionResult slmAttempt, string note)
        {
            return new NpcResponse { ShouldShow = false, SlmAttempt = slmAttempt, Note = note };
        }
    }

    /// <summary>
    /// 요청 관리자. 반응 요청 한 건을 받아 SLM 으로 만들어 보고, 안 되면 규칙 기반 생성기의 기본 대사로 대신한다.
    ///
    /// <para><b>정해진 대사를 쓰는 경우</b>: 이야기 듣기는 SLM 을 부르지 않고 검수한 이야기 대사를 차례로 쓴다 (Note 가 FixedLinesNote).</para>
    ///
    /// <para><b>대사 없이 몸짓만 하는 경우</b>: 끌려갈 때(struggle_*)는 SLM 을 부르지 않고, 행동만 고른 반응을 돌려준다 (Note 가 SilentNote).
    /// <c>Reaction.Line</c> 이 빈 글이면 말풍선 없이 그 행동의 애니메이션만 재생한다.</para>
    ///
    /// <para><b>기본 대사로 대신하는 경우</b>: SLM 을 끈 기기(저사양), 모델을 아직 안 받았거나 안 올라옴, 시간 초과,
    /// 출력 검사 실패, 페르소나 없는 도깨비, 런타임 오류. 앞의 둘은 SLM 을 부르지도 않는다.</para>
    ///
    /// <para><b>시스템 프롬프트 미리 읽기</b>: 도깨비를 탭해 확대할 때 PrepareAsync 를 부르면, 그 도깨비의 시스템 메시지를
    /// 모델에 미리 읽혀 둔다. 다른 도깨비의 요청·준비가 오거나 Cancel·CancelAll 하면 멈춘다. 뒤에서 만들던 대사는 멈추고,
    /// 요청·미리 읽기가 끝난 뒤 PrefetchIdleDelay 가 지나야 다시 만든다 (플레이어가 기다리는 동안 모델을 비워 둔다).</para>
    ///
    /// <para><b>아무것도 띄우지 않는 경우</b>: 부르는 쪽이 취소함(화면 종료), Cancel(relicId)(NPC 전환), CancelAll,
    /// 같은 도깨비에게 새 요청이 와서 옛 요청이 밀림, 후보가 없음. 늦게 끝난 옛 요청의 결과는 버린다.</para>
    ///
    /// <para><b>같은 대사 막기</b>: 시나리오(같은 도깨비의 같은 선택지)마다 이번 실행에서 띄운 대사 RecentLineCount(5)개를 기억해 요청의 RecentLines 에 넣는다.
    /// 출력 검사기는 그와 같은 대사를 거르고(SLM 생성기가 다시 만든다), 기본 대사도 그와 다른 것을 고른다.</para>
    ///
    /// <para>도깨비(relicId)마다 진행 중인 요청을 하나만 둔다. 손님 관람처럼 여러 도깨비가 동시에 말풍선을 띄우는 것은 된다.
    /// RequestId 는 시도마다 여기서 새로 붙인다. Unity 메인 스레드에서 await 하면 결과도 메인 스레드로 돌아온다.</para>
    /// </summary>
    public sealed class NpcRequestManager
    {
        /// <summary>정해진 대사(이야기)를 띄웠을 때의 Note. SLM 을 부르지 않았다.</summary>
        public const string FixedLinesNote = "정해진 대사 (이야기·처음 깨어남)";

        /// <summary>대사 없이 몸짓만 한 경우(끌려갈 때)의 Note. SLM 을 부르지 않았고 Reaction.Line 은 빈 글이다 — 말풍선을 띄우지 않는다.</summary>
        public const string SilentNote = "끌려갈 때는 대사 없음";

        /// <summary>미리 만들어 둔 대사를 꺼내 쓴 경우의 Note. 그 요청에서는 SLM 을 부르지 않았다 (응답이 바로 뜬다).</summary>
        public const string PrefetchedNote = "미리 만든 대사";

        /// <summary>
        /// 같은 상황을 뒤에서 만드는 것을 기다렸다가 꺼낸 미리 만든 대사의 메모 (WaitForSameSituation). 바로 꺼낸 것(PrefetchedNote)과 달리 기다린 시간이 있다 —
        /// 기기·PC 시험은 이것을 따로 세고 그 시간을 보고한다 (Copilot 리뷰). 미리 만든 대사인지는 IsPrefetched 로 둘을 함께 본다.
        /// </summary>
        public const string PrefetchWaitedNote = "같은 상황을 기다려 꺼낸 미리 만든 대사";

        /// <summary>미리 만든 대사로 답한 응답인지 (바로 꺼냄 PrefetchedNote · 기다려 꺼냄 PrefetchWaitedNote).</summary>
        public static bool IsPrefetched(NpcResponse response)
        {
            return response != null && response.ShouldShow && (response.Note == PrefetchedNote || response.Note == PrefetchWaitedNote);
        }
        /// <summary>
        /// 모델이 멈춰(취소한 생성이 CancelHold 가 지나도 끝나지 않음, <see cref="INpcModelHealth"/>) 기본 대사로 대신한 경우의 Note.
        /// 아직 안 올라온 것("모델이 아직 준비되지 않음")과 구분한다 — 기기 시험에서 이 메모가 나오면 모델이 묶인 것이다.
        /// </summary>
        public const string StalledNote = "모델이 멈춤(취소한 생성이 끝나지 않음) → 기본 대사";

        // 미리 만들기가 기다리며 다시 볼 간격. 요청이 끝나기를 기다릴 때는 바로 이어 만들도록 자주, 모델이 안 올라왔으면
        // (올리기 실패면 끝내 안 올라온다) 드물게, 멈췄으면(앱을 다시 켤 때까지 안 풀릴 수 있다) 더 드물게 본다 — 25ms 마다 깨어나면 폰의 배터리를 쓴다
        private const int RequestPollMs = 25;
        private const int IdlePollMs = 250;     // 플레이어가 잠깐 쉬기를(PrefetchIdleDelay) 기다릴 때
        private const int NotReadyPollMs = 250;
        private const int StalledPollMs = 1000;

        // 마지막 요청·미리 읽기가 끝난 때(Clock 의 ms). 처음에는 아주 옛날로 두어 로딩 화면의 미리 만들기는 바로 시작한다. gate 안에서 읽고 쓴다
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private long lastPlayerActivityMs = long.MinValue / 4;

        private readonly INpcReactionGenerator slm;
        private readonly INpcReactionGenerator rule;
        private readonly object gate = new object();
        private readonly Dictionary<int, Session> sessions = new Dictionary<int, Session>();

        // 시나리오(도깨비 + 선택지)마다 최근에 띄운 대사 (오래된 것부터). 같은 도깨비의 같은 상황에서 같은 말이 거듭되는 것을 막으려는 것이라
        // 관리하기 대사는 관리하기 대사끼리만 비교한다
        private readonly Dictionary<string, List<string>> shown = new Dictionary<string, List<string>>();

        // 시나리오마다 최근에 모델에 준 첫 낱말 (오래된 것부터, 이번 실행만). 실패한 시도도 넣는다 — 그 첫 낱말로 '반복'에 걸렸으면 다음에도 같은 말이 나오기 쉽다
        private readonly Dictionary<string, List<string>> triedStarters = new Dictionary<string, List<string>>();
        private const int TriedStarterCount = 3;
        private const int StarterSearch = 12; // 첫 낱말 목록(5~6개)을 두 바퀴 본다
        private const int AskStarterSearch = 20; // 흐려진 안부: 앞 문장 넷(번호 % 4) × 첫 낱말 다섯(번호 % 5)의 짝을 모두 본다

        // 미리 만들기: 보관함, 할 일 줄, 일꾼, 진행 중인 요청 수
        private readonly List<PrefetchJob> prefetchJobs = new List<PrefetchJob>();   // 넣은 차례대로. 일꾼은 모델이 읽어 둔 도깨비의 것을 먼저 꺼낸다 (NextJob)

        // 모델이 마지막으로 시스템 메시지를 읽은(또는 읽기 시작한) 도깨비 — 마지막 미리 읽기·모델을 쓴 요청·미리 만들기의 도깨비. gate 안에서 읽고 쓴다
        private int modelRelicId;
        private bool modelRelicKnown;

        // 모델을 쓴 요청·미리 읽기가 마지막으로 끝난 때 (다른 도깨비의 미리 만들기는 이때부터 PrefetchSwitchIdleDelay 를 센다). gate 안에서 읽고 쓴다
        private long lastModelActivityMs = long.MinValue / 4;

        // 끝까지 돈 미리 만들기 한 번의 시간(ms), 최근 것 몇 개 (AdaptiveIdleDelay). gate 안에서 읽고 쓴다
        private readonly List<long> prefetchDurations = new List<long>();
        private const int PrefetchDurationCount = 5;

        // 그 자리 생성이 걸릴 시간의 표본(ms) — 그 자리 생성(끝낸 시간 · 시간 안에 끝내지 못함 UnfinishedSample)과, SlmTimeout 안에 끝난 뒤에서 만들기. 기기가 느린지(LiveTooSlow) 본다.
        // 뒤에서 만들기는 나눠 읽고 비켜 주느라 그 자리 생성보다 느리다 — 빠르게 끝났으면 그 자리 생성도 그만큼 빠르다는 증거지만, 느리게 끝났다고 그 자리 생성이 느린 것은 아니다.
        // 그래서 느린 시간은 넣지 않는다: 느리다는 판단은 그 자리 생성으로만 서고, 뒤에서 만들기는 그것을 풀 수만 있다 (Copilot 리뷰 — 뒤에서 만든 시간만으로 느린 기기로 보아
        // 그 자리 생성·미리 읽기를 껐고, 고칠 그 자리 측정이 없었다). gate 안에서 읽고 쓴다
        private readonly List<long> generationSamples = new List<long>();
        // 그 자리 생성을 마지막으로 잰(또는 느린 기기에서 다시 재 보려고 시작한) 때 (SlowProbeInterval). gate 안에서 읽고 쓴다
        private long lastLiveSampleMs = long.MinValue / 4;
        private const int GenerationSampleCount = 5;
        private const long UnfinishedSample = long.MaxValue;
        // 그 자리 생성이 시간을 넘겼을 때, 받은 시간이 SlmTimeout 의 이만큼(90%) 이상이었을 때만 '느림'의 증거로 센다 (같은 상황을 기다리느라 시간을 덜 받은 시도는 세지 않는다)
        private const double UnfinishedBudgetShare = 0.9;
        private const long MinAdaptiveIdleMs = 1000;
        private CancellationTokenSource prefetchCts;
        // 모델이 아직 붙잡고 있는 그 자리 생성 수 — 요청이 시간을 넘겨 기다리기를 그만둬도 생성기가 끝날 때까지 센다 (RunSlmWithin). gate 안에서 읽고 쓴다
        private int liveGenerating;
        private bool prefetchGenerating; // prefetchCts 의 생성이 시작 전 확인을 지나 모델에 들어갔는지. gate 안에서 읽고 쓴다
        private volatile bool lastPrepareDeferred; // 마지막 PrepareAsync 가 같은 도깨비의 뒤에서 만들기에 맡겨 미리 읽지 않았는지 (LastPrepareDeferred)
        private volatile NpcPrepareOutcome lastPrepareOutcome; // 마지막 PrepareAsync 가 어떻게 끝났는지 (LastPrepareOutcome)
        private int prefetchRelicId;     // 그 생성의 도깨비 (prefetchGenerating 일 때만 뜻이 있다). gate 안에서 읽고 쓴다
        // 모델에 들어간 미리 만들기 생성의 보관함 열쇠와, 그 생성이 끝나(보관함에 넣고) 알리는 신호. 같은 상황의 요청이 그것을 기다려 꺼내 쓴다 (SameSituationPrefetch). gate 안에서 읽고 쓴다
        private string prefetchKey;
        // 그 생성의 작업 (prefetchKey 와 함께 적고, 넣기·넣은 뒤 정리를 마친 뒤 지운다). 줄에서 이미 빠진 작업이어도 RetireJobs 가 마쳤다고 적을 수 있게. gate 안에서 읽고 쓴다
        private PrefetchJob prefetchJob;
        private TaskCompletionSource<bool> prefetchDone;
        private bool prefetchPreempted;   // 지금 생성(prefetchCts)을 요청·미리 읽기·CancelPrefetch 가 멈췄는지. gate 안에서 읽고 쓴다
        private Task prefetchWorker = Task.FromResult(true);
        private bool prefetchRunning;
        private int activeRequests;

        // 미리 만든 대사를 남겨 두는 곳(LoadStore)과 그 버전. 쓰기는 한 번에 하나만, 바뀔 때마다 뒤에서 쓴다(SaveSoon)
        private INpcLineStore store;
        private string storeVersion;
        private readonly object storeWriteGate = new object();
        private int savePending;
        private bool closed;   // CloseStore 뒤 — 새 미리 만들기를 받지 않는다

        // 쓴 만큼 다시 만드는 선택지 (NpcContextBuilder.PrefetchTemplates 가 미리 만드는 것과 같다)
        private static readonly string[] RefillInputs = { NpcInputs.Tap, NpcInputs.AskStatus, NpcInputs.Care, NpcInputs.Visit, NpcInputs.Name };

        // 진행 중인 시스템 프롬프트 미리 읽기. 모델은 하나라 한 번에 하나만 둔다
        private Session preparing;
        private int preparingRelicId;

        /// <param name="slm">SLM 생성기. 모델을 쓰지 않는 빌드면 null.</param>
        /// <param name="rule">규칙 기반 생성기. 반드시 있어야 한다.</param>
        public NpcRequestManager(INpcReactionGenerator slm, INpcReactionGenerator rule)
        {
            if (rule == null)
            {
                throw new ArgumentNullException("rule");
            }
            this.slm = slm;
            this.rule = rule;
            SlmEnabled = slm != null;
            SlmTimeout = TimeSpan.FromSeconds(3);
            ThinkingLine = "음...";
            ForgetOnFailure = true;
            RecentLineCount = 5; // 2026-11-26: 10 → 5. 15자 인사를 같은 도깨비가 거듭하면 10개와 겹치지 않을 말이 모자라 반복 실패가 가장 많았다 (ver8 기기 시험 57건 중 20건)
            Cache = new NpcLineCache();
            UsePrefetched = true;
            PrefetchTimeout = TimeSpan.FromSeconds(60);
            PrefetchIdleDelay = TimeSpan.FromSeconds(3);
            PrefetchSwitchIdleDelay = TimeSpan.FromSeconds(30);
            AdaptiveIdleDelay = true;
            SkipLiveWhenSlow = true;
            SlowProbeInterval = TimeSpan.FromMinutes(2);
            PrefetchWaitLimit = TimeSpan.FromSeconds(30);
            // 2026-12-08: 탭 인사·손님 2, 나머지 1 → 상황마다 보관함 한도(Cache.MaxPerKey)까지. 폰은 대사 하나에 10~20초라, 쓴 만큼만 채우면
            // 플레이어가 꺼내 쓰는 속도를 따라가지 못해 보관함이 늘 비었다 (기기 시험: '안부 묻기'가 기본 대사 2~4개만 번갈아 나옴).
            // 2026-12-10: 모든 상황 한도(8)까지 → 자주 누르는 것만큼 (PrefetchTarget: 안부 8 · 탭 인사 5 · 손님 4 · 관리 감사 2 · 이름 짓기 2)
            PrefetchTarget = DefaultPrefetchTarget;
            RefillTarget = TargetOf;
            AskStatusPriorityCount = 5; // 2026-12-10: 상호작용 버튼이 안부 묻기뿐이라 그것만 잇달아 누른다 — 1개씩 채운 뒤 안부를 5개까지 먼저

            SaveDelay = TimeSpan.FromSeconds(1);
            // 꺼낼 때 지금 규칙의 출력 검사를 한 번 더 한다 (파일에 남겨 둔 대사는 그 뒤에 바뀐 규칙을 모르고 만들어졌을 수 있다)
            SlmReactionGenerator generator = slm as SlmReactionGenerator;
            if (generator != null)
            {
                Cache.Recheck = generator.Recheck;
            }
        }

        /// <summary>SLM 의 모델이 멈췄는지 (SlmReactionGenerator.IsStalled). 다른 생성기는 멈추지 않는 것으로 본다.</summary>
        public bool SlmStalled
        {
            get { return SlmStatus == NpcModelStatus.Stalled; }
        }

        // SLM 모델 상태를 한 번에 읽는다. SLM 생성기가 아니면 IsReady 로 Ready·NotLoaded 만 (SLM 이 없으면 NotLoaded).
        // 읽다가 예외가 나면(직접 만든 생성기 등 — 인터페이스가 막지 않는다) 준비되지 않은 것으로 본다: 요청은 기본 대사로, 미리 읽기는
        // 아무것도 하지 않고 끝난다. 요청 관리자는 예외를 던지지 않는다
        private NpcModelStatus SlmStatus
        {
            get
            {
                if (slm == null)
                {
                    return NpcModelStatus.NotLoaded;
                }
                try
                {
                    SlmReactionGenerator generator = slm as SlmReactionGenerator;
                    if (generator != null)
                    {
                        return generator.ModelStatus;
                    }
                    return slm.IsReady ? NpcModelStatus.Ready : NpcModelStatus.NotLoaded;
                }
                catch (Exception)
                {
                    return NpcModelStatus.NotLoaded;
                }
            }
        }

        /// <summary>
        /// 미리 만든 대사를 꺼내 쓰거나(또는 보관함이 비어 그 자리에서 만들거나) 띄운 뒤, 그 상황의 칸 있는 대사를 <b>쓴 만큼</b> 뒤에서 다시 만들어 채우는지.
        /// 다음 번 같은 상황(정화·탭 인사·안부·손님 관람)은 이번에 뒤에서 만든 대사를 바로 꺼내 쓴다. 기본 false — 게임은 켠다(README "미리 만든 대사 파일").
        /// 채울 개수는 RefillTarget. 기억을 꺼내는 대화(지난 대화)는 기억이 바뀌어 다시 쓰지 않으므로 채우지 않는다.
        /// </summary>
        public bool RefillAfterUse { get; set; }

        /// <summary>
        /// 쓴 뒤 그 상황에 채워 둘 칸 있는 대사 수. 기본은 <see cref="PrefetchTarget"/> 과 같다 (2026-12-10 — 그 전에는 모든 상황 Cache.MaxPerKey).
        /// 정화는 상태(선명·흐려짐·재봉인)마다 열쇠가 따로라, 쓴 상태의 대사만 다시 만든다. 처음 이름 짓기는 한 번뿐이라 이 값과 상관없이 다시 채우지 않는다.
        /// 보관함이 비어 그 자리에서 만든 요청(빗나감)이면 하나 더 채운다(Cache.MaxPerKey 까지) — 그 상황은 채운 것보다 빨리 쓰인다.
        /// </summary>
        public Func<ReactionRequest, int> RefillTarget { get; set; }

        /// <summary>
        /// 상황마다 채울 칸 있는 대사 수 (2026-12-10) — 개수 없는 PrefetchTemplate(template) 과 쓴 뒤 다시 채우기(RefillTarget 기본)가 쓴다.
        /// 기본(<see cref="DefaultPrefetchTarget"/>)은 자주 누르는 것만큼: 안부 묻기 Cache.MaxPerKey(8) · 탭 인사 5 · 손님 관람 4 · 관리 감사 2(상태마다) · 이름 짓기 2.
        /// <para>왜: 예전에는 모든 상황을 한도 8까지 채워, 며칠에 한 번 쓰는 관리 감사(상태 셋)·도깨비마다 한 번 쓰는 이름 짓기를 만드느라 잇달아 누르는 안부·탭 인사가
        /// 늦게 찼다 (2026-12-10 기기 로그: 대사 하나에 평균 40초).</para>
        /// <para>null 이면 기본, 던지면 0(그 상황은 만들지 않음 — RefillTarget 이 던질 때와 같다). 0 이하도 만들지 않는다. 줄에 넣을 때 max(1, Cache.MaxPerKey) 로 자른다.</para>
        /// </summary>
        public Func<ReactionRequest, int> PrefetchTarget { get; set; }

        /// <summary>탭 인사의 기본 채울 수 (<see cref="DefaultPrefetchTarget"/>).</summary>
        public const int TapTarget = 5;

        /// <summary>손님 관람의 기본 채울 수.</summary>
        public const int VisitTarget = 4;

        /// <summary>관리 감사의 기본 채울 수 — 상태(선명·흐려짐·재봉인)마다 열쇠가 따로라 도깨비마다 셋이다.</summary>
        public const int CareTarget = 2;

        /// <summary>
        /// 이름 짓기의 기본 채울 수 (2026-12-10: 1 → 2). 처음 이름 짓기는 도깨비마다 한 번이고 바꾸기·되돌리기도 드물지만, 하나뿐이면 꺼낼 때 지금 규칙의 다시 검사나
        /// 받은 이름의 길이(칸을 채우면 말풍선을 넘음)로 빠질 때 그 자리 생성으로 넘어간다 — 둘이면 남은 하나가 받는다.
        /// </summary>
        public const int NameTarget = 2;

        /// <summary>
        /// 기본 채울 수: 안부 묻기 Cache.MaxPerKey · 탭 인사 <see cref="TapTarget"/> · 손님 관람 <see cref="VisitTarget"/> · 관리 감사 <see cref="CareTarget"/> ·
        /// 이름 짓기 <see cref="NameTarget"/> · 그 밖 <see cref="CareTarget"/>. 모두 1 이상 max(1, Cache.MaxPerKey) 이하 — 줄에 넣을 때(EnqueuePrefetch)의 한도와 같은 셈이다.
        /// </summary>
        public int DefaultPrefetchTarget(ReactionRequest request)
        {
            int max = CountCapOf(request);
            string input = request != null ? request.Input : null;
            int target = input == NpcInputs.AskStatus ? max
                    : input == NpcInputs.Tap ? TapTarget
                    : input == NpcInputs.Visit ? VisitTarget
                    : input == NpcInputs.Name ? NameTarget
                    : CareTarget;
            return Math.Max(1, Math.Min(target, max));
        }

        // 그 상황에 채울 수 (PrefetchTarget). null 이면 기본(DefaultPrefetchTarget), 던지면 0(만들지 않음) — RefillTarget 이 던질 때(RefillCountFor)와 같은 규칙이다:
        // 게임이 넘긴 셈이 실패하면 어느 쪽에서 불렀든 그 상황을 만들지 않는다. 한도는 줄에 넣을 때(EnqueuePrefetch) max(1, Cache.MaxPerKey) 로 자른다
        private int TargetOf(ReactionRequest request)
        {
            Func<ReactionRequest, int> target = PrefetchTarget;
            if (target == null)
            {
                return DefaultPrefetchTarget(request);
            }
            try
            {
                return target(request);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>LoadStore 로 붙인 저장소. 없으면 null.</summary>
        public INpcLineStore Store
        {
            get
            {
                lock (gate)
                {
                    return store;
                }
            }
        }

        /// <summary>
        /// 미리 만든 대사 파일을 붙이고 읽어 들인다 — 게임을 처음 켤 때(로딩 화면) 부른다. 읽은 칸 있는 대사 수를 돌려준다 (파일이 없거나 깨졌거나 버전이 다르면 0).
        /// 그 뒤로는 대사를 만들거나 꺼내 쓸 때마다 뒤에서 파일을 고쳐 쓴다. 버전(NpcLineStoreFormat.VersionOf)이 다르면 칸 있는 대사는 버리고(최근 띄운 대사는 되살린다)
        /// 다음 저장 때 새 버전으로 덮어쓴다. 읽은 뒤 PrefetchTemplate 을 부르면 파일에 있던 것은 다시 만들지 않고 모자란 것만 만든다.
        /// </summary>
        public int LoadStore(INpcLineStore lineStore, string version)
        {
            if (lineStore == null)
            {
                throw new ArgumentNullException("lineStore");
            }
            // 다 읽고 넣은 뒤에 저장소를 붙인다 — 먼저 붙이면 읽는 사이에 뒤에서 도는 저장(SaveSoon)이 빈 보관함으로 파일을 덮어쓸 수 있다
            string text;
            try
            {
                text = lineStore.Read();
            }
            catch (Exception)
            {
                text = null; // 못 읽는 파일 — 처음부터 만든다. 다음 저장이 덮어쓴다
            }
            List<NpcLineCache.StoredTemplate> templates;
            Dictionary<string, List<string>> recent;
            List<long> liveSamples;
            bool versionMatched;
            if (!NpcLineStoreFormat.TryRead(text, version ?? "", out templates, out recent, out liveSamples, out versionMatched))
            {
                AttachStore(lineStore, version);
                return 0;
            }
            lock (gate)
            {
                // 지난번에 잰 그 자리 생성 시간 (2026-12-10) — 느린 기기인 줄 켜자마자 알아, 첫 요청이 그 자리에서 만들어 보느라 뒤의 생성을 멈추지 않게 한다.
                // 다시 재 보기(SlowProbeInterval)는 켠 때부터 센다. 이번에 이미 잰 것이 있으면 그것이 더 새롭다
                if (liveSamples.Count > 0 && generationSamples.Count == 0)
                {
                    foreach (long ms in liveSamples)
                    {
                        RecordGenerationLocked(ms);
                    }
                    lastLiveSampleMs = NowMs();
                }
                foreach (KeyValuePair<string, List<string>> pair in recent)
                {
                    List<string> lines;
                    if (!shown.TryGetValue(pair.Key, out lines))
                    {
                        lines = new List<string>();
                        shown[pair.Key] = lines;
                    }
                    foreach (string line in pair.Value)
                    {
                        lines.Remove(line);
                        lines.Add(line);
                    }
                    while (lines.Count > Math.Max(0, RecentLineCount))
                    {
                        lines.RemoveAt(0);
                    }
                }
            }
            int imported = Cache.ImportTemplates(templates);
            AttachStore(lineStore, version);
            return imported;
        }

        private void AttachStore(INpcLineStore lineStore, string version)
        {
            lock (gate)
            {
                store = lineStore;
                storeVersion = version ?? "";
            }
        }

        /// <summary>지금 보관함의 칸 있는 대사와 최근 띄운 대사를 저장소에 쓴다. 저장소가 없거나 쓰지 못하면 false. 보통은 알아서 뒤에서 쓰고, 앱을 내릴 때 한 번 더 부른다.</summary>
        public bool SaveStore()
        {
            // 지금 내용을 찍는 것과 쓰는 것을 한 잠금 안에서 한다. 찍은 뒤 잠금을 잡으면 겹친 저장 둘 중 먼저 찍은(옛) 내용이 나중에 쓰여 새 내용을 덮을 수 있다
            lock (storeWriteGate)
            {
                INpcLineStore target;
                string version;
                var recent = new Dictionary<string, List<string>>();
                // 최근 대사와 칸 있는 대사를 한 잠금(gate) 안에서 함께 찍는다 — 따로 찍으면 꺼낸 대사 A 를 기억하기 전의 최근 대사와 A 대신 다시 만든 B 가 섞여
                // 저장될 수 있다 (CodeRabbit 리뷰). 다시 만들기는 Remember 뒤에 줄에 들어가므로 B 가 보이면 A 의 기억도 보인다
                List<NpcLineCache.StoredTemplate> templates;
                List<long> liveSamples;
                lock (gate)
                {
                    target = store;
                    version = storeVersion;
                    foreach (KeyValuePair<string, List<string>> pair in shown)
                    {
                        recent[pair.Key] = new List<string>(pair.Value);
                    }
                    templates = target != null ? Cache.ExportTemplates() : null;
                    liveSamples = new List<long>(generationSamples); // 느린 기기 판정 (LoadStore 가 되읽는다)
                }
                if (target == null)
                {
                    return false;
                }
                string text = NpcLineStoreFormat.Write(version, templates, recent, liveSamples);
                try
                {
                    target.Write(text);
                    return true;
                }
                catch (Exception)
                {
                    return false; // 쓰지 못해도 요청 처리에는 영향이 없다. 다음 변경 때 다시 쓴다
                }
            }
        }

        /// <summary>
        /// 이 관리자를 버리기 전에 부른다 (화면 종료·판 다시 돌리기·앱 종료). 미리 만들기와 쓴 만큼 다시 만들기를 멈추고(최대 wait 만큼 기다린다),
        /// save 면 지금 내용을 한 번 쓴 뒤 저장소를 뗀다. 뗀 뒤에는 뒤에서 기다리던 저장도 쓰지 않는다 — 버린 관리자가 늦게 쓴 저장이 다음 관리자(같은 파일)의 내용을
        /// 덮어쓰지 않게 한다 (CodeRabbit 리뷰). 쓰기 잠금이 관리자마다라서 관리자끼리는 서로 막지 못한다.
        /// </summary>
        public void CloseStore(bool save, TimeSpan wait)
        {
            // 닫는 중에 끝난 요청이 다시 만들기를 줄에 넣지 못하게 먼저 닫힘을 표시한다 — 그대로 두면 모델을 내린 뒤에도 일꾼이 남아 그 일을 기다렸다 (CodeRabbit 리뷰)
            lock (gate)
            {
                closed = true;
            }
            CancelPrefetch();
            try
            {
                PrefetchCompletion.Wait(wait);
            }
            catch (AggregateException)
            {
                // 미리 만들기의 오류는 덤이다
            }
            lock (storeWriteGate)
            {
                if (save)
                {
                    SaveStore();
                }
                lock (gate)
                {
                    store = null;
                }
            }
        }

        // 이 관리자가 띄울 대사의 길이 한도(여유 포함) — 보관함에서 꺼내기·넣기와 기본 대사(RuleGenerateAsync)가 모두 이것을 쓴다. 모델 생성기의 한도, 모델 생성기가 없으면
        // 규칙 기반 생성기에 넣은 한도(MaxLineLength), 그것도 없으면 기본 한도. 예전에는 모델 생성기가 없으면 꺼내기가 기본 한도(45)를 써, 규칙 기반 생성기에 더 짧은 한도를
        // 넣어도 그보다 긴 대사를 꺼내 띄웠다 (CodeRabbit 리뷰).
        // 한도를 읽지 못하면(게임이 넣은 한도 함수가 던짐) null — 더 넓은 기본 한도로 바꾸지 않는다. 부르는 곳은 길이를 확인할 수 없는 대사를 꺼내지도·넣지도·세지도 않는다.
        // 예외를 여기서 받는다: 부르는 곳(보관함 꺼내기·넣기·세기)마다 예외 경계가 달라, 꺼내기에서 던지면 RequestAsync 가 응답 대신 실패로 끝났다 (CodeRabbit 리뷰)
        private int? MaxLineLength(ReactionRequest request)
        {
            try
            {
                SlmReactionGenerator generator = slm as SlmReactionGenerator;
                if (generator != null)
                {
                    return generator.MaxLineLength(request.Input);
                }
                RuleBasedReactionGenerator ruleGenerator = rule as RuleBasedReactionGenerator;
                Func<string, int> ruleLimit = ruleGenerator != null ? ruleGenerator.MaxLineLength : null;
                return ruleLimit != null ? ruleLimit(request.Input) : NpcOutputValidator.DefaultDeliveredFor(request.Input);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // 기본 대사를 만든다. 모델 생성기가 있으면 그 한도를 규칙 기반 생성기에 넘긴다 — 생성기의 설정을 바꾸지 않는다: 생성기를 함께 쓰는 다른 관리자의
        // 한도가 다를 수 있다 (CodeRabbit 리뷰: 예전에는 만들 때 생성기의 한도를 제 모델의 한도로 덮어, 먼저 만든 관리자의 기본 대사가 제 한도보다 긴 대사를 띄웠다).
        // 모델 생성기가 없으면 이 관리자의 한도가 곧 생성기에 넣은 한도라 생성기에 맡긴다 — 한도 함수를 생성기의 예외 경계 안에서, 쓸 때(이름 짓기)만 읽는다
        private Task<ReactionResult> RuleGenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            RuleBasedReactionGenerator ruleGenerator = rule as RuleBasedReactionGenerator;
            SlmReactionGenerator generator = slm as SlmReactionGenerator;
            return ruleGenerator != null && generator != null
                    ? Task.FromResult(ruleGenerator.Generate(request, ct, generator.MaxLineLength(request.Input)))
                    : rule.GenerateAsync(request, ct);
        }

        // 바뀐 것을 뒤에서 쓴다. 이미 쓰려고 기다리는 것이 있으면 그것이 이번 변경까지 쓴다
        private void SaveSoon()
        {
            if (Store == null || Interlocked.Exchange(ref savePending, 1) == 1)
            {
                return;
            }
            TimeSpan delay = SaveDelay;
            Task.Run(async () =>
            {
                // 꺼내기·기억·다시 만들기가 잇달아 일어나면 파일을 여러 번 쓰던 것을 SaveDelay 동안 모아 한 번 쓴다 (성능 리뷰 2026-11-19)
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay).ConfigureAwait(false);
                }
                Interlocked.Exchange(ref savePending, 0);
                SaveStore();
            });
        }

        /// <summary>
        /// 바뀐 것을 파일에 쓰기 전에 모으는 시간. 기본 1초 — 그 사이의 변경은 한 번에 쓴다. 앱을 내릴 때는 SaveStore(또는 CloseStore)로 바로 쓴다.
        /// </summary>
        public TimeSpan SaveDelay { get; set; }

        // 쓴 만큼 다시 만든다 (RefillAfterUse). 이 요청을 견본으로 칸 있는 대사를 RefillTarget 개까지 채운다 — 요청의 서버 값은 칸으로 남는다.
        // missed: 보관함에 쓸 대사가 없어 그 자리에서 만들었다 — 그 상황은 채운 것보다 빨리 쓰인다(같은 도깨비를 잇달아 탭함 등). 하나 더 채운다(MaxPerKey 까지)
        private void Refill(ReactionRequest request, bool missed)
        {
            if (NpcNaming.IsFirstNaming(request))
            {
                // 한 번 쓰고 끝나는 상황: 다시 채우지 않고 그 도깨비의 처음 이름 짓기 작업·남은 대사를 지운다 (2026-12-10).
                // 예전에는 빗나간 상황으로 보아 줄 맨 앞에 한도(8개)까지 넣어, 다시 오지 않을 대사를 만드느라 탭 인사·안부의 다시 만들기가 밀렸다
                RetireFirstNaming(request.RelicId);
                return;
            }
            if (Recalls(request))
            {
                // 지난 대화 꺼내기도 한 번 쓰고 끝난다 — 띄우면 그 기억은 꺼냈음이라 구성기가 다시 고르지 않는다. 그 상황의 남은 작업을 뺀다 (Copilot 리뷰: 이미 쓴 기억의
                // 대사를 계속 채우며 느린 기기의 다음 안부 생성 시간을 먹었다). 빗나가 그 자리에서 만든 때도 줄에 남은 작업이 있을 수 있다
                string templateKey = NpcLineCache.TemplateKeyOf(request);
                string exactKey = NpcLineCache.KeyOf(request);
                RetireJobs(job => job.Key == templateKey || job.Key == exactKey, null);
                return;
            }
            int target = RefillCountFor(request, missed);
            if (target <= 0)
            {
                return;
            }
            var copy = new ReactionRequest
            {
                InteractionId = request.InteractionId,
                RelicId = request.RelicId,
                Mode = request.Mode,
                Input = request.Input,
                Situation = request.Situation,
                Candidates = request.Candidates,
                Facts = request.Facts != null ? new List<Fact>(request.Facts) : new List<Fact>(),
                Memory = new List<MemoryEntry>(),
                ContentVersion = request.ContentVersion,
                Variation = request.Variation + 1,   // 방금 쓴 곁들일 거리 다음 것으로
                Nickname = request.Nickname,
                Intimacy = request.Intimacy,
                // 게임이 넣은 최근 대사만 남긴다 — 이 시나리오의 최근 대사(AttachRecent 가 붙인 것)는 세기·넣기·만들기가 그때그때 더한다(RecentFor).
                // 붙인 채 작업에 두면 밀려난 지난 대사까지 영영 '최근'으로 보아, 꺼낼 수 있는 대사를 못 쓴다고 세며 계속 만들었다
                RecentLines = WithoutScenarioRecent(request)
            };
            // 빗나간 상황은 다시 만들 순서의 맨 앞으로 (NextJob) — 플레이어가 지금 보고 있는 도깨비의, 지금 비어 있는 상황이다.
            // 이름 짓기(이름 바꾸기·되돌리기)는 빗나가도 맨 앞에 두지 않는다 — 방금 이름을 바꿨으니 곧 다시 쓰지 않는다 (2026-12-10)
            EnqueuePrefetch(copy, target, true, missed && request.Input != NpcInputs.Name);
        }

        // 그 도깨비의 처음 이름 짓기를 마쳤다: 줄의 작업과 보관한 대사를 지우고, 지금 그 작업을 만드는 중이면 멈춘다 (2026-12-10).
        // 작업을 먼저 지운다 — 그 사이 끝난 생성은 넣은 뒤 작업이 줄에 없는 것을 보고 스스로 지운다(RunPrefetchJob), 그래서 어느 차례로 겹쳐도 대사가 남지 않는다
        private void RetireFirstNaming(int relicId)
        {
            // 작업과 대사를 한 잠금 안에서 지운다 — 사이에 다시 넣은 처음 이름 짓기 작업(되돌린 뒤 로딩)의 대사를 뒤늦게 지우지 않게 (RemoveFirstNamingIfRetired 와 같다)
            RetireJobs(job => job.Template.RelicId == relicId && NpcNaming.IsFirstNaming(job.Template), () => Cache.RemoveFirstNaming(relicId) > 0);
        }

        /// <summary>
        /// 그 도깨비의 지난 대화 꺼내기 작업 가운데 current(구성기가 지금 상태로 지은 요청들 — 꺼낼 기억은 하나)에 없는 것을 줄에서 빼고, 만드는 중이면 멈춘다
        /// (NpcContextBuilder.PrefetchTo 가 부른다). 꺼낸 기억·더는 고르지 않는 기억의 작업이 쓸 일 없는 대사를 만들며 다음 안부의 생성을 미뤘다 (Copilot 리뷰).
        /// 보관한 대사는 지우지 않는다 — 그 기억을 다시 고르면 쓴다.
        /// </summary>
        internal void KeepRecalls(int relicId, IEnumerable<ReactionRequest> current)
        {
            var keep = new HashSet<string>();
            if (current != null)
            {
                foreach (ReactionRequest t in current)
                {
                    if (Recalls(t))
                    {
                        keep.Add(NpcLineCache.TemplateKeyOf(t));
                        keep.Add(NpcLineCache.KeyOf(t));
                    }
                }
            }
            RetireJobs(job => job.Template.RelicId == relicId && Recalls(job.Template) && !keep.Contains(job.Key), null);
        }

        // 줄에서 stale 인 작업을 빼고, 그 가운데 하나를 지금 만드는 중이면 그 생성(그때의 prefetchCts)만 멈춘다. alsoLocked 는 같은 잠금 안에서 함께 할 일 — 대사를 지웠으면 true.
        // 멈출 생성을 잠금 안에서 집는다 — 잠금 밖에서 '지금 도는 것'을 멈추면 그 사이 다음 작업으로 넘어간 생성을 멈췄다
        private void RetireJobs(Predicate<PrefetchJob> stale, Func<bool> alsoLocked)
        {
            CancellationTokenSource stop = null;
            bool removed = false;
            lock (gate)
            {
                string running = prefetchCts != null ? prefetchKey : null;
                bool runningRetired = false;
                prefetchJobs.RemoveAll(job =>
                {
                    if (!stale(job))
                    {
                        return false;
                    }
                    runningRetired |= running != null && job.Key == running;
                    job.Retired = true;
                    return true;
                });
                // 화면 종료(CancelPrefetch)로 줄에서 먼저 빠진 채 모델에 들어가 있는 생성의 작업도 마쳤다고 적는다 — 줄에서 찾지 못해 적지 않으면, 그 생성이 늦게 넣은
                // 처음 이름 짓기 대사를 넣은 뒤 정리(RemoveFirstNamingIfRetired)가 이름을 짓기 전으로 보아 남겼다. 이미 멈춘 생성이라 다시 멈추지는 않는다
                if (prefetchJob != null && stale(prefetchJob))
                {
                    prefetchJob.Retired = true;
                }
                if (runningRetired)
                {
                    stop = prefetchCts;
                    prefetchPreempted = true; // 일을 뺀 것 — 시간 초과·검사 실패가 아니다
                }
                if (alsoLocked != null)
                {
                    removed = alsoLocked();
                }
            }
            if (stop != null)
            {
                try
                {
                    stop.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 이미 끝난 생성
                }
            }
            if (removed)
            {
                SaveSoon();
            }
        }

        /// <summary>
        /// 지난 대화를 꺼내는 요청인지 — 구성기는 꺼낼 기억 하나만 요청의 기억(Memory)에 넣는다. 띄우면 그 기억은 꺼냈음이 되어 다시 고르지 않으니 한 번 쓰는 상황이다:
        /// 쓴 뒤 다시 채우지 않고(RefillCountFor), 한 번 쓸 만큼(1)만 만들고(CountCapOf), 쓰면 남은 작업을 뺀다(Refill). 세 곳이 이 한 판정을 쓴다 —
        /// 예전에는 다시 채우기만 기억을 보고, 처음 채울 수는 안부와 같이 8이라 쓰고 나서도 7개를 더 만들었다 (Copilot 리뷰).
        /// </summary>
        internal static bool Recalls(ReactionRequest request)
        {
            return request != null && request.Memory != null && request.Memory.Count > 0;
        }

        // 그 상황에 둘 대사 수의 한도 — 한 번 쓰는 지난 대화 꺼내기는 1, 그 밖은 max(1, Cache.MaxPerKey). 채울 수(DefaultPrefetchTarget)·다시 채우기(RefillCountFor)·
        // 줄에 넣기(EnqueuePrefetch)가 모두 이것으로 자른다
        private int CountCapOf(ReactionRequest request)
        {
            return Recalls(request) ? 1 : Math.Max(1, Cache.MaxPerKey);
        }

        // 이 요청을 쓴 뒤 다시 만들 수 (Refill). 다시 만들지 않는 요청이면 0 — 설정(RefillAfterUse·UsePrefetched·SLM)이 꺼졌거나, 다시 만들지 않는 입력(RefillInputs 밖)·
        // 기억이 든 요청(지난 대화 꺼내기 — 그 기억의 대사는 다시 쓰지 않는다)·모델을 안 쓰는 후보이거나, RefillTarget 이 0 이하를 주거나 던졌을 때.
        // 느린 기기가 그 자리 생성을 건너뛰어도 되는지(Handle)도 이것으로 본다 — 건너뛴 상황을 뒤에서 채우는 것이 그 까닭이라, 채우지 않을 요청은 건너뛰면 안 된다
        private int RefillCountFor(ReactionRequest request, bool missed)
        {
            if (!RefillAfterUse || !UsePrefetched || !SlmEnabled || slm == null || request == null || Array.IndexOf(RefillInputs, request.Input) < 0
                    || Recalls(request) || request.Candidates == null || NpcActions.SkipsModel(request.Candidates)
                    || NpcNaming.IsFirstNaming(request))   // 처음 이름 짓기는 한 번뿐이라 다시 채우지 않는다 (2026-12-10, Refill)
            {
                return 0;
            }
            int target;
            try
            {
                target = RefillTarget != null ? RefillTarget(request) : 1;
            }
            catch (Exception)
            {
                return 0; // 채울 수를 정하지 못하면 다시 만들지 않는다 — 이미 띄울 대사가 있는 응답을 실패로 만들지 않는다 (CodeRabbit 리뷰)
            }
            if (target <= 0)
            {
                return 0;
            }
            // 게임이 넘긴 수를 한도(max(1, MaxPerKey) — EnqueuePrefetch 가 자르는 것과 같다)로 먼저 자른 뒤 하나 더한다. 자르지 않으면 PrefetchTarget 이
            // int.MaxValue 를 줄 때(기본 RefillTarget = TargetOf) target + 1 이 넘쳐 음수가 되어, 빗나간 상황을 다시 채우지 않았다 (CodeRabbit 리뷰)
            int max = CountCapOf(request);
            target = Math.Min(target, max);
            return missed ? Math.Min(target + 1, max) : target;
        }

        /// <summary>미리 만들어 둔 대사 보관함 (Prefetch 가 채우고 요청이 꺼내 쓴다).</summary>
        public NpcLineCache Cache { get; private set; }

        /// <summary>미리 만들어 둔 대사가 있으면 SLM 을 부르지 않고 바로 꺼내 쓰는지. 기본 true.</summary>
        public bool UsePrefetched { get; set; }

        /// <summary>
        /// 미리 만들 때 한 번 만드는 데 기다리는 최대 시간. 기본 60초 — 사용자가 기다리지 않는 시간이라 요청 때(SlmTimeout)보다 넉넉하다.
        /// 기기의 뒤에서 만들기는 프롬프트를 조각으로 나눠 읽어(LlmUnityOptions.BackgroundStepChars) 한 번에 읽을 때보다 길어, 30초에서 60초로 늘렸다 (2026-11-25) —
        /// 30초면 처음 읽는 도깨비(시스템 메시지 조각까지)가 폰에서 넘기기 쉬워, 시간 초과를 실패로 세다 세 번이면 그 상황을 그만 만든다.
        /// </summary>
        public TimeSpan PrefetchTimeout { get; set; }

        /// <summary>
        /// 마지막 요청·시스템 프롬프트 미리 읽기가 끝난 뒤 이만큼 아무 일이 없어야 뒤에서 미리 만들기·다시 만들기를 <b>새로 시작</b>한다. 기본 3초.
        /// 이것은 부딪힘을 <b>줄이는</b> 장치다 — 부딪혔을 때 플레이어가 먼저인 것은 백엔드가 보장한다(뒤에서 만들기는 조각으로 나눠 읽다가 한 조각 안에 비켜 준다,
        /// LlmUnityOptions.BackgroundStepChars). 예전(11-23)에는 비켜 줄 수 없어 부딪히면 미리 읽기·요청이 그 생성의 프롬프트 읽기(폰에서 7~20초) 뒤에 줄을 섰기에
        /// 10초를 쉬었다. 이제 부딪혀도 플레이어는 많아야 한 조각(1~2초)만 기다려 3초로 줄였다 (2026-11-25) — 10초면 장면 사이가 10초일 때 쉬는 시간이 끝나자마자
        /// 다음 장면이 와서, 대사 하나에 10~20초 걸리는 폰은 다시 만들기를 시작도 못 했다. 이미 시작한 생성은 이 값과 상관없이 끝까지 만든다
        /// (미리 읽기와 모델을 쓰는 요청은 멈춘다 — 같은 도깨비의 미리 읽기는 멈추지 않는다, PrepareAsync). 0 이면 요청이 끝나자마자 이어 만든다.
        /// </summary>
        public TimeSpan PrefetchIdleDelay { get; set; }

        /// <summary>
        /// <b>다른 도깨비</b>의 미리 만들기·다시 만들기를 새로 시작하기 전에 쉬어야 하는 시간. 기본 30초 (PrefetchIdleDelay 보다 짧으면 PrefetchIdleDelay).
        /// 뒤에서 만들기는 지금 모델이 시스템 메시지를 읽어 둔 도깨비(마지막 미리 읽기·요청의 도깨비)의 작업을 먼저 고르고, 그 도깨비의 작업이 없을 때만
        /// 다른 도깨비의 작업을 이만큼 쉰 뒤에 시작한다. 다른 도깨비의 프롬프트를 읽으면 모델이 기억하던 시스템 메시지가 지워지고, 읽는 동안은 멈추지 못해
        /// 그 사이 돌아온 플레이어의 미리 읽기가 그 뒤에 줄을 선 다음 시스템 메시지를 처음부터 다시 읽는다
        /// (2026-11-24 기기 시험: 장면 사이 10초 = PrefetchIdleDelay 일 때 같은 도깨비의 미리 읽기가 0초 → 45~68초. 줄 맨 앞의 다른 도깨비 작업을 집었다).
        /// 같은 도깨비의 작업은 시스템 메시지를 다시 읽지 않아(사용자 메시지만) 멈추지 못하는 구간도 짧다.
        /// </summary>
        public TimeSpan PrefetchSwitchIdleDelay { get; set; }

        /// <summary>
        /// 쉬는 시간(PrefetchIdleDelay)을 기기 속도에 맞춰 줄일지. 기본 true. 켜면 최근 미리 만들기 한 번의 시간(중앙값) × 2 (1초 이상)가 PrefetchIdleDelay 보다 짧을 때 그것만 쉰다 —
        /// 끼어든 생성이 플레이어를 막는 시간은 생성 한 번보다 길지 않으니, 빨리 만드는 기기는 짧게 쉬고 다시 만든다. 한 번에 10초가 넘는 폰에서는 예전과 같다.
        /// 다른 도깨비로 넘어가는 작업의 PrefetchSwitchIdleDelay 는 줄이지 않는다.
        /// </summary>
        public bool AdaptiveIdleDelay { get; set; }

        /// <summary>
        /// 마지막 PrepareAsync 가 미리 읽지 않고, 뒤에서 만들던 같은 도깨비의 생성에 맡겼는지 (그 생성이 시스템 메시지를 읽는다).
        /// 그때 미리 읽기는 바로 끝나지만 시스템 메시지가 아직 다 읽히지 않았을 수 있다 — 기기 시험이 미리 읽기 0초를 '준비 끝'으로 잘못 읽지 않게 따로 적는다.
        /// </summary>
        public bool LastPrepareDeferred
        {
            get { return lastPrepareDeferred; }
        }

        /// <summary>마지막 PrepareAsync 가 어떻게 끝났는지 (PrepareAsync 가 돌려주는 값과 같다).</summary>
        public NpcPrepareOutcome LastPrepareOutcome
        {
            get { return lastPrepareOutcome; }
        }

        /// <summary>
        /// 지금 진행 중인 미리 만들기가 끝날 때까지 기다리는 작업 (할 일이 없으면 이미 끝난 작업). 시험과 화면 종료에서 쓴다.
        /// </summary>
        public Task PrefetchCompletion
        {
            get
            {
                lock (gate)
                {
                    return prefetchWorker;
                }
            }
        }

        private sealed class PrefetchJob
        {
            public bool IsTemplate;   // 칸 있는 대사로 만든다 (PrefetchTemplate)
            public ReactionRequest Template;   // 처음 넣은 요청 (도깨비·입력은 변형마다 같다 — 열쇠에 든다). gate 안에서 바꾼다
            // 이 상황을 함께 쓰는 변형들 — 넘겨받은 요청을 꼴(NpcLineCache.ShapeOf)마다 하나로 묶은 것, 첫째가 Template. 작업은 변형마다 Count 개가 찰 때 끝난다.
            // 예전에는 같은 열쇠의 요청을 합치며 처음 것만 남겨, 그것이 찼으면 긴 닉네임의 변형이 쓸 대사가 하나도 없어도 작업을 지웠다 (Copilot 리뷰). gate 안에서 읽고 쓴다
            public List<ReactionRequest> Variants;
            public string Key;        // 보관함 열쇠 (IsTemplate 이면 TemplateKeyOf, 아니면 KeyOf). 넣을 때 한 번 만든다
            public int Count;
            public int NextVariation;
            public int Failures;      // 잇달아 실패한 수 (검사에 걸림·겹침·시간 초과). 하나 보관하면 0 으로 — MaxPrefetchFailures 면 그만둔다
            // 보관함이 비어 요청이 빗나간 상황 (Refill(missed)). 0 이 아니면 다음에 만들 작업으로 먼저 고른다 — 클수록 최근에 빗나감. 하나 보관하면 0. gate 안에서 읽고 쓴다
            public long UrgentSeq;
            // 이 작업이 도는 동안 같은 상황의 미리 만들기·다시 만들기가 합쳐졌는지 (EnqueuePrefetch). 일꾼은 다 만들었다고 본 뒤에도 이것이 서 있으면 지우지 않고 다시 본다. gate 안에서 읽고 쓴다
            public bool Refreshed;
            // 한 번 쓰는 상황을 마쳐 줄에서 뺀 작업 (RetireJobs). 화면 종료(CancelPrefetch)로 빠진 작업과 다르다 — 그 대사는 다시 쓸 수 있다. gate 안에서 읽고 쓴다
            public bool Retired;
        }

        /// <summary>
        /// 시나리오(같은 도깨비의 같은 선택지)마다 기억해 두고 다시 쓰지 않을 최근 대사 수. 기본 5 (2026-11-26 에 10 에서 줄였다) — 최근 5개 중 하나와 90% 이상 겹치면
        /// 출력 검사가 거르고 SLM 생성기가 새로 만든다. 0 이면 기억하지 않는다.
        /// </summary>
        public int RecentLineCount { get; set; }

        /// <summary>관리 감사·선명한 안부의 첫 낱말(깨끗하게·고마워·몸이·덕분에·정말·개운하게)을 고르는 난수 (PromptAssembler.PicksStarterAtRandom). 비우면 처음 쓸 때 만든다. 시험은 씨앗을 준다.</summary>
        public Random StarterRandom { get; set; }

        /// <summary>
        /// SLM 을 쓸지. 실기기 측정으로 정한 사양 기준에 못 미치는 기기면 false 로 두어 처음부터 기본 대사만 쓴다.
        /// </summary>
        public bool SlmEnabled { get; set; }

        /// <summary>
        /// SLM 을 기다리는 시간. 넘으면 기본 대사로 대신한다. 기본 3초이고, 실기기의 첫 응답·전체 생성 시간을 재서 정한다.
        /// 모델 런타임이 취소에 늦게 반응해도 이 시간이 지나면 기다리지 않는다.
        /// </summary>
        public TimeSpan SlmTimeout { get; set; }

        /// <summary>
        /// 기기가 느려(최근 생성 한 번의 시간이 SlmTimeout 보다 길어) 보관함이 빈 요청을 그 자리에서 만들지 않고 바로 기본 대사로 답했을 때 메모의 앞부분.
        /// </summary>
        public const string SlowDeviceNote = "기기가 느려 그 자리에서 만들지 않음";

        /// <summary>
        /// 기기가 느리면 플레이어를 모델에 기다리게 하지 않을지. 기본 true (2026-12-08).
        /// <para>켜면 최근 생성 한 번의 시간(중앙값, <see cref="LiveTooSlow"/>)이 SlmTimeout 보다 긴 동안은:
        /// 보관함이 빈 요청을 그 자리에서 만들지 않고 "음..." 없이 바로 기본 대사로 답한다(그 상황은 다시 만들 순서의 맨 앞에 넣는다),
        /// 같은 상황을 뒤에서 만드는 것도 기다리지 않는다, 뒤에서 만들던 생성을 멈추지 않는다, PrepareAsync 는 아무것도 하지 않는다(Skipped),
        /// 요청·미리 읽기 뒤에 쉬는 시간(PrefetchIdleDelay·PrefetchSwitchIdleDelay)도 두지 않는다 — 플레이어가 모델을 쓰지 않으니 비켜 줄 일이 없다.</para>
        /// <para>왜: 폰은 대사 하나에 10~20초라 3초 안에 끝난 적이 없는데, 그 자리 시도가 뒤에서 만들던 대사를 멈추고 끝난 뒤 3초를 쉬어
        /// 15~20초 안에 다시 누르면 뒤에서는 대사가 하나도 완성되지 않았다 (2026-12-08 기기: '안부 묻기'가 "음..." 3초 뒤 기본 대사만).</para>
        /// <para>빠른 기기(PC 의 LM Studio)는 중앙값이 SlmTimeout 안이라 예전처럼 그 자리에서 만든다. 끄면 기기 속도와 상관없이 예전처럼 한다.</para>
        /// <para>빗나간 상황을 뒤에서 채울 때(RefillAfterUse 와 UsePrefetched 가 모두 켜졌을 때)만 그렇게 한다 — 채우지 않는 설정에서 그 자리 생성을 빼면 그 관리자는
        /// 다시는 모델 대사를 띄우지 못한다 (Copilot 리뷰: 시간 초과 한 번에 영영 기본 대사). 요청마다도 본다: 뒤에서 채우지 않는 요청(기억이 든 지난 대화 꺼내기,
        /// RefillInputs 밖의 입력, RefillTarget 이 0)은 느린 동안에도 그 자리에서 만든다 (Copilot 리뷰). 느린 동안에도 SlowProbeInterval 마다 한 번은 그 자리에서 만들어 다시 잰다.</para>
        /// </summary>
        public bool SkipLiveWhenSlow { get; set; }

        /// <summary>
        /// 느린 기기로 본 동안(<see cref="LiveTooSlow"/>) 그 자리 생성을 다시 재 보는 간격. 기본 2분. 마지막으로 그 자리에서 잰 지 이만큼 지난 뒤 보관함이 빈 요청 하나는
        /// 그 자리에서 만든다 — 3초 안에 끝나면 느린 기기가 풀린다. 처음 한 번의 시간 초과가 모델을 처음 읽는 일(차가운 시작)이었으면 여기서 풀린다.
        /// 뒤에서 만든 대사가 SlmTimeout 안에 끝나도 풀린다(그 자리 생성보다 느린 것이라 그 자리 생성도 그 안에 끝난다).
        /// </summary>
        public TimeSpan SlowProbeInterval { get; set; }

        /// <summary>
        /// 지금 기기를 느리다고 보는지 (<see cref="SkipLiveWhenSlow"/>). 최근 표본 <c>GenerationSampleCount</c>(5)개 — 그 자리 생성(끝낸 시간, 또는 SlmTimeout 을 거의 다 쓰고
        /// 넘긴 것)과 SlmTimeout 안에 끝난 뒤에서 만들기 — 의 중앙값(짝수면 짧은 쪽)이 SlmTimeout 보다 길면 true. 뒤에서 만들기의 느린 시간은 표본이 아니다(그 자리 생성보다 느리다).
        /// 아직 잰 것이 없으면 false — 첫 요청은 그 자리에서 만들어 보고, 3초를 넘기면 그때부터 느리다고 본다. 빗나간 상황을 뒤에서 채우지 않는 설정이면 늘 false.
        /// 느린 동안에도 SlowProbeInterval 마다 그 자리에서 다시 잰다.
        /// </summary>
        public bool LiveTooSlow
        {
            get
            {
                lock (gate)
                {
                    return LiveTooSlowLocked();
                }
            }
        }

        // gate 안에서 부른다
        private bool LiveTooSlowLocked()
        {
            long median = GenerationMedianLocked();
            return SkipLiveWhenSlow && RefillAfterUse && UsePrefetched && median >= 0 && median > Millis(SlmTimeout);
        }

        // 느린 기기에서 이 요청으로 그 자리 생성을 다시 재 볼지 (SlowProbeInterval). 고르면 그때를 적어 둔다 — 잇단 요청이 함께 재지 않게.
        // 모델이 놀 때만 잰다 (2026-12-10): 뒤에서 만드는 생성·미리 읽기가 모델을 쓰고 있으면 재지 않는다 — 예전에는 2분마다 그 생성을 멈추고 그 자리에서 만들어,
        // 멈춘 생성은 버려지고 그 자리 생성도 프롬프트를 다 읽을 때까지 못 멈춰(LlmUnityModelBackend 의 미룬 취소) 모델이 10~20초 아무도 받지 않을 대사를 읽었다
        // (2026-12-10 기기 로그: 이름 짓기 7번 중 3번). 바쁘면 적지 않는다 — 다음에 모델이 놀 때 온 요청이 잰다.
        // 일꾼은 요청이 도는 동안(activeRequests) 새 생성을 시작하지 않고, 확인을 지난 생성도 걸기 전에 다시 보고 스스로 멈춘다(RunPrefetchJob) — 그래서 여기서 놀던 모델은
        // 이 요청이 끝날 때까지 논다
        private bool TakeSlowProbe()
        {
            lock (gate)
            {
                long now = NowMs();
                if (now - lastLiveSampleMs < Millis(SlowProbeInterval) || !ModelIdleLocked())
                {
                    return false;
                }
                lastLiveSampleMs = now;
                return true;
            }
        }

        // gate 안에서 부른다. 뒤에서 만드는 생성(prefetchCts — 걸어 둔 때부터 끝날 때까지)도 시스템 프롬프트 미리 읽기(preparing)도 다른 요청의 그 자리 생성(liveGenerating —
        // 모델이 놓을 때까지)도 없는지. 그 자리 생성을 보지 않으면, 다른 도깨비의 그 자리 생성이 도는 동안 빗나간 요청이 다시 재기로 들어가 모델을 기다리며
        // 생각 중 표시와 SlmTimeout 을 다 쓰고, 바로 줄 수 있던 기본 대사를 늦게 줬다 (CodeRabbit 리뷰)
        private bool ModelIdleLocked()
        {
            return prefetchCts == null && preparing == null && liveGenerating == 0;
        }

        // gate 안에서 부른다. 최근 생성 시간의 중앙값(짝수면 짧은 쪽 — 애매하면 그 자리에서 만들어 본다). 잰 것이 없으면 -1
        private long GenerationMedianLocked()
        {
            if (generationSamples.Count == 0)
            {
                return -1;
            }
            var sorted = new List<long>(generationSamples);
            sorted.Sort();
            return sorted[(sorted.Count - 1) / 2];
        }

        // gate 안에서 부른다. 생성 한 번의 시간을 남긴다 (UnfinishedSample: 시간 안에 끝내지 못함)
        private void RecordGenerationLocked(long ms)
        {
            generationSamples.Add(ms);
            while (generationSamples.Count > GenerationSampleCount)
            {
                generationSamples.RemoveAt(0);
            }
        }

        // 그 자리 생성 한 번의 표본. 잰 때도 적는다 (느린 기기에서 다시 잴 때 — SlowProbeInterval)
        private void RecordLiveGeneration(long ms)
        {
            lock (gate)
            {
                RecordGenerationLocked(ms);
                lastLiveSampleMs = NowMs();
            }
            SaveSoon(); // 다음에 켤 때도 느린 기기인 줄 알게 파일에 남긴다 (LoadStore)
        }

        // 느린 기기 메모: "기기가 느려 그 자리에서 만들지 않음(최근 생성 12000ms > 3000ms) → 기본 대사"
        private string SlowNote()
        {
            long median;
            lock (gate)
            {
                median = GenerationMedianLocked();
            }
            return SlowDeviceNote + "(최근 생성 " + (median == UnfinishedSample ? "시간 안에 못 끝냄" : median + "ms")
                    + " > " + (int)SlmTimeout.TotalMilliseconds + "ms) → 기본 대사";
        }

        /// <summary>
        /// 모델을 기다리는 동안 도깨비가 띄울 말 (기본 "음..."). 미리 만든 대사가 없어 그 자리에서 만들거나 같은 상황을 뒤에서 만드는 것을 기다릴 때,
        /// RequestAsync 의 thinking 으로 한 번 알린다. 비우면 알리지 않는다 (2026-11-27: 그 자리 생성은 PC 1초 남짓, 폰 10초 안팎이라 말풍선이 비어 있었다).
        /// </summary>
        public string ThinkingLine { get; set; }

        /// <summary>
        /// 그 자리 생성이 실패했을 때(출력 검사에 걸림·시간 초과·모델 오류 — 모델을 부른 뒤의 실패) 기본 대사 대신 <see cref="ForgotLines"/> 중 하나를 띄운다 (기본 true, 2026-12-09).
        /// 행동·대상은 기본 대사가 고른 것 그대로다. 정화 부탁 장면(흐려짐·재봉인 안부 — 결과의 AsksCare)은 부탁이 빠지지 않게 기본 대사 그대로 띄운다.
        /// 모델을 부르지 않은 경우(SLM 꺼짐·모델 미준비·느린 기기에서 건너뜀·같은 상황을 기다리다 시간 초과·페르소나 없음)도 기본 대사 그대로다.
        /// false 면 예전처럼 늘 기본 대사.
        /// </summary>
        public bool ForgetOnFailure { get; set; }

        /// <summary>그 자리 생성이 실패했을 때 띄우는 말 (<see cref="ForgetOnFailure"/>). 최근 대사에 없는 것을 차례로 고른다.</summary>
        public static readonly string[] ForgotLines =
        {
            "하려던 말이 있었는데 까먹어버렸어...",
            "하려던 말이 있었는데 까먹어버렸어ㅠ",
            "하려던 말이 있었는데 까먹어버렸어ㅜㅜ"
        };

        /// <summary>까먹은 말을 띄운 응답의 Note 끝 (NpcResponse.Note — "SLM 실패 … → " 뒤).</summary>
        public const string ForgotNote = "까먹은 말";

        private int forgotTurn;

        // 까먹은 말 하나 (이 관리자가 띄운 차례로 돈다, ForgotLineAt)
        private string PickForgotLine(IEnumerable<string> recent)
        {
            return ForgotLineAt(Interlocked.Increment(ref forgotTurn) - 1, recent);
        }

        /// <summary>turn 번째(0부터) 까먹은 말: turn 번째 끝부터 돌며 최근 대사(recent)에 없는 것, 모두 있으면 turn 번째 것. run.py 의 forgot_line_at 과 같다.</summary>
        public static string ForgotLineAt(int turn, IEnumerable<string> recent)
        {
            int start = (turn & int.MaxValue) % ForgotLines.Length;
            var shown = recent != null ? new List<string>(recent) : new List<string>();
            for (int k = 0; k < ForgotLines.Length; k++)
            {
                string line = ForgotLines[(start + k) % ForgotLines.Length];
                if (!shown.Contains(line))
                {
                    return line;
                }
            }
            return ForgotLines[start];
        }

        /// <summary>
        /// 반응을 만든다. 예외를 던지지 않고(요청이 null 일 때만 ArgumentNullException) 늘 NpcResponse 를 돌려준다.
        /// ct 는 부르는 쪽의 취소(화면 종료 등)다 — 취소되면 기본 대사로 대신하지 않고 버린다.
        /// </summary>
        public Task<NpcResponse> RequestAsync(ReactionRequest request, CancellationToken ct = default(CancellationToken))
        {
            return RequestAsync(request, ct, null);
        }

        /// <summary>
        /// 반응을 만든다 (위와 같다). 모델을 기다려야 하면(미리 만든 대사가 없음) 기다리기 전에 thinking 에 ThinkingLine("음...")을 한 번 알린다 —
        /// 게임은 그동안 말풍선에 띄우고, 응답이 오면 그 대사로 바꾼다. 미리 만든 대사·정해진 대사·대사 없음·기본 대사로 바로 답하는 요청은 알리지 않는다.
        /// <para>Unity 에서는 메인 스레드에서 만든 <c>new Progress&lt;string&gt;(line =&gt; ShowBubble(line))</c> 을 넘긴다 — Progress 는 만든 스레드에서 부르므로
        /// 말풍선을 바로 바꿔도 된다. 알린 뒤 응답이 띄우지 않는 것(ShouldShow == false: 화면 종료·NPC 전환)이면 게임이 말풍선을 거둔다.</para>
        /// </summary>
        public Task<NpcResponse> RequestAsync(ReactionRequest request, CancellationToken ct, IProgress<string> thinking)
        {
            if (request == null)
            {
                throw new ArgumentNullException("request");
            }
            return Handle(request, ct, thinking);
        }

        // 모델을 기다리기 전에 ThinkingLine 을 한 번 알린다. 알리는 쪽의 예외는 삼킨다 (RequestAsync 는 예외를 던지지 않는다).
        // 이미 버려진 요청(같은 NPC 의 새 요청·화면 종료로 세션이 취소됨)은 알리지 않는다 — 새 요청의 말풍선을 덮지 않게 (CodeRabbit 리뷰).
        // 알린 것이 게임에 닿기 전에 새 요청이 시작될 수도 있어(Progress 는 메인 스레드로 넘겨 부른다) 게임도 말풍선의 주인을 확인한다 (README 예시)
        private sealed class ThinkingNotice
        {
            private readonly IProgress<string> sink;
            private readonly string line;
            private int shown;

            public ThinkingNotice(IProgress<string> sink, string line)
            {
                this.sink = sink;
                this.line = line;
            }

            public void Show(CancellationToken session)
            {
                if (sink == null || string.IsNullOrEmpty(line) || session.IsCancellationRequested || Interlocked.Exchange(ref shown, 1) == 1)
                {
                    return;
                }
                try
                {
                    sink.Report(line);
                }
                catch (Exception)
                {
                    // 말풍선을 띄우지 못해도 대사는 만든다
                }
            }
        }

        private async Task<NpcResponse> Handle(ReactionRequest request, CancellationToken ct, IProgress<string> thinking)
        {
            var notice = new ThinkingNotice(thinking, ThinkingLine);
            if (request.Candidates == null || request.Candidates.Count == 0)
            {
                return NpcResponse.Discard(null, "후보가 없어 띄울 반응이 없다");
            }
            if (string.IsNullOrEmpty(request.InteractionId))
            {
                request.InteractionId = NewId();
            }

            // 진행 중인 요청이 있는 동안과 끝난 뒤 PrefetchIdleDelay 동안은 미리 만들기의 다음 생성을 시작하지 않는다 (모델은 하나라 요청이 먼저다). 만들던 것은 <b>이 요청이 모델을 쓸 때만</b>
            // 취소한다(RunSlm 앞). 미리 만든 대사로 바로 답하는 요청·정해진 대사·기본 대사는 모델을 쓰지 않으므로 만들던 것을 버리지 않는다 — 예전에는 탭할 때마다
            // 취소해, 기기(대사 하나에 수십 초)에서 자주 누르면 쓴 만큼 다시 만들기가 끝나지 못했다 (성능 리뷰 2026-11-19)
            Interlocked.Increment(ref activeRequests);
            Session session = Begin(request.RelicId, ct);
            bool usedModel = false; // 모델을 쓰려 한 요청인지 (MarkPlayerActivity)
            bool generationFailed = false; // 그 자리에서 모델을 불렀는데 쓸 대사가 없었는지(검사에 걸림·시간 초과·오류) — ForgetOnFailure
            try
            {
                if (session.Token.IsCancellationRequested)
                {
                    return NpcResponse.Discard(null, session.CancelNote());
                }
                AttachRecent(request);

                // 0) 미리 만들어 둔 대사가 있으면 바로 꺼내 쓴다 (같은 상황에서 만든 것, 최근 대사와 90% 이상 겹치지 않는 것)
                if (UsePrefetched && !NpcActions.SkipsModel(request.Candidates))
                {
                    NpcResponse ready = ServePrefetched(request);
                    if (ready != null)
                    {
                        return ready;
                    }
                }

                // 1) SLM
                ReactionResult slmAttempt = null;
                string fallbackNote;
                // 모델 상태는 SLM 을 쓸 요청에서만(정해진 대사·대사 없음·SLM 꺼짐 다음에) 한 번 읽고, 그 값으로 판단과 메모를 함께 정한다.
                // 준비 여부와 멈춤을 따로 읽으면 그 사이 멈춘 생성이 끝나 멈춘 모델이 '아직 준비되지 않음'으로 적힌다
                NpcModelStatus slmStatus = NpcModelStatus.NotLoaded;
                SameSituationOutcome sameSituation;
                // 모델을 기다리기 시작한 때. 같은 상황을 기다린 뒤 그 자리에서 만들게 되면 남은 시간만 준다 — 기다림과 생성을 합쳐 SlmTimeout 을 넘지 않게
                Stopwatch modelWait = Stopwatch.StartNew();
                if (NpcActions.OnlyFixedLines(request.Candidates))
                {
                    fallbackNote = FixedLinesNote;
                }
                else if (NpcActions.OnlySilent(request.Candidates))
                {
                    fallbackNote = SilentNote;
                }
                else if (!SlmEnabled || slm == null)
                {
                    fallbackNote = "SLM 꺼짐(기기 사양 또는 모델 없는 빌드) → 기본 대사";
                }
                else if ((slmStatus = SlmStatus) != NpcModelStatus.Ready) // 여기서 처음 읽는다
                {
                    fallbackNote = slmStatus == NpcModelStatus.Stalled ? StalledNote : "모델이 아직 준비되지 않음 → 기본 대사";
                }
                else if (LiveTooSlow && (RefillCountFor(request, true) > 0 || NpcNaming.IsFirstNaming(request)) && !TakeSlowProbe())
                {
                    // 느린 기기: 3초 안에 끝난 적이 없다 — 기다리게 하지도("음..."), 뒤에서 만들던 것을 멈추지도 않고 바로 기본 대사로 답한다.
                    // 이 상황은 아래 Refill(missed) 가 다시 만들 순서의 맨 앞에 넣는다 (SkipLiveWhenSlow). 뒤에서 채우지 않을 요청(기억이 든 지난 대화 꺼내기 ·
                    // RefillTarget 0 등)은 건너뛰지 않는다 — 건너뛰면 그 대사를 만들 곳이 없어 기억을 꺼낸 것으로 적히고도 기본 대사만 나갔다 (Copilot 리뷰).
                    // 처음 이름 짓기는 다시 채우지 않지만(한 번뿐) 건너뛴다 — 기본 대사가 받은 이름을 칸에 넣어 바로 반응한다(like_name 풀의 {이름} 대사, 2026-12-10)
                    fallbackNote = SlowNote();
                }
                else if ((sameSituation = await WaitForSameSituation(request, session, notice).ConfigureAwait(false)) != null)
                {
                    // 같은 상황을 뒤에서 만들던 것을 기다렸다: 꺼내 썼거나(또는 화면이 바뀌어 버림) 기다리다 시간이 넘었다
                    if (sameSituation.Response != null)
                    {
                        return sameSituation.Response;
                    }
                    fallbackNote = sameSituation.FallbackNote;
                }
                else if (modelWait.Elapsed >= SlmTimeout)
                {
                    //기다림에 주어진 시간을 다 썼으면 새 생성을 시작하지 않는다.
                    fallbackNote = SameSituationTimeoutNote + "(" + (int)SlmTimeout.TotalMilliseconds + "ms) -> 기본 대사";
                }
                else
                {
                    usedModel = true;
                    // 이 요청이 모델을 쓴다 — 뒤에서 만들던 것은 멈추고(백엔드가 한 조각 안에 비켜 준다, LlmUnityOptions.BackgroundStepChars) 요청이 끝나면 이어 만든다.
                    // 뒤에서 만들던 것이 같은 상황이면 위에서 멈추지 않고 기다렸다 꺼내 썼다 (SameSituationPrefetch). 여기 오는 것은 다른 상황이거나, 기다린 결과를 쓸 수 없었던 요청이다
                    CancelCurrentPrefetch();
                    MarkModelRelic(request.RelicId);
                    // 기기에서는 한 번 만드는 데 10초가 넘어 다시 만들 틈이 없다 — 첫 시도부터 최근 대사와 다른 첫 낱말로 만들게 한다
                    PickFreshStarter(request, request.RecentLines);
                    // 그 자리에서 만든다 — 기다리는 동안 "음..." (같은 상황을 기다렸다가 온 요청은 이미 띄웠다).
                    // 모델을 부르지 않고 끝날 요청(페르소나 없는 도깨비 등 — 생성기가 Unsupported 로 바로 끝낸다)은 띄우지 않는다 (Copilot 리뷰)
                    if (CanGenerate(request))
                    {
                        notice.Show(session.Token);
                    }
                    // 같은 상황을 기다렸다가 쓸 대사가 없어 여기 왔으면 이미 기다린 만큼 뺀다 (예전에는 다시 SlmTimeout 을 다 줘 플레이어가 SlmTimeout 의 두 배까지 기다렸다)
                    TimeSpan waitedBefore = modelWait.Elapsed;
                    TimeSpan budget = SlmTimeout - waitedBefore;
                    Stopwatch attempt = Stopwatch.StartNew();
                    slmAttempt = await RunSlm(request, session, budget > MinSlmBudget ? budget : MinSlmBudget).ConfigureAwait(false);
                    RecordLiveAttempt(session, slmAttempt, attempt.ElapsedMilliseconds, budget);
                    if (session.Token.IsCancellationRequested)
                    {
                        return NpcResponse.Discard(slmAttempt, session.CancelNote());
                    }
                    if (!session.TimedOut && slmAttempt.IsSuccess && slmAttempt.RequestId == request.RequestId)
                    {
                        Remember(request, slmAttempt.Line);
                        Refill(request, true);
                        return NpcResponse.Show(request, slmAttempt, slmAttempt, slmAttempt.Note != null ? "SLM (" + slmAttempt.Note + ")" : "SLM");
                    }
                    generationFailed = session.TimedOut || slmAttempt.FailReason == FailReason.InvalidOutput || slmAttempt.FailReason == FailReason.Error;
                    fallbackNote = session.TimedOut
                            ? "SLM 시간 초과(" + (int)SlmTimeout.TotalMilliseconds + "ms"
                              + (waitedBefore >= SameSituationNoteThreshold ? ", 같은 상황을 기다린 " + (int)waitedBefore.TotalMilliseconds + "ms 포함" : "") + ") → 기본 대사"
                            : "SLM 실패 " + slmAttempt.FailReason
                              + (slmAttempt.FailDetail != null ? " (" + slmAttempt.FailDetail + ")" : "") + " → 기본 대사";
                }

                // 2) 기본 대사
                request.RequestId = NewId();
                ReactionResult fallback;
                try
                {
                    fallback = await RuleGenerateAsync(request, session.Token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    fallback = ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Rule, e.Message);
                }
                if (session.Token.IsCancellationRequested)
                {
                    return NpcResponse.Discard(slmAttempt, session.CancelNote());
                }
                // 이름 짓기는 기본 대사가 까먹은 말보다 낫다 — 기본 대사가 받은 이름({이름} 칸, 2026-12-10)이나 닮은 것({닮은것} 칸, 2026-12-09)을 넣어
                // "야호, 보리라니 진짜 멋지다!"처럼 그 이름에 반응한다. 이름을 받은 순간에 "까먹었어"는 이름에 대한 반응이 아니다
                bool namingDefault = NpcNaming.IsNaming(request) && fallback.IsSuccess;
                if (fallback.IsSuccess && fallback.RequestId == request.RequestId && generationFailed && ForgetOnFailure && !fallback.WithCareAsk(request).AsksCare && !namingDefault)
                {
                    // 그 자리 생성이 실패했다 — 다시 만들지 않고(SlmReactionGenerator.MaxAttempts 1) 까먹은 말을 띄운다. 행동·대상은 기본 대사가 고른 것
                    string forgot = PickForgotLine(request.RecentLines);
                    ReactionResult forgotten = ReactionResult.Success(fallback.RequestId, fallback.ActionId, fallback.TargetId, forgot, ReactionSource.Rule);
                    Remember(request, forgot);
                    Refill(request, true);
                    return NpcResponse.Show(request, forgotten, slmAttempt, ForgotNoteOf(fallbackNote));
                }
                if (fallback.IsSuccess && fallback.RequestId == request.RequestId)
                {
                    Remember(request, fallback.Line);
                    Refill(request, true);
                    return NpcResponse.Show(request, fallback, slmAttempt, fallbackNote);
                }
                return NpcResponse.Discard(slmAttempt, "기본 대사도 실패 " + fallback.FailReason + " (" + fallbackNote + ")");
            }
            finally
            {
                End(request.RelicId, session);
                // 끝난 때를 먼저 적고 줄인다 — 거꾸로 하면 그 틈에 미리 만들기가 '요청도 없고 쉰 지도 오래'로 보고 시작한다
                MarkPlayerActivity(usedModel);
                Interlocked.Decrement(ref activeRequests);
            }
        }

        // 그 자리 생성 실패의 메모 끝("→ 기본 대사")을 까먹은 말로 바꾼다
        private static string ForgotNoteOf(string fallbackNote)
        {
            const string tail = "→ 기본 대사";
            return fallbackNote != null && fallbackNote.EndsWith(tail, StringComparison.Ordinal)
                    ? fallbackNote.Substring(0, fallbackNote.Length - tail.Length) + "→ " + ForgotNote
                    : (fallbackNote ?? "SLM 실패") + " → " + ForgotNote;
        }

        // 그 자리 생성 한 번의 시간을 남긴다 (LiveTooSlow). 모델이 답을 냈으면(통과·검사 실패) 걸린 시간, 시간을 넘겼으면 — 받은 시간이 SlmTimeout 의
        // 90% 이상일 때만 — 끝내지 못함. 화면 종료 등으로 취소됐거나 모델에 닿지 않고 끝난 실패(페르소나 없음·오류)는 기기 속도와 상관없어 남기지 않는다
        private void RecordLiveAttempt(Session session, ReactionResult attempt, long elapsedMs, TimeSpan budget)
        {
            if (session.TimedOut)
            {
                if (budget.TotalMilliseconds >= SlmTimeout.TotalMilliseconds * UnfinishedBudgetShare)
                {
                    RecordLiveGeneration(UnfinishedSample);
                }
                return;
            }
            if (session.Token.IsCancellationRequested || attempt == null)
            {
                return;
            }
            if (attempt.IsSuccess || attempt.FailReason == FailReason.InvalidOutput)
            {
                RecordLiveGeneration(elapsedMs);
            }
        }

        // 보관함에서 이 요청의 대사를 꺼내 띄운다 (같은 상황에서 만든 것, 최근 대사와 90% 이상 겹치지 않는 것). 없으면 null
        private NpcResponse ServePrefetched(ReactionRequest request)
        {
            return ServePrefetched(request, PrefetchedNote);
        }

        // note: 응답 메모 (바로 꺼냄 PrefetchedNote, 같은 상황을 기다려 꺼냄 PrefetchWaitedNote)
        private NpcResponse ServePrefetched(ReactionRequest request, string note)
        {
            ReactionResult ready = Cache.TryTake(request, request.RecentLines);
            if (ready == null)
            {
                // 칸 있는 대사: 서버 값을 모르는 채로 미리 만들어 둔 것에 이 요청의 시간대·호칭·방문 횟수를 넣어 바로 완성한다
                int? maxLength = MaxLineLength(request);
                ready = maxLength.HasValue ? Cache.TryTakeTemplate(request, request.RecentLines, maxLength.Value) : null;
            }
            if (ready == null)
            {
                return null;
            }
            request.RequestId = NewId();
            ReactionResult served = ReactionResult.Success(request.RequestId, ready.ActionId, ready.TargetId, ready.Line, ReactionSource.Slm, ready.Note);
            Remember(request, served.Line);
            Refill(request, false);
            SaveSoon(); // 꺼낸 대사가 파일에서 빠지게 한다 (RecentLineCount 가 0 이면 Remember 가 저장하지 않는다)
            return NpcResponse.Show(request, served, null, note);
        }

        private static long NowMs()
        {
            return Clock.ElapsedMilliseconds;
        }

        // usedModel: 그 요청·미리 읽기가 모델을 썼는지 (다른 도깨비로 넘어가는 미리 만들기는 모델을 마지막으로 쓴 때부터 PrefetchSwitchIdleDelay 를 센다)
        private void MarkPlayerActivity(bool usedModel)
        {
            lock (gate)
            {
                lastPlayerActivityMs = NowMs();
                if (usedModel)
                {
                    lastModelActivityMs = lastPlayerActivityMs;
                }
            }
        }

        // 플레이어를 위해 모델을 비워 두는 중이면 다시 볼 때까지의 간격(ms), 아니면 0.
        // 진행 중인 요청·시스템 프롬프트 미리 읽기가 있거나, 마지막 요청·미리 읽기가 끝난 지 그 작업의 쉬는 시간(IdleDelayFor)이 안 지났거나,
        // 다른 도깨비로 넘어가는 작업인데 모델을 마지막으로 쓴 지 PrefetchSwitchIdleDelay 가 안 지났으면 비워 둔다
        private int PlayerHoldMs(PrefetchJob job)
        {
            if (Volatile.Read(ref activeRequests) > 0)
            {
                return RequestPollMs;
            }
            lock (gate)
            {
                if (preparing != null)
                {
                    return RequestPollMs;
                }
                if (LiveTooSlowLocked())
                {
                    // 느린 기기: 플레이어는 모델을 쓰지 않는다(보관함 아니면 기본 대사, 미리 읽기도 하지 않음) — 비켜 줄 일이 없어 쉬지 않고 이어 만든다 (SkipLiveWhenSlow)
                    return 0;
                }
                long now = NowMs();
                long left = lastPlayerActivityMs + Millis(IdleDelayFor(job)) - now;
                if (SwitchesSpirit(job))
                {
                    // 이야기·끌려갈 때·미리 만든 대사로 답한 요청은 모델을 쓰지 않아 이 시계를 다시 돌리지 않는다 — 예전에는 그것도 세어,
                    // 모델을 안 쓰는 장면이 10초마다 이어지면(S15~S21) 다른 도깨비의 다시 만들기가 끝내 시작하지 못했다 (2026-11-25 PC 시험: 반복 3·4 적중 2건)
                    left = Math.Max(left, lastModelActivityMs + Millis(PrefetchSwitchIdleDelay) - now);
                }
                return left > 0 ? (int)Math.Min(left, IdlePollMs) : 0;
            }
        }

        private static long Millis(TimeSpan span)
        {
            return (long)Math.Max(0.0, Math.Min(span.TotalMilliseconds, int.MaxValue));
        }

        private bool HoldingForPlayer(PrefetchJob job)
        {
            return PlayerHoldMs(job) > 0;
        }

        // gate 안에서 부른다. 그 작업이 다른 도깨비로 넘어가는 것인지 — 모델이 시스템 메시지를 읽어 둔 도깨비를 알고, 그와 다를 때
        private bool SwitchesSpirit(PrefetchJob job)
        {
            return job != null && modelRelicKnown && job.Template.RelicId != modelRelicId;
        }

        // gate 안에서 부른다. 마지막 요청·미리 읽기가 끝난 뒤 그 작업을 새로 시작하기 전에 쉬어야 하는 시간 (다른 도깨비면 PlayerHoldMs 가 PrefetchSwitchIdleDelay 를 더 본다).
        // AdaptiveIdleDelay 면 PrefetchIdleDelay 를 넘지 않는 안에서 최근 미리 만들기 한 번의 시간(중앙값)의 두 배로 줄인다:
        // 쉬는 시간은 끼어든 생성이 플레이어를 막는 것을 줄이려는 것인데, 막는 시간은 그 생성 한 번보다 길지 않다. 한 번에 1~2초인 기기(PC 의 LM Studio)는
        // 10초를 다 쉬면 장면 사이 10초 동안 다시 만들기가 한 번도 끝나지 않았다 (2026-11-25 PC 시험: 적중 27/64, 장면 사이 15초면 61~63/64).
        // 한 번에 10초가 넘는 폰은 두 배가 PrefetchIdleDelay 를 넘어 예전과 같다
        private TimeSpan IdleDelayFor(PrefetchJob job)
        {
            TimeSpan delay = PrefetchIdleDelay;
            if (AdaptiveIdleDelay && prefetchDurations.Count > 0)
            {
                List<long> sorted = new List<long>(prefetchDurations);
                sorted.Sort();
                TimeSpan measured = TimeSpan.FromMilliseconds(Math.Max(MinAdaptiveIdleMs, 2 * sorted[sorted.Count / 2]));
                if (measured < delay)
                {
                    delay = measured;
                }
            }
            return delay;
        }

        // gate 안에서 부른다. 끝까지 돈(멈추지 않은) 미리 만들기 한 번의 시간을 남긴다 (AdaptiveIdleDelay)
        private void RecordPrefetchDuration(long ms)
        {
            prefetchDurations.Add(ms);
            while (prefetchDurations.Count > PrefetchDurationCount)
            {
                prefetchDurations.RemoveAt(0);
            }
        }
        // gate 안에서 부른다. 다음에 대사 <b>하나</b>를 만들 작업 (작업은 한 번에 하나만 만들고 줄로 돌아온다 — RunPrefetchJob). 할 일이 없으면 null.
        // 고르는 차례 (2026-12-08):
        //  1) 보관함이 비어 요청이 빗나간 상황(UrgentSeq) — 가장 최근에 빗나간 것. 플레이어가 지금 보는 도깨비의 비어 있는 상황이다
        //  2) 채우는 층(FillTier, 2026-12-10) — 쓸 대사가 없는 상황 → 안부 묻기를 AskStatusPriorityCount(5)개까지 → 그 밖. 층이 같으면
        //     보관한 대사가 가장 적은 상황 — 모든 상황에 1개 → 2개 → … 로 넓게 채운다. 예전에는 한 상황을 목표 수까지 다 채운 뒤에야 다음 상황으로 넘어가,
        //     로딩이 짧으면 앞 상황만 차고 나머지('안부 묻기' 등)는 비었다. 수는 그 요청이 꺼내 쓸 수 있는 것만 센다(UsableCount — 작업이 끝났는지 보는 것과 같다).
        //     보관된 수를 그대로 세면, 지금 규칙에 걸리는 지난 견본 3개가 남은 이름 짓기 열쇠(쓸 수 있는 것 0)를 쓸 수 있는 것 1개인 열쇠보다 늦게 만들었다 (CodeRabbit 리뷰)
        //  3) 같은 수면 모델이 시스템 메시지를 읽어 둔 도깨비 — 도깨비를 바꾸면 시스템 메시지를 다시 읽는다 (PrefetchSwitchIdleDelay 참고)
        //  4) 선택지 차례 (InputRank: 이름 짓기 > 안부 > 탭 인사 > 손님 관람 > 정화 — 안부 먼저를 끄면 탭 인사·안부가 같은 차례), 5) 넣은 차례
        // 단, 고른 것이 다른 도깨비로 넘어가는 작업인데 아직 넘어가면 안 되는 때(PrefetchSwitchIdleDelay)이고 지금 도깨비의 작업이 있으면 그것을 먼저 만든다 —
        // 쉬는 동안 손 놓고 기다리지 않게 (예전처럼 지금 도깨비의 작업을 이어 만든다)
        // stocked: 잠금 밖에서 센 작업마다의 쓸 수 있는 대사 수 (StockOf). 그 뒤에 줄에 들어온 작업은 여기서 센다
        private PrefetchJob NextJob(Dictionary<PrefetchJob, int> stocked)
        {
            if (prefetchJobs.Count == 0)
            {
                return null;
            }
            PrefetchJob best = null;
            PrefetchJob bestSame = null;
            foreach (PrefetchJob job in prefetchJobs)
            {
                if (!stocked.ContainsKey(job))
                {
                    stocked[job] = UsableCount(job);
                }
            }
            foreach (PrefetchJob job in prefetchJobs)
            {
                if (best == null || Precedes(job, best, stocked))
                {
                    best = job;
                }
                if (!SwitchesSpirit(job) && (bestSame == null || Precedes(job, bestSame, stocked)))
                {
                    bestSame = job;
                }
            }
            // 지금 도깨비의 작업이 모델이 놀 때만 만드는 것(배치 안 된 도깨비의 손님 관람)이면, 고른 것도 그런 작업일 때만 먼저 만든다 —
            // 놀 때만 만드는 작업이 다른 상황(쓸 대사가 없는 탭 인사 등)을 앞지르지 않게 (CodeRabbit 리뷰)
            if (bestSame != null && best != bestSame && SwitchesSpirit(best) && SwitchHoldLocked()
                    && (!IdleOnlyLocked(bestSame.Template) || IdleOnlyLocked(best.Template)))
            {
                return bestSame;
            }
            return best;
        }

        // 줄의 작업마다 쓸 수 있는 대사 수 (NextJob 의 차례 2). 잠금 밖에서 센다 — 세기는 남은 대사를 지금 규칙으로 다시 검사해(UsableCount) 잠금 안에서 하면
        // 그동안 요청이 기다린다. 줄은 잠금 안에서 베낀다
        private Dictionary<PrefetchJob, int> StockOf()
        {
            List<PrefetchJob> jobs;
            lock (gate)
            {
                jobs = new List<PrefetchJob>(prefetchJobs);
            }
            Interlocked.Increment(ref StockCountForTest);
            var stocked = new Dictionary<PrefetchJob, int>();
            foreach (PrefetchJob job in jobs)
            {
                stocked[job] = UsableCount(job);
            }
            // 도깨비마다 손님 관람 대사가 하나라도 있는지 (FillTier — 다 채워 줄에서 빠진 견본의 대사도 센다)
            Dictionary<int, List<ReactionRequest>> seen;
            lock (gate)
            {
                seen = new Dictionary<int, List<ReactionRequest>>();
                foreach (KeyValuePair<int, List<ReactionRequest>> pair in guestSeen)
                {
                    seen[pair.Key] = new List<ReactionRequest>(pair.Value);
                }
            }
            var ready = new Dictionary<int, bool>();
            foreach (KeyValuePair<int, List<ReactionRequest>> pair in seen)
            {
                ready[pair.Key] = pair.Value.Exists(CanServe);
            }
            lock (gate)
            {
                guestReady = ready;
            }
            return stocked;
        }

        // ---------- 배치 (2026-12-10) ----------

        // 전시관에 배치된 도깨비. null 이면 모름 — 모두 배치된 것으로 본다(예전과 같다). gate 안에서 읽고 쓴다
        private HashSet<int> displayedRelics;
        // 도깨비마다 줄에 넣은 손님 관람 견본 (넣은 차례, 열쇠마다 하나). gate 안에서 읽고 쓴다
        private readonly Dictionary<int, List<ReactionRequest>> guestSeen = new Dictionary<int, List<ReactionRequest>>();
        // StockOf 가 잠금 밖에서 센, 도깨비마다 손님 관람 대사가 하나라도 있는지. gate 안에서 읽고 쓴다
        private Dictionary<int, bool> guestReady = new Dictionary<int, bool>();

        /// <summary>
        /// 전시관에 배치된 도깨비들을 알린다 (2026-12-10). 로딩 때 한 번, 배치가 바뀔 때마다 부른다. 부르지 않으면 모든 도깨비를 배치된 것으로 본다(예전과 같다).
        /// <list type="bullet">
        /// <item>모든 상황에 1개씩 채운 다음부터는 배치된 도깨비의 상황을 먼저 채운다 (NextJob).</item>
        /// <item>배치 안 된(도감에만 있는) 도깨비의 손님 관람은 모델이 놀 때만 — 줄에 다른 작업이 없을 때만 만든다. 로딩 화면도 기다리지 않는다.</item>
        /// <item>배치 안 되던 도깨비가 배치되면, 그 도깨비의 손님 관람 대사가 하나도 없을 때 하나를 맨 먼저 만든다(만들던 것은 멈추지 않는다). 하나 만들면 하던 차례로 돌아가고,
        /// 그 도깨비의 나머지 손님 견본(단골·오늘 다시 온 친구)은 안부 묻기를 먼저 채운 뒤에 만든다 — 손님 관람은 도깨비마다 한 상황으로 센다(FillTier).</item>
        /// </list>
        /// </summary>
        public void SetDisplayedRelics(IEnumerable<int> relicIds)
        {
            HashSet<int> now = relicIds != null ? new HashSet<int>(relicIds) : null;
            var placed = new List<ReactionRequest>();
            lock (gate)
            {
                HashSet<int> before = displayedRelics;
                displayedRelics = now;
                if (before == null || now == null)
                {
                    return;   // 처음 알림(로딩)·모름으로 되돌림은 '새로 배치'가 아니다
                }
                foreach (KeyValuePair<int, List<ReactionRequest>> pair in guestSeen)
                {
                    if (now.Contains(pair.Key) && !before.Contains(pair.Key) && pair.Value.Count > 0)
                    {
                        placed.Add(pair.Value[0]);
                    }
                }
            }
            foreach (ReactionRequest first in placed)
            {
                List<ReactionRequest> samples;
                lock (gate)
                {
                    samples = new List<ReactionRequest>(guestSeen[first.RelicId]);
                }
                if (!samples.Exists(CanServe))
                {
                    // 처음 온 친구 견본(먼저 넣은 것)을 빗나간 상황처럼 맨 앞에 — 하나 보관하면 빗나감 표시가 풀려 하던 차례로 돌아간다 (RunPrefetchJob)
                    EnqueuePrefetch(first, TargetOf(first), true, true);
                }
            }
        }

        // gate 안에서 부른다. 배치된 도깨비인지 (배치를 모르면 모두 배치)
        private bool IsDisplayedLocked(int relicId)
        {
            return displayedRelics == null || displayedRelics.Contains(relicId);
        }

        // gate 안에서 부른다. 모델이 놀 때만 만드는 작업인지 — 배치 안 된 도깨비의 손님 관람
        private bool IdleOnlyLocked(ReactionRequest template)
        {
            return template.Input == NpcInputs.Visit && !IsDisplayedLocked(template.RelicId);
        }

        // gate 안에서 부른다. 그 손님 관람 작업의 도깨비에 손님 관람 대사가 하나라도 있는지 (이 작업·줄의 다른 견본·다 채워 빠진 견본)
        private bool GuestStockedLocked(PrefetchJob job, Dictionary<PrefetchJob, int> stocked)
        {
            bool ready;
            if (guestReady.TryGetValue(job.Template.RelicId, out ready) && ready)
            {
                return true;
            }
            foreach (PrefetchJob other in prefetchJobs)
            {
                int stock;
                if (other.Template.Input == NpcInputs.Visit && other.Template.RelicId == job.Template.RelicId && stocked.TryGetValue(other, out stock) && stock > 0)
                {
                    return true;
                }
            }
            return false;
        }

        // gate 안에서 부른다. a 를 b 보다 먼저 만드는지 (NextJob 의 차례 1~4. 같으면 false — 넣은 차례대로 앞의 것이 남는다)
        private bool Precedes(PrefetchJob a, PrefetchJob b, Dictionary<PrefetchJob, int> stocked)
        {
            if (a.UrgentSeq != b.UrgentSeq)
            {
                return a.UrgentSeq > b.UrgentSeq;
            }
            // 배치 안 된 도깨비의 손님 관람은 맨 뒤 — 다른 작업이 남지 않았을 때(모델이 놀 때)만 만든다 (SetDisplayedRelics)
            bool aIdle = IdleOnlyLocked(a.Template);
            bool bIdle = IdleOnlyLocked(b.Template);
            if (aIdle != bIdle)
            {
                return bIdle;
            }
            int aTier = FillTier(a, stocked);
            int bTier = FillTier(b, stocked);
            // 모든 상황에 1개씩(층 0) 먼저, 그다음부터는 배치된 도깨비 먼저 (2026-12-10). 층 0 안에서도 배치된 도깨비 먼저
            if ((aTier == 0) != (bTier == 0))
            {
                return aTier == 0;
            }
            bool aShown = IsDisplayedLocked(a.Template.RelicId);
            bool bShown = IsDisplayedLocked(b.Template.RelicId);
            if (aShown != bShown)
            {
                return aShown;
            }
            if (aTier != bTier)
            {
                return aTier < bTier;
            }
            if (stocked[a] != stocked[b])
            {
                return stocked[a] < stocked[b];
            }
            bool aSame = !SwitchesSpirit(a);
            bool bSame = !SwitchesSpirit(b);
            if (aSame != bSame)
            {
                return aSame;
            }
            return InputRank(a.Template.Input) < InputRank(b.Template.Input);
        }

        // gate 안에서 부른다. 채우는 층 (NextJob 의 차례 2, 2026-12-10): 0 = 쓸 대사가 하나도 없는 상황, 1 = 쓸 대사가 AskStatusPriorityCount 개보다 적은 안부 묻기,
        // 2 = 그 밖. 모든 상황에 1개씩 채운 뒤 안부 묻기를 먼저 채우고, 다 채우면 탭 인사·관리 감사 등을 적은 것부터 채운다
        // 2026-12-10: 이름 짓기는 로딩 때부터 줄에 들어오지만(PrefetchTemplates) 안부 묻기 뒤다 — 쓸 대사가 없는 이름 짓기는 층 2(안부를 채운 뒤), 그 밖은 층 3.
        // 이름 짓기 대사가 아직 없을 때 이름을 받으면 기본 대사가 받은 이름을 칸에 넣어 바로 반응한다
        private int FillTier(PrefetchJob job, Dictionary<PrefetchJob, int> stocked)
        {
            int stock = stocked[job];
            bool naming = job.Template.Input == NpcInputs.Name;
            // 손님 관람은 도깨비마다 한 상황으로 센다 (처음 온 친구·단골·오늘 다시 온 친구 견본 셋, 2026-12-10): 그 도깨비에 손님 관람 대사가 하나라도 있으면 빈 견본도 층 0 이 아니다 —
            // 새로 배치된 도깨비의 관람 대사를 하나 만든 뒤 나머지 둘을 잇달아 만들지 않고 안부 묻기로 돌아간다
            bool guestCovered = job.Template.Input == NpcInputs.Visit && stock == 0 && GuestStockedLocked(job, stocked);
            if (stock == 0 && !naming && !guestCovered)
            {
                return 0;
            }
            if (job.Template.Input == NpcInputs.AskStatus && stock < AskStatusPriorityCount)
            {
                return 1;
            }
            return stock == 0 ? 2 : 3;
        }

        /// <summary>
        /// 뒤에서 만들 때 안부 묻기를 먼저 채울 수 (기본 5, 2026-12-10). 모든 상황(탭 인사·안부·관리 감사…)에 1개씩 채운 뒤, 안부 묻기의 쓸 수 있는 대사가 이만큼 될 때까지
        /// 다른 상황보다 먼저 만들고, 그다음 다른 상황을 적은 것부터 채운다(그 뒤로는 안부도 다시 적은 것부터, 보관함 한도 Cache.MaxPerKey 까지).
        /// <para>왜: 주인 장면의 상호작용 버튼이 안부 묻기뿐이라 플레이어가 그것만 잇달아 누른다. 예전처럼 모든 상황을 고르게 채우면 대사 하나 만들 때마다 탭 인사·관리 감사·안부를
        /// 번갈아 만들어, 안부는 세 번에 한 번(폰에서 30초 넘게)만 차고 나머지는 기본 대사였다. 0 이하면 예전처럼 고르게 채운다.</para>
        /// </summary>
        public int AskStatusPriorityCount { get; set; }

        // 선택지의 미리 만들기 차례 — 자주 누르는 것부터. 안부·탭 인사는 가장 자주 누른다. 정화는 다음 정화 뒤에 쓴다. 이름 짓기는 도깨비마다 드물게 쓴다
        // (2026-12-10: 이름 짓기 화면을 열 때만 넣던 때는 곧 쓰므로 맨 앞이었다 — 이제 로딩 때부터 넣으므로 맨 뒤).
        // 안부 먼저(AskStatusPriorityCount > 0, 2026-12-10)면 같은 층·같은 수에서 안부 → 탭 인사 — 1개씩 채울 때도 안부 묻기 → 탭 인사 → 관리 감사 차례다.
        // 끄면 예전처럼 탭 인사와 안부가 같은 차례(넣은 차례대로)
        private int InputRank(string input)
        {
            if (input == NpcInputs.AskStatus)
            {
                return 1;
            }
            if (input == NpcInputs.Tap)
            {
                return AskStatusPriorityCount > 0 ? 2 : 1;
            }
            if (input == NpcInputs.Visit)
            {
                return 3;
            }
            if (input == NpcInputs.Care)
            {
                return 4;
            }
            return input == NpcInputs.Name ? 6 : 5;
        }

        // gate 안에서 부른다. 다른 도깨비로 넘어가면 안 되는 때인지 — 모델을 마지막으로 쓴 지 PrefetchSwitchIdleDelay 가 안 지났다 (느린 기기는 늘 넘어가도 된다, PlayerHoldMs)
        private bool SwitchHoldLocked()
        {
            return !LiveTooSlowLocked() && lastModelActivityMs + Millis(PrefetchSwitchIdleDelay) > NowMs();
        }

        /// <summary>시험용: 일꾼이 작업마다 보관 대사를 센 횟수 (StockOf). Verify 가 플레이어를 기다리는 동안 세지 않는지 본다. 게임에서는 읽지 않는다.</summary>
        internal int StockCountForTest;

        /// <summary>시험용: 미리 만들기가 플레이어 대기 확인을 지나 도깨비를 적기 직전에 부른다 (Verify 가 그 틈에 요청을 끼워 넣는다). 게임에서는 쓰지 않는다.</summary>
        internal Action BeforePrefetchMarkForTest { get; set; }

        /// <summary>시험용: 일꾼이 작업을 다 만들었다고 본 뒤, 줄에서 지우기 전에 부른다 (Verify 가 그 틈에 같은 상황의 다시 만들기를 끼워 넣는다). 게임에서는 null.</summary>
        internal Action<ReactionRequest> AfterPrefetchJobForTest { get; set; }

        /// <summary>시험용: 줄에서 빠진 처음 이름 짓기 작업의 대사를 지우기로 확인한 뒤, 지우기 전에 부른다 (gate 안 — Verify 가 그 틈에 다시 넣기를 끼워 본다). 게임에서는 null.</summary>
        internal Action<ReactionRequest> BeforeFirstNamingCleanupForTest { get; set; }

        /// <summary>시험용: 일꾼이 다음 작업을 고른 뒤 부른다 — 고른 작업의 견본·비켜 둘 시간(ms, 0 이면 바로 만든다)·그때 줄의 작업 수. Verify 가 스케줄러의 결정을 시간이 아니라 이 지점에서 본다. 게임에서는 null.</summary>
        internal Action<ReactionRequest, int, int> AfterNextJobForTest { get; set; }

        /// <summary>시험용: 줄에 넣기(EnqueuePrefetch)가 잠금에 닿을 때 부른다 — 그때 잠금이 비어 있었는지(true). Verify 가 정리가 잠금을 쥔 동안 넣기가 기다리는지 본다. 게임에서는 null.</summary>
        internal Action<bool> EnqueueGateProbeForTest { get; set; }

        /// <summary>시험용: 모델이 시스템 메시지를 읽어 둔 도깨비 (모르면 null).</summary>
        internal int? ModelRelicForTest
        {
            get
            {
                lock (gate)
                {
                    return modelRelicKnown ? modelRelicId : (int?)null;
                }
            }
        }

        // 모델이 이 도깨비의 시스템 메시지를 읽는다 (미리 읽기·모델을 쓰는 요청·미리 만들기가 모델을 부르기 직전)
        private void MarkModelRelic(int relicId)
        {
            lock (gate)
            {
                modelRelicId = relicId;
                modelRelicKnown = true;
            }
        }

        // ---------- 미리 만들기 ----------

        /// <summary>
        /// 이 상황의 대사를 count 개 미리 만들어 보관함(Cache)에 둔다 — 백그라운드로, 기다리지 않는다. 요청이 오면 바로 꺼내 쓰므로 기기가 느려도 응답이 바로 뜬다.
        /// template 은 요청과 같은 모양이어야 한다 (NpcContextBuilder.PrefetchRequests 가 만든다: 탭 인사·안부·관리 감사·손님 관람).
        /// 한가할 때(진행 중인 요청·미리 읽기가 없고, 마지막 것이 끝난 지 PrefetchIdleDelay 가 지났을 때)만 새로 만들기 시작하고, 모델을 쓰는 요청이나 미리 읽기가 오면
        /// 멈췄다가 다시 한가해지면 이어 만든다. 만든 대사는 서로, 그리고 이미 띄운 최근 대사와
        /// 90% 이상 겹치지 않아야 하고, 보관한 대사끼리는 뼈대도 80% 이상 겹치지 않아야 보관한다(NpcLineCache.TooClose). SLM 을 쓰지 않거나 이야기·끌려갈 때처럼 모델을 안 쓰는 요청이면 아무것도 하지 않는다.
        /// </summary>
        public void Prefetch(ReactionRequest template, int count)
        {
            EnqueuePrefetch(template, count, false, false);
        }

        /// <summary>
        /// 서버 값(시간대·닉네임·방문 횟수)을 <b>기다리지 않고</b> 대사를 미리 만든다. template 의 값(시간대 사실·호칭·방문 횟수)은 견본일 뿐이고, 만든 대사에서 그 값에 달린 말을
        /// 칸(<c>{시간대}</c>·<c>{호칭}</c>·<c>{횟수}</c>, NpcLineSlots)으로 남겨 보관한다. 서버 값이 온 뒤의 요청(RequestAsync)은 같은 상황이면 이 대사를 꺼내 칸에 실제 값을
        /// 넣어 모델 없이 바로 완성한다 — 시간대가 바뀌거나 닉네임·방문 횟수가 달라도 같은 대사를 쓸 수 있다. 칸으로 만들 수 없는 대사(며칠 전·"아침 일찍")는 보관하지 않고 다시 만든다.
        /// 견본을 만드는 것은 NpcContextBuilder.PrefetchTemplates 가 한다.
        /// </summary>
        public void PrefetchTemplate(ReactionRequest template, int count)
        {
            EnqueuePrefetch(template, count, true, false);
        }

        /// <summary>
        /// PrefetchTemplate 과 같되, 그 상황을 PrefetchTarget 만큼(안부 8 · 탭 인사 5 · 손님 4 · 관리 감사 2 · 이름 짓기 2 — 2026-12-10, 그 전에는 모두 Cache.MaxPerKey) 채운다 —
        /// 로딩 화면에서 부른다. 뒤에서 만드는 순서는 상황마다 하나씩 먼저다 (모든 상황에 1개 → 2개 → …, NextJob) — 로딩이 짧아도 빈 상황이 적게.
        /// 로딩 화면이 기다리는 것은 WaitForPrefetchAsync.
        /// </summary>
        public void PrefetchTemplate(ReactionRequest template)
        {
            EnqueuePrefetch(template, TargetOf(template), true, false);
        }

        // 다음 빗나감 차례 (PrefetchJob.UrgentSeq). gate 안에서 읽고 쓴다
        private long urgentCounter;

        /// <summary>
        /// 로딩 화면이 미리 만들기를 기다리는 최대 시간 (WaitForPrefetchAsync 의 기본). 기본 30초 (2026-12-08). 모델을 올리는 시간도 여기에 들어간다 —
        /// 넘으면 기다리지 않고 넘어가고, 남은 상황은 뒤에서 계속 만든다(그동안 빈 상황은 기본 대사).
        /// </summary>
        public TimeSpan PrefetchWaitLimit { get; set; }

        // 로딩 화면이 진행률을 다시 보는 간격. 견본 수십 개의 대사를 세므로 너무 자주 보지 않는다
        private const int PrefetchWaitPollMs = 500;

        /// <summary>
        /// 그 요청들(보통 NpcContextBuilder.PrefetchTemplates 가 만들어 PrefetchTemplate 에 넘긴 견본)의 상황 가운데 대사가 1개 이상 찬 수. 기다리지 않고 지금 것을 센다.
        /// 칸 있는 대사와 서버 값까지 같은 대사를 모두 센다 — 요청 때 꺼낼 수 있는 것만(최근 띄운 대사와 겹치지 않는 것).
        /// </summary>
        public NpcPrefetchProgress PrefetchProgressOf(IEnumerable<ReactionRequest> templates)
        {
            List<string> unfilledKeys;
            return ProgressOf(templates, out unfilledKeys);
        }

        // unfilledKeys: 아직 빈 상황의 열쇠 (칸 있는 대사 열쇠·서버 값까지 같은 열쇠 둘 다) — 그 상황의 작업이 줄에 남았는지 본다
        private NpcPrefetchProgress ProgressOf(IEnumerable<ReactionRequest> templates, out List<string> unfilledKeys)
        {
            unfilledKeys = new List<string>();
            var progress = new NpcPrefetchProgress();
            if (templates == null)
            {
                return progress;
            }
            // 상황(칸 있는 대사 열쇠)마다 넘겨받은 변형(서버 값까지 같은 열쇠 — 아침 탭·저녁 탭)을 모은다. 상황은 그 변형이 <b>모두</b> 꺼내 쓸 수 있을 때 찬 것이다 —
            // 예전에는 상황마다 처음 온 변형 하나만 보아, 아침 것만 찼는데 저녁 요청이 빗나가도 '다 참'이었고 넘긴 차례에 따라 결과가 달랐다 (Copilot 리뷰)
            var order = new List<string>();
            var requested = new Dictionary<string, List<ReactionRequest>>();
            var list = new List<ReactionRequest>(templates);
            Predicate<ReactionRequest> counted = t => t != null && t.Candidates != null && t.Candidates.Count > 0 && !NpcActions.SkipsModel(t.Candidates);
            // 이름 짓기 견본(2026-12-10 부터 로딩의 PrefetchTemplates 에 든다)은 다른 상황과 함께 넘어오면 세지 않는다 — 로딩 화면이 끝난 바로 뒤에 쓰는 상황이 아니고
            // 차례도 안부 묻기 뒤라(FillTier) 기다리면 로딩만 늘 끝까지(PrefetchWaitLimit) 간다. 이름 짓기 견본만 넘기면(이름 짓기 화면·시험) 그것을 센다
            // '다른 상황'은 세는 상황(모델로 만드는 것)만 본다 — 이야기 요청 하나와 함께 넘긴 이름 짓기를 빼면 셀 것이 없어 바로 '다 참'이 된다
            // 배치 안 된 도깨비의 손님 관람(모델이 놀 때만 만든다, SetDisplayedRelics)도 다른 상황과 함께 넘어오면 세지 않는다 — 로딩 화면은 그것을 기다리지 않는다
            Predicate<ReactionRequest> idleOnly;
            lock (gate)
            {
                HashSet<int> shown = displayedRelics != null ? new HashSet<int>(displayedRelics) : null;
                idleOnly = t => t.Input == NpcInputs.Visit && shown != null && !shown.Contains(t.RelicId);
            }
            bool skipIdle = list.Exists(t => counted(t) && !idleOnly(t)) && list.Exists(t => counted(t) && idleOnly(t));
            // 이름 짓기를 뺄지는 손님 관람을 뺀 뒤 남는 상황으로 본다 — 이름 짓기와 배치 안 된 손님 관람만 넘기면 서로를 빼 셀 것이 없어(0/0)
            // 로딩이 바로 '다 참'이 됐다 (CodeRabbit 리뷰). 그때는 이름 짓기를 센다(놀 때만 만드는 손님 관람보다 먼저 만든다)
            bool skipNaming = list.Exists(t => counted(t) && !NpcNaming.IsNaming(t) && !(skipIdle && idleOnly(t)))
                    && list.Exists(t => counted(t) && NpcNaming.IsNaming(t));
            foreach (ReactionRequest t in list)
            {
                if (!counted(t))
                {
                    continue; // 모델로 만들지 않는 상황 — 미리 만들기도 하지 않는다 (EnqueuePrefetch)
                }
                if ((skipNaming && NpcNaming.IsNaming(t)) || (skipIdle && idleOnly(t)))
                {
                    continue;
                }
                // 손님 관람은 도깨비마다 한 상황 — 견본 셋(처음 온 친구·단골·오늘 다시 온 친구) 가운데 하나라도 꺼낼 수 있으면 찬 것이다 (FillTier 와 같은 셈)
                string templateKey = t.Input == NpcInputs.Visit ? GuestGroupPrefix + t.RelicId : NpcLineCache.TemplateKeyOf(t);
                if (!requested.ContainsKey(templateKey))
                {
                    requested[templateKey] = new List<ReactionRequest>();
                    order.Add(templateKey);
                }
                requested[templateKey].Add(t);
            }
            foreach (string templateKey in order)
            {
                progress.Total++;
                if (templateKey.StartsWith(GuestGroupPrefix, StringComparison.Ordinal))
                {
                    if (requested[templateKey].Exists(CanServe))
                    {
                        progress.Ready++;
                    }
                    else
                    {
                        foreach (ReactionRequest t in requested[templateKey])
                        {
                            unfilledKeys.Add(NpcLineCache.TemplateKeyOf(t));
                            unfilledKeys.Add(NpcLineCache.KeyOf(t));
                        }
                    }
                    continue;
                }
                bool ready = true;
                // 넘겨받은 요청마다 그 요청 그대로 본다 — 같은 요청(모든 값 ValueOf 가 같음)은 한 번. 최근 대사만 다른 요청도 따로 본다(꺼낼 대사가 그 요청의 최근 대사와 겹치면
                // 빗나가는데 '다 참'이던 것, CodeRabbit 리뷰). 세기는 지우지 않아(CanServe) 차례가 답을 바꾸지 않는다. 미리 만들기 작업은 같은 꼴을 최근 대사를 합쳐 묶어
                // (MergeVariants) 더 엄하게 보므로, 작업이 다 찼으면 여기 요청들도 다 찼다 — 일꾼이 다 찼다고 지웠는데 여기서 비어 '줄에 없음'이 되는 일은 없다
                var seenValues = new HashSet<string>();
                foreach (ReactionRequest t in requested[templateKey])
                {
                    if (!seenValues.Add(NpcLineCache.ValueOf(t)))
                    {
                        continue;
                    }
                    if (!CanServe(t))
                    {
                        ready = false;
                        unfilledKeys.Add(NpcLineCache.KeyOf(t));
                    }
                }
                if (ready)
                {
                    progress.Ready++;
                }
                else
                {
                    unfilledKeys.Add(templateKey);
                }
            }
            return progress;
        }

        // ProgressOf 의 손님 관람 묶음 열쇠 앞머리 (보관함 열쇠와 겹치지 않는다)
        private const string GuestGroupPrefix = "guest-group|";

        // 그 요청이 지금 오면 보관함에서 바로 꺼내 쓰는지 (ServePrefetched 와 같은 차례·같은 판정 — 꺼내지는 않는다).
        // 세기가 지우는 것은 어느 요청에도 못 쓰는 대사뿐이라(NpcLineCache.Verdict) 변형을 차례로 세어도 앞 변형의 답이 바뀌지 않는다
        private bool CanServe(ReactionRequest t)
        {
            return UsableCount(t, false, 1) > 0 || UsableCount(t, true, 1) > 0;
        }

        /// <summary>
        /// 로딩 화면에서 부른다: 그 요청들의 상황마다 대사가 1개 이상 찰 때까지, 많아야 PrefetchWaitLimit(기본 30초) 기다린다. 예외를 던지지 않는다.
        /// 먼저 PrefetchTemplate 으로 같은 요청들을 줄에 넣는다 — 뒤에서 만드는 순서가 상황마다 하나씩 먼저라 기다리는 동안 빈 상황이 고르게 준다.
        /// 끝난 까닭은 결과의 Stop (AllReady·TimedOut·NothingQueued·SlmOff·Stalled·Cancelled). 다 차지 않고 끝나도 남은 상황은 뒤에서 계속 만든다.
        /// </summary>
        public Task<NpcPrefetchProgress> WaitForPrefetchAsync(IEnumerable<ReactionRequest> templates, CancellationToken ct = default(CancellationToken))
        {
            return WaitForPrefetchAsync(templates, PrefetchWaitLimit, ct, null);
        }

        /// <summary>
        /// 위와 같되 기다리는 최대 시간(max)을 정하고, 찬 상황 수가 바뀔 때마다(처음 한 번 포함) progress 에 알린다 — 로딩 막대.
        /// Unity 에서는 메인 스레드에서 만든 <c>new Progress&lt;NpcPrefetchProgress&gt;(p =&gt; bar.value = p.Fraction)</c> 을 넘긴다.
        /// </summary>
        public async Task<NpcPrefetchProgress> WaitForPrefetchAsync(IEnumerable<ReactionRequest> templates, TimeSpan max, CancellationToken ct, IProgress<NpcPrefetchProgress> progress)
        {
            var list = templates != null ? new List<ReactionRequest>(templates) : new List<ReactionRequest>();
            Stopwatch waited = Stopwatch.StartNew();
            int reported = -1;
            while (true)
            {
                List<string> unfilledKeys;
                NpcPrefetchProgress now = ProgressOf(list, out unfilledKeys);
                now.Waited = waited.Elapsed;
                if (progress != null && now.Ready != reported)
                {
                    reported = now.Ready;
                    try
                    {
                        progress.Report(now);
                    }
                    catch (Exception)
                    {
                        // 막대를 그리지 못해도 기다리기는 이어 간다
                    }
                }
                NpcPrefetchStop stop = PrefetchWaitStop(now, unfilledKeys, waited.Elapsed, max, ct);
                if (stop != NpcPrefetchStop.None)
                {
                    if (stop != NpcPrefetchStop.AllReady)
                    {
                        // 센 뒤 끝을 보기 전에 마지막 작업이 다 채우고 줄에서 빠졌을 수 있다 (그러면 NothingQueued 로 보인다) — 한 번 더 센다
                        now = ProgressOf(list, out unfilledKeys);
                        if (now.AllReady)
                        {
                            stop = NpcPrefetchStop.AllReady;
                        }
                    }
                    return new NpcPrefetchProgress { Total = now.Total, Ready = now.Ready, Waited = waited.Elapsed, Stop = stop };
                }
                TimeSpan left = max - waited.Elapsed;
                int delay = (int)Math.Max(1, Math.Min(PrefetchWaitPollMs, left.TotalMilliseconds));
                try
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // 다음 바퀴에서 Cancelled 로 끝낸다
                }
            }
        }

        // 기다리기를 끝낼 까닭. 없으면 None
        private NpcPrefetchStop PrefetchWaitStop(NpcPrefetchProgress now, List<string> unfilledKeys, TimeSpan waited, TimeSpan max, CancellationToken ct)
        {
            if (now.AllReady)
            {
                return NpcPrefetchStop.AllReady;
            }
            if (ct.IsCancellationRequested)
            {
                return NpcPrefetchStop.Cancelled;
            }
            if (!SlmEnabled || slm == null)
            {
                return NpcPrefetchStop.SlmOff;
            }
            if (SlmStatus == NpcModelStatus.Stalled)
            {
                return NpcPrefetchStop.Stalled;
            }
            lock (gate)
            {
                bool queued = false;
                foreach (PrefetchJob job in prefetchJobs)
                {
                    if (unfilledKeys.Contains(job.Key))
                    {
                        queued = true;
                        break;
                    }
                }
                if (!queued)
                {
                    return NpcPrefetchStop.NothingQueued;
                }
            }
            return waited >= max ? NpcPrefetchStop.TimedOut : NpcPrefetchStop.None;
        }

        private void EnqueuePrefetch(ReactionRequest template, int count, bool isTemplate, bool urgent)
        {
            if (template == null || count <= 0 || !SlmEnabled || slm == null || template.Candidates == null || template.Candidates.Count == 0
                    || NpcActions.SkipsModel(template.Candidates))
            {
                return;
            }
            Action<bool> probe = EnqueueGateProbeForTest;
            if (probe != null)
            {
                // 시험용: 넣기가 잠금에 닿은 때 그 잠금이 비어 있었는지 알린다 (Verify 가 다른 일이 잠금을 쥔 동안인지 본다). 게임에서는 null
                bool free = Monitor.TryEnter(gate);
                if (free)
                {
                    Monitor.Exit(gate);
                }
                probe(free);
            }
            lock (gate)
            {
                if (closed)
                {
                    return; // CloseStore 뒤에는 미리 만들기·다시 만들기를 받지 않는다
                }
                // 같은 상황이 이미 줄에 있으면 더하지 않는다
                string key = isTemplate ? NpcLineCache.TemplateKeyOf(template) : NpcLineCache.KeyOf(template);
                if (isTemplate && template.Input == NpcInputs.Visit)
                {
                    List<ReactionRequest> samples;
                    if (!guestSeen.TryGetValue(template.RelicId, out samples))
                    {
                        samples = new List<ReactionRequest>();
                        guestSeen[template.RelicId] = samples;
                    }
                    if (!samples.Exists(s => NpcLineCache.TemplateKeyOf(s) == key))
                    {
                        samples.Add(template);
                    }
                }
                foreach (PrefetchJob queued in prefetchJobs)
                {
                    if (queued.IsTemplate == isTemplate && queued.Key == key)
                    {
                        if (urgent)
                        {
                            queued.UrgentSeq = ++urgentCounter;
                        }
                        // 합쳐도 상황마다 둘 수 있는 수(MaxPerKey)를 넘지 않는다 — 넘기면 다 찬 뒤에도 넣지 못하는 생성을 실패가 쌓일 때까지 거듭한다
                        queued.Count = Math.Max(queued.Count, Math.Min(count, CountCapOf(template)));
                        // 일꾼이 이 작업을 다 만들었다고 보고 지우려는 참일 수 있다 — 표시해 두면 지우지 않고 다시 본다 (Copilot 리뷰: 꺼내 간 만큼의 다시 만들기가 사라졌다).
                        // 실패가 쌓여 그만두려던 작업이면 새로 줄에 넣은 것처럼 실패를 다시 센다 (지워진 뒤 새로 넣었을 때와 같게)
                        queued.Refreshed = true;
                        if (queued.Failures >= MaxPrefetchFailures)
                        {
                            queued.Failures = 0;
                        }
                        AddVariant(queued, template); // 넘겨받은 요청은 모두 남긴다 — 일꾼은 모자란 변형마다 채운다
                        return;
                    }
                }
                prefetchJobs.Add(new PrefetchJob
                {
                    IsTemplate = isTemplate, Template = template, Variants = new List<ReactionRequest> { template }, Key = key,
                    Count = Math.Min(count, CountCapOf(template)), NextVariation = template.Variation, UrgentSeq = urgent ? ++urgentCounter : 0
                });
                if (!prefetchRunning)
                {
                    prefetchRunning = true;
                    // 일꾼은 스레드 풀에서 시작한다 — 바로 부르면 첫 await 까지(작업 고르기·보관 대사 세기·생성 시작, 생성기가 바로 답하면 대사 넣기·처음 이름 짓기 정리까지)
                    // 넣은 쪽 스레드(게임의 메인 스레드일 수 있다)에서 이 gate 를 쥔 채 돌아, 그동안 다른 스레드의 요청·넣기가 막혔고 정리의 잠금 범위도 겉의 잠금에 가려졌다 (CodeRabbit 리뷰)
                    prefetchWorker = Task.Run(() => RunPrefetchWorker());
                }
            }
        }

        // gate 안에서 부른다. 작업에 변형 하나를 더한다 — 같은 꼴(NpcLineCache.ShapeOf)이 이미 있으면 최근 대사를 합친다(MergeVariants)
        private static void AddVariant(PrefetchJob job, ReactionRequest request)
        {
            string shape = NpcLineCache.ShapeOf(request);
            for (int i = 0; i < job.Variants.Count; i++)
            {
                if (NpcLineCache.ShapeOf(job.Variants[i]) == shape)
                {
                    job.Variants[i] = MergedVariant(job.Variants[i], request);
                    job.Template = job.Variants[0];
                    return;
                }
            }
            job.Variants.Add(request);
        }

        /// <summary>
        /// 넘겨받은 요청들을 꼴(NpcLineCache.ShapeOf)마다 하나로 묶는다 — 같은 꼴은 최근 대사를 합친 사본 하나 (작업의 변형, AddVariant).
        /// 합친 최근 대사로 쓸 수 있는 대사는 묶인 요청 어느 쪽으로도 쓸 수 있어, 작업이 다 찼으면 진행률(요청마다 그대로 봄)도 다 찼다 — 일꾼과 로딩 화면이 어긋나지 않는다.
        /// </summary>
        private static List<ReactionRequest> MergeVariants(IEnumerable<ReactionRequest> requests)
        {
            var merged = new List<ReactionRequest>();
            var shapes = new List<string>();
            foreach (ReactionRequest request in requests)
            {
                string shape = NpcLineCache.ShapeOf(request);
                int at = shapes.IndexOf(shape);
                if (at < 0)
                {
                    shapes.Add(shape);
                    merged.Add(request);
                }
                else
                {
                    merged[at] = MergedVariant(merged[at], request);
                }
            }
            return merged;
        }

        // 같은 꼴의 두 요청을 하나로: a 의 사본에 b 의 최근 대사를 더한다 (a 에 이미 다 있으면 a 그대로). 넘겨받은 요청은 바꾸지 않는다
        private static ReactionRequest MergedVariant(ReactionRequest a, ReactionRequest b)
        {
            var lines = a.RecentLines != null ? new List<string>(a.RecentLines) : new List<string>();
            bool added = false;
            foreach (string line in b.RecentLines ?? new List<string>())
            {
                if (!lines.Contains(line))
                {
                    lines.Add(line);
                    added = true;
                }
            }
            return added ? a.WithRecentLines(lines) : a;
        }

        // 작업의 변형들 (잠금 안에서 베낀다 — EnqueuePrefetch 가 더하는 동안 일꾼이 센다)
        private List<ReactionRequest> VariantsOf(PrefetchJob job)
        {
            lock (gate)
            {
                return new List<ReactionRequest>(job.Variants);
            }
        }

        /// <summary>줄에 있는 미리 만들기를 모두 버리고 진행 중인 것을 취소한다 (화면 종료·NPC 전환). 보관함의 대사는 그대로 둔다.</summary>
        public void CancelPrefetch()
        {
            lock (gate)
            {
                prefetchJobs.Clear();
            }
            CancelCurrentPrefetch();
        }

        private void CancelCurrentPrefetch()
        {
            CancellationTokenSource running;
            lock (gate)
            {
                running = prefetchCts;
                if (running != null)
                {
                    prefetchPreempted = true; // 요청·미리 읽기·화면 종료가 멈춘 것 — 시간 초과·검사 실패가 아니다
                }
            }
            if (running != null)
            {
                try
                {
                    running.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 이미 끝난 생성
                }
            }
        }

        private async Task RunPrefetchWorker()
        {
            try
            {
                while (true)
                {
                    // 기다리는 동안에도 다시 고른다 — 그 사이 플레이어가 다른 도깨비를 확대하면 그 도깨비의 작업이 먼저다 (NextJob).
                    // 고르기 전에 지금 만들 수 있는지부터 본다: 고르려면 작업마다 보관 대사를 세어야(지금 규칙으로 다시 검사) 하는데, 요청·미리 읽기가 도는 동안은
                    // 25ms 마다 깨어나 그 일을 되풀이하며 요청과 같은 잠금·CPU 를 썼다 (Copilot 리뷰). 어느 작업도 시작할 수 없으면(가장 짧은 비켜 둘 시간이 0 보다 큼) 세지 않고 기다린다
                    PrefetchJob job;
                    int hold;
                    lock (gate)
                    {
                        if (prefetchJobs.Count == 0)
                        {
                            prefetchRunning = false;
                            return;
                        }
                        hold = int.MaxValue;
                        foreach (PrefetchJob queued in prefetchJobs)
                        {
                            hold = Math.Min(hold, PlayerHoldMs(queued));
                        }
                    }
                    // 플레이어를 위해 모델을 비워 두는 중(요청·미리 읽기 중이거나 끝난 지 얼마 안 됨 — 다른 도깨비의 작업이면 더 오래)이거나 모델이 아직 안 올라왔으면 기다린다
                    // (SLM 이 없으면 SlmStatus 가 NotLoaded 라 아래에서 끝낸다)
                    NpcModelStatus status = SlmStatus;
                    if (hold == 0 && status == NpcModelStatus.Ready)
                    {
                        Dictionary<PrefetchJob, int> stocked = StockOf();
                        int queuedCount;
                        lock (gate)
                        {
                            job = NextJob(stocked);
                            if (job == null)
                            {
                                prefetchRunning = false;
                                return;
                            }
                            queuedCount = prefetchJobs.Count;
                        }
                        hold = PlayerHoldMs(job); // 고른 작업이 다른 도깨비로 넘어가 아직 비켜 둘 때
                        Action<ReactionRequest, int, int> picked = AfterNextJobForTest;
                        if (picked != null)
                        {
                            picked(job.Template, hold, queuedCount); // 시험용: 고른 작업·비켜 둘 시간·그때 줄의 작업 수. 게임에서는 null
                        }
                    }
                    else
                    {
                        job = null;
                    }
                    if (hold > 0 || status != NpcModelStatus.Ready)
                    {
                        if (!SlmEnabled || slm == null)
                        {
                            CancelPrefetch();
                            lock (gate)
                            {
                                prefetchRunning = false;
                            }
                            return;
                        }
                        // 간격은 위 조건에서 읽은 상태로 정한다 (몇 ms 의 차이라 따로 읽어도 결과가 틀어지지 않는다)
                        int poll = hold > 0 ? hold : (status == NpcModelStatus.Stalled ? StalledPollMs : NotReadyPollMs);
                        await Task.Delay(poll).ConfigureAwait(false);
                        continue;
                    }
                    lock (gate)
                    {
                        job.Refreshed = false; // 이번에 돌기 시작한 뒤에 합쳐진 것만 본다
                    }
                    bool finished = await RunPrefetchJob(job).ConfigureAwait(false);
                    Action<ReactionRequest> afterJob = AfterPrefetchJobForTest;
                    if (finished && afterJob != null)
                    {
                        afterJob(job.Template);
                    }
                    if (finished)
                    {
                        lock (gate)
                        {
                            // 다 만들었다고 본 뒤 지우기 전에 같은 상황이 합쳐졌으면(요청이 꺼내 가서 다시 만들기를 넣음) 지우지 않는다 — 다음 바퀴에 모자란 만큼 다시 만든다
                            if (job.Refreshed)
                            {
                                job.Refreshed = false;
                            }
                            else
                            {
                                prefetchJobs.Remove(job); // CancelPrefetch 가 이미 뺐으면 아무것도 하지 않는다
                            }
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 미리 만들기는 덤이다. 예외가 나도 요청 처리에는 영향이 없고, 다음 Prefetch 가 새로 시작한다
                lock (gate)
                {
                    prefetchRunning = false;
                }
            }
        }

        // 처음 이름 짓기 대사를 방금 넣은 작업이 그 사이 처음 이름 짓기를 마쳐 줄에서 빠졌고(RetireFirstNaming — CancelPrefetch 로 빠진 것은 아니다) 그 도깨비의 처음 이름 짓기가 줄에 없으면,
        // 방금 넣은 대사도 쓸 일이 없어 지운다. 줄에 다시 들어왔으면(되돌린 뒤 로딩) 그 작업의 대사이기도 해 지우지 않는다.
        // 확인과 지우기를 한 잠금(gate) 안에서 한다 — 나눠 하면 확인을 지난 뒤 다시 넣은 작업의 대사까지 지워, 그 작업이 쓸 수 있던 대사를 다시 만들었다 (CodeRabbit 리뷰).
        // 줄에 넣기(EnqueuePrefetch)도 gate 안이라, 다시 넣기는 확인 앞(대사를 남김)이나 지운 뒤(새로 만듦)에만 온다
        private void RemoveFirstNamingIfRetired(PrefetchJob job)
        {
            bool removed = false;
            lock (gate)
            {
                // 처음 이름 짓기를 마쳐 뺀 작업만 본다 — 화면 종료(CancelPrefetch)로 빠진 작업이면 이름을 아직 짓지 않았다. 그때 지우면 돌아와 쓸 대사까지 지웠다 (CodeRabbit 리뷰)
                if (job.Retired && !FirstNamingQueued(job.Template.RelicId))
                {
                    Action<ReactionRequest> between = BeforeFirstNamingCleanupForTest;
                    if (between != null)
                    {
                        between(job.Template);
                    }
                    removed = Cache.RemoveFirstNaming(job.Template.RelicId) > 0;
                }
            }
            if (removed)
            {
                SaveSoon();
            }
        }

        // 그 도깨비의 처음 이름 짓기 작업이 줄에 있는지
        private bool FirstNamingQueued(int relicId)
        {
            lock (gate)
            {
                return prefetchJobs.Exists(queued => queued.Template.RelicId == relicId && NpcNaming.IsFirstNaming(queued.Template));
            }
        }

        // CancelPrefetch 가 줄에서 뺀 작업인지 (화면 종료·NPC 전환). 빠진 작업은 이어 만들지 않는다
        private bool IsQueued(PrefetchJob job)
        {
            lock (gate)
            {
                foreach (PrefetchJob queued in prefetchJobs)
                {
                    if (queued == job)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        // 한 상황의 대사를 목표 수만큼 만든다. 플레이어 때문에 멈추면(요청·미리 읽기, 쉰 지 얼마 안 됨) false(나중에 이어 만든다), 다 만들었거나 포기했으면 true
        private async Task<bool> RunPrefetchJob(PrefetchJob job)
        {
            if (PrefetchJobDone(job))
            {
                return true;
            }
            // 대사 하나만 만들고 줄로 돌아간다 — 일꾼이 다음에 만들 상황을 다시 고른다 (NextJob: 모든 상황에 1개 → 2개 → …).
            // 예전에는 여기서 목표 수까지 거듭 만들어, 로딩이 짧으면 앞 상황만 차고 뒤 상황은 비었다 (2026-12-08)
            {
                if (!IsQueued(job))
                {
                    return true; // CancelPrefetch 로 줄에서 빠졌다 — 더 만들지 않는다
                }
                if (HoldingForPlayer(job))
                {
                    return false;
                }
                // 작업의 변형 가운데 쓸 대사가 가장 적은 것을 만든다 — 첫 변형만 만들면 다른 변형(긴 닉네임·다른 방문 횟수)은 끝내 채워지지 않았다 (Copilot 리뷰)
                List<ReactionRequest> variants = VariantsOf(job);
                ReactionRequest variant = MostLacking(variants, job.IsTemplate, Math.Max(1, job.Count));
                ReactionRequest request = CopyForPrefetch(job, variant);
                TaskCompletionSource<bool> done = null; // 이 생성이 모델에 들어갔으면 끝날 때 알린다 (같은 상황의 요청이 기다린다)
                using (var cts = new CancellationTokenSource())
                {
                    lock (gate)
                    {
                        prefetchCts = cts;
                        prefetchPreempted = false;
                    }
                    cts.CancelAfter(PrefetchTimeout);
                    if (HoldingForPlayer(job))
                    {
                        // 위에서 본 뒤 prefetchCts 를 걸기 전에 요청·미리 읽기가 왔다 (그쪽의 취소가 이 생성에 닿지 않았다)
                        lock (gate)
                        {
                            prefetchPreempted = true;
                        }
                        cts.Cancel();
                    }
                    else
                    {
                        Action beforeMark = BeforePrefetchMarkForTest;
                        if (beforeMark != null)
                        {
                            beforeMark(); // 시험용 (Verify 의 경합 시험이 여기서 요청을 끼워 넣는다). 게임에서는 null
                        }
                        lock (gate)
                        {
                            // 위의 확인(IsQueued)을 지난 뒤 이 작업이 줄에서 빠졌으면(처음 이름 짓기를 마침·CancelPrefetch) 모델에 넣지 않고 끝낸다 — 빼는 쪽은 아직 적지 않은
                            // 열쇠(prefetchKey)를 몰라 이 생성을 멈추지 못한다. 쓸 일 없는 생성이 뒤의 작업을 한 번(폰은 수십 초) 미뤘다 (CodeRabbit 리뷰)
                            if (!IsQueued(job))
                            {
                                prefetchCts = null;
                                prefetchPreempted = false;
                                return true;
                            }
                            // 위의 확인을 지나 정말 모델에 들어가는 생성만 같은 도깨비의 미리 읽기가 맡길 수 있다 (PrepareAsync).
                            // 확인 전에 세우면, 미리 읽기가 맡긴 뒤에 이 생성이 위의 확인에서 스스로 멈춰 둘 다 하지 않게 된다
                            prefetchRelicId = job.Template.RelicId;
                            prefetchGenerating = !prefetchPreempted;
                            // 이 생성이 그 도깨비의 시스템 메시지를 읽는다 — 이어지는 같은 도깨비 작업은 다시 읽지 않는다.
                            // 멈췄는지(prefetchPreempted)와 같은 잠금 안에서 본다: 위의 확인 뒤에 요청 B 가 이 생성을 멈추고 B 를 적었으면,
                            // 여기서 이 도깨비를 적으면 모델에 들어가지도 않은 A 가 B 를 덮어 B 에 전환 지연이 붙는다 (CodeRabbit 리뷰).
                            // 요청은 멈추기(CancelCurrentPrefetch)를 먼저 하고 자기 도깨비를 적으므로, 이 잠금이 먼저면 B 가 나중에 덮는다
                            if (!prefetchPreempted)
                            {
                                MarkModelRelic(job.Template.RelicId); // gate 는 다시 들어갈 수 있는 잠금이다
                                done = new TaskCompletionSource<bool>();
                                prefetchDone = done;
                                prefetchKey = job.Key;
                                prefetchJob = job;
                            }
                        }
                    }
                    try
                    {
                        ReactionResult result;
                        Stopwatch generating = Stopwatch.StartNew();
                        try
                        {
                            result = await slm.GenerateAsync(request, cts.Token).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            result = ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Slm);
                        }
                        bool preempted;
                        lock (gate)
                        {
                            prefetchCts = null;
                            prefetchGenerating = false;
                            preempted = prefetchPreempted;
                            prefetchPreempted = false;
                            // 모델이 답을 낸 생성(통과·검사 실패)만 잰다 — 그 자리 생성(RecordLiveAttempt)과 같은 기준. 모델에 닿지 않고 끝난 실패(페르소나 없는 도깨비의
                            // Unsupported·오류)는 0ms 남짓이라 남기면 느린 기기의 중앙값이 내려가 LiveTooSlow 가 풀렸다 ([12000×5] → [12000,12000,0,0,0], CodeRabbit 리뷰)
                            if (result.IsSuccess || result.FailReason == FailReason.InvalidOutput)
                            {
                                RecordPrefetchDuration(generating.ElapsedMilliseconds); // 끝까지 돈 생성만 (AdaptiveIdleDelay)
                                if (generating.ElapsedMilliseconds <= Millis(SlmTimeout))
                                {
                                    // 기기가 느린지 (LiveTooSlow): 그 자리 생성 시간 안에 끝난 것만 — 빠르다는 증거다. 느린 시간·시간 초과는 그 자리 생성의 증거가 아니라 넣지 않는다 (generationSamples)
                                    RecordGenerationLocked(generating.ElapsedMilliseconds);
                                }
                            }
                        }
                        if (result.FailReason == FailReason.Cancelled)
                        {
                            // CancelPrefetch 로 줄에서 빠졌으면 끝, 요청·미리 읽기가 멈췄으면(다시 이어 만든다) 나중에, 아니면 시간이 넘은 것이다.
                            // 멈춘 것은 지금 쉬는 중인지와 상관없이 실패로 세지 않는다 — 빨리 끝난 요청(미리 만든 대사로 답함)·미리 읽기 뒤에 쉬는 시간이 0 이면
                            // 여기 올 때 이미 한가해 시간 초과로 잘못 세어, 세 번이면 그 상황을 그만 만들었다
                            if (!IsQueued(job))
                            {
                                return true;
                            }
                            if (preempted || HoldingForPlayer(job))
                            {
                                return false;
                            }
                            job.Failures++;
                            return PrefetchJobDone(job);
                        }
                        int? maxLength = job.IsTemplate ? MaxLineLength(variant) : null;
                        if (!result.IsSuccess || !(job.IsTemplate ? maxLength.HasValue && Cache.AddTemplate(CacheVariants(variant, variants), result, maxLength.Value) : Cache.Add(variant, result, RecentFor(variant))))
                        {
                            // 검사에 걸렸거나 보관한 대사와 너무 가까움(NpcLineCache.TooClose: 90% 또는 뼈대 80%)·꽉 찬 칸에 넣을 자리 없음 → 다음 곁들일 거리·첫 낱말로 다시
                            job.Failures++;
                        }
                        else
                        {
                            // 하나 보관했다: 실패는 잇달아 난 것만 센다 — 예전에는 모두 더해, 상황마다 많이 만들수록(대사가 쌓일수록 겹침이 늘어)
                            // 몇 개 만들지 못하고 그 상황을 그만 만들었다. 빗나간 상황이라 먼저 만들던 것도 이제 차례대로 (NextJob)
                            lock (gate)
                            {
                                job.Failures = 0;
                                job.UrgentSeq = 0;
                            }
                            if (NpcNaming.IsFirstNaming(job.Template))
                            {
                                RemoveFirstNamingIfRetired(job);
                            }
                            if (job.IsTemplate)
                            {
                                SaveSoon();
                            }
                        }
                    }
                    finally
                    {
                        if (done != null)
                        {
                            lock (gate)
                            {
                                if (prefetchDone == done)
                                {
                                    prefetchDone = null;
                                    prefetchKey = null;
                                    prefetchJob = null;
                                }
                            }
                            // 잠금 밖에서, 기다리던 요청은 다른 스레드에서 잇게 한다 (이 일꾼이 요청의 일을 떠맡지 않게)
                            TaskCompletionSource<bool> finished = done;
                            ThreadPool.QueueUserWorkItem(state => finished.TrySetResult(true)); // 기다리지 않는 작업이라 Task.Run 대신 (CS4014 경고 없이)
                        }
                    }
                }
            }
            return PrefetchJobDone(job);
        }

        // 그 작업을 끝낼지: <b>모든 변형</b>이 쓸 수 있는 대사가 목표 수만큼 찼거나, 잇달아 MaxPrefetchFailures 번 실패했다.
        // 변형마다 그 요청이 쓸 수 있는 것만 센다: 칸을 채우면 길이를 넘는 대사(긴 닉네임)는 세지 않고, 최근 띄운 대사와 겹쳐 꺼낼 때 못 쓸 대사도 세지 않는다
        private bool PrefetchJobDone(PrefetchJob job)
        {
            return job.Failures >= MaxPrefetchFailures || UsableCount(job) >= job.Count;
        }

        /// <summary>같은 상황을 뒤에서 만들던 것을 기다렸을 때 그 끝: 꺼내 쓴 응답(또는 화면이 바뀌어 버린 응답), 아니면 기다리다 시간이 넘어 쓸 기본 대사 메모.</summary>
        private sealed class SameSituationOutcome
        {
            public NpcResponse Response;
            public string FallbackNote;
        }

        /// <summary>같은 상황을 뒤에서 만들다 기다리다 시간이 넘어 기본 대사로 답했을 때 메모의 앞부분 (기기 시험이 사유를 센다).</summary>
        public const string SameSituationTimeoutNote = "같은 상황을 뒤에서 만드는 중 — 기다리다 시간 초과";

        /// <summary>
        /// 보관함이 비어 모델을 써야 하는 요청이, 같은 상황(보관함 열쇠)의 대사를 뒤에서 만들고 있으면 멈추지 않고 그것이 끝나기를 기다린다 (SameSituationPrefetch).
        /// 끝나 보관함에서 꺼냈으면 그 응답, 기다리다 SlmTimeout 이 넘었으면 기본 대사 메모를 돌려준다 — 이때 새로 만들지 않는다: 만들던 것이 먼저 시작해
        /// 새로 만들어도 그보다 늦게 끝나고, 만들던 것은 멈추지 않아 다음 요청이 꺼내 쓴다. 뒤에서 만드는 것이 없거나, 다른 상황이거나, 끝났는데 쓸 대사가 없으면
        /// (검사에 걸림·최근 대사와 겹침) null — 예전처럼 만들던 것을 멈추고 그 자리에서 만든다.
        /// </summary>
        // 이 요청을 모델로 만들 수 있는지 (SlmReactionGenerator.CanGenerate). 다른 생성기는 알 수 없어 만들 수 있다고 본다.
        // "음..."을 띄울지만 정하는 미리 보기라, 여기서 난 예외(백엔드의 IsLoaded 가 던짐 등)는 가두고 띄우지 않는다 — 생성 자체의 실패는 RunSlm 이 예전처럼
        // 기본 대사로 받는다 (RequestAsync 는 예외를 던지지 않는다, CodeRabbit 리뷰)
        private bool CanGenerate(ReactionRequest request)
        {
            SlmReactionGenerator generator = slm as SlmReactionGenerator;
            if (generator == null)
            {
                return true;
            }
            try
            {
                return generator.CanGenerate(request);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private async Task<SameSituationOutcome> WaitForSameSituation(ReactionRequest request, Session session, ThinkingNotice notice)
        {
            Task<bool> building = UsePrefetched ? SameSituationPrefetch(request) : null;
            if (building == null)
            {
                NpcResponse ready = UsePrefetched ? ServePrefetched(request) : null;
                return ready != null ? new SameSituationOutcome {Response = ready} : null;
            }
            notice.Show(session.Token); // 뒤에서 만드는 것을 기다린다 — 기다리는 동안 "음..."
            Task first;
            using (var waitCts = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
            {
                first = await Task.WhenAny(building, Task.Delay(SlmTimeout, waitCts.Token)).ConfigureAwait(false);
                waitCts.Cancel();
            }
            if (session.Token.IsCancellationRequested)
            {
                return new SameSituationOutcome { Response = NpcResponse.Discard(null, session.CancelNote()) };
            }
            if (first != building)
            {
                return new SameSituationOutcome { FallbackNote = SameSituationTimeoutNote + "(" + (int)SlmTimeout.TotalMilliseconds + "ms) → 기본 대사" };
            }
            NpcResponse built = ServePrefetched(request, PrefetchWaitedNote);
            return built != null ? new SameSituationOutcome { Response = built } : null;
        }

        /// <summary>
        /// 이 요청과 같은 상황(보관함 열쇠)의 대사를 뒤에서 만들고 있으면, 그 생성이 끝나 보관함에 넣었을 때 끝나는 작업. 아니면 null.
        /// <para>2026-11-27 ver9 기기 시험(장면 사이 10초): 그 자리에서 만든 인사 10건 중 7건이 같은 도깨비의 대사를 뒤에서 만드는 중에 왔다. 요청은 그 생성을 멈추고
        /// 같은 대사를 처음부터 다시 만들었고(약 10초), 다시 만들기는 다음 요청에 또 멈춰 끝나지 못해 회차마다 보관함이 비었다. 같은 상황이면 멈추지 말고 남은 시간만 기다린다.</para>
        /// </summary>
        private Task<bool> SameSituationPrefetch(ReactionRequest request)
        {
            string templateKey = NpcLineCache.TemplateKeyOf(request);
            string key = NpcLineCache.KeyOf(request);
            lock (gate)
            {
                // prefetchGenerating 이 아니라 신호로 본다 — 생성이 끝나 보관함에 넣기 전(prefetchGenerating 은 이미 false)에 온 요청도 기다려 꺼내 쓴다.
                // 신호는 모델에 들어간 생성에만 세우고, 보관함에 넣은 뒤(finally)에 거둔다. 다른 요청·미리 읽기가 멈춘 생성(prefetchPreempted)은 기다리지 않는다
                if (prefetchPreempted || prefetchDone == null || prefetchKey == null)
                {
                    return null;
                }
                return prefetchKey == templateKey || prefetchKey == key ? prefetchDone.Task : null;
            }
        }

        // 한 상황에서 검사에 걸리거나 겹쳐 버린 생성이 <b>잇달아</b> 이만큼 되면 그 작업은 그만둔다 (다음에 그 상황을 쓰면 다시 줄에 들어간다). 하나 보관하면 다시 센다
        private const int MaxPrefetchFailures = 3;

        // 그 작업의 상황에 지금 쓸 수 있는 보관 대사 수 — 변형마다 세어 가장 적은 것 (작업은 모든 변형이 차야 끝난다).
        // 목표 수(job.Count)까지만 센다 — 끝났는지·차례만 알면 된다 (남은 대사를 다시 검사하지 않는다)
        private int UsableCount(PrefetchJob job)
        {
            int limit = Math.Max(1, job.Count);
            int least = int.MaxValue;
            foreach (ReactionRequest variant in VariantsOf(job))
            {
                least = Math.Min(least, UsableCount(variant, job.IsTemplate, limit));
            }
            return least == int.MaxValue ? 0 : least;
        }

        // 변형 가운데 쓸 수 있는 대사가 가장 적은 것 (같으면 앞의 것 — 첫 요청부터 채운다)
        private ReactionRequest MostLacking(List<ReactionRequest> variants, bool isTemplate, int limit)
        {
            ReactionRequest lacking = variants[0];
            int least = int.MaxValue;
            foreach (ReactionRequest variant in variants)
            {
                int usable = UsableCount(variant, isTemplate, limit);
                if (usable < least)
                {
                    least = usable;
                    lacking = variant;
                }
            }
            return lacking;
        }

        // 보관함에 넣을 때 넘길 변형들 — 만든 변형이 첫째(칸은 그 값으로 만든다), 변형마다 꺼낼 때 견줄 최근 대사(RecentFor)와 함께
        private List<NpcLineCache.Variant> CacheVariants(ReactionRequest maker, List<ReactionRequest> variants)
        {
            var list = new List<NpcLineCache.Variant> { new NpcLineCache.Variant(maker, RecentFor(maker)) };
            foreach (ReactionRequest variant in variants)
            {
                if (!ReferenceEquals(variant, maker))
                {
                    list.Add(new NpcLineCache.Variant(variant, RecentFor(variant)));
                }
            }
            return list;
        }

        // 그 요청이 꺼낼 때 견줄 최근 대사: 요청이 가져온 것 + 이 시나리오에서 최근 띄운 것 (세기·넣기·꺼내기가 같은 것을 본다)
        private List<string> RecentFor(ReactionRequest t)
        {
            var recent = new List<string>();
            if (t.RecentLines != null)
            {
                recent.AddRange(t.RecentLines);
            }
            foreach (string line in RecentLinesOf(t.RelicId, t.Input))
            {
                if (!recent.Contains(line))
                {
                    recent.Add(line);
                }
            }
            return recent;
        }

        // 그 요청(견본)의 상황에 지금 쓸 수 있는 보관 대사 수 — 칸 있는 대사(isTemplate) 또는 서버 값까지 같은 대사. 꺼내기와 같은 판정이다 (NpcLineCache.Judge).
        // limit 개를 세면 더 보지 않는다. 세기는 어느 요청에도 못 쓰는 대사만 지운다 — 다른 변형·다른 요청의 답을 바꾸지 않는다
        private int UsableCount(ReactionRequest t, bool isTemplate, int limit)
        {
            List<string> recent = RecentFor(t);
            if (!isTemplate)
            {
                return Cache.Count(t, recent, limit);   // 30분짜리 보관함이라 파일에 남기지 않는다
            }
            int before = Cache.TemplateCount(t);
            int? maxLength = MaxLineLength(t);
            int usable = maxLength.HasValue ? Cache.UsableTemplateCount(t, maxLength.Value, recent, limit) : 0;
            if (Cache.TemplateCount(t) < before)
            {
                SaveSoon(); // 버린 대사가 파일에 남아 다음에 켤 때 다시 읽혀 칸을 차지하지 않게
            }
            return usable;
        }

        // 미리 만들 요청: 템플릿을 베끼고 곁들일 거리 번호를 바꾼다. 이미 보관한 대사와 그 시나리오의 최근 대사를 RecentLines 로 넣어
        // 출력 검사가 90% 이상 겹치는 대사를 거르게 한다 (프롬프트에는 싣지 않는다)
        private ReactionRequest CopyForPrefetch(PrefetchJob job, ReactionRequest t)
        {
            var copy = new ReactionRequest
            {
                RequestId = NewId(),
                InteractionId = t.InteractionId,
                RelicId = t.RelicId,
                Mode = t.Mode,
                Input = t.Input,
                Situation = t.Situation,
                Candidates = t.Candidates,
                Facts = t.Facts,
                Memory = t.Memory,
                ContentVersion = t.ContentVersion,
                Variation = job.NextVariation++,
                Nickname = t.Nickname,
                Intimacy = t.Intimacy,
                RecentLines = RecentFor(t),
                Background = true   // 백엔드가 플레이어의 일을 먼저 모델에 넣고, 이 생성은 나눠 읽다가 비켜 준다
            };
            copy.RecentLines.AddRange(job.IsTemplate ? Cache.TemplateLinesFor(t) : Cache.LinesFor(t));
            PickFreshStarter(copy, copy.RecentLines);
            return copy;
        }

        /// <summary>
        /// 요청의 곁들일 거리 번호(Variation)를, 첫 낱말이 피할 대사(최근 띄운 대사·보관한 대사)의 첫머리와 겹치지 않고 이 시나리오에서 최근에 준 첫 낱말과도
        /// 다른 번호로 옮긴다. 다 겹치면 덜 겹치는 것(최근에 준 첫 낱말만 같은 것)을, 그것도 없으면 처음 번호를 쓴다. 고른 첫 낱말은 이 시나리오의 최근 첫 낱말로 적는다.
        /// <para>작은 모델은 첫 낱말이 같으면 뒤도 거의 같게 쓴다. 게임은 같은 시나리오의 요청마다 번호를 1씩 늘리지만, 앱을 다시 켜면 그날의 같은 번호부터 다시 세고
        /// 다시 만들기(번호 + 1)와도 겹쳐, 이미 띄운 대사의 첫 낱말을 다시 받아 같은 대사를 냈다 — 2026-11-23 기기 시험에서 SLM 실패의 대부분(21·26건)이 '반복'이었다.</para>
        /// </summary>
        private void PickFreshStarter(ReactionRequest request, List<string> avoidLines)
        {
            if (request == null || PromptAssembler.Starter(request) == null)
            {
                return; // 첫 낱말을 쓰지 않는 요청 (지난 대화 꺼내기 등)
            }
            string key = ScenarioKey(request.RelicId, request.Input);
            List<string> tried;
            lock (gate)
            {
                tried = triedStarters.TryGetValue(key, out tried) ? new List<string>(tried) : new List<string>();
            }
            // 흐려진 안부 대사는 코드가 붙인 앞 문장("몸이 흐려졌어.")으로 시작한다 — 그 문장을 떼고 부탁의 말머리('살살')를 견준다 (CodeRabbit 리뷰).
            // 그렇지 않으면 그 첫 낱말이 최근 3번(triedStarters)에서 빠지는 순간, 최근 대사에 남아 있는데도 다시 고른다.
            // 출력 검사가 앞 문장까지 포함한 전체 대사로 반복을 보므로(PromptAssembler.SimilarLine), 그 번호에서 붙을 앞 문장과 같은 앞 문장 뒤에 쓴 첫 낱말만 피한다 —
            // 앞 문장은 번호를 4로 나눈 나머지, 첫 낱말은 5로 나눈 나머지로 정해져 20번이면 모든 짝을 본다 (2026-11-24)
            bool askPrefix = NpcLineChecks.NeedsAsk(request);
            int search = askPrefix ? AskStarterSearch : StarterSearch;
            bool atRandom = PromptAssembler.PicksStarterAtRandom(request);
            int start = request.Variation;
            int best = start;
            int bestScore = int.MaxValue;
            string bestStarter = null;
            var ties = new List<int>();           // 무작위로 고르는 요청: 가장 덜 겹치는 첫 낱말마다 그 첫 번호
            var tieStarters = new List<string>();
            var distinct = new List<string>();
            for (int k = 0; k < search; k++)
            {
                int variation = unchecked(start + k);
                string starter = PromptAssembler.StarterAt(request, variation);
                if (starter == null)
                {
                    break;
                }
                if (!distinct.Contains(starter))
                {
                    distinct.Add(starter);
                }
                string prefixShape = null;
                if (askPrefix)
                {
                    string ignored;
                    string prefix = PromptAssembler.LinePrefixAt(request, variation);
                    prefixShape = prefix != null ? PromptAssembler.AskPrefixShape(prefix + " ", out ignored) : null;
                }
                int score = (StartsAnyWith(avoidLines, starter, askPrefix, prefixShape) ? 2 : 0) + (tried.Contains(starter) ? 1 : 0);
                if (score < bestScore) // 같으면 앞 번호(게임이 준 번호에 가까운 것)
                {
                    best = variation;
                    bestScore = score;
                    bestStarter = starter;
                    ties.Clear();
                    tieStarters.Clear();
                }
                if (score == bestScore && !tieStarters.Contains(starter))
                {
                    ties.Add(variation);
                    tieStarters.Add(starter);
                }
            }
            if (bestStarter == null)
            {
                return;
            }
            if (atRandom && ties.Count > 1)
            {
                // 관리 감사·선명한 안부(깨끗하게·고마워·몸이·덕분에·정말·개운하게): 차례로 돌리지 않고 똑같이 덜 겹치는 것 가운데 무작위로 (2026-11-26)
                int pick;
                lock (gate)
                {
                    pick = (StarterRandom ?? (StarterRandom = new Random())).Next(ties.Count);
                }
                best = ties[pick];
                bestStarter = tieStarters[pick];
            }
            request.Variation = best;
            lock (gate)
            {
                List<string> list;
                if (!triedStarters.TryGetValue(key, out list))
                {
                    list = new List<string>();
                    triedStarters[key] = list;
                }
                list.Remove(bestStarter);
                list.Add(bestStarter);
                // 첫 낱말 하나는 늘 비워 둔다 (목록이 작으면 모두 '최근'이 되어 고를 것이 없다)
                // 무작위로 고르는 요청은 바로 앞에 준 것 하나만 피한다 — 최근 셋을 피하면(다른 첫 낱말처럼) 고를 것이 적어 차례로 도는 것에 가깝다
                int keep = atRandom ? 1 : Math.Min(TriedStarterCount, Math.Max(1, distinct.Count - 1));
                while (list.Count > keep)
                {
                    list.RemoveAt(0);
                }
            }
        }

        // 대사가 그 첫 낱말로 시작하는지. 앞의 말줄임·따옴표·띄어쓰기는 건너뛴다. askPrefix 면 흐려진 안부의 앞 문장을 먼저 떼고, 그 앞 문장의 꼴이
        // prefixShape(이번에 붙을 앞 문장)와 같은 대사만 본다 — 앞 문장이 다르거나 없는 대사는 전체로 보면 다른 대사다 (다른 요청은 그대로 견준다)
        private static bool StartsAnyWith(List<string> lines, string starter, bool askPrefix, string prefixShape)
        {
            if (lines == null || string.IsNullOrEmpty(starter))
            {
                return false;
            }
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line))
                {
                    continue;
                }
                string body = line;
                if (askPrefix)
                {
                    if (PromptAssembler.AskPrefixShape(line, out body) != prefixShape || prefixShape == null)
                    {
                        continue;
                    }
                }
                string head = body.TrimStart(' ', '…', '.', '"', '\'', '“', '‘', '~', '-');
                if (head.StartsWith(starter, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static string ScenarioKey(int relicId, string input)
        {
            return relicId + ":" + (input ?? "");
        }

        // 요청의 최근 대사에서 이 시나리오의 최근 대사(AttachRecent 가 붙인 것)를 뺀 사본
        private List<string> WithoutScenarioRecent(ReactionRequest request)
        {
            var lines = new List<string>();
            if (request.RecentLines == null)
            {
                return lines;
            }
            List<string> scenario = RecentLinesOf(request.RelicId, request.Input);
            foreach (string line in request.RecentLines)
            {
                if (!scenario.Contains(line))
                {
                    lines.Add(line);
                }
            }
            return lines;
        }

        // 이 시나리오(도깨비 + 선택지)의 최근 대사를 요청에 넣는다. 게임이 미리 넣어 둔 것은 그대로 두고 뒤에 붙인다
        private void AttachRecent(ReactionRequest request)
        {
            List<string> lines;
            lock (gate)
            {
                lines = shown.TryGetValue(ScenarioKey(request.RelicId, request.Input), out lines) ? new List<string>(lines) : new List<string>();
            }
            if (request.RecentLines == null)
            {
                request.RecentLines = new List<string>();
            }
            foreach (string line in lines)
            {
                if (!request.RecentLines.Contains(line))
                {
                    request.RecentLines.Add(line);
                }
            }
        }

        private void Remember(ReactionRequest request, string line)
        {
            if (RecentLineCount <= 0 || string.IsNullOrEmpty(line))
            {
                return;
            }
            lock (gate)
            {
                string key = ScenarioKey(request.RelicId, request.Input);
                List<string> lines;
                if (!shown.TryGetValue(key, out lines))
                {
                    lines = new List<string>();
                    shown[key] = lines;
                }
                lines.Remove(line);
                lines.Add(line);
                while (lines.Count > RecentLineCount)
                {
                    lines.RemoveAt(0);
                }
            }
            SaveSoon();
        }

        /// <summary>그 도깨비가 모든 선택지에서 띄운 최근 대사. 게임이 저장해 두었다가 다음 실행에 RecentLines 로 넘길 때 쓴다 (선택지마다 이어 붙인다).</summary>
        public List<string> RecentLinesOf(int relicId)
        {
            var all = new List<string>();
            lock (gate)
            {
                foreach (KeyValuePair<string, List<string>> entry in shown)
                {
                    if (entry.Key.StartsWith(relicId + ":", StringComparison.Ordinal))
                    {
                        all.AddRange(entry.Value);
                    }
                }
            }
            return all;
        }

        /// <summary>그 도깨비가 그 선택지(시나리오)에서 띄운 최근 대사 (오래된 것부터).</summary>
        public List<string> RecentLinesOf(int relicId, string input)
        {
            lock (gate)
            {
                List<string> lines;
                return shown.TryGetValue(ScenarioKey(relicId, input), out lines) ? new List<string>(lines) : new List<string>();
            }
        }

        /// <summary>
        /// 도깨비를 탭해 확대할 때(선택지를 띄우기 전) 부른다. 그 도깨비의 시스템 메시지를 모델에 미리 읽혀 두어, 이어지는
        /// 요청은 짧은 사용자 메시지만 읽게 한다. 기다리지 않아도 된다 — 예외를 던지지 않고, 실패해도 다음 요청이 처음부터 읽을 뿐이다.
        /// SLM 을 쓰지 않거나 모델이 준비되지 않았으면 아무것도 하지 않는다. 다른 도깨비의 요청·준비가 오거나,
        /// Cancel(그 도깨비)·CancelAll 하거나, ct 가 취소되면 멈춘다. 같은 도깨비의 요청은 이 준비가 끝나기를 기다렸다가 이어 읽는다.
        /// 뒤에서 만들던 미리 만들기·다시 만들기는 멈추고, 이 준비가 끝난 뒤 PrefetchIdleDelay 동안 새로 시작하지 않는다.
        /// </summary>
        public async Task<NpcPrepareOutcome> PrepareAsync(int relicId, CancellationToken ct = default(CancellationToken))
        {
            lastPrepareDeferred = false; // 아무것도 하지 않고 끝나도 앞 미리 읽기의 표시가 남지 않게
            lastPrepareOutcome = NpcPrepareOutcome.Skipped;
            if (!SlmEnabled || SlmStatus != NpcModelStatus.Ready) // 예외를 던지지 않는다 (SlmStatus 가 삼킨다)
            {
                return NpcPrepareOutcome.Skipped;
            }
            if (LiveTooSlow)
            {
                // 느린 기기: 이어지는 요청은 그 자리에서 만들지 않으니 미리 읽을 까닭이 없다 — 뒤에서 만들던 다른 도깨비의 대사를 멈추지 않는다 (SkipLiveWhenSlow)
                return NpcPrepareOutcome.Skipped;
            }
            NpcPrepareOutcome outcome = NpcPrepareOutcome.Completed;
            var mine = new Session(ct);
            Session previous;
            bool sameSpiritBuilding;
            lock (gate)
            {
                previous = preparing;
                preparing = mine; // 같은 잠금 안에서 세운다 — 아래에서 본 뒤에 일꾼이 다른 도깨비의 생성을 새로 시작하지 못한다 (PlayerHoldMs)
                preparingRelicId = relicId;
                // 모델이 이 도깨비의 시스템 메시지를 읽는다 — 끝난 뒤 뒤에서 만들기는 이 도깨비의 작업을 먼저 고른다 (NextJob)
                modelRelicId = relicId;
                modelRelicKnown = true;
                sameSpiritBuilding = prefetchGenerating && !prefetchPreempted && prefetchRelicId == relicId;
            }
            lastPrepareDeferred = sameSpiritBuilding;
            if (previous != null)
            {
                previous.Cancel("다른 도깨비를 준비");
            }
            // 플레이어가 도깨비를 확대했다 — 뒤에서 만들던 것을 멈춘다 (플레이어의 일이 늘 먼저다). 백엔드는 뒤에서 만들기를 한 조각 안에 비키게 하고
            // (LlmUnityOptions.BackgroundStepChars), 이 미리 읽기를 그보다 먼저 모델에 넣는다. 이 미리 읽기가 끝나고 PrefetchIdleDelay 가 지날 때까지 새로 만들지도 않는다
            // (확대해 두고 선택지를 고르는 사이에 끼어들지 않게).
            // 단, 뒤에서 만드는 것이 <b>이 도깨비</b>의 대사면 멈추지도 미리 읽지도 않는다 (2026-11-25): 그 생성이 이 도깨비의 시스템 메시지를 이미 읽고 있어
            // 미리 읽기는 할 일이 없는데(실기기 0초), 멈추면 만들던 대사만 버린다. 우선권은 그대로다 — 이어서 모델이 필요한 요청이 오면 요청이 멈추고(Handle),
            // 백엔드는 한 조각 안에 비켜 준다. 미리 만든 대사로 답하는 요청이면 멈추지 않아 그 생성이 끝까지 간다
            if (!sameSpiritBuilding)
            {
                CancelCurrentPrefetch();
            }
            try
            {
                if (sameSpiritBuilding)
                {
                    outcome = NpcPrepareOutcome.Deferred;
                }
                else
                {
                    await slm.PrepareAsync(relicId, mine.Token).ConfigureAwait(false);
                }
            }
            catch (Exception e)
            {
                // 미리 읽기는 덤이다. 취소·실패해도 다음 요청이 시스템 메시지부터 읽는다 — 다만 어떻게 끝났는지는 돌려준다(기기 시험이 실패를 '이미 읽힘'으로 적지 않게)
                outcome = e is OperationCanceledException || mine.Token.IsCancellationRequested ? NpcPrepareOutcome.Cancelled : NpcPrepareOutcome.Failed;
            }
            finally
            {
                lastPrepareOutcome = outcome;
                lock (gate)
                {
                    // 끝난 때를 먼저 적는다 — preparing 을 비운 틈에 미리 만들기가 시작하지 않게 (같은 잠금 안). 미리 읽기는 모델을 쓰는 일이다
                    // (같은 도깨비의 생성에 맡겨 건너뛰었으면 모델을 쓰지 않았다)
                    lastPlayerActivityMs = NowMs();
                    if (!sameSpiritBuilding)
                    {
                        lastModelActivityMs = lastPlayerActivityMs;
                    }
                    if (preparing == mine)
                    {
                        preparing = null;
                    }
                }
                mine.Dispose();
            }
            return outcome;
        }

        /// <summary>그 도깨비의 진행 중인 요청(과 시스템 프롬프트 미리 읽기)을 취소한다 (NPC 전환). 결과는 버린다.</summary>
        public void Cancel(int relicId)
        {
            Session session;
            Session prepare;
            lock (gate)
            {
                sessions.TryGetValue(relicId, out session);
                prepare = preparing != null && preparingRelicId == relicId ? preparing : null;
            }
            if (session != null)
            {
                session.Cancel("다른 NPC 로 전환해 취소");
            }
            if (prepare != null)
            {
                prepare.Cancel("다른 NPC 로 전환해 취소");
            }
        }

        /// <summary>모든 진행 중인 요청과 미리 읽기를 취소한다 (화면 종료, 정화 미니게임 진입). 결과는 버린다.</summary>
        public void CancelAll()
        {
            List<Session> running;
            lock (gate)
            {
                running = new List<Session>(sessions.Values);
                if (preparing != null)
                {
                    running.Add(preparing);
                }
            }
            foreach (Session session in running)
            {
                session.Cancel("모든 요청 취소(화면 종료)");
            }
        }

        // 시간 초과면 session.TimedOut 을 세운다 (C# 5 의 async 메서드는 out 매개변수를 못 쓴다)
        // 남은 시간이 이보다 적어도 생성은 이만큼 기다린다 (0 이면 Task.Delay 가 바로 끝나 모델을 부르자마자 시간 초과로 버린다)
        private static readonly TimeSpan MinSlmBudget = TimeSpan.FromMilliseconds(1);

        // 시간 초과 메모에 '같은 상황을 기다린 시간'을 적는 기준 (그보다 짧으면 보관함을 본 시간일 뿐이다)
        private static readonly TimeSpan SameSituationNoteThreshold = TimeSpan.FromMilliseconds(50);

        // timeout: 이 생성을 기다릴 시간 (보통 SlmTimeout, 같은 상황을 기다린 뒤면 그 남은 시간)
        private async Task<ReactionResult> RunSlm(ReactionRequest request, Session session, TimeSpan timeout)
        {
            request.RequestId = NewId();
            // 생성기가 닮은 이름의 다시 만들기를 이 남은 시간 안에서 한다 (ReactionRequest.TimeBudget — 생성기는 시작할 때 읽는다). 끝나면 지운다
            request.TimeBudget = timeout;
            try
            {
                return await RunSlmWithin(request, session, timeout).ConfigureAwait(false);
            }
            finally
            {
                request.TimeBudget = null;
            }
        }

        private async Task<ReactionResult> RunSlmWithin(ReactionRequest request, Session session, TimeSpan timeout)
        {
            using (var slmCts = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
            using (var delayCts = CancellationTokenSource.CreateLinkedTokenSource(session.Token))
            {
                Task<ReactionResult> generating;
                lock (gate)
                {
                    liveGenerating++;   // 생성기를 부르기 전에 센다 — 부르는 사이 다른 요청이 모델이 논다고 보지 않게 (ModelIdleLocked)
                }
                try
                {
                    generating = slm.GenerateAsync(request, slmCts.Token);
                }
                catch (Exception e)
                {
                    ReleaseLive();
                    return ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Slm, e.Message);
                }
                // 이 요청이 기다리기를 그만둬도(시간 초과·취소) 생성기가 끝나 모델을 놓을 때 센 것을 뺀다
                Observe(generating.ContinueWith(t => ReleaseLive(), TaskContinuationOptions.ExecuteSynchronously));
                Task waiting = Task.Delay(timeout, delayCts.Token);
                Task first = await Task.WhenAny(generating, waiting).ConfigureAwait(false);
                if (first == generating)
                {
                    delayCts.Cancel();
                    try
                    {
                        return generating.Result;
                    }
                    catch (Exception e)
                    {
                        Exception inner = e is AggregateException ? ((AggregateException)e).GetBaseException() : e;
                        return ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Slm, inner.Message);
                    }
                }
                // 시간 초과 또는 취소. 모델에 취소를 알리고, 끝나기를 기다리지 않는다 (늦게 온 결과는 버려진다)
                session.TimedOut = !session.Token.IsCancellationRequested;
                slmCts.Cancel();
                Observe(generating);
                return ReactionResult.Failed(request.RequestId, FailReason.Cancelled, ReactionSource.Slm,
                        session.TimedOut ? "시간 초과" : "취소");
            }
        }

        private void ReleaseLive()
        {
            lock (gate)
            {
                liveGenerating--;
            }
        }

        // 기다리지 않고 버린 작업이 나중에 예외로 끝나도 처리되지 않은 예외로 남지 않게 한다
        private static void Observe(Task task)
        {
            task.ContinueWith(t => t.Exception.Handle(e => true),
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
        }

        // 취소는 잠금 밖에서 한다. 취소하는 순간 그 요청의 남은 처리가 같은 스레드에서 이어 돌며 End 로 목록을 고치기 때문이다
        // 다른 도깨비를 미리 읽는 중이면 멈춘다 (모델은 하나라, 그대로 두면 이 요청이 그 뒤에 줄을 선다)
        private Session Begin(int relicId, CancellationToken ct)
        {
            var session = new Session(ct);
            Session previous;
            Session otherPrepare;
            lock (gate)
            {
                sessions.TryGetValue(relicId, out previous);
                sessions[relicId] = session;
                otherPrepare = preparing != null && preparingRelicId != relicId ? preparing : null;
            }
            if (previous != null)
            {
                previous.Cancel("같은 도깨비의 새 요청으로 대체");
            }
            if (otherPrepare != null)
            {
                otherPrepare.Cancel("다른 도깨비의 요청");
            }
            return session;
        }

        private void End(int relicId, Session session)
        {
            lock (gate)
            {
                Session current;
                if (sessions.TryGetValue(relicId, out current) && current == session)
                {
                    sessions.Remove(relicId);
                }
            }
            session.Dispose();
        }

        private static string NewId()
        {
            return Guid.NewGuid().ToString("N");
        }

        // 요청 한 건의 취소 범위: 부르는 쪽의 ct + 관리자가 거는 취소(NPC 전환·대체·전체 취소)
        private sealed class Session : IDisposable
        {
            private readonly CancellationToken caller;
            private readonly CancellationTokenSource own = new CancellationTokenSource();
            private readonly CancellationTokenSource linked;
            private string reason;

            public Session(CancellationToken caller)
            {
                this.caller = caller;
                linked = CancellationTokenSource.CreateLinkedTokenSource(caller, own.Token);
            }

            /// <summary>SLM 을 기다리다 시간 초과로 그만뒀는지.</summary>
            public bool TimedOut;

            public CancellationToken Token
            {
                get { return linked.Token; }
            }

            public void Cancel(string why)
            {
                if (reason == null)
                {
                    reason = why;
                }
                try
                {
                    own.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // 이미 끝난 요청
                }
            }

            public string CancelNote()
            {
                return caller.IsCancellationRequested ? "부르는 쪽이 취소(화면 종료 등)" : (reason ?? "취소");
            }

            public void Dispose()
            {
                linked.Dispose();
                own.Dispose();
            }
        }
    }
}
