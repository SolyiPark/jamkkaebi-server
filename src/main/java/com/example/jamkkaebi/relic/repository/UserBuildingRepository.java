package com.example.jamkkaebi.relic.repository;

import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import java.util.List;
import java.util.Optional;

public interface UserBuildingRepository extends JpaRepository<UserBuilding, Long> {

    List<UserBuilding> findAllByUserId(Long userId);

    Optional<UserBuilding> findByUserIdAndBuildingId(Long userId, Integer buildingId);

    boolean existsByUserIdAndBuildingId(Long userId, Integer buildingId);

    // 그 시대 건물의 레벨. 건물을 받지 않았으면 비어 있다. 시대마다 건물은 하나다(uk_buildings_era)
    @Query("""
            SELECT ub.level FROM UserBuilding ub, BuildingMaster b
             WHERE b.id = ub.buildingId AND ub.userId = :userId AND b.era = :era
            """)
    Optional<Integer> findLevelByUserIdAndEra(@Param("userId") Long userId, @Param("era") Era era);

    /** 이 사용자의 건물(배치 포함)을 지운다. 탈퇴할 때 부른다({@code AccountDeletionService}). */
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM UserBuilding ub WHERE ub.userId = :userId")
    int deleteAllOwnedBy(@Param("userId") Long userId);
}
