package com.example.jamkkaebi.codex.dto.response;

import com.example.jamkkaebi.codex.domain.CodexCardState;
import com.example.jamkkaebi.relic.domain.Clarity;
import com.example.jamkkaebi.relic.domain.RelicMaster;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.dto.response.RelicCard;
import com.fasterxml.jackson.annotation.JsonInclude;

/**
 * 도감 카드 상세.
 *
 * <p><b>완료({@code FULL_COLOR})한 카드에서만 실화 기록이 열린다.</b> 미완료 카드는 오류가 아니라 가려진
 * 카드를 돌려준다.
 *
 * @param relic       유물 카드. {@code LOCKED} 면 생략
 * @param clarity        선명도 배지. {@code FULL_COLOR} 만
 * @param codexUnread    등록된 뒤 아직 열어 보지 않은 카드인지. {@code FULL_COLOR} 만. 조회로는 바뀌지 않고
 *                       {@code PUT /api/codex/relics/{relicId}/viewed} 로 꺼진다
 * @param record         실화 기록. {@code FULL_COLOR} 가 아니면 생략
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record CodexRelicResponse(
        Integer relicId,
        CodexCardState cardState,
        RelicCard relic,
        Clarity clarity,
        Boolean codexUnread,
        CodexRecordView record
) {

    /**
     * @param owned   이 사용자의 진행 상태. 보유하지 않았으면 {@code null}
     * @param clarity 현재 선명도. 완료하지 않았으면 {@code null}
     */
    public static CodexRelicResponse of(RelicMaster master, UserRelic owned, Clarity clarity) {
        CodexCardView card = CodexCardView.of(master, owned, clarity);
        CodexRecordView record = card.cardState() == CodexCardState.FULL_COLOR
                ? new CodexRecordView(master.getRealStory(), master.getHeritageUrl(), master.getReportUrl())
                : null;
        return new CodexRelicResponse(card.relicId(), card.cardState(), card.relic(),
                card.clarity(), card.codexUnread(), record);
    }
}
