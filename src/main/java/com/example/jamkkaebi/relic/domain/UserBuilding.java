package com.example.jamkkaebi.relic.domain;

import com.example.jamkkaebi.global.common.BaseTimeEntity;
import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.GeneratedValue;
import jakarta.persistence.GenerationType;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.Table;
import jakarta.persistence.UniqueConstraint;
import lombok.AccessLevel;
import lombok.Getter;
import lombok.NoArgsConstructor;
import org.hibernate.annotations.ColumnDefault;
import org.hibernate.annotations.DynamicUpdate;

import java.time.LocalDateTime;

/**
 * 사용자가 완성한 건물. 시대 유물 3종을 모두 마치면 자동으로 지급된다.
 *
 * <p>건물은 시대의 결정으로 키우는 관리형 대상이라 레벨만 있다.
 *
 * <p><b>바뀐 컬럼만 UPDATE 한다</b>({@code @DynamicUpdate}). 레벨(강화)과 배치 좌표(전시관)를 서로 다른 요청이
 * 고치므로, 행 전체를 쓰면 한쪽이 읽어 둔 옛 값으로 다른 쪽의 변경을 덮어쓸 수 있다.
 */
@DynamicUpdate
@Entity
@Table(
        name = "user_buildings",
        uniqueConstraints = @UniqueConstraint(
                name = "uk_user_buildings_owner_building", columnNames = {"user_id", "building_id"}),
        indexes = @Index(name = "idx_user_buildings_owner", columnList = "user_id")
)
@Getter
@NoArgsConstructor(access = AccessLevel.PROTECTED)
public class UserBuilding extends BaseTimeEntity {

    @Id
    @GeneratedValue(strategy = GenerationType.IDENTITY)
    private Long id;

    @Column(name = "user_id", nullable = false)
    private Long userId;

    @Column(name = "building_id", nullable = false)
    private Integer buildingId;

    @ColumnDefault("1")
    @Column(nullable = false)
    private int level;

    @Column(name = "acquired_at", nullable = false)
    private LocalDateTime acquiredAt;

    // 전시관 배치 여부
    @ColumnDefault("false")
    @Column(name = "is_displayed", nullable = false)
    private boolean displayed;

    @ColumnDefault("false")
    @Column(name = "is_hidden", nullable = false)
    private boolean hidden;

    @ColumnDefault("0")
    @Column(name = "pos_x", nullable = false)
    private int posX;

    @ColumnDefault("0")
    @Column(name = "pos_y", nullable = false)
    private int posY;

    // 전시관에서 좌우로 뒤집어 놓았는지. 건물은 2×2라 뒤집어도 차지하는 칸은 같다
    @ColumnDefault("false")
    @Column(name = "is_flipped", nullable = false)
    private boolean flipped;

    private UserBuilding(Long userId, Integer buildingId, LocalDateTime acquiredAt) {
        this.userId = userId;
        this.buildingId = buildingId;
        this.level = 1;
        this.acquiredAt = acquiredAt;
    }

    // 도감 완성 보상으로 지급된 건물.
    public static UserBuilding awarded(Long userId, Integer buildingId, LocalDateTime acquiredAt) {
        return new UserBuilding(userId, buildingId, acquiredAt);
    }

    public void levelUp() {
        level++;
    }

    public void placeAt(int posX, int posY, boolean flipped) {
        this.displayed = true;
        this.posX = posX;
        this.posY = posY;
        this.flipped = flipped;
    }

    // 내리면 방향도 기본으로 되돌린다. 다시 놓을 때 예전 방향이 남아 있지 않게 한다
    public void removeFromExhibition() {
        this.displayed = false;
        this.flipped = false;
    }

    public void changeHidden(boolean hidden) {
        this.hidden = hidden;
    }
}
