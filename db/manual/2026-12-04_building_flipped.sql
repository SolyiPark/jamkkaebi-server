-- =====================================================================================================
-- 전시관 건물의 좌우 방향 (2026-12-04) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - user_buildings.is_flipped : 전시관에 놓은 건물을 좌우로 뒤집었는지.
--     PUT /api/exhibition/layout 의 건물 항목 flipped 값으로 정해지고, 전시관에서 내리면 0 으로 돌아간다.
--
-- 왜 필요한가
--   ddl-auto: update 가 서버 기동 때 컬럼을 만들고(NOT NULL DEFAULT 0), 기존 행은 0(뒤집지 않음)에서 시작한다.
--   그래서 새 서버를 먼저 띄웠다면 이 스크립트는 아무것도 바꾸지 않는다. ddl-auto 를 끈 환경이거나, 새 서버를
--   띄우기 전에 스키마를 먼저 맞춰 두려는 경우에 쓴다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전이든 후든 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
--   기존 행의 값을 고쳐 쓰지 않는다. 이미 놓여 있던 건물은 모두 기본 방향으로 남는다.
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
CALL jk_add_column_if_missing('user_buildings', 'is_flipped', 'BOOLEAN NOT NULL DEFAULT FALSE');

-- [2] 정리
DROP PROCEDURE IF EXISTS jk_add_column_if_missing;
