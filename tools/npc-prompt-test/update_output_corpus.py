"""모델 출력 모음(data/output_corpus.json)을 만들고 판정을 갱신한다.

출력 모음은 그동안 실제 모델이 낸 출력(results/*.csv 의 원본출력)을 장면별로 모은 것과, 그 출력을 게임이 어떻게 판정하는지
(통과·띄울 대사)를 적은 것이다. Verify(unity-npc-generator/Verify~)는 모든 출력을 run.py 와 C# 로 다시 판정해
  ① 둘이 같은지 — 규칙을 run.py 나 C# 한쪽만 고치면 실패한다
  ② 적어 둔 판정에서 바뀌지 않았는지 — 규칙을 고쳐 다른 정상 대사까지 거르거나 고치면 그 대사들을 보여 주며 실패한다
를 본다. 리뷰에서 거듭 나온 두 갈래(두 구현이 어긋남, 고친 규칙이 다른 정상 대사를 거름)를 사람이 예문을 지어 찾기 전에 드러내려는 것이다.

규칙을 일부러 바꿨으면 Verify 가 보여 준 바뀐 판정을 확인한 뒤 이 스크립트로 판정을 다시 적는다:
    python update_output_corpus.py            # results/ 의 새 출력을 더하고 판정을 다시 적는다. 바뀐 판정을 보여 준다
    python update_output_corpus.py --check    # 적지 않고 바뀐 판정만 보여 준다 (바뀐 것이 있으면 끝 코드 1)
    python update_output_corpus.py --no-collect   # 새 출력은 더하지 않고 판정만 다시 적는다
"""

import argparse
import csv
import json
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import run  # noqa: E402

CORPUS = HERE / "data" / "output_corpus.json"


def read_corpus():
    if not CORPUS.exists():
        return []
    return json.loads(CORPUS.read_text(encoding="utf-8"))["items"]


def collect(results_dir):
    """results/*.csv 의 (장면, 원본출력). CSV 는 출력의 줄바꿈을 \\n 두 글자로 적었다(make_row) — 줄바꿈으로 되돌린다.
    모델은 JSON 을 줄을 바꿔 쓰곤 해서, 되돌리지 않으면 그런 출력이 모두 'JSON 아님'이 되어 검사할 거리가 줄어든다"""
    found = []
    for path in sorted(results_dir.glob("prompt_test_*[0-9].csv")):
        with open(path, encoding="utf-8-sig") as h:
            for row in csv.DictReader(h):
                scene, raw = row.get("장면"), row.get("원본출력")
                if scene and raw:
                    found.append((scene, raw.replace("\\n", "\n")))
    return found


def judge(content, items):
    """장면이 없어졌거나 정해진 대사 장면이 된 출력은 뺀다. 남은 출력마다 지금 run.py 의 판정을 붙인다"""
    scenes = {s["id"]: s for s in content["scenes"]}
    judged, dropped = [], 0
    for scene_id, raw in items:
        scene = scenes.get(scene_id)
        if scene is None or run.is_fixed(scene) or not scene.get("candidates"):
            dropped += 1
            continue
        ok, line, problem = run.game_verdict(content, scene, raw)
        judged.append({"scene": scene_id, "raw": raw, "ok": ok, "line": line, "problem": problem})
    return judged, dropped


def changes(old, new):
    before = {(o["scene"], o["raw"]): o for o in old}
    out = []
    for n in new:
        o = before.get((n["scene"], n["raw"]))
        if o is not None and (o["ok"] != n["ok"] or o["line"] != n["line"]):
            out.append((o, n))
    return out


def shown(item):
    return item["line"] if item["ok"] else "거름(" + item["problem"] + ")"


def write(items):
    # 한 줄에 출력 하나 — git diff 로 바뀐 판정을 읽기 쉽게
    body = ",\n".join(json.dumps(i, ensure_ascii=False, sort_keys=True) for i in items)
    note = ("실제 모델 출력과 게임 판정(run.py game_verdict = C# NpcOutputValidator.Check). "
            "Verify 가 둘이 같은지와 판정이 바뀌지 않았는지 본다. 고치려면 update_output_corpus.py")
    CORPUS.write_text('{"note": ' + json.dumps(note, ensure_ascii=False) + ',\n"items": [\n' + body + "\n]}\n", encoding="utf-8")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--check", action="store_true", help="적지 않고 바뀐 판정만 보여 준다")
    p.add_argument("--no-collect", action="store_true", help="results/ 의 새 출력을 더하지 않는다")
    args = p.parse_args()

    content = run.load_content()
    old = read_corpus()
    keys = [(o["scene"], o["raw"]) for o in old]
    seen = set(keys)
    added = 0
    if not args.no_collect and not args.check:
        for key in collect(HERE / "results"):
            if key not in seen:
                seen.add(key)
                keys.append(key)
                added += 1
    new, dropped = judge(content, keys)
    changed = changes(old, new)
    for o, n in changed[:40]:
        print(f"  {n['scene']} {n['raw'][:70]}\n      전: {shown(o)}\n      후: {shown(n)}")
    if len(changed) > 40:
        print(f"  … 외 {len(changed) - 40}건")
    print(f"출력 {len(new)}개 (새로 더함 {added}, 장면이 없거나 정해진 대사라 뺌 {dropped}), 판정이 바뀜 {len(changed)}, 통과 {sum(i['ok'] for i in new)}")
    if args.check:
        return 1 if changed or dropped else 0
    write(new)
    print(f"적음: {CORPUS}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
