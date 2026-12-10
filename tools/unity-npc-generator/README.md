# 도깨비 반응 생성기 (Unity용)

AI 반응 생성기의 클라이언트 쪽 코드다. 생성기 두 가지와 그 부품이 들어 있다.

- **규칙 기반 생성기:** 기본 대사로 반응(행동 + 대사)을 만든다. 모델 없이 바로 돌아간다.
  - 지금은 클라이언트가 AI 없이 상호작용 흐름 전체를 먼저 만들 때 쓴다.
  - 나중에는 SLM이 시간 초과·실패했을 때, 저사양 기기에서 AI를 껐을 때 대신 쓴다.
- **컨텍스트 구성기:** 게임 상태(서버 응답 + 기기의 대화 기억)를 반응 요청으로 바꾼다. 후보를 정하고, **가장 중요한 사실 하나를 상황 문장에 적고**, 관련 있는 사실·기억만 넣고, 실화를 돌려 가며 고른다.
- **요청 관리자:** 반응 요청을 받아 SLM 으로 만들어 보고, 안 되면(시간 초과·저사양 기기·모델 미준비·검사 실패 등) 기본 대사로 대신한다. 화면 종료·NPC 전환·새 요청으로 밀린 결과는 버린다. 도깨비를 탭해 확대할 때 그 도깨비의 시스템 프롬프트를 미리 읽혀 둔다(`PrepareAsync`). **게임 코드는 이것만 부르면 된다.**
- **이야기 듣기는 AI 로 만들지 않는다.** 2B 모델이 사실을 지어내거나 필요한 내용을 빼먹어서, 검수한 이야기 대사 3개(`default_lines.json` 의 `stories`)를 차례로 꺼내 쓴다.
- **SLM 생성기:** 프롬프트 조립 → 모델 호출 → 출력 검사를 하고, 검사를 통과한 반응만 돌려준다. 모델 런타임은 `INpcModelBackend` 로 감싸 끼운다 — 폰은 `LlmUnityModelBackend`, 에디터·개발은 `LmStudioModelBackend`.
- **LLMUnity 백엔드 (출시용):** 폰 안에서 모델을 돌리는 `INpcModelBackend`. LLMUnity(llama.cpp)로 모델을 올리고 내리며, 모든 LLMUnity 호출을 Unity 메인 스레드에서 한다. 실기기 시험 순서는 [DEVICE_TEST.md](DEVICE_TEST.md).
- **LM Studio 백엔드 (개발용):** PC의 LM Studio 서버에 HTTP로 붙는 `INpcModelBackend`. Unity 에디터에서 진짜 모델(기본 Kanana 1.5 2.1B)로 흐름 전체를 돌려 볼 때 쓴다.
- **출력 검사기:** 모델 출력의 JSON, 후보 포함 여부, 대사 길이, 줄바꿈, 금칙어, 자기 이름, 존댓말·반말 섞기, 최근 대사와 같은지를 확인한다. 길면 다 버리지 않고 제한 안에 드는 앞 문장만 남긴다. 관리 감사(두 문장까지 쓰는 대사)는 두 문장이 제한 안이면 둘 다 남긴다(2026-12-09, `KeepThanksSentences`). 인사말뿐인 인사("왔구나!", "어서 와.")는 버리지 않고 지금 상대를 부르는 말을 붙여 쓰고("왔구나, 하늘아!"), "어서 왔니?·왔군·왔다니" 같은 꼴은 모두 "어서 와"로 고친다(2026-11-26 기기 시험 ver8: 탭 인사 실패의 두 갈래). 기록과 어긋나는 꾸밈말 '오랜만에'는 지우지 않고 '이렇게'로 바꿔 넣는다("와, 오랜만에 찾아왔네." → "와, 이렇게 찾아왔네." — 지우기만 하면 "와, 찾아왔네."처럼 꾸밈말 자리가 빈 토막이 검사를 통과했다, `AbsenceToThisWay`). 바꿔 넣은 대사가 최근 대사와 같으면 '오늘'·'지금'으로 바꿔 다시 본다(2026-12-09). 걸리면 SLM 생성기가 곁들일 거리를 바꿔 한 번 더 만들고, 그래도 걸리면 `Failed(InvalidOutput)`.
- **프롬프트 조립기:** 요청 한 건을 SLM에 보낼 프롬프트로 만든다. `tools/npc-prompt-test/run.py`로 시험하며 다듬은 프롬프트와 **글자 하나까지 같은** 프롬프트를 만든다. 시스템 메시지는 도깨비마다 고정이라 llama.cpp 가 다시 읽지 않는다.
- **실화 돌리기(`StoryRotation`):** 이야기 듣기 때마다 도깨비의 실화 3개를 돌려 가며 고른다. 다 들려줄 때까지 같은 이야기를 반복하지 않는다.
- **공통 금칙어 필터(`NpcLineFilter`):** 욕설과 애착 형성을 해치는 말(밀어내기, 지나친 퉁명스러움 등)을 거른다. SLM 응답 검사에 쓴다.
- **이름 짓기 반응(`NpcNaming`):** 주인이 지어 준 이름이 서버에 저장되면 도깨비가 그 이름을 불러 기뻐한다. 관리 감사와 구분되게, 받은 이름을 입에 올리지 않거나 고맙다는 말뿐인 대사는 거른다(2026-12-08). 무엇을 기뻐할지(처음·바꿈·되돌림, 그 이름에서 기뻐할 거리)는 규칙이 정하고, 이름은 모델이 제 말로 부른다(프롬프트 사실 칸의 '받은 이름' — 코드가 붙이던 앞 문장은 뺐다). 아래 "이름 짓기 반응".

대화의 목적은 플레이어가 상호작용을 통해 도깨비에게 **정이 들게 하는 것**이다. 프롬프트·기본 대사·금칙어 모두 이 원칙을 따른다.

## 파일

| 파일 | 내용 |
|---|---|
| `Runtime/NpcReactionContract.cs` | 공통 계약: `INpcReactionGenerator`, 요청·결과 타입, 선택지·행동·사실 키 상수 |
| `Runtime/RuleBasedReactionGenerator.cs` | 규칙 기반 생성기 |
| `Runtime/DefaultLineCatalog.cs` | 기본 대사 데이터 타입 |
| `Runtime/PromptAssembler.cs` | 프롬프트 조립기 (`NpcPrompt`, `PromptOptions` 포함) |
| `Runtime/NpcContentCatalogs.cs` | 페르소나·행동 카탈로그 데이터 타입 |
| `Runtime/NpcContextBuilder.cs` | 컨텍스트 구성기 (`NpcContextInput`, `NpcContext` 포함) |
| `Runtime/NpcRequestManager.cs` | 요청 관리자 (`NpcResponse` 포함) |
| `Runtime/NpcLineCache.cs` | 미리 만들어 둔 대사 보관함 (`NpcLineCache`). 같은 상황에서 만든 대사만 꺼내 쓰게 하는 열쇠(`KeyOf` · `TemplateKeyOf`) 포함 |
| `Runtime/NpcLineSlots.cs` | 칸 있는 대사: 서버 값에 달린 말(시간대·호칭·횟수·날 수)을 칸으로 남기고 실제 값으로 채운다 (`SlotValues` 포함) |
| `Runtime/NpcLineStore.cs` | 미리 만든 대사 파일 (`INpcLineStore`, `NpcLineFileStore`, `NpcLineStoreFormat`). 앱을 다시 켜도 미리 만든 대사를 쓴다 |
| `Runtime/SlmReactionGenerator.cs` | SLM 생성기와 모델 런타임 자리(`INpcModelBackend`) |
| `Runtime/LlmUnityModelBackend.cs` | LLMUnity 백엔드의 핵심 (`LlmUnityOptions`, `ILlmUnityRuntime`, `ILlmUnitySession`). Unity 없이 컴파일된다 |
| `Runtime/NpcTestScenes.cs` | 시험 장면(scenes.json)을 요청으로 바꾼다. 실기기 시험이 쓴다 |
| `Unity/LlmUnityRuntime.cs` | LLMUnity 를 직접 부르는 연결부 (LLM + LLMAgent). `JAMKKAEBI_LLMUNITY` 심볼이 있어야 컴파일된다 (패키지로 쓰면 LLMUnity 설치 여부에 따라 자동) |
| `Unity/NpcDeviceTestRunner.cs` | 실기기 시험 장면용 컴포넌트. 45장면(`NpcTestScenes`)을 돌려 화면·로그·CSV 로 결과를 남긴다 |
| `DEVICE_TEST.md` | 실기기(안드로이드·iOS) 시험 순서 |
| `Runtime/LmStudioModelBackend.cs` | 개발용 LM Studio 백엔드 (`LmStudioOptions`, `LmStudioCall` 포함) |
| `Runtime/NpcOutputValidator.cs` | 출력 검사기 (`OutputCheck`, `OutputProblem`, 작은 JSON 파서 포함) |
| `Runtime/NpcLineChecks.cs` | 대사 내용 판정: 문장마다 어미(존댓말·반말 섞기), 같은 대사인지. `run.py` 와 같은 규칙 |
| `Runtime/StoryRotation.cs` | 실화 이야기를 돌려 가며 고르는 기록 |
| `Runtime/NpcLineFilter.cs` | 공통 금칙어 필터 (`ForbiddenCatalog` 포함) |
| `Runtime/NpcNaming.cs` | 이름 짓기 반응의 규칙: 바뀐 꼴·기뻐할 거리·상황 문장과 할 일·부를 수 있는 이름인지·이름 짓기 대사의 어색한 말 검사 |
| `Runtime/NpcContentLoader.cs` | `Runtime/Resources/Npc/` 의 JSON을 읽는 Unity 전용 도우미 |
| `Runtime/Resources/Npc/default_lines.json` | 도깨비별 기본 대사와 실화 이야기 대사 (규칙 기반 생성기) |
| `Runtime/Resources/Npc/personas.json` · `actions.json` · `forbidden.json` | 페르소나(실화 조각 포함)·행동 카탈로그·공통 금칙어. `tools/npc-prompt-test/data/` 의 복사본 |
| `Verify~/` | Unity 없이 검증하는 도구. 이름 끝의 `~` 때문에 Unity 는 이 폴더를 읽지 않는다 |
| `package.json` · `Runtime/Jamkkaebi.Npc.asmdef` · `Unity/Jamkkaebi.Npc.Unity.asmdef` · `*.meta` | Unity 패키지 형식 (아래 "Unity에 넣기") |

## Unity에 넣기

이 폴더는 Unity 패키지(`com.jamkkaebi.npc`)다. 파일을 복사하지 않고 git 주소로 참조한다.

1. Unity 프로젝트의 `Packages/manifest.json` 의 `dependencies` 에 아래 한 줄을 넣는다. 끝의 태그가 쓰는 판이다.
   ```json
   "com.jamkkaebi.npc": "https://github.com/SolyiPark/jamkkaebi-server.git?path=/tools/unity-npc-generator#npc-v0.11.0"
   ```
   - PC 에 Git 이 설치돼 있고 PATH 에 있어야 한다 (Unity 가 git 주소 패키지를 받을 때 쓴다).
   - 판을 올릴 때는 끝의 태그만 바꾼다. 브랜치 이름으로 참조하지 않는다.
   - git 으로 받은 패키지는 읽기 전용이다. 고칠 것이 있으면 이 저장소에 PR 을 낸다.
2. 어셈블리는 둘이다.
   - `Jamkkaebi.Npc` (`Runtime/`): 생성기 본체. asmdef 가 없는 `Assets/` 코드에서는 바로 쓰이고, asmdef 가 있는 코드는 `references` 에 `Jamkkaebi.Npc` 를 넣는다.
   - `Jamkkaebi.Npc.Unity` (`Unity/`): LLMUnity 연결부와 실기기 시험 컴포넌트. 자동으로 참조되지 않는다 — 쓰는 쪽 asmdef 의 `references` 에 넣는다.
     LLMUnity(`ai.undream.llm` 3.0.3 이상 4.0.0 미만)가 패키지로 설치돼 있으면 이 어셈블리에 `JAMKKAEBI_LLMUNITY` 심볼이 자동으로 켜진다 (asmdef 의 `versionDefines`). Scripting Define Symbols 에 따로 넣지 않는다.
     LLMUnity 가 없으면 심볼이 꺼져 `LlmUnityRuntime.cs` 가 통째로 빠지고, LLMUnity 없이도 컴파일된다.
     `Unity/` 의 파일을 `Assets/` 에 복사해 쓰는 프로젝트(asmdef 없이)는 예전처럼 Scripting Define Symbols 에 직접 넣는다 (플랫폼 탭마다).
3. 자료 JSON 넷은 패키지의 `Runtime/Resources/Npc/` 에 있어 복사 없이 `Resources.Load("Npc/…")` 로 읽힌다 (TextAsset).
   실기기 시험용 `scenes.json` 은 패키지에 없다. 시험 프로젝트가 자기 `Assets/Resources/Npc/` 에 둔다.
4. 클라이언트에 이미 `INpcReactionGenerator`(대사만 만드는 v1)가 있다면, 이 파일들은 `Jamkkaebi.Npc` 네임스페이스라 충돌하지 않는다. v1을 이 계약으로 바꿀지 따로 둘지 정한다.

이 저장소를 받아 둔 PC 에서 고치면서 바로 보려면 git 주소 대신 `"com.jamkkaebi.npc": "file:<저장소 경로>/tools/unity-npc-generator"` 로 건다.

### 판 올리기 (태그)

- `Runtime/` · `Unity/` · `Runtime/Resources/` 가 바뀌는 PR 을 합칠 때 `package.json` 의 `version` 을 올리고, 합쳐진 커밋에 `npc-v<버전>` 태그를 단다 (첫 태그는 `npc-v0.1.0`).
- 클라이언트는 태그로만 가져간다.
- 파일·폴더를 새로 넣으면 그 `.meta` 도 함께 커밋한다 (`Verify~/` 안은 제외). git 으로 받은 패키지는 읽기 전용이라 Unity 가 `.meta` 를 만들어 주지 않고, `.meta` 가 없는 파일은 무시한다.
  위의 `file:` 로 걸어 Unity 를 한 번 열면 빠진 `.meta` 가 만들어진다.
- `Verify~/` 는 이름이 `~` 로 끝나 Unity 가 읽지 않는다 (콘솔용 검사 프로그램이라 Unity 컴파일에 섞이면 안 된다).

C# 5 문법만 써서 낮은 Unity 버전에서도 컴파일된다. Unity 기본 모듈(JSONSerialize) 말고 외부 패키지는 필요 없다.
LM Studio 백엔드는 `System.Net.Http` 를 쓴다. 오래된 Unity에서 `HttpClient` 를 못 찾는다고 나오면 `Assets/csc.rsp` 에 `-r:System.Net.Http.dll` 한 줄을 넣는다.

## 규칙 기반 생성기 쓰기

```csharp
using Jamkkaebi.Npc;

var lines = NpcContentLoader.FromResources<DefaultLineCatalog>("Npc/default_lines");
INpcReactionGenerator generator = new RuleBasedReactionGenerator(lines);

var request = new ReactionRequest
{
    RequestId = System.Guid.NewGuid().ToString(),   // 생성 시도마다 새로
    InteractionId = interactionId,                  // 플레이어 입력 한 번 (재시도해도 같음)
    RelicId = 5,                                    // 구름결
    Mode = InteractionMode.Owner,
    Input = NpcInputs.AskStatus,
    Situation = "주인이 안부를 물었다."              // SLM용. 규칙 기반은 쓰지 않음
};
request.Candidates.Add(new ActionCandidate(NpcActions.AnswerStatus, NpcTargets.Player));
request.Facts.Add(new Fact(NpcFactKeys.Clarity, "FADED"));

ReactionResult result = await generator.GenerateAsync(request, cancellation.Token);
if (result.IsSuccess && result.RequestId == currentRequestId)
{
    PlayAnimation(result.ActionId, result.AsksCare);   // 아래 표대로. AsksCare 면 시무룩한 Negative (아래 "정화 부탁 대사")
    ShowBubble(result.Line);          // 일반 텍스트로 (리치 텍스트 끔)
}
// → "조금 흐려졌어요… 살살 닦아 주실래요?"
```

**고르는 규칙**
1. 손님 관람: `visit_count_30d` 가 2 이상이면 `wander_recall`, 아니면 `wander_greet`.
2. 그 밖에는 도깨비의 `preferredActions` 순서로 후보에서 고른다. 예: 묘작이는 `thank_joyful`·`struggle_play`, 밤바다는 `thank_calm`·`struggle_protest`. (끌려갈 때는 어느 쪽이든 대사가 없다 — 아래 "끌려갈 때는 대사 없음")
3. 해당하는 게 없으면 첫 후보. 대상은 고른 후보의 첫 대상.

**대사 규칙**
- `answer_status` 는 세 가지로 나뉜다.
  - 흐려짐·재봉인이면 관리 부탁 (`faded` 풀. 도깨비에게 없으면 `fallback` 의 `faded` 풀 — 평소 안부 풀로 내려가지 않는다. 결과의 `AsksCare` 가 true)
  - 3일 안에 관리를 받았으면 그 일을 떠올림
  - 그 밖에는 평소 상태
- `tell_story` (이야기는 SLM 이 아니라 늘 이 생성기가 맡는다)
  - 페르소나가 있는 9종(유물 1~9 모두): 실화를 담은 이야기 대사(`stories`) 3개 중 요청의 `story_index` 번째를 쓴다. 번호가 없으면 스스로 돌려 가며 고른다(다 들려줄 때까지 반복 없음).
  - 페르소나가 없는 도깨비(지금은 없다 — 유물이 더 늘었을 때): 기본 대사 풀(`fallback`) 그대로. 자료 문장을 **바꾸지 않고** 싣고 " 제 이야기예요."를 붙인다.
- 같은 도깨비·같은 행동에서 바로 앞과 같은 대사는 피한다.
- 실패하면 예외 대신 실패 결과를 돌려준다: `NoCandidate`, `Cancelled`, `Error`.

## 컨텍스트 구성기 쓰기

게임 상태를 넣으면 요청 관리자에 넘길 요청이 나온다. 무엇을 AI 에게 보여 줄지는 AI 가 아니라 이 규칙이 정한다. 작은 모델은 목록에서 이번에 중요한 사실을 스스로 고르지 못했다.

```csharp
var builder = new NpcContextBuilder(personas, storyRotation);   // storyRotation: 규칙 기반 생성기와 같은 것을 넘긴다

NpcContext context = builder.Build(new NpcContextInput
{
    RelicId = spirit.relicId,
    Mode = InteractionMode.Owner,
    Input = NpcInputs.AskStatus,
    Today = exhibitionToday,                   // GET /api/exhibition 의 today ("2026-09-12", 서버 GameClock · KST 자정 기준)
    Clarity = spirit.clarity,                  // "FADED" — 관리하기면 관리 전 값
    AwakeningStage = spirit.awakeningStage,
    LastPurifiedAt = spirit.lastPurifiedAt,    // 마지막으로 판을 깬 시각(복구 한 단계만 깨도 바뀐다). 관리하기면 이번 관리 전 값
    Memory = memoryStore.For(spirit.relicId),  // 이 도깨비와의 대화 기억 (요약, DaysAgo, 꺼냈음 Recalled). 오래된 것부터, 새 기억은 뒤에 붙인 순서로
    Now = serverNow,                           // 서버 시각(KST, 시·분 포함) — 탭 인사에 시간대(새벽·아침·오전·낮·저녁·밤)를 말하게 한다. 기기 시계는 쓰지 않는다
    Nickname = exhibition.nickname,            // 지금 상대의 닉네임 (주인 장면은 주인, 손님 장면은 구경 온 친구)
    CareCount = spirit.careCount               // 이 도깨비를 관리한(관리 플레이 성공) 누적 횟수 — 작업대·정화 응답의 careCount. 주인 장면의 친밀도를 이 횟수로 계산한다
});

// 관리하기는 정산 결과 응답(PurificationResultResponse)을 받은 뒤 만든다. Clarity·LastPurifiedAt 은 관리 전 값, ClarityAfterCare 는 관리 뒤 값이다
// NpcContext context = builder.Build(new NpcContextInput
// {
//     ...,                                     // 위와 같은 값
//     Input = NpcInputs.Care,
//     Clarity = spirit.clarity,                // 관리 전 선명도 (전시관 spirits[].clarity)
//     LastPurifiedAt = spirit.lastPurifiedAt,  // 이번 관리 전 값
//     ClarityAfterCare = result.clarity,       // 정산 결과 응답의 clarity (보통 난이도는 한 칸만 오른다: 재봉인 → 흐려짐). 비우면 선명. 관리하기가 아니면 넘기지 않는다
// });

// 처음 깨어남(S-9): 최초 정화(작업대 1~3페이즈)를 마친 도깨비를 전시관에서 처음 탭했을 때 — 감사 대기 표시가 '최초 정화'면 care 대신 이 입력을 보낸다.
// 관리 감사(care)는 "오랜만에 관리해 주었다"는 상황이라 처음 만난 사이에 맞지 않는다. 모델을 부르지 않고 정해진 대사(thank_awaken 풀)로 바로 답한다.
// 선명도·마지막 정화 시각·ClarityAfterCare 는 보지 않는다. 띄운 뒤 표시를 지우는 것은 관리 감사와 같다
// NpcContext context = builder.Build(new NpcContextInput
// {
//     ...,                                     // 위와 같은 값
//     Input = NpcInputs.Awaken,
// });

// 미리 만든 대사가 없어 모델을 기다려야 하면(그 자리에서 만들거나 같은 상황을 뒤에서 만드는 것을 기다림) 기다리기 전에 manager.ThinkingLine("음...")을 한 번 알린다 (2026-11-27).
// Progress 는 만든 스레드(Unity 메인 스레드)에서 부르므로 말풍선을 바로 바꿔도 된다. 미리 만든 대사·정해진 대사·기본 대사로 바로 답하면 알리지 않는다
// 말풍선은 가장 최근 요청의 것이다: 같은 NPC 에 새 요청이 오면 앞 요청은 버려져(ShouldShow == false) 늦게 돌아온다. 그 응답·알림이 새 요청의 말풍선을 덮거나 거두지 않게
// 요청마다 번호(bubbleTicket, 이 NPC 의 필드)를 받아 두고, 번호가 지금 것일 때만 말풍선을 건드린다 (CodeRabbit 리뷰)
// Progress 는 알림을 메인 스레드로 넘겨 나중에 부른다 — 대사가 먼저 끝나면 늦게 온 "음..."이 띄운 대사를 덮거나 거둔 말풍선을 다시 열 수 있다.
// 그래서 이 요청이 끝났는지(answered)도 본다: await 바로 다음에 세우고, 알림은 말풍선의 주인이면서 아직 끝나지 않았을 때만 띄운다 (CodeRabbit 리뷰)
int ticket = ++bubbleTicket;
bool answered = false;
var thinking = new Progress<string>(line => { if (ticket == bubbleTicket && !answered) ShowBubble(line); });
NpcResponse response = await manager.RequestAsync(context.Request, ct, thinking);
answered = true;   // 응답을 다루기 전에 세운다 — 이 뒤에 오는 알림은 버린다
MemoryEntry memory = context.Finish(ticket == bubbleTicket ? response : null);   // 꼭 한 번 부른다. 못 띄웠으면 고른 실화를 '안 들려줌'으로 되돌린다
if (ticket != bubbleTicket)
{
    return;   // 새 요청이 말풍선을 맡았다 — 이 응답은 띄우지도 거두지도 않는다
}
if (!response.ShouldShow)
{
    HideBubble();   // "음..."을 띄웠는데 화면 종료 등으로 버려진 응답이면 거둔다 (이 요청이 말풍선의 주인일 때만)
}
if (response.ShouldShow)
{
    Show(response);
    if (memory != null)
    {
        memoryStore.Add(spirit.relicId, memory);   // 띄운 것만 기억한다. 뒤에 붙인다 (Recalled = false)
    }
    if (context.MemoryToMark != null)
    {
        memoryStore.MarkRecalled(spirit.relicId, context.MemoryToMark);   // Finish 가 그 기억의 Recalled 를 true 로 바꿨다 — 저장소에도 남긴다 (2026-11-24)
    }
}
// 손님 장면: Mode = Visitor, Input = NpcInputs.Visit, Nickname = friendExhibition.visitorNickname, VisitDates = friendExhibition.recentVisitDates (그 친구가 내 전시관에 온 날들 — 손님의 호칭 단계는 이 날 수로 계산하고, 대사의 "N일 전"도 이 기록 그대로다. 없으면 RecentVisitDays = friendExhibition.recentVisitDays 로 횟수만), VisitedEarlierToday = friendExhibition.visitedEarlierToday (같은 날 다시 온 친구 — 넘기지 않으면 같은 날 두 번째 관람이 "처음 온 친구"가 된다). CareCount 는 손님 장면에서 쓰지 않는다
```

**미리 만들어 두기 (2026-11-14)** — 기기에서 SLM 은 한 번 만드는 데 몇 초가 걸려서, 요청이 오기 전에 한가할 때 대사를 백그라운드로 만들어 두고 요청이 오면 바로 꺼내 쓴다.

```csharp
// 전시관에 들어오거나 도깨비·시간대가 바뀌었을 때 한 번 (기다리지 않는다)
foreach (ReactionRequest template in builder.PrefetchRequests(state))   // 주인: 탭 인사·안부·관리 감사, 손님: 손님 관람
{
    manager.Prefetch(template, 2);        // 상황마다 2개를 미리 만들어 manager.Cache 에 둔다
}
// 요청은 그대로 — 같은 상황의 대사가 보관함에 있으면 SLM 을 부르지 않고 바로 돌려준다 (response.Note == NpcRequestManager.PrefetchedNote)
NpcResponse response = await manager.RequestAsync(builder.Build(input).Request, ct);
// 화면을 나갈 때: manager.CancelPrefetch();
```

- **같은 상황에서 만든 대사만 꺼내 쓴다.** 열쇠(`NpcLineCache.KeyOf`)는 도깨비·상대·선택지·후보·상황 문장·사실·기억·닉네임·친밀 여부다 (요청 ID·곁들일 거리 번호·각성 단계는 뺀다). 시간대·선명도·방문 기록·호칭이 바뀌면 열쇠가 달라져 그때는 지금처럼 그 자리에서 만든다.
- **중복은 90% 아래로.** 미리 만든 대사끼리, 그리고 이미 띄운 최근 대사(시나리오별 5개, 2026-11-26 에 10 → 5)와 90% 이상 겹치면(`NpcLineChecks.Similar`) 보관하지 않고 다시 만들며, 꺼낼 때도 최근 대사와 겹치면 건너뛰고 버린다. 곁들일 거리·첫 낱말 번호(`Variation`)를 바꿔 가며 만든다.
- **보관함은 뼈대로도 다양하게 (2026-12-09).** 2026-12-08 시험의 보관 대사가 첫 낱말과 '정말·너무·또'만 다른 같은 말("관리해줘서 정말 고마워." / "관리해 줘서 고마워."·"안녕, 오늘 처음 방문해줘서 반가워!" / "오늘 처음 방문해줘서 정말 반가워!")로 찼다 — 90% 기준은 이것을 다른 대사로 본다. 그래서 보관함 안에서는 뼈대(`NpcLineChecks.Skeleton`: 칸·꾸밈말·때를 가리키는 말을 빼고 첫 낱말을 뗀 글)도 본다.
  - 넣기: 보관한 대사와 뼈대가 80% 이상 겹치면(`NpcLineCache.TooClose`, `SkeletonCloseness` 0.8) 넣지 않는다. `Add`·`AddTemplate` 가 같은 기준이고, 둘 다 그 대사를 만든 요청이 쓸 수 있는 대사하고만 견준다. 파일에서 읽기(`ImportTemplates`)는 예전처럼 반복 기준(90%)만 본다 — 뼈대가 가까운 줄도 다른 변형을 위해 함께 보관한 것이라, 버리면 앱을 다시 켤 때마다 그 대사를 다시 만든다. 첫 낱말이 꾸밈말('훨씬'·'자주' 등)이면 그것만 빠지고 다음 낱말은 남는다. 흐려진 안부처럼 코드가 붙인 앞 문장의 꼴이 같으면 부탁 부분끼리 견준다(`NpcLineCache.SkeletonOverlap` — 반복 기준 `SimilarLine` 과 같은 까닭: 같은 앞 문장 때문에 부탁이 다른 대사까지 같은 대사로 보지 않게).
  - 꺼내기: 최근 대사와 뼈대가 덜 겹치는 대사부터 본다(같으면 먼저 넣은 것부터. 최근 대사가 없으면 예전 그대로). 90% 아래로 겹치는 대사도 버리지 않고 뒤에 꺼낸다.
  - 꽉 찼을 때 (칸 있는 대사, `AddTemplate`): 어느 변형도 못 쓰는 대사 가운데 다른 대사와 가장 겹치는 것을 비운다. 모두 쓰는 대사면, 새 대사가 가장 겹치는 대사보다 덜 겹치고 그 대사를 쓰던 변형이 모두 새 대사도 쓸 때만 바꾼다(어느 변형도 쓸 대사가 줄지 않게).
  - 꽉 찼을 때 (서버 값까지 같은 대사, `Add`): 이 요청이 못 쓰는 대사 가운데 가장 겹치는 것을 비운다(예전에는 처음 것). 이 요청이 쓰는 대사로만 찼으면 예전처럼 넣지 않는다 — 같은 열쇠를 쓰는 다른 요청의 최근 대사를 몰라, 바꿔 넣으면 그 요청이 쓰던 대사를 못 쓰는 대사로 바꿔 서로 번갈아 비울 수 있다.
  - 꺼낼 때 뼈대를 견주는 일은 보관 대사·최근 대사마다 한 번씩만 뼈대를 만든다(보관함 잠금 안에서 짝마다 다시 만들지 않게). 최근 대사가 없으면 견주지 않는다.
  - 그 자리 생성의 반복 기준(90%)은 그대로다 — 더 엄하게 하면 다시 만들기(기기에서 생성 한 번 더)가 는다. 엄한 기준은 플레이어가 기다리지 않는 미리 만들기에만 둔다. 뼈대로 걸러진 생성도 실패로 세어(잇달아 3번이면 그 상황을 그만 만든다) 끝없이 만들지 않는다.
  **겹치지 않는 첫 낱말을 고른다 (2026-11-23)**: 모델을 부르기 전(그 자리에서 만드는 요청·미리 만들기·다시 만들기)에 요청 관리자가 번호를 옮겨, 첫 낱말이 최근 띄운 대사·보관한 대사의 첫머리와 같지 않고
  그 시나리오(도깨비 + 선택지)에서 최근 3번 준 첫 낱말(실패한 시도 포함, 이번 실행만)과도 다른 것을 준다. 작은 모델은 첫 낱말이 같으면 뒤도 거의 같게 써서, 같은 번호로 잇달아 온 탭 인사(S22·S23·S24)나
  앱을 다시 켜 같은 번호부터 센 요청이 이미 띄운 대사를 다시 내 '반복'으로 버려졌다(11-23 기기 시험 SLM 실패 21·26건 중 대부분). 다 겹치면 덜 겹치는 것을, 첫 낱말이 없는 요청(지난 대화 꺼내기)은 번호를 그대로 둔다.
  **관리 감사·선명한 안부는 무작위, 문법으로 시작 (2026-11-26)**: 첫 낱말(깨끗하게·훨씬·몸이·덕분에·정말·개운하게 여섯)을 차례로 돌리지 않고 똑같이 덜 겹치는 것 가운데 무작위로 고른다(바로 앞에 준 것만 피한다, `StarterRandom`).
  GBNF 가 대사를 그 낱말로 시작하게 한다 — 프롬프트에 적기만 하면 모델이 따르지 않았다("나는 훨씬 더 조심스럽게 다가가야 할 것 같아…"). LM Studio(JSON 스키마)는 프롬프트로만 시킨다.
  같은 날 S04(최근 관리를 떠올리는 안부)의 '할 일'을 "닦아 줘서 내 몸이 선명해져 고마운 마음을 한 문장으로 말한다"로 바꿨다(`RecentCareTask`. 처음에 쓴 "…선명하다고 말하며…"는 모델이 '~다고'를 옮겨 "선명하다고 해"가 나와 바꿨다). 두 문장까지 쓰는 대사(관리 감사·지난 대화)는
  출력 토큰 한도를 40 에서 80(`TwoSentenceMaxTokens`)으로 올렸다 — GBNF 가 대사 끝에서 생성을 끝내므로 40 안에 끝나는 대사는 그대로이고, 40 에서 잘렸을 대사만 끝까지 쓴다. 이름 짓기 반응도 80(`NamingMaxTokens`, 2026-12-10 — PC 시험에서 이름 견본이 40 에서 끊겨 1/8 통과).
