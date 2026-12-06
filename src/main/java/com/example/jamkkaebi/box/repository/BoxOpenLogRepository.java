package com.example.jamkkaebi.box.repository;

import com.example.jamkkaebi.box.domain.BoxOpenLog;
import com.example.jamkkaebi.box.domain.BoxSource;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import java.time.LocalDate;
import java.util.Optional;

public interface BoxOpenLogRepository extends JpaRepository<BoxOpenLog, Long> {

    Optional<BoxOpenLog> findByUserIdAndRequestId(Long userId, String requestId);

    // 그 경로로 마지막에 연 기록. 무료 상자의 다음 열림 시각을 여기서 잰다
    Optional<BoxOpenLog> findFirstByUserIdAndSourceOrderByOpenedAtDesc(Long userId, BoxSource source);

    long countByUserIdAndSourceAndOpenedDate(Long userId, BoxSource source, LocalDate openedDate);

    // 오래된 기록 삭제
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM BoxOpenLog b WHERE b.openedDate < :before")
    int deleteOlderThan(@Param("before") LocalDate before);

    /** 이 사용자의 상자 열기 기록을 지운다. 탈퇴할 때 부른다({@code AccountDeletionService}). */
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM BoxOpenLog b WHERE b.userId = :userId")
    int deleteAllOwnedBy(@Param("userId") Long userId);
}
