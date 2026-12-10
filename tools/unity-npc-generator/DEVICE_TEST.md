# 실기기 시험 (LLMUnity)

폰 안에서 **Kanana 1.5 2.1B**가 도깨비 대사를 만들 수 있는지, 얼마나 빠른지, 메모리와 발열은 괜찮은지 재는 순서다.
시험 장면(`NpcDeviceTestRunner`)이 프롬프트 시험의 45장면을 폰에서 하나씩 돌려, 결과를 화면에 보여 주고 CSV로 저장한다.
안드로이드 기준으로 썼다. 

## 0. 시작 전에 알아 둘 것

| 항목 | 내용 |
|---|---|
| 모델 | **Kanana 1.5 2.1B Instruct** (카카오, Apache 2.0). 구조가 Llama 라 LLMUnity 3.0.3 의 llama.cpp(b8209)로 올라간다. Gemma 4 E2B 는 이 llama.cpp 가 구조를 몰라 뺐다. |
| 모델 파일 | `kanana-1.5-2.1b-instruct-2505-q4_k_m.gguf` (약 1.5GB). PC 시험(LM Studio)에 쓴 것과 같은 파일이다.<br>주소: `https://huggingface.co/TaeyoungLeeJack/kanana-1.5-2.1b-instruct-2505-Q4_K_M-GGUF/resolve/main/kanana-1.5-2.1b-instruct-2505-q4_k_m.gguf` (공식 GGUF 가 없어 변환본이다. 받기 전에 저장소 페이지에서 파일 이름을 확인한다) |
| 프롬프트 | `PromptAssembler` 가 `run.py` 와 같은 프롬프트를 만든다(2026-11-11 판, `tools/npc-prompt-test/PROMPT_CHANGES.md`). 출력 검사 전에 어미를 말투에 맞게 고치는 단계가 켜져 있다(`NpcOutputValidator.NormalizeSpeech`). |
| 안 되면 | ① 콘솔 로그(`unknown model architecture` 등)를 저장해 알린다. ② 같은 구조인 Mi:dm 2.0 Mini 로 흐름을 먼저 본다. ③ 런타임(LiteRT-LM 등)을 다시 검토한다. |
| 기기 | RAM 6GB 이상 기기부터(8GB 권장). 여유 저장 공간 **2GB 이상**, 첫 실행은 **Wi-Fi**에서 (모델 1.5GB를 받는다). |
| Unity 버전 | 2022.3.16f1 이상 (LLMUnity 3.0.3 요구) |

## 1. 코드 받기

1. 서버 저장소의 `main` 브랜치를 받는다. 시험에 쓰는 것은 아래 두 곳이다.
   - `tools/unity-npc-generator/` — Unity에 넣을 C# 코드와 데이터, 이 문서
   - `tools/npc-prompt-test/data/scenes.json` — 시험 장면 18개
2. **이 저장소가 원본이다.** Unity 프로젝트에 복사한 파일을 직접 고치지 않는다. 고칠 것이 있으면 원본을 고치고 다시 복사한다 (두 곳이 달라지면 PC 시험 결과와 비교할 수 없다).

## 2. Unity 프로젝트 준비 (한 번만)

게임 프로젝트를 건드리지 않게 **시험용 새 프로젝트**에서 한다.

1. **빌드 모듈 설치**: Unity Hub → 설치된 에디터 → 모듈 추가 → **Android Build Support** (OpenJDK, Android SDK & NDK Tools 포함)
2. **새 프로젝트**: Unity Hub → New project → 3D 템플릿 (예: `NpcTest`)
3. **LLMUnity 설치**
   - PC에 **Git**이 설치돼 있어야 한다 (Package Manager가 git 주소로 받을 때 쓴다).
   - Window → Package Manager → `+` → Add package from git URL → 아래 주소. 우리 코드는 3.0.3의 API로 짰으므로 **버전을 고정**한다.
     ```
     https://github.com/undreamai/LLMUnity.git#v3.0.3
     ```
   - 설치 직후 LLMUnity가 엔진 라이브러리를 따로 내려받는다. 그동안 LLM 컴포넌트의 칸이 회색으로 막혀 있다 ("Setup Library" 진행 막대). 끝날 때까지 기다린다.
