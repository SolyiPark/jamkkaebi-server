-- =====================================================================================================
-- 탈퇴용 인덱스 (2026-12-07) — 기존 MySQL 데이터베이스용 수동 마이그레이션 (MySQL 8.0 이상)
--
-- 바뀐 것
--   - auth_handoffs.idx_auth_handoffs_user (user_id)
--   - friend_recommendations.idx_friend_recommendations_recommended (recommended_user_id)
--
-- 왜 필요한가
--   회원 탈퇴(DELETE /api/users/me)가 사용자 번호로 행을 지운다. 이 두 열에는 인덱스가 없어 MySQL 이 표 전체를 훑고,
--   기본 격리 수준(REPEATABLE READ)에서는 훑은 범위를 모두 잠가 다른 사용자의 인계 코드 발급·교환이나 추천 저장이
--   탈퇴가 끝날 때까지 기다린다.
--   ddl-auto: update 가 서버 기동 때 인덱스를 만들므로, 새 서버를 먼저 띄웠다면 이 스크립트는 아무것도 바꾸지 않는다.
--
-- 언제 돌리나
--   새 서버를 띄우기 전이든 후든 한 번. 여러 번 돌려도 안전하다. 새로 만드는 DB(테스트의 H2 포함)에는 필요 없다.
-- =====================================================================================================

DELIMITER //
DROP PROCEDURE IF EXISTS jk_add_index_if_missing //
CREATE PROCEDURE jk_add_index_if_missing(IN tbl VARCHAR(64), IN idx VARCHAR(64), IN cols VARCHAR(255))
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.STATISTICS
                   WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = tbl AND INDEX_NAME = idx) THEN
        SET @sql = CONCAT('CREATE INDEX `', idx, '` ON `', tbl, '` (', cols, ')');
        PREPARE stmt FROM @sql;
        EXECUTE stmt;
        DEALLOCATE PREPARE stmt;
    END IF;
END //
DELIMITER ;

CALL jk_add_index_if_missing('auth_handoffs', 'idx_auth_handoffs_user', '`user_id`');
CALL jk_add_index_if_missing('friend_recommendations', 'idx_friend_recommendations_recommended', '`recommended_user_id`');

DROP PROCEDURE IF EXISTS jk_add_index_if_missing;
