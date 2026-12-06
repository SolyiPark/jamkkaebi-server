package com.example.jamkkaebi.purification.dto.response;

import com.example.jamkkaebi.relic.domain.Difficulty;
import com.example.jamkkaebi.relic.domain.EntryRoute;
import com.example.jamkkaebi.relic.domain.Phase;
import com.example.jamkkaebi.relic.domain.SealMedium;

import java.time.LocalDateTime;

/**
 * 발급된 정화 세션.
 *
 * @param sessionToken          결과 보고에 쓰는 1회용 토큰
 * @param expiresAt             보고 마감 시간
 * @param sealMedium            이 유물의 봉인 매개체
 * @param clearJeongseong       성공했을 때의 정성(완벽·보너스 타일 제외). 완벽 정화 보너스는 모든 경로에 붙는다
 */
public record PurificationStartResponse(
        String sessionToken,
        LocalDateTime expiresAt,
        EntryRoute entryRoute,
        Phase phase,
        Difficulty difficulty,
        SealMedium sealMedium,
        BoardView board,
        int clearJeongseong
) {
}