4. **우리 코드 넣기** — `tools/` 아래에서 Unity 프로젝트의 `Assets/` 아래로 복사한다.

   | 가져올 것 | 넣을 곳 |
   |---|---|
   | `unity-npc-generator/Runtime/*.cs` (19개) | `Assets/Scripts/Npc/` |
   | `unity-npc-generator/Unity/*.cs` (2개) | `Assets/Scripts/Npc/Unity/` |
   | `unity-npc-generator/Runtime/Resources/Npc/*.json` (4개) + `npc-prompt-test/data/scenes.json` | `Assets/Resources/Npc/` |

   Windows (PowerShell, 첫 줄 두 경로는 자기 것으로 바꾼다):
   ```powershell
   $proj = "C:\UnityProjects\NpcTest"; $src = "C:\jamkkaebi-server\tools"; New-Item -ItemType Directory -Force "$proj\Assets\Scripts\Npc\Unity", "$proj\Assets\Resources\Npc" | Out-Null; Copy-Item "$src\unity-npc-generator\Runtime\*.cs" "$proj\Assets\Scripts\Npc\"; Copy-Item "$src\unity-npc-generator\Unity\*.cs" "$proj\Assets\Scripts\Npc\Unity\"; Copy-Item "$src\unity-npc-generator\Runtime\Resources\Npc\*.json" "$proj\Assets\Resources\Npc\"; Copy-Item "$src\npc-prompt-test\data\scenes.json" "$proj\Assets\Resources\Npc\"
   ```
   Mac (터미널):
   ```bash
   proj=~/UnityProj/NpcTest; src=~/jamkkaebi-server/tools; mkdir -p "$proj/Assets/Scripts/Npc/Unity" "$proj/Assets/Resources/Npc" && cp "$src"/unity-npc-generator/Runtime/*.cs "$proj/Assets/Scripts/Npc/" && cp "$src"/unity-npc-generator/Unity/*.cs "$proj/Assets/Scripts/Npc/Unity/" && cp "$src"/unity-npc-generator/Runtime/Resources/Npc/*.json "$src"/npc-prompt-test/data/scenes.json "$proj/Assets/Resources/Npc/"
   ```
   - **`.cs` 와 `.json` 만 복사한다.** `.asmdef` · `.meta` · `package.json` 은 패키지로 참조할 때 쓰는 것이라 복사하지 않는다 (패키지로 참조하는 방법은 [README.md](README.md) 의 "Unity에 넣기").
   - **`Verify~/` 폴더는 넣지 않는다.** Unity 밖에서 쓰는 검사 프로그램이라 넣으면 컴파일 오류가 난다.
   - **`Resources` 폴더 이름은 그대로** 둔다. 코드가 `Resources.Load("Npc/…")`로 읽는다.
5. **심볼 켜기**: Edit → Project Settings → Player → Other Settings → Script Compilation → Scripting Define Symbols 에 `JAMKKAEBI_LLMUNITY` 를 넣고 Apply.
   - **대문자 그대로** 쓴다. 대소문자가 다르면 LLMUnity 연결부가 통째로 빠진 채 컴파일된다 (오류도 안 난다).
   - 플랫폼 탭마다 따로 저장된다. **PC 탭**(에디터 시험)과 **Android 탭**(폰 빌드)에 각각 넣는다.
6. **컴파일 확인**
   - Window → General → Console 에서 **빨간 줄 0개**면 성공이다.
   - 심볼이 정말 켜졌는지: `Assets/Scripts/Npc/Unity/LlmUnityRuntime.cs` 9번째 줄 `{` 아래에 `이건_일부러_넣은_오류;` 를 넣고 저장 → **빨간 줄이 생기면 켜진 것**이다. 확인 뒤 그 줄을 지운다.
7. **모델 등록**
   - 빌드에 넣지 않을 장면(예: `ModelSetup`)을 하나 만들고, 빈 게임 오브젝트에 LLM 컴포넌트를 붙인다.
   - LLM 컴포넌트의 모델 관리자에서 **Download model** → 0단계의 모델 주소를 넣는다. 에디터 시험에 쓰려고 PC에도 1.5GB를 받는다(LM Studio 폴더의 같은 파일을 Load model 로 골라도 된다). 등록된 파일 이름(`kanana-1.5-2.1b-instruct-2505-q4_k_m.gguf`)을 확인한다.
   - **Download on Build** 를 켠다. 1.5GB를 앱에 넣지 않고 폰에서 첫 실행 때 받는다. 주소로 등록해야 이 기능이 쓸 주소를 안다.
