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
import java.util.regex.Matcher;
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
 * <p>컬럼을 만드는 문장만 센다: {@code CREATE TABLE t (...)} 의 컬럼 정의, {@code ALTER TABLE t ADD [COLUMN] c},
 * {@code ALTER TABLE t RENAME COLUMN a TO c}, {@code ALTER TABLE t CHANGE a c}, {@code CALL jk_add_column_if_missing('t', 'c', ...)}.
 * 주석·채우기(UPDATE)·DROP·인덱스는 세지 않는다 — 이름만 나오면 통과하던 예전 검사는 컬럼 추가를 빼먹어도 통과했다 (CodeRabbit 리뷰).
 * 기준 목록은 고치지 않는다 — 그것을 고쳐 통과시키면 운영에 없는 컬럼을 있다고 적는 것이다.
 */
@SpringBootTest
class SchemaMigrationGuardTest {

    private static final Path BASELINE = Path.of("db", "schema_baseline.txt");
    private static final Path MANUAL = Path.of("db", "manual");

    private static final String ID = "`?([a-z0-9_]+)`?";
    private static final Pattern LINE_COMMENT = Pattern.compile("(--|#)[^\\n]*");
    private static final Pattern BLOCK_COMMENT = Pattern.compile("/\\*.*?\\*/", Pattern.DOTALL);
    // 저장 프로시저 본문(CREATE PROCEDURE … END //)은 tbl·col 매개변수로 만든 문장이라 표·컬럼이 아니다. 본문 안의 END IF; 에서 멈추지 않는다
    private static final Pattern PROCEDURE = Pattern.compile("create\\s+procedure\\b.*?\\bend\\s*(?://|\\$\\$|;)", Pattern.DOTALL);
    private static final Pattern ADD_COLUMN_CALL = Pattern.compile(
            "call\\s+jk_add_column_if_missing\\s*\\(\\s*'([a-z0-9_]+)'\\s*,\\s*'([a-z0-9_]+)'");
    private static final Pattern CREATE_TABLE = Pattern.compile("create\\s+table\\s+(?:if\\s+not\\s+exists\\s+)?" + ID + "\\s*\\(");
    private static final Pattern ALTER_TABLE = Pattern.compile("alter\\s+table\\s+" + ID + "\\s+([^;]*)");
    private static final Pattern ADD = Pattern.compile("(?:^|,)\\s*add\\s+(?:column\\s+)?(?:if\\s+not\\s+exists\\s+)?" + ID);
    private static final Pattern RENAME_COLUMN = Pattern.compile("(?:^|,)\\s*rename\\s+column\\s+" + ID + "\\s+to\\s+" + ID);
    private static final Pattern CHANGE = Pattern.compile("(?:^|,)\\s*change\\s+(?:column\\s+)?" + ID + "\\s+" + ID);
    private static final Pattern DROP_COLUMN_CALL = Pattern.compile(
            "call\\s+jk_drop_column_if_exists\\s*\\(\\s*'([a-z0-9_]+)'\\s*,\\s*'([a-z0-9_]+)'");
    private static final Pattern DROP = Pattern.compile("(?:^|,)\\s*drop\\s+(?:column\\s+)?(?:if\\s+exists\\s+)?" + ID);
    // ADD·CREATE TABLE 안에서 컬럼이 아닌 것
    private static final Set<String> NOT_COLUMNS = Set.of(
            "index", "key", "unique", "primary", "constraint", "foreign", "check", "fulltext", "spatial", "partition");

    @Autowired
    private JdbcTemplate jdbc;

    @Test
    @DisplayName("엔티티의 새 표·컬럼은 db/manual SQL 이 만든다 (운영은 ddl-auto validate)")
    void everyEntityColumnHasAMigration() throws IOException {
        Set<String> baseline = readBaseline();
        Set<String> created = migratedColumns();

        List<String> missing = new ArrayList<>();
        for (String column : entityColumns()) {
            if (!baseline.contains(column) && !created.contains(column)) {
                missing.add(column);
            }
        }

        assertThat(missing)
                .as("db/manual/<날짜>_<이름>.sql 에 CREATE TABLE IF NOT EXISTS / 컬럼 추가를 쓰고, 배포 안내에 '서버 띄우기 전에 SQL 먼저'를 넣는다")
                .isEmpty();
    }

