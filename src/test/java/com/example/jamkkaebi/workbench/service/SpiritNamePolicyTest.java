package com.example.jamkkaebi.workbench.service;

import com.example.jamkkaebi.common.policy.ForbiddenWordFilter;
import com.example.jamkkaebi.global.exception.BusinessException;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

class SpiritNamePolicyTest {

    private final SpiritNamePolicy policy = new SpiritNamePolicy(new ForbiddenWordFilter());

    @Test
    @DisplayName("비우면 기본 이름으로 되돌린다는 뜻이다")
    void blankMeansDefaultName() {
        assertThat(policy.validate(null)).isNull();
        assertThat(policy.validate("  \n ")).isNull();
    }

    @Test
    @DisplayName("앞뒤 공백을 다듬은 이름을 돌려준다")
    void trimsName() {
        assertThat(policy.validate(" 향로지기 ")).isEqualTo("향로지기");
        assertThat(policy.validate("도깨비😀!")).isEqualTo("도깨비😀!");
    }

    @Test
    @DisplayName("공통 금칙어의 해로운 말이 든 이름은 거절한다 — 도깨비가 그 이름을 부르며 기뻐할 수 없다")
    void rejectsHarmfulNames() {
        for (String name : new String[]{"바보", "놔놔", "쳇쳇이", "멍청이", "바.보", "주인님"}) {
            assertThatThrownBy(() -> policy.validate(name))
                    .as(name)
                    .isInstanceOf(BusinessException.class);
        }
        assertThat(policy.validate("소나기")).isEqualTo("소나기");
    }

    @Test
    @DisplayName("줄바꿈이나 꺾쇠가 든 이름은 거절한다 — 친구의 전시관 화면에 그대로 그려진다")
    void rejectsBreaksAndAngleBrackets() {
        for (String name : new String[]{"<i>기울</i>", "가\n나", "탭\t문자", "a>b"}) {
            assertThatThrownBy(() -> policy.validate(name))
                    .as(name)
                    .isInstanceOf(BusinessException.class);
        }
    }

    @Test
    @DisplayName("전각 공백·줄 바꿈 없는 공백도 앞뒤에서 떼고, 그것뿐이면 기본 이름으로 되돌린다")
    void trimsUnicodeSpaces() {
        assertThat(policy.validate("　향로지기 ")).isEqualTo("향로지기");
        assertThat(policy.validate("　 ")).isNull();
    }
}
