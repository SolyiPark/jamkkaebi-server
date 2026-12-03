package com.example.jamkkaebi.user.service;

import com.example.jamkkaebi.common.policy.ForbiddenWordFilter;
import com.example.jamkkaebi.global.exception.BusinessException;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

class NicknamePolicyTest {

    private final NicknamePolicy policy = new NicknamePolicy(new ForbiddenWordFilter());

    @Test
    @DisplayName("10자를 넘는 소셜 닉네임을 잘라 저장 가능한 값으로 만든다")
    void truncatesLongNickname() {
        String sanitized = policy.sanitize("열두글자가넘어가는긴닉네임입니다");

        assertThat(sanitized).hasSize(10);
    }

    @Test
    @DisplayName("이모지가 섞여도 글자 단위로 자른다 — 깨진 글자를 만들지 않는다")
    void truncatesByCodePoint() {
        String sanitized = policy.sanitize("😀😀😀😀😀😀😀😀😀😀😀😀");

        assertThat(sanitized.codePointCount(0, sanitized.length())).isEqualTo(10);
        assertThat(Character.isHighSurrogate(sanitized.charAt(sanitized.length() - 1))).isFalse();
    }

    @Test
    @DisplayName("닉네임 동의를 받지 못해 null 이어도 가입을 막지 않는다")
    void fallsBackWhenMissing() {
        assertThat(policy.sanitize(null)).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
        assertThat(policy.sanitize("   ")).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
    }

    @Test
    @DisplayName("한 글자 이름은 기본값으로 보정한다")
    void correctsTooShortNickname() {
        assertThat(policy.sanitize("잠")).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
    }

    @Test
    @DisplayName("사이를 벌려 쓴 금칙어도 걸러낸다")
    void filtersSpacedForbiddenWord() {
        assertThat(policy.sanitize("관 리 자")).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
        assertThat(policy.sanitize("a-d-m-i-n")).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
    }

    @Test
    @DisplayName("정상 닉네임은 그대로 둔다")
    void keepsNormalNickname() {
        assertThat(policy.sanitize("  잠깨비  ")).isEqualTo("잠깨비");
    }

    @Test
    @DisplayName("소셜 닉네임의 줄바꿈과 꺾쇠는 빼고 저장한다 — 남의 화면에서 줄을 깨거나 서식 태그로 읽히지 않게")
    void stripsBreaksAndAngleBracketsFromSocialNickname() {
        assertThat(policy.sanitize("<b>굵게</b>")).isEqualTo("b굵게/b");
        assertThat(policy.sanitize("가\n나\t다")).isEqualTo("가 나 다");
        assertThat(policy.sanitize("<>\n")).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
    }

    @Test
    @DisplayName("직접 입력한 닉네임에 줄바꿈이나 꺾쇠가 있으면 거절한다")
    void rejectsBreaksAndAngleBracketsInTypedNickname() {
        for (String nickname : new String[]{"<b>굵게</b>", "가\n나", "탭\t문자", "줄\u2028구분", "a<b"}) {
            assertThatThrownBy(() -> policy.validate(nickname))
                    .as(nickname)
                    .isInstanceOf(BusinessException.class);
        }
    }

    @Test
    @DisplayName("이모지·기호·가운데 공백은 그대로 받는다")
    void acceptsEmojiAndSymbols() {
        assertThat(policy.validate("도깨비😀!")).isEqualTo("도깨비😀!");
        assertThat(policy.validate(" 잠 깨비 ")).isEqualTo("잠 깨비");
        assertThat(policy.validate("a&b=c")).isEqualTo("a&b=c");
    }

    @Test
    @DisplayName("10자로 자른 끝이 공백이면 공백 없이 저장한다")
    void trimsAfterTruncation() {
        assertThat(policy.sanitize("가나다라마바사아자 차카")).isEqualTo("가나다라마바사아자");
    }

    @Test
    @DisplayName("전각 공백·줄 바꿈 없는 공백도 자르기 전후에 앞뒤에서 뗀다")
    void trimsUnicodeSpaces() {
        // 10자로 자르면 전각 공백(U+3000)으로 끝난다
        assertThat(policy.sanitize("가나다라마바사아자　차카")).isEqualTo("가나다라마바사아자");
        assertThat(policy.sanitize(" 잠깨비 ")).isEqualTo("잠깨비");
        // 공백만 있으면 기본 이름이다
        assertThat(policy.sanitize("　 ")).isEqualTo(NicknamePolicy.DEFAULT_NICKNAME);
    }

    @Test
    @DisplayName("직접 입력한 닉네임도 유니코드 공백을 앞뒤에서 떼고 길이를 센다")
    void validateTrimsUnicodeSpaces() {
        assertThat(policy.validate("　잠깨비 ")).isEqualTo("잠깨비");
        // 떼고 나면 한 글자라 거절한다
        assertThatThrownBy(() -> policy.validate("잠　")).isInstanceOf(BusinessException.class);
    }
}