8. **시험 장면 만들기**
   - 새 장면 `NpcDeviceTest` → 빈 게임 오브젝트 → `NpcDeviceTestRunner` 컴포넌트를 붙인다. 카메라도 하나 둔다.
   - Inspector 값:

     | 칸 | 값 | 설명 |
     |---|---|---|
     | Backend | `LlmUnity` | 폰 안 모델 |
     | Model File | `kanana-1.5-2.1b-instruct-2505-q4_k_m.gguf` | 7번에서 등록한 이름 그대로 |
     | Gpu Layers | `-1` | 자동 (안드로이드는 0 = CPU, iOS는 99) |
     | Threads | `-1` | 모든 코어. 느리면 4로 바꿔 비교 |
     | Grammar | `Gbnf` | 형식 오류가 많으면 `JsonSchema` → `None`. Kanana 는 LM Studio 에서 JSON 스키마 형식 제약을 켜면 오류가 났다(PC 시험은 `--no-format`). LLMUnity 의 GBNF 는 다른 경로라 여기서 처음 확인한다 |
     | Slm Timeout Seconds | `30` | 처음엔 넉넉히 둬서 실제 걸리는 시간을 잰다. 3초로 두면 느린 기기는 다 기본 대사로 넘어가 시간을 못 잰다 |
     | Repeat | `4` | 장면마다 반복 횟수. 반복마다 곁들일 거리가 바뀐다(거리 4개). PC 시험과 같게 4 |
     | Prepare System Prompt | 켬 | 장면마다 요청 전에 그 도깨비의 시스템 프롬프트를 미리 읽힌다(게임에서 탭해 확대할 때처럼). 미리 읽기 시간은 따로 재고, 요청 시간에는 사용자 메시지 읽기와 대사 쓰기만 남는다. 끄면 예전처럼 요청 시간에 섞인다 |
     | Auto Start | 켬 | 켜지자마자 시험 시작 |
     | 데이터 칸 5개 | 비움 | 비우면 `Resources/Npc/` 에서 읽는다 |

   - 값을 바꾼 뒤 **장면을 저장**한다 (Ctrl/Cmd + S). Play 중에 바꾼 값은 Play를 끄면 되돌아간다.
   - Build Profiles(또는 Build Settings)의 Scene List 에는 이 장면만 넣는다.

## 3. 에디터(PC)에서 먼저

1. `NpcDeviceTest` 장면에서 Play 를 누른다.
2. 화면에 "모델 올림 …ms" 가 나오고 장면별 대사가 이어지면 성공이다. CSV 경로는 시험을 시작할 때 나오고, 장면마다 한 줄씩 이어 쓴다(중간에 실패하거나 앱이 꺼져도 그때까지의 줄은 남는다). 끝나면 "=== 요약 ==="이 나온다.
   - 이야기 듣기 5장면(S10 · S11 · S18 · S19 · S20)은 AI 를 쓰지 않고 정해진 이야기 대사가 나온다(출처 "정해진"). 그래서 SLM 대사는 13장면 중 몇 개인지로 센다.
   - 장면 줄의 "미리 읽기 …ms" 가 시스템 프롬프트를 읽는 시간이다. 같은 도깨비가 이어지는 장면(S03→S04, S05→S06 등)은 0 에 가까워야 한다.
3. **"모델 올리기 실패"** 가 나오면 콘솔 로그를 본다. `unknown model architecture` 같은 말이 있으면 0단계의 "안 되면"으로 간다. **폰으로 넘어가지 말고** 콘솔 로그를 저장해 알린다.
4. 비교하고 싶으면 Backend 를 `LmStudio`(Lm Studio Model = `kanana-1.5-2.1b-instruct-2505`, Lm Studio Json Schema 끔)로 바꿔 PC의 LM Studio 결과와 나란히 본다.
5. 장면 줄 끝의 메모에 "대사를 다듬어 바로 씀 ('고치기 전' → '최종 대사')"이 붙으면 모델이 쓴 대사를 다듬어(어미·'오랜만'·호칭·한 문장 줄이기) **다시 만들지 않고 바로** 띄운 것이다. 요약에 "다듬어 바로 씀 n건"으로 센다. 다시 만든 것은 "앞 시도 n번 거름"으로 따로 적힌다.

### Unity 없이 PowerShell 에서 (LM Studio)

같은 흐름(파일 읽기 → 미리 만들기 → 장면마다 미리 읽기·서버 값 바꿔 요청·장면 사이 쉬기)을 Verify 로 돌린다. 검사는 건너뛰고 바로 시작한다. LM Studio 서버를 켜고 모델을 올린 뒤 `Verify~` 폴더에서:

```powershell
.\verify.bat --device --repeat 4 --gap 30 --fresh
```

