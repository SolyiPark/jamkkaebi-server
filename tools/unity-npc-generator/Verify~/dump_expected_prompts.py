"""run.py 의 single 방식 프롬프트를 장면별로 뽑아, C# 프롬프트 조립기와 비교할 기준을 만든다.
정해진 대사를 쓰는 장면(이야기 듣기)은 프롬프트가 없어 넣지 않는다. 형식 제약을 켠 기본값(형식 설명 없음)과
끈 값(--no-format, 형식 설명 있음)을 둘 다 뽑는다.

    python dump_expected_prompts.py <npc-prompt-test 폴더> <출력 json>
"""

import importlib.util
import json
import sys
from pathlib import Path
from types import SimpleNamespace

folder = Path(sys.argv[1]).resolve()
spec = importlib.util.spec_from_file_location("run", folder / "run.py")
run = importlib.util.module_from_spec(spec)
spec.loader.exec_module(run)

args = SimpleNamespace(line_chars=16, max_chars=40, max_sentences=0, format=True)
free = SimpleNamespace(line_chars=16, max_chars=40, max_sentences=0, format=False)
content = run.load_content()
expected = {}
for scene in content["scenes"]:
    if run.is_fixed(scene):
        continue
    persona = content["personas"][scene["relicId"]]
    system, user, schema, _ = run.build_prompts(args, "single", scene, persona, content)
    _, user_free, _, _ = run.build_prompts(free, "single", scene, persona, content)
    expected[scene["id"]] = {
        "system": system,
        "user": user,
        "userFree": user_free,
        # C# 조립기와 같은 모양으로 비교하려고 공백 없이 쓴다
        "schema": json.dumps(schema, ensure_ascii=False, separators=(",", ":")),
    }

# 흐려진 안부의 '며칠 전' 변형(variation 1): 사실을 하나만 싣는다 (2026-11-17)
expected["_askDays"] = {}
for scene in content["scenes"]:
    if run.is_fixed(scene) or not run.needs_ask(scene):
        continue
    persona = content["personas"][scene["relicId"]]
    _, user_days, _, _ = run.build_prompts(args, "single", scene, persona, content, 1)
    expected["_askDays"][scene["id"]] = user_days

# 재봉인에서 한 칸 올라 흐려짐이 된 정령의 안부(마지막 관리 2일 전): 아직 덜 나았다고 말하고 며칠 전 변형을 쓰지 않는다 (variation 0·1)
# 날 수는 앞뒤 공백이 붙은 " 2 " 로 준다 — C# int.TryParse 는 읽고 str.isdigit() 는 못 읽어 갈렸다 (CodeRabbit 리뷰)
expected["_askPartly"] = {}
for scene in content["scenes"]:
    if run.is_fixed(scene) or not run.needs_ask(scene) or run.fact_of(scene, "clarity") != "흐려짐":
        continue
    partly = json.loads(json.dumps(scene))
    partly["facts"] = [f for f in partly["facts"] if f["key"] != "last_care_days_ago"] + [{"key": "last_care_days_ago", "value": " 2 "}]
    persona = content["personas"][scene["relicId"]]
    expected["_askPartly"][scene["id"]] = [run.build_prompts(args, "single", partly, persona, content, v)[1] for v in (0, 1)]

# 지난 시간으로 덜 나은 흐려짐(23시 → 사흘 뒤 0시 1분): 날 수 사실은 날짜로 센 3일이지만 상황 문장이 덜 나은 흐려짐이다 (CodeRabbit 리뷰).
# 날 수로는 덜 나은 흐려짐이 아니어도 상황 문장을 보고 아직 덜 나았다고 말하고 며칠 전 변형을 쓰지 않는다 (variation 0·1)
expected["_askPartlyLate"] = {}
for scene in content["scenes"]:
    if run.is_fixed(scene) or not run.needs_ask(scene) or run.fact_of(scene, "clarity") != "흐려짐":
        continue
    late = json.loads(json.dumps(scene))
    late["event"] = "주인이 안부를 물었다. " + run.PARTLY_RESTORED_EVENT + " 주인에게 마저 닦아 달라고 부탁한다."
    late["facts"] = [f for f in late["facts"] if f["key"] != "last_care_days_ago"] + [{"key": "last_care_days_ago", "value": 3}]
    persona = content["personas"][scene["relicId"]]
    expected["_askPartlyLate"][scene["id"]] = [run.build_prompts(args, "single", late, persona, content, v)[1] for v in (0, 1)]

prompt_count = len(expected)

# 그 자리 생성이 실패했을 때 띄울 것의 종류 (2026-12-09): 정화 부탁 장면은 "기본 대사", 그 밖은 "까먹은 말". C# 은 기본 대사가 고른 행동으로 NpcActions.AsksCare 를 본다
expected["_failureKind"] = {}
for scene in content["scenes"]:
    if run.is_fixed(scene) or not scene.get("candidates"):
        continue
    expected["_failureKind"][scene["id"]] = run.failure_kind(content, scene)

# 자기 기분을 '-어하다'로 남이 보듯 말한 대사 (2026-12-01): 금칙어(설명문 묶음)가 거르는지 run.py 와 C# NpcLineFilter 가 같게 보는지 견준다.
# blocked 가 True 면 걸러야 하는 말. 앞 넷은 실제 시험에서 통과한 대사다
SELF_EMOTION_SAMPLES = [
    ("덕분에 기뻐하며 고마워했어", True),                         # 2026-12-01 21:33 S43 봉이
    ("훨씬 선명해진 모습에 조심스럽게 고마워해.", True),           # 2026-11-17 S09 향산이
    ("개운해, 돌아온 고마워해.", True),                            # 2026-11-18 S09 향산이
    ("네 안부에 반가워하며, 사흘 전 자개 얘기를 떠올렸어.", True),  # 2026-11-16 S14 밤바다 (끝은 '떠올렸어'로 바꿔 이 패턴만 본다)
    ("정말 신나하면서 고마워했어!", True),
    ("관리받아서 행복해했어.", True),
    ("기뻐하고 있어, 고마워.", True),
    ("나 석류 좋아해.", False),
    ("네가 좋아해서 기뻐!", False),
    ("네가 반가워해 줘서 고마워.", False),
    ("다들 반가워했어.", False),
    ("왔구나, 묘작도 속 참새도 반가워해!", False),   # 남(참새)의 감정 — Verify 의 다른 검사 예문
    ("친구가 와서 반가워하며 웃었어.", False),
    ("기뻐! 정말 고마워!", False),
    ("행복했어, 고마워.", False),
    ("미안해하지 마.", False),
    ("궁금했어, 어떻게 지냈어?", False),
    ("기뻐하는 모습 보니 좋다!", False),
    ("덕분에 신나서 고마워!", False),
]
expected["_selfEmotion"] = [
    {"line": line, "want": want, "python": bool(run.forbidden_hits(line, content["forbidden"]))} for line, want in SELF_EMOTION_SAMPLES
]

