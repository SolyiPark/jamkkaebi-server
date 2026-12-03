-- =====================================================================================================
-- 정산 재보고에 지급 건물 싣기 (2026-12-03) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - play_sessions.awarded_building_id    : 이 정산으로 시대가 완성되어 지급한 건물. 없으면 NULL.
--   - play_sessions.awarded_building_level : 지급할 때의 건물 레벨. 없으면 NULL.
--   같은 내용의 재보고가 처음 정산과 같은 buildingAwarded(레벨 포함)를 돌려주려고 남긴다. 지급 뒤 건물을 올려도
--   재보고는 지급 때의 레벨을 싣는다.
--
-- 왜 필요한가
--   ddl-auto: update 가 서버 기동 때 두 컬럼을 만들고(둘 다 NULL 허용), 기존 행은 NULL(지급 없음)에서 시작한다.
--   그래서 새 서버를 먼저 띄웠다면 이 스크립트는 아무것도 바꾸지 않는다. ddl-auto 를 끈 환경에서는 이 컬럼이 없으면
--   PlaySession 을 읽고 쓰지 못하므로, 새 서버를 띄우기 전에 돌린다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전이든 후든 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
--   기존 행의 값을 거슬러 채우지 않는다. 이 컬럼이 생기기 전에 정산한 세션의 재보고에는 건물이 실리지 않는다
--   (이 변경 전과 같다).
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
CALL jk_add_column_if_missing('play_sessions', 'awarded_building_id', 'INT NULL');
CALL jk_add_column_if_missing('play_sessions', 'awarded_building_level', 'INT NULL');

-- [2] 정리
DROP PROCEDURE IF EXISTS jk_add_column_if_missing;