    @Test
    @DisplayName("컬럼을 만드는 문장만 센다 — 주석·채우기·DROP·인덱스는 아니다")
    void countsOnlyStatementsThatCreateTheColumn() {
        // 채우기만 있고 추가가 빠진 마이그레이션 (리뷰의 예: clarity_step_restore 에서 ADD 를 뺀 것)
        String backfillOnly = """
                -- user_relics.clarity_anchor_at 을 더한다
                UPDATE user_relics SET clarity_anchor_at = last_purified_at
                WHERE clarity_anchor_at IS NULL AND last_purified_at IS NOT NULL;
                """;
        assertThat(createdColumns(backfillOnly)).doesNotContain("user_relics.clarity_anchor_at");
        assertThat(createdColumns(backfillOnly + "CALL jk_add_column_if_missing('user_relics', 'clarity_anchor_at', 'DATETIME(6) NULL');"))
                .contains("user_relics.clarity_anchor_at");

        // 지우기·인덱스·프로시저 본문은 만드는 것이 아니다
        assertThat(createdColumns("""
                CALL jk_drop_column_if_exists('user_relics', 'restore_phase');
                ALTER TABLE user_relics DROP COLUMN growth_gauge;
                ALTER TABLE auth_handoffs ADD INDEX idx_auth_handoffs_user (user_id);
                CREATE PROCEDURE jk_add_column_if_missing(IN tbl VARCHAR(64), IN col VARCHAR(64), IN def VARCHAR(255))
                BEGIN
                    SET @sql = CONCAT('ALTER TABLE `', tbl, '` ADD COLUMN `', col, '` ', def);
                END //
                """)).isEmpty();

        // 만드는 꼴들
        assertThat(createdColumns("""
                CREATE TABLE IF NOT EXISTS retired_friend_codes (
                    friend_code CHAR(8)     NOT NULL,
                    created_at  DATETIME(6) NOT NULL,
                    amount      DECIMAL(10, 2) NULL,
                    PRIMARY KEY (friend_code),
                    UNIQUE KEY uk_code (friend_code, created_at)
                );
                ALTER TABLE users ADD COLUMN `last_success_date` DATE NULL, ADD best_streak INT NOT NULL DEFAULT 0;
                ALTER TABLE user_relics RENAME COLUMN artifact_id TO relic_id;
                ALTER TABLE play_sessions CHANGE COLUMN old_seed board_seed BIGINT NOT NULL;
                """)).containsExactlyInAnyOrder(
                "retired_friend_codes.friend_code", "retired_friend_codes.created_at", "retired_friend_codes.amount",
                "users.last_success_date", "users.best_streak", "user_relics.relic_id", "play_sessions.board_seed");
    }

    @Test
    @DisplayName("저장소의 마이그레이션에서 실제로 만든 컬럼을 읽고, 기준 목록은 엔티티 컬럼을 담는다")
    void readsTheRepositoryMigrations() throws IOException {
        Set<String> created = migratedColumns();
        assertThat(created).contains("user_relics.clarity_anchor_at", "play_sessions.awarded_building_level",
                "retired_friend_codes.friend_code", "data_migrations.applied_at", "user_relics.relic_id");
        // 지운 컬럼은 만든 것으로 세지 않는다 — 11-15 에 더하고 11-25 에 지운 restore_clarity 도
        assertThat(created).doesNotContain("user_relics.restore_phase", "box_open_logs.crystal_gained", "user_relics.restore_clarity");
        assertThat(droppedColumns("ALTER TABLE user_relics DROP COLUMN growth_gauge, DROP INDEX idx_a;"
                + " CALL jk_drop_column_if_exists('play_sessions', 'gauge_earned');"))
                .containsExactlyInAnyOrder("user_relics.growth_gauge", "play_sessions.gauge_earned");
        // 마이그레이션이 만든 컬럼을 기준 목록에 적어 두면 그 SQL 을 빼도 통과한다
        assertThat(readBaseline()).doesNotContain("user_relics.clarity_anchor_at").contains("user_relics.id").hasSizeGreaterThan(50);
        assertThat(entityColumns()).contains("user_relics.clarity_anchor_at");
    }

