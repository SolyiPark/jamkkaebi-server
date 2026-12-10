using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Jamkkaebi.Npc
{
    /// <summary>서버가 넘겨주는 값 중 대사에 들어가는 것. 미리 만들 때는 견본, 요청 때는 실제 값이다.</summary>
    public sealed class SlotValues
    {
        /// <summary>서버 시각의 시간대(새벽·아침·오전·낮·저녁·밤). 탭 인사에만 있다.</summary>
        public string TimeWord { get; set; }

        /// <summary>플레이어를 부르는 말 — 친밀도에 따라 '발굴자' 또는 닉네임(ReactionRequest.AddressName).</summary>
        public string Address { get; set; }

        /// <summary>최근 30일 방문한 날 수. 손님 장면에만 있다.</summary>
        public int? VisitCount { get; set; }

        /// <summary>마지막 관리(정화)가 며칠 전인지 (사실 last_care_days_ago). 주인 장면의 안부·관리에만 있다.</summary>
        public int? CareDays { get; set; }

        /// <summary>이름 짓기에서 부르는 이름 (사실 spirit_name). 이름 짓기 반응에만 있다. 미리 만들 때는 견본 이름(NpcContextBuilder.PrefetchNamingTemplates)이다.</summary>
        public string SpiritName { get; set; }

        /// <summary>이름 짓기의 닮음 거리에서 그 이름이 닮은 것 (사실 name_echo, "구름 무늬"·"까만 옻칠"). 칸 만들기가 그 낱말을 견본 이름의 조각으로 보지 않게 쓴다.</summary>
        public string EchoThing { get; set; }

        public static SlotValues FromRequest(ReactionRequest request)
        {
            int count;
            int days;
            string visits = request.FindFact(NpcFactKeys.VisitCount30d);
            string care = request.FindFact(NpcFactKeys.LastCareDaysAgo);
            return new SlotValues
            {
                TimeWord = request.FindFact(NpcFactKeys.TimeOfDay),
                Address = request.AddressName,
                VisitCount = visits != null && int.TryParse(visits, out count) ? count : (int?)null,
                CareDays = care != null && int.TryParse(care, out days) ? days : (int?)null,
                SpiritName = request.FindFact(NpcFactKeys.SpiritName),
                EchoThing = request.FindFact(NpcFactKeys.NameEcho)
            };
        }

        /// <summary>
        /// 정해 둔 값 (<see cref="NpcLineSlots.FillNeutral"/>): 이름은 자리 표시, 호칭은 친밀하지 않은 상대의 호칭. 요청마다 다른 값에 판정이 달리지 않게
        /// 견본의 글만으로 볼 때 쓴다 — 이름 검사(고마워뿐·'이름'이라는 말)는 자리 표시를 이름으로, '발굴자'를 부르는 말로 알고 뺀다.
        /// 시간대·횟수·날 수·닮은 것은 그 검사가 읽지 않는 낱말(숫자·때·사물)이라 아무 값이나 같다.
        /// </summary>
        public static SlotValues Neutral
        {
            get
            {
                // 값은 바꿀 수 있는 속성이라 부를 때마다 새로 만든다
                return new SlotValues
                {
                    TimeWord = "낮", Address = NpcAddress.Stranger, VisitCount = 1, CareDays = 1, SpiritName = NpcNaming.Placeholder, EchoThing = "것"
                };
            }
        }
    }

    /// <summary>
    /// 미리 만든 대사 중 서버 값(시간대·호칭·방문 횟수)에 달린 말을 <b>변수 칸</b>으로 남겨 두고, 서버 값이 오자마자 칸에 넣어 대사를 완성한다.
    /// 서버 값을 기다리지 않고 미리 만들 수 있고, 시간대가 바뀌거나 닉네임·방문 횟수가 달라져도 같은 대사를 다시 쓸 수 있다.
    ///
    /// <para>칸: <c>{시간대}</c>(아침에→저녁에), <c>{호칭}</c>(발굴자→닉네임), <c>{호칭아}</c>(부르는 말 "발굴자"/"도윤아"), <c>{횟수}</c>("7번"),
    /// <c>{날수}</c>(마지막 관리 "9일 만이야"·"9일 전" → 실제 날 수), <c>{이름}</c>(이름 짓기에서 지어 준 이름 — 뒤의 조사는 <c>{조사:이라는}</c> 칸으로 남겨
    /// 채울 때 실제 이름의 받침에 맞게 고른다: "누리봄이라는" → "보리라는"·"별빛이라는").</para>
    ///
    /// <para>칸으로 만들 수 없는 대사는 보관하지 않는다(Slotify 가 null): 어제·사흘 전처럼 한글로 쓴 날짜, 마지막 관리가 아닌 날 수("3일 전"인데 견본은 5일),
    /// '일주일·열흘·보름·한 달·사흘'처럼 정해진 길이, "아침 일찍"처럼 시간대 뒤에 조사가 없는 말, 호칭 뒤에 조사가 바로 붙은 말("도윤이"), "세 번"처럼 한글 숫자.
    /// 이런 대사는 서버 값이 바뀌면 틀릴 수 있어서다.</para>
    ///
    /// <para>선명도(선명·흐려짐·재봉인)는 칸으로 만들지 않는다 — 낱말 하나가 아니라 무슨 말을 할지(고마움·닦아 달라는 부탁·깨워 줘서 고마움)를 정해서,
    /// 상태마다 따로 만들어 둔다(NpcLineCache.TemplateKeyOf 의 열쇠에 남는다).</para>
    /// </summary>
    public static class NpcLineSlots
    {
        public const string TimeSlot = "{시간대}";
        public const string AddressSlot = "{호칭}";
        public const string AddressVocativeSlot = "{호칭아}";
        public const string CountSlot = "{횟수}";
        public const string DaysSlot = "{날수}";
        public const string NameSlot = "{이름}";
        public const string ThingSlot = "{닮은것}";

        // 닮은 것 뒤 조사 칸 — 이름의 조사 칸과 따로 둔다(채울 때 받침을 보는 낱말이 다르다)
        private const string ThingParticleSlotPrefix = "{것조사:";

        // 이름 뒤 조사 칸 "{조사:이라는}" — 받침 있는 꼴로 적어 두고 채울 때 실제 이름에 맞는 꼴을 고른다
        private const string ParticleSlotPrefix = "{조사:";

        // 받침에 따라 꼴이 바뀌는 조사: { 받침 있을 때, 받침 없을 때 }. '으로'는 받침 ㄹ 뒤에서 '로'다
        private static readonly string[][] NameParticles =
        {
            new[] { "이라는", "라는" }, new[] { "이라고", "라고" }, new[] { "이라니", "라니" }, new[] { "이라서", "라서" }, new[] { "이라면", "라면" },
            new[] { "이에요", "예요" }, new[] { "이잖아", "잖아" }, new[] { "이구나", "구나" }, new[] { "이었어", "였어" }, new[] { "이라", "라" },
            new[] { "이야", "야" }, new[] { "이랑", "랑" }, new[] { "이네", "네" }, new[] { "이지", "지" }, new[] { "이고", "고" }, new[] { "으로", "로" },
            new[] { "이", "가" }, new[] { "은", "는" }, new[] { "을", "를" }, new[] { "과", "와" }, new[] { "아", "야" }
        };

        // 받침과 상관없는 조사 — 그대로 둔다
        private static readonly string[] NameInvariantParticles = { "처럼", "같이", "보다", "까지", "부터", "한테", "에게", "에서", "에", "의", "도", "만" };

        private const string NameQuotes = "'\"‘’“”";

        private static readonly Regex DayRef = new Regex("어제|그제|그저께|엊그제|이틀 ?전|사흘 ?전|나흘 ?전|닷새 ?전|[0-9]+ ?일 ?전|하루 ?전|지난 ?주|저번 ?주|[0-9]+ ?주", RegexOptions.CultureInvariant);
        private static readonly Regex TimeWord = new Regex("(?<![가-힣])(새벽|아침|오전|낮|저녁|밤)", RegexOptions.CultureInvariant);
        private static readonly Regex KoreanCount = new Regex("(한|두|세|네|다섯|여섯|일곱|여덟|아홉|열) ?번", RegexOptions.CultureInvariant);
        private static readonly Regex AnyCount = new Regex("([0-9]+) ?번", RegexOptions.CultureInvariant);
        private static readonly Regex AnyDays = new Regex("[0-9]+ ?일", RegexOptions.CultureInvariant);
        // 정해진 길이를 한글로 말한 것 — 날 수 칸에 넣을 수 없어 실제 날 수와 어긋날 수 있다 ("일주일 만이야"를 12일 만에 쓰면 틀린다)
        private static readonly Regex FixedSpan = new Regex("일주일|열흘|보름(?!달)|한 ?달|이틀|사흘|나흘|닷새|엿새|여드레|아흐레", RegexOptions.CultureInvariant);

        // 시간대 뒤에 와도 되는 조사 (여섯 낱말 모두 받침으로 끝나 같은 조사를 쓴다). 긴 것부터
        private static readonly string[] TimeParticles = { "에는", "이라서", "이라고", "이구나", "부터", "마다", "까지", "이라", "이야", "이네", "이군", "에", "엔", "도", "이" };

        private static readonly Dictionary<string, string[]> AllowedTimeWords = new Dictionary<string, string[]>
        {
            { "새벽", new[] { "새벽", "밤" } }, { "아침", new[] { "아침", "새벽", "오전" } }, { "오전", new[] { "오전", "아침", "낮" } },
            { "낮", new[] { "낮" } }, { "저녁", new[] { "저녁" } }, { "밤", new[] { "밤", "저녁" } }
        };

        public static bool HasSlots(string line)
        {
            return !string.IsNullOrEmpty(line) && line.IndexOf('{') >= 0
                    && (line.Contains(TimeSlot) || line.Contains(AddressSlot) || line.Contains(AddressVocativeSlot) || line.Contains(CountSlot) || line.Contains(DaysSlot)
                        || line.Contains(NameSlot) || line.Contains(ThingSlot));
        }

        /// <summary>이름 짓기의 이름 칸(<c>{이름}</c>)이 있는지. 이름은 칸으로 안다 — 채운 글에서 이름을 찾으면 닮은 것('내 날개')·모델이 쓴 낱말과 섞인다.</summary>
        public static bool HasNameSlot(string line)
        {
            return line != null && line.Contains(NameSlot);
        }

        /// <summary>닮은 것 칸({닮은것})이 있는 대사인지 — 닮은 이름에는 닮은 것을 칸으로 말한 견본만 쓴다 (NpcLineCache, 2026-12-09).</summary>
        public static bool HasThingSlot(string line)
        {
            return line != null && line.Contains(ThingSlot);
        }

        /// <summary>대사에 들어 있는 칸의 이름 ("시간대·호칭" 꼴). 없으면 빈 글.</summary>
        public static string SlotNames(string line)
        {
            var names = new List<string>();
            if (line != null && line.Contains(TimeSlot)) names.Add("시간대");
            if (line != null && (line.Contains(AddressSlot) || line.Contains(AddressVocativeSlot))) names.Add("호칭");
            if (line != null && line.Contains(CountSlot)) names.Add("횟수");
            if (line != null && line.Contains(DaysSlot)) names.Add("날수");
            if (line != null && line.Contains(NameSlot)) names.Add("이름");
            if (line != null && line.Contains(ThingSlot)) names.Add("닮은것");
            return string.Join("·", names.ToArray());
        }

        /// <summary>
        /// 만든 대사에서 견본 값(sample)에 달린 말을 칸으로 바꾼다. 칸으로 만들 수 없는 대사면 null (보관하지 않는다).
        /// 서버 값에 달린 말이 없는 대사는 그대로 돌려준다 (칸 없음).
        /// </summary>
        public static string Slotify(string line, SlotValues sample)
        {
            if (string.IsNullOrEmpty(line) || sample == null)
            {
                return null;
            }
            if (HasProtectMark(line))
            {
                return null;   // 아래에서 만든 칸을 가리는 글자(사용자 영역)가 대사에 있다 — 되돌릴 때 섞인다
            }
            // 이름(이름 짓기): 견본 이름과 뒤의 조사를 칸으로 — 다른 칸보다 먼저 (원래 이름 '밤바다'의 '밤'을 시간대로 읽지 않게)
            string text = SlotifyName(line, sample.SpiritName);
            if (text == null)
            {
                return null;
            }
            text = SlotifyThing(text, sample.EchoThing);
            // 닮은 것 칸은 '닮았다'·'어울린다'는 말이나 그 것과 이름을 잇는 말(ThingResembles)로만 쓴다 — 닮음 견본은 무엇을 닮았든 한 열쇠라, 그 것에 기대는 꾸밈("내 털처럼 보송한")은 '발톱'을 닮은 이름에 채우면
            // "내 발톱처럼 보송한"이 된다 (Copilot 리뷰). 닮은 것 뒤 가까이에 '닮'·'어울'이 없으면 보관하지 않는다. "내 리본이랑 잘 어울려"처럼
            // '어울'도 받는다 (2026-12-09) — 어느 것을 채우든 그 것과 닮았다·어울린다는 말은 맞는다
            if (!ThingOnlyResembles(text))
            {
                return null;
            }
            // 견본 이름의 조각이 칸 밖에 남으면 못 쓴다 — 닮은 것을 칸으로 바꾼 뒤에 본다. 닮은 것 전체("구름 무늬")만 칸이 되므로, 조각만 쓴 말("구름 같은 이름")은
            // 다른 것을 닮은 이름('날개별')에 채워도 '구름'이 남는다 (CodeRabbit 리뷰 — 예전에는 닮은 것의 낱말이면 조각이어도 통과시켰다)
            if (LeavesNameFragment(text, sample.SpiritName))
            {
                return null;
            }
            // 만든 칸은 아래의 칸 만들기가 건드리지 않게 가려 둔다 — 닉네임 '이름'이 "{이름}" 칸 속의 '이름'을 호칭으로 바꿔 "{{호칭}}"이 됐다 (CodeRabbit 리뷰)
            var made = new List<string>();
            text = Protect(text, made);
            // 0) 마지막 관리 날 수: 마지막 관리를 말하는 꼴에서만 견본 숫자를 칸으로 — 코드가 붙인 앞 문장("마지막 관리가 9일 전이었어"·"관리받은 지 9일이 지났어")과
            //    관리를 말하는 "9일 만에 닦아 줘서". "9일 만에 다시 만나서"·"9일 만이야"(만남의 간격)나 "9일 전에도 왔지?"(방문)는 숫자가 같아도 칸으로 만들지 않는다 —
            //    다른 날 수로 채우면
            //    없던 방문이 되는데 마지막 관리 사실과 같은 숫자라 기록 검사(RecordConflict)도 통과한다 (CodeRabbit 리뷰). 칸이 아닌 숫자는 아래 AnyDays 가 거른다
            if (sample.CareDays.HasValue)
            {
                string n = sample.CareDays.Value.ToString();
                text = NpcLineChecks.Cached("(?<=마지막 관리가 )" + n + "(?=일 전)|(?<=관리받은 지 )" + n + "(?=일이 지났)|(?<![0-9])" + n + "(?= ?일 ?만에 ?(?:닦|관리|깨워|깨어|씻|챙|돌봐|돌보))").Replace(text, DaysSlot);
            }
            if (DayRef.IsMatch(text) || KoreanCount.IsMatch(text) || AnyDays.IsMatch(text) || FixedSpan.IsMatch(text))
            {
                return null;
            }

            // 1) 시간대
            string[] allowed;
            bool known = sample.TimeWord != null && AllowedTimeWords.TryGetValue(sample.TimeWord.Trim(), out allowed);
            allowed = known ? AllowedTimeWords[sample.TimeWord.Trim()] : new string[0];
            var slotAt = new List<int>();
            var slotLen = new List<int>();
            foreach (Match m in TimeWord.Matches(text))
            {
                int after = m.Index + m.Length;
                int particle = ParticleLength(text, after);
                int end = after + particle;
                bool compound = particle == 0 && after < text.Length && IsHangul(text[after]);
                if (compound)
                {
                    continue; // 낮잠·밤바다·아침햇살처럼 다른 낱말의 일부
                }
                bool boundary = end >= text.Length || !IsHangul(text[end]);
                bool spaceThenWord = particle == 0 && after < text.Length && char.IsWhiteSpace(text[after]) && NextIsHangul(text, after);
                if (!boundary || spaceThenWord || Array.IndexOf(allowed, m.Groups[1].Value) < 0)
                {
                    return null; // "아침 일찍"처럼 조사가 없거나, 견본 시간대와 어긋나거나, 견본 시간대를 모른다
                }
                slotAt.Add(m.Index);
                slotLen.Add(m.Length);
            }
            for (int i = slotAt.Count - 1; i >= 0; i--)
            {
                text = text.Substring(0, slotAt[i]) + TimeSlot + text.Substring(slotAt[i] + slotLen[i]);
            }

            // 2) 호칭 (발굴자 또는 닉네임)
            if (!string.IsNullOrEmpty(sample.Address))
            {
                var address = new Regex("(?<![가-힣])" + Regex.Escape(sample.Address) + "(아|야)?", RegexOptions.CultureInvariant);
                bool unsafeUse = false;
                text = address.Replace(text, m =>
                {
                    int end = m.Index + m.Length;
                    if (end < text.Length && IsHangul(text[end]))
                    {
                        // 조사가 바로 붙은 호칭("도윤이")은 받침에 따라 조사가 달라져 칸으로 만들 수 없다. 단 '아·야'가 호칭 뒤 부르는 말이면 통과
                        unsafeUse = true;
                        return m.Value;
                    }
                    return m.Groups[1].Success ? AddressVocativeSlot : AddressSlot;
                });
                if (unsafeUse)
                {
                    return null;
                }
            }

            // 3) 방문 횟수 (숫자 + 번)
            foreach (Match m in AnyCount.Matches(text))
            {
                if (!sample.VisitCount.HasValue || m.Groups[1].Value != sample.VisitCount.Value.ToString())
                {
                    return null; // 견본 횟수가 아닌 숫자는 서버 값이 아니다 — 지어낸 말일 수 있다
                }
            }
            if (sample.VisitCount.HasValue)
            {
                text = NpcLineChecks.Cached("(?<![0-9])" + sample.VisitCount.Value + "(?= ?번)").Replace(text, CountSlot);
            }
            return Unprotect(text, made);
        }

        // 닮은 것 칸("{닮은것}" + 조사)마다 뒤 여섯 글자 안(문장·다른 칸을 넘지 않음)에 닮음·어울림이나 그 것과 이름을 잇는 말이 있는지 ("내 {닮은것}{것조사:이랑} 꼭 닮았어", "… 잘 어울려",
        // 2026-12-09 세 번째: "내 {닮은것}{것조사:을} 보고 지었구나?", "… 보니 그 이름이 생각났어?", "… 떠올라", "내 {닮은것}{것조사:이} 마음에 들었구나") — 어느 것을 채우든 맞는 말이다.
        // "내 털처럼 보송한"·"내 쿠키가 맛있었구나"는 그 것에 기대어 다른 것으로 채우면 어긋나 보관하지 않는다
        private static readonly Regex ThingResembles = new Regex(Regex.Escape(ThingSlot) + "(?:\\{것조사:[^{}]+\\}|처럼|같이|하고)?[^.!?…~{}]{0,6}?" + ThingLinkWords, RegexOptions.CultureInvariant);

        /// <summary>
        /// 닮은 것과 그 이름을 잇는 말: 닮음·어울림·떠올림·생각남·보고·마음에. 닮은 것 뒤 가까이에 있어야 한다 — 보관함 견본(위)과 모델 대사의 닮은 것 검사(NpcNaming.MissingThingIn)가 함께 쓴다.
        /// "밤하늘, 내 옻칠이 반짝여!"는 닮은 것을 말했지만 그 이름과 잇지 않는다 (CodeRabbit 리뷰)
        /// </summary>
        public const string ThingLinkWords = "(?:닮|어울|떠올|떠오|생각|보고|보니|보면|봤|마음에)";

        private static bool ThingOnlyResembles(string text)
        {
            int slots = 0;
            for (int at = text.IndexOf(ThingSlot, StringComparison.Ordinal); at >= 0; at = text.IndexOf(ThingSlot, at + ThingSlot.Length, StringComparison.Ordinal))
            {
                slots++;
            }
            return slots == 0 || ThingResembles.Matches(text).Count == slots;
        }

        // 만든 칸을 가리는 글자: 유니코드 사용자 영역(U+E000~). 대사에 나올 일이 없고, 한글·숫자 규칙에 닿지 않는다
        private const int ProtectMarkBase = 0xE000;
        private const int ProtectMarkLast = 0xF8FF;

        private static bool HasProtectMark(string line)
        {
            foreach (char c in line)
            {
                if (c >= ProtectMarkBase && c <= ProtectMarkLast)
                {
                    return true;
                }
            }
            return false;
        }

        private static string Protect(string text, List<string> made)
        {
            return SlotToken.Replace(text, match =>
            {
                made.Add(match.Value);
                return ((char)(ProtectMarkBase + made.Count - 1)).ToString();
            });
        }

        private static string Unprotect(string text, List<string> made)
        {
            for (int i = 0; i < made.Count; i++)
            {
                text = text.Replace(((char)(ProtectMarkBase + i)).ToString(), made[i]);
            }
            return text;
        }

        /// <summary>
        /// 칸에 실제 서버 값을 넣어 대사를 완성한다. 대사에 있는 칸에 넣을 값이 없으면 null (그 대사는 못 쓴다). 모르는 조사 칸이 남아도 null — 칸 글자를 띄우지 않는다.
        /// <para>칸은 한 번에 바꾼다: 넣은 값은 다시 읽지 않는다. 닉네임·이름은 사용자가 친 글이라 칸 모양 글자가 들 수 있다 — 칸마다 차례로 바꾸면
        /// 닉네임 '{이름}'이 지은 이름으로, 이름 '{닮은것}'이 닮은 것 칸으로 읽혔다 (2026-12-01 점검).</para>
        /// </summary>
        public static string Fill(string template, SlotValues actual)
        {
            if (string.IsNullOrEmpty(template) || !HasSlots(template))
            {
                return template;
            }
            bool missing = false;
            string text = SlotToken.Replace(template, match =>
            {
                string value = SlotValue(match.Value, actual);
                missing |= value == null;
                return value ?? match.Value;
            });
            return missing ? null : text;
        }

        /// <summary>
        /// 칸을 모두 정해 둔 값(<see cref="SlotValues.Neutral"/>)으로 채운 글. 칸이 없으면 그대로. 보관함이 견본을 버릴지(어느 요청에도 못 씀) 볼 때 쓴다 —
        /// 그 판정이 요청의 값을 읽으면 '모든 요청'에 대한 답이 아니다.
        /// </summary>
        public static string FillNeutral(string template)
        {
            return Fill(template, SlotValues.Neutral);
        }

        // 대사의 칸 하나 (조사 칸은 뒤의 꼴까지)
        private static readonly Regex SlotToken = new Regex("\\{(?:시간대|호칭아|호칭|횟수|날수|이름|닮은것|조사:[^{}]+|것조사:[^{}]+)\\}", RegexOptions.CultureInvariant);

        // 칸 하나에 넣을 값. 넣을 값이 없거나 모르는 조사 칸이면 null
        private static string SlotValue(string slot, SlotValues actual)
        {
            if (actual == null)
            {
                return null;
            }
            switch (slot)
            {
                case TimeSlot: return string.IsNullOrEmpty(actual.TimeWord) ? null : actual.TimeWord.Trim();
                case AddressSlot: return string.IsNullOrEmpty(actual.Address) ? null : actual.Address;
                case AddressVocativeSlot: return string.IsNullOrEmpty(actual.Address) ? null : Vocative(actual.Address);
                case CountSlot: return actual.VisitCount.HasValue ? actual.VisitCount.Value.ToString() : null;
                case DaysSlot: return actual.CareDays.HasValue ? actual.CareDays.Value.ToString() : null;
                case NameSlot: return Word(actual.SpiritName);
                case ThingSlot: return Word(actual.EchoThing);
            }
            if (slot.StartsWith(ParticleSlotPrefix, StringComparison.Ordinal))
            {
                return ParticleAfter(slot.Substring(ParticleSlotPrefix.Length, slot.Length - ParticleSlotPrefix.Length - 1), Word(actual.SpiritName));
            }
            if (slot.StartsWith(ThingParticleSlotPrefix, StringComparison.Ordinal))
            {
                return ParticleAfter(slot.Substring(ThingParticleSlotPrefix.Length, slot.Length - ThingParticleSlotPrefix.Length - 1), Word(actual.EchoThing));
            }
            return null;
        }

        private static string Word(string value)
        {
            string word = value == null ? null : value.Trim();
            return string.IsNullOrEmpty(word) ? null : word;
        }

        // 조사 칸의 꼴(받침 있는 꼴로 적은 "이라는")을 그 낱말의 받침에 맞게. 낱말이 없거나 모르는 꼴이면 null
        private static string ParticleAfter(string written, string word)
        {
            if (word == null)
            {
                return null;
            }
            foreach (string[] pair in NameParticles)
            {
                if (pair[0] == written)
                {
                    return ParticleFor(pair, FinalKind(word));
                }
            }
            return null;
        }

        // 닮음 견본이 닮은 것("구름 무늬")과 뒤의 조사를 칸으로. 다른 낱말의 일부("털어놓자면"의 '털')는 닮은 것을 말한 것이 아니라 그대로 둔다 — 이름과 달리 대사를 버리지 않는다
        private static string SlotifyThing(string line, string sampleThing)
        {
            string thing = sampleThing == null ? null : sampleThing.Trim();
            if (string.IsNullOrEmpty(thing))
            {
                return line;
            }
            int kind = FinalKind(thing);
            var particles = new List<string[]>(NameParticles);
            particles.Sort((a, b) => ParticleFor(b, kind).Length.CompareTo(ParticleFor(a, kind).Length));
            var text = new System.Text.StringBuilder();
            int from = 0;
            int at = 0;
            while ((at = line.IndexOf(thing, at, StringComparison.Ordinal)) >= 0)
            {
                int next = at + thing.Length;
                string particle = "";
                int used = 0;
                foreach (string[] pair in particles)
                {
                    string form = ParticleFor(pair, kind);
                    if (string.CompareOrdinal(line, next, form, 0, form.Length) == 0)
                    {
                        particle = ThingParticleSlotPrefix + pair[0] + "}";
                        used = form.Length;
                        break;
                    }
                }
                if (used == 0)
                {
                    foreach (string invariant in NameInvariantParticles)
                    {
                        if (string.CompareOrdinal(line, next, invariant, 0, invariant.Length) == 0)
                        {
                            particle = invariant;
                            used = invariant.Length;
                            break;
                        }
                    }
                }
                int end = next + used;
                bool partOfWord = (at > 0 && IsHangul(line[at - 1])) || (end < line.Length && IsHangul(line[end]));
                if (partOfWord)
                {
                    at = next;   // 다른 낱말의 일부 — 그대로 둔다
                    continue;
                }
                text.Append(line, from, at - from).Append(ThingSlot).Append(particle);
                from = end;
                at = end;
            }
            text.Append(line, from, line.Length - from);
            return text.ToString();
        }

        // 견본 이름과 뒤의 조사를 칸으로. 이름이 없으면 그대로. 이름이 다른 낱말에 붙었으면("새누리봄"·"누리봄스럽게"·모르는 조사) null.
        // 이름의 일부만 남은 말("누리 정말 좋아")은 닮은 것까지 칸으로 바꾼 뒤 LeavesNameFragment 가 본다
        private static string SlotifyName(string line, string sampleName)
        {
            string name = sampleName == null ? null : sampleName.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return line;
            }
            int kind = FinalKind(name);
            var particles = new List<string[]>(NameParticles);
            particles.Sort((a, b) => ParticleFor(b, kind).Length.CompareTo(ParticleFor(a, kind).Length));
            var text = new System.Text.StringBuilder();
            int from = 0;
            int at;
            while ((at = line.IndexOf(name, from, StringComparison.Ordinal)) >= 0)
            {
                if (at > 0 && IsHangul(line[at - 1]))
                {
                    return null;
                }
                int next = at + name.Length;
                string quote = next < line.Length && NameQuotes.IndexOf(line[next]) >= 0 ? line[next].ToString() : "";
                next += quote.Length;
                string particle = "";
                int used = 0;
                foreach (string[] pair in particles)
                {
                    string form = ParticleFor(pair, kind);
                    if (string.CompareOrdinal(line, next, form, 0, form.Length) == 0)
                    {
                        particle = ParticleSlotPrefix + pair[0] + "}";
                        used = form.Length;
                        break;
                    }
                }
                if (used == 0)
                {
                    foreach (string invariant in NameInvariantParticles)
                    {
                        if (string.CompareOrdinal(line, next, invariant, 0, invariant.Length) == 0)
                        {
                            particle = invariant;
                            used = invariant.Length;
                            break;
                        }
                    }
                }
                int end = next + used;
                if (end < line.Length && IsHangul(line[end]))
                {
                    return null;
                }
                text.Append(line, from, at - from).Append(NameSlot).Append(quote).Append(particle);
                from = end;
            }
            text.Append(line, from, line.Length - from);
            return text.ToString();
        }

        // 칸 밖에 견본 이름의 두 글자 조각이 남았는지 ("누리 정말 좋아" — 채우면 견본의 조각이 남는다)
        private static bool LeavesNameFragment(string text, string sampleName)
        {
            string name = sampleName == null ? null : sampleName.Trim();
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            string outside = SlotToken.Replace(text, "");
            for (int i = 0; i + 1 < name.Length; i++)
            {
                if (IsHangul(name[i]) && IsHangul(name[i + 1]) && outside.Contains(name.Substring(i, 2)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 낱말 끝 받침: 0 = 없음, 1 = 있음, 2 = ㄹ. 숫자는 읽는 소리로(1 일·3 삼·6 육·7 칠·8 팔·0 영), 영문 등은 받침 없음으로 본다. 빈 글·null 은 0.
        /// <para>패키지에서 <b>낱말</b>(이름·닉네임·호칭·닮은 것) 뒤에 붙는 조사·부르는 말을 고르는 곳은 모두 이것(과 HasFinal·HasRieulFinal·Particle·Vocative)만 쓴다 (2026-12-10).
        /// 곳마다 한글 받침만 보는 규칙을 따로 두어, 같은 이름에 할 일은 "날개1가"·이름 칸은 "날개1이"로 어긋났다(CodeRabbit 리뷰) — 닉네임 '도윤7'도 부르는 말·조사 고치기·틀린 조사 검사가
        /// 저마다 달랐다. run.py 의 final_kind 와 같고, Verify(CheckFinalRule)가 이 규칙을 쓰는 모든 곳과 run.py 가 같은 답을 내는지 본다.
        /// 낱말 <b>안</b>의 글자를 보는 형태 규칙(용언 활용 등)은 한글 글자만 다루므로 따로 둔다.</para>
        /// </summary>
        internal static int FinalKind(string word)
        {
            if (string.IsNullOrEmpty(word))
            {
                return 0;
            }
            char last = word[word.Length - 1];
            if (IsHangul(last))
            {
                int final = (last - 0xAC00) % 28;
                return final == 0 ? 0 : final == 8 ? 2 : 1;
            }
            switch (last)
            {
                case '1': case '7': case '8': return 2;
                case '0': case '3': case '6': return 1;
                default: return 0;
            }
        }

        /// <summary>
        /// 낱말 뒤 조사의 꼴: 받침이 있으면 withFinal, 없으면 withoutFinal ('으로'는 받침 ㄹ 뒤에서 '로'). 받침은 이름 칸을 채울 때와 같은 규칙(FinalKind)으로 읽는다 —
        /// 숫자는 읽는 소리로('날개1' → 일 → "날개1이"), 영문 등은 받침 없음. 패키지 안에서 조사를 붙이는 곳(할 일·상황 문장, NpcNaming)은 모두 이것을 쓴다 —
        /// 예전에 NpcNaming 이 한글 받침만 보는 규칙을 따로 두어, 같은 이름에 프롬프트의 할 일은 "날개1가"·이름 칸은 "날개1이"로 어긋났다 (CodeRabbit 리뷰, 2026-12-10).
        /// </summary>
        internal static string Particle(string word, string withFinal, string withoutFinal)
        {
            string trimmed = word == null ? "" : word.Trim();
            if (trimmed.Length == 0)
            {
                return withoutFinal;
            }
            return ParticleFor(new[] { withFinal, withoutFinal }, FinalKind(trimmed));
        }

        private static string ParticleFor(string[] pair, int kind)
        {
            if (kind == 0)
            {
                return pair[1];
            }
            return kind == 2 && pair[0] == "으로" ? "로" : pair[0];
        }

        /// <summary>부르는 말: '발굴자'는 그대로, 닉네임은 받침에 따라 '아'·'야'를 붙인다 ("도윤아", "하늘아", "미소야").</summary>
        public static string Vocative(string address)
        {
            return address == NpcAddress.Stranger ? address : address + VocativeSuffix(address);
        }

        /// <summary>낱말 끝에 받침이 있는지 (FinalKind — 숫자는 읽는 소리).</summary>
        internal static bool HasFinal(string word)
        {
            return FinalKind(word) != 0;
        }

        /// <summary>낱말 끝 받침이 ㄹ 인지 (FinalKind — '으로'가 아니라 '로').</summary>
        internal static bool HasRieulFinal(string word)
        {
            return FinalKind(word) == 2;
        }

        private static string VocativeSuffix(string word)
        {
            return HasFinal(word) ? "아" : "야";
        }

        private static int ParticleLength(string text, int at)
        {
            foreach (string particle in TimeParticles)
            {
                if (string.CompareOrdinal(text, at, particle, 0, particle.Length) == 0)
                {
                    int end = at + particle.Length;
                    if (end >= text.Length || !IsHangul(text[end]))
                    {
                        return particle.Length;
                    }
                }
            }
            return 0;
        }

        private static bool NextIsHangul(string text, int whitespaceAt)
        {
            int i = whitespaceAt;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
            {
                i++;
            }
            return i < text.Length && IsHangul(text[i]);
        }

        private static bool IsHangul(char c)
        {
            return c >= '가' && c <= '힣';
        }
    }
}
