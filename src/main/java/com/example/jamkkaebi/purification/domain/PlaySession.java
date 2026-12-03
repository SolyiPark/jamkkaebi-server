package com.example.jamkkaebi.purification.domain;

import com.example.jamkkaebi.global.common.BaseTimeEntity;
import com.example.jamkkaebi.relic.domain.Clarity;
import com.example.jamkkaebi.relic.domain.Difficulty;
import com.example.jamkkaebi.relic.domain.EntryRoute;
import com.example.jamkkaebi.relic.domain.Phase;
import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.EnumType;
import jakarta.persistence.Enumerated;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import lombok.AccessLevel;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import org.hibernate.annotations.DynamicUpdate;

import java.time.LocalDateTime;

/**
 * 유물 정화 한 판.
 *
 * <p><b>서버는 보드를 재현하지 않는다</b> 그래서 결과 보고 때 보는 것은 넷뿐이다.
 * ⑴ 발급한 세션인지 ⑵ 이미 정산했는지 ⑶ 탭·정찰·보너스 타일이 상한을 넘지 않는지 ⑷ 경과 시간이 너무 짧지 않은지.
 *
 * <p><b>실패도 행을 남긴다.</b> 실패 사유는 난이도 조정 데이터다.
 */
@DynamicUpdate
@Entity
@Table(
        name = "play_sessions",
        uniqueConstraints = @UniqueConstraint(
                name = "uk_play_sessions_token", columnNames = "session_token"),
        indexes = {
                @Index(name = "idx_play_sessions_owner_relic", columnList = "user_id, user_relic_id"),
                @Index(name = "idx_play_sessions_expires", columnList = "expires_at")
        }
)
@Getter
@NoArgsConstructor(access = AccessLevel.PROTECTED)
public class PlaySession extends BaseTimeEntity {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    // 1회용 세션 토큰. 결과 보고 경로에 실리며 무작위 URL-safe 문자열이다.
    @Column(name = "session_token", nullable = false, length = 64)
    private String sessionToken;

    @Column(name = "user_id", nullable = false)
    private Long userId;

    @Column(name = "user_relic_id", nullable = false)
    private Long userRelicId;

    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private Phase phase;

    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private Difficulty difficulty;

    @Enumerated(EnumType.STRING)
    @Column(name = "entry_route", nullable = false, length = 20)
    private EntryRoute entryRoute;

    /**
     * 관리 플레이를 시작할 때의 선명도. 최초 정화면 {@code null}.
     * 정산은 이 선명도에서 한 칸(어려움·쉬움은 바로 선명) 올린다 ({@code PurificationService.reachedClarity}).
     */
    @Enumerated(EnumType.STRING)
    @Column(name = "plan_clarity", length = 20)
    private Clarity planClarity;

    // 보드 재현용 시드
    @Column(name = "board_seed", nullable = false)
    private long boardSeed;

    // 발급 시점의 탭 예산
    @Column(name = "tap_budget", nullable = false)
    private int tapBudget;

    @Column(name = "scout_limit", nullable = false)
    private int scoutLimit;

    @Enumerated(EnumType.STRING)
    @Column(nullable = false, length = 20)
    private SessionStatus status;

    @Column(name = "started_at", nullable = false)
    private LocalDateTime startedAt;

    @Column(name = "expires_at", nullable = false)
    private LocalDateTime expiresAt;

    // 결과 컬럼
    @Enumerated(EnumType.STRING)
    @Column(length = 20)
    private PlayResult result;

    @Enumerated(EnumType.STRING)
    @Column(name = "fail_reason", length = 20)
    private FailReason failReason;

    @Column(name = "taps_used")
    private Integer tapsUsed;

    @Column(name = "scouts_used")
    private Integer scoutsUsed;

    @Column(name = "damage_final")
    private Integer damageFinal;

    @Column(name = "bonus_jeongseong_tiles")
    private Integer bonusJeongseongTiles;

    @Column(name = "is_perfect")
    private Boolean perfect;

    @Column(name = "jeongseong_earned")
    private Integer jeongseongEarned;

    @Column(name = "ended_at")
    private LocalDateTime endedAt;