- 옵션: `--url` `--model` `--repeat` `--gap`(장면 사이 쉬는 초, 기본 0) `--idle`(PrefetchIdleDelay 초, 기본 3 — 예전 결과와 비교하려면 `--idle 10 --no-adaptive-idle`: 기기 속도 맞춤이 켜져 있으면 10 을 줘도 빠른 PC 에서는 1~3초로 줄어든다) `--switch-idle`(PrefetchSwitchIdleDelay 초 — 다른 도깨비의 작업 전에 쉬는 시간, 기본 30) `--seed`(주면 매번 그 seed) `--fresh`(npc_lines.txt 를 지우고 처음 설치처럼) `--per-scene` `--no-prefetch` `--no-store` `--no-refill` `--no-prepare` `--same-server-values`. 전체는 `Verify~/DeviceRun.cs` 맨 위.
- CSV·로그·npc_lines.txt 는 `Verify~/bin/device/` 에 생긴다. CSV 열은 기기 시험과 같고, 첫응답ms·메모리MB 는 -1 이다. 맨 끝 `생각중ms` 는 요청이 "음..."(`NpcRequestManager.ThinkingLine`)을 알린 때(요청을 보낸 때부터)이고, 모델을 기다리지 않은 요청(미리 만든 대사·정해진 대사·기본 대사)은 -1 이다 (2026-11-27). Ctrl+C 로 멈춰도 그때까지의 줄과 대사 파일은 남는다.
- 요약에 반복별 적중, 메모에 Repeated 가 적힌 장면 수, 미리 읽기 시간(앞 장면과 같은 도깨비 / 바뀜)이 따로 나온다.
- 기억 장면(S14)은 기기 시험 화면과 이 모드 모두 게임처럼 돈다(`NpcTestMemory`, 2026-11-24): 반복마다 기억을 남기고 꺼냈음을 표시한다. 기억이 하나라 반복 1은 지난 대화(`recall_talk`), 반복 2부터는 평소 안부(`answer_status`)다. CSV 의 요청서버값 칸에 "기억: 지난 대화 꺼냄 (꺼냈음 표시)" · "기억: 평소 안부 (꺼낸 뒤 한 번 쉼 표시)"가 적힌다. 처음 미리 만들 때 그다음 평소 안부도 함께 만든다.
- 기기와 다른 점: LM Studio 는 같은 도깨비가 이어져도 미리 읽기 때 1토큰을 다시 부르므로 그 시간이 0 은 아니다(짧은 호출 한 번). 수 초가 걸리면 뒤에서 만들던 대사 뒤에 줄을 선 것이다. seed 는 `--seed 0` 이 고치기 전 LLMUnity, 생략이 고친 뒤와 같은 상황이다.

## 4. 안드로이드 폰

1. **폰 준비**
   - 설정 → 휴대전화 정보 → 소프트웨어 정보 → **빌드번호를 7번** 누르면 개발자 옵션이 생긴다.
   - 개발자 옵션 → **USB 디버깅**을 켠다.
2. **PC와 연결** (둘 중 하나)
   - **USB**: 데이터가 되는 케이블로 꽂고, 폰 잠금을 푼 상태에서 "USB 디버깅 허용" → **항상 허용**. 팝업이 안 뜨면 폰 알림창의 USB 설정을 "파일 전송"으로 바꾸거나, 충전 전용 케이블인지 의심한다.
   - **무선 (Android 11 이상, PC와 폰이 같은 Wi-Fi)**: 개발자 옵션 → **무선 디버깅** 켜기 → "페어링 코드로 기기 페어링" 화면의 `IP:포트`와 6자리 코드로 `adb pair IP:포트` → 무선 디버깅 화면 위쪽의 **다른** `IP:포트`로 `adb connect IP:포트`. 학교 Wi-Fi처럼 기기끼리 통신을 막는 곳에서는 안 될 수 있다.
3. **adb**: Unity가 함께 깐 것을 쓴다.
   - Windows: `<Unity 에디터 폴더>\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe`
   - Mac: `/Applications/Unity/Hub/Editor/<버전>/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb`
   - 경로가 다르면 Unity Hub → Installs → 에디터의 ⚙ → **Show in Finder/Explorer** 로 설치 폴더를 열어 `PlaybackEngines/AndroidPlayer/SDK/platform-tools` 를 찾는다.
   - `adb devices` 로 폰이 `device` 로 보이면 된다. `unauthorized` 면 폰에서 허용을 누른다.
4. **빌드 설정**: Android 플랫폼으로 전환(Switch Platform). Player Settings → Other Settings 에서
   - Scripting Backend: **IL2CPP**
   - Target Architectures: **ARM64** 만
   - Internet Access: **Require** (모델 내려받기)
   - Package Name: 적어 둔다 (예: `com.DefaultCompany.NpcTest`). CSV를 가져올 때 쓴다.
   - Scripting Define Symbols(Android 탭)에 `JAMKKAEBI_LLMUNITY` 가 있는지 다시 본다.
4. **Build And Run** 을 누른다. 앱이 폰에 깔리고 켜진다.
5. **첫 실행**: 모델을 내려받는다(약 1.5GB, Wi-Fi에서). 화면에 "모델 내려받는 중 n%"가 나온다. 받는 동안 화면이 꺼지지 않게 둔다. 두 번째 실행부터는 받지 않는다.
6. **결과 보기**
   - 폰 화면에 장면별 결과와 요약이 나온다.
   - 실시간 로그: `adb logcat -s Unity` (`[NPC시험]` 으로 시작하는 줄이 시험 결과다)
   - CSV 가져오기 (파일 이름 `npc_device_test_날짜_시각.csv`):
     ```bash
     adb pull /storage/emulated/0/Android/data/<패키지 이름>/files/ ./DeviceResults/
     ```
7. **발열 보기**: 시험이 도는 동안
   ```bash
   adb shell dumpsys thermalservice
   ```
   Thermal Status 가 0(정상)에서 올라가는지 본다. 배터리 온도는 `adb shell dumpsys battery` 의 temperature(0.1도 단위).
