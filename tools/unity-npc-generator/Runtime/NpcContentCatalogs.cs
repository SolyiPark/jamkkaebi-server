using System;
using System.Collections.Generic;

namespace Jamkkaebi.Npc
{
    /// <summary>
    /// 도깨비 페르소나 (personas.json). 프롬프트 조립기가 쓴다.
    /// JsonUtility 로 읽을 수 있게 public 필드와 List 만 쓴다. 필드 이름이 곧 JSON 키다.
    /// </summary>
    [Serializable]
    public sealed class PersonaCatalog
    {
        public string contentVersion;
        public List<Persona> personas = new List<Persona>();

        /// <summary>도깨비의 페르소나. 아직 없는 도깨비면 null.</summary>
        public Persona Find(int relicId)
        {
            if (personas != null)
            {
                foreach (Persona persona in personas)
                {
                    if (persona != null && persona.relicId == relicId)
                    {
                        return persona;
                    }
                }
            }
            return null;
        }
    }

    [Serializable]
    public sealed class Persona
    {
        public int relicId;
        public string name;
        public string origin;
        public string traits;
        public string values;
        public string toOwner;
        public string toVisitor;

        // 상황별 말투. 선택지에 맞는 것만 프롬프트에 싣는다
        public string emotionStyle;
        public string onCare;
        public string onStory;
        public string onRefuse;

        /// <summary>
        /// 캐릭터의 말씨(성격). 모든 도깨비가 반말이라 반말 규칙은 공통 규칙(PromptAssembler.RuleSpeech)에 있고, 여기에는 이 도깨비만의 말씨만 적는다.
        /// 금지할 말은 적지 않는다 — 작은 모델이 금지 목록의 말을 그대로 옮긴다. 어긋난 어미는 endingHint 로 거른다.
        /// </summary>
        public string speechStyle;

        /// <summary>
        /// 이 도깨비 자신의 것(몸·무늬·자개처럼 생김새). 대사에서 "네 자개"처럼 '네'라고 부르면 '내'로 고친다 — 자기 것을 상대의 것처럼 말하지 않게 한다.
        /// </summary>
        public List<string> ownThings = new List<string>();

        /// <summary>
        /// 이름 짓기의 생김새·성격 (2026-12-09): 아트의 생김새와 성격·좋아하는 것에서 고른 것과, 그것을 떠올리게 하는 이름 속 낱말.
        /// 지어 준 이름에 그 낱말이 들면 그 것을 닮은 이름으로 보고(NpcNaming.Hook — '밤바다'에게 '밤'이면 까만 옻칠) 그 것을 말한 대사만 쓴다(NpcNaming.MissingThingIn).
        /// 아무것도 닮지 않은 이름에는 싣지 않는다. 프롬프트에 목록째 싣지 않는다.
        /// </summary>
        public List<PersonaLook> looks = new List<PersonaLook>();

        public List<string> examples = new List<string>();

        /// <summary>상황별 곁들일 거리. 같은 상황이 거듭될 때 대사가 갈리도록 요청마다 하나씩 돌려 싣는다.</summary>
        public PersonaFlavors flavors = new PersonaFlavors();

        /// <summary>
        /// 실화 이야기 조각. 서버 realStory 를 이야기 한 번에 하나씩 쓰도록 나눈 것이고, 사실을 바꾸거나 보태지 않았다.
        /// 기본 대사(default_lines.json)의 stories 와 같은 순서다.
        /// </summary>
        public List<StoryPiece> stories = new List<StoryPiece>();

        /// <summary>어미 검사용. 프롬프트에는 싣지 않는다.</summary>
        public EndingHint endingHint;
    }

