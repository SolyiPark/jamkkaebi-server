package com.example.jamkkaebi.global.migration;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.AccessLevel;
import lombok.Getter;
import lombok.NoArgsConstructor;

import java.time.LocalDateTime;

/**
 * 한 번만 돌아야 하는 데이터 마이그레이션을 마쳤다는 표식. 스키마는 {@code ddl-auto} 가 맞추지만 저장된 값을 옮기는 일은
 * 따로 해야 해서, 이미 옮긴 값을 다시 옮기지 않도록 마친 마이그레이션의 이름을 남긴다.
 * <p>{@code ddl-auto: validate} 인 환경(운영)은 이 표를 만들지 않아 기동에 실패한다 — 먼저
 * {@code db/manual/2026-12-09_data_migrations.sql} 을 돌린다.
 */
@Entity
@Table(name = "data_migrations")
@Getter
@NoArgsConstructor(access = AccessLevel.PROTECTED)
public class DataMigration {

    @Id
    @Column(length = 100)
    private String id;

    @Column(name = "applied_at", nullable = false)
    private LocalDateTime appliedAt;

    public DataMigration(String id, LocalDateTime appliedAt) {
        this.id = id;
        this.appliedAt = appliedAt;
    }
}