8. **메모리**: 화면의 "메모리 최대 …MB (앱 전체, 모델 포함)" 를 적는다.
9. **설정을 바꿔 다시 재기**: 6단계 표를 보고 Threads(4), Grammar(`JsonSchema` → `None`)를 바꿔 다시 빌드해 비교한다. 바꾼 값은 기록표 비고에 적는다.
10. **(선택) LLMUnity로 모델이 안 뜰 때 흐름만 보기**: 폰이 PC의 LM Studio를 쓰게 해서 화면·요청 흐름을 먼저 확인할 수 있다. **이때 잰 속도는 PC 속도라 폰 성능 기록으로 쓰지 않는다.**
    - PC의 LM Studio에서 서버를 켜고 "Serve on Local Network"를 켠다. 폰과 PC는 같은 Wi-Fi에 둔다.
    - `NpcDeviceTestRunner` 의 Backend = `LmStudio`, Lm Studio Url = `http://<PC 내부 IP>:1234`, Lm Studio Model = `kanana-1.5-2.1b-instruct-2505`, **Lm Studio Json Schema = 끔**(기본값). Kanana 는 LM Studio 에서 JSON 스키마 형식 제약을 켜면 오류가 난다. 끄면 형식 제약 없이 프롬프트에 출력 형식 설명을 싣는다(PC 의 `run.py --no-format` 과 같은 조건). Grammar 칸은 LLMUnity 에만 쓰인다.
    - 연결이 막히면 Player Settings → Other Settings → Allow downloads over HTTP 를 Always allowed 로 바꿔 본다.


## 6. 결과로 정할 것

| 정할 것 | 어떻게 |
|---|---|
| 시간 초과(`SlmTimeout`, 지금 3초) | 요약의 "SLM 전체 시간 90%" 값을 본다(미리 읽기를 켰으면 시스템 프롬프트는 이미 읽힌 뒤의 시간이다). 대사가 늦게 뜨면 어색하므로, 90% 값이 3초 안팎이면 그 값에 여유를 조금 더한다. 훨씬 길면 그 기기는 SLM을 끈다. |
| 시스템 프롬프트 상태 저장(`SaveSystemState`) | 앱을 한 번 실행해 도깨비마다 미리 읽기를 마친 뒤 앱을 완전히 끄고 다시 켠다. 같은 도깨비를 처음 탭했을 때 미리 읽기 시간이 첫 실행보다 크게 줄고 `LastPrepareRestored` 가 true 여야 한다. 안 줄면 LlamaLib 의 `SaveSlot/LoadSlot` 이 캐시를 안 남기는 것이다(README 의 "시스템 프롬프트 상태 저장" 참고). 한 판 안에서도 CSV 의 `기억` 열이 반복 2부터 `미리읽기 되살림` 이어야 하고, 그 장면의 미리읽기ms 가 수백 ms 안쪽, 첫응답ms 가 되살리지 않은 판과 비슷해야 한다. 기기 시험 화면의 `saveSystemState` 를 끈 판과 나란히 비교한다. |
| 미리 읽기가 먹히는지 | 요약의 "시스템 프롬프트 미리 읽기" 와, 같은 도깨비가 이어진 장면의 미리 읽기 시간이 0 에 가까운지 본다. 이어진 장면도 오래 걸리면 LLMUnity 가 앞부분을 다시 쓰지 않는 것이다. Prepare System Prompt 를 끄고 같은 장면의 전체 시간과도 비교한다. |
| 어미 고침 | 요약의 "어미 고침 n건"과 CSV 메모의 고치기 전 대사를 본다. 고친 대사가 어색하면(예: "…드리오") 그 예를 알린다. 고쳐도 남은 어미는 "기본 대사로 대신: … SpeechMismatch"로 나온다. |
| 문장 자르기 | 요약의 "문장 잘라 씀 n건" 과 CSV 메모의 "긴 대사를 문장 단위로 잘라 씀 / 토큰 한도에서 끊긴 대사" 를 본다. 끊긴 대사가 많으면 `MaxTokens`(기본 40)를 조금 늘린다. 두 문장까지 쓰는 대사(관리 감사·지난 대화)와 이름 짓기 반응은 GBNF 일 때 이미 80(`PromptAssembler.TwoSentenceMaxTokens` · `NamingMaxTokens`)이다. |
| SLM 을 끌 기기(`SlmEnabled`) | 모델을 못 올렸거나, 앱이 꺼졌거나(메모리), 90% 값이 너무 긴 기기. 기기 RAM(`SystemInfo.systemMemorySize`) 같은 기준으로 묶는다. |
| 형식 제약(Grammar) | "기본 대사로 대신" 이유에 `InvalidOutput NotJson` 이 많으면 Grammar 를 `JsonSchema`, 그다음 `None` 으로 바꿔 다시 잰다. |
| 스레드 수 | Threads `4` 와 `-1` 중 빠른 쪽을 적는다. |
| 대사 품질 | CSV 의 대사를 `tools/npc-prompt-test` 의 채점표 방식으로 본다. |

