package com.example.jamkkaebi.relic.config;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.time.Duration;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

/**
 * 선명도 기간 — 흐려짐 구간이 사라지는 설정을 기동에서 막는지.
 */
class ClarityPropertiesTest {

    @Test
    @DisplayName("설정이 없으면 7일 흐려짐 · 14일 재봉인 · 3일 전 예고")
    void 기본값() {
        ClarityProperties properties = new ClarityProperties(null, null, null);

        assertThat(properties.fadedAfter()).isEqualTo(Duration.ofDays(7));
        assertThat(properties.resealedAfter()).isEqualTo(Duration.ofDays(14));
        assertThat(properties.resealWarningBefore()).isEqualTo(Duration.ofDays(3));
    }

    @Test
    @DisplayName("흐려짐이 재봉인보다 늦거나 같으면 거절한다 — 흐려짐으로 복구한 정령이 곧바로 재봉인으로 계산된다")
    void 흐려짐은_재봉인보다_먼저() {
        assertThatThrownBy(() -> new ClarityProperties(Duration.ofDays(14), Duration.ofDays(14), null))
                .isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> new ClarityProperties(Duration.ofDays(20), null, null))
                .isInstanceOf(IllegalArgumentException.class);
        assertThatThrownBy(() -> new ClarityProperties(Duration.ZERO, null, null))
                .isInstanceOf(IllegalArgumentException.class);
    }

    @Test
    @DisplayName("재봉인 예고가 음수면 거절한다")
    void 예고() {
        assertThatThrownBy(() -> new ClarityProperties(null, null, Duration.ofDays(-1)))
                .isInstanceOf(IllegalArgumentException.class);
    }
}
