package com.example.jamkkaebi.box.repository;

import com.example.jamkkaebi.box.domain.GachaPity;
import org.springframework.data.jpa.repository.JpaRepository;
import org.springframework.data.jpa.repository.Modifying;
import org.springframework.data.jpa.repository.Query;
import org.springframework.data.repository.query.Param;

import java.util.List;

public interface GachaPityRepository extends JpaRepository<GachaPity, Long> {

    List<GachaPity> findAllByUserId(Long userId);

    /** 이 사용자의 천장 기록을 지운다. 탈퇴할 때 부른다({@code AccountDeletionService}). */
    @Modifying(flushAutomatically = true)
    @Query("DELETE FROM GachaPity p WHERE p.userId = :userId")
    int deleteAllOwnedBy(@Param("userId") Long userId);
}