## 7. 기록과 돌려줄 것

기기마다 한 줄씩 채운다. 설정을 바꿔 다시 쟀으면 줄을 하나 더 쓰고 비고에 바꾼 값을 적는다.

| 기기 | RAM | 모델 올리기(ms) | SLM 대사 (x/52) | 미리 읽기 중앙값 / 최대 | 전체 시간 중앙값 / 90% | 첫 응답 중앙값 | 메모리 최대 | 발열 | 비고 |
|---|---|---|---|---|---|---|---|---|---|
| 예: Galaxy S2x | 12GB | | | | | | | | Kanana Q4_K_M, Threads -1, Grammar Gbnf, 미리 읽기 켬, Repeat 4 |

시험이 끝나면 아래를 모아서 넘긴다.
- 위 기록표 (기기 이름, Threads 값 포함)
- 기기별 CSV 파일 (`npc_device_test_…csv`)
- 화면의 "=== 요약 ===" 부분 (사진이나 로그)
- 실패했으면 그때의 로그 (`adb logcat -s Unity` 출력, 에디터면 콘솔 로그)

**참고: S22 결과에서 본 것**
- 대사를 만든 장면(출처 `SLM` 4개)은 첫 응답까지 72~111초, 그 뒤 대사를 쓰는 데 6~11초였다. **느린 원인은 프롬프트 읽기**다.
- 같은 도깨비가 연달아 나온 장면(S03→S04, S05→S06)은 뒤 장면이 43~50초로 절반쯤 빨랐다. 앞 장면에서 읽은 시스템 프롬프트를 다시 쓴 것으로 보인다.
- 이야기 장면(S10, S11, S18~S20)은 모두 120초 안에 끝나지 않았다.

## 문제가 생기면

| 증상 | 원인과 할 일 |
|---|---|
| "모델 올리기 실패", 로그에 `unknown model architecture` | LLMUnity 안의 llama.cpp 가 이 모델을 모른다. 0단계의 "안 되면"으로. |
| 앱이 켜지자마자 또는 모델을 올리다 꺼짐 | 메모리 부족. iOS는 Increased Memory Limit 를 넣었는지 본다. 더 작은 양자화(Q3)나 더 작은 모델로 비교한다. |
| 모델 내려받기가 멈추거나 실패 | Wi-Fi와 여유 저장 공간(2GB 이상)을 본다. 7번에서 모델을 **주소로** 등록했는지, Download on Build 를 켰는지 본다. |
| 모든 장면이 `NotJson` | 형식 제약 문제. Grammar 를 `JsonSchema` → `None` 으로 바꿔 본다. `None` 이면 시험 장면이 프롬프트에 출력 형식 설명을 싣는다(`PromptOptions.DescribeFormat`). |
| 모든 장면이 시간 초과 | Slm Timeout Seconds 를 늘려 실제 시간을 잰다. iOS는 Gpu Layers 99, 안드로이드는 Threads 4 를 시험한다. |
| "JAMKKAEBI_LLMUNITY 심볼이 없어…" | 2단계 5번. 그 플랫폼 탭에 **대문자로** 넣었는지 본다. |
| "데이터가 없다" | 2단계 4번. `Assets/Resources/Npc/` 에 JSON 5개(scenes 포함)가 있는지 본다. |
| 컴파일 오류 `The type or namespace name 'LLMUnity' could not be found` | LLMUnity 가 설치되지 않았거나, 우리 스크립트가 다른 asmdef 안에 있어 LLMUnity 를 못 본다. asmdef 가 있으면 LLMUnity 참조를 추가한다. |
| 컴파일 오류 `'LLM' 또는 'LLMAgent' does not contain a definition for …` | LLMUnity 버전이 3.0.3 이 아니다. 3.0.3 으로 고정해 다시 설치한다. |
| 컴파일 오류가 `Program.cs`·`System.Web.Script` 쪽에서 남 | `Verify~/` 의 파일을 넣었다. Unity 프로젝트에서 지운다. |
| `adb` 를 찾을 수 없음 | 4단계 3번의 Unity SDK 폴더에서 실행하거나, 그 폴더를 PATH 에 넣는다. |

## 미리 만들기 흐름 (칸 있는 대사)

`NpcDeviceTestRunner` 의 **미리 만들기** 칸(기본 켜짐)을 켜면 요청 전에 장면마다 대사를 미리 만들어 둔 뒤 요청한다. 게임이 서버 값(시간대·닉네임·방문 횟수)을 받기 전에 한가할 때 만들어 두는 것과 같다.

