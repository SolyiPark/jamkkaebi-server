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
    /// <para>중복: 보관함의 대사끼리, 그리고 이미 띄운 최근 대사와 <b>90% 이상 겹치면</b>(PromptAssembler.SimilarLine — 출력 검사와 같은 기준) 넣지도 꺼내지도 않는다.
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
            // 다시 검사에 걸렸지만 이 요청의 이름 탓이라 두는 것(NotForThisRequest)의 입력 — 셀 때마다 두 번(이름·자리 표시) 검사하지 않게. 어느 요청에도 걸리는 것은 버리므로 남기지 않는다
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
        /// 한 칸 올라 흐려짐이 된 정령(마지막 정화가 7일 안)은 상황 문장이 달라("아직 흐리다"·"다시 맑아졌다") 오래 흐려진 정령과 열쇠가 다르다.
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
        /// 칸으로 만들 수 없는 대사(며칠 전·"아침 일찍" 등, NpcLineSlots 참고)·꽉 찬 보관함·이미 있는 대사와 90% 이상 겹치는 대사는 넣지 않고 false.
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
            if (request == null || result == null || !result.IsSuccess || string.IsNullOrEmpty(result.Line))
            {
                return false;
            }
            string slotted = NpcLineSlots.Slotify(result.Line, SlotValues.FromRequest(request));
            if (slotted == null)
            {
                return false;
            }
            string key = TemplateKeyOf(request);
            SlotValues actual = SlotValues.FromRequest(request);
            lock (gate)
            {
                List<Entry> live = LiveForWrite(key);
                // 꺼낼 때 버릴 대사(지금 규칙에 걸림 · 어떤 이름에도 반응하지 않는 지난 이름 짓기 대사 등)는 먼저 버린다 — 남겨 두면 겹침 검사에 끼어,
                // 지난 "정말 마음에 들어!"가 새 "정말 마음에 들어, 보리야…"를 겹친다고 막아 다시 만들기가 잇단 실패로 멈췄다 (Copilot 리뷰). 꺼내기와 같은 판정(Judge)이다
                var verdicts = new List<Verdict>(live.Count);
                for (int i = 0; i < live.Count; i++)
                {
                    Verdict verdict = Judge(live[i], request, actual, maxLength, null, true).Verdict;
                    if (verdict == Verdict.Discard)
                    {
                        live.RemoveAt(i);
                        i--;
                        continue;
                    }
                    verdicts.Add(verdict);
                }
                foreach (Entry entry in live)
                {
                    if (PromptAssembler.SimilarLine(slotted, entry.Result.Line) != null)
                    {
                        return false;
                    }
                }
                if (live.Count >= MaxPerKey)
                {
                    int unusable = verdicts.IndexOf(Verdict.NotForThisRequest);
                    if (unusable < 0)
                    {
                        return false;
                    }
                    live.RemoveAt(unusable); // 이 요청에 못 쓰는 가장 오래된 것부터 (넣은 차례대로 들어 있다)
                }
                live.Add(new Entry
                {
                    Result = ReactionResult.Success(result.RequestId, result.ActionId, result.TargetId, slotted, result.Source, result.Note),
                    At = Now()
                });
                return true;
            }
        }

        /// <summary>
        /// 그 상황으로 미리 만든 칸 있는 대사 하나를, 요청의 서버 값(시간대·호칭·방문 횟수)을 칸에 넣어 완성해 꺼낸다. 칸에 넣을 값이 없거나 넣은 뒤 시간대·호칭이
        /// 규칙과 어긋나면 그 대사는 두고 다음 것을 본다. recent 와 90% 이상 겹치는 것은 버린다. 없으면 null. 결과의 Note 에 채운 칸이 적힌다.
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
                for (int i = 0; i < live.Count; i++)
                {
                    Judged judged = Judge(live[i], request, actual, maxLength, recent, false);
                    if (judged.Verdict != Verdict.Usable)
                    {
                        if (judged.Verdict == Verdict.Discard)
                        {
                            live.RemoveAt(i);
                            i--;
                        }
                        continue; // 버리지 않은 것은 이 요청에는 못 쓰는 대사 — 다른 요청을 위해 둔다
                    }
                    ReactionResult taken = judged.Taken;
                    if (live[i].FromStore)
                    {
                        System.Threading.Interlocked.Increment(ref takenFromStore);
                    }
                    live.RemoveAt(i);
                    return taken;
                }
                return null;
            }
        }

        // 보관한 대사 하나를 이 요청에 꺼낼 수 있는지. 꺼내기(TryTake·TryTakeTemplate)·세기(Count·UsableTemplateCount)·넣기(AddTemplate 의 버리기·비우기)가
        // 모두 이 판정 하나(Judge·JudgeExact)를 쓴다 — 곳마다 따로 보아, 세기는 꺼낼 때 버릴 대사를 세고(로딩 화면이 '다 참'인데 빗나감), 넣기는 버릴 대사와
        // 겹친다고 새 대사를 막았다 (CodeRabbit·Copilot 리뷰)
        // Discard 는 같은 열쇠의 모든 요청에 대한 말이라, 이 요청의 값(이름 등)을 채운 글 하나로 정하지 않는다 — 값에 달린 판정은 그 값을 빼고(이름 칸에 자리 표시) 다시 본다
        private enum Verdict
        {
            Usable,              // 꺼내 쓸 수 있다
            NotForThisRequest,   // 이 요청에만 못 쓴다 (칸을 채우면 길이·시간대·호칭·방문 기록이 어긋남, 이 이름에서만 반응하지 않거나 검사에 걸림) — 다른 요청을 위해 둔다
            Discard              // 어느 요청에도 못 쓴다 (최근 대사와 겹침 · 이름과 상관없이 지금 규칙에 걸림 · 부탁 없음 · 어떤 이름에도 반응하지 않음) — 버린다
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
                return Rejected(Verdict.Discard);
            }
            string names = NpcLineSlots.SlotNames(stored.Line);
            ReactionResult taken = ReactionResult.Success(stored.RequestId, stored.ActionId, stored.TargetId, filled, stored.Source,
                    names.Length > 0 ? "칸 채움: " + names : stored.Note);
            if (recheck != null)
            {
                string input = memo ? RecheckInput(request, taken) : null;
                if (memo && entry.RejectedFor == input)
                {
                    return Rejected(Verdict.NotForThisRequest); // 앞서 이 입력에서 이름 탓으로 걸린 것 — 다시 검사하지 않는다
                }
                ReactionResult rechecked = memo && entry.RecheckedFor == input ? entry.Rechecked : recheck(request, taken);
                if (rechecked == null)
                {
                    // 지금 규칙에 걸리는 대사. 버리는 것(Discard)은 같은 열쇠의 어느 요청에도 걸릴 때뿐이다 — 이 요청의 값을 채운 글이 걸렸다는 것만으로는 모른다.
                    // 이름 칸이 있는 견본은 이름 값에 달려 걸렸을 수 있어(이름과 이어져 생긴 금칙어 등) 이름 칸에 자리 표시를 넣어 한 번 더 본다. 그때 통과하면
                    // 이 이름에만 못 쓰는 것이라 다른 이름을 위해 둔다. 그래도 걸리면 이름과 상관없이 걸리는 것이라 버린다 (쓴 만큼 다시 만들기가 새로 채운다)
                    if (!PassesWithNeutralName(stored, request, actual))
                    {
                        return Rejected(Verdict.Discard);
                    }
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
                    return Rejected(Verdict.Discard);
                }
            }
            if (MissingCareAsk(request, taken))
            {
                // 정화 부탁으로 나갈 대사인데 부탁이 없다 — 다시 검사(Recheck)가 없는 관리자(SLM 없음)에서도 버린다
                return Rejected(Verdict.Discard);
            }
            return new Judged { Verdict = Verdict.Usable, Taken = taken };
        }

        // 잠금 안에서 부른다. 이 요청에서 다시 검사에 걸린 견본이, 이름 칸에 자리 표시를 넣으면 통과하는지 — 그러면 걸린 까닭은 이 요청의 이름이다.
        // 이름은 요청 안의 모든 곳에서 함께 바꾼다(사실 spirit_name · 최근 대사): 최근 대사에는 실제 이름이 들어 있어, 견본에만 자리 표시를 넣으면 최근 대사와 겹쳐 걸린 것이
        // 통과로 보여 이름 탓으로 잘못 읽는다
        private bool PassesWithNeutralName(ReactionResult stored, ReactionRequest request, SlotValues actual)
        {
            string name = string.IsNullOrEmpty(actual.SpiritName) ? null : actual.SpiritName.Trim();
            string neutral = NpcLineSlots.HasNameSlot(stored.Line) && !string.IsNullOrEmpty(name) ? NeutralName(stored.Line, actual) : null;
            if (neutral == null)
            {
                return false;
            }
            ReactionRequest neutralRequest = request.WithFactValue(NpcFactKeys.SpiritName, NpcNaming.Placeholder);
            if (request.RecentLines != null)
            {
                neutralRequest.RecentLines = request.RecentLines.ConvertAll(line => line == null ? null : line.Replace(name, NpcNaming.Placeholder));
            }
            ReactionResult probe = ReactionResult.Success(stored.RequestId, stored.ActionId, stored.TargetId, neutral, stored.Source, stored.Note);
            return recheck(neutralRequest, probe) != null;
        }

        // 서버 값까지 같은 대사의 판정 (같은 상황에서 만든 그대로 쓴다): 최근 대사와 겹치거나 부탁 없음이면 버린다
        private static Judged JudgeExact(Entry entry, ReactionRequest request, IEnumerable<string> recent)
        {
            ReactionResult result = entry.Result;
            if (PromptAssembler.FindRepeat(result.Line, recent).HasValue || MissingCareAsk(request, result))
            {
                return Rejected(Verdict.Discard);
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
        /// 요청의 모든 값을 한 글로 (식별자 RequestId·InteractionId 만 뺀다 — 검사가 읽지 않는다). 다시 검사 결과를 다시 쓸지 가리는 데 쓴다.
        /// ReactionRequest 에 값이 늘면 여기에도 넣어야 한다 — Verify 가 모든 속성을 하나씩 바꿔 글이 달라지는지 본다.
        /// </summary>
        internal static string ValueOf(ReactionRequest request)
        {
            var key = new KeyWriter("");
            key.Add(request.RelicId).Add(request.Nickname).Add(request.Intimacy).Add(request.Mode.ToString()).Add(request.Input).Add(request.Situation)
               .Add(request.ContentVersion).Add(request.Variation).Add(request.Background);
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
            key.AddList(request.RecentLines, (k, line) => k.Add(line));
            return key.ToString();
        }

        /// <summary>
        /// 그 상황의 칸 있는 대사 중 <b>이 요청이 쓸 수 있는</b> 수 — 꺼내기(TryTakeTemplate)와 같은 기준: 칸을 채운 뒤 길이·시간대·호칭·방문 기록이 맞고, 지금 규칙의
        /// 다시 검사(Recheck)·그 뒤의 겹침·부탁 없음에 걸리지 않는 것. 걸려 꺼낼 때 버릴 대사는 여기서도 버린다(꺼내지는 않는다). 쓴 만큼 다시 만들기가 이것으로 모자란 수를 센다 —
        /// 긴 닉네임을 넣으면 길이를 넘는 대사만 남았을 때 "보관함이 찼다"고 보고 만들지 않던 것을 막는다 (CodeRabbit 리뷰).
        /// </summary>
        public int UsableTemplateCount(ReactionRequest request, int maxLength)
        {
            return UsableTemplateCount(request, maxLength, null);
        }

        /// <summary>
        /// recent(그 시나리오의 최근 띄운 대사)를 주면, 칸을 채운 뒤 그것과 90% 이상 겹치는 대사는 <b>버리고</b> 세지 않는다 — 꺼낼 때(TryTakeTemplate) 어차피 버릴 대사다.
        /// 예전에는 세기만 해서, 파일에서 읽은 대사·앞서 만든 대사가 다른 장면에서 띄운 대사와 겹쳐 쓸 수 없게 되어도 "찼다"고 보고 새로 만들지 않았고,
        /// 요청 때 그 대사를 버리면서 빗나갔다 (2026-11-23 기기 시험: 미리 만들기를 하고도 반복 1의 적중이 13건 → 8건).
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
                        live.RemoveAt(i); // 꺼낼 때 어차피 버릴 대사
                        i--;
                    }
                    // 버리지 않은 것은 이 요청에는 못 쓰지만 다른 요청(짧은 닉네임 등)은 쓸 수 있어 둔다
                }
                return usable;
            }
        }

        // 칸을 채운 대사. 이 요청에 못 쓰면 null (넣을 값이 없음·길이 넘음·시간대·호칭·방문 기록과 어긋남·이름에 반응하지 않음).
        // obsolete: 못 쓰는 까닭이 이 요청의 값과 상관없어 어느 요청에도 못 쓰는지 (지금은 어떤 이름에도 반응하지 않는 이름 짓기 견본 — 견본으로 가른다)
        private static string FilledIfUsable(ReactionResult stored, ReactionRequest request, SlotValues actual, int maxLength, out bool obsolete)
        {
            obsolete = false;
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
                // 버릴지는 이 요청의 이름을 채운 글이 아니라 견본으로 가른다 (NpcNaming.NotReactingToAnyName) — '날개'를 채우면 닮은 것으로 읽혀 이름이 없어 보이는
                // 견본도 '날개별'에게는 쓸 수 있다 (CodeRabbit 리뷰). 고마워뿐 · 칸 없는 지난 대사에 '이름'이라는 말도 없음만 어느 이름에도 반응하지 않는다
                obsolete = NpcNaming.NotReactingToAnyName(NeutralName(stored.Line, actual), NpcLineSlots.HasNameSlot(stored.Line));
                return null;
            }
            return filled;
        }

        // 견본의 이름 칸에 자리 표시를 넣은 글 (나머지 칸은 이 요청의 값). 이름에 달린 판정을 이름 값과 상관없이 볼 때 쓴다
        private static string NeutralName(string template, SlotValues actual)
        {
            return NpcLineSlots.Fill(template, actual.WithSpiritName(NpcNaming.Placeholder));
        }

        /// <summary>그 상황으로 보관된 대사 수 (오래된 것은 먼저 버린다).</summary>
        public int Count(ReactionRequest request)
        {
            return Count(request, null);
        }

        /// <summary>
        /// 이 요청이 꺼내 쓸 수 있는 수 — 꺼내기(TryTake)와 같은 판정(JudgeExact): recent 와 90% 이상 겹치거나 정화 부탁으로 나갈 대사에 부탁이 없으면 버리고 센다
        /// (꺼낼 때 어차피 버린다). 예전에는 겹침만 보아, 부탁 없는 흐려진 안부("몸이 많이 흐려졌어.")를 세어 로딩 화면이 '다 참'인데 빗나갔다 (Copilot 리뷰).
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
                    if (JudgeExact(live[i], request, recent).Verdict == Verdict.Usable)
                    {
                        usable++;
                    }
                    else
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
        /// 만든 대사를 넣는다. 성공한 결과이고, 보관함이 차지 않았고, 이미 있는 대사와 90% 이상 겹치지 않을 때만 넣고 true.
        /// </summary>
        public bool Add(ReactionRequest request, ReactionResult result)
        {
            if (request == null || result == null || !result.IsSuccess || string.IsNullOrEmpty(result.Line))
            {
                return false;
            }
            string key = KeyOf(request);
            lock (gate)
            {
                List<Entry> live = LiveForWrite(key);
                if (live.Count >= MaxPerKey)
                {
                    return false;
                }
                foreach (Entry entry in live)
                {
                    if (PromptAssembler.SimilarLine(result.Line, entry.Result.Line) != null)
                    {
                        return false;
                    }
                }
                live.Add(new Entry { Result = result, At = Now() });
                return true;
            }
        }

        /// <summary>
        /// 그 상황으로 미리 만든 대사 하나를 꺼낸다 (가장 먼저 만든 것부터). recent(이미 띄운 최근 대사)와 90% 이상 겹치는 것은 건너뛰고 버린다.
        /// 없으면 null.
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
                while (live.Count > 0)
                {
                    Judged judged = JudgeExact(live[0], request, recent);
                    live.RemoveAt(0); // 쓰든 버리든 뺀다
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
        /// 파일에서 읽은 칸 있는 대사를 넣는다. 지난 것(TemplateMaxAge)·꽉 찬 칸·이미 있는 대사와 90% 이상 겹치는 것은 넣지 않는다. 넣은 수를 돌려준다.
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
