using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Jamkkaebi.Npc
{
    /// <summary>
    /// 공통 금칙어 (forbidden.json). 대화의 목적이 플레이어의 애착 형성이라, 욕설뿐 아니라 상대를 밀어내거나
    /// 무시하는 지나친 퉁명스러움도 막는다. JsonUtility 로 읽을 수 있게 public 필드와 List 만 쓴다.
    /// </summary>
    [Serializable]
    public sealed class ForbiddenCatalog
    {
        public string contentVersion;
        public List<ForbiddenGroup> groups = new List<ForbiddenGroup>();
    }

    [Serializable]
    public sealed class ForbiddenGroup
    {
        /// <summary>profanity · insult · push_away · cold · threat</summary>
        public string id;

        public string label;

        /// <summary>
        /// 이 묶음이 이름(닉네임·도깨비 이름)에도 쓰이는지 (해로운 말: 욕설·비하·밀어내기·퉁명스러움·위협·낮춰 부르기). 서버가 이 묶음에 걸리는 이름을 저장하지 않고
        /// (ForbiddenWordFilter — 같은 파일을 읽는다), 도깨비는 이 묶음만 보고 지어 준 이름을 부를지 정한다 (NpcNaming.Usable). 나머지 묶음은 대사 품질용이다.
        /// </summary>
        public bool blocksNames;

        /// <summary>공백을 지우고 부분 문자열로 찾는 낱말.</summary>
        public List<string> words = new List<string>();

        /// <summary>공백을 지운 대사에 쓰는 정규식. 낱말로는 오탐이 나는 꼴(예: '놓아' 명령형)에 쓴다.</summary>
        public List<string> patterns = new List<string>();

        /// <summary>
        /// 따옴표가 열린 채로 끝난 대사도 이 묶음으로 거른다 (NpcLineChecks.QuoteOpen). 예전에는 따옴표 수가 홀수인 것만 정규식으로 걸러
        /// "안녕, “보러 와 줘서 ‘고마워!"(둘 다 열림)가 통과했다 (CodeRabbit 리뷰). run.py 의 forbidden_hits 와 같다.
        /// </summary>
        public bool unclosedQuote;
    }

    /// <summary>금칙어에 걸린 내용.</summary>
    public sealed class ForbiddenMatch
    {
        public ForbiddenMatch(string groupId, string label, string text) : this(groupId, label, text, false)
        {
        }

        public ForbiddenMatch(string groupId, string label, string text, bool blocksNames)
        {
            GroupId = groupId;
            Label = label;
            Text = text;
            BlocksNames = blocksNames;
        }

        public string GroupId { get; private set; }
        public string Label { get; private set; }

        /// <summary>걸린 말 (공백을 지운 꼴).</summary>
        public string Text { get; private set; }

        /// <summary>이름에도 쓰는 묶음(ForbiddenGroup.blocksNames)에서 걸렸는지.</summary>
        public bool BlocksNames { get; private set; }

        public override string ToString()
        {
            return Label + ":" + Text;
        }
    }

    /// <summary>
    /// 대사가 공통 금칙어에 걸리는지 본다. tools/npc-prompt-test/run.py 의 공통금칙어 검사와 같은 규칙이다
    /// (대사와 낱말의 공백을 지운 뒤 부분 문자열, patterns 는 정규식).
    ///
    /// <para>쓰는 곳: SLM 생성기의 응답 검사. 모델 대사가 걸리면 FailReason.InvalidOutput 으로 버리고 규칙 기반 생성기로
    /// 대신한다. 기본 대사는 Verify 에서 미리 이 필터를 통과하는지 확인한다.</para>
    /// </summary>
    public sealed class NpcLineFilter
    {
        private readonly List<Entry> entries = new List<Entry>();

        /// <summary>
        /// patterns 의 {ㄴ받침} 자리에 넣는 글자: 받침이 ㄴ인 한글 글자 399자. '-ㄴ다/-는다'(걷는다·온다) 동사 현재 평서형을 가린다.
        /// run.py 의 NIEUN_FINAL 과 같다.
        /// </summary>
        public static readonly string NieunFinal = BuildNieunFinal();

        private static string BuildNieunFinal()
        {
            var builder = new StringBuilder();
            for (int i = 0; i < 11172; i++)
            {
                if (i % 28 == 4)
                {
                    builder.Append((char)(0xAC00 + i));
                }
            }
            return builder.ToString();
        }

        public NpcLineFilter(ForbiddenCatalog catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException("catalog");
            }
            if (catalog.groups == null)
            {
                return;
            }
            foreach (ForbiddenGroup group in catalog.groups)
            {
                if (group == null)
                {
                    continue;
                }
                var entry = new Entry { Group = group };
                if (group.words != null)
                {
                    foreach (string word in group.words)
                    {
                        string core = Normalize(word);
                        if (core.Length > 0)
                        {
                            entry.Words.Add(core);
                        }
                    }
                }
                if (group.patterns != null)
                {
                    foreach (string pattern in group.patterns)
                    {
                        if (!string.IsNullOrEmpty(pattern))
                        {
                            entry.Patterns.Add(new Regex(pattern.Replace("{ㄴ받침}", NieunFinal), RegexOptions.CultureInvariant));
                        }
                    }
                }
                entries.Add(entry);
            }
        }

        /// <summary>금칙어가 없으면 true. 빈 대사도 true (길이 검사는 따로 한다).</summary>
        public bool IsAllowed(string line)
        {
            return Find(line) == null;
        }

        /// <summary>처음 걸린 금칙어. 없으면 null.</summary>
        public ForbiddenMatch Find(string line)
        {
            List<ForbiddenMatch> all = FindAll(line, true);
            return all.Count > 0 ? all[0] : null;
        }

        /// <summary>
        /// 이름에도 쓰는 묶음(blocksNames)에서 처음 걸린 금칙어. 없으면 null. 서버는 이 묶음에 걸리는 이름을 저장하지 않으므로,
        /// 서버를 거쳐 온 이름은 보통 걸리지 않는다 — 도깨비 쪽에서는 서버와 목록이 어긋났을 때를 막는 방어다.
        /// </summary>
        public ForbiddenMatch FindInName(string name)
        {
            foreach (ForbiddenMatch match in FindAll(name, false))
            {
                if (match.BlocksNames)
                {
                    return match;
                }
            }
            return null;
        }

        /// <summary>걸린 금칙어 전부. 시험·로그용.</summary>
        public List<ForbiddenMatch> FindAll(string line)
        {
            return FindAll(line, false);
        }

        /// <summary>따옴표가 열린 채로 끝난 대사의 걸린 내용 (ForbiddenGroup.unclosedQuote).</summary>
        public const string UnclosedQuoteText = "닫히지 않은 따옴표";

        /// <summary>공백(줄바꿈 포함)을 모두 지운다.</summary>
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            var builder = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (!char.IsWhiteSpace(c))
                {
                    builder.Append(c);
                }
            }
            return builder.ToString();
        }

        private List<ForbiddenMatch> FindAll(string line, bool firstOnly)
        {
            var found = new List<ForbiddenMatch>();
            string core = Normalize(line);
            if (core.Length == 0)
            {
                return found;
            }
            foreach (Entry entry in entries)
            {
                foreach (string word in entry.Words)
                {
                    if (core.IndexOf(word, StringComparison.Ordinal) >= 0)
                    {
                        found.Add(new ForbiddenMatch(entry.Group.id, entry.Group.label, word, entry.Group.blocksNames));
                        if (firstOnly)
                        {
                            return found;
                        }
                    }
                }
                foreach (Regex pattern in entry.Patterns)
                {
                    Match match = pattern.Match(core);
                    if (match.Success)
                    {
                        found.Add(new ForbiddenMatch(entry.Group.id, entry.Group.label, match.Value, entry.Group.blocksNames));
                        if (firstOnly)
                        {
                            return found;
                        }
                    }
                }
                if (entry.Group.unclosedQuote && NpcLineChecks.QuoteOpen(core, core.Length))
                {
                    found.Add(new ForbiddenMatch(entry.Group.id, entry.Group.label, UnclosedQuoteText, entry.Group.blocksNames));
                    if (firstOnly)
                    {
                        return found;
                    }
                }
            }
            return found;
        }

        private sealed class Entry
        {
            public ForbiddenGroup Group;
            public readonly List<string> Words = new List<string>();
            public readonly List<Regex> Patterns = new List<Regex>();
        }
    }
}