    /**
     * 이 정산으로 시대가 완성되어 지급한 건물. 없으면 {@code null}. 같은 내용의 재보고가 처음 정산과 같은 {@code buildingAwarded} 를
     * 돌려주려고 남긴다 — 건물은 한 번만 지급되므로 재보고 때 다시 계산하면 늘 "이미 있음"이 되어 빠진다.
     */
    @Column(name = "awarded_building_id")
    private Integer awardedBuildingId;

    /**
     * 지급할 때의 건물 레벨. 재보고는 지금 레벨이 아니라 이 값을 싣는다 — 지급 뒤 건물을 올렸어도 처음 응답과 같아야 한다.
     * 레벨을 남기기 전에 지급을 기록한 세션은 {@code null} 이다.
     */
    @Column(name = "awarded_building_level")
    private Integer awardedBuildingLevel;

    @Builder
    private PlaySession(String sessionToken, Long userId, Long userRelicId, Phase phase, Clarity planClarity,
                        Difficulty difficulty, EntryRoute entryRoute, long boardSeed, int tapBudget, int scoutLimit,
                        LocalDateTime startedAt, LocalDateTime expiresAt) {
        this.sessionToken = sessionToken;
        this.userId = userId;
        this.userRelicId = userRelicId;
        this.phase = phase;
        this.planClarity = planClarity;
        this.difficulty = difficulty;
        this.entryRoute = entryRoute;
        this.boardSeed = boardSeed;
        this.tapBudget = tapBudget;
        this.scoutLimit = scoutLimit;
        this.status = SessionStatus.ISSUED;
        this.startedAt = startedAt;
        this.expiresAt = expiresAt;
    }

    public boolean isSettled() {
        return status == SessionStatus.SETTLED;
    }

    public boolean isReportable(LocalDateTime now) {
        return status == SessionStatus.ISSUED && now.isBefore(expiresAt);
    }

    /**
     * 계획 선명도가 비어 있는 관리 세션(계획 선명도를 저장하기 전에 시작한 세션)에 출발 선명도를 정해 둔다.
     * 정산 전에 한 번만 정해, 정산·응답·같은 내용의 재보고가 같은 값을 쓰게 한다. 이미 있으면 바꾸지 않는다.
     */
    public void fillPlanClarity(Clarity clarity) {
        if (planClarity == null && entryRoute == EntryRoute.CARE) {
            planClarity = clarity;
        }
    }

    public void supersede() {
        if (status == SessionStatus.ISSUED) {
            status = SessionStatus.SUPERSEDED;
        }
    }

    // 이 정산으로 지급한 건물과 그때의 레벨을 남긴다. 정산과 같은 트랜잭션에서 부른다
    public void recordAwardedBuilding(Integer buildingId, int level) {
        this.awardedBuildingId = buildingId;
        this.awardedBuildingLevel = level;
    }

    // 결과를 기록하고 정산 완료로 넘긴다.
    public void settle(Settlement settlement, LocalDateTime endedAt) {
        this.status = SessionStatus.SETTLED;
        this.result = settlement.result();
        this.failReason = settlement.failReason();
        this.tapsUsed = settlement.tapsUsed();
        this.scoutsUsed = settlement.scoutsUsed();
        this.damageFinal = settlement.damage();
        this.bonusJeongseongTiles = settlement.bonusJeongseongTiles();
        this.perfect = settlement.perfect();
        this.jeongseongEarned = settlement.jeongseongEarned();
        this.endedAt = endedAt;
    }

    /**
     * 이미 정산한 세션에 <b>같은 내용</b>으로 다시 보고했는가.
     * 같으면 처음 정산 결과를 그대로 돌려주고, 다르면 충돌로 막는다.
     */
    public boolean matches(PlayResult result, FailReason failReason, int tapsUsed, int scoutsUsed, int damage,
                           int bonusJeongseongTiles) {
        return this.result == result
                && this.failReason == failReason
                && equalsInt(this.tapsUsed, tapsUsed)
                && equalsInt(this.scoutsUsed, scoutsUsed)
                && equalsInt(this.damageFinal, damage)
                && equalsInt(this.bonusJeongseongTiles, bonusJeongseongTiles);
    }

    private static boolean equalsInt(Integer stored, int reported) {
        return stored != null && stored == reported;
    }

    // 정산 결과
    @Builder
    public record Settlement(
            PlayResult result,
            FailReason failReason,
            int tapsUsed,
            int scoutsUsed,
            int damage,
            int bonusJeongseongTiles,
            boolean perfect,
            int jeongseongEarned
    ) {
    }
}
