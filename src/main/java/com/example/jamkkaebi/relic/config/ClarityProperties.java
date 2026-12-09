package com.example.jamkkaebi.relic.config;

import org.springframework.boot.context.properties.ConfigurationProperties;

import java.time.Duration;

/**
 * 선명도 기간. 3일 흐려짐 / 6일 재봉인 — 3일마다 한 단계씩 떨어진다. 재봉인 예고는 1일 전.
 *
 * @param fadedAfter          이 기간을 넘겨 방치하면 흐려진다
 * @param resealedAfter       이 기간을 넘겨 방치하면 재봉인된다
 * @param resealWarningBefore 재봉인 며칠 전에 예고 알림을 보낼지 (알림 구현은 M4)
 */
@ConfigurationProperties(prefix = "app.clarity")
public record ClarityProperties(
        Duration fadedAfter,
        Duration resealedAfter,
        Duration resealWarningBefore
) {

    public ClarityProperties {
        fadedAfter = fadedAfter == null ? Duration.ofDays(3) : fadedAfter;
        resealedAfter = resealedAfter == null ? Duration.ofDays(6) : resealedAfter;
        resealWarningBefore = resealWarningBefore == null ? Duration.ofDays(1) : resealWarningBefore;
        // 흐려짐이 재봉인보다 늦거나 같으면 흐려짐 구간이 없어진다 — 흐려짐으로 복구한 정령(기준 시각 = 지금 - 흐려짐 기간)이 곧바로 재봉인으로 계산된다
        if (!fadedAfter.isPositive() || resealedAfter.compareTo(fadedAfter) <= 0) {
            throw new IllegalArgumentException("선명도 기간은 0 < 흐려짐(faded-after) < 재봉인(resealed-after) 이어야 합니다: %s · %s"
                    .formatted(fadedAfter, resealedAfter));
        }
        if (resealWarningBefore.isNegative()) {
            throw new IllegalArgumentException("재봉인 예고(reseal-warning-before)는 0 이상이어야 합니다: " + resealWarningBefore);
        }
    }
}