- 인스펙터: `Prefetch First`(켜기), `Prefetch Per Scene`(상황당 개수, 기본 2), `Prefetch Wait Seconds`(기다리는 최대 시간, 느린 기기는 길게), `Request With Other Server Values`(켜면 요청 때 시간대를 바꾸고 닉네임 '하늘'을 불러 칸 채우기가 되는지 본다).
- 화면·로그: "미리 만들기: …ms, 보관한 칸 있는 대사 n개", 끝에 "미리 만든 대사 적중 x/y".
- CSV 새 열: `미리만든`(O/X), `채운칸`("칸 채움: 시간대·호칭"), `요청서버값`("시간대 낮→저녁, 호칭 하늘"). 출처가 `미리` 인 줄은 모델을 부르지 않아 전체 시간이 0ms 안팎이다. SLM 시간 통계(중앙값·90%)에는 들어가지 않는다.
- 볼 것: 적중률(적중하지 못한 장면은 사유를 `메모`로: 보관함이 비었거나, 칸으로 못 만드는 대사(며칠 전·"아침 일찍")만 나왔거나, 선명도·기억이 달라 열쇠가 다름), 미리 만드는 데 걸린 시간(느린 기기에서 얼마나 걸려야 보관함이 차는지), 칸을 채운 대사가 어색하지 않은지(`채운칸` 열의 대사를 읽는다).
- **미리 읽기 시간 제한 (2026-11-23)**: `Prepare Timeout Seconds`(기본 180초) 안에 시스템 프롬프트 미리 읽기가 안 끝나면 기다리지 않고 요청한다 (모델이 묶여도 시험이 그 장면에서 멈추지 않게). 로그: "… 미리 읽기 시간 초과(180초) → 기다리지 않고 요청", 끝에 "시스템 프롬프트 미리 읽기 시간 초과 n건".
  CSV 새 열 `미리읽기초과ms`: 시간 초과면 기다린 시간, 아니면 비어 있다. 시간 초과인 줄의 `미리읽기ms` 는 -1 이고, 요약의 미리 읽기 중앙값·최대에는 끝난 미리 읽기만 들어간다. 모델이 멈추면(취소한 생성이 끝나지 않음) 메모가 `모델이 멈춤 → 기본 대사` 이고 끝에 경고가 나온다 — 프롬프트 읽기 중 취소 버그가 다시 난 것일 수 있으니 로그를 남긴다.
- **미리 만든 대사 파일 (2026-11-18)**: `Use Line Store`(기본 켜짐)는 시작할 때 `persistentDataPath/npc_lines.txt` 를 읽고 끝날 때 쓴다 — 게임의 로딩 화면과 같다. `Refill After Use`(기본 켜짐)는 띄운 뒤 쓴 만큼 뒤에서 다시 만든다.
  로그: "미리 만든 대사 파일: n개 읽음, …ms", 끝에 "미리 만든 대사 파일에 씀". 같은 기기에서 **두 번째 판**을 돌리면 파일에 있던 것은 다시 만들지 않으므로 "미리 만들기" 시간이 줄고, 파일에 그 상황에 쓸 수 있는 대사가 있으면 첫 요청부터 적중한다 (지난 대사·최근 대사와 겹치는 대사·검사에 걸리는 대사는 쓰지 않아 빗나갈 수 있다).
  페르소나·금칙어·모델을 바꾸면 버전이 달라져 0개를 읽는다(정상). 처음부터 다시 재려면 앱 데이터를 지우거나 `Use Line Store` 를 끈다.
- **쉴 때만 다시 만들기 (2026-11-23)**: 11-23 시험에서 다시 만들기가 쉬지 않고 모델을 붙잡아, 같은 도깨비의 미리 읽기가 0ms 에서 60초 안팎으로 늘었고(미리읽기+전체 평균 21초 → 59초) 적중은 그대로(22 → 24·20건)였다.
  이제 요청·미리 읽기가 끝난 뒤 `Prefetch Idle Seconds`(기본 3초, 게임과 같다 — 11-25 에 10초에서 줄였다. 예전 결과와 비교하려면 10 으로 두고 `Adaptive Idle` 도 끈다 — 켜 두면 대사 하나가 빨리 만들어지는 기기에서 10초가 그보다 짧게 줄어든다) 동안 아무 일이 없어야 뒤에서 새로 만들고, 미리 읽기는 만들던 것을 멈춘다.
  `Scene Gap Seconds`(기본 0)는 장면 사이에 쉬는 시간이다. 0 이면 장면이 쉬지 않고 이어져 **시험 중에는 다시 만들기가 돌지 않는다** — 적중은 시작할 때 만든 것·파일의 것만 센다.
  다시 만들기의 적중을 재려면 `Prefetch Idle Seconds` + 대사 하나 만드는 시간(10~20초)보다 길게 둔다 (예: 30). 쉬는 시간은 CSV 의 시간에 넣지 않는다.
  볼 것: 같은 도깨비가 이어지는 장면(S04·S06·S12·S23·S24·S25)의 `미리읽기ms` 가 다시 0 에 가까운지, 바뀌는 장면은 20초 안팎인지.
