package com.example.jamkkaebi.friend.repository;

import com.example.jamkkaebi.friend.domain.ExhibitionSnapshot;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

public interface ExhibitionSnapshotRepository extends JpaRepository<ExhibitionSnapshot, Long> {

    /** 이 사용자의 전시관 스냅샷을 지운다. 탈퇴할 때 부른다({@code AccountDeletionService}). */
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM ExhibitionSnapshot s WHERE s.userId = :userId")
    int deleteAllOwnedBy(@Param("userId") Long userId);
}
