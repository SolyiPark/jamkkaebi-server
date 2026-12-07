package com.example.jamkkaebi.box.config;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.time.Duration;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatCode;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

/**
 * 상자 수치 — 기본값과, 상자를 여는 순간에야 드러날 잘못된 값을 기동에서 막는지.
 */
class BoxPropertiesTest {

    @Test
    @DisplayName("설정이 없으면 기획서 기본값을 쓴다")
    void 기본값() {
        BoxProperties properties = defaults();

        assertThat(properties.workbenchCapacity()).isEqualTo(3);
        assertThat(properties.newCardWeight() + properties.duplicateWeight()).isEqualTo(100);
        assertThat(properties.pityThreshold()).isEqualTo(7);
        assertThat(properties.purchasable()).isTrue();
        assertThat(properties.hasPurchaseDailyLimit()).as("1일 구매 상한은 기본으로 없다").isFalse();
    }

    @Test
    @DisplayName("가중치 합이 0 이면 뽑기가 예외로 끝나므로 기동에서 거절한다 — 한쪽만 0 은 된다")
    void 가중치() {
        assertThatThrownBy(() -> with(null, 0, 0, null)).isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> with(null, -1, 30, null)).isInstanceOf(IllegalArgumentException.class);
        assertThatCode(() -> with(null, 100, 0, null)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("작업대 0칸·천장 0회는 상자를 아무도 못 열거나 모두 확정 등장이 되므로 거절한다")
    void 작업대와_천장() {
        assertThatThrownBy(() -> with(0, null, null, null)).isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> with(null, null, null, 0)).isInstanceOf(IllegalArgumentException.class);
    }

    @Test
    @DisplayName("구매가 음수(구매 닫힘)·구매 상한 0(상한 없음)은 스위치라 받는다")
    void 구매_스위치() {
        BoxProperties properties = new BoxProperties(null, null, null, null, null, -1, 0, null, null);

        assertThat(properties.purchasable()).isFalse();
        assertThat(properties.hasPurchaseDailyLimit()).isFalse();
    }

    @Test
    @DisplayName("중복 환전량이 음수거나 기록 보관 기간이 0 이하면 거절한다")
    void 환전량과_보관_기간() {
        assertThatThrownBy(() -> new BoxProperties(null, null, null, null, -1, null, null, null, null))
                .isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> new BoxProperties(null, null, null, null, null, null, null, Duration.ZERO, null))
                .isInstanceOf(IllegalArgumentException.class);
    }

    @Test
    @DisplayName("기록 보관 기간이 하루보다 짧으면 거절한다 — 정리가 어제 기록까지 지워 자정 넘어 재시도한 상자를 다시 열게 된다")
    void 보관_기간_하루_이상() {
        assertThatThrownBy(() -> retention(Duration.ofHours(1))).isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> retention(Duration.ofHours(23))).isInstanceOf(IllegalArgumentException.class);
        assertThatCode(() -> retention(Duration.ofDays(1))).doesNotThrowAnyException();
        assertThat(defaults().logRetention()).isEqualTo(Duration.ofDays(30));
    }

    @Test
    @DisplayName("무료 상자 간격은 기본 24시간이고, 0 이하거나 기록 보관 기간보다 길면 거절한다")
    void 무료_상자_간격() {
        assertThat(defaults().freeInterval()).isEqualTo(Duration.ofHours(24));
        assertThatThrownBy(() -> freeInterval(Duration.ZERO)).isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> freeInterval(Duration.ofDays(31))).isInstanceOf(IllegalArgumentException.class);
        assertThatCode(() -> freeInterval(Duration.ofHours(12))).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("정리는 보관 기간을 날 단위로 잘라 쓰므로, 무료 상자 간격도 잘린 일수와 비교한다 — 36시간 보관이면 1일까지")
    void 무료_상자_간격은_잘린_보관_일수_이하() {
        assertThatThrownBy(() -> new BoxProperties(null, null, null, null, null, null, null,
                Duration.ofHours(36), Duration.ofHours(36)))
                .isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> new BoxProperties(null, null, null, null, null, null, null,
                Duration.ofHours(36), Duration.ofHours(25)))
                .isInstanceOf(IllegalArgumentException.class);
        assertThatCode(() -> new BoxProperties(null, null, null, null, null, null, null,
                Duration.ofHours(36), Duration.ofHours(24)))
                .doesNotThrowAnyException();
    }

    private static BoxProperties freeInterval(Duration freeInterval) {
        return new BoxProperties(null, null, null, null, null, null, null, null, freeInterval);
    }

    private static BoxProperties retention(Duration logRetention) {
        return new BoxProperties(null, null, null, null, null, null, null, logRetention, Duration.ofHours(1));
    }

    private static BoxProperties defaults() {
        return new BoxProperties(null, null, null, null, null, null, null, null, null);
    }

    private static BoxProperties with(Integer capacity, Integer newWeight, Integer duplicateWeight, Integer pity) {
        return new BoxProperties(capacity, newWeight, duplicateWeight, pity, null, null, null, null, null);
    }
}
