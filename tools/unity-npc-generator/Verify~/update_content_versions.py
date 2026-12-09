"""Runtime/Resources/Npc 의 네 자료(actions·default_lines·forbidden·personas)마다 판(contentVersion)과 판을 뺀 내용의 해시를
content_versions.json 에 적는다. Verify(CheckContentVersions)가 해시가 달라졌는데 판이 그대로면 실패한다 —
기기의 미리 만든 대사 보관함은 판으로 예전 자료의 대사를 버리므로(NpcLineStoreFormat.VersionOf), 내용만 바꾸고 판을 두면 예전 대사를 계속 쓴다.

    python update_content_versions.py           # 판을 올린 자료의 해시를 다시 적는다. 내용만 바뀌고 판이 그대로인 자료가 있으면 적지 않고 끝 코드 1
    python update_content_versions.py --check   # 적지 않고 견주기만 한다
"""

import hashlib
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
NPC = HERE.parent / "Runtime" / "Resources" / "Npc"
RECORD = HERE / "content_versions.json"
FILES = ["actions.json", "default_lines.json", "forbidden.json", "personas.json"]
VERSION = re.compile(r'"contentVersion"\s*:\s*"([^"]*)"')


def content_hash(text):
    """Verify 의 ContentHash 와 같다: BOM·CRLF 를 빼고, 첫 contentVersion 의 값을 비운 UTF-8 의 SHA-256"""
    normalized = VERSION.sub('"contentVersion": ""', text.lstrip("﻿").replace("\r\n", "\n"), count=1)
    return hashlib.sha256(normalized.encode("utf-8")).hexdigest()


def main():
    check_only = "--check" in sys.argv[1:]
    record = json.loads(RECORD.read_text(encoding="utf-8")) if RECORD.exists() else {}
    new, stuck, changed = {}, [], []
    for name in FILES:
        text = (NPC / name).read_text(encoding="utf-8")
        match = VERSION.search(text)
        version = match.group(1) if match else ""
        digest = content_hash(text)
        old = record.get(name)
        new[name] = {"contentVersion": version, "sha256": digest}
        if old is None or old["sha256"] != digest or old["contentVersion"] != version:
            changed.append(name)
            if old is not None and old["sha256"] != digest and old["contentVersion"] == version:
                stuck.append(f"{name}: 내용이 바뀌었는데 판이 {version} 그대로다 — 판을 올린다")
    for line in stuck:
        print(line)
    print("바뀐 자료: " + (", ".join(changed) if changed else "없음"))
    if stuck:
        return 1
    if check_only:
        return 1 if changed else 0
    RECORD.write_text(json.dumps(new, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"적음: {RECORD}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
