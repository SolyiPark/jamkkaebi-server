package com.example.jamkkaebi.friend.repository;

import com.example.jamkkaebi.friend.domain.VisitLog;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import java.time.LocalDate;
import java.util.List;
import java.util.Optional;

public interface VisitLogRepository extends JpaRepository<VisitLog, Long> {

    boolean existsByVisitorIdAndVisitDateAndRewardedTrue(Long visitorId, LocalDate visitDate);

    Optional<VisitLog> findByVisitorIdAndHostIdAndVisitDate(Long visitorId, Long hostId, LocalDate visitDate);

    // 행 수가 곧 방문한 날 수
    long countByVisitorIdAndHostIdAndVisitDateGreaterThanEqual(Long visitorId, Long hostId, LocalDate from);

    // 방문한 날들 (가까운 날부터). 같은 날은 한 행이라 날짜가 겹치지 않는다
    @Query("SELECT v.visitDate FROM VisitLog v WHERE v.visitorId = :visitorId AND v.hostId = :hostId AND v.visitDate >= :from "
            + "ORDER BY v.visitDate DESC")
    List<LocalDate> findVisitDates(@Param("visitorId") Long visitorId, @Param("hostId") Long hostId, @Param("from") LocalDate from);

    @Query("SELECT v.hostId FROM VisitLog v WHERE v.visitorId = :visitorId AND v.visitDate = :visitDate")
    List<Long> findHostIdsVisited(@Param("visitorId") Long visitorId, @Param("visitDate") LocalDate visitDate);

    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM VisitLog v WHERE v.visitDate < :before")
    int deleteOlderThan(@Param("before") LocalDate before);

    /**
     * 이 사용자가 방문한 기록만 지운다. 탈퇴할 때 부른다({@code AccountDeletionService}).
     *
     * <p>다른 사용자가 이 사용자를 방문한 기록은 남긴다 — 방문한 쪽의 하루 1회 보상 여부가 이 행으로 정해진다.
     */
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM VisitLog v WHERE v.visitorId = :userId")
    int deleteAllVisitedBy(@Param("userId") Long userId);
}
