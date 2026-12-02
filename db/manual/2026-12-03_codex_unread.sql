-- =====================================================================================================
-- 도감의 "새로 등록, 아직 안 봄" 표시 (2026-12-03) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - user_relics.is_codex_unread : 도감에 등록됐지만 사용자가 아직 그 카드를 열어 보지 않았는지.
--     최초 정화를 끝까지 마쳐 완료되는 순간 1 이 되고, PUT /api/codex/relics/{relicId}/viewed 로 0 이 된다.
--
-- 왜 필요한가
--   ddl-auto: update 가 서버 기동 때 컬럼을 만들고(NOT NULL DEFAULT 0), 기존 행은 0(이미 본 것)에서 시작한다.
--   그래서 새 서버를 먼저 띄웠다면 이 스크립트는 아무것도 바꾸지 않는다. ddl-auto 를 끈 환경이거나, 새 서버를
--   띄우기 전에 스키마를 먼저 맞춰 두려는 경우에 쓴다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전이든 후든 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
--   기존 행의 값을 고쳐 쓰지 않는다. 이 컬럼이 생기기 전에 완료한 유물은 모두 "이미 본 것"으로 남는다.
-- =====================================================================================================

DELIMITER //
DROP PROCEDURE IF EXISTS jk_add_column_if_missing //
CREATE PROCEDURE jk_add_column_if_missing(IN tbl VARCHAR(64), IN col VARCHAR(64), IN def VARCHAR(255))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.COLUMNS
                   WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = tbl AND COLUMN_NAME = col) THEN
        SET @sql = CONCAT('ALTER TABLE `', tbl, '` ADD COLUMN `', col, '` ', def);
        PREPARE stmt FROM @sql;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END IF;
END //
DELIMITER ;

-- [1] 컬럼 추가 (서버를 먼저 띄워 update 가 이미 만들었으면 건너뛴다)
CALL jk_add_column_if_missing('user_relics', 'is_codex_unread', 'BOOLEAN NOT NULL DEFAULT FALSE');

-- [2] 정리
DROP PROCEDURE IF EXISTS jk_add_column_if_missing;
