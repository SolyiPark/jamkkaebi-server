-- =====================================================================================================
-- 전시관 유물 받침대 (2026-12-07) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - PUT /api/exhibition/layout 의 항목 종류에 RELIC(복원을 마친 유물을 올린 받침대, 1×1)이 생겼다.
--     같은 유물의 도깨비(SPIRIT) 배치와 따로라 user_relics 에 받침대 배치 컬럼을 따로 둔다.
--   - user_relics.is_pedestal_displayed : 받침대를 전시관에 놓았는지
--   - user_relics.pedestal_pos_x / pedestal_pos_y : 받침대 좌표
--   - user_relics.is_pedestal_flipped : 받침대를 좌우로 뒤집었는지. 내리면 0 으로 돌아간다
--
-- 왜 필요한가
--   ddl-auto: update 가 서버 기동 때 컬럼을 만들고(NOT NULL DEFAULT 0), 기존 행은 받침대를 놓지 않은 상태에서 시작한다.
--   그래서 새 서버를 먼저 띄웠다면 이 스크립트는 아무것도 바꾸지 않는다. ddl-auto 를 끈 환경이거나, 새 서버를
--   띄우기 전에 스키마를 먼저 맞춰 두려는 경우에 쓴다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전이든 후든 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
--   친구 전시관 스냅샷(exhibition_snapshots.payload)은 relics 가 없어도 빈 목록으로 읽으므로 고치지 않는다.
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
CALL jk_add_column_if_missing('user_relics', 'is_pedestal_displayed', 'BOOLEAN NOT NULL DEFAULT FALSE');
CALL jk_add_column_if_missing('user_relics', 'pedestal_pos_x', 'INT NOT NULL DEFAULT 0');
CALL jk_add_column_if_missing('user_relics', 'pedestal_pos_y', 'INT NOT NULL DEFAULT 0');
CALL jk_add_column_if_missing('user_relics', 'is_pedestal_flipped', 'BOOLEAN NOT NULL DEFAULT FALSE');

-- [2] 정리
DROP PROCEDURE IF EXISTS jk_add_column_if_missing;
