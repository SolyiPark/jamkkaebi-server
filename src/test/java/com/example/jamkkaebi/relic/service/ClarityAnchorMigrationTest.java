package com.example.jamkkaebi.relic.service;

import com.example.jamkkaebi.relic.config.ClarityProperties;
import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.Clarity;
import com.example.jamkkaebi.relic.domain.UserRelic;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;

import java.time.Duration;
import java.time.LocalDateTime;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * 선명도 기간을 7일 / 14일에서 3일 / 6일로 바꿀 때 예전 기간으로 저장한 흐려짐 복구의 기준 시각을 옮기는 규칙 (CodeRabbit 리뷰 2026-12-09).
 *
 * <p>예전 데이터는 예전 기간의 정책으로 실제로 만든다 — 흐려짐 복구가 기준 시각을 저장하는 길({@link ClarityPolicy#anchorFor} →
 * {@link UserRelic#clearCarePlay})을 그대로 탄다.
 */
class ClarityAnchorMigrationTest {

    // 흐려짐으로 복구한(관리 플레이에 성공한) 시각
    private static final LocalDateTime RESTORED_AT = LocalDateTime.of(2026, 12, 1, 12, 0);

    private static final ClarityProperties LEGACY = new ClarityProperties(Duration.ofDays(7), Duration.ofDays(14), Duration.ofDays(3));
    private static final ClarityProperties CURRENT = new ClarityProperties(null, null, null);

    private final ClarityPolicy legacyPolicy = new ClarityPolicy(LEGACY, relic -> BuildingEffects.NONE);
    private final ClarityPolicy legacyLv3Policy = new ClarityPolicy(LEGACY, relic -> BuildingEffects.ofLevel(3));
    private final ClarityPolicy policy = new ClarityPolicy(CURRENT, relic -> BuildingEffects.NONE);
    private final ClarityPolicy lv3Policy = new ClarityPolicy(CURRENT, relic -> BuildingEffects.ofLevel(3));

    @Test
    @DisplayName("전제: 예전 기간으로 흐려짐 복구한 기준 시각을 새 기간으로 읽으면 돌보지 않았는데도 곧바로 재봉인이다")
    void 옮기지_않으면_재봉인() {
        assertThat(policy.clarityOf(restored(legacyPolicy), RESTORED_AT)).isEqualTo(Clarity.RESEALED);
        assertThat(lv3Policy.clarityOf(restored(legacyLv3Policy), RESTORED_AT)).isEqualTo(Clarity.RESEALED);
    }

    @Nested
    @DisplayName("예전 기간의 흐려짐 복구")
    class 예전_흐려짐_복구 {

        @Test
        @DisplayName("복구한 그 순간 막 흐려진 것으로 옮긴다 — 새 흐려짐 구간(3일)을 온전히 받는다")
        void 건물_없음() {
            UserRelic spirit = migrated(restored(legacyPolicy));

            assertThat(spirit.getClarityAnchorAt()).isEqualTo(RESTORED_AT.minusDays(3));
            assertThat(spirit.getLastPurifiedAt()).isEqualTo(RESTORED_AT);
            assertThat(policy.clarityOf(spirit, RESTORED_AT)).isEqualTo(Clarity.FADED);
            assertThat(policy.clarityOf(spirit, RESTORED_AT.plusDays(3).minusMinutes(1))).isEqualTo(Clarity.FADED);
            assertThat(policy.clarityOf(spirit, RESTORED_AT.plusDays(3))).isEqualTo(Clarity.RESEALED);
            assertThat(policy.resealAt(spirit, RESTORED_AT)).isEqualTo(RESTORED_AT.plusDays(3));
        }

        @Test
        @DisplayName("그때 건물 Lv.3 으로 받은 하루 연장(8일)도 그대로 옮긴다 — 4일 흐려짐 기준으로 막 흐려짐")
        void 건물_Lv3() {
            UserRelic spirit = migrated(restored(legacyLv3Policy));

            assertThat(spirit.getClarityAnchorAt()).isEqualTo(RESTORED_AT.minusDays(4));
            assertThat(lv3Policy.clarityOf(spirit, RESTORED_AT)).isEqualTo(Clarity.FADED);
            assertThat(lv3Policy.resealAt(spirit, RESTORED_AT)).isEqualTo(RESTORED_AT.plusDays(3));
        }

        @Test
        @DisplayName("옮긴 기준 시각은 다시 옮기지 않는다 (새 기간의 흐려짐 복구와 같은 모양이 된다)")
        void 한_번만() {
            UserRelic spirit = migrated(restored(legacyPolicy));

            assertThat(ClarityAnchorMigration.translatedAnchor(spirit, CURRENT.fadedAfter())).isNull();
        }
    }

    @Nested
    @DisplayName("옮기지 않는 기준 시각")
    class 그대로 {

        @Test
        @DisplayName("새 기간으로 흐려짐 복구한 기준 시각 (3일, Lv.3 이면 4일 당김) — 그대로 흐려짐이다")
        void 새_흐려짐_복구() {
            UserRelic spirit = restored(policy);
            UserRelic lv3 = restored(lv3Policy);

            assertThat(ClarityAnchorMigration.translatedAnchor(spirit, CURRENT.fadedAfter())).isNull();
            assertThat(ClarityAnchorMigration.translatedAnchor(lv3, CURRENT.fadedAfter())).isNull();
            assertThat(policy.clarityOf(spirit, RESTORED_AT)).isEqualTo(Clarity.FADED);
            assertThat(lv3Policy.clarityOf(lv3, RESTORED_AT)).isEqualTo(Clarity.FADED);
        }

        @Test
        @DisplayName("선명 복구·최초 완료(기준 시각 = 마지막 정화)는 실제로 흐른 시간이라 그대로 둔다")
        void 선명() {
            UserRelic careClear = completed();
            careClear.clearCarePlay(legacyPolicy.anchorFor(careClear, Clarity.CLEAR, RESTORED_AT), RESTORED_AT);

            assertThat(ClarityAnchorMigration.translatedAnchor(completed(), CURRENT.fadedAfter())).isNull();
            assertThat(ClarityAnchorMigration.translatedAnchor(careClear, CURRENT.fadedAfter())).isNull();
        }

        @Test
        @DisplayName("미완료 유물, 예전 흐려짐 기간과 하루 단위로 맞지 않는 간격은 흐려짐 복구가 만든 값이 아니다")
        void 그_밖() {
            UserRelic inProgress = UserRelic.acquired(1L, 1, RESTORED_AT);
            UserRelic offByHour = completed();
            offByHour.clearCarePlay(RESTORED_AT.minusDays(7).minusHours(1), RESTORED_AT);
            UserRelic tooFar = completed();
            tooFar.clearCarePlay(RESTORED_AT.minusDays(9), RESTORED_AT);

            assertThat(ClarityAnchorMigration.translatedAnchor(inProgress, CURRENT.fadedAfter())).isNull();
            assertThat(ClarityAnchorMigration.translatedAnchor(offByHour, CURRENT.fadedAfter())).isNull();
            assertThat(ClarityAnchorMigration.translatedAnchor(tooFar, CURRENT.fadedAfter())).isNull();
        }
    }

    // 이 정책으로 RESTORED_AT 에 흐려짐까지 복구한 도깨비
    private static UserRelic restored(ClarityPolicy by) {
        UserRelic spirit = completed();
        spirit.clearCarePlay(by.anchorFor(spirit, Clarity.FADED, RESTORED_AT), RESTORED_AT);
        return spirit;
    }

    private static UserRelic migrated(UserRelic spirit) {
        LocalDateTime translated = ClarityAnchorMigration.translatedAnchor(spirit, CURRENT.fadedAfter());
        assertThat(translated).isNotNull();
        spirit.migrateClarityAnchor(translated);
        return spirit;
    }

    // 오염 관리까지 마친 도깨비 (RESTORED_AT 보다 한참 전)
    private static UserRelic completed() {
        LocalDateTime purifiedAt = RESTORED_AT.minusDays(30);
        UserRelic spirit = UserRelic.acquired(1L, 1, purifiedAt.minusDays(1));
        spirit.clearFirstPlay(purifiedAt);
        spirit.clearFirstPlay(purifiedAt);
        spirit.clearFirstPlay(purifiedAt);
        return spirit;
    }
}
