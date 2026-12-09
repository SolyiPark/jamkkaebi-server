package com.example.jamkkaebi.global.migration;

import org.springframework.data.jpa.repository.JpaRepository;

public interface DataMigrationRepository extends JpaRepository<DataMigration, String> {
}
