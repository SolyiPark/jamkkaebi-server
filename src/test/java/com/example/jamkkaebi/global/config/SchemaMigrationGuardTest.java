package com.example.jamkkaebi.global.config;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.jdbc.core.JdbcTemplate;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.TreeSet;
import java.util.regex.Pattern;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * 엔티티의 모든 표·컬럼은 운영 DB 에 이미 있거나(db/schema_baseline.txt, 2026-12-10 기준으로 굳힘),
 * db/manual 의 SQL 이 만든다.
 *
 * <p>운영 서버는 {@code ddl-auto: validate} 로 돈다. 새 표·컬럼을 엔티티에만 더하면 서버가
 * "Schema validation: missing table/column" 으로 기동에 실패한다 — 2026-12-10 data_migrations 배포 때
 * 실제로 api 가 재시작을 반복했고, 리뷰에서도 마이그레이션 누락이 거듭 나왔다
 * (play_sessions.awarded_building_*, 선명도 기준 시각, 스키마 초기화).
 *
 * <p>새 컬럼은 같은 SQL 파일에 표 이름과 컬럼 이름이 함께 나와야 통과한다. 기준 목록은 고치지 않는다 —
 * 그것을 고쳐 통과시키면 운영에 없는 컬럼을 있다고 적는 것이다.
 */
@SpringBootTest
class SchemaMigrationGuardTest {

    private static final Path BASELINE = Path.of("db", "schema_baseline.txt");
    private static final Path MANUAL = Path.of("db", "manual");

    @Autowired
    private JdbcTemplate jdbc;

    @Test
    @DisplayName("엔티티의 새 표·컬럼은 db/manual SQL 이 만든다 (운영은 ddl-auto validate)")
    void everyEntityColumnHasAMigration() throws IOException {
        Set<String> baseline = readBaseline();
        List<String> sqlFiles = readSqlFiles();

        List<String> missing = new ArrayList<>();
        for (String column : entityColumns()) {
            if (baseline.contains(column)) {
                continue;
            }
            String[] parts = column.split("\\.");
            if (sqlFiles.stream().noneMatch(sql -> mentions(sql, parts[0]) && mentions(sql, parts[1]))) {
                missing.add(column);
            }
        }

        assertThat(missing)
                .as("db/manual/<날짜>_<이름>.sql 에 CREATE TABLE IF NOT EXISTS / 컬럼 추가를 쓰고, 배포 안내에 '서버 띄우기 전에 SQL 먼저'를 넣는다")
                .isEmpty();
    }

    @Test
    @DisplayName("검사가 SQL 에 없는 컬럼을 잡는다")
    void guardDetectsAnUnmigratedColumn() throws IOException {
        List<String> sqlFiles = readSqlFiles();
        // 실제 마이그레이션이 있는 컬럼은 찾고, 지어낸 컬럼은 못 찾는다
        assertThat(sqlFiles.stream().anyMatch(sql -> mentions(sql, "retired_friend_codes") && mentions(sql, "friend_code"))).isTrue();
        assertThat(sqlFiles.stream().anyMatch(sql -> mentions(sql, "user_relics") && mentions(sql, "clarity_anchor_at_v2"))).isFalse();
        // 낱말 경계로 찾는다 — clarity_anchor_at 이 있다고 clarity_anchor 가 있는 것은 아니다
        assertThat(mentions("ALTER TABLE user_relics ADD clarity_anchor_at DATETIME", "clarity_anchor")).isFalse();
        // 기준 목록이 실제 엔티티 컬럼을 담고 있다 (비어 있거나 다른 꼴이면 모든 컬럼이 SQL 검사로 넘어간다)
        assertThat(readBaseline()).contains("user_relics.id").hasSizeGreaterThan(50);
        assertThat(entityColumns()).contains("user_relics.clarity_anchor_at");
    }

    private Set<String> entityColumns() {
        Set<String> columns = new TreeSet<>();
        jdbc.query("SELECT TABLE_NAME, COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'PUBLIC'",
                rs -> {
                    columns.add(rs.getString(1).toLowerCase(Locale.ROOT) + "." + rs.getString(2).toLowerCase(Locale.ROOT));
                });
        return columns;
    }

    private static Set<String> readBaseline() throws IOException {
        Set<String> baseline = new TreeSet<>();
        for (String line : Files.readAllLines(BASELINE, StandardCharsets.UTF_8)) {
            String trimmed = line.strip();
            if (!trimmed.isEmpty() && !trimmed.startsWith("#")) {
                baseline.add(trimmed.toLowerCase(Locale.ROOT));
            }
        }
        return baseline;
    }

    private static List<String> readSqlFiles() throws IOException {
        List<String> files = new ArrayList<>();
        try (Stream<Path> paths = Files.list(MANUAL)) {
            for (Path path : paths.filter(p -> p.toString().endsWith(".sql")).sorted().toList()) {
                files.add(Files.readString(path, StandardCharsets.UTF_8).toLowerCase(Locale.ROOT));
            }
        }
        return files;
    }

    private static boolean mentions(String sql, String word) {
        return Pattern.compile("(?<![a-z0-9_])" + Pattern.quote(word.toLowerCase(Locale.ROOT)) + "(?![a-z0-9_])")
                .matcher(sql.toLowerCase(Locale.ROOT)).find();
    }
}
