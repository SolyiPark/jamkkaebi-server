package com.example.jamkkaebi.relic.service;

import com.example.jamkkaebi.global.migration.DataMigrationRepository;
import com.example.jamkkaebi.global.time.GameClock;
import com.example.jamkkaebi.relic.config.ClarityProperties;
import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.Clarity;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.repository.UserRelicRepository;
import jakarta.persistence.EntityManager;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.annotation.Transactional;

import java.time.Duration;
import java.time.LocalDateTime;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * 기준 시각 마이그레이션을 실제 테이블에서 돌린다 — 예전 흐려짐 복구만 옮기고, 마친 표식을 남겨 다시 돌지 않는다.
 *
 * <p>기동할 때 이미 한 번 돌아 표식이 있으므로 시험마다 지우고 다시 돌린다. 시험이 끝나면 되돌린다({@code @Transactional}).
 */
@SpringBootTest
@Transactional
class ClarityAnchorMigrationDbTest {

    private static final LocalDateTime RESTORED_AT = LocalDateTime.of(2026, 12, 1, 12, 0);
    private static final ClarityProperties LEGACY = new ClarityProperties(Duration.ofDays(7), Duration.ofDays(14), Duration.ofDays(3));

    @Autowired
    private ClarityAnchorMigration migration;

    @Autowired
    private UserRelicRepository userRelicRepository;

    @Autowired
    private DataMigrationRepository migrationRepository;

    @Autowired
    private ClarityProperties properties;

    @Autowired
    private GameClock gameClock;

    @Autowired
    private PlatformTransactionManager transactionManager;

    @Autowired
    private EntityManager entityManager;

    @BeforeEach
    void forgetMigration() {
        migrationRepository.deleteById(ClarityAnchorMigration.ID);
        migrationRepository.flush();
    }

    @Test
    @DisplayName("예전 기간의 흐려짐 복구(7일·8일 당김)만 옮기고, 새 흐려짐 복구와 선명은 그대로 둔다")
    void 옮김() {
        ClarityPolicy legacy = new ClarityPolicy(LEGACY, relic -> BuildingEffects.NONE);
        ClarityPolicy legacyLv3 = new ClarityPolicy(LEGACY, relic -> BuildingEffects.ofLevel(3));
        ClarityPolicy current = new ClarityPolicy(properties, relic -> BuildingEffects.NONE);
        Long legacyFaded = saved(101, legacy, Clarity.FADED);
        Long legacyLv3Faded = saved(102, legacyLv3, Clarity.FADED);
        Long newFaded = saved(103, current, Clarity.FADED);
        Long clear = saved(104, legacy, Clarity.CLEAR);
        Long untouched = userRelicRepository.save(UserRelic.acquired(9001L, 105, RESTORED_AT)).getId();

        assertThat(migration.migrate()).isEqualTo(2);
        entityManager.flush();
        entityManager.clear();

        assertThat(anchorOf(legacyFaded)).isEqualTo(RESTORED_AT.minusDays(3));
        assertThat(anchorOf(legacyLv3Faded)).isEqualTo(RESTORED_AT.minusDays(4));
        assertThat(anchorOf(newFaded)).isEqualTo(RESTORED_AT.minusDays(3));
        assertThat(anchorOf(clear)).isEqualTo(RESTORED_AT);
        assertThat(anchorOf(untouched)).isNull();
        UserRelic moved = userRelicRepository.findById(legacyFaded).orElseThrow();
        assertThat(moved.getLastPurifiedAt()).isEqualTo(RESTORED_AT);
        assertThat(moved.getCareCount()).isEqualTo(1);
        assertThat(current.clarityOf(moved, RESTORED_AT)).isEqualTo(Clarity.FADED);
        assertThat(current.clarityOf(userRelicRepository.findById(newFaded).orElseThrow(), RESTORED_AT)).isEqualTo(Clarity.FADED);
        assertThat(migrationRepository.existsById(ClarityAnchorMigration.ID)).isTrue();
    }

    @Test
    @DisplayName("마친 표식이 있으면 다시 돌지 않는다")
    void 한_번만() {
        Long legacyFaded = saved(111, new ClarityPolicy(LEGACY, relic -> BuildingEffects.NONE), Clarity.FADED);

        assertThat(migration.migrate()).isEqualTo(1);
        assertThat(migration.migrate()).isZero();
        entityManager.flush();
        entityManager.clear();

        assertThat(anchorOf(legacyFaded)).isEqualTo(RESTORED_AT.minusDays(3));
    }

    @Test
    @DisplayName("흐려짐 기간이 예전(7일) 그대로면 옮길 것이 없어 아무것도 바꾸지 않고 표식도 남기지 않는다")
    void 예전_기간_그대로() {
        Long legacyFaded = saved(121, new ClarityPolicy(LEGACY, relic -> BuildingEffects.NONE), Clarity.FADED);
        var legacyConfigured = new ClarityAnchorMigration(LEGACY, userRelicRepository, migrationRepository, gameClock, transactionManager);

        assertThat(legacyConfigured.migrate()).isZero();
        entityManager.flush();
        entityManager.clear();

        assertThat(anchorOf(legacyFaded)).isEqualTo(RESTORED_AT.minusDays(7));
        assertThat(migrationRepository.existsById(ClarityAnchorMigration.ID)).isFalse();
    }

    // 이 정책으로 RESTORED_AT 에 이 선명도까지 복구해 저장한 유물
    private Long saved(int relicId, ClarityPolicy by, Clarity reached) {
        LocalDateTime purifiedAt = RESTORED_AT.minusDays(30);
        UserRelic spirit = UserRelic.acquired(9001L, relicId, purifiedAt.minusDays(1));
        spirit.clearFirstPlay(purifiedAt);
        spirit.clearFirstPlay(purifiedAt);
        spirit.clearFirstPlay(purifiedAt);
        spirit.clearCarePlay(by.anchorFor(spirit, reached, RESTORED_AT), RESTORED_AT);
        return userRelicRepository.saveAndFlush(spirit).getId();
    }

    private LocalDateTime anchorOf(Long id) {
        return userRelicRepository.findById(id).orElseThrow().getClarityAnchorAt();
    }
}