    // 날짜 차례로 파일마다 만든 컬럼을 더하고 지운 컬럼을 뺀다 — 더했다가 나중에 지운 컬럼(restore_clarity)을 엔티티가 다시 쓰면 새 SQL 이 있어야 한다
    private static Set<String> migratedColumns() throws IOException {
        Set<String> columns = new TreeSet<>();
        for (String sql : readSqlFiles()) {
            columns.addAll(createdColumns(sql));
            columns.removeAll(droppedColumns(sql));
        }
        return columns;
    }

    /** SQL 파일 하나가 지우는 "표.컬럼" (소문자). */
    static Set<String> droppedColumns(String rawSql) {
        String sql = stripNonStatements(rawSql);
        Set<String> columns = new TreeSet<>();
        Matcher call = DROP_COLUMN_CALL.matcher(sql);
        while (call.find()) {
            columns.add(call.group(1) + "." + call.group(2));
        }
        Matcher alter = ALTER_TABLE.matcher(sql);
        while (alter.find()) {
            Matcher drop = DROP.matcher(alter.group(2));
            while (drop.find()) {
                if (!NOT_COLUMNS.contains(drop.group(1))) {
                    columns.add(alter.group(1) + "." + drop.group(1));
                }
            }
        }
        return columns;
    }

    // 소문자로 바꾸고 주석·저장 프로시저 본문을 지운다
    private static String stripNonStatements(String rawSql) {
        String sql = rawSql.toLowerCase(Locale.ROOT);
        sql = BLOCK_COMMENT.matcher(sql).replaceAll(" ");
        sql = LINE_COMMENT.matcher(sql).replaceAll(" ");
        return PROCEDURE.matcher(sql).replaceAll(" ");
    }

    /** SQL 파일 하나가 만드는 "표.컬럼" (소문자). */
    static Set<String> createdColumns(String rawSql) {
        String sql = stripNonStatements(rawSql);

        Set<String> columns = new TreeSet<>();
        Matcher call = ADD_COLUMN_CALL.matcher(sql);
        while (call.find()) {
            columns.add(call.group(1) + "." + call.group(2));
        }
        Matcher create = CREATE_TABLE.matcher(sql);
        while (create.find()) {
            String table = create.group(1);
            for (String item : topLevelItems(sql, create.end())) {
                Matcher name = Pattern.compile("^\\s*" + ID).matcher(item);
                if (name.find() && !NOT_COLUMNS.contains(name.group(1))) {
                    columns.add(table + "." + name.group(1));
                }
            }
        }
        Matcher alter = ALTER_TABLE.matcher(sql);
        while (alter.find()) {
            String table = alter.group(1);
            String clauses = alter.group(2);
            Matcher add = ADD.matcher(clauses);
            while (add.find()) {
                if (!NOT_COLUMNS.contains(add.group(1))) {
                    columns.add(table + "." + add.group(1));
                }
            }
            Matcher rename = RENAME_COLUMN.matcher(clauses);
            while (rename.find()) {
                columns.add(table + "." + rename.group(2));
            }
            Matcher change = CHANGE.matcher(clauses);
            while (change.find()) {
                columns.add(table + "." + change.group(2));
            }
        }
        return columns;
    }

    // CREATE TABLE 의 괄호 안을 맨 바깥 쉼표로 나눈다 (DECIMAL(10, 2)·KEY (a, b) 의 쉼표는 나누지 않는다)
    private static List<String> topLevelItems(String sql, int start) {
        List<String> items = new ArrayList<>();
        int depth = 1;
        StringBuilder item = new StringBuilder();
        for (int i = start; i < sql.length() && depth > 0; i++) {
            char c = sql.charAt(i);
            if (c == '(') {
                depth++;
            } else if (c == ')') {
                depth--;
                if (depth == 0) {
                    break;
                }
            }
            if (c == ',' && depth == 1) {
                items.add(item.toString());
                item.setLength(0);
            } else {
                item.append(c);
            }
        }
        items.add(item.toString());
        return items;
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
                files.add(Files.readString(path, StandardCharsets.UTF_8));
            }
        }
        return files;
    }
}