# 도깨비별 첫 낱말 표 (2026-12-01): C# PromptAssembler.StartersFor 와 목록·순서가 같은지 본다. 페르소나 없는 번호(0·10)는 공통 목록
expected["_starters"] = {
    str(relic): {key: list(run.starter_list(relic, key)) for key in ("tap", "visit", "recall", "faded", "clear")}
    for relic in sorted(set(content["personas"]) | {0, 10})
}

# 말투 다듬기(normalize_speech)를 C# NpcLineChecks.NormalizeSpeech 와 비교할 예문. 2026-11-11 시험에서 어미 검사에 걸린 대사들이다.
# 장면 ID 와 겹치지 않게 '_' 로 시작하는 키에 둔다
SPEECH_SAMPLES = [
    # 문맥으로 보는 오타 '마음에 드러'→'들어' (2026-11-30 Kanana 시험). '드러나다'·'드러내다'는 그대로
    ("반말", "마음에 드러서 기뻐."),
    ("반말", "맘에 드러! 고마워."),
    ("반말", "구름 무늬가 드러나서 좋아."),
    ("반말", "마음에 드러내고 싶어."),
    ("하오체", "안녕하옵니다, 주인님이시라면 공손히 인사드릴까 하옵니다."),
    ("하오체", "안녕하십니까, 주인님께서 부르셨으니 이만 물러가겠습니다."),
    ("하오체", "안녕하옵니까, 주인님."),
    ("하오체", "성실하게 주인님을 모시겠습니다."),
    ("하오체", "안녕하십니다, 수행원입니다."),
    ("하오체", "오셨네요, 반가워요! 조심해요."),
    ("하오체", "이 몸은 주인님의 충직한 수행원이올시다."),
    ("반말", "주인님, 이리 와봐요! 나랑 놀자요!"),
    ("반말", "관리해 주셔서 정말 고마워요!"),
    ("반말", "왜 자꾸 저를 끌고 가요? 심심하지 않게 해 주세요!"),
    ("반말", "주인아, 제 털 좀 봐요. 필요해요?"),
    ("반말", "자개가 참 공들인 것 같지 않나요? 그렇죠?"),
    ("반말", "이거 뭐예요? 아니에요, 고맙습니다."),
    ("반말", "요즘 반짝이는 게 좋아. 주인아저씨는 아니야."),
    ("반말", "주인님, 이거 드세요!"),
    ("반말", "이틀 전 닦아주신 덕분에 선명해졌어요. 가실래요?"),
    ("반말", "안녕하세요, 순찰 나왔습니다! 인사드려요."),
    ("반말", "닦아주시면 좋겠어. 오셨어? 하시는 일 잘 보시고 가."),
    ("반말", "도시는 마시고 주시면 계시는 곳에서 드릴게."),
    ("하게체", "안녕하세요, 전시관을 둘러보시는군요."),
    ("하게체", "좋은 하루 보내세요, 처음 뵙겠습니다."),
    ("하게체", "고맙습니다, 좋은 향이 퍼지듯 기분이 나아지는 것 같네요."),
    ("하게체", "관리해 주셔서 감사합니다. 오늘도 힘내겠습니다."),
    ("하게체", "구경 잘 되나요? 또 오셨습니까?"),
    ("하게체", "전시관 구경은 언제나 즐거운 일이지요."),
    # 2026-11-17: 호칭을 지우다 쉼표가 사라지던 것, 남은 높임, 몸 상태, 권하는 말
    ("반말", "오늘 자개가 정말 예쁘네, 주인님 덕분에 빛이 나요."),
    ("반말", "개운해, 주인님 덕분에 기분이 한결 좋아졌어."),
    ("반말", "점점 흐려져, 주인이 닦아 주시면 좋겠어."),
    ("반말", "고마워, 주인님! 안녕, 주인님, 반가워."),
    ("반말", "와, 아침부터 나를 부르시다니 반갑습니다!"),
    ("반말", "그때 얼마나 공들였는지 보여드릴 수 있어서 뿌듯했어요."),
    ("반말", "편하게 구경해 줘, 오늘도 반갑게 인사해."),
    ("반말", "이틀 전에 관리받아서 몸 상태가 훨씬 더 선명해졌어요. 몸 상태는 좋아."),
    # 2026-11-17 19:43 시험: 존대 잔재(말씀드리다·드렸·여쭈다·모시다·~ㅆ습니다·계시다·뵙다·그러셨)
    ("반말", "주인님, 자개 공들여 만든 거라 말씀드렸죠? 말씀하셨어, 그 말씀 기억해."),
    ("반말", "인사드렸어. 보여드렸어. 여쭤볼게. 모시고 갈게. 기다렸습니다. 계시죠? 그러셨구나."),
    ("반말", "찾아뵈어서 반가워. 주무세요. 뵙고 싶었어. 해 주십시오. 오십시오."),
    ("해요체", "고마워요, 닦아 주셔서 감사합니다."),
    # 2026-11-18: 연달아 붙은 문장 부호는 하나만 ("반가워.!", "하늘아.~", "왔구나.!")
    ("반말", "어서 와! 반가워. 주인님!"),
    ("반말", "안녕! 반가워, 도윤아. 주인님~"),
    ("반말", "왔구나?! 반가워!!"),
    ("반말", "그래... 고마워,!"),
    ("반말", "고마워,... 그래.… 와...! 좋아"),
    ("반말", "별일 없었어...? 음…~ 그래..."),
    # 말줄임을 합친 뒤 드러난 평서 어미의 '?'도 고친다 ("기분이 좋구나...?"→"기분이 좋구나.")
    ("반말", "기분이 좋구나...? 오늘도 반갑구나…? 별일 없었어...?"),
    # 한 문장 안에서 두 글자 이상 같은 낱말은 하나만 남긴다 (drop_repeated_word)
    ("반말", "또 왔네, 다시 왔네!"),
    ("반말", "향로를 닦아줘서 고마워, 정말 고마워! 고마워 정말 고마워."),
    ("반말", "반가워, 또 왔네, 다시 왔네, 반가워! 나는 좋아, 나는 행복해."),
    ("해요체", "또 오셨네요, 다시 오셨네요."),
    # 같은 말일 때만 지운다, 문장 끝은 출력 검사와 같게, 마디 길이는 코드 포인트로 (CodeRabbit 리뷰)
    ("반말", "나는 좋아, 너는 안 좋아. 좋아, 정말 안 좋아."),
    ("반말", "몸이 가벼워。 마음도 가벼워! 고마워… 정말 고마워!"),
    ("반말", "참 고마워, 😀 고마워!"),
    # 2026-11-26 기기 시험(ver8): 첫 낱말 '어서' 뒤에 목록에 없던 어미가 와 금칙어(어서왔)로 버렸다 — 맺는 어미는 "어서 와", 잇는 어미는 "어서 와,"
    ("반말", "어서 왔니?"), ("반말", "어서 왔군, 하늘아!"), ("반말", "어서 왔다니, 반가워!"), ("반말", "어서 왔으니 반가워!"),
    ("반말", "어서 왔잖아!"), ("반말", "어서 왔구먼!"), ("반말", "어서 왔다!"), ("반말", "어서 와라, 하늘아!"), ("반말", "어서 왔는데 반가워."),
    ("반말", "어서 왔지만 반가워."), ("반말", "어서 왔다니!"),
    # 2026-11-26 리뷰 점검: '어서'는 따로 선 낱말만("싶어서"는 두고), 줄바꿈은 삼키지 않는다
    ("반말", "보고 싶어서 왔니?"), ("반말", "어서\n왔어!"), ("반말", "어서 왔다니\n반가워!"),
]
expected["_speechSamples"] = [
    {"label": label, "line": line, "want": run.normalize_speech(line, label)} for label, line in SPEECH_SAMPLES
]
# 2026-12-04: 말 이음 고침(fix_line_flow)이 다듬기 흐름 안에서 같은 결과를 내는지
for line in ["몸이 선명해져서 정말 고마워.", "깨끗하게 닦아주셔서 내 몸이 선명해져 고마워요.", "또 오네, 반가워!", "호호반갑구나", "이번에도 또 와 줘서 고마워!"]:
    expected["_speechSamples"].append({"label": "반말", "line": line, "want": run.normalize_speech(line, "반말")})