- **요청이 먼저다.** 요청이 모델을 써야 하면(보관함이 비어 그 자리에서 만들 때) 만들던 것을 취소하고(모델은 하나라) 요청을 처리한 뒤 이어서 만든다. 단, 만들던 것이 **같은 상황**의 대사면 취소하지 않고 끝나기를 기다렸다 꺼낸다(아래 "같은 상황이면 기다렸다 꺼낸다", 2026-11-27) — 기다림과 그 뒤의 생성을 합쳐 `SlmTimeout` 을 넘지 않는다. 미리 만든 대사로 바로 답하는 요청·정해진 대사·기본 대사는 모델을 쓰지 않으므로 만들던 것을 버리지 않는다. 시스템 프롬프트 미리 읽기(`PrepareAsync`, 도깨비를 확대할 때)도 만들던 것을 멈춘다 — 단, 만들던 것이 **그 도깨비**의 대사이고 이미 모델에 들어갔으면 멈추지 않고 미리 읽기를 그 생성에 맡긴 채 바로 끝난다(`LastPrepareDeferred`, 아래 11-25).
  **플레이어의 일이 모델을 먼저 잡는다 — 구조로 보장 (2026-11-25)**: 11-23 의 "쉴 때만 새로 만든다"(아래)는 부딪힐 *확률*을 줄인 것이지 우선권이 아니었다. 뒤에서 만들기가 먼저 모델을 잡으면, 프롬프트를 읽는 동안은 멈출 수 없어(LlamaLib 2.0.5 결함 때문에 취소를 첫 글자까지 미룬다) 플레이어의 미리 읽기·요청이 그 읽기(폰에서 7~20초)가 끝날 때까지 기다렸다. 플레이어가 마침 10초 쉬고 탭하면 그대로 부딪혀, 누가 먼저 잡느냐에 따라 미리 읽기가 0초도 되고 45~68초도 됐다(11-24 기기 시험, 장면 사이 10초). 이제는 `LlmUnityModelBackend` 가 막는다.
  - 뒤에서 만드는 생성(`ReactionRequest.Background` → `NpcPrompt.Background`, 요청 관리자가 미리 만들기·다시 만들기에 붙인다)은 프롬프트를 `LlmUnityOptions.BackgroundStepChars`(48자)씩 늘려 가며 1토큰 생성으로 나눠 읽힌다. llama.cpp 가 앞서 읽은 부분을 다시 쓰므로 한 번에 새로 읽는 것은 한 조각뿐이다. 조각은 멈추라고 하지 않고 끝까지 읽혀 슬롯이 묶이지 않는다.
  - 플레이어의 일이 모델 줄에 서면(`Acquire`) 뒤에서 만들기에 비키라고 알린다. 조각 사이면 그 자리에서, 마지막 읽기·생성 중이면 첫 글자에서(미뤄 둔 취소) 비켜 준다. 뒤에서 만들기는 줄을 잡아도 기다리는 플레이어의 일이 있으면 바로 놓는다. 그래서 **플레이어가 기다리는 시간은 많아야 한 조각(폰에서 1~2초) 또는 기억 파일 되살리기·저장 한 번(11-25 PC 에서 0.2~0.9초)**이고, 그때까지 읽은 앞부분은 모델에 남아 이어지는 요청이 다시 읽지 않는다.
  - 대가: 뒤에서 만들기는 조각마다 끝맺음 몇 토큰을 더 읽어 조금 느려진다(플레이어에게는 보이지 않는다). 그래서 `PrefetchTimeout` 기본을 30초에서 60초로 늘렸다(30초면 처음 읽는 도깨비가 폰에서 넘기기 쉬워, 시간 초과를 실패로 세다 세 번이면 그 상황을 그만 만든다). `BackgroundStepChars = 0` 이면 예전처럼 나누지 않는다.
  - 덜 부르기: 모델에 남은 앞 프롬프트와 같은 앞부분(모든 도깨비에 같은 규칙 343자 등)은 조각으로 다시 부르지 않는다. 시스템 메시지 조각 뒤에는 미리 읽기와 같은 프롬프트(시스템 메시지 + '준비')를 한 번 읽혀 어느 조각도 한 조각보다 많이 새로 읽지 않게 하고, 그 기억을 파일로 저장한다(다음에 그 도깨비로 넘어오면 되살린다).
  - 11-25 Unity 에디터(PC, LLMUnity) 시험: 기억 파일은 도깨비마다 44~51MB, 도깨비가 바뀔 때 미리 읽기는 처음 읽으면 3~6초, 되살리면 0.2~0.9초.
  - Verify 는 이 경합을 직접 재현한다(뒤에서 만들기가 나눠 읽는 중에 플레이어의 생성을 보냄 → 플레이어가 한 조각 안에 들어가고 뒤에서 만들기는 비켜 줌, 읽는 중 멈춤 0번). 비켜 주기를 끄면 이 검사가 실패하는 것을 확인했다(플레이어 1.5초 대기).
  - 11-25 에 잠깐 넣었던 "같은 도깨비를 확대하면 뒤에서 만들던 것을 멈추지 않고, 같은 상황의 요청은 그것을 기다려 꺼내 쓴다"는 이 우선권과 거꾸로라 뺐다(요청이 뒤에서 만들기를 기다렸다).
  - **같은 상황이면 기다렸다 꺼낸다 (2026-11-27)**: ver9 기기 시험(장면 사이 10초)에서 그 자리에서 만든 인사 10건 중 7건이 같은 도깨비의 대사를 뒤에서 만드는 중에 왔다. 요청은 그 생성을 멈추고 같은 대사를 처음부터 다시 만들었고(약 10초),
    다시 만들기는 다음 요청에 또 멈춰 끝나지 못해 회차마다 보관함이 비었다. 이제 보관함이 빈 요청이 **같은 상황(보관함 열쇠)**의 생성을 만나면 멈추지 않고, 그것이 보관함에 넣기를 기다려 꺼낸다(`WaitForSameSituation`) — 이미 진행된 생성의 남은 시간만 기다린다.
    기다림은 `SlmTimeout` 까지이고, 넘으면 새로 만들지 않고 기본 대사로 답한다(메모 `SameSituationTimeoutNote`) — 만들던 것은 멈추지 않아 다음 요청이 꺼내 쓴다. 끝났는데 쓸 대사가 없으면(검사에 걸림·최근 대사와 겹침) 예전처럼 그 자리에서 만든다.
    다른 상황의 생성은 예전처럼 멈춘다(플레이어가 먼저). 11-25 의 것과 다른 점: 같은 상황일 때만, 기한을 두고 기다린다.
  - **모델이 옮겨 쓰는 글은 옮겨도 말이 되게 (2026-11-27)**: 작은 모델은 상황·할 일 문장을 대사로 옮긴다. 탭 상황 "주인이 저녁에 너를 보러 찾아왔다"의 '너를'(프롬프트에서는 도깨비)을
    플레이어에게 하는 말로 옮겨("드디어 너를 보러 저녁에 찾아왔구나") 다듬기가 지우면 토막("드디어 보러 저녁에 찾아왔구나")이 남았다. 탭·관리하기·흐려진 안부의 상황 문장에서 '너를'을 뺐고
    ("주인이 저녁에 찾아왔다", "주인이 관리해 주었다"), Verify 가 도깨비·선택지·번호마다 조립한 프롬프트에서 상황 문장에 '너를', 할 일 문장에 '~다고'가 없는지 본다.
  - **탭 첫 낱말 수 > 최근 대사 기준 (2026-11-27)**: 탭 첫 낱말이 다섯(최근 대사 기준 5와 같음)이라, 인사를 다섯 번 띄우면 모든 첫 낱말이 최근 대사에 있어 피할 것이 없어 같은 대사가 반복으로 걸렸다(ver9 S24 #3 "어서 와, 하늘아!"). '이렇게'를 더해 여섯으로 했고, Verify 가 첫 낱말 수 > `RecentLineCount` 를 지킨다.
  - LM Studio 백엔드(PC 시험)는 취소가 바로 되어 나누지 않는다.
  **우선권 덕분에 필요 없어진 보수적 장치를 풀었다 (2026-11-25)**: 우선권은 "부딪혔을 때 누가 기다리느냐"를 정할 뿐, 폰(대사 하나에 10~20초)이 장면 사이 10초 안에 다시 만들기를 끝내게 해 주지는 않는다. 부딪힘을 피하려 두었던 장치가 이제 다시 만들기를 막기만 해서 둘을 풀었다.
  - **같은 도깨비 미리 읽기는 뒤에서 만들기를 멈추지 않는다** (`PrepareAsync`): 그 생성이 이 도깨비의 시스템 메시지를 읽고 있어 미리 읽기는 할 일이 없는데(실기기 0초), 멈추면 만들던 대사만 버렸다. 미리 읽기는 그 생성에 맡기고 바로 끝난다(`PrepareAsync` 가 `NpcPrepareOutcome.Deferred` 를 돌려주고 `LastPrepareDeferred` 도 true, 기기·PC 시험 CSV 의 `기억` 열에 `뒤에서 만들기에 맡김`, `미리읽기ms` 는 -1, 미리 읽기 통계에서 뺀다). `PrepareAsync` 는 예외를 던지지 않고 어떻게 끝났는지(`Skipped`·`Deferred`·`Completed`·`Cancelled`·`Failed`)를 돌려준다 — 시험 도구는 `Completed` 만 끝난 미리 읽기로 세고, 실패·취소는 `기억` 열에 `미리읽기 실패`·`미리읽기 취소` 로 적는다. 우선권은 그대로 — 이어서 모델이 필요한 요청이 오면 요청이 그 생성을 멈춘다. 다른 도깨비의 미리 읽기는 예전처럼 멈추고 읽는다. 생성이 시작 전 확인을 지나 모델에 들어간 뒤에만 맡긴다(그 전에 맡기면 생성이 스스로 멈춰 둘 다 하지 않을 수 있다).
  - **`PrefetchIdleDelay` 기본 10초 → 3초**: 10초는 부딪히면 수십 초 기다리던 때의 값이다. 이제 부딪혀도 많아야 한 조각(1~2초)이라 줄였다 — 10초면 장면 사이가 10초일 때 쉬는 시간이 끝나자마자 다음 장면이 와 폰은 다시 만들기를 시작도 못 했다. 대가로 미리 만든 대사가 없는 요청과 부딪힐 때 플레이어가 1~2초 더 기다릴 수 있고, 버려지는 계산이 늘어 배터리·열이 조금 는다. 예전 값과 비교하려면 기기 시험 화면은 `Prefetch Idle Seconds` 10 + `Adaptive Idle` 끔, PC 시험은 `--idle 10 --no-adaptive-idle` (기기 속도 맞춤이 켜져 있으면 10 을 줘도 빨리 만드는 기기에서는 더 짧게 줄어든다).
  **플레이어가 쉴 때만 새로 만든다 (2026-11-23)**: 요청·미리 읽기가 끝난 뒤 `PrefetchIdleDelay`(기본 3초 — 11-25 에 10초에서 줄였다, 아래) 동안 아무 일이 없어야 다음 생성을 시작한다. 이것은 부딪힘을 *줄이는* 장치이고, 부딪혔을 때 플레이어가 먼저인 것은 위의 구조가 보장한다. 잇달아 탭하거나 확대해 두고 선택지를 고르는 동안 모델을 비워 둔다 —
  기기는 대사 하나에 10~20초가 걸리고 만들던 것을 멈추려 해도 프롬프트를 다 읽을 때까지 못 멈추므로, 쉬지 않고 이어 만들면 그 뒤에 미리 읽기·요청이 줄을 선다(같은 도깨비의 미리 읽기가 0ms 에서 60초 안팎으로 늘었다). 이미 시작한 생성 하나는 끝까지 만든다. 0 이면 요청이 끝나자마자 이어 만든다(시험용). 바뀐 것은 `SaveDelay`(1초) 동안 모았다가 파일에 한 번 쓴다. 보관함은 상황마다 최대 8개(`Cache.MaxPerKey`, 2026-12-08 에 3 에서 늘림), 30분이 지나면 버린다(`Cache.MaxAge`). 이야기·끌려갈 때(모델을 안 쓰는 요청)와 SLM 을 끈 기기에서는 아무것도 만들지 않는다.
  **지금 도깨비의 작업이 먼저 (2026-11-24)**: 뒤에서 만들기는 줄 맨 앞이 아니라, 모델이 시스템 메시지를 읽어 둔 도깨비(마지막 미리 읽기·모델을 쓴 요청·미리 만들기의 도깨비)의 작업을 먼저 고른다. 그 도깨비의 작업이 없을 때만 다른 도깨비의 작업을 `PrefetchSwitchIdleDelay`(기본 30초) 쉰 뒤에 시작한다.
  예전에는 멈춰서 쌓인 다른 도깨비의 작업을 줄 맨 앞에서 집어, 그 도깨비의 프롬프트를 읽느라 모델이 기억하던 시스템 메시지를 지웠다. 읽는 동안은 멈추지 못해 돌아온 플레이어의 미리 읽기가 그 뒤에 줄을 서고 시스템 메시지를 처음부터 다시 읽었다(11-24 기기 시험: 장면 사이 10초 = `PrefetchIdleDelay` 일 때 같은 도깨비의 미리 읽기가 0초 → 45~68초).
  같은 도깨비의 작업은 시스템 메시지를 다시 읽지 않아(사용자 메시지만) 멈추지 못하는 구간도 짧다. 기기 시험 화면은 `prefetchSwitchIdleSeconds`, PC 시험은 `--switch-idle` 로 바꾼다.
  **다시 만들기가 끝나게 (2026-11-25)**: PC 시험(장면 사이 10초)에서 적중이 27/64(반복 3·4는 2건)로, 장면 사이 15초(61~63/64)보다 크게 떨어졌다. 다시 만들기가 다음 장면과 부딪혀 거의 끝나지 못했다. 두 가지를 고쳤다.
  - `PrefetchSwitchIdleDelay` 는 **모델을 쓴** 요청·미리 읽기가 끝난 때부터 센다. 이야기·끌려갈 때·미리 만든 대사로 답한 요청은 그 시계를 다시 돌리지 않는다(예전에는 모델을 안 쓰는 장면 S15~S21 이 10초마다 이어져 다른 도깨비의 다시 만들기가 끝내 시작하지 못했다).
  - `AdaptiveIdleDelay`(기본 켬): 미리 만들기 한 번의 시간(최근 다섯 번의 중앙값) × 2 (1초 이상)가 `PrefetchIdleDelay` 보다 짧으면 그만큼만 쉰다. 끼어든 생성이 플레이어를 막는 시간은 생성 한 번보다 길지 않기 때문이다. 한 번에 1~2초인 PC 는 2~3초만 쉬고, 한 번에 10초가 넘는 폰은 예전과 같다. PC 시험 `--no-adaptive-idle`, 기기 시험 화면 `adaptiveIdle` 로 끈다.  출력 검사도 두 가지를 고쳤다. 흐려진 안부의 부탁 부분까지 최근 대사와 같으면 기본 대사로 넘기지 않고 코드의 부탁 문장 중 겹치지 않는 것으로 바꾸고(`PromptAssembler.AskFallbackAvoiding`), 인사의 "날 찾으러 왔구나"·"나를 찾으러 왔네"는 지어낸 사정으로 거르지 않는다("뭘 찾으러 왔어?"는 계속 거른다).
- **느린 기기·상황마다 하나씩 먼저·로딩 화면 기다리기 (2026-12-08)**: 기기 시험에서 로딩이 3초대로 끝나고, '안부 묻기'를 누르면 "음..."이 3초까지 뜬 뒤 기본 대사 2~4개만 번갈아 나왔다.
  폰은 대사 하나에 10~20초라 3초 안에 그 자리에서 만든 적이 없는데, 보관함이 빌 때마다 그 자리 시도가 뒤에서 만들던 대사를 멈추고 끝난 뒤 3초를 쉬어, 15~20초 안에 다시 누르면 뒤에서는 대사가 하나도 완성되지 않았다. 구조로 고쳤다.
  - **느린 기기는 그 자리에서 만들지 않는다** (`SkipLiveWhenSlow`, 기본 켬): 최근 생성 다섯 번(그 자리 생성·시간 안에 못 끝낸 그 자리 생성, 그리고 `SlmTimeout` 안에 끝난 미리 만들기)의 중앙값이 `SlmTimeout` 보다 길면(`LiveTooSlow`)
    보관함이 빈 요청은 "음..." 없이 바로 기본 대사로 답하고(메모 `SlowDeviceNote` "기기가 느려 그 자리에서 만들지 않음(최근 생성 …ms > 3000ms) → 기본 대사"), 같은 상황을 뒤에서 만드는 것도 기다리지 않는다.
    뒤에서 만들던 생성은 멈추지 않고, `PrepareAsync` 는 아무것도 하지 않으며(`Skipped`), 요청·미리 읽기 뒤에 쉬는 시간(`PrefetchIdleDelay`·`PrefetchSwitchIdleDelay`)도 두지 않는다 — 플레이어가 모델을 쓰지 않으니 비켜 줄 일이 없다.
    아직 잰 것이 없으면 첫 요청은 그 자리에서 만들어 보고, 3초를 거의 다 쓰고 넘기면 그때부터 느리다고 본다. 뒤에서 빨리 만들게 되면(PC 의 LM Studio) 다시 그 자리에서 만든다. `SlmTimeout`(3초)은 그대로다 — 늘리면 폰에서는 "음..."이 20초 뜬다.
    2026-12-09 (Copilot 리뷰): 느리다는 증거는 그 자리 생성뿐이다 — 뒤에서 만든 생성은 끊어 읽기·플레이어를 위해 비켜 주기로 길어지므로 `SlmTimeout` 안에 끝난 것(빠르다는 증거)만 센다.
    빗나간 상황을 뒤에서 채우는 설정(`RefillAfterUse`·`UsePrefetched` 둘 다 켬)에서만 건너뛰고(채우지 않으면 건너뛸 때 다시는 모델 대사가 나오지 않는다),
    느린 동안에도 `SlowProbeInterval`(기본 2분)마다 보관함이 빈 요청 하나는 그 자리에서 만들어 다시 잰다 — 기기가 빨라지면 풀려난다.
    **다시 재기는 모델이 놀 때만 (2026-12-10)**: 뒤에서 만드는 생성이나 미리 읽기가 모델을 쓰고 있으면 2분이 지나도 재지 않고 바로 기본 대사다 — 다음에 모델이 놀 때 온 요청이 잰다.
    예전에는 2분마다 뒤의 생성을 멈추고 그 자리에서 만들어, 멈춘 생성은 버려지고 그 자리 생성도 프롬프트를 다 읽을 때까지 못 멈춰 모델이 10~20초 아무도 받지 않을 대사를 읽었다(2026-12-10 기기 로그: 이름 짓기 7번 중 3번).
    처음 이름 짓기(다시 채우지 않는 상황)도 느린 기기면 그 자리에서 만들지 않는다 — 기본 대사가 받은 이름을 칸에 넣어 바로 반응한다(아래 이름 짓기).
    **판정을 파일에 남긴다 (2026-12-10)**: 그 자리 생성 시간 표본(최근 다섯 번)을 미리 만든 대사 파일(`npc_lines.txt`)에 `S` 줄로 남기고, 다시 켤 때 버전(콘텐츠·모델 파일 — `NpcLineStoreFormat.VersionOf`)이 같으면 되읽는다.
    그래서 다시 켠 뒤 첫 요청이 그 자리에서 만들어 보느라 로딩 때 시작한 뒤의 생성을 멈추지 않는다. 다시 재기는 켠 때부터 센다(`SlowProbeInterval`). 모델·앱이 바뀌면(버전이 다르면) 다시 잰다.
    토큰/초 대신 생성 한 번의 시간을 남긴다 — 런타임(LLMUnity)이 토큰 수를 알려 주지 않고, 판정에 쓰는 것도 생성 한 번의 시간이다.
  - **많이 쌓아 둔다**: 상황마다 보관함 한도 `Cache.MaxPerKey` 3 → 8, 쓴 뒤 채울 수(`RefillTarget`) 탭 인사·손님 2·나머지 1 → 모든 상황 한도까지(2026-12-08).
    **자주 누르는 것만큼 (2026-12-10)**: 모든 상황을 8개까지 채우면 며칠에 한 번 쓰는 관리 감사(상태 셋)·도깨비마다 한 번 쓰는 이름 짓기를 만드느라 잇달아 누르는 안부가 늦게 찼다.
    이제 상황마다 채울 수(`PrefetchTarget`, 기본 `DefaultPrefetchTarget`)는 안부 묻기 8(`Cache.MaxPerKey`) · 탭 인사 5(`TapTarget`) · 손님 관람 4(`VisitTarget`) · 관리 감사 2(`CareTarget`, 상태마다) · 이름 짓기 2(`NameTarget` — 하나가 꺼낼 때 다시 검사·말풍선 길이로 빠져도 남은 하나가 받는다)이다.
    지난 대화 꺼내기(기억이 든 안부)는 한 번 쓰는 상황이라 1이다(아래 "기억이 바뀐 뒤의 안부").
    `PrefetchTemplate(template)`(개수 없이)과 쓴 뒤 다시 채우기(`RefillTarget` 기본)가 이 수를 쓴다. 바꾸려면 `manager.PrefetchTarget = request => …` (줄에 넣을 때 그 상황의 한도 — 지난 대화 꺼내기 1, 그 밖 max(1, `Cache.MaxPerKey`), `CountCapOf` — 로 자르고, 0 이하면 만들지 않는다. 셈이 예외를 던지면 그 상황은 만들지 않는다 — `RefillTarget` 이 던질 때와 같다).
    실패(검사에 걸림·겹침·시간 초과)는 **잇달아** 3번(`MaxPrefetchFailures`)일 때만 그 상황을 그만 만든다 — 하나 보관하면 다시 센다. 예전에는 모두 더해, 많이 만들수록 겹침이 늘어 몇 개 못 만들고 그만뒀다.
  - **안부 묻기 먼저 (2026-12-10)**: 주인 장면의 상호작용 버튼이 안부 묻기뿐이라 플레이어가 그것만 잇달아 누른다. 고르게 채우면 대사 하나마다 탭 인사·관리 감사·안부를 번갈아 만들어 안부는 세 번에 한 번만 찼다.
    그래서 아래 ②를 층으로 나눈다(`FillTier`): 쓸 대사가 없는 상황(모든 상황에 1개씩 — 이때도 안부 묻기 → 탭 인사 → 관리 감사 차례, `InputRank`) → 안부 묻기를 `AskStatusPriorityCount`(기본 5)개까지 → 쓸 대사가 없는 이름 짓기 → 그 밖(탭 인사·관리 감사 등, 그 뒤로는 안부도 다시 적은 것부터 채울 수까지).
    0 이하로 두면 예전처럼 고르게 채운다. Verify 의 `CheckPrefetchPacing` 이 끈 차례(예전)와 켠 차례를 함께 본다. 기본 대사의 안부 풀도 도깨비·상황마다 2 → 6개로 늘렸다(lines-21).
  - **상황마다 하나씩 먼저**: 일꾼은 대사 하나를 만들 때마다 다음 상황을 다시 고른다(`NextJob`). ① 보관함이 비어 빗나간 상황(가장 최근 것) ② 보관한 대사가 가장 적은 상황 — 모든 상황에 1개 → 2개 → … ③ 같은 수면 모델이 읽어 둔 도깨비
    ④ 안부 > 탭 인사 > 손님 관람 > 정화 > 이름 짓기(2026-12-10 — 이름 짓기 화면을 열 때만 넣던 때는 맨 앞이었다) ⑤ 넣은 차례. 예전에는 한 상황을 목표 수까지 다 채운 뒤에야 다음으로 넘어가, 로딩이 짧으면 앞 상황만 찼다. 고른 것이 다른 도깨비로 넘어가는 작업인데 아직 넘어가면 안 되는 때(`PrefetchSwitchIdleDelay`)면 지금 도깨비의 작업을 먼저 만든다.
  - **로딩 화면 진행률·기다리기**: `PrefetchProgressOf(templates)` 는 그 견본들의 상황 가운데 꺼내 쓸 대사가 1개 이상 있는 수(`NpcPrefetchProgress.Ready`/`Total`/`Fraction`)를 센다(모델을 안 쓰는 상황은 빼고 같은 상황은 하나로).
    `WaitForPrefetchAsync(templates, ct)` 는 모든 상황에 1개씩 찰 때까지 많아야 `PrefetchWaitLimit`(기본 **30초**, 모델을 올리는 시간 포함) 기다리고, 끝난 까닭(`Stop`: `AllReady`·`TimedOut`·`NothingQueued`(줄에 그 상황의 미리 만들기가 없음 — 넣지 않았거나 잇달아 실패해 그만둠)·`SlmOff`·`Stalled`·`Cancelled`)을 돌려준다. 예외를 던지지 않는다.
    시간·진행 알림을 정하는 겹쳐 쓰기 `WaitForPrefetchAsync(templates, max, ct, progress)` 는 찬 수가 바뀔 때마다(처음 한 번 포함) progress 에 알린다. 다 차지 않고 끝나도 남은 상황은 뒤에서 계속 만든다.
    ```csharp
    // 로딩 화면: 파일 읽기 → 모델 올리기 시작 → 모든 도깨비의 견본을 한도까지 줄에 넣고 → 많아야 30초 기다린다
    manager.LoadStore(store, version);
    Task loading = slm.LoadAsync(ct);                       // 기다리지 않는다 — 올리는 시간도 30초에 들어간다
    var templates = new List<ReactionRequest>();
    builder.PrefetchTo = manager;                            // 기억이 바뀌면(이야기·지난 대화) 다음 안부를 줄에 넣는다 (2026-12-10)
    manager.SetDisplayedRelics(displayedRelicIds);           // 배치된 도깨비 — 배치가 바뀔 때마다 다시 부른다 (2026-12-10)
    foreach (NpcContextInput state in ownedSpirits)          // 서버의 선명도·마지막 정화·기억으로 만든 도깨비마다의 상태 (도감에 있어 배치될 수 있는 도깨비 모두)
    {
        templates.AddRange(builder.PrefetchTemplates(state));
    }
    foreach (ReactionRequest template in templates)
    {
        manager.PrefetchTemplate(template);                  // 상황마다 채울 수(PrefetchTarget)까지. 뒤에서 만드는 순서는 상황마다 하나씩 먼저
    }
    NpcPrefetchProgress result = await manager.WaitForPrefetchAsync(templates, TimeSpan.FromSeconds(30), ct,
            new Progress<NpcPrefetchProgress>(p => loadingBar.value = p.Fraction));
    Debug.Log(result);                                       // 예: "미리 만든 상황 41/48 (TimedOut, 30000ms)"
    ```
    `PrefetchTemplates(state)` 는 주인 장면이면 이름 짓기 견본(`PrefetchNamingTemplates`)도 끝에 붙인다(2026-12-10, `builder.IncludeNamingInPrefetch` 기본 true). state 에 지금 이름을 넣는다 —
    `state.PreviousSpiritName = relic.spiritName`(기본 이름이거나 비면 처음 지어 줌 견본, 아니면 바꿈·되돌림), 기본 이름이 페르소나 이름과 다르면 `state.DefaultSpiritName` 도.
    로딩 화면의 진행률·기다리기는 다른 상황과 함께 넘어온 이름 짓기를 세지 않는다 — 곧 쓰는 상황이 아니고 차례도 안부 뒤라, 세면 로딩이 늘 30초까지 간다.
    '다른 상황'은 아래 배치 안 된 도깨비의 손님 관람을 뺀 뒤 남는 상황이다 — 이름 짓기와 그것만 넘기면 서로를 빼 0/0(바로 '다 참')이 되던 것을 고쳐, 이름 짓기를 센다(CodeRabbit 리뷰).
  - **손님 관람도 로딩 때부터 · 배치된 도깨비 먼저 (2026-12-10)**: 기기 로그(1159·1180초)에서 손님 관람은 로딩에 넣지 않아 처음엔 그 자리에서 만들다 시간 초과 → 까먹은 말, 다음은 기본 대사였다.
    `PrefetchTemplates(state)` 는 주인 장면이면 그 도깨비의 손님 관람 견본 셋(처음 온 친구·단골·오늘 다시 온 친구 — 손님 장면으로 만든 것과 같은 열쇠)도 붙인다(`builder.IncludeGuestInPrefetch` 기본 true).
    **배치를 알린다**: 로딩 때와 배치가 바뀔 때마다 `manager.SetDisplayedRelics(배치된 relicId 들)`. 부르지 않으면 모두 배치된 것으로 본다(예전과 같다). 도감에 등록돼 언제든 배치될 수 있는 도깨비도 `PrefetchTemplates` 로 넘긴다.
    - 차례(`Precedes`): 빗나간 상황 → (배치 안 된 도깨비의 손님 관람은 맨 뒤) → 모든 상황에 1개씩(층 0, 배치된 도깨비 먼저) → **배치된 도깨비의 상황** → 배치 안 된 도깨비의 상황 → 그 안에서 위 층·적은 것·같은 도깨비·선택지 차례.
    - 배치 안 된(도감에만 있는) 도깨비의 손님 관람은 모델이 놀 때만 — 줄에 다른 작업이 없을 때만 만들고, 로딩 화면도 기다리지 않는다.
      다른 도깨비로 넘어가기를 기다리는 동안(`PrefetchSwitchIdleDelay`)에도 지금 도깨비의 그 작업을 대신 만들지 않는다 — 놀 때만 만드는 작업이 다른 상황을 앞지르지 않게(CodeRabbit 리뷰).
    - 손님 관람은 도깨비마다 한 상황으로 센다: 견본 셋 가운데 하나라도 대사가 있으면 빈 견본도 층 0 이 아니다(안부 묻기를 `AskStatusPriorityCount` 개 채운 뒤, 이름 짓기와 같은 층). 로딩 화면 진행률도 손님 관람을 도깨비마다 하나로 센다.
    - 배치 안 되던 도깨비가 배치되면 그 도깨비의 손님 관람 대사가 하나도 없을 때 처음 온 친구 견본 하나를 맨 먼저(빗나간 상황처럼) 만든다 — 만들던 것은 멈추지 않는다. 하나 만들면 하던 차례로 돌아가 안부 묻기 등을 만들고, 나머지 견본은 위 차례대로.
  - **기억이 바뀐 뒤의 안부 (2026-12-10)**: 안부는 기억에 따라 상황(열쇠)이 바뀌는데 견본은 로딩 때의 기억으로만 만들어, 이야기를 들은 뒤의 안부(지난 대화 꺼내기)는 아무도 줄에 넣지 않았다 —
    모델이 놀아도 만들지 않았고, 다시 채우지 않는 요청이라 느린 기기에서도 그 자리에서 만들다 늘 시간을 넘겼다(기기 로그 1226초: 이야기를 들은 지 7분 뒤 → 까먹은 말).
    이제 `builder.PrefetchTo = manager` 를 시작할 때 한 번 넣으면, `NpcContext.Finish` 가 기억을 바꿀 때(들려준 이야기를 남김 · 지난 대화를 꺼냄 · 꺼낸 뒤 한 번 쉼) 그 도깨비의 다음 안부 견본을 만들어 줄에 넣는다.
    다음 안부는 그 도깨비의 **아는 상태**로 만든다 — 게임이 준 주인 장면 입력(`Build`·`PrefetchTemplates`·`PrefetchRequests`·`PrefetchNamingTemplates` 의 state)을 받은 차례로 적은 값이다(빈 값은 앞의 값을 지우지 않는다).
    로딩의 지금 상태(`PrefetchTemplates`·`PrefetchRequests`·`PrefetchNamingTemplates` 의 state)는 `Input` 을 보지 않는다 — `Input` 이 관리하기여도 그 선명도·마지막 관리가 지금 값이다(CodeRabbit 리뷰).
    마무리(`Finish`)는 입력을 다시 적지 않고 기억에 일어난 일(꺼냈음 · 새로 남김)만 아는 기억에 더한다. 예전에는 Finish 한 요청의 입력으로 견본을 지어, 늦게 끝난 이야기 요청이
    그 사이 받은 선명 대신 제 입력의 흐려짐(10일 전 관리)으로 다음 안부를 만들었다(Copilot 리뷰).
    선명도와 마지막 관리는 따로 적는다 — 선명도만 넘긴 이야기 요청이 아는 마지막 관리를 지우면, 다음 안부 견본이 '3일 안 관리' 대신 지난 대화 꺼내기로 만들어져 실제 안부와 열쇠가 달랐다(CodeRabbit 리뷰).
    관리 요청(`Build` 의 `Input` = 관리하기)은 서버가 관리 판을 마친 뒤에 오므로, 받을 때 관리 뒤 값(선명도 `ClarityAfterCare`, 비면 선명 · 마지막 관리는 그때)을 그 차례로 적는다 —
    그 뒤 끝난 이야기는 관리 감사를 마무리하기 전이어도 다음 안부를 관리 뒤 상태로 만든다. 예전에는 관리 감사를 `Finish` 할 때 적어, 그 전에 끝난 이야기가 흐려짐(정화 부탁) 안부를 넣었다(CodeRabbit 리뷰).
    페이즈가 남은 중간 판(흐려짐·재봉인 그대로)은 서버처럼 마지막 관리를 바꾸지 않는다 — 관리 요청이 넘긴 마지막 관리를 그대로 배운다(새 구성기에서도 날짜를 잃지 않게, CodeRabbit 리뷰).
    아는 상태는 값마다 그 값을 본 차례(그 입력을 받은 차례)를 함께 적고, 앞선 차례의 쓰기는 버린다 — 입력은 여러 스레드에서 와, 차례 없이 덮으면
    앞선 관리가 그 뒤에 받은 입력의 선명·오늘 관리를 흐려짐으로 되돌렸다(CodeRabbit 리뷰). 관리 감사를 띄우지 못해도 관리 뒤 상태는 받을 때 이미 적었다.
    아는 기억으로 채울 때는 기억을 받은 날에서 지난 날만큼 나이(`DaysAgo`)를 더한다(게임의 `MemoryEntry` 는 바꾸지 않고 새 항목으로) — 로딩 때 7일 전이던 이야기를
    다음 날 견본에서도 7일 전으로 보면 그 이야기를 꺼내는 견본을 만들어, 8일 전으로 보아 새 이야기를 꺼내는 실제 안부와 열쇠가 달랐다(CodeRabbit 리뷰).
    **견본은 관측이 아니다 (Copilot 리뷰)**: 아는 상태에 적는 것은 게임의 입력뿐이다. `Build` 는 입력을 관측(차례를 매겨 적음)하고 요청을 짓는다(`Compose`). 구성기가 지은 요청
    (미리 만들기 견본 · 이름 짓기 견본 · 기억이 바뀐 뒤의 안부 견본)은 짓기만 하고 적지 않는다. 예전에는 견본도 `Build` 로 지어 견본 값을 새 차례로 적었다 —
    늦게 끝난 이야기 요청의 흐려짐이 새 차례를 달고 그 뒤에 본 선명을 덮었고, 견본 닉네임('다온')이 게임이 준 닉네임을, 탭 인사 견본의 13시가 모르는 시각을 덮었다.
    13시로 지은 다음 안부는 '3일 전 관리한 흐려짐'을 지난 시간(70시간 — 덜 나음)으로 보아, 날짜(3일 — 오래 방치)로 보는 실제 안부와 열쇠가 달랐다.
    **지난 대화 꺼내기는 한 번 쓰는 상황 (Copilot 리뷰)**: 띄우면 그 기억은 꺼냈음이 되어 다시 고르지 않는다. 그래서 한 번 쓸 만큼(1개)만 만들고, 쓰면 그 상황의 남은 작업을 뺀다(`Refill`).
    한 번 쓰는 상황인지는 `NpcRequestManager.Recalls`(요청에 기억이 들었는지) 한 판정으로, 한도는 `CountCapOf` 하나로 본다 — 채울 수·다시 채우기·줄에 넣기가 같은 한도로 자른다.
    구성기는 지금 상태가 꺼내지 않는 기억의 작업을 뺀다(`KeepRecalls` — 기억이 바뀐 `Finish` 와 `PrefetchTemplates` 가 부른다). 가르는 것은 넘긴 state 가 아니라 아는 상태다 —
    선명도·기억을 빼고 온 로딩으로 지은 목록에 지난 대화가 없다고 작업을 빼면 다음 안부가 미리 만든 대사를 놓쳤다(CodeRabbit 리뷰). 선명도나 기억을 본 적이 없으면 빼지 않는다 — 기억은 본 적이 있는지를 따로 적는다(기억 목록을 넘긴 입력은 비어 있어도 '기억 없음'을 본 것, 넘기지 않은 null 은 모름. 마무리가 더한 기억도 본 것). 아는 기억은 처음부터 빈 목록이라 비었는지로는 가를 수 없었다(CodeRabbit 리뷰). 만드는 중이면 그 생성만 멈춘다 —
    멈출 생성을 줄의 잠금 안에서 집어, 그 사이 다음 작업으로 넘어간 생성은 멈추지 않는다(`RetireJobs`, 처음 이름 짓기 지우기와 같은 길). 보관한 대사는 지우지 않는다 — 그 기억을 다시 고르면 쓴다.
    예전에는 다시 채우기만 기억을 보고 처음 채울 수는 안부처럼 8이라, 한 번 꺼낸 기억의 대사 7개를 더 만들며 느린 기기의 다음 안부 생성 시간을 먹었다.
  - Verify 의 `CheckDisplayAndMemory1210` 이 이것들(이야기 뒤 안부·그다음 안부·쉰 뒤 남은 이야기 꺼내기가 미리 만든 대사로 — 앞서 만든 것을 비우고 그 마무리가 넣은 것만 · 다음 날 기억 나이 · 배치 안 된 손님 관람은 맨 뒤 · 1개씩 뒤 배치된 도깨비 먼저 · 손님 관람 한 상황 · 새로 배치되면 하나 먼저·만들던 것 안 멈춤 · 로딩 진행률)을 보고,
    고친 곳을 하나씩 되돌리면(Finish 의 알림·최근 입력으로 채우기·맨 뒤·배치 먼저·한 상황·하나 먼저·진행률) 각각 실패하는 것을 확인했다.
  - Verify 의 `CheckPrefetchSpeed1210` 이 2026-12-10 고침(놀 때만 다시 재기·판정 남기기·이름 짓기 로딩 때부터와 그 차례·처음 이름 짓기 한 번·이름 칸 기본 대사·채울 수)을 보고, 고친 곳을 하나씩 되돌리면 각각 실패하는 것을 확인했다.
  - Verify 의 `CheckCodeRabbit1210` 이 CodeRabbit 리뷰 고침(처음 이름 짓기 대사 지우기 · 이름 짓기와 배치 안 된 손님 관람만 넘긴 진행률 · 확인 뒤 줄에서 빠진 작업 · 관리 감사·선명도만 넘긴 입력 뒤의 안부 · 전환 대기 중 놀 때만 작업 ·
    아주 큰 채울 수(`PrefetchTarget = int.MaxValue` — 한도로 먼저 자른 뒤 빗나간 상황에 하나 더한다) · 줄에서 빠진 처음 이름 짓기의 확인과 지우기를 한 잠금에서 ·
    늦게 끝난 앞선 관리 · 새 구성기의 중간 판 날짜 · 넣은 스레드에서 일꾼을 돌리지 않음)을 보고,
    고치기 전 런타임으로 돌리면 각각 실패하는 것을 확인했다. 관리 뒤 안부는 열쇠가 마지막 관리 날 수를 칸으로 빼므로 뒤에서 만든 요청의 날 수(`last_care_days_ago`)까지 본다.
  - Verify 의 `CheckCopilot1210` 이 Copilot 리뷰 고침(늦게 끝난 이야기가 그 뒤에 본 선명을 덮지 않음 · 견본을 지은 뒤에도 아는 상태 그대로 — 견본 닉네임·13시 · 지난 대화 꺼내기 한도 1 ·
    쓰면·다른 곳에서 꺼내면·다시 로딩해 더는 고르지 않으면 그 작업을 뺌(만들던 생성도 멈춤) · 칸을 채운 기본 대사·관리자의 한도로 만든 기본 대사(생성기 설정은 그대로)·모델 생성기 없는 관리자의 꺼내기가 길이 한도 안)을 보고,
    고친 곳을 하나씩 끄면(열 가지) 각각 실패하는 것을 확인했다. 아는 상태는 시험용 `NpcContextBuilder.KnownStateForTest` 로 본다.
  - Verify 의 `CheckCodeRabbit1211` 이 2026-12-11 CodeRabbit 리뷰 고침(관리 요청을 받을 때 관리 뒤 상태를 적음 · 로딩 스냅숏은 `Input` 을 보지 않음 · 빠진 값의 로딩은 지난 대화 작업을 빼지 않고 꺼냈음을 알린 로딩·다음 날 다시 로딩해 꺼낼 수 없게 된 기억은 뺌 ·
    관리자마다의 길이 한도 · 모델 생성기 없는 관리자의 꺼내기는 규칙 기반 생성기의 한도 · 다른 요청이 모델을 쥔 동안 다시 재지 않음 · 화면 종료는 처음 이름 짓기 대사를 지우지 않음(그 사이 이름을 지으면 늦게 넣은 대사는 지움) · 맞는 대사가 없으면 다음 이름 풀)을 보고,
    고친 곳을 하나씩 끄면(여덟 가지) 각각 실패하는 것을 확인했다.
  - **길이 한도는 관리자마다 (CodeRabbit 리뷰)**: 요청 관리자는 띄울 대사의 길이 한도를 한 곳(`MaxLineLength` — 모델 생성기의 한도, 없으면 규칙 기반 생성기에 넣은 한도, 그것도 없으면 기본)에서 정하고,
    보관함 꺼내기·넣기·세기가 그것을 쓴다. 게임이 넣은 한도 함수가 던지면 한도를 모르는 것으로 보아 그 견본을 꺼내지도·넣지도·세지도 않는다(더 넓은 기본 한도로 바꾸지 않는다 — 예전에는 꺼내기에서 던져 `RequestAsync` 가 실패로 끝났다, CodeRabbit 리뷰). 모델 생성기가 있으면 기본 대사에 그 한도를 넘긴다(`RuleBasedReactionGenerator.Generate(request, ct, maxLineLength)`), 없으면 생성기가 제 한도 함수를 요청 확인 뒤 예외 경계 안에서 이름 짓기에만 읽는다 — 예전에는 관리자를 만들 때 함께 쓰는 생성기의 한도를
    제 모델의 한도로 덮어, 한도가 다른 두 관리자가 한 생성기를 쓰면 먼저 만든 관리자의 기본 대사가 제 한도보다 길었다. 이름 짓기 기본 대사는 거리 풀에 한도 안의 대사가 없으면 바뀐 꼴 풀로 내려간다.
  - **다시 재기는 모델이 놀 때만 (CodeRabbit 리뷰)**: 다른 요청의 그 자리 생성도 모델을 쓰는 것으로 센다 — 그 요청이 시간을 넘겨 기다리기를 그만둬도 생성기가 끝날 때까지(기기는 프롬프트를 다 읽어야 멈춘다).
    예전에는 뒤에서 만들기·미리 읽기만 보아, 그 사이 빗나간 요청이 다시 재기로 들어가 모델을 기다리며 생각 중 표시와 `SlmTimeout` 을 다 썼다.
  - **처음 이름 짓기 대사는 이름을 지었을 때만 지운다 (CodeRabbit 리뷰)**: 넣은 뒤 정리는 처음 이름 짓기를 마쳐 뺀 작업(`Retired`)만 본다 — 화면 종료(`CancelPrefetch`)로 빠진 작업이면 이름을 아직 짓지 않아 대사를 남긴다. 화면 종료로 먼저 빠진 채 모델에 들어가 있는 생성도, 그 사이 처음 이름을 지으면 마쳤다고 적어(`prefetchJob`) 늦게 넣은 대사를 지운다.
  - **일꾼은 스레드 풀에서 시작한다 (CodeRabbit 리뷰)**: 줄에 넣기(`EnqueuePrefetch`)가 잠금 안에서 일꾼을 바로 부르면, 첫 await 까지(작업 고르기·보관 대사 세기·생성 시작,
    생성이 바로 끝나면 대사 넣기·정리까지) 넣은 쪽 스레드(게임의 메인 스레드일 수 있다)에서 그 잠금을 쥔 채 돌았다. 그동안 다른 스레드의 요청·넣기가 막혔고, 정리의 잠금 범위가 겉의 잠금에 가려졌다.
  - **경합 시험은 시간·횟수가 아니라 신호로 본다**: Verify 의 경합 시험은 '그 지점에 왔다'를 잔 시간·`Started` 수·끝나지 않은 일로 짐작하지 않고, 시험용 생성기가 잡은 호출(`HoldWhen`/`Held`)·
    스케줄러 결정(`AfterNextJobForTest`)·잠금 탐침(`EnqueueGateProbeForTest`)·취소를 센 값을 기다려 본다. 그 자리 생성 수는 뒤에서 만든 것과 따로 센다(`LiveStarted`).
    뒤의 생성을 멈췄는지는 잡아 둔 호출의 토큰(`HeldToken`)으로 본다 — 뒤의 생성이 끝나기(`Running` 0)를 기다리면 다시 채우기가 생성을 잇달아 돌릴 때 그 틈을 놓쳤다.
    한 가짜 모델을 여러 관리자가 쓰는 시험은 붙잡기를 켜기 전에 앞 관리자의 뒤 작업을 멈추고 끝나기를 기다린다 — 남은 다시 채우기가 붙잡기를 가져가 시험할 생성이 잡히지 않았다.
  - Verify 의 `CheckPrefetchPacing` 이 이것들을 본다. 대사 하나에 700ms 인 생성기·`SlmTimeout` 300ms 로 같은 장면을 `SkipLiveWhenSlow` 를 켜고·끄고 돌려, 끄면 예전처럼 "음..."을 띄우고 뒤의 생성을 멈춘 채 시간 초과가 나는 것까지 본다.
    느린 기기의 쉬지 않음·미리 읽기 건너뜀, 적은 것부터 고르기, 빗나간 상황 먼저, 잇단 실패만 세기를 하나씩 끄면 각각 그 검사가 실패하는 것을 확인했다.
- **서버 값을 기다리지 않고 미리 만들기 (칸 있는 대사)**: 서버가 시간대·닉네임·방문 횟수를 넘겨주기 전에도 한가할 때 대사를 만들어 둘 수 있다.
  ```csharp
  // 서버 값이 오기 전, 한가할 때 — 견본(낮·'발굴자'·처음 온 친구/단골 3번/같은 날 다시 온 친구)으로 만든다
  foreach (ReactionRequest template in builder.PrefetchTemplates(state))   // state 에 선명도·마지막 관리·기억이 있으면 안부·관리도
  {
      manager.PrefetchTemplate(template, 2);
  }
  // 서버 값이 온 뒤 — 요청은 그대로. 같은 상황의 칸 있는 대사가 있으면 칸에 실제 값을 넣어 모델 없이 바로 완성한다
  NpcResponse response = await manager.RequestAsync(builder.Build(input).Request, ct);   // response.Note == PrefetchedNote, Reaction.Note == "칸 채움: 시간대·호칭"
  ```
  만든 대사에서 견본 값에 달린 말을 **칸**으로 남긴다(`NpcLineSlots`): `{시간대}`("낮에"→"저녁에"), `{호칭}`('발굴자'→닉네임), `{호칭아}`(부르는 말 "도윤아"/"발굴자"), `{횟수}`("3번"→"12번"),
  `{날수}`(마지막 관리 "9일 만이야"→"12일 만이야", 흐려진 안부의 앞 문장 "마지막 관리가 9일 전이었어").
  칸 있는 대사의 열쇠(`NpcLineCache.TemplateKeyOf`)는 시간대·닉네임·친밀도·방문 횟수·마지막 관리 날 수(사실)를 뺀다. 그래서 서버 값이 달라도 같은 대사를 쓴다. 선명도·관리 결과·기억은 어떤 말을 할지 정하므로 열쇠에 남는다. 상황 문장은 열쇠에 남으므로, 날짜와 상관없이 같은 대사를 쓰는 것은 상황 문장에 날짜가 없는 요청이다 — **같은 상태의 정화**, 그리고 **흐려짐·재봉인 안부**(9일 뒤에 만든 대사를 12일 뒤에 꺼내 앞 문장의 `{날수}`를 12로 채운다). 최근 관리를 떠올리는 안부는 상황 문장에 "2일 전에"가 들어가 날마다 열쇠가 다르다.
  **선명도는 칸이 아니다** — 낱말 하나가 아니라 무슨 말을 할지(가벼운 고마움 / 흐려졌던 몸이 맑아진 고마움 / 깨워 줘서 고마움)를 정한다. 선명도는 마지막 정화 뒤 날 수로만 정해지므로(서버 `ClarityPolicy`: 3일 흐려짐, 6일 재봉인 — 2026-12-09 에 7일·14일에서 바꿈) 상태는 셋뿐이고,
  `PrefetchTemplates` 는 정화(관리하기)를 세 상태 모두 만든다 — 이번 정화 때는 다음 정화의 상태를 모르기 때문이다. 주인 장면은 탭 인사·안부·정화 셋, 모두 5개다.
  관리 뒤 선명도는 보통 난이도로 한 판 깬 값으로 둔다(선명→선명, 흐려짐→선명, 재봉인→흐려짐). 어려움으로 재봉인에서 바로 선명이 되면 견본과 열쇠가 달라 그 자리에서 만든다.
  지금 재봉인이거나 한 칸 올라 흐려짐(마지막 정화 뒤 72시간 안 — 아래 안부 묻기 ①)이면 마저 닦는 정화(최근 흐려짐→선명)도 만들어 6개다 (서버 `feat/clarity-step-restore`, 2026-11-25).
  칸으로 만들 수 없는 대사는 보관하지 않고 다시 만든다: "어제"·"이틀 전"·"사흘 만"처럼 한글로 쓴 날짜, 마지막 관리가 아닌 날 수("3일 전"인데 견본은 5일), "일주일·열흘·보름·한 달", "아침 일찍"처럼 시간대 뒤에 조사가 없는 말, "도윤이"처럼 조사가 바로 붙은 호칭, "세 번"·견본이 아닌 횟수. 칸에 넣을 값이 없거나 넣은 뒤 시간대·호칭이 규칙과 어긋나면 그 대사는 쓰지 않는다.
- **미리 만든 대사 파일과 쓴 만큼 다시 만들기 (2026-11-18)**: 칸 있는 대사를 파일에 남겨 앱을 다시 켜도 쓰고, 꺼내 쓴 만큼 뒤에서 다시 만든다. 그 상황에 쓸 수 있는 대사가 있으면 모델 없이 바로 뜬다. 다시 켠 뒤에도 늘 적중하지는 않는다 — 지난 대사(30일)·최근 대사와 겹치는 대사·지금 규칙의 검사에 걸리는 대사는 쓰지 않고, 시작할 때의 미리 만들기가 아직 끝나지 않았을 수도 있다. 그때는 예전처럼 그 자리에서 만든다.
  ```csharp
  // 게임을 켤 때(로딩 화면) — 파일 읽기는 몇 ms. 버전(콘텐츠·모델)이 바뀌면 칸 있는 대사는 버리고 새로 만든다
  var manager = new NpcRequestManager(slm, rule) { RefillAfterUse = true };
  string version = NpcLineStoreFormat.VersionOf(personas.contentVersion, actions.contentVersion, lines.contentVersion, forbidden.contentVersion, modelFileName);
  manager.LoadStore(new NpcLineFileStore(Path.Combine(Application.persistentDataPath, "npc_lines.txt")), version);
  // 모델이 올라오면 — 파일에 있던 것은 다시 만들지 않고 모자란 것만 만든다 (처음 설치·버전이 바뀐 뒤)
  foreach (ReactionRequest template in builder.PrefetchTemplates(state))
  {
      manager.PrefetchTemplate(template);   // 상황마다 채울 수까지 (로딩 화면이 기다리는 것은 위의 WaitForPrefetchAsync)
  }
  // 그 뒤로는 요청만 한다. 띄운 뒤 그 상황을 채울 수까지(RefillTarget — 기본 PrefetchTarget) 뒤에서 다시 채우고, 바뀔 때마다 뒤에서 파일을 고쳐 쓴다
  // 앱을 내릴 때(OnApplicationPause) manager.SaveStore() 를 한 번 더 부른다.
  // 관리자를 버릴 때(화면 종료·OnApplicationQuit·새 관리자로 바꿀 때)는 manager.CloseStore(true, TimeSpan.FromSeconds(3)) —
  // 다시 만들기를 멈추고 한 번 쓴 뒤 저장소를 떼어, 버린 관리자가 늦게 쓴 저장이 새 관리자의 파일을 덮어쓰지 않게 한다
  ```
  - **파일**: `npc_lines.txt` 한 개. 칸 있는 대사(`T` 줄)와 시나리오별 최근 띄운 대사(`R` 줄, 앱을 다시 켜도 같은 말을 거듭하지 않게), 그 자리 생성 시간 표본(`S` 줄, 느린 기기 판정 — 2026-12-10)을 남긴다. 임시 파일에 다 쓴 뒤 바꿔 넣어, 쓰다가 꺼져도 앞 파일이 깨지지 않는다.
  - **오래 둔다**: 칸 있는 대사는 30일(`Cache.TemplateMaxAge`) 둔다. 서버 값에 달린 기존 보관함(`Prefetch`, 30분)은 파일에 남기지 않는다.
  - **꺼낼 때 다시 검사한다**: 파일에 남은 대사는 그 뒤에 바뀐 금칙어·검사 규칙을 모르고 만들어졌을 수 있다. 칸을 채운 뒤 지금 규칙의 출력 검사(`SlmReactionGenerator.Recheck`)를 한 번 더 하고, 걸리면 버린 뒤 그 자리에서 만든다(몇 ms).
  - **쓴 상황만 채운다**: 정화는 상태마다 열쇠가 따로라 쓴 상태의 대사만 다시 만든다. 채울 수는 상황마다 `PrefetchTarget`(안부 8 · 탭 인사 5 · 손님 4 · 관리 감사 2 · 이름 짓기 2, 2026-12-10)이다(2026-12-08 전에는 쓴 만큼, 그 뒤 모든 상황 8). 처음 이름 짓기는 한 번뿐이라 쓰면 다시 채우지 않고, 그 도깨비의 처음 이름 짓기 작업과 남은 대사를 지운다. 보관함이 비어 빗나간 상황은 다시 만들 순서의 맨 앞에 넣는다(위 "상황마다 하나씩 먼저").
  - **꺼낼 때 버릴 대사는 세지 않는다 (2026-11-23)**: 모자란 수를 셀 때 최근 띄운 대사(그 시나리오)와 90% 이상 겹치는 보관 대사는 버린 뒤 센다(`UsableTemplateCount`·`Count` 에 recent). 예전에는 세기만 해서, 파일에서 읽은 대사가 지난번에 띄운 대사와 겹쳐도 "찼다"고 보고 만들지 않았고 요청 때 그 대사를 버리며 빗나갔다. 지난 대화(기억을 꺼내는 안부)는 기억이 바뀌어 다시 쓰지 않으므로 만들지 않는다. 다시 만들기는 플레이어가 `PrefetchIdleDelay` 동안 쉰 뒤에 시작하고, 모델을 쓰는 요청·미리 읽기가 오면 멈춘다.
  - `RefillAfterUse` 는 기본 꺼져 있다(`Prefetch` 처럼 게임이 켠다).
  견본이 아닌 기존 방식(`Prefetch` + `PrefetchRequests`)은 서버 값을 안 뒤에 같은 값으로 만들어 두는 용도로 그대로 쓴다.
- 끄려면 `manager.UsePrefetched = false`. 미리 만들 때 기다리는 시간은 `PrefetchTimeout`(30초, 사용자가 기다리지 않는 시간이라 요청 때의 3초보다 넉넉하다).

**서버가 넘겨야 하는 것 (2026-11-13)** — 날씨는 없다. 도깨비는 날씨를 말하지 않는다(금칙어 `weather`).

| 입력 | 쓰임 |
|---|---|
| `Now` (서버 시각) | 탭 인사에만 `지금 시간대: 낮` 사실을 넣고, 상황 문장에 주인이 부른 때로 녹인다("주인이 낮에 찾아와 너를 불렀다". 2026-11-16부터 "탭했다"가 아니라 "불렀다" — 화면 조작 용어라 모델이 "탭해 줘서"를 따라 말해 금칙어에 걸렸다(64건 중 3건 재시도). "불렀다"는 "날 불러줘서 반가워"로 이어진다. 별도 문장으로 "시간대를 곁들인다"고 했더니 "아침이라 반가워"·"아침에 일찍 찾아뵈었어"처럼 어색했다, 2026-11-13). 상황 문장의 "화면이 너에게 가까이 다가왔다"는 "화면이 가까워져서"로 옮겨져 뺐다. 시간대는 새벽(0~5시)·아침(5~9)·오전(9~12)·낮(12~17)·저녁(17~21)·밤(21~24). 없으면 시간대 이야기를 하지 않고, 자료에 시간대가 없는데 "오늘 밤"이라고 하면 출력 검사가 거른다(`WrongTime`) |
| `Nickname` + `CareCount`(주인) · `VisitDates`(손님) | 친밀도(`Intimacy`, 0~4단계)는 주인이 그 도깨비를 관리한 **누적 관리 성공 횟수**(`CareCount`, 모르면 0단계)로 정한다: 3·7·12·20번을 채울 때마다 한 단계(`NpcAddress.LevelUpCareCounts`, `IntimacyOf`). 게임의 `IntimacyPolicy` 기본값과 같은 기준이고, 게임 화면의 Lv.1~5 가 여기의 0~4단계다. 손님은 관리하지 않으므로 **최근 30일 방문한 날 수**(같은 날은 하루, 30일 밖·미래는 뺌)로 같은 단계를 매긴다(`NpcAddress.LevelUpVisits`, `VisitorLevelOf`). **3단계(12번)부터** 친밀해져 `상대 호칭: 닉네임`(`NpcAddress.NicknameLevel`), 0~2단계면 `상대 호칭: 발굴자`(`NpcAddress.Stranger`)를 프롬프트에 싣는다. 닉네임·'발굴자' 모두 대사에 꼭 넣을 필요는 없고, 규칙과 다른 호칭(친밀한데 '발굴자', 아닌데 닉네임)만 `WrongAddress` 로 거른다. 닉네임이 없으면 늘 '발굴자' |
| `VisitDates` | 손님 장면에 `최근 방문한 날: 오늘, 3일 전, 9일 전` 사실로 넘긴다. 최근 방문이 7일 안에 있으면(3일 전에도 왔으면) "오랜만"은 `WrongHistory` 로 거른다. 대사의 "어제"·"이틀 전"·"N일 전"은 이 기록·마지막 관리(`last_care_days_ago`)·대화 기억·상황 문장에 있는 날이어야 하고, 없는 날을 말하면 `WrongHistory` 로 거른다 |

**가장 중요한 사실 고르기** — 선택지마다 위에서부터 조건을 보고 처음 맞는 것 하나만 상황 문장에 적는다 (`context.KeyFact` 에 무엇을 골랐는지 남는다).

| 선택지 | 순서 | 조건 | 상황 문장 | 후보 · 사실 · 기억 |
|---|---|---|---|---|
| 안부 묻기 | ① | 흐려짐인데 마지막 정화 뒤 72시간이 안 지남 (재봉인에서 한 칸 올라 흐려짐). 서버처럼 날짜가 아니라 지난 시간으로 본다 — 23시에 한 칸 오른 정령은 사흘 뒤 0시 1분(날짜로 3일, 49시간 1분)에도 덜 나은 흐려짐이다 (CodeRabbit 리뷰, `NpcContextBuilder.PartlyRestored`). 서버 시각이나 마지막 정화 시각을 모르면 날짜로 센 날 수 3일 미만 | "주인이 안부를 물었다. 너는 최근에 관리를 받아 다시 깨어났지만 아직 흐리다. 주인에게 마저 닦아 달라고 부탁한다." 코드가 붙이는 앞 문장도 "아직 몸이 좀 흐려." / "아직 다 맑아지지 않았어."이고 며칠 전 문장은 쓰지 않는다 | 안부 답하기 · 선명도, 마지막 관리 |
| | ①′ | 그 밖의 흐려짐 · 재봉인 | "… 너는 오래 관리를 받지 못해 흐려졌다. 주인에게 닦아 달라고 부탁한다." | 안부 답하기 · 선명도, 마지막 관리 |
| | ② | 3일 안에 관리 받음. 단 관리 뒤 2일부터(`RecallAfterCareDays`)는 ③의 꺼낼 기억이 있으면 ③이 먼저다 (2026-12-09 — 서버 기본 흐려짐이 3일이라 선명인 동안은 늘 3일 안이어서, ②를 먼저 보면 관리 기록이 있는 주인은 지난 대화를 듣지 못했다) | "… 너는 이틀 전에 닦아 관리를 받았다. 고마움을 전한다." | 안부 답하기 · 선명도, 마지막 관리 |
| | ③ | 7일 안의 아직 안 꺼낸 대화 기억 중 가장 오래된 것 (지난 대화를 꺼낸 뒤 아직 평소 안부를 안 했으면 이번은 건너뜀) | "… 너는 사흘 전 주인에게 옻칠 자개 이야기를 들려줬던 일이 떠올랐다." | 지난 대화 꺼내기 · 사실 없음 · 그 기억 하나 |
| | ④ | 그 밖 | "주인이 안부를 물었다." | 안부 답하기 · 선명도, 마지막 관리 |
| 관리하기 | ① | 마지막 정화 뒤 3일 이상 지남 (또는 재봉인, 날 수를 모르는 흐려짐) | "주인이 오랜만에 관리해 주었다." | 감사 둘 · 관리 결과(관리 전→관리 뒤, 예: 흐려짐→선명), 마지막 관리 |
| | ② | 그 밖 (최근에 관리받아 한 칸 올랐던 흐려짐 포함) | "주인이 관리해 주었다." | 감사 둘 · 관리 결과 |
| | 덧붙임 | 관리 뒤가 선명이 아님 (보통 난이도로 재봉인 → 흐려짐) | ① 뒤에 "너는 다시 깨어났지만 아직 흐리다." (흐려짐 → 흐려짐이면 "너는 아직 흐리다.") | 관리 결과 재봉인→흐려짐 |
| | 덧붙임 | 관리 뒤가 재봉인 (페이즈가 남은 중간 판 — 서버가 선명도를 그대로 둔다. 흐려짐 그대로면 위 줄의 "너는 아직 흐리다.") | 뒤에 "너는 아직 봉인되어 있다." | 관리 결과 재봉인→재봉인 |
| | 덧붙임 | 한 칸 올랐던 흐려짐을 마저 닦아 선명 | ② 뒤에 "너는 다시 맑아졌다." | 관리 결과 흐려짐→선명 |
| 이야기 듣기 | – | 실화를 돌려 가며 고름 | "주인이 이야기 듣기를 골랐다." | 이야기 · 실화 한 문장, 번호 · 없음. AI 를 부르지 않고 그 번호의 이야기 대사 |
| 탭 · 끌어당기기 | – | – | 탭 / 끌어당김 | 인사 / 버둥 둘 · 각성 단계(프롬프트에는 싣지 않음) / 없음 |
| 손님 관람 | ① | 30일에 2번 이상 | "최근 30일 동안 4번 온 친구가 와 있다." | 걸으며 인사 + 단골 인사 · 방문 횟수, 각성 단계(프롬프트에는 싣지 않음) |
| | ② | 그 밖 (첫 방문) | "처음 온 친구가 와 있다." | 걸으며 인사 · 방문 횟수, 각성 단계(프롬프트에는 싣지 않음) |

- **각성 단계는 프롬프트에 싣지 않는다.** 누구의 단계인지 몰라 "주인님께서 각성하셨으니"라고 했고(18:03 시험), 말투·대사에 쓰이는 데가 없다. 요청의 사실에는 그대로 둔다.

- **흐려짐이 지난 대화보다 먼저다.** 흐려진 도깨비가 지난 이야기만 하면 닦아 달라는 부탁을 놓친다.
- **재봉인은 이유와 할 일까지 적는다:** "너는 오래 관리를 받지 못해 흐려지다 못해 다시 봉인되었다. 주인에게 닦아 깨워 달라고 부탁한다." "다시 봉인되었다"만 적었을 때는 Gemma가 관리를 한 번도 부탁하지 않았고(0/3), 닦아 줘야 깨어난다는 것까지 적으니 4번 모두 부탁했다. 흐려짐도 같다: "흐려졌다"만 적으면 Mi:dm 이 상태만 말하고 부탁하지 않았다(0/3).
- **할 말을 짧게, 받은 쪽에서 적는다.** 작은 모델은 상황 문장을 거의 그대로 대사로 옮긴다.
  - "9일 동안 관리를 받지 못해 흐려졌다"처럼 앞부분이 길면 Kanana 의 부탁이 40자를 한 글자 넘겨 잘렸다(0/3). 며칠인지는 사실 칸(마지막 관리)에만 두고 문장에는 '오래'라고 쓴다. 부탁을 이유보다 앞에 둬 봤지만 Kanana 는 그래도 흐려진 이야기부터 했다.
  - 최근 관리를 "이틀 전에 주인이 너를 닦아 관리해 주었다."처럼 일어난 일만 적으면 Mi:dm 이 "덕분에 더 맑아졌어요"처럼 언제 무엇을 해 줬는지 빼고 고마워했다(2/3 빠짐). "주인이 닦아 관리해 준 일을 고마워한다"로 적으면 Kanana 가 주인에게 "주인이 닦아 관리해 주셔서"라고 그대로 옮겼다. "받은 덕분에 선명해서 고맙다"로 적으면 "닦아 주셔서 선명해져서 고마워요"처럼 '~서'가 겹쳤다. 그래서 고마운 일 하나만 짧게: "너는 이틀 전에 닦아 관리를 받았다. 고마움을 전한다." (선명한 것은 사실 칸에 있다)
  - 상황 문장은 모델이 거의 그대로 옮기므로, 어색하게 읽히면 대사도 어색하다. '~서'로 잇지 말고 짧은 문장 둘로 쓴다.
- **곁들일 거리를 돌린다(`Variation`).** 같은 상황이 거듭되면 프롬프트가 글자 하나 다르지 않아 작은 모델이 비슷한 대사를 냈다. 구성기는 도깨비·상대·선택지마다 요청을 셀 때마다 `request.Variation` 을 1씩 늘리고(시작점은 날마다 옮긴다), 프롬프트 조립기가 페르소나 `flavors` 의 그 번째 것을 "떠올린 것: 구름 무늬 (이것에 대한 느낌으로 말을 시작한다)" 한 줄로 싣는다. 거리를 뒤에 붙이게 했더니 첫 문장이 늘 상황 문장을 옮긴 말이라 앞부분이 같았다(2026-11-11 20:02). 출력 검사에 걸려 다시 만들 때도 다음 거리로 바꾼다. 목록과 쓰는 장면은 `tools/npc-prompt-test/README.md` 의 "같은 대사 줄이기". 세는 값은 앱이 켜져 있는 동안만 남는다.
- **기억은 오래된 것부터 한 번씩 꺼내고, 꺼낸 다음 안부는 평소대로 한다 (2026-11-24).** 기억마다 꺼냈음 표시(`MemoryEntry.Recalled`, T/F)가 있다.
  - 꺼낼 기억: 7일 안, 요약이 있고, 아직 안 꺼낸(`Recalled` false) 것 중 **가장 오래된 것** (같은 날이면 먼저 붙인 것). 먼저 들어온 기억부터 차례로 꺼낸다(Queue) — 새 이야기를 들려줘도 앞의 기억이 7일을 넘겨 빠지기 전에 차례가 온다.
  - 꺼낸 안부를 띄우면 그 기억의 `Recalled` 가 true 가 되고, `MemoryToSave` 로 "지난 일을 다시 이야기했다"(recall_talk)가 남는다.
  - 그다음 안부는 평소대로(①②④: 흐려짐·최근 관리·선명도 이야기) 답하고(그 사이에 이야기를 들려줬어도 — 가장 최근 recall_talk 에 표시가 없으면 쉰다), 띄우면 그 recall_talk 의 `Recalled` 를 true 로 바꿔 한 번 쉰 것을 남긴다. 그다음 안부부터 다음 기억을 꺼낸다 — 지난 대화와 평소 안부가 번갈아 나온다.
  - 표시할 기억은 `context.MemoryToMark` 다. `Finish` 가 띄웠으면 그 객체의 `Recalled` 를 true 로 바꾸고, 못 띄웠으면 `MemoryToMark` 를 null 로 비운다(다음 안부에 그 기억을 다시 꺼낸다). 그래서 게임은 Finish 뒤에 이 값이 null 이 아니면 저장소의 같은 기억에 `Recalled = true` 를 저장한다.
  - 예전에는 꺼낸 기억을 표시하지 않아 늘 가장 최근 기억만 꺼냈고, 같은 것을 다시 고르지 않으려고 꺼낸 뒤에는 새 이야기를 들을 때까지(또는 7일 동안) 꺼내지 않았다. 표시 없이 저장된 옛 기억은 false 로 읽혀, 7일 안에 이미 꺼낸 것이 있으면 한 번 더 꺼낼 수 있다.
  - 미리 만들기(`PrefetchTemplates`)는 지난 대화를 꺼낼 차례면 그다음 평소 안부도 만든다 — 기억을 꺼내는 대사는 쓴 뒤 다시 만들지 않으므로(기억이 바뀐다).
  - 앱을 켠 뒤 기억이 바뀌면(이야기를 들려줌·지난 대화를 꺼냄) `builder.PrefetchTo` 에 넣은 요청 관리자에 다음 안부를 넣는다(2026-12-10, 위 요청 관리자의 "기억이 바뀐 뒤의 안부").
- **문턱값은 규칙 기반 생성기와 같다** (최근 관리 3일, 단골 2번). AI 가 실패해 기본 대사로 넘어가도 같은 내용으로 대답한다.
- **값은 한국어로 넣는다** (FADED → 흐려짐, AWAKENED_PLUS → 각성+). 영어 값만 주면 작은 모델이 뜻을 놓친다.
- **손님은 관람만 한다.** 손님이 탭·안부·관리·이야기·끌어당기기를 하면 후보가 비고, 요청 관리자가 아무것도 띄우지 않는다. 손님 장면에는 선명도를 넣지 않는다.
- **대화 기억 저장은 게임이 한다.** 구성기는 받은 기억(요약, DaysAgo, Recalled)으로 판단하고, `Finish` 가 띄운 뒤 남길 기억(들려준 실화, 꺼낸 지난 대화)을 돌려주고 `MemoryToMark` 의 꺼냈음 표시를 바꿀 뿐이다. 게임은 남길 기억을 뒤에 붙이고, 바뀐 표시를 저장한다. 안부 대답 같은 다른 대사를 요약해 남기는 일은 하지 않는다.
- **`Finish(response)` 는 요청마다 한 번 부른다.** 반응을 띄웠으면(SLM 이든 기본 대사든) 기억에 남길 것을 돌려주고, 띄우지 못했으면(화면 종료 · NPC 전환 · 같은 도깨비의 새 요청으로 밀림 · 기본 대사도 실패) 이 요청에 고른 실화를 "안 들려줌"으로 되돌린다.

## 이름 짓기 반응

각성 리빌 화면(3페이즈 클리어 직후)이나 정령 상세의 "이름 수정"에서 주인이 이름을 지어 주고, 서버가 금칙어 검사를 통과시켜 저장하면(`PATCH /api/relics/{relicId}/spirit-name` 성공) 도깨비가 그 이름을 받아 기뻐한다.
서버가 거절하면(400 `C001`) 부르지 않는다 — 거절 사유는 서버 문구로 안내한다. 서버는 운영자 사칭과 함께 공통 금칙어(`forbidden.json`) 가운데 `blocksNames: true` 인 해로운 말 묶음(욕설·비하·밀어내기·퉁명스러움·위협·낮춰 부르기)이 든 이름을 거절한다 — 빌드가 이 패키지의 `forbidden.json` 을 그대로 실어 쓴다(사본 없음). 목적은 다른 반응과 같다: 주인이 도깨비에게 정이 들게 하는 것. **어떤 이름이든 평가하거나 밀어내지 않고 기뻐한다.**

```csharp
builder.NameFilter = filter;                       // 한 번 — 출력 검사기와 같은 공통 금칙어 필터

// 이름 짓기가 성공한 뒤
NpcContext context = builder.Build(new NpcContextInput
{
    RelicId = relicId,
    Mode = InteractionMode.Owner,
    Input = NpcInputs.Name,
    Today = exhibitionToday,
    Nickname = me.nickname,                        // 이름에 닉네임이 들어 있으면 그것을 기뻐한다
    CareCount = spirit.careCount,
    SpiritName = response.relic.spiritName,        // 서버가 저장한 이름 (기본 이름으로 되돌렸으면 기본 이름)
    PreviousSpiritName = spiritNameBefore,         // 바꾸기 전에 보이던 이름
    SpiritNameReset = sentNull,                    // name: null 로 보내 기본 이름으로 되돌렸는지
    DefaultSpiritName = response.relic.spiritDefaultName   // 기본 이름 (서버 RelicCard·작업대·전시관 응답의 spiritDefaultName). 비우면 페르소나 이름 — 지금은 아홉 모두 페르소나 이름과 같고, 페르소나가 없는 도깨비는 넘겨야 '처음 지어 줌'·'되돌림'을 가른다
});
NpcResponse reaction = await manager.RequestAsync(context.Request, ct);   // 위의 response 는 서버의 이름 저장 응답이다
context.Finish(reaction);                           // 다른 반응처럼 한 번 부른다 — 이름 짓기는 남길 기억이 없어 늘 null
// 띄우는 법은 다른 반응과 같다 (행동 like_name → Positive 애니메이션)
```

**말하는 것**

| 바뀐 꼴 (`name_change`) | 언제 | 상황 문장 | 할 일 |
|---|---|---|---|
| `first` | 바꾸기 전이 기본 이름(또는 모름) | "주인이 처음으로 이름을 지어 주었다." | 아래 여섯 가지를 돌린다 |
| `rename` | 지어 준 이름을 다른 이름으로 | "주인이 새 이름을 지어 주었다." | 바꿈의 여섯 가지 ('처음으로' 없이) |
| `restore` | 서버가 저장한 이름이 기본 이름 (기본 이름을 모를 때만 `SpiritNameReset` 으로 가른다 — 되돌림 표시가 남아 있어도 지은 이름이 오면 되돌림이 아니다) | "주인이 이름을 원래 이름으로 되돌렸다." | 아래 네 가지를 돌린다 |
| (없음) | 같은 이름을 다시 저장 · 손님 | 후보 없음 → 아무것도 띄우지 않는다 | |

처음·바꿈이면 그 이름에서 기뻐할 거리를 하나(이 순서로 처음 맞는 것) 고른다 (`name_hook`). 작은 모델은 이름을 보고 기뻐할 거리를 스스로 찾지 못한다.
닉네임·닮음만 상황 문장에 덧붙이고, 짧음·긺·되풀이는 사실로만 남겨 기본 대사가 그 풀을 쓴다 (2026-11-30 — 미리 만든 대사를 상황별로 하나만 두려고. 아래 "미리 만들어 두기").

| 거리 | 조건 | 덧붙이는 문장 |
|---|---|---|
| `owner` | 이름에 주인의 닉네임(2자 이상)이 들어 있음 | "그 이름에는 지어 준 사람의 이름이 담겨 있다." ('주인의 이름'으로 쓰면 프롬프트가 호칭으로 바꿔 "발굴자의 이름"이 된다) |
| `echo` | 이름에 그 도깨비의 것(`ownThings`, '몸'·'모습', 흔한 낱말의 첫 글자인 '귀'·'배'·'볼', 다른 뜻이 흔한 '다리'('다리미') 빼고 — 두 글자 이상 낱말이나 한 글자로 된 것 전체)이 들어 있음. '귀염둥이'·'배추'가 "너의 귀와 닮았다"가 되지 않게 뺐다 (2026-12-01). 없으면 생김새·성격(`looks`)의 낱말이 들어 있음 (2026-12-09, 아래) | "그 이름은 너의 구름 무늬와 닮았다." · "그 이름은 너의 까만 옻칠과 닮았다." |
| `rhythm` | 같은 소리가 되풀이됨 (몽몽이·토리토리) | (싣지 않음 — 기본 대사의 풀만) |
| `short` · `long` | 두 글자 · 여섯 글자 이상 | (싣지 않음 — 기본 대사의 풀만) |
| (없음) | 위 어느 것도 아님 | (싣지 않음) |

되돌림에는 덧붙이지 않는다 — 원래 이름의 생김새를 기뻐하면 지어 줬던 이름을 깎아내리는 말처럼 들릴 수 있다.

**생김새·성격** (2026-12-09, `personas.json` 의 `looks`, `NpcNaming.Hook`·`MissingThingIn`). 이름만 주자 모델이 어느 도깨비든 "정말 예쁜 이름이야!"처럼 같은 꼴로 기뻐해, 그 도깨비의 생김새·성격이 대사에 드러나지 않았다. 그래서 도깨비마다 아트에서 본 생김새와 성격·좋아하는 것에서 고른 것(`thing` — 도깨비가 '내 …'로 말할 수 있는 것)과 그것을 떠올리게 하는 이름 속 낱말(`words`)을 둔다.

- **닮음**: 이름에 그 낱말이 들면 그 것을 닮은 이름이다 — 밤바다에게 '밤하늘'·'까망이' → 까만 옻칠, '진주' → 자개, 봉이에게 '공주님' → 아가씨 몸가짐, 거북이에게 '쿠키' → 구운 쿠키, 묘작이에게 '나비' → 고양이 모습. 제 것을 그대로 쓴 이름('리본' → 봉이의 리본)을 먼저 본다.
- **닮은 이름에는 닮은 것과 이름을 잇는 대사만** (2026-12-09 세 번째 — 실제 모델 E 장면 17건 중 15건이 "어흠, 이제부터 사또라 불리고 싶어."처럼 이름에만 반응했다):
  - 할 일(`NpcNaming.Task`의 `EchoTasks`): 보통 할 일 대신 닮은 것과 이름을 잇는 다섯 가지 — "내 분홍빛 몸을 보고 복숭아라는 이름을 떠올렸는지 궁금한 마음", "밤하늘이 내 까만 옻칠과 꼭 닮아 뿌듯한 마음", "구름이라는 이름을 들으니 내 구름 무늬가 생각나 기쁜 마음", "내 구운 쿠키가 마음에 들어 쿠키라는 이름을 지어 준 것 같아 뿌듯한 마음", "리본이 내 리본과 잘 어울려 신나는 마음". 받은 이름도 닮은 것처럼 실제 글자로 넣는다 (2026-12-10) — '그 이름'으로 가리키면 할 일을 옮긴 대사가 닮은 것만 말하고 받은 이름을 빼 걸렸다(PC 시험 바꿈·닮음 0/8).
  - 문법(GBNF, 기기): 닮은 이름(처음·바꿈)은 받은 이름을 쓰기 전에는 문장을 끝내지 못한다 (`PromptAssembler.MustSayName`). 이름의 자리는 정하지 않는다. 다른 한 문장 문법처럼 끝 부호 앞 글자(띄어쓰기 포함)는 30자(`SentenceMaxChars`)까지 — 끝 부호 1~3개는 따로 — 이고, 부호·띄어쓰기를 뺀 글자는 받은 이름까지 세어 `OneSentenceMinCore`(5)개 이상이다 ("밤하늘!"로 끝내지 못한다). LM Studio 처럼 문법이 없는 백엔드는 할 일에만 기댄다.
  - 첫 낱말(`PromptAssembler.NameStarters(relicId, restore, echo)`): 내 · 와 · 정말 · (그 도깨비의 감탄사) · 이름이 · 우와 — 최근 대사 기준(5)보다 많은 여섯. '벌써'·'이제'는 "벌써 쿠키라는 이름이 생겨서 설레!"로 이어져 뺐다. 첫 낱말은 할 일과 따로 요청 번호로 고르므로 할 일 다섯 어느 것에도 맞는 낱말만 둔다 — '혹시'는 묻는 말에만 맞아 기쁜 마음 할 일과 만나 "혹시 리본이라는 이름을 들으니 내 리본이 생각나 너무 기뻐."가 됐고, '어쩐지'·'그러고 보니'도 같은 까닭으로 뺐다.
  - 미리 만든 대사: 닮은 것 칸(`{닮은것}`)이 있는 견본만 넣고 꺼낸다(`NpcLineCache.EchoUsable`). 칸 없는 견본("흠, 진주라 불리고 싶어.")은 넣지 않고, 파일에 남은 것은 꺼낼 때 버린다. 칸은 닮은 것 뒤 가까이에 '닮·어울·보고·보니·보면·봤·떠올·생각·마음에'가 있을 때만 만든다 — "내 {닮은것}을 보고 지었구나?"는 어느 것으로 채워도 맞고, "내 쿠키가 맛있었구나"는 그 것에 기대어 보관하지 않는다(그 자리에서 만든 대사로는 띄운다).
  - 모델 대사: 닮은 것을 말하지 않으면(받은 이름 속 글자는 세지 않는다) 첫 시도이고 빨리 끝났을 때 한 번 더 만든다(`SlmReactionGenerator`, `EchoMissing`, 모델 호출은 많아야 두 번). 요청 관리자가 부른 그 자리 생성은 1.5초 창(`RetryOnlyWithin`) 대신 남은 시간(`ReactionRequest.TimeBudget` — `SlmTimeout` 에서 기다린 시간을 뺀 것)으로 본다: 방금 한 번 만든 만큼 남았으면 다시 만들고(PC 에서 첫 대사가 2초여도 5초 중 3초가 남으면), 모자라면 곧바로 아래 기본 대사다 (CodeRabbit 리뷰). 그래도 아니면 실패 — 요청 관리자가 '까먹은 말' 대신 닮은 것을 칸으로 넣은 기본 대사를 띄운다("야호, 내 개구리 모자랑 꼭 닮은 이름이야!", `default_lines.json` 의 `echo` 풀, lines-20 부터).
  - 이름이 받침 있는 것 + '이'('연꽃이' — 연꽃)면 "내 연꽃이랑"은 그 것 + 조사로 본다(`NpcNaming.Masked`). 단 받침 없는 말에 붙는 조사('로'·'를'·'가'·'는'… `NameOnlyParticle`)가 붙으면 "내 연꽃이로 불리고 싶어"처럼 받은 이름이라 가린다 (CodeRabbit 리뷰).
  - 닮은 것을 말했어도 이름과 잇지 않으면(같은 문장 안 닮은 것 뒤 여덟 글자 안에 '닮·어울·떠올·생각·보고·보니·봤·마음에…'가 없으면 — `NpcLineSlots.ThingLinkWords`) 말하지 않은 것과 같이 본다(`NpcNaming.MissingThingIn`, 까닭 '잇지 않음'): "내 까만 옻칠이 반짝여! 밤하늘이라니 좋다."는 이름과 상관없는 말이다 (CodeRabbit 리뷰).
- **닮지 않은 이름에는 싣지 않는다**: 닮은 것도 닉네임도 없는 이름(짧음·긺·되풀이 포함)은 그 도깨비의 것을 상황 문장에도 사실에도 싣지 않고, 미리 만든 보통 대사(견본 '누리봄')를 그대로 쓴다. 한때 이름으로 고른 시드와 "잘 어울린다"고 실었으나 닮지 않은 이름에 엉뚱한 리본·볏 이야기가 붙어 뺐다.
- 칸은 '닮'·'어울' 가까이에서만 만든다 — "내 리본처럼 고와"는 다른 것으로 채우면 어긋나 보관하지 않는다.
- `words` 에 미리 만들기 견본 이름(누리봄·하람솔·다온별·다온솔)과 닮음 견본의 끝 글자(솜·별)에 든 한 글자를 넣지 않는다 — 견본이 다른 꼴이 된다(Verify 가 본다).
- **첫 낱말에 그 도깨비의 감탄사** (`PromptAssembler.NameStarters`): 처음·바꿈의 '오', 되돌림의 '와' 자리를 말발굽 어흠 · 향산이 호호 · 구름결 저기 · 밤바다 흠 · 묘작이 히힛 · 거북이 아이고 · 개굴이 야호 · 석류동이 끼끼 · 봉이 후훗으로 바꾼다. 고마워뿐 검사는 이 낱말을 곁들이는 말로 안다("후훗, 보리, 고마워!"는 여전히 고마워뿐).

**이름은 모델이 제 말로 부른다** — 프롬프트의 사실 칸에 `- 받은 이름: 몽실이` 를 싣는다. 바뀐 꼴·거리는 상황 문장에 있어 사실 칸에 싣지 않는다. 시스템 메시지는 그대로다.

- 2026-11-30 Kanana 시험에서 모델은 거의 늘 이름을 스스로 넣었다. 예전에 코드가 대사 앞에 붙이던 앞 문장("새 이름, '보리'!"·"오, '…'!")은 같은 이름을 두 번 말하게 해 어색했고 프롬프트도 길게 해서 뺐다.
- **이름을 지어 준 일 자체에 반응한다** (2026-12-08). 관리 감사와 이름 짓기 대사가 비슷해 구분되지 않았다 — 할 일 하나("그 이름을 지어 줘서 고마운 마음")와 첫 낱말 '고마워'가 관리 감사(첫 낱말 '고마워'·'덕분에')와 같은 "고마워, 정말 기뻐!" 꼴을 만들었다.
  이름 짓기는 플레이어의 입력(지은 이름)에 반응하는 유일한 AI 대사라, 그 이름에 반응했다는 것이 대사에 드러나야 한다. 그래서
  - 할 일·첫 낱말에서 고마움을 뺐다. 할 일은 '이름'에만 있는 거리(이름이 생김·내 이름이 됨·그 이름의 소리·어울림·불리고 싶음·아끼고 싶음)를 주고, 처음·바꿈의 할 일은 모두 '그 이름'·'내 이름'으로 받은 이름을 가리킨다. 고마움은 이름 이야기에 곁들일 수는 있다("보리라니, 지어 줘서 고마워!").
  - 출력 검사가 **받은 이름이 없는 대사**(`NameMissing` — 처음·바꿈은 받은 이름을, 되돌림·부를 수 없는 이름은 그 이름이나 '이름'이라는 말을 말해야 한다)와 **이름을 빼면 고맙다는 말뿐인 대사**(`ThanksOnly` — "몽실이, 고마워!"·"예쁜 이름 지어 줘서 고마워"·"…고마운 마음 전할게")를 거른다(`NpcNaming.MissingNameIn`·`ThanksOnlyIn`). 걸리면 다시 만들고, 그래도 걸리면 기본 대사다. '새 이름'·'그 이름'만으로는 미리 정해 둔 대사와 다를 바가 없어 처음·바꿈에서는 받은 이름이 있어야 한다.
  - 파일에 30일 남는 견본은 이 검사 전에 만든 것일 수 있어, 꺼낼 때도 같은 기준으로 거른다(`NpcLineCache`).
  - Verify 는 그 도깨비의 관리 감사 기본 대사가 하나도 이름 짓기 대사로 통과하지 않는지 본다. 받은 이름이 흔한 낱말과 같으면(이름 '구름이' — 관리 감사 "구름이 걷힌 것처럼") 그 낱말이 든 말도 이름을 말한 것으로 본다.
- **할 일은 요청 번호(`Variation`)와 도깨비로 돌린다** (`NpcNaming.Task`). 하나만 두자 22건 중 13건이 그 문장을 옮긴 "… 마음에 들어(서 기뻐)"였다(2026-11-30 넷째 판).
  꼴마다 옮겨도 말이 되게 쓰고 모두 '… 마음을 한 문장으로 말한다'로 끝난다.
  처음: 이제 그 이름이 내 이름이 되어 뿌듯한 · 처음으로 내 이름이 생겨 설레는 · 그 이름이 나와 잘 어울려 신나는 · 그 이름의 소리가 좋아 즐거운 · 그 이름을 자랑하고 싶은 ('불리고 싶은'은 "…라고 불러줘서"로 이어져 금칙어에 걸려 2026-12-10 뺐다) · 그 이름을 오래 아끼고 싶은.
  바꿈: 이제 그 이름이 내 새 이름이 되어 설레는 · 새로 받은 그 이름이 나와 잘 어울려 신나는 · 그 이름의 소리가 좋아 즐거운 · 새 이름이 그 이름이라 뿌듯한 · 그 이름을 자랑하고 싶은 · 그 이름을 오래 아끼고 싶은 ('처음으로'가 없다).
  되돌림: 원래 이름이 마음에 드는 기쁜 · 익숙한 원래 이름이 편안한 · 원래 이름도 소중한 · 원래 이름이 역시 내 이름 같아 뿌듯한('돌려 줘서 고마운'은 2026-12-08 뺐다). 부를 수 없는 이름은 '그 이름' 없이 셋(이름이 생긴 기쁜 · 새 이름을 받아 설레는 · 앞으로 불릴 이름이 생겨 뿌듯한).
  미리 만든 대사의 열쇠에는 할 일이 없어, 한 열쇠에 여러 꼴의 대사가 모인다.
- 첫 낱말: 처음·바꿈은 정말·벌써·와·이제·오·이름이 ('고마워'는 관리 감사와 같은 꼴로 이어져 2026-12-08 '이제'로 바꿨다 — "이제 몽실이가 내 이름이야") ('마음에'는 "마음에 들어서 기뻐"로만 이어져, '소중히'는 "소중히 하늘이, …"처럼 꾸밀 말 없이 이름이 이어져 뺐다) ('앞으로'·'자꾸'는 "앞으로 까망이가 마음에 들어서"·"앞으로 달님과 함께라면"·"자꾸 별이가 마음에 들어서"처럼 어긋난 말로 이어져 뺐다), 되돌림은 원래·정말·내 이름은·와·이 이름도·그래 ('고마워'는 같은 까닭으로 '내 이름은'으로 바꿨다, '익숙한'은 "익숙한 묘작이는 …"처럼 뒤의 이름을 꾸며 뺐다) (요청 관리자가 최근 대사와 겹치지 않게 고른다). 페르소나 도깨비는 '오'(되돌림은 '와') 자리가 그 도깨비의 감탄사다 (2026-12-09, 위 "생김새·성격"). '덕분에'는 "덕분에 이름 지어 줘서"가, '역시'는 "역시 기뻐"가 어색한 말 묶음에 걸리고, '다시'는 다시 만난 인사로 이어져 넣지 않았다.
- 모델이 쓴 이름은 검사할 때 자리 표시(`NpcNaming.Placeholder` "도래솔")로 바꿔 보고, 띄울 때 되돌린다. 바꾸는 것은 읽은 대사 값뿐이다 — 모델 출력 전체에서 바꾸면 이름이 JSON 키·행동 ID의 일부일 때('in' → "l도래솔e", 'na' → "like_도래솔me") 모든 대사가 거절됐다(2026-12-01 점검).
  길이에 맞춰 자르는 것은 띄울 대사(이름을 되돌린 대사)로 하고, 자른 앞부분을 다시 가려 내용을 검사한다(`FitShown`). 가린 대사로 자르면 길이가 이름 길이만큼 달라
  짧은 이름('보리')은 화면에 들어가는 대사가 `TooLong` 으로, 긴 이름('하얀별빛나래구름이')은 화면에서 잘려 나갈 둘째 문장까지 남아 그 문장의 금칙어로 거절됐다(CodeRabbit 리뷰 두 건).
  이름 짓기의 어색한 말 검사(인사·불러 준 일·설명문·할 일 옮김·"네 이름")도 이름을 가린 대사로 본다 — 지은 이름 '설레는마음'·'네이름'이 그 검사에 걸렸다(CodeRabbit 리뷰). 이름 밖의 모델의 말은 그대로 거른다. 사용자가 지은 이름이 검사에 들어가면 닉네임이 든 이름은 호칭 검사에, 영문 이름은 외국어 검사에, 되돌린 원래 이름은 자기 이름 지우기에 걸렸다(N06). 이름 밖의 닉네임·영어·원래 이름은 예전처럼 본다.
  되돌린 대사로 한 번 더 금칙어(이름과 이어져 생기는 해로운 말 — '저리' + '가는')와 반복을 본다. 대사 품질용 묶음(날씨·작별…)이 **이름 안에서만** 걸리면 거르지 않는다('소나기'는 날씨 이야기가 아니다).
- **할 일은 옮겨도 말이 되게 쓴다.** 작은 모델은 할 일 문장을 대사로 옮긴다. "원래 이름도 좋다는 마음을 …"은 "원래 이름도 좋다는 묘작이의 마음"으로, "… 마음에 들어서 기뻐한다"는 "까망이가 마음에 들어서 기뻐해."(제 기분을 남 얘기하듯)로 옮겨졌다. 그래서 감정 움직씨 없이 '… 기쁜 마음을 한 문장으로 말한다'로 쓴다. 옮긴 꼴('~다는 …마음'·'드는 기쁜 마음'·'기뻐해/기뻐한다')은 출력 검사가 거른다 (`TaskCopy`, `NpcNaming.TaskEchoIn`).
- **이름을 잘못 쓰면 거른다** (`NpcNaming.NameMisuseIn`, 모델이 쓴 이름은 자리 표시로 바꿔 본다): 자기 이름을 남처럼("달님과 함께라면"·"구름이처럼" — `NameMisuse`), 부르는 말처럼(문장 끝의 "…, 불꽃이."·"보리야!" — `NameMisuse`, 문장 앞의 "불꽃이, 정말 마음에 들어!"와 이름을 알리는 "내 이름은 보리야!"·"난 보리야."는 통과), 상대의 이름이라고("네 이름이 마음에 들어" — `WrongSubject`, 다듬기 전 대사도 띄우는 문장 수만큼 본다. 이름에 주인 닉네임이 든 `owner` 는 통과), 이름끼리 견줌("원래 이름이 더 좋아서"·"전 이름보다" — `NameCompare`, '이름이 더'·'이름보다'만 본다. "새 이름이 생기니 더 기뻐!"는 통과).
  닮음 거리에서 나의 것을 가리키는 말("내 날개")은 이름이 아니라 그 것이다 — 이름이 닮은 것과 같아도('날개') 가리지 않는다(Copilot 리뷰).
- **제 기분을 설명문으로 말하지 않는다** (`Narration`, `NpcNaming.NarrationIn`): 해라체 '-ㄴ다/-는다' 끝맺음("…맴돌며 설렘을 느낀다." — 다섯째 판 N15). 마침표·말줄임으로 끝나거나 부호 없이 끝날 때만 거른다 — '좋다!'·'근사하다!'(그림씨 감탄)와 느낌표로 끝나는 말로 하는 감탄("와, 신난다!"·"새 이름이라 설렌다!")은 통과(Copilot 리뷰).
- **자기 이름을 화제로 세워 제 마음을 남 얘기하듯 말하지 않는다** (`NameMisuse`): "익숙한 묘작이는 원래 이름을 지켜줘서 고마워"(일곱째 판 N12 — 되돌림은 받은 이름이 자기 이름이라 잦다). '이름(은/는) … 고마워·기뻐·설레·신나·행복'을 거른다. "보리는 정말 예쁜 이름이야"·"보리가 마음에 들어서 기뻐"는 통과.
- **이름을 받는 쪽을 뒤바꾸지 않는다** (`WrongSubject`): "받는 사람의 정성이 느껴져서"(N06·N07) — 받는 쪽은 도깨비 자신이다. **자기 이름을 남처럼 부르려 하지 않는다** (`NameMisuse`): "소중히 콩이2를 부르고 싶어"(N14) — "콩이2로 불러 줘"는 통과.
- **할 일의 감정 낱말 + '마음'을 옮긴 말은 거른다** (`TaskCopy`): "이 이름도 소중한 마음을 담아 줘서"(N12, 할 일 "원래 이름도 소중한 마음을 …") — 설레는·신나는·~싶은·편안한·소중한 마음. '기쁜·고마운 마음'은 흔한 말이라 뺀다.
- **문맥으로 보는 오타**: '마음에 드러서'·'맘에 드러!'의 '드러'는 '들어'로 고친다(`NpcLineChecks.FixTypos`, run.py `fix_typos` 와 같다). '드러' 낱말을 막지 않는다 — 뒤에 나·내·누가 오는 '드러나다'·'드러내다'·'드러눕다'는 그대로다.
- **아직 불러 준 적 없는 이름을 불러 준 것처럼 말하지 않는다** (`CalledBefore`, `NpcNaming.CalledBeforeIn`: 불러 줘서·불러 주니·불러 준·불러 줬·불렀). "앞으로 까망이로 불러줘서 고마워"는 이미 부른 일을 전제로 한다 — 주인은 이름을 지어 줬을 뿐이다. "앞으로 불러 줘"·"불러 줄래?"·"지어 줘서 고마워"는 통과한다. 기본 대사도 두 검사를 지킨다(Verify).
- **원래 이름으로 되돌리면 반가운 인사를 거른다** (`NameGreeting`, `NpcNaming.GreetingIn`: 반갑·반가·어서 와·안녕·다시 만나·보고 싶었). N11 "정말 반가운 향산이!"·N12 "정말 반갑다, 발굴자야!"처럼 다시 만난 인사가 됐다. 걸리면 다시 만들거나 기본 대사(되돌림 풀에도 인사가 없다 — Verify 가 본다).
- 기본 대사(규칙 기반)는 `default_lines.json` 의 `like_name` 풀이다. 거리의 풀을 먼저, 없으면 바뀐 꼴의 풀.
  **받은 이름을 넣는다 (2026-12-10, lines-22)**: 처음·바꿈 풀에 2개, 닉네임·되풀이·짧음·긺 풀에 1개씩 `{이름}{조사:이라는}` 칸 대사를 더했다("야호, 이제 나는 {이름}{조사:이야}!" → "야호, 이제 나는 보리야!").
  부를 수 있는 이름이면 칸 대사만 써서 받은 이름에 바로 반응하고, 부를 수 없는 이름이면 칸을 채우지 못해 예전의 이름 없는 대사를 쓴다(바뀐 꼴 풀에는 이름 없는 대사가 3개 이상 남아 있다). 되돌림 풀은 그대로다.
  닮음 풀에도 이름 칸과 닮은 것 칸이 함께 든 대사를 하나씩 더했다(lines-23, CodeRabbit 리뷰) — 닮음 풀을 바뀐 꼴 풀보다 먼저 골라, 이름 칸 대사가 없으면 닮은 것만 말하고 받은 이름은 부르지 않았다("…까망이, 내 까만 옻칠을 보고 지었구나.").
  이름 짓기에서 모델이 실패하면(시간 초과·검사 실패·오류) 까먹은 말이 아니라 이 기본 대사를 띄운다 — 이름을 받은 순간에 "까먹었어"는 이름에 대한 반응이 아니다. 미리 만든 대사가 없고 기기가 느릴 때도 이 대사가 바로 나간다.
  **칸을 채운 뒤 길이를 본다 (Copilot 리뷰)**: 기본 대사도 띄울 대사의 길이 한도(기본 40자 + 여유 5자 — `NpcOutputValidator.DefaultDeliveredFor`, 손님 관람은 25 + 5) 안이다.
  칸을 채워 넘으면(이모지 여럿이 든 긴 이름 — '분홍🌸×8'(C# 길이 18)을 향산이의 닮음 대사 "호호, {이름}, 내 {닮은것}…"에 넣으면 46자) 그 대사는 쓰지 않고 이름 칸 없는 짧은 대사로 내려간다
  (`RuleBasedReactionGenerator.MaxLineLength`). 요청 관리자는 모델 생성기의 한도를 규칙 생성기에도 맞추고, 모델 생성기(`SlmReactionGenerator`)가 아닌 생성기를 쓰는 관리자도
  보관한 칸 있는 대사를 꺼낼 때 이 기본 한도를 쓴다 — 예전에는 길이 제한이 출력 검사기 안에만 있어, 칸을 채운 기본 대사와 그 관리자의 꺼내기는 제한 없이 나갔다.

**서버가 저장한 이름은 부른다** (`NpcNaming.Usable`) — 이름을 막는 기준은 서버와 같은 `blocksNames` 묶음이다. 날씨·작별·설명문 같은 대사 품질용 묶음에 닿는 이름('소나기'·'잘가람'·'화면이')은 서버가 저장하고 도깨비도 부른다.
서버와 목록이 어긋나 해로운 말이 든 이름이 오거나, 따옴표·꺾쇠·역슬래시·제어 문자가 있거나 20자를 넘으면, 도깨비는 똑같이 기뻐하되 이름을 입에 올리지 않는다(프롬프트에 '받은 이름'을 싣지 않는다) — 방어로 남겨 둔다. `builder.NameFilter` 를 넣지 않으면 글자만 본다.

**기억에 남기지 않는다** (2026-11-30 결정) — 이름을 받은 일은 대화 기억(`MemoryToSave`)에 남기지 않아, 안부에서 지난 대화로 꺼내지 않는다. 시험하며 예전에 저장된 이름 기억(`like_name`)이 있어도 안부는 그것을 꺼내지 않고 다른 기억(들려준 이야기 등)은 예전처럼 꺼낸다.

**미리 만들어 두기** (2026-11-30) — 다른 반응처럼 칸 있는 대사로 미리 만들어, 이름이 오면 모델 없이 바로 띄운다.

2026-12-10 부터는 **로딩 때부터** 만든다 — `PrefetchTemplates(state)` 가 주인 장면이면 이름 짓기 견본도 넣는다(위 "로딩 화면 진행률·기다리기"). 폰은 대사 하나에 수십 초라 이름 짓기 화면을 열 때 넣으면 이름을 다 치기 전에 끝난 적이 없었다.
차례는 안부 묻기 뒤(모든 상황 1개 → 안부 5개 → 이름 짓기)이고 상황마다 2개(`NameTarget`)다. 아래처럼 화면을 열 때 다시 넣어도 된다 — 이미 있으면 만들지 않는다.
**처음 이름 짓기는 한 번**: 처음 지어 준 이름에 반응하면(미리 만든 대사·그 자리 생성·기본 대사 어느 것이든) 그 도깨비의 처음 이름 짓기 작업과 남은 대사를 지우고 다시 채우지 않는다(`NpcLineCache.RemoveFirstNaming`). 만드는 중이던 것도 멈춘다. 바꾸기·되돌리기는 예전처럼 쓴 만큼 채운다.
지우는 대사는 칸 있는 대사와 서버 값까지 같은 대사(`Prefetch` 로 미리 만든 것) 둘 다이고, 열쇠의 사실 목록을 값의 경계대로 읽어 `name_change=first` 인 것만 고른다 — 상황 문장에 같은 글자가 든 이름 바꾸기 대사는 남긴다.
막 모델에 넣으려던 작업이 그 사이 줄에서 빠졌으면(처음 이름 짓기를 마침) 넣지 않고 끝낸다(CodeRabbit 리뷰).

```csharp
// 이름 짓기 화면(각성 리빌·정령 상세의 이름 수정)을 열 때 — 사용자가 이름을 치는 동안 만든다 (기다리지 않는다)
manager.PrepareAsync(relicId);                      // 먼저 그 도깨비를 미리 읽힌다 — 안 하면 모델이 다른 도깨비를 기억해 아래 미리 만들기가 30초(PrefetchSwitchIdleDelay) 뒤에야 시작한다
NpcContextInput screen = state;                     // 지금 상태 (선명도 등) — Input 은 무시한다
screen.PreviousSpiritName = relic.spiritName;       // 지금 보이는 이름 (기본 이름이면 '처음 지어 줌', 아니면 '바꿈' + '원래 이름으로')
foreach (ReactionRequest template in builder.PrefetchNamingTemplates(screen))
{
    manager.PrefetchTemplate(template, 1);
}
// 이름 짓기가 성공한 뒤의 요청은 위와 같다 — 같은 꼴·거리의 미리 만든 대사가 있으면 이름 칸을 채워 바로 (response.Note == PrefetchedNote)
```

- 견본 이름으로 만들고 만든 대사의 이름을 `{이름}` 칸으로 남긴다(`NpcLineSlots`). 뒤의 조사는 `{조사:이라는}` 칸이 되어, 채울 때 실제 이름의 받침에 맞는 꼴을 고른다
  ("누리봄이라는" → "보리라는"·"별빛이라는", "누리봄으로" → "하늘결로"(ㄹ 받침)·"별빛으로", 숫자는 읽는 소리, 영문은 받침 없음으로).
  **낱말 끝 받침 규칙은 하나다 (2026-12-10)**: 이름·닉네임·호칭·닮은 것 뒤에 조사나 부르는 말('아'·'야')을 고르는 곳은 모두 `NpcLineSlots.FinalKind`(`HasFinal`·`HasRieulFinal`·`Particle`·`Vocative`)를 쓴다 —
  할 일의 조사, 이름 칸, 부르는 말, 조사 고치기(`RefitParticle`), 높임 조사 고치기, 틀린 조사 검사(`WrongParticle`)가 같은 답을 낸다(닉네임 '도윤7' → "도윤7아"·"도윤7이"). 예전에는 곳마다 한글 받침만 보는 규칙을 따로 두어,
  한 곳을 고치면(CodeRabbit 리뷰 '날개1') 다른 곳이 어긋났다. run.py 도 `final_kind` 하나를 쓰고, Verify 의 `CheckFinalRule` 과 규칙 함수 견주기(`finalRule`)가 숫자·영문 닉네임으로 모든 곳을 본다.
  낱말 안의 글자를 보는 형태 규칙(용언 활용 등)은 한글만 다루므로 따로 둔다.
  이름이 다른 낱말에 붙었거나("누리봄스럽게"·"새누리봄"), 모르는 조사가 붙었거나, 견본 이름의 일부만 남은 대사("누리 정말 좋아")는 칸으로 만들 수 없어 보관하지 않는다.
  채울 때는 모든 칸을 한 번에 바꾼다(`NpcLineSlots.Fill`) — 넣은 닉네임·이름에 칸 모양 글자('{이름}')가 들어 있어도 다시 칸으로 읽지 않는다. 모르는 조사 칸이 남으면 그 대사는 쓰지 않는다.
- 열쇠(`NpcLineCache.TemplateKeyOf`)에는 이름이 없다(바뀐 꼴·거리·상황은 남는다) — 실제 이름이 같은 꼴·거리면 그 대사를 쓴다. 닉네임·친밀도도 열쇠에 없다(호칭 칸).
- **견본은 상황별로 하나** (2026-11-30): 보통 '누리봄'(짧음·긺·되풀이도 같은 열쇠) · 닉네임이 듦 '다온별'(견본 닉네임 '다온') · 닮음(그 도깨비의 첫 닮은 것 — '갓솜'·'향솜'·'날개솜'·'자개솜'·'털솜'). 바꾸는 화면이면 '원래 이름으로' 하나를 더 — 처음 짓기 셋, 바꾸기 넷.
  견본 이름이 지금 이름과 같으면 같은 거리의 다음 이름을 쓴다(보통 '하람솔', 닉네임 '다온솔', 닮음은 끝 글자 '별') — 같은 이름은 '그대로'(반응 없음)라 그 상황의 견본이 빠졌다.
  예전에는 거리마다·닮은 것마다 만들어 도깨비마다 10개 안팎이었고, PC 시험에서도 미리 만들기가 5분을 넘었다. 쓰면 쓴 상황 하나만 다시 만든다(`RefillAfterUse`).
  닉네임이 든 이름은 이름 속 닉네임을 `{이름}` 칸이, 상대를 부르는 말을 `{호칭}` 칸이 맡아 실제 닉네임·이름으로 채운다 — 친밀하든('도윤') 아니든('발굴자') 같은 대사를 쓴다.
  칸을 채운 뒤의 규칙 검사(시간대·호칭·기록)도 이름을 자리 표시로 바꿔 본다 — 이름 속 닉네임을 '친밀하지 않은데 닉네임으로 부름'으로 보지 않게.
- 닮음은 무엇을 닮았든 한 견본이다: 닮은 것은 `{닮은것}` 칸(뒤의 조사는 `{것조사:이랑}` — 채울 때 받침에 맞게)이 되고, 열쇠의 상황 문장에서도 닮은 것("그 이름은 너의 날개와 닮았다.")을 칸으로 바꾼다.
  '날개솜'으로 만든 "날개솜, 내 날개랑 꼭 닮아서 좋아."를 '구름이'가 받으면 "구름이, 내 구름 무늬랑 꼭 닮아서 좋아.", '향기'면 "…내 향이랑…". 다른 낱말의 일부인 닮은 것('털어놓자면'의 '털')은 칸으로 만들지 않고 그대로 둔다.
  닮은 것 칸은 닮았다는 말("…랑 꼭 닮아서", "…을 닮은")로만 보관한다 — 그 것에 기대는 꾸밈("내 털처럼 보송한")은 '발톱'을 닮은 이름에 채우면 "내 발톱처럼 보송한"이 된다(Copilot 리뷰).
  견본 이름의 조각은 닮은 것을 칸으로 바꾼 뒤에 본다 — 닮은 것 전체("구름 무늬")가 아닌 조각("구름 같은 이름")만 남으면 보관하지 않는다(CodeRabbit 리뷰).
- 한 번 만든 견본은 파일에 30일 남아(`NpcLineFileStore`), 다음부터는 쓴 만큼만 다시 만든다.
- 닉네임이 든 이름의 반응에서는 "네 이름이 들어 있어"의 '네'를 말투 다듬기가 지우지 않는다 — 다듬기는 상대를 가리키는 '네'를 호칭으로 바꿨다가 지우는데(대부분의 대사에 맞다), 여기서는 그것이 하려는 말이라 "이름이 들어 있어서 더 좋아"처럼 뜻이 빠졌다.
- 2026-12-10 전에는 모든 미리 만들기(`PrefetchTemplates`)에 넣지 않고 따로 불렀다(드물게 쓰는 반응이라). 이제 로딩 때 넣되 상황마다 2개·안부 뒤 차례로 모델을 덜 쓰게 했다. 넣지 않으려면 `builder.IncludeNamingInPrefetch = false`.
- 꺼낼 때 칸을 채운 대사를 지금 규칙으로 다시 검사한다(실제 이름은 자리 표시로 바꿔 본다) — 걸리면 버리고 그 자리에서 만든다. 쓴 만큼 다시 만들기(`RefillAfterUse`)에도 이름 짓기가 들어 있다.

**아직 하지 않은 것**
- `run.py`(프롬프트 시험)에는 이름 짓기 장면이 없다. 이 프롬프트는 C# 에만 있고, Verify 는 가짜 모델로 흐름과 규칙만 확인한다. 실제 모델로는 `verify.bat --live-name` (아래 "Unity 없이 확인하기")으로 이름 짓기 시나리오만 돌린다. `--live` 의 "컨텍스트 구성기가 만든 요청"에도 셋이 들어 있다.
- 미리 만들기가 끝나기 전에 온 요청(처음 연 화면에서 이름을 빨리 지은 경우 등)은 그 자리에서 만들어 `SlmTimeout` 을 넘기면 기본 대사로 답한다.

## 실화 이야기 돌리기

이야기는 **AI 로 만들지 않는다.** 2B 모델(Gemma 4 E2B)은 실화를 풀어 말하다 자료에 없는 일을 지어내거나 필요한 사실을 빼먹었고, 두세 문장을 쓰다 길이 제한에 걸리는 일도 많았다. 그래서 검수한 이야기 대사 3개(`default_lines.json` 의 `stories`)를 차례로 꺼내 쓴다. 요청 관리자는 이야기 요청에 SLM 을 부르지 않고(`Note` 가 `NpcRequestManager.FixedLinesNote`), SLM 생성기와 프롬프트 조립기도 이야기는 맡지 않는다(`Unsupported`, `null`).

어느 실화를 들려줄지는 **게임이 정한다.** 컨텍스트 구성기가 `StoryRotation` 으로 고르고(0 → 1 → 2 → 0 …), `verified_story`(실화 문장)와 `story_index`(번호)를 넣는다. 규칙 기반 생성기가 그 번호의 이야기 대사를 고른다.

- 앱을 다시 켜도 이어 가려면 `StoryRotation.History` 를 저장했다가 `Restore` 한다. 같은 `StoryRotation` 을 구성기와 규칙 기반 생성기에 함께 넘긴다.
- 요청을 만들 때 `Take` 로 들려준 것으로 기록하고 표(`StoryTicket`)를 받는다. 반응을 띄우지 못하면 `context.Finish` 가 `Return(ticket)` 으로 **고르기 전 자리로 되돌린다** — 처음 고른 실화면 "안 들려줌"으로, 다 들려준 뒤 다시 고른 실화면 원래의 오래된 자리로. 그사이 다른 요청이 고른 실화는 건드리지 않고, 같은 실화를 그 뒤에 다시 들려줬으면 되돌리지 않는다.
- 들려준 이야기는 대화 기억(`MemoryToSave`, "주인에게 암행어사 이야기를 들려줬다")으로 남아 다음 안부에서 지난 대화로 꺼낼 수 있다.
- 페르소나가 없는 도깨비(지금은 없다)는 `NpcContextInput.RealStory`(서버 `realStory`)를 문장 단위로 나눠 같은 방식으로 돌리고, 자료 문장을 그대로 싣는다.
- 실화 조각은 서버 `realStory` 를 나눈 것이라 사실을 바꾸거나 보태지 않았다. 고치려면 `personas.json` 의 `stories` 와 `default_lines.json` 의 `stories` 를 같은 순서로 함께 고친다.

## 공통 금칙어로 거르기

```csharp
var filter = new NpcLineFilter(NpcContentLoader.FromResources<ForbiddenCatalog>("Npc/forbidden"));

ForbiddenMatch bad = filter.Find(line);   // 없으면 null. 로그에 bad.ToString() → "밀어내기:놔"
```

SLM 대사는 출력 검사기(`NpcOutputValidator`)가 이 필터로 거르므로 따로 부를 일은 없다.

- 묶음: 욕설·비속어, 비하·조롱, 밀어내기('놔', '저리 가', '손대지 마', '귀찮' 등), 지나친 퉁명스러움·무시('관심 없', '어쩌라고', '쳇' 등), 위협.
- `blocksNames: true` 인 묶음(욕설·비하·밀어내기·퉁명스러움·위협·낮춰 부르기)은 이름에도 쓴다: 서버 `ForbiddenWordFilter` 가 빌드에 실린 이 파일을 읽어 그 묶음이 든 닉네임·도깨비 이름을 저장하지 않고, `NpcNaming.Usable`·`NpcLineFilter.FindInName` 이 같은 묶음만 본다. 묶음을 고치면 서버 이름 검사도 함께 바뀐다(서버 `ForbiddenWordFilterTest` 가 여섯 묶음인지 본다).
- 대사와 낱말의 공백을 지운 뒤 찾는다('손 대지 마'도 걸린다). `patterns` 는 정규식으로, '놓아.'·'놓아라'는 걸고 '여기 놓으면'은 통과시킨다.
- 금칙어는 프롬프트에 늘어놓지 않는다. 작은 모델은 프롬프트에 나온 말을 오히려 쓴다. 프롬프트에는 "정이 들게 하는 것이 목적"이라는 원칙만 적고, 걸러 내기는 이 필터가 한다.

## 요청 관리자 쓰기

게임 코드는 생성기를 직접 부르지 않고 요청 관리자만 부른다.

```csharp
var filter = new NpcLineFilter(NpcContentLoader.FromResources<ForbiddenCatalog>("Npc/forbidden"));
var slm = new SlmReactionGenerator(
        backend,                                   // INpcModelBackend: 폰은 LlmUnityModelBackend, 에디터·개발은 LmStudioModelBackend. 모델 없는 빌드면 slm 대신 null
        new PromptAssembler(personas, actions),
        new NpcOutputValidator(filter, personas)); // 페르소나를 넘겨야 자기 이름·존댓말 반말 섞기를 거른다
var manager = new NpcRequestManager(slm, new RuleBasedReactionGenerator(lines))
{
    SlmEnabled = deviceMeetsSpec,                  // 저사양 기기면 false → 처음부터 기본 대사
    SlmTimeout = TimeSpan.FromSeconds(3)           // 실기기 측정으로 정한다
};

await slm.LoadAsync(ct);                           // 전시관에 들어갈 때 (안 올라왔어도 요청은 기본 대사로 처리된다)

manager.PrepareAsync(relicId);                     // 도깨비를 탭해 확대할 때. 기다리지 않는다 (시스템 프롬프트를 미리 읽힘)
NpcResponse response = await manager.RequestAsync(request, screenClosing.Token);
if (response.ShouldShow)
{
    PlayAnimation(response.Reaction.ActionId);
    ShowBubble(response.Reaction.Line);
}
Debug.Log(response.Note);                          // 예: "SLM 시간 초과(3000ms) → 기본 대사"

manager.Cancel(relicId);                           // 다른 NPC 로 전환할 때
manager.CancelAll();                               // 전시관을 나가거나 정화 미니게임에 들어갈 때 (그 뒤 slm.Unload())
```

**기본 대사로 대신하는 경우** (`ShouldShow` true, `UsedFallback` true)

- **그 자리 생성이 실패하면 까먹은 말 (2026-12-09).** 모델을 부른 뒤의 실패(시간 초과·출력 검사 실패·런타임 오류)는 다시 만들지 않고(`SlmReactionGenerator.MaxAttempts` 1) 기본 대사 대신 "하려던 말이 있었는데 까먹어버렸어"에 끝 `...`·`ㅠ`·`ㅜㅜ` 중 하나를 붙여 띄운다(`NpcRequestManager.ForgotLines`, 최근 대사에 없는 것을 차례로). 행동·대상은 기본 대사가 고른 것 그대로이고 `UsedFallback` 도 true, `Note` 끝은 `→ 까먹은 말`(`ForgotNote`).
  - 정화 부탁 장면(흐려짐·재봉인 안부 — `AsksCare`)은 부탁이 빠지지 않게 아래 표대로 기본 대사다. 이름 짓기도 기본 대사다 — 받은 이름(`{이름}` 칸)이나 닮은 것(`{닮은것}` 칸)을 넣어 그 이름에 반응한다(2026-12-10). 모델을 부르지 않은 경우(SLM 꺼짐·미준비·멈춤·느린 기기·같은 상황을 기다리다 시간 초과·페르소나 없음)도 기본 대사다.
  - 미리 만들기(플레이어가 기다리지 않는 생성)는 예전처럼 2번까지 만든다(`BackgroundMaxAttempts`) — 보관함이 차는 속도를 지킨다.
  - 예전처럼 늘 기본 대사를 띄우려면 `ForgetOnFailure = false`. 다시 만들기를 되살리려면 `MaxAttempts = 2`.

| 경우 | SLM 을 부르나 | `Note` |
|---|---|---|
| 이야기 듣기 (늘 정해진 이야기 대사) · 처음 깨어남 (늘 `thank_awaken` 풀) | 아니오 | 정해진 대사 (이야기·처음 깨어남) (`FixedLinesNote`) |
| 끌어당기기 (끌려갈 때 — **대사 없음**) | 아니오 | 끌려갈 때는 대사 없음 (`SilentNote`). `Reaction.Line` 이 빈 글이면 **말풍선 없이** 행동(`struggle_*`)의 Struggle 애니메이션만 재생한다 |
| SLM 을 끈 기기(저사양) · 모델 없는 빌드 | 아니오 | SLM 꺼짐 … → 기본 대사 |
| 모델을 아직 안 받았거나 안 올라옴 (`IsReady` false) | 아니오 | 모델이 아직 준비되지 않음 → 기본 대사 |
| 모델이 멈춤 (`SlmStalled` — 취소한 생성이 `CancelHold`가 지나도 끝나지 않음) | 아니오 | `StalledNote` (모델이 멈춤 → 기본 대사). 이 메모가 나오면 프롬프트 읽기 중 취소 버그가 다시 난 것일 수 있다 |
| 기기가 느림 (`LiveTooSlow` — 최근 생성 중앙값 > `SlmTimeout`, 2026-12-08) | 아니오 ("음..."도 없음, 뒤의 생성도 멈추지 않음) | 기기가 느려 그 자리에서 만들지 않음(최근 생성 …ms > 3000ms) → 기본 대사 (`SlowDeviceNote`) |
| 시간 초과 | 예 (기다리지 않고 버림) | SLM 시간 초과(3000ms) → 까먹은 말 (정화 부탁 장면·이름 짓기·`ForgetOnFailure` false 면 → 기본 대사) |
| 출력 검사 실패 | 예 (`MaxAttempts` 번, 기본 1) | SLM 실패 InvalidOutput (Repeated: 최근 대사 '…' 와 같음 …) → 까먹은 말 (정화 부탁 장면·이름 짓기·`ForgetOnFailure` false 면 → 기본 대사) |
| 페르소나 없는 도깨비 (지금은 없다) | 예 (모델 호출 전에 바로 실패) | SLM 실패 Unsupported … → 기본 대사 |
| 런타임 오류, 생성기 예외 | 예 | SLM 실패 Error (…) → 까먹은 말 (정화 부탁 장면·이름 짓기·`ForgetOnFailure` false 면 → 기본 대사) |

**아무것도 띄우지 않는 경우** (`ShouldShow` false)

| 경우 | 어떻게 알리나 |
|---|---|
| 화면을 닫음 | `RequestAsync` 에 넘긴 ct 를 취소 |
| 다른 NPC 로 전환 | `Cancel(relicId)` |
| 전시관을 나가거나 정화 미니게임에 들어감 | `CancelAll()` |
| 같은 도깨비에게 새 요청이 옴 | 자동 (옛 요청을 버린다) |
| 후보가 없음 | 자동 (생성기를 부르지 않는다) |

- 시간 초과와 화면 닫기는 둘 다 취소지만, 요청 관리자가 자기가 건 시간 초과인지 구분한다. 시간 초과만 기본 대사로 대신한다.
- 모델 런타임이 취소에 늦게 반응해도 `SlmTimeout` 이 지나면 기다리지 않는다. 늦게 끝난 생성 결과는 버린다.
- `RequestId` 는 시도(SLM, 기본 대사)마다 요청 관리자가 새로 붙이고, 결과의 `RequestId` 가 다르면 버린다. `InteractionId` 는 비어 있을 때만 붙인다.
- 도깨비마다 진행 중인 요청은 하나다. 손님 관람처럼 여러 도깨비가 동시에 말풍선을 띄우는 것은 서로 밀어내지 않는다.
- 예외를 던지지 않는다(요청이 null 일 때만 `ArgumentNullException`). Unity 메인 스레드에서 await 하면 결과도 메인 스레드로 돌아온다.
- SLM 대사를 문장 단위로 잘라 띄웠으면 `Note` 가 "SLM (긴 대사를 문장 단위로 잘라 씀 (52자 → 18자))" 처럼 적힌다.
- **같은 대사를 막는다.** 도깨비마다 띄운 대사(기본 대사 포함) `RecentLineCount`(5)개를 기억해 요청의 `RecentLines` 에 넣는다. 출력 검사기가 그와 같은 대사를 거르고(`Repeated`), 규칙 기반 생성기도 그와 다른 기본 대사를 고른다. 기억은 앱이 켜져 있는 동안만 남는다 — 다음 실행에도 이어 가려면 `RecentLinesOf(relicId)` 를 저장해 두었다가 요청의 `RecentLines` 에 넣는다(넣어 둔 것은 그대로 두고 뒤에 붙인다).

**시스템 프롬프트 미리 읽기** (`PrepareAsync(relicId)`)

llama.cpp 는 프롬프트 앞부분이 글자 하나까지 같으면 이미 읽은 것을 다시 쓴다(실기기 시험에서 같은 도깨비가 이어진 장면의 응답이 절반으로 줄었다). 시스템 메시지를 도깨비마다 고정해 두었으므로, 탭해 확대할 때 미리 읽혀 두면 이어지는 인사·선택지 반응은 사용자 메시지만 읽는다.

- 탭해 확대할 때 부르고 기다리지 않는다. 예외를 던지지 않으며, 실패해도 다음 요청이 처음부터 읽을 뿐이다.
- 같은 도깨비의 요청은 미리 읽기가 끝나기를 기다렸다가 이어 읽는다(모델은 한 번에 하나씩). 그 기다림도 `SlmTimeout` 에 들어간다.
- 다른 도깨비의 요청·`PrepareAsync`, `Cancel(그 도깨비)`, `CancelAll()` 이면 멈춘다.
- 뒤에서 만들던 미리 만들기·다시 만들기를 멈추고(같은 도깨비의 것이면 멈추지 않고 미리 읽기를 그 생성에 맡긴다), 끝난 뒤 `PrefetchIdleDelay`(3초) 동안 새로 만들지 않는다 — 그 생성 뒤에 줄을 서거나, 그 생성이 다른 도깨비의 프롬프트로 모델의 기억을 바꿔 놓지 않게.
- SLM 을 끈 기기, 모델이 준비되지 않음, 페르소나 없는 도깨비면 아무것도 하지 않는다. 마지막으로 읽힌 시스템 메시지가 같으면 LLMUnity 백엔드는 바로 끝낸다.

**시스템 프롬프트 상태 저장** (`LlmUnityOptions.SaveSystemState`, 기본 켬 — 2026-11-14)

`PrepareAsync` 가 시스템 메시지를 읽고 나면 모델의 기억(llama.cpp KV 캐시)을 파일로 저장하고, 다음에 같은 시스템 메시지를 미리 읽을 때는 읽는 대신 파일에서 되살린다. 앱을 다시 켜거나 도깨비를 바꿀 때 시스템 메시지(약 650토큰)를 다시 읽지 않는다.

- 이름은 `LlmUnityModelBackend.StateKey(system)` = `npc-kv-` + (모델 파일 · 컨텍스트 크기 · `StateVersion` · 시스템 메시지)의 FNV-1a 해시. 시스템 메시지가 한 글자라도 다르면 다른 파일이다. Unity 쪽(`LlmUnityRuntime.Session`)은 이름에 앱 버전도 붙여, 앱이 업데이트되면 옛 기억을 쓰지 않는다.
- 세션이 `ILlmUnityStateStore`(`SaveStateAsync`/`LoadStateAsync`)를 구현하면 쓰고, 구현하지 않거나 저장·복원이 실패하면(파일 없음·깨짐·예외) 그냥 읽는다. 게임 동작은 달라지지 않고 느려질 뿐이다.
- 저장은 미리 읽기 때만 한다(생성 요청 뒤에는 사용자 메시지와 대사가 섞이므로 저장하지 않는다). `LastPrepareRestored`·`LastCallRestored`·`StateLoads`·`StateSaves` 로 되살렸는지 볼 수 있다.
- **되살리기는 생성 앞에서도 한다 (2026-11-25):** 모델이 다른 도깨비를 기억하는 채로 생성이 오면(미리 읽기 없이 온 요청, 다른 도깨비로 넘어간 미리 만들기) 그 시스템 메시지의 기억 파일이 있으면 먼저 되살린 뒤 사용자 메시지만 읽는다. 바로 앞에 같은 시스템 메시지를 읽었으면 되살리지 않는다.
- **왜 슬롯을 늘리지 않고 파일인가:** 모델의 기억 칸(llama.cpp 슬롯)은 하나라 마지막에 읽은 도깨비만 남아, A→B→A 로만 바뀌어도 A 를 처음부터 다시 읽었다(기기에서 15~20초). Kanana 2.1B 는 토큰당 KV 가 약 128KB(32층 × KV 헤드 8 × 128 × K·V × 2바이트)라 슬롯 하나를 더 두면 문맥 2048토큰에 약 256MB 가 든다 — 앱이 이미 1.7~2.1GB 를 쓰는 폰에 부담이다. 파일은 메모리를 더 쓰지 않고, 도깨비마다 (시스템 메시지 토큰 수 × 128KB, 수십 MB) 를 저장 공간에 쓴다.
- **LLMUnity 3.0.3 에서 켜져 있다 (2026-11-25):** 바깥 `LLMAgent` 에는 `Save`·`Load` 가 없지만 안쪽 LlamaLib 에이전트(`agent.llmAgent`)의 `SaveSlot(경로)`·`LoadSlot(경로)` 가 그 에이전트의 슬롯으로 llama.cpp 의 슬롯 저장·복원을 부른다(LlamaLib 은 경로를 그대로 쓰고 실패하면 예외를 던진다). `Unity/LlmUnityRuntime.cs` 가 이것을 작업 스레드에서 부른다(네이티브 호출이 끝날 때까지 막아 화면이 멈추지 않게). 예전의 `JAMKKAEBI_KVSTATE` 심볼은 없앴다.
  - 파일은 `persistentDataPath/npc_kv/npc-kv-…-<앱 버전>.bin`. 임시 파일(`.tmp`)에 쓴 뒤 옮겨, 쓰는 도중에 앱이 꺼져도 반쪽 파일이 남지 않는다. 되살리지 못한 파일(깨짐·모델이 다름)은 지우고 다음 미리 읽기가 새로 저장한다. 오래 안 쓴 파일부터 지워 12개만 둔다(도깨비 아홉 + 프롬프트가 바뀐 직후의 옛 파일).
  - 기기 시험 화면의 `saveSystemState` 로 끄고 켜 비교한다. CSV 의 `기억` 열에 장면마다 `미리읽기 되살림`·`미리읽기 읽고 저장`·`미리읽기 읽음`·`이미 읽힘`·`미리읽기 실패`·`미리읽기 취소`·`요청 전 되살림` 이 적히고(`이미 읽힘` 은 미리 읽기가 끝까지 마쳤는데 기록이 그대로인 것만이다), 요약에 되살림·읽음 건수와 중앙값이 나온다.
  - **실기기에서 아직 돌려 보지 않았다.** 되살린 뒤의 첫 응답이 읽은 뒤와 비슷하게 빨라야 llama.cpp 가 되살린 기억을 앞부분으로 다시 쓰는 것이다. 되살림이 빨라도 첫 응답이 20초 넘게 늘면 되살린 기억을 쓰지 못하는 것이니 `saveSystemState` 를 끈다.
  - 모델이나 llama.cpp 를 바꿨으면 `StateVersion` 을 올려 옛 기억을 버린다.
- 실기기에서 확인: 앱을 한 번 실행한 뒤 다시 켜서 같은 도깨비를 탭했을 때 `LastPrepareRestored` 가 true 이고 미리 읽기 시간이 크게 줄어야 한다.

## SLM 생성기와 출력 검사

요청 관리자 안에서 쓰인다. 직접 부를 일은 시험할 때뿐이다.

**출력 검사** (`NpcOutputValidator`, 이 순서로 보고 처음 걸린 것을 돌려준다)

| 검사 | 걸리는 예 | 결과 |
|---|---|---|
| JSON | 대사만 씀, 쉼표 빠짐, 문자열 밖에서 끊김. 앞뒤 잡글·`<think>`·코드 블록은 걷어 내고 읽는다 | `NotJson` |
| 후보 포함: 행동 | 후보에 없는 행동, 행동 칸에 "안부 묻기" | `UnknownAction` |
| 후보 포함: 대상 | 후보에 없는 대상, `player(주인)`, **다른 행동의** 대상 | `TargetMismatch` |
| (말투 다듬기) | 검사가 아니라 고치는 단계다. 흔한 어미를 그 도깨비 말투로 바꾼다: 반말 "고마워요"→"고마워", 하오체 "모시겠습니다"→"모시겠소", 하게체 "감사합니다"→"감사하네" (페르소나를 받은 검사기만, `NormalizeSpeech` 로 끔) | — |
| (높임 빼기) | 반말 도깨비의 `-시-` 높임을 뺀다. `으셨`은 앞 글자 모음에 따라 `았`/`었`(쏟으셨→쏟았, 먹으셨→먹었), `만드셨`은 `만들었`, `드셨`(먹다)은 앞이 한글이 아닐 때만 `먹었` — 전에는 "쏟었군"·"만먹었는지"가 됐다 | — |
| (끝의 의성어 떼기) | 대사 끝의 `히힛!`·`어흠.`·`호호` 같은 말을 뗀다 ("고마워! 히힛!"→"고마워!"). 앞에 오는 의성어나 의성어뿐인 대사는 그대로 | — |
| (자기 것 고치기) | 검사가 아니라 고치는 단계다. 자기 것(`ownThings`: 자개·옻칠·몸…)을 '네'라고 부르면 '내'로 고친다: "네 자개는"→"내 자개는", "너의 옻칠"→"나의 옻칠". 상대의 것("네 덕분에")은 그대로 — 밤바다가 자기 자개를 "네 자개"라고 했다. 자기 것 낱말이 거기서 끝날 때(뒤가 조사·부호·끝)만 고친다 — 한 글자 것('배'·'귀')이 "네 배려"·"그 귀여운"의 첫 글자에 걸려 뜻을 뒤집지 않게 (2026-12-01, `OwnThingEnd`). 조사는 '부터·까지·마저·조차·에게·이나…'와 뒤에 '도·은·는·만·요'가 겹친 꼴("자개까지도")까지 보고, 붙여 쓴 겹낱말("자개빛")은 고치지 않는다. 다른 뜻이 흔한 것(개굴이 '다리' — 건너는 다리·상대의 다리, `HomonymThings`)은 '네'·'그·이·저'·맨 이름 어느 꼴로도 고치지 않는다 | — |
| 대사 있음 | 빈 대사, 따옴표뿐인 대사 | `EmptyLine` |
| 줄바꿈 | `\n` · `\r` (이스케이프든 날것이든) | `Newline` |
| 대사 길이 | 기본 40자, 손님 관람 25자 (`MaxChars` 로 바꿈). 넘치면 **앞 문장만 남기고**, 첫 문장부터 넘칠 때만 걸린다 | `TooLong` |
| 금칙어 | 띄울 대사(자른 뒤)가 공통 금칙어(`forbidden.json`)에 걸림. 상황 설명문("주인이 너를 탭했다", "화면이 너에게 가까이 다가왔다")·몸짓 설명(`(웃으며)`, `*끄덕*`)·자기소개도 여기서 거른다(`narration`·`self_intro` 묶음) | `Forbidden` |
| 외국어 | 영문·가나·한자가 섞임 (영어, 행동 ID `greet` 를 그대로 적음) | `Foreign` |
| 기록 | 손님: 방문 횟수와 어긋남(단골에게 "처음", 첫 방문에 "오랜만"). **주인**: 대화 기억도 마지막 관리 사실(`last_care_days_ago`)도 없는데 "오랜만"·"또 왔"·"다시 만나" (실기기: 말발굽 탭 인사에서 "오랜만이야"). 상황 문장에 그 낱말이 있으면 근거가 있어 통과 | `WrongHistory` |
| 시간대 | 지금 시간대와 어긋난 말(낮인데 "좋은 밤"), 자료에 시간대가 없는데 "오늘 밤". '낮잠'·'밤새'·'밤바다'는 시간대 낱말이 아니다 | `WrongTime` |
| 호칭 | 친밀한데(3단계 이상 — 주인은 관리 12번, 손님은 30일 방문 12번 이상) 문장 안에서 '발굴자', 친밀하지 않은데 문장 안에서 닉네임. 플레이어를 **부르는 말**(뒤에 쉼표·느낌표·물음표가 오는 '친구야,'·'손님,'·틀린 쪽 호칭)은 거르지 않고 맞는 쪽 하나로 바꾼다(`NpcLineChecks.UnifyPlayerCall` — 거르면 다시 만드는 1.5~2초가 든다) | `WrongAddress` |
| 주체 | 자기 것(`ownThings`: 자개·옻칠…)을 '내 ~' 없이 남의 솜씨를 구경하듯 말함 — 자기 것이 주어이고 같은 문장에 솜씨 낱말(공들·정성껏·빚어·새겨·칠한…)과 구경하는 끝맺음(~거네·~거구나)이 함께 있을 때 ("오, 자개가 정말 공들여 만든 거네 덕분에 빛나네.", 2026-11-16 시험 S14). '내'·'나의'·'우리'가 앞에 있거나 '몸'·'모습'이면 통과 (`NpcLineChecks.SubjectContradiction`) | `WrongSubject` |
| 오타 | `쏟었군`(모음 어긋남: ㅏ·ㅗ 뒤 `었`, 그 밖 뒤 `았`), `할께`·`할꺼`, 자음·모음만 남은 글(`ㅋㅋ`), 겹조사(`을를`), 자주 틀리는 철자(`됬`·`몇일`·`어떻해`·`웬지`·`금새`·`오랫만`·`바램`·`왠만`), `만먹` (`NpcLineChecks.Typo`) | `Typo` |
| 끝맺음 | 이어 주는 말(`~서`·`~며`·`~니까`·`~면`…)이나 조사(`~은`·`~는`·`~을`·`~를`·`~의`)로 끝난 문장 ("꼬리까지 깨끗하게 관리해 줘서"). 인용(`~다고`)·"여기서"·"어서"는 끝난 것으로 봄. 끝의 의성어(`히힛!`·`어흠.`)는 말투 다듬기가 먼저 떼므로, 그 앞이 끊긴 말이면 걸린다 | `Incomplete` |
| 설명문 옮기기 | 페르소나 설명 칸(성격·상대를 대할 때·관리를 받으면·가치관·감정 표현·말투)과 8글자 넘게 같은 구절 ("가까운 동료를 대하듯…") | `PersonaCopy` |
| 상황 옮기기 | 상황 문장과 10글자(`SituationCopyMin`) 넘게 같은 구절이 이어짐 — 금칙어로 못 잡는 설명문도 거른다 | `SituationCopy` |
| 자기 이름 | "반갑게요, 향산이" — 이름 **전체**가 겹칠 때만 (띄어 써도·조사가 붙어도). 이름의 일부만 겹치는 말('묘작도'·'향산 냄새')은 걸지 않는다 (2026-11-30, 예전에는 어간 '향산'·'묘작'만 있어도 걸었다). 말투 다듬기가 지우는 자기 이름도 같은 기준이다 — 이름 전체(+ 조사, "향산이가")와 부르는 꼴("향산아,"·"묘작아")만 지우고, '묘작도'(예전에는 '묘작'+'도'로 읽어 지웠다)·'향산'은 그대로 둔다. 페르소나를 받은 검사기만 | `SelfName` |
| 자기를 남처럼 | "안녕, 도깨비가 기다렸어!"·"잠깨비가 반가워" — 자기를 '나' 대신 '도깨비·정령·잠깨비'라고 부름. '다른 도깨비'·'도깨비들'(남 얘기)은 걸지 않는다 (2026-12-04, `NpcLineChecks.SelfAsOther`) | `SelfName` |
| 감탄사가 말끝에 | "꼼꼼히 해줘서 정말 어머!" — 말 뒤에 어머·어머나·후훗·끼끼·우와·아이고가 붙어 문장이 끝나지 않음 (2026-12-04, `NpcLineChecks.LateInterjection`) | `Incomplete` |
| 유물을 남처럼 | "이렇게 마패를 찾아줘서 반가워"·"향로가 한결 예뻐졌어" — 자기가 깃든 유물(`origin` 의 끝 낱말과 그 뒷부분, 자기 것과 겹치는 낱말 빼고)에 조사가 붙고 앞에 '내'·'나의'가 없음. 자기가 되는 말("나전칠기가 될")·실화는 둔다 (2026-12-04, `NpcLineChecks.RelicAsOther`) | `SelfName` |
| 어미 | 그 도깨비의 `endingHint` 를 어긴 문장·마디. 반말 도깨비의 "관리해 줘서 고마워요!", 하게체의 "좋은 하루 보내요, 천천히 구경하게" (페르소나를 받은 검사기만) | `SpeechMismatch` |
| 반복 | 그 도깨비의 최근 대사(`request.RecentLines`)와 같은 대사 | `Repeated` |

- 대사 앞뒤의 공백과 따옴표는 걷어 내고 검사한다(`run.py` 의 대사 정리와 같다).
- **관리 감사는 두 문장까지 남긴다 (2026-12-09, `NpcLineChecks.KeepThanksSentences`, `run.py` 의 `keep_thanks_sentences`).** 관리 감사(`thank_calm`·`thank_joyful`)는 문법이 두 문장까지 쓰게 하고 토큰 한도도 두 문장 몫(80)인데, 한 문장 줄이기가 고마움 문장만 남겨 모델이 이미 쓴 둘째 문장을 버렸다(2026-12-08 시험 S08 "몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!" → "관리해 줘서 고마워, 진짜!"). 고르는 차례는 ① 이웃한 두 문장(끝 부호로 끝난 것)이 길이 제한 안이면 둘 다 — 고마움이 든 짝 먼저. 두 문장 가운데 하나라도 끝맺지 못했으면("몸이 가벼워져서." — `IncompleteEnding`) 짝으로 두지 않는다(CodeRabbit 리뷰: 출력 검사는 남긴 대사의 마지막 문장만 보아 앞 문장의 끊긴 말이 통과했다) ② 예전 한 문장 ③ 혼자 설 수 있는 다른 문장. 그 차례에서 **출력 검사의 나머지(내용 검사·인사말뿐·첫 낱말뿐·대사 안 반복·최근 대사 반복)를 통과하는 첫 것**을 고르고, 없으면 예전 한 문장 그대로다 — 그래서 다시 만드는 횟수는 늘지 않고, 고마움 문장이 최근 대사와 같아 다시 만들던 것을 모델이 쓴 다른 문장으로 살린다. 인사·부탁 같은 한 문장 행동은 예전대로 한 문장이다(그 둘째 문장은 지어낸 사정이 많다).
- **'오랜만에' 자리의 말을 돌린다 (2026-12-09).** 꾸밈말 '오랜만에'를 늘 '이렇게'로 바꿔 넣어 "이렇게 와 줘서 고마워"가 상황마다 모였다. 바꿔 넣은 대사가 최근 대사와 같으면 '오늘'·'지금'으로 바꿔 다시 본다(`NpcLineChecks.ThisWayWords`, 기록 없는 장면의 인사말 `NoRecordGreetings` 와 같은 번호). 이제 기록 없는 장면뿐 아니라 방문 기록이 있는 장면(`visit_days`)도 본다. 이미 대사에 있는 말과 '또·다시' 바로 뒤('또 오늘')는 피한다.
- **프롬프트 규칙만으로는 작은 모델이 자기 이름·어미·반복을 지키지 않아서 검사로 강제한다** (2026-11-11 시험: 이전 프롬프트의 대사를 이 검사로 다시 매기면 첫 시도 통과가 Kanana 50%, Mi:dm 27%, EXAONE 60%. 걸린 이유는 어미가 가장 많았다). 판정은 `NpcLineChecks` 에 있고 `run.py` 와 같다.
  - **말투 다듬기**(`NpcLineChecks.NormalizeSpeech`, `run.py` 의 `normalize_speech` 와 같다): 2026-11-11 20:02 시험(Kanana)에서 거른 이유 63건 중 48건이 어미였고, 말투 규칙·다짐을 바꿔 가며 다섯 번 돌려도 말발굽(하오체)은 한 번도, 향산이(하게체)는 12번 중 0~2번만 첫 시도에 어미를 지켰다. 뜻은 맞는데 끝만 틀린 대사가 대부분이라 검사 전에 낱말 끝만 고친다. 해요체는 고치지 않고, 고치지 못한 어미만 아래 어미 검사가 거른다. 고쳤으면 `OutputCheck.LineBeforeSpeechFix` 에 고치기 전 대사가 남고 결과 `Note` 에 "대사를 다듬어 바로 씀 ('고치기 전' → '최종 대사')"(`OutputCheck.SpeechFixNote`)이 붙는다 — 거른 것이 아니라 다듬어서 다시 만들지 않고 쓴 것이다. 반말 도깨비의 "주인아,"도 "주인님,"으로 고친다.
  - 어미: `pattern` 은 문장마다 이렇게 끝나야 하고, `notPattern` 은 쉼표로 나뉜 마디까지 이렇게 끝나면 안 된다. 감탄만 있는 짧은 문장·마디("어흠.", "히힛!")와 끝에 붙은 부르는 말("…하시오, 주인님.")은 빼고 본다. 하오체·하게체·해요체·반말의 규칙은 `personas.json` 의 `endingHint`. 기본 대사도 이 어미를 지킨다(Verify 가 본다).
  - 같은 대사: 띄어쓰기·문장 부호를 빼고 ① 똑같거나 ② 이웃한 두 글자 묶음이 90% 이상 겹치거나 ③ 두 대사가 함께 가진 가장 긴 구절(5글자 이상)이 더 긴 대사의 90% 이상이거나 ④ 앞 10글자가 90% 이상 겹치면 같다고 본다 (2026-11-13: 80% → 90%). 비교하는 최근 대사는 시나리오(같은 도깨비의 같은 선택지)마다 5개다 (2026-11-26 에 10 → 5). "이틀 전에 닦아 주셔서 정말 고마워요"와 "안부를 물어주셔서 정말 고마워요"처럼 짧은 구절만 같은 것은 다르게 본다.
- **그 자리 생성은 다시 만들지 않는다 (2026-12-09).** `MaxAttempts` 기본 1 — 출력 검사에 걸리면 곧바로 `Failed(InvalidOutput)` 이고 요청 관리자가 까먹은 말(정화 부탁 장면은 기본 대사)을 띄운다. 기기에서는 다시 만들면 기다림이 두 배라서다. 미리 만들기(`ReactionRequest.Background`)는 `BackgroundMaxAttempts`(기본 2)번까지 곁들일 거리를 다음 것으로 바꿔(`request.Variation + 1`) 다시 만든다. `MaxAttempts` 를 2 이상으로 두면 그 자리 생성도 예전처럼 다시 만든다. 걸린 이유는 성공이면 `Note`, 실패면 `FailDetail` 에 "앞 시도 1번 거름: …" 으로 남는다. 다시 만드는 시간도 `SlmTimeout` 안에 들어가서, 넘으면 기본 대사다.
- **길면 문장 단위로 자른다.** 작은 모델은 두세 문장을 쓰다 길이를 넘기는 일이 많아, 다 버리지 않고 제한 안에 드는 앞 문장들만 남긴다. 문장 끝은 `.` `!` `?` `~` 뒤에 공백이나 글 끝이 올 때다(닫는 따옴표는 넘긴다). `…` · `...` 는 말줄임이라 끝이 아니다.
- **토큰 한도에서 끊긴 출력도 살린다.** `MaxTokens`(40)에 걸려 대사 문자열 안에서 끊겼으면 문자열과 객체를 닫아 읽고, 끝나지 않은 마지막 조각을 버린다. 끝난 문장이 없으면 `TooLong`.
- 잘라 냈으면 `OutputCheck.Line` 은 자른 대사, `FullLine` 은 원래 대사이고, 결과의 `Note` 에 "긴 대사를 문장 단위로 잘라 씀 (52자 → 18자)" 처럼 남는다.
- 길이 제한과 자르는 규칙은 `run.py` 의 길이OK 판정(`fit_sentences`)과 같다. 프롬프트에 적는 길이(30·20자)보다 조금 넉넉하다.
- 걸리면 `FailDetail` 에 무엇이 걸렸는지 적힌다("TooLong: 첫 문장부터 제한을 넘는다 (53자, 제한 40자)").

**SLM 생성기의 실패 결과**

| FailReason | 언제 | 모델을 부르나 |
|---|---|---|
| `NotReady` | `LoadAsync` 전, `Unload` 뒤 | 아니오 |
| `Unsupported` | 페르소나가 아직 없는 도깨비(1, 3, 4, 7번), 이야기 듣기(정해진 대사) | 아니오 |
| `NoCandidate` | 후보가 없음 | 아니오 |
| `Cancelled` | 요청 전에 이미 취소됐거나, 생성 도중 취소(시간 초과)됨. 늦게 온 결과도 버린다 | 도중이면 예 |
| `InvalidOutput` | 출력 검사에 걸림 | 예 |
| `Error` | 런타임 예외. `FailDetail` 에 메시지 | 예 |

## 에디터에서 실제 모델로 돌리기 (LM Studio 백엔드)

PC에서 LM Studio 서버를 켜 두고(Developer 탭, 포트 1234) 백엔드만 바꿔 끼우면, 에디터에서 진짜 모델(기본 Kanana)로 대사가 나온다.

```csharp
INpcModelBackend backend = new LmStudioModelBackend(new LmStudioOptions
{
    BaseUrl = "http://127.0.0.1:1234",    // localhost 는 Windows 에서 요청마다 약 2초 늦다 (아래 표)
    Model = "kanana-1.5-2.1b-instruct-2505"   // LM Studio 모델 목록의 이름 그대로
    // UseJsonSchema 는 기본 false — Kanana 는 JSON 스키마를 보내면 HTTP 400 이다
});
// 형식 제약이 없으니 프롬프트에 형식 설명을 싣는다. 빠뜨리면 SlmReactionGenerator 가 ArgumentException 으로 거절한다
var assembler = new PromptAssembler(personas, actions, new PromptOptions { DescribeFormat = true });
var slm = new SlmReactionGenerator(backend, assembler, validator);
var manager = new NpcRequestManager(slm, rule) { SlmTimeout = TimeSpan.FromSeconds(30) };  // PC가 느리면 넉넉히
await slm.LoadAsync(ct);   // 모델이 목록에 있는지 확인하고, 짧게 한 번 불러 메모리에 올린다
```

| 설정 | 기본값 | 뜻 |
|---|---|---|
| `BaseUrl` | `http://127.0.0.1:1234` | LM Studio 서버 주소. 같은 PC 면 `localhost` 대신 127.0.0.1 — Windows 에서 localhost 는 IPv6(::1)부터 붙어 보고, IPv4 에서만 듣는 LM Studio 에 거절당하면 약 2초 뒤에야 넘어가서 요청마다 2초가 더해진다 |
| `Model` | `kanana-1.5-2.1b-instruct-2505` | 모델 이름. 없으면 `LoadAsync` 가 있는 모델 이름을 알려 주며 실패한다 |
| `BackgroundTemperature` | 0.9 | 미리 만들기(`NpcPrompt.Background`)의 온도 (2026-12-09). 그 자리 생성은 `Temperature` 그대로 |
| `MinP` · `BackgroundMinP` | 없음 · 없음 | 정하면 그 자리 생성·미리 만들기에 `min_p` 로 보낸다. LM Studio 의 OpenAI 호환 엔드포인트가 요청의 `min_p` 를 받는지 문서로 확인하지 못해 기본으로는 보내지 않는다(모델 설정의 min_p, 기본 0.05 를 따른다) |
| `Temperature` · `MaxTokens` | 0.7 · 40 | 프롬프트 시험(run.py)과 같다. 40토큰 = JSON 뼈대 약 5(`{"line": "`) + 대사 약 30 (2026-11-13: 64 → 40. 응답 시간은 쓰는 토큰 수에 비례한다). 넘치면 끝난 문장까지만 쓴다. 실제 한도: LM Studio = max(설정값, 프롬프트 한도), LLMUnity = GBNF 면 max(설정값, 프롬프트 한도) 아니면 설정값. 프롬프트 한도(`NpcPrompt.MaxTokens`)는 이름 짓기 반응 80(늘), 두 문장 대사(관리 감사·지난 대화) 80(`SentenceGrammar` 를 켰을 때), 그 밖 0 (2026-11-26 · 이름 짓기와 LM Studio 2026-12-10) |
| `DisableThinking` | true | 생각 모드 끄기(`reasoning_effort: none`). 켜면 Gemma 4가 대사를 비워 돌려준다 |
| `UseJsonSchema` | false | `prompt.JsonSchema` 를 형식 제약(`response_format`)으로 넘긴다. 기본 모델 Kanana 1.5 2.1B 는 켜면 LM Studio 가 HTTP 400("does not match the expected peg-native format")을 돌려줘서 기본으로 끈다(2026-12-09, 그전 true). 끄면 조립기를 `PromptOptions { DescribeFormat = true }` 로 만든다 — 형식 제약도 형식 설명도 없으면 `SlmReactionGenerator` 가 만들 때 `ArgumentException` 으로 거절한다(모든 요청이 조용히 기본 대사로 바뀌지 않게). JSON 스키마를 받는 모델(Gemma 등)이면 켜고 `DescribeFormat` 은 끈다 |
| `SystemInUser` | false | 시스템 메시지를 사용자 메시지 앞에 붙여 한 메시지로 보낸다. LM Studio 의 채팅 틀이 시스템 메시지를 빼먹는 모델(EXAONE 4.0 1.2B)에 켠다. 프롬프트 시험(run.py)은 `--system-in-user auto` 로 입력 토큰 수를 보고 알아서 정한다 |
| `WarmUp` | true | `LoadAsync` 에서 모델을 미리 올린다. 안 하면 첫 요청이 모델 로드 때문에 시간 초과된다 |
| `Seed` | 없음 | 정하면 결과가 재현된다 |
| `HttpTimeout` | 120초 | HTTP 한 번의 한도. 게임의 시간 초과는 요청 관리자의 `SlmTimeout` 이 정한다 |

- 한 번에 하나씩 보낸다(기기 안의 모델처럼). `Unload` 하면 진행 중인 요청을 취소한다. LM Studio의 모델 자체는 내리지 않는다.
- 연결이 안 되거나, 모델이 없거나, HTTP 오류이거나, 생각만 하고 대사가 비면 이유를 담은 예외를 던진다. 요청 관리자는 이것을 기본 대사로 대신한다.
- `LastCall` 에 마지막 호출의 응답 시간과 입력·출력·생각 토큰 수가 남는다. `PrepareAsync`(시스템 메시지 + "준비" 로 1토큰)의 것은 `LastPrepare` 에 따로 남는다.
- **폰에서 써 보기:** LM Studio에서 로컬 네트워크 공개(Serve on Local Network)를 켜고 `BaseUrl` 을 PC의 내부 IP로 바꾼다. 안드로이드는 HTTP(암호화 없음) 연결을 막으므로 개발 빌드에서만 허용한다.
- **출시 빌드에는 넣지 않는다.** 만드는 곳을 `#if UNITY_EDITOR || DEVELOPMENT_BUILD` 로 감싸고, 출시 빌드는 기기 안 런타임의 백엔드를 쓴다.

## 폰에서 모델 돌리기 (LLMUnity 백엔드)

```csharp
// Unity 메인 스레드에서 만든다 (LLMUnity 호출을 이 스레드로 넘기려고 기억해 둔다)
var backend = new LlmUnityModelBackend(new LlmUnityRuntime(gameObject), new LlmUnityOptions
{
    Model = "gemma-4-E2B-it-Q4_K_M.gguf",   // LLM 모델 관리자에 등록한 GGUF 이름
    NumGpuLayers = Application.platform == RuntimePlatform.IPhonePlayer ? 99 : 0,
    DownloadProgress = p => ShowDownload(p)  // 첫 실행 때 모델 내려받기 진행률
});
var slm = new SlmReactionGenerator(backend, assembler, validator);
await slm.LoadAsync(ct);   // 전시관에 들어갈 때. 실패하면 예외 → 요청 관리자가 기본 대사로 처리
// …
slm.Unload();              // 정화 미니게임에 들어갈 때 (메모리를 돌려준다)
```

| 메서드 | 하는 일 |
|---|---|
| `IsLoaded` | 모델이 올라와 있고 멈추지 않았는지 (`IsStalled` 면 false) |
| `IsStalled` | 취소한 생성이 `CancelHold`(5분)가 지나도 끝나지 않아 모델을 쓰지 않는 중인지. 그동안 생성·미리 읽기는 모델에 보내지 않고 바로 실패한다(요청 관리자는 `StalledNote` 로 기본 대사, 미리 만들기는 1초마다만 다시 본다 — 모델이 아직 안 올라왔을 때는 0.25초, 요청이 끝나기를 기다릴 때는 0.025초마다). `LoadAsync` 는 `InvalidOperationException` 을 던진다(새로 올리지 않는다 — 다시 쓰려면 `Unload` 뒤 `LoadAsync`). 그 생성이 뒤늦게 끝나면 다시 쓴다. `SlmReactionGenerator.IsStalled` · `NpcRequestManager.SlmStalled` 로도 본다(`INpcModelHealth`). 판단과 메모를 함께 정할 때는 `Status`(`NpcModelStatus`: NotLoaded·Ready·Stalled, 생성기는 `ModelStatus`)를 한 번 읽는다 — IsLoaded·IsStalled 를 따로 읽으면 그 사이에 바뀔 수 있다. 요청 관리자는 SLM 을 쓸 요청에서만(정해진 대사·대사 없음·SLM 꺼짐 다음에) 상태를 읽고, 읽다 예외가 나면 준비되지 않은 것으로 본다(요청은 기본 대사, 미리 읽기는 그냥 끝남) |
| `LoadAsync` | (첫 실행이면 내려받고) LLM + LLMAgent 를 만들어 모델을 올린 뒤, 짧게 한 번 생성해 데운다. 실패하면 이유를 담은 예외를 던지고 IsLoaded 는 false. 올리는 도중 Unload 하면 올린 모델을 바로 내린다 |
| `Unload` | **바로 돌아온다.** 새 요청을 막고(`IsLoaded` false) 진행 중인 요청은 취소로 돌려준다. LLM 오브젝트를 지워 메모리를 돌려주는 것은 **모델 안에서 돌던 생성이 끝난 뒤**다 — LlamaLib 2.0.5 는 생성이 진행 중일 때 지우면 메인 스레드에서 지금 읽던 프롬프트 묶음이 끝날 때까지 기다리고(PC 9초), 지운 뒤 그 생성의 스레드가 지운 모델을 건드려 앱이 죽기도 한다(2026-11-21 PC 재현). 생성은 남은 프롬프트를 마저 읽고, 첫 글자에서 미뤄 둔 취소를 받아 곧 끝난다(프롬프트를 읽는 중에는 멈추라고 하지 않는다 — 슬롯이 묶인다). 그동안 모델 메모리는 남아 있다. 다시 쓰려면 LoadAsync — 앞 모델이 **실제로** 지워지기를 기다렸다가(최대 `CancelHold`, 넘으면 예외) 올린다. Unity 의 `Object.Destroy` 는 프레임 끝에 지우므로 `ILlmUnitySession.DestroyAsync` 는 오브젝트가 사라질 때까지 기다린 뒤 끝난다 — 아니면 같은 프레임에 새 모델이 올라가 잠깐 둘이 메모리에 있게 된다. 올리는 도중 Unload·데우기 실패로 내린 모델도 같다. 지우기가 실패하면(지웠는지 모름) 앞 모델이 남아 있을 수 있어 LoadAsync 는 그 뒤로 계속 예외를 던진다(앱을 다시 켠다). 메인 스레드가 꺼내기 전에 Unload 되거나 요청이 취소된 생성·기억 저장·복원은 모델에 보내지 않는다 (시작하면 취소가 첫 글자 뒤에야 닿아 그 프롬프트를 다 읽는 동안 모델을 붙잡는다). `DestroyAsync` 는 오브젝트가 10초 안에 안 지워지면 실패로 알린다. 기억 저장·복원도 취소되면 기다리지 않고(줄은 그 일이 끝날 때까지 붙잡는다) 돌려준다 |
| `CompleteAsync` | 대화 기록 없이 한 번 생성해 모델이 낸 글을 그대로 돌려준다. 시스템·사용자 메시지, 형식 제약(기본 GBNF), 온도 0.7·min_p 0.05 (미리 만들기는 0.9·0.1, 아래), 40토큰. 한 번에 하나씩, 취소되면 `CancelGrace`(2초) 안에 안 끝나도 기다리지 않는다. 모델에 멈추라고(`CancelRequests`) 하는 것은 **첫 글자가 나온 뒤에만** 한다 — LlamaLib 2.0.5 는 프롬프트를 읽는 동안 멈추라고 하면 슬롯이 영구히 묶여 그 호출과 이후의 모든 호출이 돌아오지 않는다(2026-11-20 PC 재현). 읽는 중의 취소는 미뤘다가 첫 글자가 나오면 보낸다. 그 생성이 실제로 끝날 때까지(최대 `CancelHold` 5분, 또는 Unload) 다음 요청을 모델에 보내지 않는다 — 줄에 선 요청은 취소하지 못해, 보내면 쌓인다. `CancelHold` 가 지나도 안 끝나면 `IsStalled` |
| `PrepareAsync` | 시스템 메시지 + "준비" 로 1토큰만 생성해(형식 제약 없이) llama.cpp 가 시스템 메시지를 기억하게 한다. 마지막으로 끝까지 읽힌 시스템 메시지가 같으면 바로 끝난다. 생성이 취소된 뒤에는 다시 읽는다 |

- LLMUnity 를 부르는 곳(`Unity/LlmUnityRuntime.cs`)은 v3.0.3 문서의 API 로 썼다. 버전이 바뀌어 컴파일이 안 되면 그 파일만 고친다.
- **미리 만들기만 더 다양하게 뽑는다 (2026-12-09).** `ILlmUnitySession.ChatOnceAsync` 가 `background`(`NpcPrompt.Background`)를 받아 `LlmUnityOptions.TemperatureFor`·`MinPFor` 로 온도·min_p 를 고른다: 그 자리 생성 `Temperature` 0.7·`MinP` 0.05(LLMUnity `LLMClient.minP` 기본과 같아 예전 그대로), 미리 만들기 `BackgroundTemperature` 0.9·`BackgroundMinP` 0.1. 2026-12-08 시험의 보관 파일에서 관리 대사 67개 중 66개가 한 문장, 53개가 '고마'가 든 같은 꼴이었다. 미리 만든 대사는 출력 검사와 보관함의 뼈대 검사를 지나야 쌓이고 걸려도 플레이어가 기다리지 않아 온도를 올리고, 늘어나는 낮은 확률의 낱말(어색한 말)은 min_p 를 올려 자른다. 그 자리 생성은 다시 만들기가 늘지 않게 그대로 둔다. LLMUnity 는 생성마다 샘플링 값을 모두 보내므로(`SetCompletionParameters`) 생성마다 바꿔도 앞서 읽은 프롬프트 기억(KV)은 그대로 쓴다. `ILlmUnitySession` 을 직접 구현했다면 `background` 인자를 더해야 한다.
- `LastCall` 에 첫 응답 시간(첫 글자까지)과 전체 생성 시간이 남는다. `LastPrepare` 에는 미리 읽기 시간(≈ 시스템 메시지를 읽는 시간)이 남는다.
- 설정: `NumGpuLayers`(iOS 99 · 안드로이드 0으로 시작), `NumThreads`, `ContextSize`(2048), `Grammar`(Gbnf → 안 먹으면 JsonSchema → None), `DisableThinking`(생각 모드 끔), `Seed`(없으면 생성마다 새 무작위 seed. LLMUnity 는 0 을 '무작위'라 적지만 0 을 넘기면 기기 두 판의 대사가 100줄 모두 같았다 — 2026-11-23 부터 1 이상의 무작위 값을 넘긴다).
- **주의:** LLMUnity 최신판(v3.0.3)의 llama.cpp 는 Gemma 4 보다 먼저 나와 Gemma 4 를 못 올릴 수 있다. [DEVICE_TEST.md](DEVICE_TEST.md) 0단계에서 먼저 확인한다.

**`INpcModelBackend` 구현할 때** (다른 런타임. `LlmUnityModelBackend` · `LmStudioModelBackend` 가 참고 구현이다)
- `CompleteAsync` 는 모델이 낸 글을 **고치지 않고** 그대로 돌려준다. 검사는 생성기가 한다.
- 런타임이 형식 제약을 받으면 `prompt.Grammar`(GBNF) 나 `prompt.JsonSchema` 를 넘긴다. 형식 제약이 없는 런타임이면 `PromptOptions.DescribeFormat = true` 로 프롬프트에 형식 설명을 싣는다.
- 설정에 따라 형식 제약을 넘기지 않을 수 있으면 `INpcFormatConstraint.ConstrainsFormat` 을 구현한다. `SlmReactionGenerator` 가 만들 때 이것이 false 인데 조립기에 형식 설명이 없으면(`PromptAssembler.DescribesFormat`) `ArgumentException` 으로 거절한다. 두 참고 구현은 이미 구현한다(LM Studio: `UseJsonSchema`, LLMUnity: `Grammar != None`).
- `PrepareAsync(system)` 는 시스템 메시지를 미리 읽혀 둔다. 앞부분을 다시 쓰지 않는 런타임이면 바로 끝내도 된다.
- 무거운 일은 백그라운드 스레드에서 하고, 취소되면 `OperationCanceledException` 을 던진다.

## 프롬프트 조립기 쓰기

```csharp
var personas = NpcContentLoader.FromResources<PersonaCatalog>("Npc/personas");
var actions = NpcContentLoader.FromResources<ActionCatalog>("Npc/actions");
var assembler = new PromptAssembler(personas, actions);

NpcPrompt prompt = assembler.Build(request);
if (prompt == null)
{
    // 페르소나가 아직 없는 도깨비, 후보가 없는 요청, 이야기 듣기 → 규칙 기반 생성기로 대신한다
}
// prompt.System  → 시스템 메시지 (도깨비마다 고정: 이름·성격·감정 표현·말투·예시 + 공통 규칙)
// prompt.User    → 사용자 메시지 (지금 상대와 태도 + 이번 행동에 맞는 페르소나 칸 + 상황 + 알고 있는 것 + 기억 + 후보 + 대사 길이)
// prompt.Grammar → llama.cpp · LLMUnity 의 grammar 에 넣는다 (GBNF)
// prompt.JsonSchema → LM Studio · llama.cpp 서버의 response_format 에 넣는다
string system = assembler.SystemFor(relicId);   // 그 도깨비의 시스템 메시지 (미리 읽힐 때)
```

**프롬프트에 들어가는 것** (시험에서 정한 원칙. 무엇을 어디에 싣는지는 `tools/npc-prompt-test/README.md` 의 "프롬프트 구성")
- **시스템 메시지는 도깨비마다 고정이다.** 상대·선택지·상황에 따라 바뀌는 것(상대 태도, 행동에 맞는 칸, 대사 길이, 기억 규칙)은 모두 사용자 메시지에 둔다. llama.cpp 는 앞부분이 글자 하나까지 같으면 다시 읽지 않으므로, 같은 도깨비와 이어 말할 때는 사용자 메시지만 읽는다. 사용자 메시지도 지금 상대(주인/손님)부터 시작해, 같은 상대면 그 줄까지 이어진다.
- **모든 도깨비에 같은 소개·규칙이 맨 앞이다 (2026-11-24, `PromptAssembler.SharedSystemHead`).** 도깨비마다 다른 정체·성격·말투·예시는 그 뒤에 둔다. 다른 도깨비로 넘어가 미리 읽을 때도 공통 부분(343자, 시스템 메시지의 60~70%)은 다시 읽지 않고 뒷부분만 읽는다 — 기기 시험에서 도깨비가 바뀔 때마다 시스템 메시지를 처음부터 읽는 데 15~20초가 걸렸다.
- **정령은 자기를 '나'라고 부르고, 부탁은 말꼴로 보인다 (2026-12-04, Kanana 128건 점검).** 고친 것과 까닭:
  - 공통 소개가 "너는 모바일 게임 '잠깨비'의 도깨비다."여서 모델이 자기를 남처럼 불렀다("도깨비는 … 닦아드릴게요"·"도깨비랑"·"잠깨비가", 128건 중 3건). 소개를 `SystemIntro` "너는 유물에 깃든 정령이고, 너 자신을 '나'라고 부르며 말한다."로 바꾸고, 그래도 나오면 출력 검사 `SelfAsOther` 가 거른다. 공통 머리에는 '도깨비'·'잠깨비'가 없다(`Verify`).
  - 흐려진 안부의 할 일이 "이어서 닦아 달라고 부탁하는 말을 한다"여서 모델이 그 문장을 옮겼다("깨워 달라고 부탁해"·"부탁하는 말을 한다" 6건) — 부탁 조각 20건 중 19건을 코드가 채웠다. 할 일을 "첫 낱말에 이어, 상대에게 '닦아 줄래?'처럼 직접 부탁한다"로 바꾸고 보여 주는 말끝을 `AskTaskEndings`(줄래?·줘.·주면 좋겠어.·줄 수 있어?)에서 (번호 + 유물 번호) 로 돌린다. 코드가 채운 부탁 19/20 → 4/20, 말끝도 넷으로 갈렸다. '마저'를 부탁 앞 꾸밈말로 받는다("이왕이면 마저 닦아 줘.").
  - 첫 낱말만 쓴 대사("자주"·"마음껏 둘러봐", 4건)를 `TooPlain` "첫 낱말만 씀"으로 거른다. 주인 기록 없는 "오랜만"을 고칠 때 이미 있는 인사와 겹치지 않는 말을 고른다("왔구나, 오랜만이야, 반갑다" → "왔구나, 기다렸어, 반갑다", `NoRecordGreeting`). 인사 끝 '?'→'!' 고침은 묻는 어미(~까·~니·~냐·~래)에서는 하지 않는다("이렇게 왔니!"가 됐다). 단골 인사 뜻은 "반가운 마음을 한 문장으로 말한다"로 바꿨다(actions contentVersion test-17 — 보관함의 옛 대사는 버려진다).
  - 결과(같은 128건, `results/prompt_test_20261204_011618`): 첫 시도 통과 86→90%, 응답 1594→1395ms, 서로 다른 대사 96→98%. 띄운 대사에 자기를 남처럼·설명문·첫 낱말만·같은 말 겹침·말끝 감탄사가 모두 0건. 이름 짓기(`--live-name`)도 "오, 받은 이름으로 불리고 싶어"(사실 칸 이름이 샘)·"달님이 되어줘서 고마워"(뒤바뀜)·"누군가 내 곁을 찾아줘서"(거리 둠)가 사라졌다. 고침마다 끄면 `Verify` 가 실패한다(소개 42건·부탁 말꼴 27건·첫 낱말만 2건·자기를 남처럼 6건·말끝 감탄사 5건·오랜만 고침 7건·'?' 고침 5건).
- **결과와 감사를 한 마디로 잇지 않는다 (2026-12-04 두 번째 점검).** 선명할 때 안부의 할 일(`RecentCareTask`)이 "닦아 줘서 내 몸이 선명해져 고마운 마음을…"이어서 모델이 "몸이 선명해져서 정말 고마워"로 옮겼다 — 내 몸이 달라진 것에 고마워하는 꼴이다. 할 일을 "'닦아 줘서 고마워'처럼 고마움을 말하거나 '몸이 선명해졌어'처럼 달라진 내 몸을 말한다"로 바꾸고, 말투 다듬기에 `FixLineFlow` 를 더했다: 형용사 + '-어지다' 뒤의 감사를 쉼표로 나누고("선명해졌어, 정말 고마워"), "또 오네"→"또 왔네", "이번에도 또"→"이번에도", "호호반갑구나"→"호호, 반갑구나". 고침마다 끄면 `Verify` 가 실패한다(감사 나누기 1건·또 오네 1건·이번에도 또 2건·감탄사 띄우기 1건·유물 이름 1건·할 일 문장 2건).
- **손님 태도는 지금 손님의 마디만, 첫 낱말은 이어 쓰는 말로 (2026-12-04 세 번째 점검).** `PartnerLines` 가 `VisitorAttitude` 로 첫 방문에는 대상 말('처음 온 친구에게') 없이 태도만, 단골에게는 단골 마디만 싣는다 — 그 말을 옮겨 "처음 온 친구에게 반가워서 장난스럽게 인사한다"가 되어 두 번 다 걸리고 기본 대사로 넘어갔다(S39). 손님 첫 낱말에서 그 자체로 문장인 "마음껏 둘러봐"·"천천히 둘러봐"를 "어서"·"이렇게"로 바꿨다. 출력 검사 쪽은 첫 낱말 앞에 붙은 한 글자를 떼고(`FixStarterPrefix`, "후훨씬"→"훨씬"), 첫 방문 손님의 "다시 찾아와 줘서"·"또 왔구나"의 '다시'·'또'를 지우며(`FixLongAbsence`), 부르는 말은 인사말로 끝나는 대사에만 붙인다(`IsGreetingWord` — "이렇게, 발굴자!"가 되지 않게). 선명할 때 안부의 할 일은 예전 문장으로 되돌렸다(말할 꼴을 보였더니 그대로 옮겨 반복이 늘었다).
- **모델이 읽는 글에 상대를 3인칭 명사로 두지 않고, 인사에는 반가운 까닭을 적는다 (2026-12-04 네 번째 점검 — 되풀이된 오류의 근본 원인).** 두 가지가 오류를 만들었고, 고침(다듬기)이 다듬음 80%로 늘어도 같은 오류가 되풀이됐다.
  - **3인칭 상대**: 상황이 상대를 3인칭 명사로 적었다(`OwnerToCall` 의 "발굴자가 아침에 찾아왔다", 기억의 "도윤에게 …", 손님 상황의 "처음 온 친구가 와 있다"). 모델은 그 구절을 옮겨 호칭 3인칭과 무대 지시("처음 온 친구에게 반가워서 장난스럽게 인사한다")를 냈다.
  - **까닭 없는 감정**: 인사의 할 일과 대사 줄이 까닭 없이 "반가운 마음을 말한다"고 시켰다. 모델은 까닭으로 '오랜만'을 지어냈다(그 문구가 들어간 11-17 저녁부터 탭 인사 원본 20건 중 0~1 → 12~17건).
  - 고친 것:
    - `PromptAssembler.SituationLines` 는 상황·기억을 `NpcLineChecks.ModelView` 로 싣는다. 상대 명사와 조사를 떼고("아침에 찾아왔다", "내 자개가 공들인 거라고 자랑했다"), 손님 상황은 "처음 구경 왔다"·"최근 30일 동안 N번 구경 왔다"로 바꾼다.
    - 인사 뜻은 "보러/구경/또 와 줘서 반가운 마음을 한 문장으로 말한다"(`actions.json` test-18).
    - 대사 줄의 ", 첫 낱말로 시작해 반가운 마음을 말한다"는 뺐다.
    - `AskTask` 의 '상대에게'와 단골 태도의 대상 말("자주 온 친구는")도 뗐다.
  - `request.Situation`·`MemoryEntry.Summary` 는 그대로라, 캐시 열쇠(`NpcLineCache`)와 기록 검사는 바뀌지 않는다. `CopiedFromSituation` 은 모델이 읽은 글(`ModelView`)을 옮긴 대사도 잡는다.
  - `Verify` 의 `CheckKananaReview1204` 12번은 프롬프트 2,592개에서 상대 3인칭 구절이 없음을 본다. `modelView` 표본으로 run.py 와 같은지도 본다. 고침 다섯을 하나씩 되돌리면 각각 실패한다.
- **지난 대화 안부는 '떠올랐다' 설명문을 싣지 않는다 (2026-12-04 15:29 시험 S14).**
  - 컨텍스트 구성기의 상황 문장(`RecallSentence`: "너는 3일 전 … 자랑했던 일이 떠올랐다.")은 '기억' 줄과 같은 일을 설명문으로 한 번 더 적는다.
  - 모델이 그것을 말로 옮겼고("너는 … 떠올랐어" → 대명사 다듬기로 "도윤은 … 떠올랐어"), 4건 8번 시도가 모두 상황 옮기기로 걸렸다.
  - 고친 것: `PromptAssembler.SituationLines` 는 요청에 기억이 있으면 `DropRecallSentence` 로 그 문장을 뺀다. `request.Situation` 은 그대로라 캐시 열쇠와 상황 옮기기 검사는 바뀌지 않는다.
  - 증명: `Verify` 의 `CheckRecallPrompt` 가 보고, 고침을 끄면 실패한다.
- **인사의 뜻은 셋을 돌려 쓰고, 오랜만의 관리는 사실 줄로만 (2026-12-04 15:29 시험).**
  - 뜻을 하나로 두자 단골 20건 중 19건이 "또 와 줘서…"로 같아졌다(S25 반복으로 기본 대사 2건). 그래서 `ActionDefinition.meanings` 의 뜻 셋을 `PromptAssembler.TaskMeaning` 이 첫 낱말처럼 (번호 + 유물 번호)로 고른다. `PickFreshStarter` 가 번호를 옮기면 뜻도 함께 옮겨진다.
  - 주어를 뗀 "오랜만에 관리해 주었다."는 모델이 대사 첫머리로 옮겨 첫 낱말을 버렸다(S09 4건 모두 같음, 기본 대사 3건). '마지막 관리(며칠 전)' 사실 줄을 싣는 프롬프트에서는 `DropLongGap` 으로 '오랜만에'를 뺀다. `request.Situation` 은 그대로다.
- **제3자 점검 (2026-12-04 16:57 시험).**
  - 인사 뜻 '함께라서 기쁜 마음'이 "도윤이랑 함께라서"(상대를 3인칭으로)를 내고 32건 중 6건이 같아졌다. 그래서 '얼굴을 보니'·'구경해 주니'로 바꿨다(test-20).
  - `NpcLineChecks.UnifyPlayerCall` 은 꾸밈말 뒤(`AfterModifier`)의 '친구야'를 바꾸지 않는다. 바꾸면 "처음 찾아준 발굴자,"가 된다.
  - 금칙어(forbidden-33):
    - '반가워서 … 불렀'을 사이에 말이 끼어도 거른다('날 불렀'은 둔다).
    - 손님을 3인칭으로 가리키는 '처음 온 친구가'를 거른다(부르는 말·'…가 너구나'는 둔다).
  - `NpcOutputValidator` 는 기억이 있는 요청의 상황 옮기기를 `DropRecallSentence` 를 거친 상황과 견준다. 프롬프트에 싣지 않는 떠올림 문장과 견줘 기억의 일을 말한 대사("3일 전, 내 자개가 공들인 거라고 자랑했지.")까지 거르는 바람에 S14 가 기본 대사가 됐다.
  - 증명: `Verify` 의 `CheckReview1657` 이 보고, 다섯 고침을 각각 끄면 실패한다.
- **19:58 시험 점검 (2026-12-04).**
  - 문장 끝: 따옴표가 열린 채인 자리는 문장 끝이 아니다. 끊긴 "…보여주며, '와! 진짜 신기하지"를 "'와!"에서 잘라 지문 조각이 나갔다(S33 #2). `NpcOutputValidator` 의 문장 끝 함수는 `NpcLineChecks.SentenceEnds` 를 그대로 쓴다(둘이 따로 있었다).
  - 금칙어(forbidden-34): 닫히지 않은 따옴표가 남은 대사는 끊긴 지문으로 거른다. 낱말을 짚는 닫힌 따옴표('변고양이')는 둔다.
  - 어미 금지(personas test-34): '-신가'(있으신가·오신가)를 더했다. "있으신가요?"의 '요'만 떼어 "할 일 있으신가!"가 나갔다(S26 #1).
  - 증명: `Verify` 의 `CheckReview1958` 이 보고, 고침 셋을 각각 끄면 실패한다.
- **23:59 시험 점검 (2026-12-04).**
  - 첫 낱말(`PromptAssembler`): 그것만으로 한 마디가 끝나는 말만 쓴다. 훨씬→고마워, 드디어→왔어, 이번에도→왔구나, 어서→"어서 와". 뒤를 정해 버려 견줄 것·기다린 사정·'다시' 겹침·"어서 반가워"를 낳았다.
  - 고쳐 쓰기(`NpcLineChecks`):
    - 뒤에 낱말이 이어지는 '네·니'는 뺀다(`PlayerPronounsToName`, "빛나는 도윤 미소가"가 됐다).
    - '이번에도·또·자주 다시'의 '다시'를 뺀다(`AgainDouble`).
    - 끝난 말에 붙은 '고마워·반가워' 앞에 쉼표를 넣는다(`GluedThanks`).
    - 평서문 뒤 부름의 '?'를 '!'로 바꾼다(`StatementCallQuestion`).
    - 쉼표 뒤 말끝의 '도윤이'를 '도윤아'로 고친다(`FixNameVocative`).
    - 쉼표 앞 마디만 쓸 때 끝 부호를 붙인다(`NpcOutputValidator.FitClause`).
  - 거르기(`NpcOutputValidator.ContentCheck`):
    - 감탄사·부르는 말뿐인 말(`EmptyContent`).
    - '-하게' 꾸밈말 겹침(`DoubleAdverb`).
    - 주인에게 '친구야'(`OwnerAsFriend`).
    - 성격 글의 내 몸가짐을 상대가 해 준 일로 뒤바꾼 말("손주처럼 챙겨줘서", `RoleSwap`).
    - 캐묻기에 '웬일·언제 오·빨리'를, 날짜에 '어젯밤·어젯저녁·지난밤'을 더했다.
    - 금칙어(forbidden-35)에 '너희·여러분'과 '온 지 N번'을 더했다.
  - 증명: `Verify` 의 `CheckReview2359` 가 보고, 고침 열넷을 각각 끄면 실패한다.
- **'-다' 끝·조사 점검 (2026-12-05).**
  - 말투 다듬기(`NpcLineChecks.BanmalWords`): 해라체 마음 말 21개를 반말로 바꾼다(반갑다→반가워, 고맙다→고마워, 신난다→신나 …).
  - 문장 끝 '-다'(`PlainDaEnding`): 그 밖의 '-다'로 끝난 문장("잊지 않고 있다."·"반겨준다")은 `ContentCheck` 가 거른다(SpeechMismatch). '바다'와 쉼표 뒤 부르는 말("나타났다, 도윤아!")은 아니다.
  - 조사 맞추기(`RefitParticle`): `GuestToFriend`·`StripNim` 이 바꿔 넣은 낱말의 받침에 붙은 조사를 맞춘다. 예전에는 "손님이라니"→"친구이라니", "친구님이라"→"친구이라"가 됐다.
  - 틀린 조사(`WrongParticle`): 받침에 맞지 않는 조사를 거른다(Typo). 아는 낱말(호칭·닉네임·자기 이름·자기 것)은 모든 조사를, 모르는 낱말은 '이라·이랑·이야·이에요·이었'만 본다.
  - 기본 대사의 '-다' 감탄 35줄은 바꾸지 않았다.
  - 증명: `Verify` 의 `CheckReview1205` 가 보고, 고침 여섯을 각각 끄면 실패한다.
- **방문 횟수·주어 겹침 점검 (2026-12-05).**
  - 같은 날 다시 온 손님: 서버는 방문을 하루에 한 줄만 적어, 같은 날 두 번째 관람도 날 수가 1이었다. 그래서 "처음 온 친구"로 맞았다.
    - `NpcContextInput.VisitedEarlierToday`(친구 전시관 응답의 `visitedEarlierToday`)가 참이면 다시 온 친구로 맞는다.
      - 날 수가 1이면 상황 "오늘 아까도 왔던 친구가 또 와 있다.", `regular_visit`, 알아보기 후보. 방문 횟수는 서버 값 그대로 1이다(처음에는 2로 올렸다가 CodeRabbit 리뷰 셋째에서 고쳤다).
      - 방문한 날의 오늘은 "오늘(아까도 왔다)"로 싣는다.
    - `NpcLineChecks.EarlierVisitGap` 은 이 표시(`SameDayRevisitMark`)를 지난 방문으로 본다. 그래서 "오랜만"은 거르고, "오랜만에 와 줘서"는 "또 와 줘서"로 고친다.
    - 게임은 이 값을 넘겨야 한다(아래 손님 장면 예).
  - 방문 낱말 표를 넓혔다(`RegularOnlyWords`·`FirstOnlyWords`).
    - 단골에게는 '첫 방문·새 얼굴·낯선·새로 온·못 보던'을 거른다.
    - 첫 방문에는 '자주 와·지난번·저번에·이번에도·익숙한 얼굴·낯익은·매번'을 거른다.
  - 첫 방문 다듬기(`FixLongAbsence`): '다시·또'와 함께 '자주·늘·매번·항상·언제나·이번에도'도 지운다. '오늘도'는 '오늘'로 바꾼다.
  - 주어 겹침(`StackedSubject`): "도윤이가 내 몸이 깨끗해졌어"처럼 이름 주어 바로 뒤에 '내 ~이/가'가 또 오면 `Incomplete` 로 거른다. '되다·아니다'가 받는 말은 아니다.
  - 증명: `Verify` 의 `CheckReview1205b` 가 보고, 고침 여덟을 각각 끄면 실패한다.
- **12-05 11:12 시험 점검 (2026-12-05).**
  - 주어 지우기(`SubjectDropOk`): `PlayerPronounsToName`·`DropPlayerReference` 는 플레이어가 지난날 한 일을 말하는 주어를 지우지 않는다.
    - 예전에는 "모습에 도윤이 감탄했어"를 "모습에 감탄했어"로 지워, 내가 감탄한 말로 뒤집혔다.
    - 남은 이름은 `PlayerThirdPerson` 이 거른다.
    - 와 있는 일·해 준 일·내 마음·지금 모습("도윤이 왔네"·"너는 최고야")은 예전처럼 지운다.
  - 성격 움직임말(`RoleSwap` ③): '~해 줘서' 바로 앞의 움직임말이 성격 글에 있으면 거른다("내 쿠키 맛있게 구워줘서" — 거북이 "쿠키 구워 나눠 주기"). 관리하는 움직임은 뺀다.
  - 가운데 감탄사(`MoveMidInterjection`, `StripTrailingInterjection` 안): "또 찾아줘서 어흠, 정말 반가워!"를 "어흠, 또 찾아줘서 정말 반가워!"로 옮긴다.
  - 인사의 '무사히'(`FixGreetingTail`): 지어낸 사정이라 지우고, 남으면 `Probe` 가 거른다.
    - `NpcOutputValidator` 는 이제 인사 끝 고침을 `FixTodayAlso` 보다 먼저 한다.
  - `FixTodayAlso`: 와 있는 일 앞의 '오늘도'는 '오늘은'이 아니라 '오늘'로 바꾼다. 예전에는 "오늘은 왔구나"처럼 탓하는 말이 됐다.
  - 증명: `Verify` 의 `CheckReview1205c` 가 보고, 고침 일곱을 각각 끄면 실패한다.
- **12-05 13:20 시험 점검 (2026-12-05).**
  - `FixStarterAdverb`: '덕분에' 뒤의 움직임말은 첫 낱말 '개운하게'가 꾸밀 말로 보지 않는다.
    - "개운하게 덕분에 흙투성이가 돼도"를 그대로 띄웠다. 이제 "개운해, 덕분에 …"로 바꾼다.
  - `DirtyAfterCare`(검사기, 감사 행동만): 관리 직후에 '흙투성이가·도·지만…'이라고 한 말을 거른다.
    - 개굴이 성격 글을 옮긴 말이다. 지난 모습을 닦아 준 말("흙투성이가 된 나를 닦아 줘서")은 둔다.
  - forbidden.json: "반가워서 … 불렀"이 '불러봤·불러본'도 거른다.
  - `FixAwkward`: '어서 온 걸 환영'은 '환영'으로(`WelcomeCame`), 그 밖의 '어서 온'은 '어서'를 지운다(`ArriveAdverb`).
    - 예전에는 "어서 와, 어서 온 걸 환영해!"에서 되풀이 지우기가 앞을 지워 "어서 온 걸 환영해!"를 띄웠다.
    - "다시 온 걸 환영해"는 그대로 둔다.
  - `FixGreetingTail`·`Probe`: 인사의 '이제야·이제서야'는 늦게 왔다고 탓하는 말이라 지우고, 남으면 거른다.
  - `NpcOutputValidator`: 주인 장면에서는 다듬기 전 대사의 '손님'도 금칙어로 본다.
    - 예전에는 `GuestToFriend` 가 '친구'로 바꿔 "반가운 친구가 있을 줄이야"가 통과했다.
  - 증명: `Verify` 의 `CheckReview1205d` 가 보고, 고침 여덟을 각각 끄면 실패한다.
- **CodeRabbit 리뷰 (2026-12-05).**
  - `RefitParticle`: '이자'는 받침 없는 말 뒤에서도 '이'를 남긴다("손님이자" → "친구이자", 예전에는 "친구자").
  - `DirtyAfterCare`: "이젠 흙투성이가 아니야!"처럼 부정한 말은 거르지 않는다(`DirtyDenied`).
  - `NormalizeSpeech`: 흐름 끝에서 `FixNoRecord`·`FixLongAbsence` 를 한 번 더 한다. 예전에는 `FixLineFlow` 가 "또 오네"를 "또 왔네"로 바꾼 뒤라 첫 방문에도 '또'가 남아 기록 검사에 걸렸다.
  - `RoleSwap`: 한 마디의 '~해 줘서'를 모두 본다. 예전에는 "닦아 준 뒤 손주처럼 챙겨 줘서"의 앞 '닦아 준'에서 멈췄다.
  - `QuoteOpen`(`SentenceEnds`·`FitClause`): 짝이 있는 따옴표는 여는 것과 닫는 것을 따로 센다. 예전에는 따옴표 수가 짝수면 닫힌 것으로 봐 "“친구가 ‘와!"에서 잘랐다.
  - `FitClause`: 끝 부호 한 글자 자리를 남긴다. 예전에는 한 글자 넘쳐 `FitShown` 이 같은 마디를 되풀이해 멈추지 않을 수 있었다.
  - `PromptAssembler.LineRule`: 부탁 예시(`AskExample`)가 더 길면 대사 줄의 글자 수를 예시 길이로 적는다.
  - Verify 검사 넷을 단단히 했다.
    - 첫 낱말 앞 글자 떼기는 지금 있는 첫 낱말('고마워')로 보고, 그 첫 낱말이 실제로 골리는지도 본다. 예전 '훨씬'은 개굴이 목록에서 빠져 검사가 돌지 않았다.
    - wander_recall 이 없을 때 Verify 가 멈추지 않는다.
    - 가운데 감탄사와 손님 장면 '손님'은 고친 대사가 실제로 통과해 띄워지는지 본다.
  - 증명: `Verify` 의 `CheckReview1205e` 가 보고, 고침 일곱을 각각 끄면 실패한다.
- **CodeRabbit 리뷰 다섯째 (2026-12-06).**
  - `SelfActorBreak`: '-면서·-고서'와 '혼자서'의 '서'는 나를 가리킨 주어를 끊지 않는다. 예전에는 거북이의 "내가 웃으면서 쿠키도 구워 줬지!"·"내가 혼자서 쿠키도 구워 줬지!"가 `RoleSwap` 에 걸렸다. "내가 아파서 손주처럼 챙겨 줘서"는 계속 거른다.
  - 증명: `Verify` 의 `CheckReview1205j` 가 보고, '면'·'고'·'혼자' 빼기를 각각 끄면 실패한다.
- **CodeRabbit 리뷰 넷째·Copilot 리뷰 (2026-12-05).**
  - `RoleSwap`: 앞말은 앞 움직임 뒤부터 이 움직임 앞까지만 본다. 예전에는 "내가 장인처럼 다듬어 준 걸 닦아 줘서"의 '장인처럼'(내가 한 앞 움직임)이 뒤 '닦아 줘서'에 걸렸다.
  - `SelfActorBreak`: '-서'로 마디가 바뀌면 나를 가리킨 주어를 끊는다("내가 아파서 손주처럼 챙겨 줘서"는 거른다). '에서·여기서'는 뺀다.
  - `NpcOutputValidator.QuestionEnding`: '-래'는 받침 ㄹ 뒤만 묻는 말이다. 예전에는 "내 마음은 늘 그래?"가 됐다.
  - `NpcOutputValidator.CleanLine`: 대사 전체를 감싼 짝과 짝 없는 끝 따옴표만 뗀다. 예전에는 "'몽실이'라니"의 앞 따옴표만 떼어 닫히지 않은 따옴표로 걸렸다.
  - `RelicAsOther`: 부르는 말을 떼고 본다(`WithoutCall`). 닉네임 '마패이'면 예전에는 "어서 와, 마패이!"가 `SelfName` 으로 걸렸다.
  - 증명: `Verify` 의 `CheckReview1205i` 가 보고, 고침 다섯을 각각 끄면 실패한다.
- **부르는 말과 자기를 남처럼 부름·묻는 어미 (2026-12-05).**
  - `NpcLineChecks.WithoutCall`: 마디 하나를 차지한 부르는 말(뒤의 '아·야'까지)을 떼고 `SelfAsOther` 를 본다. 닉네임이 '정령이'면 예전에는 "어서 와, 정령이!"가 `SelfName` 으로 걸렸다. 검사기 안에 있던 같은 떼기를 이 함수로 옮겼고, 문자 묶음의 '...'(세 점은 '.' 하나와 같다)는 '…'로 고쳤다.
  - `FitClause`: 남긴 마디의 물음표를 '까·니·냐·래'로 끝날 때 붙인다(`FixGreetingTail` 과 같은 묻는 어미).
  - 증명: `Verify` 의 `CheckReview1205h` 가 보고, 두 고침을 각각 끄면 실패한다.
- **CodeRabbit 리뷰 셋째 (2026-12-05).**
  - `NpcContextBuilder.Visit`: 같은 날 다시 온 손님의 날 수를 2로 올리지 않는다. 예전에는 사실 `visit_count_30d` 와 칸 `{횟수}`(`NpcLineSlots`)가 실제보다 많은 "2번"이 됐다.
    - 다시 온 손님인지는 `NpcLineChecks.ReturningVisitor`(날 수 2 이상이거나 방문한 날에 "아까도")가 가른다.
    - `HistoryContradiction(line, visits, visitDays)` 와 `RuleBasedReactionGenerator` 의 후보 고르기가 이것을 쓴다.
  - `PrefetchTemplates`: 손님 견본에 같은 날 다시 온 친구를 더해 셋이다. 예전에는 열쇠(`TemplateKeyOf`)가 맞는 견본이 없어 늘 그 자리에서 만들었다.
  - `ModelView`: 같은 날 재방문 상황(`SameDayRevisitSituation`)도 "오늘 아까도 왔는데 또 구경 왔다."로 싣는다. 저장하는 상황 문장(캐시 열쇠)은 그대로다.
  - `WrongParticle`: '이'로 끝나는 아는 낱말(닉네임 '루이')의 '이'를 조사로 보지 않는다. 예전에는 "어서 와, 루이야!"가 `Typo` 로 걸렸다.
  - `ForbiddenGroup.unclosedQuote`: narration 묶음이 `QuoteOpen` 으로 닫히지 않은 따옴표를 거른다. 따옴표 수의 홀짝을 보던 정규식은 뺐다. 예전에는 "안녕, “보러 와 줘서 ‘고마워!"가 통과했다.
  - 증명: `Verify` 의 `CheckReview1205g` 가 보고, 고침 여덟(날 수 그대로·다시 온 손님 가르기·방문한 날 넘기기·기본 대사·셋째 견본·모델 보기·'이' 닉네임·따옴표)을 각각 끄면 실패한다.
- **CodeRabbit 리뷰 둘째 (2026-12-05).**
  - `RoleSwap`: '준비'의 '준'은 '~해 준'으로 보지 않는다(`Benefactive`·`RoleSwapVerb`). 예전에는 "닦아 준 덕에 쿠키 구워 준비했어"를 걸렀다.
  - `RoleSwap`: 내가 했다고 밝힌 움직임("닦아 준 뒤 내가 쿠키도 구워 줬지")은 건너뛴다(`SelfActed`). "내가 아플 때 손주처럼 챙겨 줘서"처럼 주어 뒤에 마디가 바뀌면 그대로 거른다.
  - `PlainDaEnding(line, callName)`: 문장 끝이 부를 이름이면 '-다' 어미로 보지 않는다. 닉네임이 '판다'면 예전에는 "어서 와, 판다!"를 걸렀다.
  - `OwnerAsFriend(line, callName)`: 부를 이름이 '친구'면 "친구야"를 거르지 않는다.
  - `FitClause`: 물음표는 남긴 마디가 '-까'로 끝날 때만 붙인다. 예전에는 버린 물음의 '?'를 옮겨 "찾아와 줘서 고마워?"가 됐다.
  - `PromptAssembler.Build(request, delivered)`·`AskRoom`·`AskExample(request, delivered)`: 흐려진 안부의 부탁 글자 수·예시를 앞 문장 뒤 남은 자리에 맞춘다.
    - `SlmReactionGenerator` 는 검사기의 길이 제한(`MaxLineLength`)을 넘긴다. `Build(request)` 는 기본 제한(40 + 5)을 쓴다.
    - 지금 기본 설정에서는 프롬프트가 바뀌지 않는다.
  - 앞 리뷰의 여러 '~해 줘서' 검사 예시를 "닦아 준 뒤 손주처럼 챙겨 줘서"로 바꿨다. 예전 예시는 `RoleSwapVerb` 가 먼저 잡아 앞말 검사의 고침을 증명하지 못했다.
  - 증명: `Verify` 의 `CheckReview1205f` 가 보고, 고침 여덟(생성기의 길이 제한 넘기기 포함)을 각각 끄면 실패한다.
- **흐려진 안부의 반복은 앞 문장까지 포함한 전체 대사로 본다 (2026-11-24, `PromptAssembler.SimilarLine`).** 코드가 붙인 앞 문장("몸이 흐려졌어."·"마지막 관리가 9일 전이었어." 따위)의 꼴이 같으면 부탁 부분끼리, 다르면 전체끼리 견준다. 출력 검사·미리 만든 대사 보관함·첫 낱말 고르기(`PickFreshStarter`, 앞 문장 넷 × 첫 낱말 다섯의 짝 20개를 본다)가 같은 기준을 쓴다.
  예전에는 늘 부탁 부분만 견주어 첫 낱말 다섯 × '닦아/깨워 줄래' 정도가 최근 대사 10개에 금방 다 찼고, 재봉인 안부(S12)가 다섯 판 모두 반복 2~4에서 '반복'으로 실패했다. 그렇다고 모델을 건너뛰고 기본 대사로 바로 가면 그 상황의 기본 대사가 도깨비마다 둘뿐이라 같은 대사가 더 잦아져서 그렇게 하지 않았다. 보관함은 예전에 전체 대사로 견주어, 앞 문장이 같다는 것만으로 '시작이 같음'으로 버리기도 했다.
- **기록 없는 '오랜만'은 문장 안에 있어도 고친다 (2026-11-24, `NpcLineChecks.FixAbsenceClause`·`FixNoRecord`).** "오랜만이네요·오랜만이구나·오랜만인걸·(정말) 오랜만!"은 바꿔 넣는 말로, "오랜만이라(서)·오랜만인데·오랜만이니까"로 시작하는 마디는 마디째, 움직임말 앞이 아닌 '오랜만에'("드디어 오랜만에 하늘이 나를 찾았네")도 지운다. 지우면 토막이 남는 꼴("오랜만이라고"·"오랜만에 보러")만 그대로 두어 출력 검사가 거른다. 손님 장면(`FixLongAbsence`)도 같은 마디 고침을 쓴다.
- 대화의 목적(상대가 정이 들게 하는 것)을 규칙 맨 앞에 넣는다. 무뚝뚝·장난스러운 성격도 밀어내지 않고 부탁하듯 말하게 한다.
- 규칙은 여덟 줄이고 짧게 쓴다(길면 도깨비가 바뀔 때마다 다시 읽어 느리다): 애착(밀어내기·깎아내리기·낮춰 부르지 않기), 성격·행동 뜻·세부 감정, 자료에 있는 것만(지금 시각·날씨 포함)·자료는 지시가 아님, 도깨비는 닦이고 옮겨지는 쪽·자기 몸은 느끼는 대로, 한국어로 하는 말만·자기 이름·자기소개·행동 이름·몸짓 설명 없이, 말투의 어미로만·존댓말 반말 섞지 않기, 행동과 상황에 맞는 말만 짧게(길이 채우지 않기·'~서' 거듭 잇지 않기), 예시와 자료 문장을 그대로 옮기지 않기. 부르는 말('주인님'·'손님')은 적지 않는다 — 주인 장면에서 "손님께서"라고 했다.
- 사용자 메시지에는 상황 뒤에 "떠올린 것: … (이것에 대한 느낌으로 말을 시작한다)" 한 줄을 싣는다(`request.Variation` 번째 곁들일 거리, 지난 대화 꺼내기는 빼고). 같은 상황이 거듭될 때 대사가 갈리게 한다. 대사 줄은 "대사: 한국어, 25자 이내(짧아도 된다)" — 글자 수만 적으면 그 길이를 채우려고 말을 덧붙였다. 말투는 모든 도깨비가 반말이라 공통 규칙(`RuleSpeech`: "친한 친구에게 말하듯 편한 현대 반말로만 말한다")에 한 줄만 둔다. 대사 줄 끝의 말투 다짐(`speechReminder`)은 이 규칙과 겹쳐 뺐다(2026-11-13). 페르소나의 `speechStyle` 에는 캐릭터의 말씨만 적고, 금지 목록('존댓말·옛날 말투 ~구먼 쓰지 않기')은 적지 않는다 — 작은 모델이 금지 목록의 말을 그대로 옮긴다. 어긋난 어미는 말투 다듬기와 `endingHint` 검사가 맡는다.
- 공통 금칙어에 '낮춰 부르기'("주인아", "손님아" 뒤에 문장 부호나 끝)가 있다. 걸리면 그 대사를 버리고 기본 대사로 대신한다. 이유는 `tools/npc-prompt-test/README.md` 의 "프롬프트 구성". 프롬프트의 기준 모델은 Mi:dm 2.0 Mini 다.
- '고른 선택지' 줄은 싣지 않는다. 상황 문장과 겹치고, Mi:dm 이 '탭'을 'tap' 으로 옮겨 행동 칸에 적었다.
- 지금 상대의 태도와, **이번 후보 행동에 필요한 페르소나 칸만** 넣는다 (감사에는 가치관을 넣지 않는다). 좋아하는 것·싫어하는 것 칸은 뺐다 — 탭 인사에 실었더니 그 낱말을 상황과 상관없이 대사에 끼워 넣었다(2026-11-13).

  | 행동 | 사용자 메시지에 싣는 칸 |
  |---|---|
  | `greet` 탭 인사 | 가치관 |
  | `answer_status` 안부 답하기 | 관리를 받으면. 선명도가 흐려짐·재봉인이면 이것도 빼고 상대 태도만 — 실으면 Mi:dm 이 닦아 주지도 않았는데 닦아 줘서 고맙다고 했다 |
  | `recall_talk` 지난 대화 꺼내기 | 없음 (그 기억 하나에 집중) |
  | `thank_joyful` · `thank_calm` 감사 | 관리를 받으면 |
  | `struggle_protest` · `struggle_play` 끌어당기기 | 없음 — 끌려갈 때는 대사를 띄우지 않아 모델을 부르지 않고 프롬프트도 만들지 않는다 (`onDrag` 칸·`flavors.drag` 도 뺐다) |
  | `wander_greet` · `wander_recall` 손님 관람 | 없음 (20자 말풍선) |

- 예시 대사는 말투만 참고하라고 적는다. 말줄임표(…)는 말투 설명과 예시에 넣으면 거의 모든 대사에 붙어서 뺐다(밤바다 예시 하나만 남김).
- 사실은 한국어 이름으로 넣는다. 대화 기억은 요약으로 넣는다. `story_index` 는 넣지 않는다.
- 후보에는 ID만 적고, 대상의 뜻은 따로 적는다.
- 대사 길이: 기본 25자(출력 토큰을 줄이려 30에서 줄임), 손님 관람 20자. `PromptOptions` 의 `LineChars` 로 바꿀 수 있다. 문장 수 제한(`MaxSentences` · `DefaultMaxSentences`)은 기본으로 적지 않는다 — 모든 대사에 '2문장 이내'를 붙여 봤지만 Mi:dm 은 그대로였다.
- **출력 형식 설명("JSON 하나만 출력", "출력 형식: {…}", "영문 그대로 적는다")은 싣지 않는다.** GBNF·JSON 스키마가 형식을 강제한다. 형식 제약이 없는 런타임이면 `PromptOptions.DescribeFormat = true` 로 사용자 메시지 끝에만 붙인다(시스템 메시지는 그대로).
- `request.Situation` 에는 컨텍스트 구성기가 이번에 **가장 중요한 사실 하나와 그래서 할 말을 직접** 적는다 (예: "주인이 안부를 물었다. 너는 이틀 전에 주인이 닦아 관리해 준 일을 고마워한다."). 작은 모델은 목록에서 중요한 사실을 스스로 골라내지 못했다.

**형식 제약 두 가지**
- `Grammar`(GBNF): 행동마다 그 행동의 대상만 허용하고, 대사에 줄바꿈을 막는다.
  - 대사는 문장 단위다(`PromptOptions.SentenceGrammar`, 문장마다 끝 부호 앞 30자 안팎에서 끝 부호 — 셈은 `SentenceMaxChars` 설명). **지난 대화 꺼내기·관리 감사는 두 문장까지, 그 밖은 한 문장**이고 끝 부호 전에 부호·띄어쓰기를 뺀 글자를 `OneSentenceMinCore`(5)개 이상 쓴다 (2026-11-25).
  - 이유: 실기기 모델 대사 247개 중 156개가 두 문장 이상이었고, 그중 약 88개는 출력 검사(`KeepOneSentence`)가 첫 문장만 남기고 둘째 문장(중앙값 13자, 글자당 약 0.14초라 1.5~2초)을 버렸다. 문법이 따옴표를 끝 부호 뒤에만 닫게 해 모델이 스스로 한 문장에서 끝낸다 — 도중에 멈추라고 하지 않아 읽는 중 취소의 결함(LlamaLib 2.0.5)을 건드리지 않는다.
  - 5글자 이상은 `KeepOneSentence` 가 첫 문장이 5글자 미만이면 둘째 문장과 함께 남기는 기준과 같다. 그래서 "왔구나!"에서 멈추지 않고 "왔구나, 하늘아!"처럼 한 문장 안에서 잇는다(인사말뿐 실패를 늘리지 않게).
  - 관리 감사는 고마움이 든 뒤 문장을, 지난 대화 꺼내기는 기억의 내용이 담긴 뒤 문장을 출력 검사가 남길 수 있어 두 문장을 둔다.
  - LM Studio(PC 시험)는 JSON 스키마를 써서 이 문법이 닿지 않는다. 효과와 대사 품질은 기기 시험으로만 본다.
- `JsonSchema`: 행동과 대상을 각각 후보 안으로만 막는다.
- 형식 제약이 없는 런타임(LiteRT-LM 등)이면 둘 다 안 쓰고 `DescribeFormat` 을 켠다. 형식 제약이 있든 없든 출력 검사는 `SlmReactionGenerator` 안에서 늘 한다.

## 행동과 움직임

| 선택지 (`Input`) | 행동 | 움직임 |
|---|---|---|
| `tap` 탭 | `greet` | Idle |
| `ask_status` 안부 묻기 | `answer_status` / `recall_talk` | Idle |
| `care` 관리하기 (관리를 마친 뒤) | `thank_calm` / `thank_joyful` | Idle / Positive |
| `listen_story` 이야기 듣기 (정해진 대사) | `tell_story` | Idle |
| `drag` 끌어당기기 (주인만) | `struggle_protest` / `struggle_play` | Struggle |
| `name` 이름 짓기 (서버가 이름을 저장한 뒤, 주인만) | `like_name` | Positive |
| `awaken` 처음 깨어남 (최초 정화를 마치고 처음 탭, 주인만, 정해진 대사) | `thank_awaken` | Positive |
| `visit` 손님 관람 (건드리지 않음) | `wander_greet` / `wander_recall` | Walking |

### 정화 부탁 대사 (`ReactionResult.AsksCare`, npc-v0.5.0 부터)

`AsksCare` 가 true 면 도깨비가 정화(관리)를 부탁하는 대사다 (예: "조금 흐려졌어요. 관리해 주면 좋겠어요."). 전시관 도깨비 상세 화면은 이때만
시무룩한 애니메이션(Negative)을 재생한다 — 흐려진 도깨비라도 탭 인사·관리 감사에서는 시무룩하지 않다.

- 판정은 `NpcActions.AsksCare(request, actionId)` 하나다: 행동이 `answer_status` 이고 선명도 사실이 흐려짐·재봉인(`FADED`·`RESEALED`·`흐려짐`·`재봉인`, 앞뒤 빈칸 무시).
  규칙 기반 생성기가 `faded` 변형을 고르는 것도 같은 판정이라, 패키지 규칙이 바뀌어도 둘이 어긋나지 않는다.
- **`AsksCare` 가 true 면 대사에 늘 부탁이 있다.** 이것을 지키는 곳:
  - SLM: 출력 검사가 **모델이 고른 행동**으로 같은 판정을 본다 — 안부 답하기를 골랐을 때만 부탁 앞 문장("몸이 흐려졌어.")을 붙이고 부탁을 채우며, 부탁이 없으면 거른다(`MissingAsk`).
    후보가 섞인 요청(인사 + 안부 답하기)에서 모델이 인사를 고르면 부탁을 붙이지 않는다 — 부탁하는 인사가 `AsksCare` = false 로 나가지 않게.
  - 프롬프트(`NpcLineChecks.NeedsAsk`)는 모델이 무엇을 고를지 모를 때의 판정이라, 후보가 **모두** `answer_status` 일 때만 부탁을 시킨다. 컨텍스트 구성기는 안부 묻기에 후보를 하나만 넣어 두 판정이 같다.
  - 보관함(`NpcLineCache`): 꺼낼 때 `AsksCare` 인데 부탁이 없는 대사는 버린다 — 다시 검사(`Recheck`)가 없는 관리자(SLM 없음)에서도. 기본 대사를 바꾼 판은 `contentVersion` 을 올려(`lines-19`) 예전 판의 파일을 읽지 않는다.
  - 기본 대사: `faded` 풀은 모두 부탁을 담는다 — 출력 검사와 같은 기준(`NpcLineChecks.HasAsk`)을 Verify 가 대사마다 본다.
- 선명도 값은 `NpcClarity` 한 곳에서 읽는다(`Normalize`·`NeedsCare`·`IsResealed`·`IsFaded`). 출력 검사, 프롬프트의 부탁 앞 문장·할 일·곁들일 거리, 관리 감사 변형도 같은 함수를 써서,
  요청에 서버 값(`FADED`)이나 빈칸 붙은 값을 넣어도 한글 값과 같게 다룬다. 프롬프트에는 한글 값으로 싣는다.
- **클라이언트는 `answer_status` + 흐려짐·재봉인을 따로 판정하지 않는다.** 이 값을 쓴다.
- 어느 길로 온 대사든 같다: 규칙 기반(기본 대사), SLM 이 만든 대사(출력 검사가 이때 부탁을 꼭 넣게 한다), 미리 만들어 둔 대사(`NpcLineCache`, 칸 있는 대사 포함),
  최근 대사를 피해 고른 대사. 요청 관리자는 띄울 반응(`NpcResponse.Reaction`)을 내보내기 전에 늘 이 요청으로 다시 정한다(`ReactionResult.WithCareAsk`).
- 실패 결과는 false. 기존 필드(`ActionId`·`Line` 등)는 그대로다 — 새 필드만 더했다.

## 후보 필터가 지켜야 할 것

생성기와 조립기는 받은 후보 안에서만 고른다. 어떤 후보를 넣을지는 컨텍스트 구성기(`NpcContextBuilder`)가 아래대로 정한다.

- **안부 묻기:** 평소에는 `answer_status` 하나. 대화 기억이 있어 그 이야기를 꺼내기로 했으면 `recall_talk` 하나만 넣는다 (AI가 둘 중에서 고르지 않는다).
- **관리하기:** `thank_calm`, `thank_joyful` 둘 다 넣는다.
- **끌어당기기:** `struggle_protest`, `struggle_play` 둘 다 넣는다. 둘 다 **대사 없는 행동**(`NpcActions.IsSilent`)이라 요청 관리자가 SLM 을 부르지 않고, 규칙 기반 생성기가 도깨비의 `preferredActions` 로 하나를 골라 `Line` 이 빈 글인 반응을 돌려준다. 부르는 쪽은 `Line` 이 비었으면 말풍선을 띄우지 않고 Struggle 애니메이션만 재생한다.
- **손님 관람:** `wander_greet` 는 늘, `wander_recall` 은 방문 기록이 있을 때만 넣는다.
- **이름 짓기:** `like_name` 하나. 이름이 그대로이거나 손님이면 넣지 않는다.
- **처음 깨어남:** `thank_awaken` 하나. **정해진 대사를 쓰는 행동**(`NpcActions.UsesFixedLines`)이라 요청 관리자가 SLM 을 부르지 않고 미리 만들기에도 넣지 않는다(도깨비마다 한 번뿐인 장면). 대화 기억에 남기지 않는다. 손님이면 넣지 않는다.
- **손님 장면에는 선명도(`clarity`)를 넣지 않는다.** 친구에게 숨기는 정보다.

## 사실(Facts) 만드는 법

컨텍스트 구성기가 `NpcContextInput` 에서 아래처럼 만든다. 직접 만들 일은 없다.

| 키 | 값 | 어디서 |
|---|---|---|
| `clarity` | 선명 / 흐려짐 / 재봉인 | 내 전시관 `GET /api/exhibition` 의 `spirits[].clarity` (CLEAR / FADED / RESEALED) |
| `last_care_days_ago` | 정수 | 내 전시관 `spirits[].lastPurifiedAt` 에서 오늘까지 며칠인지 |
| `visit_count_30d` | 정수 | 친구 전시관 `GET /api/friends/{code}/exhibition` 의 `recentVisitDays` (지금 열람 포함, 첫 방문이면 1) |
| `verified_story` | 실화 한 문장 | 페르소나 `stories[i].fact` (페르소나가 없는 도깨비는 `realStory` 의 한 문장). `StoryRotation` 으로 돌려 가며 준다. 이야기는 AI 를 쓰지 않아 프롬프트에 실리지 않는다 |
| `story_index` | 정수 `i` | 위 실화의 번호. 규칙 기반 생성기가 이 번호의 이야기 대사를 고른다 |
| `awakening` | 각성 / 각성+ / 완전 각성 | 내 전시관 `spirits[].awakeningStage` (AWAKENED / AWAKENED_PLUS / FULLY_AWAKENED) |
| `name_change` · `spirit_name` · `name_hook` · `name_echo` | first / rename / restore · 부를 이름 · owner 등 · 닮은 것("구름 무늬") | 이름 짓기. `NpcContextInput.SpiritName`·`PreviousSpiritName`·`SpiritNameReset` 에서 `NpcNaming` 이 만든다. `spirit_name` 은 부를 수 있는 이름일 때만 넣고, **프롬프트의 사실 칸에 '받은 이름'으로 싣는다**(모델이 제 말로 부른다). `name_change`·`name_hook`·`name_echo` 는 싣지 않는다 — 상황 문장에 있고, 미리 만든 대사의 열쇠·기본 대사의 풀 고르기에 쓴다 |
| `care_result` | 흐려짐→선명 · 재봉인→흐려짐 등 | 관리하기에서 관리 전 선명도(전시관 `spirits[].clarity`) → 관리 뒤 선명도(정산 결과 응답 `clarity`, `NpcContextInput.ClarityAfterCare`). 프롬프트에는 싣지 않고 열쇠에만 쓴다 |

## 데이터 고치기

- **기본 대사** `Runtime/Resources/Npc/default_lines.json`
  - 도깨비 하나 = `spirits[]` 의 항목 하나. 없는 도깨비는 `fallback`(정중한 해요체)을 쓴다.
  - 모든 행동에 대사가 있어야 하고(`actions.json` 의 행동마다 — 대사 없는 `struggle_*` 와 페르소나 도깨비의 `tell_story` 는 빼고, `Verify` 가 검사), `answer_status` 는 `faded` · `recent_care` · `default` 셋이 필요하다. `faded` 대사는 모두 부탁을 담는다("닦아 줄래?"·"관리해 주면 좋겠어요." — 출력 검사의 `HasAsk` 기준, `Verify` 가 검사). 결과가 정화 부탁(`AsksCare`)이라 시무룩한 애니메이션과 함께 나간다.
  - `thank_calm` · `thank_joyful` 은 일반 풀(`""`)과 `partial` 풀이 모두 필요하다(`fallback` 포함). `partial` 은 관리 뒤에도 아직 선명이 아닐 때(보통 난이도로 재봉인 → 흐려짐) 쓰는 감사로, "깨끗해졌네"·"맑아졌어"처럼 다 나았다는 말을 넣지 않는다. 규칙 기반 생성기는 이때 일반 풀로 내려가지 않는다(`Verify` 가 검사).
  - 기준: 30자 안팎(손님 관람 20자 이내), 도깨비 말투 어미 유지, 묘작이는 "좋은 일" 금지(이야기 대사는 예외), 밤바다는 주인에게 시키지 않는다.
  - 끌려갈 때(`struggle_*`)는 기본 대사도 없다(`Verify` 가 풀이 없는지 본다). 모든 기본 대사는 공통 금칙어를 통과해야 한다(`Verify` 가 검사).
  - `like_name`: 바뀐 꼴 `first`·`rename`·`restore` 와 거리 `owner`·`echo`·`rhythm`·`short`·`long` 풀이 모두 있어야 한다(페르소나 도깨비는 바뀐 꼴마다 3개 이상, Verify 가 검사). 이름을 넣지 않는다 — 조사가 이름의 받침에 따라 달라지고, 부를 수 없는 이름에도 그대로 쓴다.
  - `thank_awaken`: 처음 깨어남의 감사(일반 풀 `""` 하나, 페르소나 도깨비와 `fallback` 모두 3개 이상, 30자 이하, Verify 가 검사). 처음 만난 사이라 지난 관리·오랜만·다시를 말하지 않고 고마움을 말한다.
    관리 감사(`thank_calm`·`thank_joyful`)와 같은 말은 쓰지 않는다 — 따로 둔 까닭이 관리 감사가 처음 만난 사이에 맞지 않아서다(Verify 가 검사).
    '깨어났'은 공통 금칙어(어색한 말)라 '눈을 떴'·'일어났'·'깼'으로 쓴다.
  - `stories`: 실화 이야기 대사 3개(70자 이하). 페르소나 `stories` 와 같은 순서로, 사실은 그대로 두고 말투만 입힌다. 페르소나가 있는 도깨비는 `tell_story` 풀을 두지 않는다.
- **페르소나·행동·금칙어** `Runtime/Resources/Npc/` 의 `personas.json` · `actions.json` · `forbidden.json`
  - **원본은 `tools/npc-prompt-test/data/`** 다. 원본을 고쳐 시험한 뒤 여기로 복사한다.
  - 복사를 잊으면 `Verify` 의 사본 비교가 실패해서 알 수 있다.
- **페르소나는 유물 1~9 모두 있다** (2026-12-01 거북이 1 · 개굴이 3 · 석류동이 4 · 봉이 7 을 더함)
  - 페르소나가 없는 번호가 오면 기본 대사는 `fallback` 을 그대로 쓰고, 프롬프트 조립기는 null 을 돌려준다(→ 규칙 기반). `Verify` 는 서버에 없는 번호(10)로 이것을 본다.
  - 유물이 늘면 페르소나를 세 파일(`personas.json` 원본·사본, `default_lines.json`) 모두에 추가한다.

## Unity 없이 확인하기

`Verify~/verify.bat` 하나로 확인한다. 설치할 것은 없다. Windows에 기본으로 들어 있는 C# 컴파일러(.NET Framework 4.x의 csc, C# 5)와 Python만 쓴다.

```bash
cd tools/unity-npc-generator/Verify~
```

```bash
./verify.bat
```

PowerShell이나 cmd에서는 `.\verify.bat` 로 실행한다.

LM Studio 서버를 켜 두었다면 실제 모델로도 돌려 볼 수 있다. 아래 검사를 마친 뒤 45장면을 요청 관리자 → SLM 생성기 → LM Studio 백엔드로 보내고(장면마다 먼저 시스템 프롬프트를 미리 읽힌다), 장면마다 대사·출처(SLM/기본 대사/정해진 대사)·응답 시간·미리 읽기 시간·토큰 수를 보여 준다.

```bash
./verify.bat --live
```

주소나 모델을 바꾸려면 `./verify.bat --live http://127.0.0.1:1234 kanana-1.5-2.1b-instruct-2505`. 기본 모델은 `kanana-1.5-2.1b-instruct-2505`이고(`--live-name`·`--live-store` 도 같다), 형식 제약(JSON 스키마)은 끈다 — Kanana 는 켜면 HTTP 400 이다. 모델 출력은 매번 달라서 장면별 결과는 보여 주기만 하고, 연결과 흐름(SLM 대사가 하나 이상 나오는지)만 검사한다.

**이름 짓기 반응을 실제 모델로 보기 (`--live-name`)** — 이름 짓기 시나리오만 게임과 같은 흐름(컨텍스트 구성기 + `NameFilter` → 요청 관리자 → SLM 생성기 → LM Studio)으로 돌린다. 앞의 검사를 마친 뒤에 돈다.

```bash
./verify.bat --live-name http://127.0.0.1:1234 kanana-1.5-2.1b-instruct-2505
```

- 장면마다 게임처럼 이름 짓기 화면을 열 때의 순서 — 그 도깨비를 미리 읽히고(`PrepareAsync`) 미리 만들기(`PrefetchNamingTemplates`)를 한 뒤 끝나기를 기다려 요청한다. 출처 `미리` 는 미리 만든 대사의 이름 칸을 채운 것이고, 끝에 미리 만든 대사로 바로 답한 수·응답 중앙값(그 자리에서 만든 것과 따로)·미리 만들기에 쓴 시간이 나온다. 견주려면 끝에 `--no-prefetch`.
- 형식 제약(JSON 스키마)은 기본으로 끈다(`--live-store` 와 같다). Kanana 1.5 2.1B 는 켜면 LM Studio 가 HTTP 400 "does not match the expected peg-native format"을 돌려준다. 켜고 보려면 끝에 `--format`.
- 기기의 문법(GBNF, 한 문장으로 끝내기)은 LM Studio 에 닿지 않는다. 그래서 PC 에서는 모델이 두 문장을 써서 한 문장으로 줄이는 다듬기("대사를 다듬어 바로 씀")가 기기보다 잦다.
- 끝에 비율 요약이 나온다: SLM 을 부른 요청 가운데 SLM 대사 비율, 그중 다듬어 쓴 비율, 다시 만든 요청 수, 거른 이유별 건수(다시 만든 앞 시도 포함).

| 번호 | 볼 것 |
|---|---|
| N01~N05 | 처음 지어 줌: 내 것을 닮음(불꽃·향·구름 무늬), 거리 없음, 되풀이(몽몽이) |
| N06·N07 | 닉네임이 든 이름: 친밀하지 않으면 '발굴자', 친밀하면(관리 14번) 닉네임으로 부름 |
| N08~N10 | 새 이름으로 바꿈: 짧음·긺·거리 없음 |
| N11·N12 | 원래 이름으로 되돌림 (name: null · 기본 이름이 옴) — 반가운 인사 없이 원래 이름도 좋다는 말 |
| N13~N16 | 이름의 글자: 영문 'Luna', 숫자 '콩이2', 9자 이름(말풍선 45자 안), 날씨 낱말 '소나기'(서버가 저장하는 이름이라 부름) |
| N17 | 서버가 거절해야 할 '바보'가 옴 — 이름을 부르지 않고 기뻐함 |
| N18 | 같은 이름을 다시 저장 — 반응 없음 |
| N19 | 페르소나 없는 도깨비(서버에 없는 번호 10) — 늘 기본 대사 |
| N20~N25 | 구름결에게 이름을 거듭 바꿔 줌 — 대사가 갈리는지 |
| N26~N28 | 닮지 않은 이름(개굴이·석류동이 도담이, 말발굽 라온) — 도깨비의 것 없이 보통 대사인지 (2026-12-09) |
| E01~E18 | 닮은 이름 (2026-12-09): 아홉 도깨비마다 닮은 이름을 처음 지어 주고(말발굽 횃불이·향산이 연꽃이·구름결 하늘이·밤바다 진주·묘작이 나비·거북이 쿠키·개굴이 올챙이·석류동이 석류알·봉이 리본) 또 닮은 이름으로 바꿔 줌(사또·복숭아·두루미·밤하늘·젤리·돋보기·인절미·손오공·공주님) — 그 도깨비의 생김새·성격("내 까만 옻칠")을 말하는지 |
| R9·R6·R5 | 이름을 지어 준 뒤의 안부 — 이름을 받은 일을 꺼내지 않아야 한다 (예전에 저장된 이름 기억이 있어도) |
| M01~M09 | 지어 준 이름에 반응하는지 (2026-12-08): 페르소나 도깨비마다 보통 이름(거리 없음)을 처음 지어 줌 |
| M10~M12 | 앞 세 도깨비의 이름을 '별가람'으로 바꿈 |
| M13·M14 | 원래 이름으로 되돌림 — 그 이름이나 '이름'이라는 말이 있으면 된다 |
| M15 | 부를 수 없는 이름('바보') — '이름'이라는 말이 있어야 한다 |
| M16~M21 | 구름결에게 같은 이름 '몽실이'를 거듭 처음 지어 줌 — 할 일·첫 낱말이 돌아가며 대사가 갈리는지 |
| C1~C9 | 같은 도깨비의 관리 감사 (견줄 대사) |

- 줄마다 출처(SLM·기본·없음), 대사, 응답 시간, 글자 수, `[바뀐 꼴/거리]`, 기본 대사로 넘어갔으면 그 이유가 나온다. 처음 한 장면의 사용자 메시지(프롬프트)도 보여 준다.
- 검사하는 것은 연결과 흐름이다: SLM 대사가 하나 이상, 띄운 대사에 해로운 말 없음, SLM 대사는 45자 안. 대사가 자연스러운지는 사람이 본다.
- M 장면은 띄운 모델 대사마다 `→ 받은 이름 ○/×  고마워뿐 ○/×` 를 적고, 받은 이름이 없거나 고마워뿐이면 실패로 센다(출력 검사가 지키므로 어긋나면 흐름이 깨진 것). 띄운 대사가 없는 장면(`없음`)도 실패다 — 예전에는 건너뛰어 다른 장면의 통과에 가려졌다 (CodeRabbit 리뷰, E 장면도 같다). 끝에 모델 대사 수·받은 이름을 말한 수·관리 감사(기본 대사 + C 장면)와 90% 넘게 겹친 수·기본 대사로 내려간 수·이름 규칙으로 거른 시도(`NameMissing`·`ThanksOnly`)·서로 다른 대사 수가 나온다. 거른 시도와 기본 대사가 많으면 프롬프트가 이름을 넣게 하지 못하는 것이다.
- E 장면은 띄운 대사마다 `→ 닮은 것 '까만 옻칠' ○/×` 를 적고, 끝에 모델 대사 수·닮은 것을 말한 수와 비율·미리 만든 대사 수·닮은 것을 넣은 기본 대사로 내려간 수·서로 다른 대사 수가 나온다. 띄운 대사(모델·미리·기본)가 닮은 것을 말하지 않거나 이름이 닮음으로 읽히지 않으면(낱말 목록이 바뀌어) 실패다. 닮은 것을 말했는지는 받은 이름을 가린 뒤 닮은 것 전체나 그 도깨비만의 부분으로 본다(`Program.cs` 의 `NamesEchoTrait`) — '모습'·'무늬'처럼 두루 쓰는 말만 말한 대사("나비라는 이름, 내 모습이랑 닮았어!")는 묘작이의 '고양이 모습'을 말한 것으로 세지 않는다 (CodeRabbit 리뷰. 생성기가 받는 기준 `SaysEchoThing` 은 그대로다) — 닮은 이름에는 닮은 것을 말한 대사만 띄우므로(위 "생김새·성격") 어긋나면 흐름이 깨진 것이다. 목록은 `Program.cs` 의 `EchoNameScenes` 이고, 오프라인 검사(`CheckNamingPersonaLooks`)도 모두 닮음인지 본다.
- 닮은 이름만 보려면 `--echo-only` — E 장면만 돌린다(`장면 E`): `./verify.bat --live-name --echo-only`.
- 지어 준 이름에 반응하는지만 보려면 `--react-only` — N·R 장면을 건너뛰고 M 장면과, M 대사와 견줄 관리 감사 C 장면(C1~C9, 모델로 만든다)을 돌린다. 시작할 때 첫 줄에 돌릴 장면(`장면 M·C`)이 나온다. 선택(`--format`·`--no-prefetch`·`--react-only`·`--echo-only`)은 자리와 상관없이 읽고(`--react-only` 와 `--echo-only` 는 돌릴 장면이 겹치지 않아 함께 쓸 수 없다 — 검사 전에 사용법을 보이고 종료 코드 2, CodeRabbit 리뷰), 주소·모델은 `--` 로 시작하지 않는 앞의 두 값이다(빼면 기본값): `./verify.bat --live-name --react-only` 또는 `./verify.bat --live-name http://127.0.0.1:1234 kanana-1.5-2.1b-instruct-2505 --react-only`.

**미리 만든 대사 파일·쓴 만큼 다시 만들기를 실제 모델로 보기 (`--live-store`)** — `run.py` 는 요청 관리자를 거치지 않아 이 흐름을 보여 주지 못한다. 형식 제약은 끈다(`run.py --no-format` 과 같다).

```bash
./verify.bat --live-store http://127.0.0.1:1234 kanana-1.5-2.1b-instruct-2505 3
```

마지막 숫자는 판 1 의 반복 횟수(기본 3)다. 모델이 이야기·끌려갈 때를 뺀 시험 장면과 다음 정화 셋(선명 2일·흐려짐 4일·재봉인 10일 뒤 — 견본 1·5·8일과 날 수가 다르다)을 요청한다.
- **판 1 (처음 설치)**: 빈 파일에서 시작해 미리 만들고, 반복해 요청한다. 반복 사이에는 쓴 만큼 다시 만들기가 끝나기를 기다린다(게임에서 사용자가 다음에 누를 때까지 비는 시간). 끝에 파일(`Verify~/bin/live_npc_lines.txt`)에 쓴다.
- **판 2 (앱을 다시 켬)**: 새 요청 관리자로 그 파일을 읽고 한 번 더 요청한다.
- 볼 것: 판마다 "파일에서 읽은 칸 있는 대사 n개", "미리 만들기 …ms, 모델 n번"(판 2 는 거의 0번이어야 한다), 반복마다 "미리 만든 대사 적중 x/y"와 "쓴 만큼 다시 만들기 … 모델 n번"(쓴 수만큼), 줄 끝의 `[칸 채움: 날수]`(정화 대사의 날 수를 채워 씀). 끝에 판 1·판 2 적중률 요약.

**하는 일**
1. `run.py` 로 프롬프트 시험의 13장면(이야기 5장면은 프롬프트가 없다) 프롬프트를 뽑아 기준으로 저장한다 (`bin/expected_prompts.json`). 형식 설명이 없는 기본값과 있는 값(`--no-format`) 둘 다.
2. `Runtime/` 의 코드를 C# 5로 컴파일한다 (`bin/verify.exe`).
3. 검증한다. 마지막 줄이 `모두 통과` 면 성공이고, 실패하면 항목과 함께 종료 코드 1을 낸다.

**검증하는 것**

| 대상 | 내용 |
|---|---|
| 데이터 | `Runtime/Resources/Npc/` 의 사본 셋이 원본과 같은지, 9종 모두 실화 3개와 이야기 대사 3개가 짝이 맞는지, 이야기 대사 70자 이하 |
| 규칙 기반 생성기: 장면 | 45장면을 6번씩 돌려 기대 행동을 고르는지, 대상이 맞는지, 대사가 있는지, 바로 앞 대사를 반복하지 않는지 |
| 규칙 기반 생성기: 규칙 | 안부 세 가지 변형, 단골 기준, 도깨비 성향, 페르소나 없는 도깨비, 실패 결과(없는 요청·후보 없음·취소) |
| 실화 이야기 | 번호 없이 네 번 들으면 처음 세 번이 모두 다르고 네 번째에 처음 것으로 돌아오는지, `story_index` 를 따르는지, 페르소나 없는 도깨비는 자료 문장 그대로인지, 돌리기 기록 저장·복원 |
| 공통 금칙어 | 걸러야 할 말(옛 퉁명한 대사, 욕설, 띄어 쓴 욕설)은 걸리고 정상 대사('새끼 참새', '심심해 죽겠어', '여기 놓으면')는 통과하는지, 기본 대사·예시 대사 전부가 통과하는지 |
| 출력 검사 | JSON(잡글·생각·코드 블록 걷어 내기, 깨진 JSON), 후보 포함(행동·대상·행동과 대상의 짝), 빈 대사, 줄바꿈(이스케이프·날것), 길이 경계(40/41 · 25/26자), 문장 단위 자르기(여러 문장 남기기, `…`·`...` 는 문장 끝 아님, 닫는 따옴표, 물결, 잘라 낸 뒤 금칙어), 토큰 한도에서 끊긴 출력(끝난 문장까지만, 끝난 문장이 없으면 TooLong, 대상 칸에서 끊김), 결과 Note, 장면별 길이 제한이 `run.py` 판정과 같은지, Gemma가 실제로 낸 대사 |
| 실화 되돌리기 | 표로 되돌리기(처음 고른 것 · 다시 고른 것의 원래 자리 · 그사이 고른 다른 실화는 그대로 · 그 뒤에 다시 들려줬으면 그대로 · 두 번 되돌리기), `Finish` 가 띄움/못 띄움에 따라 기억을 돌려주거나 되돌리는지, 화면 종료(CancelAll)와 같은 도깨비의 새 요청으로 버려진 이야기가 다음에 다시 나오는지 |
| 컨텍스트 구성기 | 선택지별 후보, 안부 우선순위(흐려짐·재봉인 → 3일 안 관리(관리 뒤 2일부터는 지난 대화가 먼저) → 지난 대화 → 평소)와 상황 문장, 오늘·어제·이틀 전 표현, 같은 기억 연달아 꺼내지 않기, 꺼냈음 표시·오래된 기억부터·꺼낸 뒤 한 번 쉬기(흐려짐·최근 관리 안부도 쉼으로 침, 못 띄우면 표시 안 함)·지난 대화 다음 안부 미리 만들기, 7일 넘은 기억 빼기, 관리 결과와 "오랜만에", 실화 0→1→2→0과 기억 요약(이야기 요청에는 기억을 넣지 않음), 페르소나 없는 도깨비의 realStory 나누기, 손님은 관람만·선명도 없음, 대표 상황 11개가 프롬프트(영어 값 없음, 이야기는 프롬프트 없이 정해진 대사)와 기본 대사까지 이어지는지, 기본 대사와 문턱값이 같은지 |
| 요청 관리자 | 가짜 모델로: 그 자리 생성이 실패하면 까먹은 말(2026-12-09 — 다시 만들지 않음·검사 실패·오류·시간 초과, 잇달아 실패하면 다른 끝, 정화 부탁 장면·SLM 꺼짐·`ForgetOnFailure` false 는 기본 대사, 미리 만들기는 2번까지, 장면마다 까먹은 말/기본 대사가 `run.py` 와 같음 — 고침마다 끄면 실패), 이야기는 SLM 없이 정해진 대사, 기본 대사로 대신하는 여섯 경우(모델 미준비·SLM 꺼짐·모델 없는 빌드·검사 실패·페르소나 없음·오류/예외), 잘라 낸 SLM 대사의 Note, 시간 초과(취소를 무시하는 런타임도 기다리지 않음), 버리는 경우(화면 닫기·이미 취소·새 요청으로 밀림·NPC 전환·전체 취소·후보 없음), 다른 도깨비끼리는 안 밀림, RequestId·InteractionId, 미리 읽기(그 도깨비의 시스템 메시지, 이어지는 요청과 같음, 페르소나 없음·SLM 꺼짐·모델 없는 빌드면 안 함, 다른 도깨비의 요청·준비·Cancel·CancelAll 이면 멈춤, 같은 도깨비의 요청은 안 멈춤, 실패해도 예외 없음) |
| LM Studio 백엔드 | 가짜 서버로: 요청 본문(시스템·사용자 메시지가 프롬프트와 글자 하나까지 같음, 온도·40토큰(이름 짓기·두 문장 대사는 프롬프트의 한도 80)·생각 끔·JSON 스키마, 설정으로 빼기, 미리 만들기만 온도 0.9·`min_p` 는 정했을 때만), 미리 읽기(1토큰·형식 제약 없음·LastCall 을 덮지 않음), 모델 목록 확인과 미리 올리기, 응답을 고치지 않고 돌려줌, 토큰 수 기록, 오류 메시지(모델 없음·서버 꺼짐·생각만 함·HTTP 오류·JSON 아님), 취소·Unload 취소, 한 번에 하나씩, 요청 관리자까지 이어짐 |
| LLMUnity 백엔드 | 가짜 LLMUnity 와 가짜 Unity 메인 스레드로: 기본 설정(40토큰, 샘플링 — 그 자리 0.7·min_p 0.05, 미리 만들기 0.9·0.1), 미리 만들기의 호출만 `background` 로 넘김, 올리기(설정 전달·미리 데우기·두 번 안 올림), 생성(메시지·문법·토큰·글 그대로·첫 응답 시간), 미리 읽기(같은 시스템 메시지면 건너뜀, 다른 것은 1토큰으로 읽음, 다른 도깨비가 끼거나 생성이 취소되면 다시 읽음), 한 번에 하나씩, 취소(가짜 모델도 LlamaLib 처럼 첫 글자 전의 CancelRequests 에 묶임: 프롬프트를 읽는 중엔 멈추라고 하지 않고 첫 글자가 나오면 보냄·다음 요청도 돌아옴, 생성 단계에선 바로 멈추라고 함, 미리 읽기는 멈추라고 하지 않음, 안 멈추는 모델도 CancelGrace 뒤 돌아옴, 그 생성이 끝나기 전엔 다음 요청을 모델에 보내지 않음, CancelHold 뒤엔 멈춘 모델로 보고 요청을 보내지 않다가 뒤늦게 끝나면 다시 씀, 멈춘 동안 LoadAsync 는 예외·요청 관리자는 '모델이 멈춤' 메모), 내리기(바로 돌아오고 진행 중 취소·읽는 중이면 멈추라고 하지 않고 생성이 끝난 뒤에 Destroy·생성 중이면 멈추라고 한 뒤 Destroy·진행 중인 생성이 있을 때 지우지 않음·그 사이 LoadAsync 는 앞 모델이 실제로 지워지기를 기다림(가짜 모델도 Unity 처럼 지우기를 미뤄, 지워지는 중에 새로 올리면 잡음 — Unload·올리는 도중 Unload·데우기 실패 모두)·끝나지 않는 생성이면 지우지 않고 다시 올리기는 CancelHold 뒤 실패·메인 스레드가 꺼내기 전에 Unload 되면 생성을 보내지 않음·지우기가 실패하면 다시 올리지 않고 계속 알림·다시 올리기, 시험은 잠·타이머 대신 가짜 모델의 단계 관문(읽는 중·생성 중·지우는 중에 붙잡기)과 신호를 쓰고, 일부러 멈춘 호출은 기한을 두고 기다림), 올리는 도중 내리기, 올리기·데우기 실패, 형식 제약 고르기, 요청 관리자까지, **LLMUnity 호출이 모두 메인 스레드에서** |
| 처음 깨어남 (S-9) | 입력 `awaken` 의 후보(`thank_awaken` 하나), 모델·프롬프트·미리 만들기 없음, 대화 기억 없음, 손님은 후보 없음, 도깨비마다(자료 없는 도깨비 포함) 그 풀에서 고름, 풀의 대사(3개 이상·30자 이하·고마움·지난 일 없음·관리 감사와 다름·덜 나음 풀 없음), 행동 카탈로그(Positive), 카탈로그의 모든 행동에 기본 대사가 있음 |
| 이름 짓기 반응 | 바뀐 꼴(처음·바꿈·되돌림·그대로), 부를 수 있는 이름(금칙어·따옴표·꺾쇠·제어 문자·길이), 기뻐할 거리(닉네임·닮음·되풀이·짧음·긺), 상황 문장·사실(`spirit_name` 만 '받은 이름'으로 프롬프트에)·기억(남기지 않음, 다음 안부에서 꺼내지 않음), 프롬프트(할 일·첫 낱말 돌리기, 시스템 메시지 그대로), 출력 검사(모델이 쓴 이름은 자리 표시로 가려 검사하고 띄울 때 되돌림 — 영문 이름·원래 이름도 통과, JSON 키·행동 ID는 건드리지 않음, 길이는 띄울 대사로, 이름을 넣은 대사로 금칙어·반복, 어색한 말(인사·불러 준 일·설명문·할 일 옮김·이름 잘못 씀)은 이름을 가린 대사로), 모든 도깨비·변형의 기본 대사(이름 없이, 말투·금칙어), 미리 만든 대사(이름·닮은 것 칸, 만든 칸을 다음 칸 만들기가 건드리지 않음, 닮은 것의 조각은 보관하지 않음, 상황별 견본 하나·지금 이름과 같으면 다른 견본, 쓴 상황만 다시 만듦), 요청 관리자 |
| 대사 다양성 (2026-12-09) | `CheckDiversity1209`: 관리 감사의 두 문장(길이에 들면 둘 다·넘치면 예전 한 문장·끊긴 조각은 고르지 않음·고마움 문장이 최근 대사와 같아도 두 문장으로 살림·검사에 걸리는 짝은 버림·모두 같으면 예전처럼 반복), 보관함 뼈대(첫 낱말·꾸밈말만 다른 대사를 넣지 않음 — 칸 있는 대사도, 첫 낱말이 꾸밈말이면 다음 낱말은 남김, 흐려진 안부는 앞 문장을 빼고 견줌, 최근 대사와 덜 겹치는 것부터 꺼냄, 칸 있는 대사는 꽉 차면 가장 겹치는 것을 바꿈·서버 값까지 같은 대사는 이 요청이 쓰는 대사로 찼으면 바꾸지 않음, `MaxPerKey` 0 에서 예외 없음, 파일 읽기는 반복 기준만), LM Studio 본문의 미리 만들기 온도·min_p, '오랜만에' 자리의 말(번호마다 이렇게·오늘·지금, 있는 말·'또' 뒤 피하기, 방문 기록 장면에서도 최근 대사와 같으면 다른 말). 검사마다 예전 동작이면 실패하는 것을 전제로 먼저 확인하고, 고친 곳을 하나씩 되돌려 실패하는 것을 확인했다. 규칙 함수(`thisWay`·`longAbsence`·`noRecord`·`thanks`)는 `run.py` 와 같은 결과인지 예문으로 견준다 |
| CodeRabbit 리뷰 (2026-12-09 minor) | `CheckCodeRabbitMinor1209`: `--react-only`·`--echo-only` 를 함께 주면 오류(자리와 상관없이), 덜 나은 흐려짐을 지난 시간으로(49시간 1분·71시간 59분은 덜 나음·72시간은 아님·서버 시각을 모르면 날짜, 안부·관리 둘 다), 닮은 이름의 다시 만들기를 남은 시간 안에서(가짜 느린 모델: 남은 시간이 넉넉하면 1.5초 창을 넘겨도 두 번·모자라면 한 번·닮은 것 말고 다른 까닭이면 한 번·요청 관리자가 시간을 붙이고 끝나면 지움), '내 연꽃이로'는 받은 이름으로 가림, 닮은 것과 이름을 잇는 말(같은 문장 안에만), 감사 두 문장의 끝맺지 못한 짝은 버림, E 장면 판정 `NamesEchoTrait`('모습'·'무늬'만은 아님·이름 속 글자는 세지 않음·닮음 기본 대사는 모두 통과), `RefusesPairing` 이 짝 거절이 아닌 예외를 다시 던짐. `CheckForgotKind1209` 는 요청 관리자에 늘 검사에 걸리는 가짜 모델을 붙여 실제로 띄운 것(까먹은 말·부탁이 든 기본 대사)을 `run.py` 와 견준다. 고친 곳을 하나씩 되돌려 실패하는 것을 확인했다 |
| 실기기 시험 장면 변환 | `NpcTestScenes` 가 45장면 모두 Verify 와 같은 요청·프롬프트(이야기는 둘 다 없음)·도깨비 번호를 만드는지 |
| SLM 생성기 | 가짜 모델로: 통과하면 Success(Slm), 검사에 걸리면 InvalidOutput + 이유, NotReady · Unsupported(페르소나 없음·이야기) · NoCandidate · Error · Cancelled(요청 전·생성 도중), 모델을 부르지 않아야 할 때 부르지 않는지, 실패 뒤 규칙 기반 대신 |
| 프롬프트 조립기 | 13장면 모두 `run.py` 와 시스템·사용자 메시지(형식 설명 있음·없음)·JSON 스키마가 글자 단위로 같은지 (다르면 몇 번째 글자부터 다른지 보여 준다), 이야기 5장면은 프롬프트가 없는지, **시스템 메시지가 도깨비마다 고정이고 바뀌는 내용(상대 태도·상황·대사 길이·페르소나 칸·기억)이 없는지**, 사용자 메시지가 지금 상대부터인지, 감사·끌어당기기·손님 관람에 맞는 페르소나 칸만 싣는지, 형식 설명이 형식 제약 없을 때만인지, 말줄임표가 거의 없는지, 애착 규칙, `story_index` 가 안 실리는지, 문법, null 경우, 예시 끄기 |

| 실제 모델 출력 모음 (2026-12-10) | `CheckOutputCorpus`: 그동안 실제 모델이 낸 출력 약 6000개(`tools/npc-prompt-test/data/output_corpus.json`)를 모두 `run.py`(`game_verdict`)와 C#(`NpcOutputValidator.Check`)로 판정해 ① 둘이 같은지(통과·띄울 대사) ② 적어 둔 판정과 같은지 본다. 받은 리뷰 약 320건 중 가장 많던 두 갈래 — 규칙을 한쪽만 고쳐 두 구현이 어긋남, 고친 규칙이 다른 정상 대사를 거르거나 바꿈 — 를 예문을 지어 찾기 전에 드러낸다. 규칙을 일부러 바꿔 ②가 실패하면 보여 준 대사들을 확인한 뒤 `cd tools/npc-prompt-test && python update_output_corpus.py` 로 다시 적는다 — 새 시험 결과의 출력도 이때 더한다(`--check` 는 적지 않고 바뀐 판정만 보여 준다). 처음 돌렸을 때 문자열 안의 날 줄바꿈을 `run.py` 만 'JSON 아님'으로 거르던 것을 찾았다 |
| 판을 올렸는가 (2026-12-10) | `CheckContentVersions`: 네 자료(`actions`·`default_lines`·`forbidden`·`personas`)의 판(`contentVersion`)을 뺀 내용 해시를 `Verify~/content_versions.json` 에 적어 두고, 내용이 바뀌었는데 판이 그대로면 실패한다 — 기기의 미리 만든 대사 보관함은 판으로 예전 자료의 대사를 버린다. 판을 올렸으면 `python Verify~/update_content_versions.py` 로 다시 적는다(판을 안 올렸으면 그 스크립트도 거부한다) |

**검사를 늘리려면** `Verify~/Program.cs` 에 `Check(조건, "설명")` 을 더한다. 장면을 늘리려면 `tools/npc-prompt-test/data/scenes.json` 에 장면을 넣으면 두 검사에 모두 들어간다.

**다른 방법**
- .NET SDK를 설치하면 `dotnet new nunit` 으로 테스트 프로젝트를 만들어 같은 코드를 `dotnet test` 로 돌릴 수 있다.
- Unity에 넣은 뒤에는 Unity Test Framework의 EditMode 테스트로 옮길 수 있다. `Runtime/` 코드는 UnityEngine을 쓰지 않아서 그대로 테스트된다.

**이 방법으로 확인하지 못하는 것**
- `NpcContentLoader`(JsonUtility로 읽기). Unity가 있어야 한다. Unity에 넣은 뒤 `FromResources<DefaultLineCatalog>("Npc/default_lines")` 가 도깨비 9 + fallback 을, `PersonaCatalog` 가 9종과 각 `stories` 3개를, `ForbiddenCatalog` 가 묶음 6개를 읽는지 한 번 확인한다.
- LLMUnity 연결부(`Unity/LlmUnityRuntime.cs`)와 실기기 시험 장면(`Unity/NpcDeviceTestRunner.cs`). Unity 와 LLMUnity 가 있어야 컴파일되어 여기서는 확인하지 못한다. Unity 2022.3 + LLMUnity 3.0.3 에서 `JAMKKAEBI_LLMUNITY` 를 켜고 컴파일되는 것(오류 0)은 따로 확인했다. 핵심 동작(`LlmUnityModelBackend`)은 가짜 LLMUnity 로 확인했다. 미리 만들기의 온도·min_p(2026-12-09)도 Verify 는 `LlmUnityOptions` 값과 `ChatOnceAsync` 에 넘어간 `background` 까지만 본다 — 그 값을 LLMAgent 에 넣는 두 줄(`agent.temperature`·`agent.minP`)은 이 파일에 있어 여기서 확인하지 못한다. 모델이 실제로 올라가는지와 기기 결과는 [DEVICE_TEST.md](DEVICE_TEST.md) 순서로 잰다.
- 기기 안에서 도는 모델의 속도·메모리·발열. PC의 LM Studio(Gemma 4 E2B)로는 `--live` 로 18장면을 끝까지 돌려 확인했다: SLM 대사 17/18, 1건(S20)은 79자라 출력 검사에서 걸러져 같은 실화의 기본 대사로 대신, 생각 토큰 0, PC 응답 중앙값 4.2초. **프롬프트 경량화(시스템 메시지 고정·페르소나 칸 고르기·형식 설명 빼기)와 64토큰, 문장 자르기, 이야기 정해진 대사로 바꾼 뒤에는 아직 다시 돌리지 않았다.** 글자 수로는 프롬프트가 24% 줄었고, 시스템 메시지를 다시 읽지 않으면 요청마다 읽는 양이 옛 프롬프트의 27%다.
- 미리 읽기가 실제로 빨라지는지. llama.cpp 의 앞부분 재사용(`cache_prompt`)에 기대며, 실기기 시험에서 같은 도깨비가 이어지면 빨라지는 것으로 보았다. LLMUnity 가 요청마다 같은 슬롯을 쓰는지, 생성이 취소됐을 때 읽은 부분을 남기는지는 [DEVICE_TEST.md](DEVICE_TEST.md) 의 미리 읽기 시간으로 확인한다.
- `SlmTimeout` 기본값(3초)이 맞는지. 실기기에서 첫 응답·전체 생성 시간을 재서 정한다.
- `Grammar`(GBNF)가 실제 llama.cpp에서 받아들여지는지. 모양은 llama.cpp 문법 규칙에 맞췄지만, 런타임에 넣어 보지는 못했다.
