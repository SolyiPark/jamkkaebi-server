package com.example.jamkkaebi.relic.service;

import com.example.jamkkaebi.global.migration.DataMigration;
import com.example.jamkkaebi.global.migration.DataMigrationRepository;
import com.example.jamkkaebi.global.time.GameClock;
import com.example.jamkkaebi.relic.config.ClarityProperties;
import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.repository.UserRelicRepository;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.SmartInitializingSingleton;
import org.springframework.stereotype.Component;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.support.TransactionTemplate;

import java.time.Duration;
import java.time.LocalDateTime;

/**
 * 선명도 기간을 7일 흐려짐 / 14일 재봉인에서 바꾼 뒤(2026-12-09, 기본 3일 / 6일), 예전 기간으로 저장한 흐려짐 복구의 기준 시각을 옮긴다.
 *
 * <p>흐려짐으로 복구하면 기준 시각을 {@code 마지막 정화 - 흐려짐 기간}으로 저장한다({@link ClarityPolicy#anchorFor}) — 기간이 계산식이
 * 아니라 값으로 들어가 있다. 예전 기간(7일, 그 시대 건물 Lv.3 이면 8일)으로 당긴 기준 시각을 새 기간으로 읽으면, 방금 흐려짐으로 올린
 * 정령이 돌보지 않았는데도 곧바로 재봉인으로 계산된다. 그래서 {@code 마지막 정화 - 기준 시각}이 예전 흐려짐 기간과 정확히 같은 행만
 * {@code 마지막 정화 - (지금 흐려짐 기간 + 그때 받은 연장)}으로 옮긴다 — 마지막 정화 때 막 흐려졌다는 뜻이 그대로 남는다.
 *
 * <ul>
 *   <li>선명 복구·최초 완료의 기준 시각(마지막 정화와 같음)과 비어 있는 기준 시각(마지막 정화로 읽음)은 건드리지 않는다 — 실제로 흐른
 *       시간이라 새 기간으로 읽는 것이 맞다.</li>
 *   <li>요청을 받기 전(싱글턴을 다 만든 뒤, 웹 서버를 열기 전)에 돈다. 예전 기준 시각을 재봉인으로 읽은 관리 플레이가 그 사이에 시작되지 않게 한다.</li>
 *   <li>마치면 {@link DataMigration} 에 남겨 다시 돌지 않는다. 새 기간이 예전 기간과 같으면 옮길 것이 없어 표식도 남기지 않는다.</li>
 * </ul>
 */
@Component
public class ClarityAnchorMigration implements SmartInitializingSingleton {

    static final String ID = "2026-12-09-clarity-anchor-legacy-faded";

    // 바꾸기 전 흐려짐 기간 (ClarityProperties 의 예전 기본값. 운영에서 app.clarity 를 따로 정한 적이 없다)
    static final Duration LEGACY_FADED_AFTER = Duration.ofDays(7);

    private static final Logger log = LoggerFactory.getLogger(ClarityAnchorMigration.class);

    // 건물이 늘려 줄 수 있는 선명 유지 일수의 최대 (Lv.3 부터 1일)
    private static final long MAX_EXTRA_CLEAR_DAYS = BuildingEffects.ofLevel(Integer.MAX_VALUE).extraClearDays();

    private final ClarityProperties properties;
    private final UserRelicRepository userRelicRepository;
    private final DataMigrationRepository migrationRepository;
    private final GameClock gameClock;
    private final TransactionTemplate transaction;

    public ClarityAnchorMigration(ClarityProperties properties,
                                  UserRelicRepository userRelicRepository,
                                  DataMigrationRepository migrationRepository,
                                  GameClock gameClock,
                                  PlatformTransactionManager transactionManager) {
        this.properties = properties;
        this.userRelicRepository = userRelicRepository;
        this.migrationRepository = migrationRepository;
        this.gameClock = gameClock;
        this.transaction = new TransactionTemplate(transactionManager);
    }

    @Override
    public void afterSingletonsInstantiated() {
        migrate();
    }

    /**
     * 옮길 기준 시각을 옮긴다. 이미 마쳤거나 기간이 예전과 같으면 아무것도 하지 않는다.
     *
     * @return 옮긴 유물 수
     */
    public int migrate() {
        Duration fadedAfter = properties.fadedAfter();
        if (fadedAfter.equals(LEGACY_FADED_AFTER)) {
            return 0;
        }
        Integer moved = transaction.execute(status -> {
            if (migrationRepository.existsById(ID)) {
                return 0;
            }
            int count = 0;
            for (UserRelic userRelic : userRelicRepository.findAllWithClarityAnchorBeforeLastPurified()) {
                LocalDateTime translated = translatedAnchor(userRelic, fadedAfter);
                if (translated != null) {
                    userRelic.migrateClarityAnchor(translated);
                    count++;
                }
            }
            migrationRepository.save(new DataMigration(ID, gameClock.now()));
            return count;
        });
        int result = moved == null ? 0 : moved;
        if (result > 0) {
            log.info("예전 선명도 기간(흐려짐 {})으로 저장한 흐려짐 복구 {}건의 기준 시각을 흐려짐 {} 기준으로 옮겼습니다",
                    LEGACY_FADED_AFTER, result, fadedAfter);
        }
        return result;
    }

    /**
     * 예전 기간으로 흐려짐 복구한 기준 시각이면 새 기간으로 옮긴 기준 시각, 아니면 {@code null}.
     * {@code 마지막 정화 - 기준 시각}이 예전 흐려짐 기간 + 0 ~ 최대 연장일(정확히 하루 단위)일 때만 그렇다.
     */
    static LocalDateTime translatedAnchor(UserRelic userRelic, Duration fadedAfter) {
        LocalDateTime anchor = userRelic.getClarityAnchorAt();
        LocalDateTime lastPurifiedAt = userRelic.getLastPurifiedAt();
        if (!userRelic.isCompleted() || anchor == null || lastPurifiedAt == null) {
            return null;
        }
        Duration extension = Duration.between(anchor, lastPurifiedAt).minus(LEGACY_FADED_AFTER);
        long extraDays = extension.toDays();
        if (extension.isNegative() || extraDays > MAX_EXTRA_CLEAR_DAYS || !extension.equals(Duration.ofDays(extraDays))) {
            return null;
        }
        return lastPurifiedAt.minus(fadedAfter.plus(extension));
    }
}
