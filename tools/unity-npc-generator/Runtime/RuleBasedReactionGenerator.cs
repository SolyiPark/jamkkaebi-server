using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Jamkkaebi.Npc
{
    /// <summary>
    /// 기본 대사로 반응을 만드는 생성기. 모델이 없어도 바로 돌아간다.
    ///
    /// <para>쓰는 곳: 클라이언트가 AI 없이 전체 흐름을 먼저 만들 때, 그리고 SLM 생성기가 시간 초과·실패했을 때와
    /// 저사양 기기에서 대신 쓴다. SLM 생성기와 같은 인터페이스라 바꿔 끼우면 된다.</para>
    ///
    /// <para>고르는 규칙</para>
    /// <list type="number">
    /// <item>손님 관람: 최근 30일에 RegularVisitorDays 번 이상 온 손님이면 단골 알아보기, 아니면 인사.</item>
    /// <item>그 밖에는 도깨비의 preferredActions 순서로 후보에서 고르고, 없으면 첫 후보.</item>
    /// <item>대상은 고른 후보의 첫 대상.</item>
    /// </list>
    ///
    /// <para>대사 규칙</para>
    /// <list type="bullet">
    /// <item>안부 답하기: 흐려짐·재봉인이면 관리 부탁(결과의 AsksCare 가 true, faded 풀에 없으면 fallback 의 faded 풀 — 평소 안부 풀로 내려가지 않는다), RecentCareDays 일 안에 관리를 받았으면 그 일을 떠올림, 아니면 평소 상태.</item>
    /// <item>이야기 듣기(늘 이 생성기가 맡는다 — SLM 은 이야기를 만들지 않는다): 페르소나 도깨비는 실화를 담은 이야기 대사(stories) 중 요청의 story_index 번째를 쓰고, 번호가 없으면
    /// StoryRotation 으로 돌려 가며 고른다 — 다 들려줄 때까지 같은 이야기를 반복하지 않는다. 페르소나 없는 도깨비는
    /// 자료 문장(verified_story)을 바꾸지 않고 그대로 싣고 앞뒤에 말투를 붙인다.</item>
    /// <item>관리하기 감사: 관리 뒤가 아직 선명이 아니면(재봉인 → 흐려짐) 덜 나은 감사 대사(partial)만 쓴다 — 일반 감사 대사에는 다 나았다는 말이 있다.</item>
    /// <item>끌려갈 때(struggle_protest · struggle_play)는 대사가 없다 — 행동만 고르고 Line 은 빈 글이다.</item>
    /// <item>같은 도깨비·같은 행동에서 바로 앞과 같은 대사는 피한다.</item>
    /// </list>
    /// </summary>
    public sealed class RuleBasedReactionGenerator : INpcReactionGenerator
    {
        /// <summary>이 일수 안에 관리를 받았으면 안부 답하기에서 그 관리를 떠올린다.</summary>
        public const int RecentCareDays = 3;

        /// <summary>최근 30일에 이만큼 이상 온 손님은 단골로 알아본다.</summary>
        public const int RegularVisitorDays = 2;

        /// <summary>관리 뒤에도 아직 선명이 아닐 때의 감사 대사 변형 (default_lines.json 의 thank_calm·thank_joyful "partial").</summary>
        public const string PartialCareVariant = "partial";

        /// <summary>
        /// 흐려짐·재봉인일 때의 안부 대사 변형 (default_lines.json 의 answer_status "faded") — 정화(관리) 부탁 대사다.
        /// 이 변형을 고르는 판정은 <see cref="NpcActions.AsksCare"/> 이고, 결과의 <see cref="ReactionResult.AsksCare"/> 도 같은 판정이다.
        /// </summary>
        public const string FadedStatusVariant = "faded";

        private const string VerifiedPrefix = "검수된 사실:";

        private readonly DefaultLineCatalog catalog;
        private readonly Random random;
        private readonly StoryRotation stories;
        private readonly object gate = new object();
        private readonly Dictionary<string, string> lastLines = new Dictionary<string, string>();

        public RuleBasedReactionGenerator(DefaultLineCatalog catalog) : this(catalog, new Random(), new StoryRotation())
        {
        }

        /// <param name="random">테스트에서 결과를 고정하려면 시드를 준 Random 을 넣는다.</param>
        public RuleBasedReactionGenerator(DefaultLineCatalog catalog, Random random)
                : this(catalog, random, new StoryRotation())
        {
        }

        /// <param name="stories">
        /// 요청에 story_index 가 없을 때 이야기를 돌려 가며 고르는 기록. 컨텍스트 구성기와 같은 것을 넘기면 들려준 기록을 함께 쓴다.
        /// </param>
        public RuleBasedReactionGenerator(DefaultLineCatalog catalog, Random random, StoryRotation stories)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException("catalog");
            }
            if (catalog.fallback == null)
            {
                throw new ArgumentException("기본 대사 카탈로그에 fallback 이 없다.", "catalog");
            }
            if (random == null)
            {
                throw new ArgumentNullException("random");
            }
            if (stories == null)
            {
                throw new ArgumentNullException("stories");
            }
            this.catalog = catalog;
            this.random = random;
            this.stories = stories;
            MaxLineLength = NpcOutputValidator.DefaultDeliveredFor;
        }

        /// <summary>
        /// 입력마다 띄울 대사 길이 한도(여유 포함). 칸(이름·닮은 것)을 채운 대사가 이보다 길면 쓰지 않는다. 기본은 출력 검사기의 기본 한도
        /// (NpcOutputValidator.DefaultDeliveredFor). 요청 관리자는 이 값을 바꾸지 않고 제 한도를 Generate(request, ct, maxLineLength) 로 넘긴다 —
        /// 생성기를 함께 쓰는 관리자마다 한도가 다를 수 있다.
        /// </summary>
        public Func<string, int> MaxLineLength { get; set; }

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

        /// <summary>미리 읽어 둘 것이 없다.</summary>
        public Task PrepareAsync(int relicId, CancellationToken ct)
        {
            return Task.FromResult(true);
        }

        public Task<ReactionResult> GenerateAsync(ReactionRequest request, CancellationToken ct)
        {
            return Task.FromResult(Generate(request, ct));
        }

        /// <summary>GenerateAsync 와 같다. 기다릴 것이 없어서 바로 돌려준다.</summary>
        public ReactionResult Generate(ReactionRequest request, CancellationToken ct)
        {
            return GenerateWithin(request, ct, null);
        }

        /// <summary>Generate 와 같되, 칸을 채운 대사의 길이 한도(여유 포함)를 maxLineLength 로 쓴다 (MaxLineLength 대신 — 요청 관리자가 제 한도를 넘긴다).</summary>
        public ReactionResult Generate(ReactionRequest request, CancellationToken ct, int maxLineLength)
        {
            return GenerateWithin(request, ct, maxLineLength);
        }

        // maxLineLength 가 null 이면 MaxLineLength(넣어 둔 한도 함수)를 쓴다. 그 함수는 요청 확인(없음·취소·후보 없음) 뒤 예외 경계 안에서, 길이를 볼 때(이름 짓기)만 읽는다 —
        // 함수가 던져도 실패 결과(Error)로 돌려주고, 이미 취소된 요청은 함수를 부르지 않고 Cancelled 다 (CodeRabbit 리뷰)
        private ReactionResult GenerateWithin(ReactionRequest request, CancellationToken ct, int? maxLineLength)
        {
            if (request == null)
            {
                return ReactionResult.Failed(null, FailReason.Error, ReactionSource.Rule);
            }
            if (ct.IsCancellationRequested)
            {
                return ReactionResult.Failed(request.RequestId, FailReason.Cancelled, ReactionSource.Rule);
            }
            if (request.Candidates == null || request.Candidates.Count == 0)
            {
                return ReactionResult.Failed(request.RequestId, FailReason.NoCandidate, ReactionSource.Rule);
            }

            // 계약상 생성기는 예외를 던지지 않는다. 데이터가 깨져 있어도 실패 결과로 돌려준다.
            try
            {
                SpiritLines spirit = catalog.Find(request.RelicId);
                ActionCandidate chosen = ChooseCandidate(request, spirit);
                string target = chosen.TargetIds != null && chosen.TargetIds.Count > 0
                        ? chosen.TargetIds[0]
                        : NpcTargets.None;
                // 끌려갈 때처럼 대사 없는 행동은 행동만 고르고 대사는 비운다 (말풍선 없이 애니메이션만)
                string line = NpcActions.IsSilent(chosen.ActionId) ? "" : ComposeLine(request, spirit, chosen.ActionId, maxLineLength);
                if (line == null || (line.Length == 0 && !NpcActions.IsSilent(chosen.ActionId)))
                {
                    return ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Rule);
                }
                return ReactionResult.Success(request.RequestId, chosen.ActionId, target, line, ReactionSource.Rule).WithCareAsk(request);
            }
            catch (Exception)
            {
                return ReactionResult.Failed(request.RequestId, FailReason.Error, ReactionSource.Rule);
            }
        }

        private static ActionCandidate ChooseCandidate(ReactionRequest request, SpiritLines spirit)
        {
            if (request.Input == NpcInputs.Visit)
            {
                int visits;
                // 같은 날 다시 온 손님은 날 수가 1이어도 단골 알아보기다 — 방문한 날의 "아까도"로 가른다 (NpcLineChecks.ReturningVisitor)
                bool regular = NpcLineChecks.ReturningVisitor(int.TryParse(request.FindFact(NpcFactKeys.VisitCount30d), out visits) ? visits : (int?)null,
                        request.FindFact(NpcFactKeys.VisitDays));
                ActionCandidate visitPick = FindCandidate(request.Candidates,
                        regular ? NpcActions.WanderRecall : NpcActions.WanderGreet);
                if (visitPick != null)
                {
                    return visitPick;
                }
            }

            if (spirit.preferredActions != null)
            {
                foreach (string preferred in spirit.preferredActions)
                {
                    ActionCandidate candidate = FindCandidate(request.Candidates, preferred);
                    if (candidate != null)
                    {
                        return candidate;
                    }
                }
            }
            return request.Candidates[0];
        }

        private static ActionCandidate FindCandidate(List<ActionCandidate> candidates, string actionId)
        {
            foreach (ActionCandidate candidate in candidates)
            {
                if (candidate != null && candidate.ActionId == actionId)
                {
                    return candidate;
                }
            }
            return null;
        }

        private string ComposeLine(ReactionRequest request, SpiritLines spirit, string actionId, int? maxLineLength)
        {
            if (actionId == NpcActions.TellStory)
            {
                string story = StoryLine(request, spirit);
                if (story != null)
                {
                    return story;
                }
            }

            if (actionId == NpcActions.LikeName)
            {
                return NameLine(request, spirit, maxLineLength);
            }

            string variant = actionId == NpcActions.AnswerStatus ? StatusVariant(request) : CareVariant(request, actionId);
            List<string> lines = variant == PartialCareVariant || variant == FadedStatusVariant
                    // 덜 나았을 때는 일반 감사 풀("약속대로 깨끗해졌네")로 내려가지 않는다 — 다 나은 것처럼 말하게 된다.
                    // 흐려진 안부도 평소 안부 풀로 내려가지 않는다 — 결과가 정화 부탁(AsksCare)이라고 하는데 부탁이 없는 대사가 된다
                    ? spirit.FindLines(actionId, variant) ?? catalog.fallback.FindLines(actionId, variant)
                    : spirit.FindLines(actionId, variant)
                            ?? spirit.FindLines(actionId, "")
                            ?? catalog.fallback.FindLines(actionId, variant)
                            ?? catalog.fallback.FindLines(actionId, "");
            if (lines == null)
            {
                return null;
            }
            return Pick(request.RelicId + ":" + actionId + ":" + variant, lines, request.RecentLines);
        }

        /// <summary>
        /// 이름 짓기: 그 이름에서 기뻐할 거리(name_hook)의 풀을 먼저, 없으면 바뀐 꼴(name_change: first · rename · restore)의 풀을 쓴다.
        /// 풀에는 이름 칸({이름}{조사:이라는}) 대사와 이름 없는 대사가 함께 있다 (2026-12-10). 부를 수 있는 이름(spirit_name 사실이 있음)이면 이름 칸 대사만 써서
        /// 받은 이름에 바로 반응하고("야호, 보리라니 진짜 멋지다!"), 부를 수 없는 이름이면 칸을 채우지 못해 이름 없는 대사를 쓴다.
        /// 미리 만든 대사가 없거나 모델이 실패했을 때 나가는 대사라, 이름을 받은 순간에 그 이름을 말해야 한다.
        /// </summary>
        private string NameLine(ReactionRequest request, SpiritLines spirit, int? maxLineLength)
        {
            Func<string, int> limitOf = MaxLineLength;
            int limit = maxLineLength ?? (limitOf != null ? limitOf(request.Input) : int.MaxValue);
            string change = request.FindFact(NpcFactKeys.NameChange);
            if (Array.IndexOf(NpcNaming.Changes, change) < 0)
            {
                change = NpcNaming.First;
            }
            string hook = request.FindFact(NpcFactKeys.NameHook);
            string variant = hook != null && Array.IndexOf(NpcNaming.Hooks, hook) >= 0
                    && (spirit.FindLines(NpcActions.LikeName, hook) ?? catalog.fallback.FindLines(NpcActions.LikeName, hook)) != null ? hook : change;
            // 풀을 이 차례로 본다 — 앞 풀에 한도 안에 드는 대사가 하나도 없으면 다음 풀로 (CodeRabbit 리뷰: 긴 이름이면 거리 풀의 대사가 모두 넘어, 맞는 대사가 있는
            // 바뀐 꼴 풀을 보지 않고 아무것도 띄우지 않았다). 거리 풀에 쓸 대사가 있으면 그것이 먼저다
            var order = new[]
            {
                new KeyValuePair<string, List<string>>(variant, spirit.FindLines(NpcActions.LikeName, variant)),
                new KeyValuePair<string, List<string>>(change, spirit.FindLines(NpcActions.LikeName, change)),
                new KeyValuePair<string, List<string>>(variant, catalog.fallback.FindLines(NpcActions.LikeName, variant)),
                new KeyValuePair<string, List<string>>(change, catalog.fallback.FindLines(NpcActions.LikeName, change)),
                new KeyValuePair<string, List<string>>(NpcNaming.First, catalog.fallback.FindLines(NpcActions.LikeName, NpcNaming.First))
            };
            SlotValues actual = SlotValues.FromRequest(request);
            var seen = new List<List<string>>(order.Length);
            foreach (KeyValuePair<string, List<string>> pool in order)
            {
                if (pool.Value == null || seen.Contains(pool.Value))
                {
                    continue;
                }
                seen.Add(pool.Value);
                List<string> usable = NameLinesWithin(pool.Value, actual, limit);
                if (usable.Count > 0)
                {
                    return Pick(request.RelicId + ":" + NpcActions.LikeName + ":" + pool.Key, usable, request.RecentLines);
                }
            }
            return null;
        }

        // 풀의 대사에 칸을 채워 한도(maxLineLength) 안에 드는 것만. 받은 이름을 넣은 대사(이름 칸)가 있으면 그것만 (2026-12-10).
        // 닮음 풀은 닮은 것 칸("내 {닮은것}{것조사:이랑} 꼭 닮은 이름이야!")으로 그 이름이 닮은 것을 말한다 (2026-12-09 세 번째) — 채울 수 없는 대사(닮은 것이 없음)는 뺀다.
        // 채운 뒤 길이를 본다 — 긴 이름(이모지 여럿 등)을 넣으면 한도를 넘었다 (Copilot 리뷰)
        private static List<string> NameLinesWithin(List<string> lines, SlotValues actual, int maxLineLength)
        {
            var filled = new List<string>(lines.Count);
            var named = new List<string>(lines.Count);
            foreach (string line in lines)
            {
                string text = NpcLineSlots.Fill(line, actual);
                if (!string.IsNullOrEmpty(text) && text.Length <= maxLineLength)
                {
                    filled.Add(text);
                    if (NpcLineSlots.HasNameSlot(line))
                    {
                        named.Add(text);
                    }
                }
            }
            return named.Count > 0 ? named : filled;
        }

        private string StoryLine(ReactionRequest request, SpiritLines spirit)
        {
            if (spirit.stories != null && spirit.stories.Count > 0)
            {
                // 요청이 정한 번호(SLM 과 같은 실화)를 따르고, 없으면 돌려 가며 고른다
                int index;
                if (!int.TryParse(request.FindFact(NpcFactKeys.StoryIndex), out index)
                        || index < 0 || index >= spirit.stories.Count)
                {
                    index = stories.Next(request.RelicId, spirit.stories.Count);
                }
                return spirit.stories[index];
            }
            return Story(spirit, request.FindFact(NpcFactKeys.VerifiedStory));
        }

        /// <summary>
        /// 페르소나 없는 도깨비의 이야기. 자료 문장은 고치지 않고 그대로 싣는다. 어미를 도깨비 말투로 바꾸려 하면 '공예다고' 같은 비문이 생기고,
        /// 사실이 조금이라도 바뀔 수 있다. 말투는 앞뒤에 붙인 말로 낸다.
        /// </summary>
        private static string Story(SpiritLines spirit, string fact)
        {
            if (string.IsNullOrEmpty(fact))
            {
                return null;
            }
            string body = fact.Trim();
            if (body.StartsWith(VerifiedPrefix, StringComparison.Ordinal))
            {
                body = body.Substring(VerifiedPrefix.Length).Trim();
            }
            body = body.TrimEnd('.', ' ');
            if (body.Length == 0)
            {
                return null;
            }
            return (spirit.storyPrefix ?? "") + body + "." + (spirit.storyTail ?? "");
        }

        /// <summary>
        /// 관리하기 감사 대사의 변형. 관리 결과(care_result "관리 전→관리 뒤")의 관리 뒤가 선명이 아니면(보통 난이도로 재봉인 → 흐려짐)
        /// partial — 아직 덜 나은 감사 대사만 쓴다. 그 밖(선명, 결과 모름)은 일반 감사 대사.
        /// </summary>
        public static string CareVariant(ReactionRequest request, string actionId)
        {
            if (actionId != NpcActions.ThankCalm && actionId != NpcActions.ThankJoyful)
            {
                return "";
            }
            string result = request.FindFact(NpcFactKeys.CareResult);
            if (string.IsNullOrEmpty(result))
            {
                return "";
            }
            int arrow = result.LastIndexOf('→');
            string after = (arrow >= 0 ? result.Substring(arrow + 1) : result).Trim();
            return after.Length == 0 || NpcClarity.Normalize(after) == NpcClarity.Clear ? "" : PartialCareVariant;
        }

        private static string StatusVariant(ReactionRequest request)
        {
            if (NpcActions.AsksCare(request, NpcActions.AnswerStatus))
            {
                return FadedStatusVariant;
            }
            int days;
            if (int.TryParse(request.FindFact(NpcFactKeys.LastCareDaysAgo), out days) && days <= RecentCareDays)
            {
                return "recent_care";
            }
            return "default";
        }

        // 그 도깨비가 최근에 띄운 대사(request.RecentLines)와 같은 대사를 먼저 피하고, 그 안에서 같은 도깨비·같은 행동의
        // 바로 앞 대사를 피한다. 바로 앞 대사를 먼저 빼면 [A, B] 에서 앞 대사 A 를 빼고 남은 B 가 최근 대사라 B 를 또 띄웠다.
        // 최근 대사와 다 겹치면 바로 앞과 다른 것, 그것도 없으면 아무거나 쓴다
        private string Pick(string key, List<string> lines, List<string> recent)
        {
            lock (gate)
            {
                string last;
                lastLines.TryGetValue(key, out last);
                List<string> pool = lines.Where(line => !NpcLineChecks.FindSimilar(line, recent).HasValue).ToList();
                if (pool.Count == 0)
                {
                    pool = lines;
                }
                List<string> notLast = pool.Where(line => line != last).ToList();
                if (notLast.Count > 0)
                {
                    pool = notLast;
                }
                string picked = pool[random.Next(pool.Count)];
                lastLines[key] = picked;
                return picked;
            }
        }
    }
}