- **반복으로 버려지는 대사 줄이기 (2026-11-23)**: 11-18·11-23 시험에서 SLM 실패의 대부분이 `Repeated`(15·16 → 21·26건)였다. 두 가지를 고쳤다.
  ① 생성마다 새 무작위 seed 를 준다 — 예전에는 seed 0 이 늘 같은 seed 로 쓰여 11-18 두 판의 대사가 100줄 모두 같았다. 이제는 **판마다 대사가 달라지는 것이 정상**이다(같은 판을 다시 돌려 똑같은 대사를 기대하지 않는다).
  ② 모델을 부르기 전에 최근 대사·보관한 대사의 첫머리, 그 시나리오에서 최근에 준 첫 낱말과 겹치지 않는 첫 낱말을 고른다.
  볼 것: `메모` 의 `Repeated` 건수(11-23: 21·26건), 특히 S22·S23·S24 탭 인사가 반복 2~4에서 잇달아 `Repeated` 로 기본 대사가 되던 것이 줄었는지. 다른 검사(TooPlain·WrongHistory 등)가 늘지 않았는지도 본다 — 무작위 seed 로 대사가 다양해지면 다른 검사에 걸리는 대사도 섞여 나올 수 있다.
- **모델을 돌린 만큼 적중 늘리기 (2026-11-23)**: 11-23 시험은 뒤에서 쉬지 않고 만들었는데도 적중이 22건(11-18, 다시 만들기 없음)에서 24·20건으로 그대로였다. 원인과 고친 것:
  ① 같은 프롬프트에 늘 같은 대사(seed 0)가 나와, 다시 만든 대사가 이미 띄운 대사와 겹쳐 버려졌다 — 도깨비 8의 탭 인사는 네 판 64번에 서로 다른 대사가 10개뿐이었다. 위의 무작위 seed·첫 낱말 고르기로 고쳤다.
  ② 파일에서 읽은 대사·앞서 만든 대사가 최근 대사와 겹쳐 꺼낼 때 버려질 것인데도 "찼다"고 세어 새로 만들지 않았다 (반복 1의 적중 13 → 8건). 이제 겹치는 것은 버린 뒤 센다.
  ③ 빗나간 상황은 하나 더 채운다. 시험에서 S01·S22·S23·S24 는 요청 때 같은 열쇠(호칭 하늘)라 한 반복에 넷이 같은 보관함을 쓰는데 두 개만 채워 S23·S24 가 늘 빗나갔다.
  재려면 `Scene Gap Seconds` 를 30 안팎으로 둔다(0 이면 시험 중에는 다시 만들기가 돌지 않아 적중은 시작할 때 만든 것만 센다). 볼 것: 반복별 적중(11-23: 8·6·1·9, 12·4·1·3) — 반복 2~4 에서도 줄지 않는지.

## 실기기 시험 기록 정리 (2026-11-16, ver3: S25 FE·Tab S9 두 판 48건)

- 다시 만든 것 12건(25%), 기본 대사로 넘어간 것 2건. 한 번에 통과한 요청은 전체 25.9초, 다시 만든 요청은 37.2초(중앙값)였다. 다시 만들 때마다 10~15초가 더 든다.
- 거른 사유: 길이 초과 3(26자·27자·34자, 제한 25자), 반복 4(같은 장면을 두 판 돌려 생김), 금칙어 '성가' 3, 한 대사 안의 반복 2, 어미 섞임 '뵈' 1, 처음 온 친구에게 '오랜만' 1.
- 고친 것: ① 길이 제한에 5자 여유(`NpcOutputValidator.LengthTolerance`, run.py `LENGTH_TOLERANCE`) — 한두 글자 넘었다고 거르지 않는다. ② 뵙다·뵈다 높임을 반말로 고친다(뵙겠습니다→볼게, 뵈러→보러). 
③ 처음 온 친구(방문한 날이 오늘뿐)에게 한 "오랜만이야"는 "반가워"로, "오랜만에 와 줘서"는 "와 줘서"로 고쳐 살린다. 게임은 첫 시도가 1.5초를 넘으면 다시 만들지 않고 기본 대사로 넘어가므로(`RetryOnlyWithin`), 이렇게 첫 시도에서 살리는 만큼 기본 대사가 줄어든다.
- **남은 한계**: 두 기기 모두 한 번 만드는 데 20초 넘게 걸린다(첫 응답 10~29초 + 쓰기 5~7초). 첫 응답은 사용자 메시지를 읽는 시간이라 규칙으로 줄지 않는다. 
`SlmTimeout` 기본 3초로는 이 기기들에서 늘 기본 대사로 넘어가므로, 이런 기기는 미리 만들기(`Prefetch`)로 대사를 채우거나 `SlmEnabled` 를 끈다.