# 플레이어를 가리키는 2인칭(너·네가·너를·네 덕분에)을 호칭('발굴자' 또는 닉네임)으로 — 조사는 받침에 맞춘다 (2026-11-17)
CALL_SAMPLES = [
    ("발굴자", "네가 관리해 줘서 고마워. 너를 기다렸어, 너는 최고야!"),
    ("도윤", "네가 관리해 줘서 고마워. 너를 기다렸어, 너는 최고야!"),
    ("발굴자", "너랑 놀면 좋아. 너한테 자랑하고 싶어. 네 덕분에 개운해."),
    ("도윤", "너랑 놀면 좋아. 너한테 자랑하고 싶어. 네 덕분에 개운해."),
    ("도윤", "너도 올 줄 알았어. 넌 정말 다정해, 널 좋아해. 너무 고마워."),
    ("발굴자", "네? 네 알겠어. 오늘은 네 생각이 났어, 너의 손길이 좋아."),
    ("도윤", "니가 와서 좋아. 너, 오늘 어때? 너처럼 다정한 친구는 처음이야."),
    ("발굴자", "주인이 관리해 줘서 개운해. 주인님을 보니 반가워."),
    ("도윤", "당신이 와서 좋아, 그대를 기다렸어. 그대로 있어."),
]
# 기록 없는 주인 장면의 "오랜만이야"·"또 왔구나" (2026-11-17), "덕분에 관리해 줘서"
NO_RECORD_SAMPLES = [
    "왔구나, 오랜만이야!", "오랜만에 왔구나, 반가워!", "또 왔구나! 오랜만이야.", "다시 왔네, 기다렸어.", "덕분에 관리해 줘서 고마워.", "덕분에 닦아 주셔서 개운해요.",
    "왔구나, 오랜만에 보자! 반갑다.",  # 2026-11-18 22:16 시험 S22 #3
    "오랜만에 보자고 했지.",  # CodeRabbit 리뷰: '보자'는 온전한 꼴만 ("반가워고 했지"가 되지 않게)
    # 2026-11-24: 문장 안의 다른 꼴의 '오랜만'도 고친다 (기기 시험에서 인사 실패의 첫째 원인)
    "드디어 오랜만에 하늘이 나를 찾았네.", "오랜만이라 반가워!", "오랜만인데 잘 지냈어?", "와, 정말 오랜만!", "왔구나! 오랜만이네요.",
    "왔구나, 오랜만이야, 반갑다", "오랜만이야, 반가워! 기다렸어.",  # 2026-12-04 시험 S22: 이미 있는 뜻의 말은 바꿔 넣지 않는다 (no_record_greeting)
    "오랜만이구나, 기다렸어.", "오랜만에 반가워!", "오랜만에 봤네!", "오랜만이라고 해야겠다.", "오랜만에 보러 왔구나.", "오랫만에 왔네!", "오랜만에야 왔구나.", "오랜만이라 그런지 반가워!",
]
for line in NO_RECORD_SAMPLES:
    expected["_speechSamples"].append({"label": "반말", "line": line, "noRecord": True, "want": run.normalize_speech(line, "반말", None, None, None, None, "발굴자", True)})
    expected["_speechSamples"].append({"label": "반말", "line": line, "call": "발굴자", "want": run.normalize_speech(line, "반말", None, None, None, None, "발굴자", False)})
# 한 문장으로 줄이기 (2026-11-17 20:39)
ONE_SAMPLES = [
    ("자꾸 흐려져서 몸이 무거워. 깨끗해질 수 있게 닦아 줄래?", True), ("많이 흐려졌어. 마지막 관리는 9일 전이었어. 닦아줘.", True),
    ("이대로 흐려지다니 안타까워. 몸이 무거워.", True), ("몸이 흐려졌어. 닦아 줄래?", True), ("고마워. 몸이 선명해졌어.", False),
    ("왔구나, 반가워! 오늘도 수고 많았어.", False), ("깨끗하게 관리해 줘서 고마워! 덕분에 기분이 한결 좋아졌어!", False), ("한 문장이야.", False),
    ("몸이 반짝반짝해져서 기뻐! 발굴자가 관리해 줘서 고마워!", False), ("훨씬 더 깨끗해진 것 같아. 이틀 전에 관리받아서 고마워.", False),
]
for line, flag in ONE_SAMPLES:
    expected["_speechSamples"].append({"label": "반말", "line": line, "oneSentence": True, "needsAsk": flag, "want": run.keep_one_sentence(line, flag)})
# 2026-11-18 23:45 시험 S06 #4: "어서 왔어?"·"어서 와?" → "어서 와!"
CALL_SAMPLES += [("발굴자", "어서 왔어? 반가워."), ("발굴자", "어서 와? 또 왔네."), ("발굴자", "어서 와서 쉬어.")]
# 2026-11-19: 관리한 쪽은 플레이어, 실화를 들려준 쪽은 도깨비
CALL_SAMPLES += [("발굴자", "개운하게 도깨비가 관리해줘서 고마워"), ("발굴자", "자개 반짝임 얘기해줘서 고마워"), ("발굴자", "내가 닦아 줘서 고마워!"),
                 ("발굴자", "옛날 이야기를 들려줘서 고마워"), ("발굴자", "내 몸을 닦아줘서 고마워"), ("발굴자", "도깨비가 사는 곳이야")]
# CodeRabbit 리뷰: "어서, 와?"도 고치고, 첫 낱말 뒤의 줄바꿈은 검사까지 남긴다
CALL_SAMPLES += [("발굴자", "어서, 와? 반가워."), ("발굴자", "개운하게\n덕분에 기분이 좋네!"), ("발굴자", "개운하게,\n덕분에 기분이 좋아!"),
                 ("발굴자", "내가 이야기를 들려줬잖아.")]