    /// <summary>
    /// 상황별 곁들일 거리 (personas.json 의 flavors). 성향·생김새에서 고른 짧은 이름씨다. 요청마다 ReactionRequest.Variation 번째
    /// 것을 프롬프트에 하나 싣는다 — 같은 상황이 거듭될 때 프롬프트가 같으면 작은 모델이 같은 대사를 내서다.
    /// </summary>
    /// <summary>
    /// 이름 짓기의 생김새·성격 하나 (personas.json 의 looks). thing 은 도깨비가 '내 …'로 말할 수 있는 제 것("까만 옻칠"·"비취 리본"·"구운 쿠키"),
    /// words 는 그것을 떠올리게 하는 이름 속 낱말("밤"·"까망"·"검정")이다.
    /// </summary>
    [Serializable]
    public sealed class PersonaLook
    {
        public string thing;
        public List<string> words = new List<string>();
    }

    [Serializable]
    public sealed class PersonaFlavors
    {
        public List<string> tap = new List<string>();     // 탭 인사
        public List<string> faded = new List<string>();   // 흐려짐·재봉인 안부
        public List<string> clear = new List<string>();   // 선명한 안부, 관리 감사
        public List<string> visit = new List<string>();   // 손님 관람

        /// <summary>PromptAssembler.FlavorKey 의 이름에 맞는 목록. 없으면 null.</summary>
        public List<string> For(string key)
        {
            switch (key)
            {
                case "tap": return tap;
                case "faded": return faded;
                case "clear": return clear;
                case "visit": return visit;
                default: return null;
            }
        }
    }

    [Serializable]
    public sealed class StoryPiece
    {
        /// <summary>대화 기억 요약에 쓰는 짧은 이름. 예: "암행어사".</summary>
        public string topic;

        /// <summary>이야기할 사실 한 문장. verified_story 사실의 값으로 넣는다.</summary>
        public string fact;

        /// <summary>사실을 확인한 곳 (공식 기록·백과사전·언론 주소, 서버 realStory). 프롬프트에는 싣지 않는다.</summary>
        public List<string> sources = new List<string>();

        /// <summary>
        /// 들려준 뒤 남길 대화 기억 요약. 다음 이야기 때 프롬프트에 실려, 모델이 지난 이야기를 다시 풀지 않고 이어 말하게 한다.
        /// </summary>
        public string MemorySummary()
        {
            return "주인에게 " + topic + " 이야기를 들려줬다";
        }
    }

    [Serializable]
    public sealed class EndingHint
    {
        public string label;
        public string pattern;
        public string notPattern;
        /// <summary>대사 어디에도 있으면 안 되는 말(정규식). 반말 도깨비의 '야'·'저', 주인을 '주인님' 아닌 말로 부르기 같은 것.</summary>
        public string bannedPattern;
    }

    /// <summary>행동 카탈로그 (actions.json).</summary>
    [Serializable]
    public sealed class ActionCatalog
    {
        public string contentVersion;
        public List<string> animations = new List<string>();
        public List<ActionDefinition> actions = new List<ActionDefinition>();

        public ActionDefinition Find(string id)
        {
            if (actions != null)
            {
                foreach (ActionDefinition action in actions)
                {
                    if (action != null && action.id == id)
                    {
                        return action;
                    }
                }
            }
            return null;
        }
    }

    [Serializable]
    public sealed class ActionDefinition
    {
        public string id;

        /// <summary>행동의 뜻. 프롬프트의 후보 목록에 그대로 싣는다.</summary>
        public string meaning;

        /// <summary>'할 일' 한 줄에 돌려 쓰는 뜻들 (인사 셋). 비면 meaning 을 쓴다. PromptAssembler.TaskMeaning 이 (번호 + 유물 번호)로 고른다.</summary>
        public List<string> meanings = new List<string>();

        /// <summary>Idle / Walking / Positive / Struggle</summary>
        public string animation;

        /// <summary>이 행동을 쓰는 선택지(NpcInputs).</summary>
        public List<string> inputs = new List<string>();

        /// <summary>후보 필터가 이 행동을 넣는 조건. 사람이 읽는 설명이다.</summary>
        public string condition;
    }
}
