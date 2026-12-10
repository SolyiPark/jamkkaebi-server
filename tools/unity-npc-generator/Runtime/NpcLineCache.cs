using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Jamkkaebi.Npc
{
    /// <summary>
    /// 미리 만들어 둔 대사 보관함. 기기에서 SLM 은 한 번 만드는 데 몇 초가 걸려서, 요청이 오기 전에 한가할 때 대사를 백그라운드로 만들어 두고
    /// 요청이 오면 바로 꺼내 쓴다 (NpcRequestManager.Prefetch). 같은 상황(도깨비·선택지·상황 문장·사실·기억·호칭)에서 만든 대사만 꺼내 쓴다.
    ///
    /// <para>중복: 이미 띄운 최근 대사와 <b>90% 이상 겹치면</b>(PromptAssembler.SimilarLine — 출력 검사와 같은 기준) 꺼내지 않는다.
    /// 보관함의 대사끼리는 그 기준에 더해 <b>뼈대가 80% 이상 겹쳐도</b>(첫 낱말·꾸밈말·칸을 뺀 글, SkeletonOverlap — TooClose) 넣지 않고,
    /// 꺼낼 때는 최근 대사와 뼈대가 덜 겹치는 대사부터, 꽉 찼을 때는 다른 대사와 뼈대가 가장 많이 겹치는 대사부터 비운다 (2026-12-09, 보관함 다양성 — 아래 TooClose).
    /// 그 자리 생성의 반복 기준(90%)은 그대로다 — 더 엄하게 하면 다시 만들기(기기에서 생성 한 번 더)가 늘어, 엄한 기준은 한가할 때 만드는 보관함에만 둔다.
    /// 흐려진 안부 대사는 코드가 붙인 앞 문장까지 포함한 전체 대사로 본다 (앞 문장이 같다는 것만으로 '시작이 같음'으로 버리지 않는다).
    /// 상황마다 MaxPerKey 개까지, 오래된 것(MaxAge)은 버린다 — 시간대가 바뀌었는데 "좋은 아침"이 나가지 않게.</para>
    ///
    /// <para>스레드: 잠금으로 보호한다. 만든 쪽(백그라운드)과 꺼내 쓰는 쪽(요청 처리)이 달라도 된다.</para>
    /// </summary>
    public sealed class NpcLineCache
    {
        private sealed class Entry
        {
            public ReactionResult Result;
            public DateTime At;
            public bool FromStore;   // 파일에서 읽어 넣은 대사 (ImportTemplates)
            // 다시 검사(Recheck)가 통과시킨 것: 무엇을 넣어 봤는지(RecheckInput — 검사기의 판, 요청의 모든 값, 칸 채운 대사)와 그 결과. 로딩 화면이 0.5초마다,
            // 일꾼이 작업을 고를 때마다 세므로 같은 입력을 다시 검사하지 않는다. 입력이 하나라도 다르면 다시 검사한다
            public string RecheckedFor;
            public ReactionResult Rechecked;
            // 다시 검사에 걸린 입력 (그 요청에만 못 쓴다 — NotForThisRequest). 같은 입력을 셀 때마다 다시 검사하지 않게
            public string RejectedFor;
        }

        private int takenFromStore;

        /// <summary>파일에서 읽어 넣은 대사(ImportTemplates)를 꺼내 쓴 수. 시험에서 "다시 켠 뒤 파일의 대사로 적중한 수"를 새로 만든 대사와 나눠 센다.</summary>
        public int TakenFromStore
        {
            get { return System.Threading.Volatile.Read(ref takenFromStore); }
        }

        private const string TemplatePrefix = "T|";

        private readonly object gate = new object();
        private readonly Dictionary<string, List<Entry>> entries = new Dictionary<string, List<Entry>>();

        public NpcLineCache()
        {
            MaxPerKey = 8; // 2026-12-08: 3 → 8. 폰은 대사 하나에 10~20초라 한가할 때 넉넉히 쌓아 두어야 잇달아 눌러도 비지 않는다
            MaxAge = TimeSpan.FromMinutes(30);
            TemplateMaxAge = TimeSpan.FromDays(30);
            Now = () => DateTime.UtcNow;
        }

        /// <summary>상황마다 보관하는 최대 대사 수. 기본 8 (2026-12-08 에 3 에서 늘렸다).</summary>
        public int MaxPerKey { get; set; }

        /// <summary>이 시간이 지난 대사는 버린다. 기본 30분 (시간대·날짜가 바뀔 수 있다). 시험에서 시계를 바꿀 때는 Now 를 바꾼다.</summary>
        public TimeSpan MaxAge { get; set; }

        /// <summary>
        /// 칸 있는 대사(AddTemplate)를 두는 기간. 기본 30일 — 시간대·호칭·방문 횟수·날 수는 칸으로 남아 서버 값이 바뀌어도 맞으므로 오래 둔다.
        /// 파일(NpcLineStore)에 남겨 앱을 다시 켜도 쓴다. 규칙이 바뀐 것은 버전(NpcLineStore)과 꺼낼 때 다시 하는 출력 검사(Recheck)가 거른다.
        /// </summary>
        public TimeSpan TemplateMaxAge { get; set; }

        /// <summary>
        /// 칸을 채운 대사를 꺼내기 전에 한 번 더 보는 검사. null 이면 보지 않는다. 걸러야 하면 null, 쓸 수 있으면 (다듬어진) 결과를 돌려준다.
        /// NpcRequestManager 가 SLM 생성기의 출력 검사기로 채운다 — 파일에 오래 남은 대사는 그 뒤에 바뀐 규칙(금칙어 등)을 모르고 만들어졌을 수 있다.
        /// </summary>
        public Func<ReactionRequest, ReactionResult, ReactionResult> Recheck
        {
            get { return recheck; }
            set
            {
                lock (gate)
                {
                    recheck = value;
                    recheckVersion++; // 세기가 남긴 다시 검사 결과(Entry.Rechecked)는 이전 검사기의 것이다
                }
            }
        }

        private Func<ReactionRequest, ReactionResult, ReactionResult> recheck;
        private int recheckVersion;

        /// <summary>지금 시각. 시험에서 바꿔 쓴다.</summary>
        public Func<DateTime> Now { get; set; }

        /// <summary>
        /// 같은 상황을 가리키는 열쇠. 도깨비·상대·선택지·후보 행동·상황 문장·사실(각성 단계·이야기 번호는 빼고)·기억·닉네임·친밀 여부가 같으면 같은 열쇠다.
        /// 요청 ID·곁들일 거리 번호(Variation)·최근 대사는 넣지 않는다 — 그래야 미리 만들 때와 요청 때의 열쇠가 같다.
        /// </summary>
        public static string KeyOf(ReactionRequest request)
        {
            var key = new KeyWriter(ExactPrefix);
            key.Add(request.RelicId).Add(request.Mode.ToString()).Add(request.Input).Add(request.Situation);
            AddSituationParts(key, request, fact => fact.Key == NpcFactKeys.Awakening || fact.Key == NpcFactKeys.StoryIndex);
            key.Add(request.Nickname).Add(request.Familiar);
            return key.ToString();
        }

        // 서버 값까지 같은 열쇠의 머리. 칸 있는 대사 열쇠(TemplatePrefix)와 한 목록에서 견주므로(작업 줄·미리 만드는 중인 열쇠) 서로 다른 머리로 시작한다
        private const string ExactPrefix = "K|";

        /// <summary>
        /// 열쇠 글을 짓는 것. 값마다 길이를 앞에 적어("길이:값;") 값 속에 어떤 글자가 있어도 다음 값의 경계로 읽히지 않고, 목록은 개수를 먼저 적는다(null 은 '-').
        /// 구분 글자('|'·','·'=')로만 이으면 대상 ["player","other"] 와 ["player,other"] 가 같은 열쇠·같은 다시 검사 열쇠가 되어 한 요청의 통과를 다른 요청에 썼고
        /// (CodeRabbit 리뷰), 사실 값('|f:'가 든 이름)이 다른 사실처럼 읽힐 수 있었다. 열쇠 셋(KeyOf·TemplateKeyOf·ValueOf)이 모두 이것으로만 짓는다 —
        /// 곳마다 잇는 법이 달라 한 곳만 고쳐지고 다른 곳에 같은 지적이 다시 오지 않게.
        /// </summary>
        private sealed class KeyWriter
        {
            private readonly StringBuilder builder;

            public KeyWriter(string prefix)
            {
                builder = new StringBuilder(prefix);
            }

            public KeyWriter Add(string value)
            {
                if (value == null)
                {
                    builder.Append("-;"); // null 과 빈 글을 가른다 (빈 글은 "0:;")
                }
                else
                {
                    builder.Append(value.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(':').Append(value).Append(';');
                }
                return this;
            }

            public KeyWriter Add(int value)
            {
                return Add(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            public KeyWriter Add(bool value)
            {
                return Add(value ? "1" : "0");
            }

            // 목록: 개수 뒤에 항목마다 write. 목록이 null 이면 '-'
            public KeyWriter AddList<T>(ICollection<T> items, Action<KeyWriter, T> write)
            {
                if (items == null)
                {
                    builder.Append("-;");
                    return this;
                }
                Add(items.Count);
                foreach (T item in items)
                {
                    write(this, item);
                }
                return this;
            }

            public override string ToString()
            {
                return builder.ToString();
            }
        }

        // 두 열쇠(KeyOf·TemplateKeyOf)가 함께 넣는 것: 후보(행동·대상 목록), 사실(skipFact 가 아닌 것 — 키·값 차례로 늘어놓아 넘긴 차례와 상관없이 같은 열쇠), 기억
        private static void AddSituationParts(KeyWriter key, ReactionRequest request, Predicate<Fact> skipFact)
        {
            key.AddList(request.Candidates, (k, candidate) =>
            {
                k.Add(candidate == null ? null : candidate.ActionId);
                k.AddList(candidate == null ? null : candidate.TargetIds, (t, target) => t.Add(target));
            });
            var facts = new List<Fact>();
            foreach (Fact fact in request.Facts ?? new List<Fact>())
            {
                if (fact != null && !skipFact(fact))
                {
                    facts.Add(fact);
                }
            }
            facts.Sort((a, b) =>
            {
                int byKey = string.CompareOrdinal(a.Key, b.Key);
                return byKey != 0 ? byKey : string.CompareOrdinal(a.Value, b.Value);
            });
            key.AddList(facts, (k, fact) => k.Add(fact.Key).Add(fact.Value));
            key.AddList(request.Memory, (k, memory) =>
            {
                if (memory == null)
                {
                    k.Add((string)null);
                    return;
                }
                k.Add(memory.DaysAgo).Add(memory.ActionId).Add(memory.Summary);
            });
        }

        private static readonly Regex SituationTime = new Regex("(?<=주인이 )(새벽|아침|오전|낮|저녁|밤)(?=에 )", RegexOptions.CultureInvariant);
        private static readonly Regex SituationCount = new Regex("[0-9]+(?=번 온 친구)", RegexOptions.CultureInvariant);

        /// <summary>
        /// 칸 있는 대사(템플릿)용 열쇠. KeyOf 와 같되 <b>서버가 넘겨주는 값에 달린 것을 뺀다</b> — 시간대(상황 문장의 "낮에"·사실 time_of_day), 닉네임·친밀도(호칭),
        /// 방문 횟수(상황 문장의 "7번"·사실 visit_count_30d·visit_days), 마지막 관리 날 수(사실 last_care_days_ago — 대사에서는 {날수} 칸). 그래서 서버 값을 모르는 채로
        /// 미리 만든 대사를, 서버 값이 온 뒤의 요청이 같은 열쇠로 찾는다. 이번 정화 때 다음 정화의 날 수를 몰라도 다음 정화가 같은 열쇠로 찾는다.
        /// 선명도·관리 결과(선명→선명/흐려짐→선명/재봉인→흐려짐 등)·기억처럼 어떤 말을 할지 정하는 사실은 그대로 넣는다 — 상태마다 열쇠가 하나씩이다.
        /// 한 칸 올라 흐려짐이 된 정령(마지막 정화가 3일 안)은 상황 문장이 달라("아직 흐리다"·"다시 맑아졌다") 오래 흐려진 정령과 열쇠가 다르다.
        /// </summary>
        public static string TemplateKeyOf(ReactionRequest request)
        {
            string situation = SituationCount.Replace(SituationTime.Replace(request.Situation ?? "", NpcLineSlots.TimeSlot), NpcLineSlots.CountSlot);
            // 이름 짓기의 닮음: 무엇을 닮았든 한 견본 — 상황 문장의 닮은 것(과 조사)을 칸으로 (2026-11-30, 상황별 견본 하나)
            string echoThing = request.FindFact(NpcFactKeys.NameEcho);
            if (!string.IsNullOrEmpty(echoThing))
            {
                situation = NpcLineChecks.Cached(System.Text.RegularExpressions.Regex.Escape(echoThing) + "(?:과|와)").Replace(situation, NpcLineSlots.ThingSlot);
            }
            var key = new KeyWriter(TemplatePrefix);
            key.Add(request.RelicId).Add(request.Mode.ToString()).Add(request.Input).Add(situation);
            // 이름 짓기: 이름은 칸({이름}), 닮은 것도 칸({닮은것}), 기뻐할 거리는 상황 문장이 가른다(닉네임·닮음만 싣는다) — 바뀐 꼴은 열쇠에 남는다
            AddSituationParts(key, request, fact => fact.Key == NpcFactKeys.Awakening || fact.Key == NpcFactKeys.StoryIndex || fact.Key == NpcFactKeys.TimeOfDay
                    || fact.Key == NpcFactKeys.VisitCount30d || fact.Key == NpcFactKeys.VisitDays || fact.Key == NpcFactKeys.LastCareDaysAgo
                    || fact.Key == NpcFactKeys.SpiritName || fact.Key == NpcFactKeys.NameHook || fact.Key == NpcFactKeys.NameEcho);
            return key.ToString();
        }

        /// <summary>그 상황으로 미리 만든 칸 있는 대사 수.</summary>
        public int TemplateCount(ReactionRequest request)
        {
            lock (gate)
            {
                return Live(TemplateKeyOf(request)).Count;
            }
        }

        /// <summary>
        /// 그 상황으로 보관된 칸 있는 대사 글. 요청 자신의 값(견본)을 칸에 넣은 글이다 — 미리 만들 때 새로 만든 대사와 겹치는지 비교하는 데 쓴다.
        /// 넣을 값이 없는 칸은 그대로 둔다.
        /// </summary>
        public List<string> TemplateLinesFor(ReactionRequest request)
        {
            SlotValues sample = SlotValues.FromRequest(request);
            lock (gate)
            {
                var lines = new List<string>();
                foreach (Entry entry in Live(TemplateKeyOf(request)))
                {
                    lines.Add(NpcLineSlots.Fill(entry.Result.Line, sample) ?? entry.Result.Line);
                }
                return lines;
            }
        }

        /// <summary>
        /// 서버 값을 모르는 채로(또는 견본 값으로) 만든 대사를 칸 있는 대사로 바꿔 넣는다. 요청 자신의 값(시간대·호칭·방문 횟수)이 견본이다.
        /// 칸으로 만들 수 없는 대사(며칠 전·"아침 일찍" 등, NpcLineSlots 참고)·꽉 찬 보관함(비울 대사가 없을 때)·이미 있는 대사와 너무 가까운 대사(TooClose: 90% 또는 뼈대 80%)는 넣지 않고 false.
        /// </summary>
        public bool AddTemplate(ReactionRequest request, ReactionResult result)
        {
            return AddTemplate(request, result, int.MaxValue);
        }

        /// <summary>
        /// maxLength 는 출력 검사의 길이 제한(여유 포함). 칸이 꽉 찼으면 <b>이 요청에 못 쓰는</b> 가장 오래된 대사(긴 닉네임을 넣으면 길이를 넘는 것 등)를 비우고 넣는다 —
        /// 그대로 두면 다시 만들기가 꽉 찬 칸을 보고 아무것도 만들지 않아, 같은 요청이 계속 빗나갔다 (CodeRabbit 리뷰). 쓸 수 있는 대사로 꽉 찼으면 넣지 않는다.
        /// </summary>
        public bool AddTemplate(ReactionRequest request, ReactionResult result, int maxLength)
        {
            return AddTemplate(request, result, maxLength, null);
        }

        /// <summary>recent: 그 요청이 꺼낼 때 견줄 최근 대사 (세기·꺼내기와 같은 것). 쓸 수 있는지를 꺼내기와 같은 판정으로 본다.</summary>
        public bool AddTemplate(ReactionRequest request, ReactionResult result, int maxLength, IEnumerable<string> recent)
        {
            return AddTemplate(new List<Variant> { new Variant(request, recent) }, result, maxLength);
        }

        /// <summary>같은 열쇠를 함께 쓰는 요청 하나와 그 요청이 꺼낼 때 견줄 최근 대사 — 미리 만들기 작업은 한 열쇠의 여러 변형(닉네임·방문 횟수가 다른 요청)을 함께 채운다.</summary>
        public sealed class Variant
        {
            public Variant(ReactionRequest request, IEnumerable<string> recent)
            {
                Request = request;
                Recent = recent;
            }

            public ReactionRequest Request { get; private set; }
            public IEnumerable<string> Recent { get; private set; }
        }

        /// <summary>
        /// 보관함의 대사끼리 같은 대사로 보는 뼈대 겹침(SkeletonOverlap). 2026-12-08 시험의 보관 파일(같은 열쇠의 대사 쌍 가운데 90% 기준을 지난 819쌍)에서
        /// 0.8 이상은 45쌍이었고 "관리해줘서 정말 고마워." / "관리해 줘서 고마워."·"안녕, 오늘 처음 방문해줘서 반가워!" / "오늘 처음 방문해줘서 정말 반가워!"처럼
        /// 첫 낱말·꾸밈말만 다른 대사였다.
        /// </summary>
        public const double SkeletonCloseness = 0.8;

        /// <summary>
        /// 두 대사의 뼈대 겹침. 흐려진 안부처럼 코드가 붙인 앞 문장의 꼴이 같으면 부탁 부분끼리 견준다 — 반복 기준(PromptAssembler.SimilarLine)과 같은 까닭이다:
        /// 앞 문장은 코드가 쓴 같은 글이라 전체로 견주면 부탁이 달라도 같은 대사가 되어, 그 상황의 보관함이 차지 않았다.
        /// </summary>
        public static double SkeletonOverlap(string line, string other)
        {
            return SkeletonText.Of(line).Overlap(SkeletonText.Of(other));
        }

        // 한 대사의 뼈대를 한 번만 만들어 두는 것 — 꺼낼 차례(TakeOrder)·비울 대사(MostRedundant)는 같은 대사를 여러 대사와 견주므로, 짝마다 정규식·낱말 나누기를 다시 하지 않는다.
        // 겹침은 SkeletonOverlap(line, other) 그대로다: 흐려진 안부의 앞 문장 꼴이 같으면 부탁 부분의 뼈대끼리, 아니면 전체 뼈대끼리
        private sealed class SkeletonText
        {
            private string shape;
            private string rest;
            private string full;

            public static SkeletonText Of(string line)
            {
                var text = new SkeletonText();
                string after;
                text.shape = PromptAssembler.AskPrefixShape(line, out after);
                text.rest = text.shape != null ? NpcLineChecks.Skeleton(after) : null;
                text.full = NpcLineChecks.Skeleton(line);
                return text;
            }

            public double Overlap(SkeletonText other)
            {
                return shape != null && shape == other.shape ? NpcLineChecks.SkeletonsOverlap(rest, other.rest) : NpcLineChecks.SkeletonsOverlap(full, other.full);
            }
        }

        /// <summary>
        /// 보관함에 넣을 때 이미 있는 대사와 같은 대사로 보는지: 출력 검사의 반복 기준(PromptAssembler.SimilarLine, 90%) 또는 뼈대 겹침 SkeletonCloseness 이상.
        /// 넣기(Add·AddTemplate)가 이것 하나를 쓴다. 파일에서 읽기(ImportTemplates)는 반복 기준만 본다(그 설명).
        /// </summary>
        public static bool TooClose(string line, string other)
        {
            return PromptAssembler.SimilarLine(line, other) != null || SkeletonOverlap(line, other) >= SkeletonCloseness;
        }

        // line 과 live 의 다른 대사(skip 번째는 빼고) 사이의 가장 큰 뼈대 겹침 — 꽉 찬 칸에서 비울 대사를 고를 때 쓴다
        private static double Redundancy(string line, List<Entry> live, int skip)
        {
            return Redundancy(SkeletonText.Of(line), Skeletons(live), skip);
        }

        private static double Redundancy(SkeletonText line, List<SkeletonText> live, int skip)
        {
            double most = 0;
            for (int j = 0; j < live.Count; j++)
            {
                if (j != skip)
                {
                    most = Math.Max(most, line.Overlap(live[j]));
                }
            }
            return most;
        }

        private static List<SkeletonText> Skeletons(List<Entry> live)
        {
            var list = new List<SkeletonText>(live.Count);
            foreach (Entry entry in live)
            {
                list.Add(SkeletonText.Of(entry.Result.Line));
            }
            return list;
        }

        // 비울 대사: candidates 가운데 다른 대사와 뼈대가 가장 많이 겹치는 것 (같으면 먼저 넣은 것). 없으면 -1
        private static int MostRedundant(List<Entry> live, List<int> candidates)
        {
            List<SkeletonText> skeletons = Skeletons(live);
            int worst = -1;
            double worstOverlap = -1;
            foreach (int i in candidates)
            {
                double overlap = Redundancy(skeletons[i], skeletons, i);
                if (overlap > worstOverlap)
                {
                    worst = i;
                    worstOverlap = overlap;
                }
            }
            return worst;
        }

        // 꺼낼 차례: 최근 대사(recent)와 뼈대가 덜 겹치는 대사부터, 같으면 넣은 차례대로 (최근 대사가 없으면 넣은 차례 그대로 — 예전과 같다).
        // 보관한 글(칸이 든 견본)로 견준다 — 뼈대는 칸을 지우므로 채운 대사와 같은 말끼리 견준다
        private static List<Entry> TakeOrder(List<Entry> live, List<string> recent)
        {
            if (recent.Count == 0)
            {
                return new List<Entry>(live); // 견줄 것이 없으면 넣은 차례 그대로 — 뼈대를 만들지 않는다
            }
            var shownSkeletons = new List<SkeletonText>(recent.Count);
            foreach (string shown in recent)
            {
                shownSkeletons.Add(SkeletonText.Of(shown));
            }
            var order = new List<KeyValuePair<double, int>>(live.Count);
            for (int i = 0; i < live.Count; i++)
            {
                SkeletonText entry = SkeletonText.Of(live[i].Result.Line);
                double overlap = 0;
                foreach (SkeletonText shown in shownSkeletons)
                {
                    overlap = Math.Max(overlap, entry.Overlap(shown));
                }
                order.Add(new KeyValuePair<double, int>(overlap, i));
            }
            order.Sort((x, y) => x.Key != y.Key ? x.Key.CompareTo(y.Key) : x.Value.CompareTo(y.Value));
            var entriesInOrder = new List<Entry>(live.Count);
            foreach (KeyValuePair<double, int> item in order)
            {
                entriesInOrder.Add(live[item.Value]);
            }
            return entriesInOrder;
        }

        private static List<string> RecentList(IEnumerable<string> recent)
        {
            var list = new List<string>();
            if (recent != null)
            {
                foreach (string line in recent)
                {
                    if (!string.IsNullOrEmpty(line))
                    {
                        list.Add(line);
                    }
                }
            }
            return list;
        }

        /// <summary>
        /// 같은 열쇠의 변형들(variants — 첫째가 이 대사를 만든 요청이다, 칸은 그 값으로 만든다)이 함께 쓰는 칸에 넣는다.
        /// <list type="bullet">
        /// <item>겹침: 만든 요청이 쓸 수 있는 대사하고만 견준다 — 그 요청에 못 쓰는 대사와 겹친다고 막으면 그 요청은 끝내 채워지지 않는다.</item>
        /// <item>겹침은 TooClose(반복 기준 90% 또는 뼈대 80%)로 본다.</item>
        /// <item>꽉 찼으면 <b>어느 변형도</b> 쓰지 못하는 대사 가운데 다른 대사와 뼈대가 가장 많이 겹치는 것(같으면 오래된 것)을 비운다. 한 변형에 못 쓰는 것만 보면 다른 변형이 쓰던 대사를 비워, 변형끼리 서로의 대사를
        /// 번갈아 비우며 끝없이 만들었다(첫 방문 손님의 "처음 왔구나"와 단골의 "또 왔구나"). 모두 쓰는 대사로 꽉 찼으면, 새 대사를 쓸 수 있는 변형이 <b>모두</b> 쓰던 대사
        /// (그 대사를 쓰던 변형이 새 대사도 쓴다 — 어느 변형도 쓸 대사가 줄지 않는다) 가운데 가장 많이 겹치는 것을, 새 대사가 그보다 덜 겹칠 때만 바꿔 넣는다.
        /// 아니면 넣지 않는다(작업은 실패로 세어 그만둔다).</item>
        /// </list>
        /// </summary>
        public bool AddTemplate(IList<Variant> variants, ReactionResult result, int maxLength)
        {
            ReactionRequest request = variants != null && variants.Count > 0 && variants[0] != null ? variants[0].Request : null;
            if (request == null || result == null || !result.IsSuccess || string.IsNullOrEmpty(result.Line))
            {
                return false;
            }
            string slotted = NpcLineSlots.Slotify(result.Line, SlotValues.FromRequest(request));
            if (slotted == null || !EchoUsable(request, slotted))
            {
                return false;
            }
            string key = TemplateKeyOf(request);
            var users = new List<Variant>();
            foreach (Variant variant in variants)
            {
                if (variant != null && variant.Request != null && TemplateKeyOf(variant.Request) == key)
                {
                    users.Add(variant);
                }
            }
            lock (gate)
            {
                List<Entry> live = LiveForWrite(key);
                // 어느 요청에도 못 쓰는 대사(어떤 이름에도 반응하지 않는 지난 이름 짓기 대사 등)는 먼저 버린다 — 남겨 두면 겹침 검사에 끼어,
                // 지난 "정말 마음에 들어!"가 새 "정말 마음에 들어, 보리야…"를 겹친다고 막아 다시 만들기가 잇단 실패로 멈췄다 (Copilot 리뷰). 꺼내기와 같은 판정(Judge)이다
                var usableBy = new List<bool[]>(live.Count); // 대사마다, 변형마다 쓸 수 있는지
                for (int i = 0; i < live.Count; i++)
                {
                    bool[] usable;
                    if (VerdictsFor(live[i], users, maxLength, out usable))
                    {
                        live.RemoveAt(i);
                        i--;
                        continue;
                    }
                    usableBy.Add(usable);
                }
                for (int i = 0; i < live.Count; i++)
                {
                    if (usableBy[i][0] && TooClose(slotted, live[i].Result.Line))
                    {
                        return false;
                    }
                }
                var added = new Entry
                {
                    Result = ReactionResult.Success(result.RequestId, result.ActionId, result.TargetId, slotted, result.Source, result.Note),
                    At = Now()
                };
                if (live.Count >= MaxPerKey)
                {
                    var unused = new List<int>();
                    for (int i = 0; i < live.Count; i++)
                    {
                        if (Array.IndexOf(usableBy[i], true) < 0)
                        {
                            unused.Add(i);
                        }
                    }
                    int evict = MostRedundant(live, unused); // 어느 변형도 못 쓰는 것 가운데 가장 많이 겹치는 것 (같으면 오래된 것 — 넣은 차례대로 들어 있다)
                    if (evict < 0)
                    {
                        // 모두 누군가 쓰는 대사다. 새 대사를 쓸 수 있는 변형들이 그 대사를 쓰던 변형을 모두 덮는 것만 바꿀 수 있다
                        bool[] addedUsable;
                        if (VerdictsFor(added, users, maxLength, out addedUsable))
                        {
                            return false;
                        }
                        var replaceable = new List<int>();
                        for (int i = 0; i < live.Count; i++)
                        {
                            if (Covers(addedUsable, usableBy[i]))
                            {
                                replaceable.Add(i);
                            }
                        }
                        evict = MostRedundant(live, replaceable);
                        if (evict < 0 || Redundancy(slotted, live, evict) >= Redundancy(live[evict].Result.Line, live, evict))
                        {
                            return false;
                        }
                    }
                    live.RemoveAt(evict);
                }
                live.Add(added);
                return true;
            }
        }

        // 잠금 안에서 부른다. 보관한 대사를 변형마다 판정한다(꺼내기와 같은 Judge). 어느 변형에서든 버림(Discard)이면 true — 버림은 열쇠의 모든 요청에 대한 말이다
        private bool VerdictsFor(Entry entry, List<Variant> users, int maxLength, out bool[] usable)
        {
            usable = new bool[users.Count];
            for (int k = 0; k < users.Count; k++)
            {
                Verdict verdict = Judge(entry, users[k].Request, SlotValues.FromRequest(users[k].Request), maxLength, users[k].Recent, true).Verdict;
                if (verdict == Verdict.Discard)
                {
                    return true;
                }
                usable[k] = verdict == Verdict.Usable;
            }
            return false;
        }

        // wider 가 narrower 를 덮는지: narrower 가 쓸 수 있는 변형은 모두 wider 도 쓸 수 있다
        private static bool Covers(bool[] wider, bool[] narrower)
        {
            for (int k = 0; k < narrower.Length; k++)
            {
                if (narrower[k] && !wider[k])
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// 그 상황으로 미리 만든 칸 있는 대사 하나를, 요청의 서버 값(시간대·호칭·방문 횟수)을 칸에 넣어 완성해 꺼낸다. 칸에 넣을 값이 없거나 넣은 뒤 시간대·호칭이
        /// 규칙과 어긋나면 그 대사는 두고 다음 것을 본다. recent 와 90% 이상 겹치는 것은 건너뛴다(최근 대사가 다른 요청을 위해 둔다). 없으면 null. 결과의 Note 에 채운 칸이 적힌다.
        /// 보는 차례는 recent 와 뼈대가 덜 겹치는 대사부터다(TakeOrder) — 예전에는 가장 먼저 넣은 것부터 꺼내, 방금 띄운 말과 첫 낱말만 다른 대사가 이어 나왔다.
        /// </summary>
        public ReactionResult TryTakeTemplate(ReactionRequest request, IEnumerable<string> recent)
        {
            return TryTakeTemplate(request, recent, int.MaxValue);
        }

        /// <summary>
        /// maxLength 는 출력 검사의 길이 제한(여유 포함). 칸에 실제 호칭을 넣으면 길어질 수 있어("발굴자"→20자 닉네임) 넣은 뒤에도 제한을 넘지 않을 때만 쓴다.
        /// 방문 기록·마지막 관리와 어긋나는 대사("처음 와 줬구나"를 단골에게, "오랜만"을 최근 방문한 손님에게)도 쓰지 않는다 — 출력 검사와 같은 기준(NpcOutputValidator.RecordConflict).
        /// </summary>
        public ReactionResult TryTakeTemplate(ReactionRequest request, IEnumerable<string> recent, int maxLength)
        {
            if (request == null)
            {
                return null;
            }
            SlotValues actual = SlotValues.FromRequest(request);
            string key = TemplateKeyOf(request);
            lock (gate)
            {
                List<Entry> live = Live(key);
                foreach (Entry entry in TakeOrder(live, RecentList(recent)))
                {
                    Judged judged = Judge(entry, request, actual, maxLength, recent, false);
                    if (judged.Verdict != Verdict.Usable)
                    {
                        if (judged.Verdict == Verdict.Discard)
                        {
                            live.Remove(entry);
                        }
                        continue; // 버리지 않은 것은 이 요청에는 못 쓰는 대사 — 다른 요청을 위해 둔다
                    }
                    if (entry.FromStore)
                    {
                        System.Threading.Interlocked.Increment(ref takenFromStore);
                    }
                    live.Remove(entry);
                    return judged.Taken;
                }
                return null;
            }
        }

        // 보관한 대사 하나를 이 요청에 꺼낼 수 있는지. 꺼내기(TryTake·TryTakeTemplate)·세기(Count·UsableTemplateCount)·넣기(AddTemplate 의 버리기·비우기)가
        // 모두 이 판정 하나(Judge·JudgeExact)를 쓴다 — 곳마다 따로 보아, 세기는 꺼낼 때 버릴 대사를 세고(로딩 화면이 '다 참'인데 빗나감), 넣기는 버릴 대사와
        // 겹친다고 새 대사를 막았다 (CodeRabbit·Copilot 리뷰)
        // 버림(Discard)은 같은 열쇠의 <b>모든</b> 요청에 대한 말이다. 그래서 보관한 글(견본)과 열쇠에 든 값만으로 정하고, 요청이 넘긴 것(칸에 넣을 값·최근 대사·
        // 다시 검사 — 검사기는 요청을 통째로 읽는다)을 읽은 판정은 모두 이 요청에만 못 씀(NotForThisRequest)이다. 그래야 세기가 대사를 지워도 다른 요청의 답이 바뀌지 않는다:
        // 예전에는 최근 대사와 겹친 대사를 버려, 최근 대사가 [B]·[A]인 두 변형을 차례로 세면 둘째가 첫째의 대사를 지운 채 '다 참'이 됐고 (Copilot 리뷰),
        // 다시 검사에 걸린 견본을 이름 칸만 비워 다시 보아 호칭 등 다른 칸 탓으로 걸린 것까지 버렸다 (Copilot 리뷰)
        private enum Verdict
        {
            Usable,              // 꺼내 쓸 수 있다
            NotForThisRequest,   // 이 요청에만 못 쓴다 (칸을 채우면 길이·시간대·호칭·방문 기록이 어긋남, 최근 대사와 겹침, 다시 검사에 걸림, 이 이름에 반응하지 않음) — 다른 요청을 위해 둔다
            Discard              // 어느 요청에도 못 쓴다 (견본이 어떤 이름에도 반응하지 않음 · 정화 부탁으로 나갈 대사에 부탁이 없음) — 버린다
        }

        private struct Judged
        {
            public Verdict Verdict;
            public ReactionResult Taken;   // Usable 일 때 띄울 결과 (칸을 채우고 지금 규칙으로 다시 검사한 것)
        }

        private static Judged Rejected(Verdict verdict)
        {
            return new Judged { Verdict = verdict };
        }

        // 잠금 안에서 부른다. 칸 있는 대사의 판정. memo: 다시 검사가 통과시킨 결과를 그 대사에 남겨, 넣어 본 것(RecheckInput)이 같으면 다시 검사하지 않는다
        // (세기·넣기 — 자주 센다. 꺼내기는 늘 다시 검사한다)
        private Judged Judge(Entry entry, ReactionRequest request, SlotValues actual, int maxLength, IEnumerable<string> recent, bool memo)
        {
            ReactionResult stored = entry.Result;
            bool obsolete;
            string filled = FilledIfUsable(stored, request, actual, maxLength, out obsolete);
            if (filled == null)
            {
                return Rejected(obsolete ? Verdict.Discard : Verdict.NotForThisRequest);
            }
            if (PromptAssembler.FindRepeat(filled, recent).HasValue)
            {
                return Rejected(Verdict.NotForThisRequest); // 최근 대사는 시나리오마다 다르다 — 다른 요청은 쓸 수 있다
            }
            string names = NpcLineSlots.SlotNames(stored.Line);
            ReactionResult taken = ReactionResult.Success(stored.RequestId, stored.ActionId, stored.TargetId, filled, stored.Source,
                    names.Length > 0 ? "칸 채움: " + names : stored.Note);
            if (recheck != null)
            {
                string input = memo ? RecheckInput(request, taken) : null;
                if (memo && entry.RejectedFor == input)
                {
                    return Rejected(Verdict.NotForThisRequest); // 앞서 이 입력으로 걸린 것 — 다시 검사하지 않는다
                }
                ReactionResult rechecked = memo && entry.RecheckedFor == input ? entry.Rechecked : recheck(request, taken);
                if (rechecked == null)
                {
                    // 지금 규칙에 걸리는 대사. 검사기는 칸을 채운 글과 요청을 통째로 읽어, 걸린 까닭이 견본인지 이 요청의 값(이름·호칭·최근 대사…)인지 가를 수 없다 —
                    // 어느 칸을 비워 다시 보든 다른 칸·값 탓은 남는다. 그래서 이 요청에만 못 쓴다고 두고, 칸이 꽉 차면 넣기(AddTemplate)가 어느 변형도 못 쓰는 것부터 비운다.
                    // 규칙이 바뀌어 모든 요청에 걸리게 된 지난 대사는 파일의 버전(NpcLineStoreFormat.VersionOf — 금칙어·검사 규칙의 콘텐츠 버전)이 바뀌어 읽지 않는다
                    if (memo)
                    {
                        entry.RejectedFor = input;
                    }
                    return Rejected(Verdict.NotForThisRequest);
                }
                if (memo)
                {
                    entry.RecheckedFor = input;
                    entry.Rechecked = rechecked;
                }
                taken = ReactionResult.Success(stored.RequestId, rechecked.ActionId, rechecked.TargetId, rechecked.Line, stored.Source, taken.Note);
                // 다시 검사가 대사를 바꿨으면(다듬기·앞 문장) 바뀐 최종 대사로 최근 대사와 한 번 더 견준다 (CodeRabbit 리뷰)
                if (taken.Line != filled && PromptAssembler.FindRepeat(taken.Line, recent).HasValue)
                {
                    return Rejected(Verdict.NotForThisRequest);
                }
            }
            if (MissingCareAsk(request, taken))
            {
                // 정화 부탁으로 나갈 대사인데 부탁이 없다. 다시 검사가 없는 관리자(SLM 없음)에서는 견본을 칸만 채운 글이라(칸은 부탁을 만들지도 지우지도 않는다)
                // 열쇠에 든 선명도로 정해지는 일 — 어느 요청에도 못 쓴다. 다시 검사는 부탁이 없으면 코드의 부탁을 채우거나 거르므로 여기 오면 이 요청의 결과다
                return Rejected(recheck == null ? Verdict.Discard : Verdict.NotForThisRequest);
            }
            return new Judged { Verdict = Verdict.Usable, Taken = taken };
        }

        // 서버 값까지 같은 대사의 판정 (같은 상황에서 만든 그대로 쓴다). 부탁 없음은 열쇠에 든 선명도와 보관한 글로 정해져 버리고,
        // 최근 대사와 겹침은 이 요청에만 못 쓴다 — 최근 대사는 시나리오마다 다르다
        private static Judged JudgeExact(Entry entry, ReactionRequest request, IEnumerable<string> recent)
        {
            ReactionResult result = entry.Result;
            if (MissingCareAsk(request, result))
            {
                return Rejected(Verdict.Discard);
            }
            if (PromptAssembler.FindRepeat(result.Line, recent).HasValue)
            {
                return Rejected(Verdict.NotForThisRequest);
            }
            return new Judged { Verdict = Verdict.Usable, Taken = result };
        }

        // 다시 검사에 넣는 것 전부: 검사기의 판, 요청의 모든 값(ValueOf), 넣어 볼 대사·행동·대상. 다시 검사는 출력 검사기에 요청을 통째로 넘겨
        // 무엇을 읽을지(곁들일 거리 번호의 첫 낱말, 최근 대사, 사실…) 여기서 고를 수 없다 — 일부만 열쇠로 삼아 다른 요청의 통과를 잘못 썼다 (Copilot 리뷰)
        private string RecheckInput(ReactionRequest request, ReactionResult taken)
        {
            return recheckVersion + "\n" + taken.ActionId + "\n" + taken.TargetId + "\n" + taken.Line + "\n" + ValueOf(request);
        }

        /// <summary>
        /// 요청의 모든 값을 한 글로 (식별자 RequestId·InteractionId 와 생성하는 동안만 붙는 TimeBudget 만 뺀다 — 검사가 읽지 않는다). 다시 검사 결과를 다시 쓸지 가리는 데 쓴다.
        /// ReactionRequest 에 값이 늘면 여기에도 넣어야 한다 — Verify 가 모든 속성을 하나씩 바꿔 글이 달라지는지 본다.
        /// </summary>
        internal static string ValueOf(ReactionRequest request)
        {
            return ValueOf(request, false);
        }

        /// <summary>
        /// 요청의 꼴: 모든 값(<see cref="ValueOf"/>)에서 곁들일 거리 번호(Variation)와 최근 대사만 뺀 것. 미리 만들기가 넘겨받은 요청들을 변형으로 묶을 때 쓴다(NpcRequestManager).
        /// <list type="bullet">
        /// <item>번호: 나중에 올 요청의 번호를 미리 알 수 없다 — 게임은 요청마다 번호를 늘리고, 다시 만들기는 쓴 요청의 번호 + 1 로 넣는다. 견본의 번호는 나중 요청을 대표하지 못한다.</item>
        /// <item>최근 대사: 같은 꼴끼리는 최근 대사를 <b>합쳐</b> 한 변형으로 본다. 합친 것으로 쓸 수 있는 대사는 어느 쪽 최근 대사로도 쓸 수 있어(겹침 검사는 더 많이 볼수록
        /// 더 거른다) 묶은 변형이 찼으면 묶인 요청들이 모두 찬 것이다. 따로 두면 다시 만들기가 쓴 요청마다 변형이 늘었다.</item>
        /// </list>
        /// </summary>
        internal static string ShapeOf(ReactionRequest request)
        {
            return ValueOf(request, true);
        }

        private static string ValueOf(ReactionRequest request, bool shapeOnly)
        {
            var key = new KeyWriter("");
            key.Add(request.RelicId).Add(request.Nickname).Add(request.Intimacy).Add(request.Mode.ToString()).Add(request.Input).Add(request.Situation)
               .Add(request.ContentVersion).Add(shapeOnly ? 0 : request.Variation).Add(request.Background);
            key.AddList(request.Candidates, (k, candidate) =>
            {
                k.Add(candidate == null ? null : candidate.ActionId);
                k.AddList(candidate == null ? null : candidate.TargetIds, (t, target) => t.Add(target)); // 대상마다 따로 — 이어 붙이면 ["a","b"]와 ["a,b"]가 같았다
            });
            key.AddList(request.Facts, (k, fact) => k.Add(fact == null ? null : fact.Key).Add(fact == null ? null : fact.Value));
            key.AddList(request.Memory, (k, memory) =>
            {
                if (memory == null)
                {
                    k.Add((string)null);
                    return;
                }
                k.Add(memory.DaysAgo).Add(memory.ActionId).Add(memory.Summary).Add(memory.Recalled);
            });
            if (!shapeOnly)
            {
                key.AddList(request.RecentLines, (k, line) => k.Add(line));
            }
            return key.ToString();
        }

        /// <summary>
        /// 그 상황의 칸 있는 대사 중 <b>이 요청이 쓸 수 있는</b> 수 — 꺼내기(TryTakeTemplate)와 같은 기준: 칸을 채운 뒤 길이·시간대·호칭·방문 기록이 맞고, 지금 규칙의
        /// 다시 검사(Recheck)·그 뒤의 겹침·부탁 없음에 걸리지 않는 것. 어느 요청에도 못 쓰는 대사는 여기서도 버린다(꺼내지는 않는다). 쓴 만큼 다시 만들기가 이것으로 모자란 수를 센다 —
        /// 긴 닉네임을 넣으면 길이를 넘는 대사만 남았을 때 "보관함이 찼다"고 보고 만들지 않던 것을 막는다 (CodeRabbit 리뷰).
        /// </summary>
        public int UsableTemplateCount(ReactionRequest request, int maxLength)
        {
            return UsableTemplateCount(request, maxLength, null);
        }

        /// <summary>
        /// recent(그 시나리오의 최근 띄운 대사)를 주면, 칸을 채운 뒤 그것과 90% 이상 겹치는 대사는 세지 않는다 — 이 요청은 꺼내지 못한다.
        /// 예전에는 세기만 해서, 파일에서 읽은 대사·앞서 만든 대사가 다른 장면에서 띄운 대사와 겹쳐 쓸 수 없게 되어도 "찼다"고 보고 새로 만들지 않았고,
        /// 요청 때 그 대사를 버리면서 빗나갔다 (2026-11-23 기기 시험: 미리 만들기를 하고도 반복 1의 적중이 13건 → 8건).
        /// <para>세기는 어느 요청에도 못 쓰는 대사(Discard)만 지운다 — 이 요청에만 못 쓰는 것(최근 대사와 겹침 등)을 지우면 같은 열쇠의 다른 변형을 센 결과가
        /// 뒤늦게 틀린다 (Copilot 리뷰). 그래서 몇 번을 어떤 차례로 세어도 결과가 같다.</para>
        /// </summary>
        public int UsableTemplateCount(ReactionRequest request, int maxLength, IEnumerable<string> recent)
        {
            return UsableTemplateCount(request, maxLength, recent, int.MaxValue);
        }

        /// <summary>limit 개를 세면 더 보지 않는다 — 1개 이상인지(로딩 화면)·목표 수만큼인지(미리 만들기)만 알면 될 때. 남은 대사를 다시 검사하지 않아도 된다.</summary>
        public int UsableTemplateCount(ReactionRequest request, int maxLength, IEnumerable<string> recent, int limit)
        {
            if (request == null)
            {
                return 0;
            }
            SlotValues actual = SlotValues.FromRequest(request);
            lock (gate)
            {
                int usable = 0;
                List<Entry> live = Live(TemplateKeyOf(request));
                for (int i = 0; i < live.Count && usable < limit; i++)
                {
                    Verdict verdict = Judge(live[i], request, actual, maxLength, recent, true).Verdict;
                    if (verdict == Verdict.Usable)
                    {
                        usable++;
                    }
                    else if (verdict == Verdict.Discard)
                    {
                        live.RemoveAt(i); // 어느 요청에도 못 쓰는 대사 — 지워도 다른 요청의 답이 바뀌지 않는다
                        i--;
                    }
                    // 버리지 않은 것은 이 요청에는 못 쓰지만 다른 요청(짧은 닉네임·다른 최근 대사 등)은 쓸 수 있어 둔다
                }
                return usable;
            }
        }

        // 칸을 채운 대사. 이 요청에 못 쓰면 null (넣을 값이 없음·길이 넘음·시간대·호칭·방문 기록과 어긋남·이름에 반응하지 않음).
        // obsolete: 못 쓰는 까닭이 이 요청의 값과 상관없어 어느 요청에도 못 쓰는지 (지금은 어떤 이름에도 반응하지 않는 이름 짓기 견본 — 견본으로 가른다)
        // 닮은 이름에는 닮은 것을 칸({닮은것})으로 말한 견본만 쓴다 (2026-12-09 세 번째). 칸이 없는 견본은 닮은 것을 말하지 않았거나("흠, 진주라 불리고 싶어.")
        // 견본의 것('향')이 아닌 다른 것("내 분홍빛과 잘 어울려")을 말해, 실제 닮은 것을 말하지 않는다 — E 장면 17건 중 15건이 이 견본이었다
        private static bool EchoUsable(ReactionRequest request, string storedLine)
        {
            return NpcNaming.EchoThingOf(request) == null || NpcLineSlots.HasThingSlot(storedLine);
        }

        private static string FilledIfUsable(ReactionResult stored, ReactionRequest request, SlotValues actual, int maxLength, out bool obsolete)
        {
            obsolete = false;
            if (!EchoUsable(request, stored.Line))
            {
                obsolete = true;   // 열쇠가 닮음이면 그 열쇠의 모든 요청이 닮은 이름이다 — 어느 요청에도 못 쓴다
                return null;
            }
            string filled = NpcLineSlots.Fill(stored.Line, actual);
            if (filled == null || filled.Length > maxLength)
            {
                return null;
            }
            // 이름 짓기: 이름은 사용자가 지은 것이라 규칙 검사에 넣지 않는다 (출력 검사와 같다 — NpcNaming.Placeholder). 닉네임이 든 이름('도윤이별')을 친밀하지 않은 상대에게
            // 띄울 때, 이름 속 닉네임을 '친밀하지 않은데 닉네임으로 부름'으로 보아 미리 만든 대사를 버렸다 (2026-11-30)
            string name = string.IsNullOrEmpty(actual.SpiritName) ? null : actual.SpiritName.Trim();
            string checkedText = string.IsNullOrEmpty(name) ? filled : NpcNaming.Masked(filled, name, actual.EchoThing);
            if (NpcLineChecks.TimeContradiction(checkedText, actual.TimeWord) != null
                    || NpcLineChecks.AddressContradiction(checkedText, request.Nickname, request.Familiar) != null
                    || NpcOutputValidator.RecordConflict(checkedText, request) != null)
            {
                return null;
            }
            // 이름을 지어 준 일에 반응하지 않은 대사(받은 이름이 없음 · 고맙다는 말뿐)는 쓰지 않는다 (2026-12-08 출력 검사 ⑥과 같다). 파일에 30일 남는 견본은
            // 그 검사가 생기기 전에 만든 것일 수 있다 — 열쇠에 할 일이 없어 새 할 일로 만든 대사와 같은 열쇠에 섞인다
            if (NpcNaming.NotReacting(checkedText, request))
            {
                // 버릴지는 이 요청의 값을 채운 글이 아니라 견본으로 가른다 (NpcNaming.NotReactingToAnyName) — '날개'를 채우면 닮은 것으로 읽혀 이름이 없어 보이는
                // 견본도 '날개별'에게는 쓸 수 있다 (CodeRabbit 리뷰). 칸은 모두 정해 둔 값으로 채운다(FillNeutral): 이름 칸만 비우고 호칭 칸에 이 요청의 닉네임을 넣으면
                // 판정이 닉네임에 달린다. 고마워뿐 · 칸 없는 지난 대사에 '이름'이라는 말도 없음만 어느 이름에도 반응하지 않는다
                obsolete = NpcNaming.NotReactingToAnyName(NpcLineSlots.FillNeutral(stored.Line), NpcLineSlots.HasNameSlot(stored.Line));
                return null;
            }
            return filled;
        }

        /// <summary>그 상황으로 보관된 대사 수 (오래된 것은 먼저 버린다).</summary>
        public int Count(ReactionRequest request)
        {
            return Count(request, null);
        }

        /// <summary>
        /// 이 요청이 꺼내 쓸 수 있는 수 — 꺼내기(TryTake)와 같은 판정(JudgeExact): recent 와 90% 이상 겹치는 것은 세지 않고, 정화 부탁으로 나갈 대사에 부탁이 없으면 버린다.
        /// 예전에는 겹침만 보아, 부탁 없는 흐려진 안부("몸이 많이 흐려졌어.")를 세어 로딩 화면이 '다 참'인데 빗나갔다 (Copilot 리뷰).
        /// 겹치는 것은 지우지 않는다 — 최근 대사가 다른 요청은 쓸 수 있다 (UsableTemplateCount 와 같은 까닭).
        /// </summary>
        public int Count(ReactionRequest request, IEnumerable<string> recent)
        {
            return Count(request, recent, int.MaxValue);
        }

        /// <summary>limit 개를 세면 더 보지 않는다.</summary>
        public int Count(ReactionRequest request, IEnumerable<string> recent, int limit)
        {
            lock (gate)
            {
                List<Entry> live = Live(KeyOf(request));
                int usable = 0;
                for (int i = 0; i < live.Count && usable < limit; i++)
                {
                    Verdict verdict = JudgeExact(live[i], request, recent).Verdict;
                    if (verdict == Verdict.Usable)
                    {
                        usable++;
                    }
                    else if (verdict == Verdict.Discard)
                    {
                        live.RemoveAt(i);
                        i--;
                    }
                }
                return usable;
            }
        }

        /// <summary>보관된 대사 전부.</summary>
        public int TotalCount
        {
            get
            {
                lock (gate)
                {
                    int total = 0;
                    foreach (string key in new List<string>(entries.Keys))
                    {
                        total += Live(key).Count;
                    }
                    return total;
                }
            }
        }

        /// <summary>그 상황으로 보관된 대사 글 (미리 만들 때 서로 겹치지 않게 비교하는 데 쓴다).</summary>
        public List<string> LinesFor(ReactionRequest request)
        {
            lock (gate)
            {
                var lines = new List<string>();
                foreach (Entry entry in Live(KeyOf(request)))
                {
                    lines.Add(entry.Result.Line);
                }
                return lines;
            }
        }

        /// <summary>
        /// 만든 대사를 넣는다 (최근 대사 없이 — 아래 Add(request, result, recent)). 성공한 결과이고, 이미 있는 대사와 너무 가깝지 않을 때(TooClose: 반복 기준 90% 또는 뼈대 80%)만 넣고 true.
        /// </summary>
        public bool Add(ReactionRequest request, ReactionResult result)
        {
            return Add(request, result, null);
        }

        /// <summary>
        /// recent: 그 요청이 꺼낼 때 견줄 최근 대사. 겹침(TooClose)은 이 요청이 쓸 수 있는 대사하고만 견주고, 꽉 찼으면 이 요청이 못 쓰는(최근 대사와 겹치는) 대사 가운데
        /// 다른 대사와 뼈대가 가장 많이 겹치는 것(같으면 오래된 것)을 비우고 넣는다 — 세기·꺼내기가 겹치는 대사를 지우지 않으므로(다른 시나리오는 쓸 수 있다) 넣기가 자리를 만든다.
        /// 이 요청이 쓰는 대사로만 꽉 찼으면 넣지 않는다(예전과 같다). 칸 있는 대사(AddTemplate)와 달리 같은 열쇠를 쓰는 다른 요청의 최근 대사를 모르므로, 바꿔 넣으면
        /// 다른 요청이 쓰던 대사를 그 요청이 못 쓰는 대사로 바꿀 수 있어서다 — 그러면 그 요청이 다시 만들며 이 요청의 대사를 비워 서로 번갈아 비운다.
        /// </summary>
        public bool Add(ReactionRequest request, ReactionResult result, IEnumerable<string> recent)
        {
            if (request == null || result == null || !result.IsSuccess || string.IsNullOrEmpty(result.Line))
            {
                return false;
            }
            string key = KeyOf(request);
            lock (gate)
            {
                List<Entry> live = LiveForWrite(key);
                var usable = new List<bool>(live.Count);
                for (int i = 0; i < live.Count; i++)
                {
                    Verdict verdict = JudgeExact(live[i], request, recent).Verdict;
                    if (verdict == Verdict.Discard)
                    {
                        live.RemoveAt(i);
                        i--;
                        continue;
                    }
                    usable.Add(verdict == Verdict.Usable);
                }
                for (int i = 0; i < live.Count; i++)
                {
                    if (usable[i] && TooClose(result.Line, live[i].Result.Line))
                    {
                        return false;
                    }
                }
                var added = new Entry { Result = result, At = Now() };
                if (live.Count >= MaxPerKey)
                {
                    var unused = new List<int>();
                    for (int i = 0; i < live.Count; i++)
                    {
                        if (!usable[i])
                        {
                            unused.Add(i);
                        }
                    }
                    int evict = MostRedundant(live, unused);
                    if (evict < 0)
                    {
                        return false; // 모두 이 요청이 쓰는 대사다(또는 MaxPerKey 가 0) — 예전처럼 넣지 않는다 (위 설명)
                    }
                    live.RemoveAt(evict);
                }
                live.Add(added);
                return true;
            }
        }

        /// <summary>
        /// 그 상황으로 미리 만든 대사 하나를 꺼낸다 (recent 와 뼈대가 덜 겹치는 것부터, 같으면 먼저 만든 것부터 — TakeOrder). recent(이미 띄운 최근 대사)와 90% 이상 겹치는 것은
        /// 건너뛴다(최근 대사가 다른 요청을 위해 둔다). 없으면 null.
        /// </summary>
        public ReactionResult TryTake(ReactionRequest request, IEnumerable<string> recent)
        {
            if (request == null)
            {
                return null;
            }
            string key = KeyOf(request);
            lock (gate)
            {
                List<Entry> live = Live(key);
                foreach (Entry entry in TakeOrder(live, RecentList(recent)))
                {
                    Judged judged = JudgeExact(entry, request, recent);
                    if (judged.Verdict == Verdict.NotForThisRequest)
                    {
                        continue;
                    }
                    live.Remove(entry); // 쓰거나(Usable) 버린다(Discard)
                    if (judged.Verdict == Verdict.Usable)
                    {
                        return judged.Taken;
                    }
                }
                return null;
            }
        }

        /// <summary>
        /// 이 요청에서 정화 부탁(<see cref="ReactionResult.AsksCare"/>)으로 나갈 대사인데 부탁이 없는지. 응답은 AsksCare 를 지금 요청으로 다시 정하므로(NpcResponse.Show)
        /// 견본으로 만든 대사·예전 판의 파일에 남은 대사도 AsksCare 로 나간다. 다시 검사(Recheck)는 SLM 생성기가 있을 때만 있어서, 없을 때도 꺼내는 곳에서 막는다 —
        /// 출력 검사와 같은 기준(<see cref="NpcLineChecks.HasAsk"/>).
        /// </summary>
        private static bool MissingCareAsk(ReactionRequest request, ReactionResult result)
        {
            return NpcActions.AsksCare(request, result.ActionId) && !NpcLineChecks.HasAsk(result.Line);
        }

        /// <summary>보관 중인 열쇠(칸) 수. 시험용 — 읽기만 해서는 늘지 않고, 지난 칸은 쓸려 나가야 한다.</summary>
        public int BucketCount
        {
            get
            {
                lock (gate)
                {
                    return entries.Count;
                }
            }
        }

        /// <summary>파일에 남길 칸 있는 대사 한 줄 (NpcLineStore 가 쓴다).</summary>
        public sealed class StoredTemplate
        {
            public string Key;
            public DateTime At;
            public ReactionResult Result;
        }

        /// <summary>칸 있는 대사 전부 (지난 것은 버린 뒤). 파일에 남길 때 쓴다 — 서버 값에 달린 기존 보관함(KeyOf)은 30분짜리라 남기지 않는다.</summary>
        public List<StoredTemplate> ExportTemplates()
        {
            lock (gate)
            {
                var list = new List<StoredTemplate>();
                foreach (string key in new List<string>(entries.Keys))
                {
                    if (!key.StartsWith(TemplatePrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }
                    foreach (Entry entry in Live(key))
                    {
                        list.Add(new StoredTemplate { Key = key, At = entry.At, Result = entry.Result });
                    }
                }
                return list;
            }
        }

        /// <summary>
        /// 파일에서 읽은 칸 있는 대사를 넣는다. 지난 것(TemplateMaxAge)·꽉 찬 칸·이미 있는 대사와 같은 대사(반복 기준 90%, SimilarLine — 예전과 같다)는 넣지 않는다. 뼈대 기준은 넣을 때 만든 요청 기준으로 본 것이라 여기서는 보지 않는다. 넣은 수를 돌려준다.
        /// </summary>
        public int ImportTemplates(IEnumerable<StoredTemplate> stored)
        {
            if (stored == null)
            {
                return 0;
            }
            int added = 0;
            lock (gate)
            {
                DateTime limit = Now() - TemplateMaxAge;
                foreach (StoredTemplate item in stored)
                {
                    if (item == null || item.Result == null || string.IsNullOrEmpty(item.Result.Line) || string.IsNullOrEmpty(item.Key)
                            || !item.Key.StartsWith(TemplatePrefix, StringComparison.Ordinal) || item.At < limit)
                    {
                        continue;
                    }
                    List<Entry> list;
                    if (entries.TryGetValue(item.Key, out list))
                    {
                        list.RemoveAll(entry => entry.At < limit); // 지난 것이 칸을 차지해 새것을 막지 않게 먼저 쓸어 낸다 (CodeRabbit 리뷰)
                    }
                    string line = item.Result.Line;
                    // 파일의 줄끼리는 반복 기준(90%)만 본다 — 뼈대 기준(TooClose)은 넣을 때 '만든 요청이 쓸 수 있는 대사'하고만 견준 것이라(AddTemplate), 다른 변형을 위해
                    // 함께 보관한 뼈대가 가까운 줄을 여기서 버리면 앱을 다시 켤 때마다 그 변형의 대사를 다시 만든다. 가까운 줄은 꺼낼 차례·꽉 찼을 때 비우기가 다룬다
                    if (list != null && (list.Count >= MaxPerKey || list.Exists(entry => PromptAssembler.SimilarLine(line, entry.Result.Line) != null)))
                    {
                        continue;
                    }
                    if (list == null)
                    {
                        list = new List<Entry>(); // 넣을 때만 칸을 만든다 (넣지 않는 줄이 빈 칸을 남기지 않게)
                        entries[item.Key] = list;
                    }
                    list.Add(new Entry { Result = item.Result, At = item.At, FromStore = true });
                    added++;
                }
            }
            return added;
        }

        public void Clear()
        {
            lock (gate)
            {
                entries.Clear();
            }
        }

        /// <summary>
        /// 그 도깨비의 '처음 지어 준 이름' 반응(NpcNaming.IsFirstNaming) 대사를 모두 버린다 — 거리(보통·닉네임·닮음)와 상관없이. 버린 수를 돌려준다.
        /// 처음 이름 짓기는 한 번 쓰고 끝나 남은 대사를 쓸 일이 없다 (2026-12-10). 칸 있는 대사(TemplateKeyOf)와 서버 값까지 같은 대사(KeyOf — Prefetch 로 미리 만든 것)를
        /// 함께 버린다 — 서버 값까지 같은 대사가 남으면 먼저 찾는 그 대사를 다시 꺼냈다 (CodeRabbit 리뷰). 열쇠의 머리(도깨비·주인 장면·이름 짓기)와
        /// 사실 목록의 name_change=first 로 가른다 — 사실은 값의 경계대로 읽는다(HasFirstNamingFact). 이름 바꾸기·되돌리기 대사는 남긴다.
        /// </summary>
        public int RemoveFirstNaming(int relicId)
        {
            string templateHead = new KeyWriter(TemplatePrefix).Add(relicId).Add(InteractionMode.Owner.ToString()).Add(NpcInputs.Name).ToString();
            string exactHead = new KeyWriter(ExactPrefix).Add(relicId).Add(InteractionMode.Owner.ToString()).Add(NpcInputs.Name).ToString();
            int removed = 0;
            lock (gate)
            {
                foreach (string key in new List<string>(entries.Keys))
                {
                    string head = key.StartsWith(templateHead, StringComparison.Ordinal) ? templateHead
                            : key.StartsWith(exactHead, StringComparison.Ordinal) ? exactHead : null;
                    if (head != null && HasFirstNamingFact(key, head.Length))
                    {
                        removed += entries[key].Count;
                        entries.Remove(key);
                    }
                }
            }
            return removed;
        }

        // 열쇠(KeyOf·TemplateKeyOf)의 사실 목록에 name_change=first 가 있는지. start 는 머리(도깨비·상대·선택지) 바로 뒤.
        // 상황 문장·후보를 KeyWriter 가 지은 차례와 길이대로 건너뛰고 사실 목록만 본다 — 글 찾기로 보면 상황 문장·기억 속의 같은 글자("11:name_change;5:first;")를
        // 처음 이름 짓기로 읽어 이름 바꾸기 대사까지 지웠다 (CodeRabbit 리뷰). 꼴이 맞지 않는 열쇠는 처음 이름 짓기가 아니다
        private static bool HasFirstNamingFact(string key, int start)
        {
            try
            {
                var reader = new KeyReader(key, start);
                reader.Next(); // 상황 문장
                int candidates = reader.Count();
                for (int i = 0; i < candidates; i++)
                {
                    reader.Next(); // 행동
                    int targets = reader.Count();
                    for (int t = 0; t < targets; t++)
                    {
                        reader.Next();
                    }
                }
                int facts = reader.Count();
                for (int i = 0; i < facts; i++)
                {
                    string factKey = reader.Next();
                    string factValue = reader.Next();
                    if (factKey == NpcFactKeys.NameChange && factValue == NpcNaming.First)
                    {
                        return true;
                    }
                }
                return false;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        // KeyWriter 가 지은 열쇠 글을 그 차례대로 읽는 것 (HasFirstNamingFact). 값은 "길이:값;", null 은 "-;", 목록은 개수(null 이면 "-;") 뒤에 항목
        private sealed class KeyReader
        {
            private readonly string text;
            private int at;

            public KeyReader(string text, int start)
            {
                this.text = text;
                at = start;
            }

            // 값 하나 (null 이면 null). 꼴이 맞지 않으면 FormatException
            public string Next()
            {
                if (at + 1 < text.Length && text[at] == '-' && text[at + 1] == ';')
                {
                    at += 2;
                    return null;
                }
                int colon = text.IndexOf(':', at);
                if (colon <= at)
                {
                    throw new FormatException();
                }
                int length = int.Parse(text.Substring(at, colon - at), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
                if (length > text.Length - colon - 2 || text[colon + 1 + length] != ';')
                {
                    throw new FormatException();
                }
                string value = text.Substring(colon + 1, length);
                at = colon + 2 + length;
                return value;
            }

            // 목록의 항목 수 (null 이면 0)
            public int Count()
            {
                string count = Next();
                return count == null ? 0 : int.Parse(count, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        // 잠금 안에서 부른다. 시간이 지난 것을 버리고 남은 목록을 돌려준다. 읽기만 하는 호출이 칸(열쇠)을 만들지 않게 없으면 빈 목록(보관하지 않는다)을 돌려준다
        private List<Entry> Live(string key)
        {
            List<Entry> list;
            if (!entries.TryGetValue(key, out list))
            {
                return new List<Entry>();
            }
            DateTime limit = Now() - AgeOf(key);
            list.RemoveAll(entry => entry.At < limit);
            if (list.Count == 0)
            {
                entries.Remove(key);
                return new List<Entry>();
            }
            return list;
        }

        // 잠금 안에서 부른다. 대사를 넣을 때만 칸을 만든다. 먼저 모든 칸의 지난 대사와 빈 칸을 쓸어 내, 상황·기억이 바뀌어 다시 부르지 않는 열쇠가 MaxAge 뒤에도 남지 않게 한다
        private List<Entry> LiveForWrite(string key)
        {
            Sweep();
            List<Entry> list;
            if (!entries.TryGetValue(key, out list))
            {
                list = new List<Entry>();
                entries[key] = list;
            }
            return list;
        }

        // 칸 있는 대사(열쇠가 "T|"로 시작)는 TemplateMaxAge, 나머지는 MaxAge
        private TimeSpan AgeOf(string key)
        {
            return key.StartsWith(TemplatePrefix, StringComparison.Ordinal) ? TemplateMaxAge : MaxAge;
        }

        private void Sweep()
        {
            foreach (string key in new List<string>(entries.Keys))
            {
                List<Entry> list = entries[key];
                DateTime limit = Now() - AgeOf(key);
                list.RemoveAll(entry => entry.At < limit);
                if (list.Count == 0)
                {
                    entries.Remove(key);
                }
            }
        }
    }
}