# 2026-11-18: 첫 낱말 '개운하게·깨끗하게'가 꾸밀 움직임말 없이 이어진 정화 대사 (fix_starter_adverb)
CALL_SAMPLES += [
    ("발굴자", "개운하게 덕분에 기분이 좋네"), ("발굴자", "개운하게 돌아온 발굴자, 오랜만에 관리해줘서 고마워."), ("발굴자", "개운하게 돌아온 관리님, 오랜만에 관리해줘서 고마워."),
    ("발굴자", "개운하게 관리해줘서 고마워!"), ("발굴자", "깨끗하게 오랜만에 나를 관리해줘서 고마워!"), ("발굴자", "개운하게 고마워!"), ("발굴자", "깨끗하게 몸이 가벼워졌어!"),
]
# 2026-11-30: 말투 다듬기가 지우는 자기 이름도 이름 전체(또는 부르는 꼴 '향산아'·'묘작아')일 때만. 어간에 조사처럼 보이는 글자가 붙은 다른 낱말('묘작도')은 그대로
SELF_SAMPLES = [
    ("묘작이", "왔구나, 묘작도 속 참새도 반가워해!"), ("묘작이", "묘작도 이야기 들려줄까?"), ("향산이", "향산 냄새가 좋아."),
    ("향산이", "향산아, 오셨어? 닦아주시면 좋겠어."), ("향산이", "향산이가 인사하네, 편히 구경해."), ("묘작이", "묘작아, 놀자!"),
    ("묘작이", "묘작이야, 반가워!"), ("밤바다", "밤바다는 반짝여."), ("향산이", "향 산이, 반가워."), ("묘작이", "묘작은 여기 있어."),
]
for name, line in SELF_SAMPLES:
    expected["_speechSamples"].append({"label": "반말", "line": line, "self": name, "want": run.normalize_speech(line, "반말", name)})
for call, line in CALL_SAMPLES:
    expected["_speechSamples"].append({"label": "반말", "line": line, "call": call, "want": run.normalize_speech(line, "반말", None, None, None, None, call)})

