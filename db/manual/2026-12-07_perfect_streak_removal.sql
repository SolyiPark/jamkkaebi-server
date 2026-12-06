-- =====================================================================================================
-- 연속 완벽 정화 폐지 (2026-12-07) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - 완벽 정화는 경로(최초·관리)와 관계없이 손상 0 성공이다. 유물별 연속 완벽 수를 세지 않는다.
--   - user_relics.perfect_streak 를 지운다. 정산 응답의 perfectStreak 도 없어졌다.
--   - 클리어 정성은 난이도별 값(2 · 5 · 8)이라 스키마는 바뀌지 않는다.
--
-- 왜 필요한가
--   ddl-auto: update 는 컬럼을 지우지 않는다. perfect_streak 는 NOT NULL DEFAULT 0 이라 남아 있어도 새 서버가
--   INSERT 할 때 0 이 들어가 동작에는 지장이 없다. 쓰지 않는 컬럼을 정리하려고 돌린다.
--
-- 언제 돌리나
--   새 서버를 띄운 뒤에 한 번(옛 서버가 아직 이 컬럼을 쓰므로). 여러 번 돌려도 안전하다.
--   새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
-- =====================================================================================================

DELIMITER //
DROP PROCEDURE IF EXISTS jk_drop_column_if_exists //
CREATE PROCEDURE jk_drop_column_if_exists(IN tbl VARCHAR(64), IN col VARCHAR(64))
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.COLUMNS
               WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = tbl AND COLUMN_NAME = col) THEN
        SET @sql = CONCAT('ALTER TABLE `', tbl, '` DROP COLUMN `', col, '`');
        PREPARE stmt FROM @sql;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END IF;
END //
DELIMITER ;

-- [1] 연속 완벽 수 삭제
CALL jk_drop_column_if_exists('user_relics', 'perfect_streak');

-- [2] 정리
DROP PROCEDURE IF EXISTS jk_drop_column_if_exists;
