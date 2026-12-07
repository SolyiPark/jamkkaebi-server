-- =====================================================================================================
-- 시대의 결정 폐지 (2026-12-07) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - 재화는 정성(users.jeongseong) 하나만 남는다. 시대별 결정 잔액(user_era_crystals)을 더 쓰지 않는다.
--   - 상자 중복 보상은 정성만 준다: box_open_logs.crystal_gained 를 지운다.
--   - 건물 강화 비용은 정성으로 낸다(Lv.2 20 · Lv.3 30). 결정을 쓰던 BD002 대신 상자 구매와 같은 B003 을 쓴다.
--
-- 왜 필요한가
--   ddl-auto: update 는 컬럼·테이블을 지우지 않는다. 특히 box_open_logs.crystal_gained 는 NOT NULL 에 기본값이
--   없어서, 이 컬럼이 남아 있으면 새 서버가 상자 기록을 INSERT 할 때 "Field 'crystal_gained' doesn't have a
--   default value" 로 상자 열기가 모두 실패한다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전에 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
--   옛 서버가 도는 동안 [1] 을 돌리면 옛 서버의 상자 열기가 실패하므로 배포 직전에 돌린다.
--
-- 기존 데이터
--   쌓인 결정은 정식 출시 전이라 정성으로 바꿔 주지 않고 버린다([2]). 바꿔 주기로 하면 [2] 전에 따로 옮긴다.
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

-- [1] 상자 기록의 결정 컬럼 삭제 (필수)
CALL jk_drop_column_if_exists('box_open_logs', 'crystal_gained');

-- [2] 시대별 결정 잔액 삭제
DROP TABLE IF EXISTS user_era_crystals;

-- [3] 정리
DROP PROCEDURE IF EXISTS jk_drop_column_if_exists;