# 2026-11-18: 이번에 더한 규칙 함수(인사 꼬리·부탁 꼴·플레이어 이름 지움·자기 솜씨·끊긴 말·남 얘기 이름·뒤바뀐 주체)도 C# 과 같은 결과인지
OWN_THINGS = ["자개", "옻칠", "몸"]
FN_SAMPLES = [
    ("greetingTail", "왔구나, 반가워, 무슨 일인지 궁금하네.", ""), ("greetingTail", "와, 반가워. 뭘 찾으러 왔어?", ""), ("greetingTail", "어서 와 도윤아, 오늘은 무슨 일이 있길래 찾아왔어?", ""),
    ("greetingTail", "또 와줘서 고마워, 향로랑 친구들 보고 싶었어?", ""), ("greetingTail", "안녕, 반가워?", ""), ("greetingTail", "안녕, 오늘은 좀 일찍 왔구나.", ""),
    ("greetingTail", "어서 와, 반가워!", ""), ("greetingTail", "왜 왔어?", ""), ("greetingTail", "와, 처음 온 친구야?", ""),
    ("cleanAsk", "시간 되면 닦아 줄 수 있어?", ""), ("cleanAsk", "괜찮으면 도와줄래?", ""), ("cleanAsk", "조심조심 들어와, 내 마음을 좀 닦아줄래?", ""),
    ("cleanAsk", "살살 닦아 줄까?", ""), ("cleanAsk", "이왕이면 깨워 줘.", ""), ("cleanAsk", "오늘은 닦아 줄래?", ""), ("cleanAsk", "닦아 주겠어.", ""),
    ("dropPlayer", "오랜만에 도윤을 찾아줘서 고마워!", "도윤"), ("dropPlayer", "발굴자가 날 관리해줘서 고마워!", "발굴자"), ("dropPlayer", "도윤이 보고 싶었어.", "도윤"),
    ("dropPlayer", "도윤아 안녕, 반가워.", "도윤"), ("dropPlayer", "고마워, 도윤!", "도윤"), ("dropPlayer", "도윤 덕분에 기뻐.", "도윤"), ("dropPlayer", "도윤을!", "도윤"),
    ("craft", "그 자개 공들여 만들었네", ""), ("craft", "이 자개는 사흘 전 자랑했어", ""), ("craft", "그 모습이 보기 좋아", ""), ("craft", "오늘은 기분이 좋네.", ""),
    ("craft", "옻칠을 정성껏 칠했네. 그 옻칠 반짝여.", ""),
    ("craft", "기억난다, 자개 공들여 만들었다고 자랑했던 일", ""), ("craft", "오, 자개가 정말 정성스럽게 만들어졌네.", ""), ("craft", "자개 반짝여서 좋아", ""),
    ("incomplete", "어서 와, 다은.", "다은"), ("incomplete", "어서 와, 다은.", ""), ("incomplete", "내 꼬리를", "다은"), ("incomplete", "관리해 줘서", "다은"),
    ("thirdPerson", "정말 고마워, 도윤을!", "도윤"), ("thirdPerson", "도윤한테 고마워", "도윤"), ("thirdPerson", "도윤아, 고마워!", "도윤"), ("thirdPerson", "발굴자의 손길", "발굴자"),
    ("reversed", "드디어 도윤을 만나러 왔다니 정말 반갑다!", "도윤"), ("reversed", "발굴자를 불러서 반가워", "발굴자"), ("reversed", "도윤이 만나러 왔구나.", "도윤"),
    # 2026-11-18 20:22 시험: 자기 것을 남이 만든 것처럼 입음꼴로 말함(S14 #1), 꾸밈말 뒤 '너를'을 지워 꾸밈말만 남음(S05 #1)
    ("subject", "오, 자개가 정말 정성스럽게 만들어졌네.", ""), ("subject", "자개가 공들여 새겨져 있네!", ""), ("subject", "옻칠이 정성스럽게 칠해졌구나.", ""),
    ("subject", "내 자개가 정성스럽게 만들어졌어.", ""), ("subject", "옻칠이 벗겨졌어.", ""), ("subject", "자개가 정성 덕분에 빛나네.", ""),
    ("pronouns", "와, 처음 온 너를 만나니 기쁘다!", "발굴자"), ("pronouns", "다시 만난 도윤을 보니 좋아.", "도윤"), ("pronouns", "보고 싶던 너를 만나 기뻐!", "도윤"),
    ("pronouns", "그건 너를 위한 거야.", "도윤"), ("pronouns", "도윤을 위해 준비했어.", "도윤"), ("pronouns", "오늘 너를 만나서 기뻐!", "도윤"),
    ("pronouns", "난 너를 기다렸어.", "도윤"), ("pronouns", "정말 너를 기다렸어.", "도윤"), ("pronouns", "오랜만에 너를 찾아줘서 고마워!", "도윤"),
    ("pronouns", "잘 아는 너를 만나서 기뻐.", "도윤"), ("pronouns", "나는 너를 기다렸어.", "도윤"), ("pronouns", "사실 너를 기다렸어.", "도윤"),
    ("pronouns", "친구는 너를 좋아해.", "도윤"), ("pronouns", "처음 온 네가 반가워!", "발굴자"),
    ("thirdPerson", "처음 온 발굴자가 반가워!", "발굴자"), ("thirdPerson", "도윤이, 반가워!", "도윤"), ("thirdPerson", "도윤이야, 반가워.", "도윤"),
    ("subject", "자개가 반짝이고, 그림은 정성스럽게 완성됐어.", ""), ("subject", "자개가 반짝이고 그림은 정성스럽게 완성됐어.", ""),
    ("subject", "자개가 정성껏 빚은 거네.", ""), ("subject", "자개가 많이 정성스럽게 만들어졌네.", ""),
    ("narrationKept", "발굴자가그림을그리고있다.", "그림을그리고있다."), ("narrationKept", "발굴자가그림을그리고있다.", "와,반가워!"),
    # CodeRabbit 리뷰: 상대가 해 준 관리를 칭찬한 것은 자기 솜씨 칭찬이 아니다
    ("craftPraise", "정성껏 닦아 줘서 고마워, 정말 멋져!", "thank_calm"), ("craftPraise", "그렇게 공들인 거라면 대단하네.", "recall_talk"),
    ("craftPraise", "공들여 관리해 줘서 대단해.", "thank_joyful"), ("craftPraise", "정성껏 만든 거라 멋져!", "recall_talk"),
    # 2026-11-19: 지난 대화의 '내' 없는 자기 것, '~던 일'로 끝난 말
    ("bareOwn", "기억난다, 자개 공들여 만들었다고 자랑했던 일", ""), ("bareOwn", "빛나는 자개를 공들여 만들었지", ""), ("bareOwn", "빛이 공들여 다듬은 무늬에 비쳐", ""),
    ("bareOwn", "내 자개는 공들였어. 무늬도 정성껏 새겼지.", ""), ("bareOwn", "자개 반짝이는 거 좋아했지?", ""),
    ("recallFragment", "기억난다, 내 자개 공들여 만들었다고 자랑했던 일", ""), ("recallFragment", "기억나, 그때 자개 자랑했던 일!", ""), ("recallFragment", "그때 일 기억나?", ""),
    ("probe", "안녕, 오늘은 좀 일찍 왔구나.", "greet"), ("probe", "어서 와, 반가워!", "greet"), ("probe", "무슨 일이야?", "thank_calm"), ("probe", "뭘 찾으러 왔어?", "wander_greet"),
    ("probe", "날 찾으러 왔구나!", "greet"), ("probe", "와! 나를 찾으러 왔네.", "greet"), ("probe", "보물 찾으러 왔어?", "greet"), ("probe", "나를  찾으러 왔구나!", "greet"), ("probe", "뭘   찾으러 왔어?", "greet"),
    # CodeRabbit 리뷰: 날·나를이 따로 선 낱말일 때만 반가움 — "전날"·"하나를"은 나가 아니다
    ("probe", "전날 찾으러 왔구나.", "greet"), ("probe", "하나를 찾으러 왔어?", "greet"), ("probe", "어, 날 찾으러 왔구나!", "greet"), ("probe", "그날  찾으러 왔어?", "greet"),
    # 2026-11-26: 인사말뿐인 인사에 부르는 말 붙이기 (arg 는 부를 이름)
    ("callPlain", "왔구나!", "하늘"), ("callPlain", "어서 와.", "발굴자"), ("callPlain", "안녕~", "미소"), ("callPlain", "와", "도윤"),
    ("callPlain", "하늘아!", "하늘"), ("callPlain", "!!", "하늘"), ("callPlain", "안녕,!", "하늘"), ("callPlain", "왔구나!", "가나다라마바사아자차카타파하"),
    ("callPlain", "왔구나。", "하늘"), ("callPlain", "와😀😀😀😀😀😀😀😀😀😀!", "하늘"),   # '。'도 끝 부호, 이모지는 코드 포인트로 센다
    # 2026-11-30: 자기 이름은 이름 전체가 겹칠 때만 — 어간('향산'·'묘작')이나 이름의 일부가 겹치는 말('묘작도'·'향산 냄새')은 걸지 않는다
    ("selfName", "묘작도에 나오는 고양이가 나야!", "묘작이"), ("selfName", "향산 냄새가 좋아.", "향산이"), ("selfName", "밤바다처럼 반짝여.", "밤바다"),
    ("selfName", "반가워향산이야, 편히 구경해.", "향산이"), ("selfName", "묘작 이 왔어!", "묘작이"), ("selfName", "바다가 반짝여.", "밤바다"),
    ("selfName", "구름이 예뻐.", "구름결"), ("selfName", "말발굽 소리 들려?", "말발굽"),
    # 2026-12-01 새 4종의 한 글자 것('배'·'볼'·'귀'): 남의 낱말 첫 글자("배려"·"귀여운"·"볼일")는 고치지 않고, 낱말로 끝난 자기 것("네 배가")만 '내'로
    ("ownShort", "네 배려 덕분에 개운해!", ""), ("ownShort", "그 귀여운 친구가 또 왔네.", ""), ("ownShort", "니 볼일 다 봤어?", ""),
    ("ownShort", "배려 담아 정성껏 닦아 줬구나.", ""), ("ownShort", "네 배가 볼록해!", ""), ("ownShort", "이 귀는 석류 씨만큼 작아.", ""),
    ("ownShort", "너의 볼처럼 빨개졌어.", ""), ("ownShort", "석류 정성껏 빚었어.", ""),
    # 조사 보강·'다리'(같은 꼴 다른 뜻) — 2026-12-01
    ("ownShort", "네 배부터 볼록해!", ""), ("ownShort", "이 귀까지도 빨개졌어.", ""), ("ownShort", "그 귀요미 친구가 왔어.", ""),
    ("ownShort", "이 다리 건너자.", ""), ("ownShort", "네 다리 아프지?", ""), ("ownShort", "다리 정성껏 놓았구나.", ""),
    ("craft", "네 자개부터 닦아 줘.", ""), ("craft", "너의 옻칠에도 무늬가 있어.", ""), ("craft", "이 자개만은 반짝여.", ""),
    # 잡음씨 꼴(인데·라고·였어…) 뒤의 자기 것도 고친다 — CodeRabbit 리뷰. 한 글자 것의 남의 낱말("네 배려인데")은 그대로
    ("craft", "네 자개인데 정말 반짝여.", ""), ("craft", "이 자개라고 자랑했지.", ""), ("craft", "너의 옻칠이었어요.", ""), ("craft", "네 자개는 반짝여.", ""),
    ("ownShort", "네 배인데 볼록하지?", ""), ("ownShort", "이 귀라서 잘 들려.", ""), ("ownShort", "네 배려인데 고마워.", ""), ("ownShort", "네 배려라고 생각해.", ""),
    # 흔한 잡음씨 꼴(였구나·입니다·구나·이지)과 자기 것의 다른 이름(향산이 '향'→'향기', 봉이 '깃'→'깃털') — Copilot 리뷰
    ("craft", "네 자개였구나.", ""), ("craft", "너의 옻칠입니다.", ""), ("craft", "네 자개구나!", ""), ("craft", "네 옻칠이지?", ""),
    ("ownShort", "네 배였구나!", ""), ("ownShort", "네 배려였구나.", ""), ("ownShort", "네 배려입니다.", ""), ("ownShort", "네 배지였어.", ""),
    ("ownAlias", "네 향기가 좋아.", ""), ("ownAlias", "그 향기는 연꽃에서 와.", ""), ("ownAlias", "네 향이 은은해.", ""), ("ownAlias", "네 깃털이 반짝여.", ""),
    ("ownAlias", "너의 깃털처럼 고와.", ""), ("ownAlias", "네 향기로운 마음.", ""), ("ownAlias", "향기로운 차야.", ""),
]
# 2026-12-04 Kanana 시험: 자기를 남처럼 부름·말끝 감탄사·묻는 끝말의 '?'·흐려진 안부 할 일의 새 끝말
FN_SAMPLES += [
    ("selfAsOther", "살살, 도깨비는 발굴자가 찾아온 마음을 살살 닦아드릴게요.", ""), ("selfAsOther", "괜찮으면 도깨비랑 대화 좀 더 하고 싶어.", ""),
    ("selfAsOther", "잠깨비가 깨워줄게.", ""), ("selfAsOther", "정령이 깨어났어!", ""), ("selfAsOther", "다른 도깨비가 부러워하겠어.", ""),
    ("selfAsOther", "도깨비들이랑 놀자!", ""), ("selfAsOther", "도깨비불처럼 반짝여!", ""), ("selfAsOther", "반가워, 발굴자!", ""),
    ("lateInterjection", "오랜만에 이렇게 꼼꼼히 해줘서 정말 어머!", ""), ("lateInterjection", "정말 우와!", ""), ("lateInterjection", "고마워, 어머!", ""),
    ("lateInterjection", "어머, 정말 고마워!", ""), ("lateInterjection", "우와, 신나!", ""), ("lateInterjection", "관리해 줘서 고마워 아이고.", ""),
    ("greetingTail", "킁킁, 왔네! 참새랑 술래잡기 할까?", ""), ("greetingTail", "왔구나, 이렇게 왔니?", ""), ("greetingTail", "반가워, 같이 놀래?", ""),
    ("greetingTail", "안녕, 반가워?", ""),
    ("cleanAsk", "살살 닦아 줄래?", ""), ("cleanAsk", "괜찮으면 닦아 줘.", ""), ("cleanAsk", "시간 되면 깨워 주면 좋겠어.", ""), ("cleanAsk", "조심조심 닦아 줄 수 있어?", ""),
    ("cleanAsk", "이왕이면 마저 닦아 줘.", ""), ("cleanAsk", "깨워 달라고 부탁해.", ""), ("cleanAsk", "시간 되면 깨워 달라고 부탁하는 말을 한다", ""),
]
# 2026-12-04 두 번째 점검: 결과와 감사를 '~져서 고마워'로 잇기·"또 오네"·"이번에도 또"·붙은 감탄사 (lineFlow), 유물을 남의 물건처럼 부름 (relicAsOther, arg = "origin|자기 것,…")
MAPAE = "조선의 마패|몸,갓,불꽃,말 그림,붉은 술,구리 빛,모습"
INCENSE = "백제 금동대향로|몸,향,연꽃잎,연꽃,리본,모습"
POMEGRANATE = "고려 청자 석류 모양 연적|몸,석류,석류 씨,꼬리,귀,잎사귀,모습"
FN_SAMPLES += [
    ("lineFlow", "몸이 선명해져서 정말 고마워.", ""), ("lineFlow", "저기, 닦아줘서 내 몸이 선명해져 정말 고마워.", ""),
    ("lineFlow", "깨끗하게 닦아줘서 내 몸이 선명해져 고마워.", ""), ("lineFlow", "관리 덕분에 내 몸이 선명해져서 너무 고마워!", ""),
    ("lineFlow", "몸이 편안해져서 감사해.", ""), ("lineFlow", "가벼워져서 고맙다!", ""), ("lineFlow", "만져서 고마워", ""), ("lineFlow", "가져 줘서 고마워", ""),
    ("lineFlow", "몸이 깨끗해져서 너무 기뻐, 오랜만에 관리해줘서 고마워!", ""), ("lineFlow", "닦아 줘서 고마워.", ""),
    ("lineFlow", "또 오네, 반가워!", ""), ("lineFlow", "다시 오는구나!", ""), ("lineFlow", "이번에도 오는군.", ""), ("lineFlow", "자주 오네", ""), ("lineFlow", "또 오네요", ""),
    ("lineFlow", "이번에도 또 찾아와 줘서 반갑다!", ""), ("lineFlow", "다시 또 왔네", ""), ("lineFlow", "또 또 왔네", ""), ("lineFlow", "또 와 줘서 고마워", ""),
    ("lineFlow", "호호반갑구나", ""), ("lineFlow", "끼끼놀자!", ""), ("lineFlow", "호호호, 반가워", ""), ("lineFlow", "우와아 신나", ""), ("lineFlow", "어흠, 반가워", ""),
    ("relicAsOther", "왔구나, 이렇게 마패를 찾아줘서 반가워.", MAPAE), ("relicAsOther", "왔구나 반갑다, 기다렸어, 마패가 불렀니?", MAPAE),
    ("relicAsOther", "나는 진짜 암행어사가 지니던 마패다.", MAPAE), ("relicAsOther", "나는 마패에 깃든 정령이야", MAPAE), ("relicAsOther", "내 마패가 반짝여!", MAPAE),
    ("relicAsOther", "깨끗하게 관리해줘서 고마워, 향로가 한결 더 예뻐졌어!", INCENSE), ("relicAsOther", "금동대향로를 보러 왔구나", INCENSE),
    ("relicAsOther", "나의 향로는 맑아졌어", INCENSE), ("relicAsOther", "멋진 향로가 될래", INCENSE), ("relicAsOther", "향로처럼 은은해", INCENSE),
    ("relicAsOther", "석류를 같이 볼래?", POMEGRANATE), ("relicAsOther", "연적이 깨끗해졌어", POMEGRANATE), ("relicAsOther", "연적이었어", POMEGRANATE),
]
# 2026-12-04 세 번째 점검: 첫 낱말 앞 글자 떼기 (arg = 첫 낱말), 첫 방문의 '다시·또', 손님 태도 마디 고르기 (arg = first/regular)
FN_SAMPLES += [
    ("starterPrefix", "후훨씬 더 신나!", "훨씬"), ("starterPrefix", "우와, 신나!", "와"), ("starterPrefix", "훨씬 더 신나!", "훨씬"), ("starterPrefix", "훨씬나은 하루", "훨씬"),
    ("starterPrefix", "그덕분에 고마워", "덕분에"), ("starterPrefix", "어서 와!", "어서"), ("starterPrefix", "내몸이 가벼워", "몸이"), ("starterPrefix", "음, 반가워", "음"),
    ("firstVisit", "옳지, 오늘 다시 찾아와 줘서 반갑다!", ""), ("firstVisit", "천천히 둘러봐, 오늘 다시 찾아줘서 정말 반가워!", ""),
    ("firstVisit", "반가워, 오늘 다시 찾아와줘서 정말 고마워.", ""), ("firstVisit", "또 왔구나!", ""), ("firstVisit", "다시 와 줘!", ""), ("firstVisit", "또 놀러 와.", ""),
    ("greetingWord", "왔구나!", ""), ("greetingWord", "어서 와.", ""), ("greetingWord", "환영해", ""), ("greetingWord", "안녕", ""), ("greetingWord", "이렇게", ""),
    ("greetingWord", "드디어!", ""), ("greetingWord", "어흠.", ""), ("greetingWord", "와!", ""), ("greetingWord", "반갑구나", ""),
    ("firstVisit", "다시 만나서 반가워", ""), ("firstVisit", "또 오랜만에 왔네", ""), ("firstVisit", "또 들렀구나", ""), ("firstVisit", "다시 보니 좋다", ""),
]
for persona in content["personas"].values():
    for which in ("first", "regular"):
        FN_SAMPLES.append(("visitorAttitude", persona["toVisitor"], which))
