package com.example.jamkkaebi.box.config;

import org.springframework.boot.context.properties.ConfigurationProperties;

import java.time.Duration;

/**
 * 일일 상자 수치
 *
 * @param workbenchCapacity  작업대에 동시에 올릴 수 있는 미확인 유물 수. 가득 차면 어떤 경로로도
 *                           상자를 열 수 없다 — 상자를 쌓아두지 못하게 막아 정화 플레이로 유도한다
 * @param newCardWeight      미획득 카드 가중치
 * @param duplicateWeight    중복 카드 가중치
 * @param pityThreshold      한 유물이 이 횟수만큼 연속으로 안 나오면 다음 상자에서 확정 등장
 * @param duplicateJeongseong 중복 카드 1장이 주는 정성
 * @param purchasePrice      정성으로 상자를 더 여는 값. <b>음수면 구매 경로가 닫힌다</b>
 * @param purchaseDailyLimit 1일 구매 상한. <b>0 이하면 상한이 없다</b>. 기본값은 0(상한 없음)이다
 * @param logRetention       상자 기록 보관 기간. <b>하루 이상</b>이어야 한다 — 상자 기록은 24시간 동안 멱등 키로 쓰인다
 * @param freeInterval       무료 상자를 연 뒤 다음 무료 상자가 열리기까지의 간격. 게임 날짜(자정)와 관계없다
 */
@ConfigurationProperties(prefix = "app.box")
public record BoxProperties(
        Integer workbenchCapacity,
        Integer newCardWeight,
        Integer duplicateWeight,
        Integer pityThreshold,
        Integer duplicateJeongseong,
        Integer purchasePrice,
        Integer purchaseDailyLimit,
        Duration logRetention,
        Duration freeInterval
) {

    public BoxProperties {
        workbenchCapacity = orDefault(workbenchCapacity, 3);
        newCardWeight = orDefault(newCardWeight, 70);
        duplicateWeight = orDefault(duplicateWeight, 30);
        pityThreshold = orDefault(pityThreshold, 7);
        duplicateJeongseong = orDefault(duplicateJeongseong, 5);
        purchasePrice = orDefault(purchasePrice, 20);
        purchaseDailyLimit = orDefault(purchaseDailyLimit, 0);
        logRetention = logRetention == null ? Duration.ofDays(30) : logRetention;
        freeInterval = freeInterval == null ? Duration.ofHours(24) : freeInterval;
        // 잘못된 값은 상자를 여는 순간에야 드러난다(가중치 합 0 이면 뽑기에서 예외, 작업대 0칸이면 아무도 못 연다). 기동에서 막는다.
        // 구매가·구매 상한은 범위 밖 값을 스위치로 쓰므로(음수 = 구매 닫힘, 0 이하 = 상한 없음) 검사하지 않는다
        require(workbenchCapacity >= 1, "작업대 칸 수(workbench-capacity)는 1 이상이어야 합니다: " + workbenchCapacity);
        require(newCardWeight >= 0 && duplicateWeight >= 0 && newCardWeight + duplicateWeight > 0,
                "카드 가중치(new-card-weight · duplicate-weight)는 0 이상이고 합이 1 이상이어야 합니다: %d · %d"
                        .formatted(newCardWeight, duplicateWeight));
        require(pityThreshold >= 1, "천장(pity-threshold)은 1 이상이어야 합니다 — 0 이면 모든 상자가 확정 등장이 됩니다: " + pityThreshold);
        require(duplicateJeongseong >= 0,
                "중복 환전량(duplicate-jeongseong)은 0 이상이어야 합니다: " + duplicateJeongseong);
        // 기록은 24시간 동안 같은 요청의 재시도를 알아보는 멱등 키다. 정리는 날 단위(logRetention.toDays())라 하루보다 짧으면 0일이 되어
        // 어제 기록까지 지운다 — 자정 직전에 연 상자를 자정 뒤에 다시 요청하면 기록이 없어 새 상자를 열고 비용을 또 받는다
        require(logRetention.compareTo(MIN_LOG_RETENTION) >= 0,
                "상자 기록 보관 기간(log-retention)은 하루 이상이어야 합니다 — 기록이 24시간 동안 재시도를 알아보는 멱등 키라서입니다: " + logRetention);
        // 무료 상자는 마지막 무료 기록으로 판정한다. 기록이 간격보다 먼저 지워지면 간격이 끝나기 전에 다시 열린다.
        // 정리는 날 단위로 자르므로(36h → 1일) 실제로 남는 일수와 비교한다 — 그 일수만큼은 어느 시각에 연 기록도 남는다
        Duration keptAtLeast = Duration.ofDays(logRetention.toDays());
        require(freeInterval.isPositive() && freeInterval.compareTo(keptAtLeast) <= 0,
                "무료 상자 간격(free-interval)은 0보다 길고 기록이 실제로 남는 기간(보관 기간 %s 을 날 단위로 자른 %d일) 이하여야 합니다: %s"
                        .formatted(logRetention, logRetention.toDays(), freeInterval));
    }

    // 상자 기록의 멱등 키 수명(24시간)
    private static final Duration MIN_LOG_RETENTION = Duration.ofDays(1);

    private static void require(boolean valid, String message) {
        if (!valid) {
            throw new IllegalArgumentException(message);
        }
    }

    // 음수면 구매 불가능
    public boolean purchasable() {
        return purchasePrice >= 0;
    }

    /**
     * 1일 구매 상한이 걸려 있는가.
     *
     * <p>상한 없음을 {@code null} 로 두지 않는 이유는, 기본값이 있는 설정에서는 키를 지우거나 비워도
     * 기본값이 들어와 {@code null} 에 영영 닿지 않기 때문이다. 그래서 구매가와 같은 방식으로
     * <b>범위를 벗어난 값</b>을 스위치로 쓴다 — 0 이하면 무제한이다. 기본값(0)도 무제한이다.
     */
    public boolean hasPurchaseDailyLimit() {
        return purchaseDailyLimit > 0;
    }

    private static Integer orDefault(Integer value, int defaultValue) {
        return value == null ? defaultValue : value;
    }
}
