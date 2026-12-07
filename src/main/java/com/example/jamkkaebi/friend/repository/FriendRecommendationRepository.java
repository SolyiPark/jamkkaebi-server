package com.example.jamkkaebi.friend.repository;

import com.example.jamkkaebi.friend.domain.FriendRecommendation;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import java.time.LocalDate;
import java.util.List;
import java.util.Optional;

public interface FriendRecommendationRepository extends JpaRepository<FriendRecommendation, Long> {

    List<FriendRecommendation> findAllByUserIdAndRecommendedDateOrderByIdAsc(Long userId, LocalDate recommendedDate);

    /**
     * 오늘 추천한 사람의 id만 준다. 엔티티가 아니라 값이라 영속성 컨텍스트에 올라가지 않는다.
     * 잠그기 전에 읽을 때 쓴다 — 잠그기 전에 엔티티를 올려 두면 잠근 뒤 다시 읽어도 그 옛 값(요청 여부)을 돌려준다.
     */
    @Query("SELECT r.recommendedUserId FROM FriendRecommendation r WHERE r.userId = :userId AND r.recommendedDate = :day")
    List<Long> findRecommendedUserIds(@Param("userId") Long userId, @Param("day") LocalDate day);

    Optional<FriendRecommendation> findByUserIdAndRecommendedUserIdAndRecommendedDate(
            Long userId, Long recommendedUserId, LocalDate recommendedDate);

    // 후보가 모자라 다시 넣어야 할 때 추천한 지 가장 오래된 사람부터 쓰도록, 사람마다 마지막으로 추천한 순서의
    // 오름차순으로 준다. 같은 날 추천은 저장 순서(id)로 가른다.
    @Query("""
            SELECT r.recommendedUserId FROM FriendRecommendation r
             WHERE r.userId = :userId AND r.recommendedDate >= :since
             GROUP BY r.recommendedUserId
             ORDER BY MAX(r.recommendedDate) ASC, MAX(r.id) ASC
            """)
    List<Long> findRecommendedUserIdsSinceOldestFirst(@Param("userId") Long userId, @Param("since") LocalDate since);

    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM FriendRecommendation r WHERE r.recommendedDate < :before")
    int deleteOlderThan(@Param("before") LocalDate before);

    /** 이 사용자가 받은 추천과, 다른 사용자에게 이 사용자를 보여 준 추천을 모두 지운다. 탈퇴할 때 부른다({@code AccountDeletionService}). */
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM FriendRecommendation r WHERE r.userId = :userId OR r.recommendedUserId = :userId")
    int deleteAllInvolving(@Param("userId") Long userId);
}