# 모델이 읽는 상황·기억 글 (2026-12-04 근본 원인): 상대 명사를 주어·목적어 자리에서 뗀다. '주인공'·'집주인'·조사 없는 '주인'은 떼지 않는다 (뒤의 것은 호칭으로)
for text in ("주인이 아침에 찾아왔다.", "주인이 안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다. 주인에게 닦아 달라고 부탁한다.",
             "주인에게 내 자개가 공들인 거라고 자랑했다", "주인과 지난 일을 다시 이야기했다", "주인님께서 관리해 주셨다", "주인의 손이 따뜻했다",
             "처음 온 친구가 와 있다.", "최근 30일 동안 12번 온 친구가 와 있다.", "주인공과 집주인은 그대로", "오늘의 상대: 주인", "주인이다"):
    for call in ("발굴자", "도윤", ""):
        FN_SAMPLES.append(("modelView", text, call))
for text in ("안부를 물었다. 너는 3일 전 내 자개가 공들인 거라고 자랑했던 일이 떠올랐다.", "안부를 물었다. 너는 2일 전 있었던 일이 떠올랐다: 자개 이야기.",
             "너는 사흘 전 옻칠 자개 이야기를 들려줬던 일이 떠올랐다.", "안부를 물었다. 너는 오래 관리를 받지 못해 흐려졌다.", "안부를 물었다."):
    FN_SAMPLES.append(("dropRecall", text, ""))
