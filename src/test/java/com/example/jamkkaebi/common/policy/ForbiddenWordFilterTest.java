package com.example.jamkkaebi.common.policy;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import tools.jackson.databind.JsonNode;
import tools.jackson.databind.json.JsonMapper;

import java.io.InputStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.HashSet;
import java.util.Set;

import static org.assertj.core.api.Assertions.assertThat;

class ForbiddenWordFilterTest {

    // 도깨비 대사의 공통 금칙어 원본 (Gradle 은 프로젝트 폴더에서 시험을 돌린다)
    private static final Path ORIGINAL = Path.of("tools", "unity-npc-generator", "Runtime", "Resources", "Npc", "forbidden.json");

    private final ForbiddenWordFilter filter = new ForbiddenWordFilter();

    @Test
    @DisplayName("빌드가 실은 공통 금칙어는 도깨비 쪽 원본과 같다 — 사본이 따로 놀지 않는다")
    void bundlesTheOriginalCatalog() throws Exception {
        try (InputStream in = getClass().getClassLoader().getResourceAsStream(ForbiddenWordFilter.CATALOG)) {
            assertThat(in).isNotNull();
            assertThat(in.readAllBytes()).isEqualTo(Files.readAllBytes(ORIGINAL));
        }
    }

    @Test
    @DisplayName("해로운 묶음의 낱말은 모두 걸린다 — 도깨비가 입에 올리지 못하는 이름은 저장하지 않는다")
    void catchesEveryWordOfHarmfulGroups() throws Exception {
        JsonNode catalog = JsonMapper.builder().build().readTree(Files.readAllBytes(ORIGINAL));
        Set<String> seen = new HashSet<>();
        int words = 0;
        for (JsonNode group : catalog.get("groups")) {
            String id = group.get("id").asString();
            seen.add(id);
            if (!group.path("blocksNames").asBoolean(false)) {
                continue;
            }
            for (JsonNode word : group.get("words")) {
                // 앞뒤에 다른 글자가 붙고 사이를 띄워도 (도깨비 쪽 필터처럼 공백을 지우고 부분 문자열로 본다)
                String name = "꼬" + String.join(" ", word.asString().split("")) + "미";
                assertThat(filter.containsForbiddenWord(name)).as(id + " 낱말 '" + word.asString() + "' ← " + name).isTrue();
                words++;
            }
        }
        assertThat(filter.nameGroups()).isSubsetOf(seen);
        assertThat(words).isGreaterThan(50);
    }

    @Test
    @DisplayName("이름에 쓰는 묶음은 해로운 말 여섯이다 — 대사 품질용(날씨·작별·설명문 등)은 이름을 막지 않는다 (2026-11-30 결정)")
    void nameGroupsAreTheHarmfulOnes() {
        assertThat(filter.nameGroups()).containsExactlyInAnyOrder(
                "profanity", "insult", "push_away", "cold", "threat", "demeaning_address");
    }

    @Test
    @DisplayName("해로운 묶음의 정규식 꼴도 걸리고, 부호를 끼워 빠져나가지 못한다")
    void catchesPatternsAndPunctuationTricks() {
        for (String name : new String[]{"시발이", "놓아라", "주인님", "손님이", "죽여", "바.보", "바-보야", "ㅅㅂ이", "쳇!", "성가셔", "성가신이",
                "ㅈㄹ", "ㅁㅊ이", "ㅗㅗ", "ㅁ.ㅊ", "ㅗ-ㅗ"}) { // 자음·모음만 쓴 욕 (2026-12-10 forbidden-36: ㅁㅊ·ㅗㅗ 추가)
            assertThat(filter.containsForbiddenWord(name)).as(name).isTrue();
        }
    }

    @Test
    @DisplayName("글자 사이에 부호를 끼워도 걸린다 — 자음·모음만 쓴 말(ㅅ.ㅂ)도, 끝 부호가 있어야 하는 꼴(미.쳤냐!)도 (CodeRabbit 리뷰)")
    void catchesPunctuationInsideWords() {
        // ㅅ.ㅂ: 글자만 남기는 꼴은 NFKC 가 자음을 첫소리 글자로 바꿔 지웠다. 미.쳤냐!: 공백만 지운 꼴엔 점이 남고, 글자만 남기는 꼴엔 끝의 '!'가 없다
        for (String name : new String[]{"ㅅ.ㅂ", "ㅅ-ㅂ이", "미.쳤냐!", "미-쳤니?"}) {
            assertThat(filter.containsForbiddenWord(name)).as(name).isTrue();
        }
        for (String name : new String[]{"하.늘이", "콩-이", "미소!"}) {
            assertThat(filter.containsForbiddenWord(name)).as(name).isFalse();
        }
    }

    @Test
    @DisplayName("유니코드로 바꿔 쓴 꼴도 걸린다 — 전각 부호(미쳤냐！), 자모로 풀어 쓴 글자(ㅂ.ㅏ.ㅂ.ㅗ), 첫소리 글자(ᄉᄇ) (Copilot 리뷰)")
    void catchesUnicodeVariants() {
        // 전각 느낌표 U+FF01, 첫소리 글자 ᄉ(U+1109)·ᄇ(U+1107)
        for (String name : new String[]{"미쳤냐\uFF01", "ㅂ.ㅏ.ㅂ.ㅗ", "ㅂㅏㅂㅗ", "\u1109\u1107", "\u1109.\u1107이"}) {
            assertThat(filter.containsForbiddenWord(name)).as(name).isTrue();
        }
        for (String name : new String[]{"ㅎㅎ", "콩\uFF01", "ㄱㄴㄷ", "ㅎㅏ늘"}) {
            assertThat(filter.containsForbiddenWord(name)).as(name).isFalse();
        }
    }

    @Test
    @DisplayName("대사 품질용 묶음(날씨·작별·설명문 등)과 비슷한 꼴의 보통 이름은 걸리지 않는다")
    void allowsHarmlessNames() {
        for (String name : new String[]{"소나기", "마중이", "잘가람", "화면이", "몽실이", "향로지기", "시발점", "Luna", "콩이2", "등신불", "성가람", "성가은"}) {
            assertThat(filter.containsForbiddenWord(name)).as(name).isFalse();
        }
    }

    @Test
    @DisplayName("운영자 사칭은 예전처럼 사이를 벌려도 걸린다")
    void stillCatchesOperatorNames() {
        assertThat(filter.containsForbiddenWord("관 리 자")).isTrue();
        assertThat(filter.containsForbiddenWord("a-d-m-i-n")).isTrue();
    }
}
