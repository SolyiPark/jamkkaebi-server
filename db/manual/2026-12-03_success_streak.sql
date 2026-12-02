-- =====================================================================================================
-- 연속 정화 성공 일수 (2026-12-03) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - users.last_success_date        : 정화에 마지막으로 성공한 게임 일자(KST). 없으면 NULL.
--   - users.success_streak_days      : 마지막으로 이어진 연속 정화 성공 일수.
--   - users.best_success_streak_days : 지금까지 가장 길었던 연속 정화 성공 일수.
--   접속 연속(users.streak_days)은 그대로 두고 따로 센다.
--
-- 왜 필요한가
--   ddl-auto: update 가 서버 기동 때 세 컬럼을 만들고(NOT NULL 컬럼은 DEFAULT 0), 기존 행은 0 과 NULL 에서 시작한다.
--   그래서 새 서버를 먼저 띄웠다면 이 스크립트는 아무것도 바꾸지 않는다. ddl-auto 를 끈 환경이거나, 새 서버를
--   띄우기 전에 스키마를 먼저 맞춰 두려는 경우에 쓴다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전이든 후든 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
--   과거의 정화 기록으로 연속 일수를 거슬러 채우지 않는다. 모든 계정이 0 에서 시작한다.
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
CALL jk_add_column_if_missing('users', 'last_success_date', 'DATE NULL');
CALL jk_add_column_if_missing('users', 'success_streak_days', 'INT NOT NULL DEFAULT 0');
CALL jk_add_column_if_missing('users', 'best_success_streak_days', 'INT NOT NULL DEFAULT 0');

-- [2] 정리
DROP PROCEDURE IF EXISTS jk_add_column_if_missing;