for text in ("오랜만에 관리해 주었다.", "오랜만에 관리해 주었다. 너는 아직 흐리다.", "관리해 주었다.", "오랜만에 찾아왔다.", "아주오랜만에 관리해 주었다."):
    FN_SAMPLES.append(("dropLongGap", text, ""))
# 2026-12-09 다양성: '오랜만에' 자리의 말 돌리기(thisWay·longAbsence·noRecord — arg 의 마지막 칸이 번호)와 관리 감사의 두 문장 남기기(thanks — arg 는 "길이|최근 대사|…")
for text, variant in (("와, 오랜만에 찾아왔네.", 0), ("와, 오랜만에 찾아왔네.", 1), ("와, 오랜만에 찾아왔네.", 2), ("와, 오랜만에 찾아왔네.", 3),
                      ("오늘은 오랜만에 와 줘서 고마워.", 0), ("오늘은 오랜만에 와 줘서 고마워.", 1), ("또 오랜만에 와 줘서 고마워.", 1),
                      ("오랜만에 와서 오랜만에 놀자.", 1), ("정말 오랜만에 이렇게 와 줘서 고마워.", 1), ("이렇게 오랜만에 찾아왔네.", 0),
                      ("오랜만에, 반가워!", 2), ("지금 오랜만에 찾아왔구나.", 2), ("오랜만에왔네.", 1)):
    FN_SAMPLES.append(("thisWay", text, str(variant)))
for text, arg in (("오랜만에 와 줘서 고마워!", "오늘|1"), ("오랜만에 와 줘서 고마워!", "오늘|2"), ("또 왔네, 오랜만에 찾아줘서 고마워!", "오늘, 3일 전|1"),
                  ("오랜만에 와 줘서 고마워.", "오늘, 3일 전, 9일 전|2"), ("오랜만에 와 줘서 고마워!", "오늘, 12일 전|1")):
    FN_SAMPLES.append(("longAbsence", text, arg))
for text, variant in (("오랜만에 찾아와 줘서 고마워!", 1), ("오랜만이야! 오랜만에 와 줘서 기뻐.", 2), ("오랜만에 보네, 반가워!", 1)):
    FN_SAMPLES.append(("noRecord", text, str(variant)))
for text, arg in (("몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!", "30"), ("몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!", "20"),
                  ("몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!", "30|몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!"),
                  ("몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!", "30|몸이 너무 가뿐해! 관리해 줘서 고마워, 진짜!|몸이 너무 가뿐해!"),
                  ("고마워. 몸이 선명해졌어.", "30"), ("와! 개운해. 반짝반짝 빛나! 닦아 줘서 고마워!", "30"), ("와! 개운해. 반짝반짝 빛나! 닦아 줘서 고마워!", "20"),
                  ("정말 개운해. 관리해 줘서 고마워! 또 놀", "40"), ("한 문장이야.", "30"), ("기분이 좋아. 몸이 가벼워.", "30"),
                  # 두 문장 가운데 하나라도 끝맺지 못했으면 짝으로 두지 않는다 (CodeRabbit 리뷰) — 앞 문장 토막·뒤 문장 토막·둘 다 끝맺음
                  ("몸이 가벼워져서. 닦아 줘서 고마워!", "30"), ("닦아 줘서 고마워. 몸이 가벼워져서.", "30"), ("몸이 가벼워져서 좋아. 닦아 줘서 고마워!", "30")):
    FN_SAMPLES.append(("thanks", text, arg))
# 부르는 말로 끝난 문장("고마워, 다은.")의 끝 글자는 조사가 아니다 — arg 는 "부르는 말|길이" (thanksTo)
for text, arg in (("고마워, 다은. 몸이 가벼워졌어!", "다은|30"), ("고마워, 다은. 몸이 가벼워졌어!", "발굴자|30")):
    FN_SAMPLES.append(("thanksTo", text, arg))
# 2026-12-09 까먹은 말(그 자리 생성 실패): line 은 최근 대사를 '|'로 이은 것, arg 는 차례(0부터). 끝말 목록·차례·최근 대사 피하기가 C# 과 같은지
for recent, turn in (("", 0), ("", 1), ("", 2), ("", 3), ("하려던 말이 있었는데 까먹어버렸어...", 0),
                     ("하려던 말이 있었는데 까먹어버렸어...|하려던 말이 있었는데 까먹어버렸어ㅠ", 0),
                     ("하려던 말이 있었는데 까먹어버렸어...|하려던 말이 있었는데 까먹어버렸어ㅠ|하려던 말이 있었는데 까먹어버렸어ㅜㅜ", 1),
                     ("하려던 말이 있었는데 까먹어버렸어ㅜㅜ", 2)):
    FN_SAMPLES.append(("forgot", recent, str(turn)))
# 2026-12-10 낱말 끝 받침 규칙 하나(C# NpcLineSlots.FinalKind · run.py final_kind): 낱말 뒤 조사·부르는 말을 고르는 모든 곳에 같은 닉네임을 넣어 C# 과 같은지.
# 숫자(읽는 소리 — 7 칠·1 일 은 ㄹ, 3 삼 은 받침, 2 이 는 없음)·영문·'이'로 끝나는 닉네임을 넣는다 — 곳마다 한글 받침만 보던 규칙이 어긋난 자리다 (CodeRabbit 리뷰)
for word in ("도윤", "하늘", "미소", "도윤7", "철수1", "보리3", "미소2", "Luna", "다온별", "루이"):
    FN_SAMPLES.append(("finalRule", word, ""))
# 새 4종(개굴이·석류동이)의 것 가운데 한 글자 것이 든 목록. C# Program 의 ownShort 와 같다
OWN_SHORT = ["몸", "모자", "볼", "배", "다리", "석류", "귀", "모습"]
# 다른 이름이 있는 것(향산이 '향', 봉이 '깃')이 든 목록. C# Program 의 ownAlias 와 같다
OWN_ALIAS = ["몸", "향", "연꽃", "깃", "리본", "모습"]


def run_fn(kind, line, arg):
    if kind == "finalRule":
        w = line
        return "|".join([str(run.final_kind(w)), run.vocative(w), run.refit_particle(w, "이라니"), run.refit_particle(w, "으로"),
                         run.fix_call_honorific(w + "께서 왔네.", w), run.fix_name_vocative("드디어 왔다, " + w + "이!", w),
                         run.unify_player_call("어서 와, 친구야!", w, w), run.wrong_particle(w + "이 왔어.", [w]) or "",
                         run.wrong_particle(w + "가 왔어.", [w]) or "", run.player_pronouns_to_name("네가 왔구나!", w), run.owner_to_call("주인이 왔다.", w)])
    if kind == "greetingTail":
        return run.fix_greeting_tail(line)
    if kind == "cleanAsk":
        return "true" if run.is_clean_ask(line) else "false"
    if kind == "dropPlayer":
        return run.drop_player_reference(line, arg)
    if kind == "craft":
        return run.fix_craft_spectator(run.fix_own_possessive(line, OWN_THINGS))
    if kind == "ownShort":
        return run.fix_own_possessive(line, OWN_SHORT)
    if kind == "ownAlias":
        return run.fix_own_possessive(line, OWN_ALIAS)
    if kind == "incomplete":
        return run.incomplete_ending(line, arg or None) or ""
    if kind == "thirdPerson":
        return run.player_third_person(line, arg) or ""
    if kind == "reversed":
        return run.reversed_call(line, arg) or ""
    if kind == "probe":
        return run.greeting_probe(line, arg) or ""
    if kind == "subject":
        return run.subject_contradiction(line, OWN_THINGS) or ""
    if kind == "bareOwn":
        return run.fix_bare_own_thing(line, ["자개", "옻칠", "몸", "무늬", "반짝임", "빛", "모습"])
    if kind == "recallFragment":
        return run.fix_recall_fragment(line)
    if kind == "craftPraise":
        return run.craft_praise(line, arg) or ""
    if kind == "narrationKept":
        return "true" if run.narration_kept(line, arg) else "false"
    if kind == "pronouns":
        return run.drop_player_reference(run.player_pronouns_to_name(line, arg), arg)
    if kind == "callPlain":
        return run.call_plain(line, arg, 15 + run.LENGTH_TOLERANCE) or ""
    if kind == "selfName":
        return "true" if run.self_name_hit(line, arg) else "false"
    if kind == "selfAsOther":
        return run.self_as_other(line) or ""
    if kind == "lateInterjection":
        return run.late_interjection(line) or ""
    if kind == "lineFlow":
        return run.fix_line_flow(line, "반말")
    if kind == "greetingWord":
        return "true" if run.is_greeting_word(line) else "false"
    if kind == "starterPrefix":
        return run.fix_starter_prefix(line, arg)
    if kind == "firstVisit":
        return run.fix_long_absence(line, "오늘")
    if kind == "visitorAttitude":
        return run.visitor_attitude(line, arg == "regular")
    if kind == "dropLongGap":
        return run.drop_long_gap(line)
    if kind == "dropRecall":
        return run.drop_recall_sentence(line)
    if kind == "modelView":
        return run.model_view(line, arg or None)
    if kind == "thisWay":
        return run.absence_to_this_way(line, int(arg))
    if kind == "longAbsence":
        visit_days, variant = arg.rsplit("|", 1)
        return run.fix_long_absence(line, visit_days, int(variant))
    if kind == "noRecord":
        return run.fix_no_record(line, int(arg))
    if kind == "thanks":
        parts = arg.split("|")
        recent = parts[1:]
        return run.keep_thanks_sentences(line, int(parts[0]), None, (lambda text: run.find_repeat(text, recent) is None) if recent else None)
    if kind == "thanksTo":
        address, limit = arg.split("|")
        return run.keep_thanks_sentences(line, int(limit), None, None, address)
    if kind == "forgot":
        return run.forgot_line_at(int(arg), line.split("|") if line else [])
    if kind == "relicAsOther":
        origin, own = arg.split("|")
        return run.relic_as_other(line, {"origin": origin, "ownThings": own.split(",")}, "greet") or ""
    raise ValueError(kind)


expected["_fnSamples"] = [{"fn": kind, "line": line, "arg": arg, "want": run_fn(kind, line, arg)} for kind, line, arg in FN_SAMPLES]

# 실제 모델 출력 모음 (2026-12-10): 출력마다 적어 둔 판정(recorded)과 지금 run.py 의 판정(game_verdict)을 싣는다.
# Verify 가 C# 판정과 견준다 — 두 구현이 어긋나거나(리뷰에서 거듭 나온 원인) 규칙을 고쳐 판정이 바뀌면 실패한다. 장면이 없어진 출력은 stale 로 센다
corpus_items = json.loads((folder / "data" / "output_corpus.json").read_text(encoding="utf-8"))["items"]
scene_by_id = {s["id"]: s for s in content["scenes"]}
corpus_rows, corpus_stale = [], 0
for item in corpus_items:
    scene = scene_by_id.get(item["scene"])
    if scene is None or run.is_fixed(scene) or not scene.get("candidates"):
        corpus_stale += 1
        continue
    ok, line, problem = run.game_verdict(content, scene, item["raw"])
    corpus_rows.append({"scene": item["scene"], "raw": item["raw"], "ok": ok, "line": line, "problem": problem,
                        "recordedOk": item["ok"], "recordedLine": item["line"], "recordedProblem": item["problem"]})
expected["_outputCorpus"] = {"items": corpus_rows, "stale": corpus_stale}

Path(sys.argv[2]).write_text(json.dumps(expected, ensure_ascii=False, indent=1), encoding="utf-8")
print(f"기준 프롬프트 {prompt_count}개, 말투 다듬기 예문 {len(SPEECH_SAMPLES)}개")
