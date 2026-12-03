package com.example.jamkkaebi.purification.dto.response;

import com.example.jamkkaebi.purification.domain.NextAction;
import com.example.jamkkaebi.purification.domain.PlayResult;
import com.example.jamkkaebi.relic.domain.Clarity;
import com.example.jamkkaebi.relic.domain.Phase;
import com.example.jamkkaebi.relic.domain.RelicStatus;
import com.example.jamkkaebi.relic.domain.RevealLevel;
import com.example.jamkkaebi.relic.dto.response.BuildingView;
import com.example.jamkkaebi.relic.dto.response.RelicCard;
import com.example.jamkkaebi.user.dto.response.SuccessStreakView;
import com.fasterxml.jackson.annotation.JsonInclude;

import java.time.LocalDateTime;
import java.util.List;

/**
 * 한 판의 정산 결과.
 *
 * @param perfectStreak    이 도깨비의 연속 완벽 정화 수. 최초 정화면 {@code null}
 * @param revealed         이번 판에서 <b>새로</b> 도달한 공개 단계. 최초 정화의 봉인 해제({@code FORM})·기억 회복({@code NAMED})
 *                         성공에만 있고, 오염 관리 성공·실패·관리 플레이에는 없다
 * @param careCount        관리 플레이 성공 횟수. 완료 전이면 {@code null}
 * @param clarity          정산 뒤 지금 선명도. 완료 전이면 {@code null}
 * @param lastPurifiedAt   마지막으로 정화에 성공한 시각. 완료 전이면 {@code null}
 * @param clarityChangesAt 이대로 두면 선명도가 한 칸 떨어지는 시각. 완료 전이거나 재봉인이면 {@code null}
 * @param successStreak    정산 뒤의 연속 정화 성공 기록. 같은 결과를 다시 보고하면 그때의 값이다(다시 세지 않는다)
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record PurificationResultResponse(
        PlayResult result,
        boolean perfect,
        Integer perfectStreak,
        Rewards rewards,
        RelicCard relic,
        RelicStatus status,
        RevealLevel revealed,
        NextStep next,
        Integer careCount,
        Clarity clarity,
        LocalDateTime lastPurifiedAt,
        LocalDateTime clarityChangesAt,
        BuildingView buildingAwarded,
        List<String> badgesEarned,
        SuccessStreakView successStreak
) {

    /**
     * 이번 판에서 얻은 것
     */
    public record Rewards(int jeongseong) {
    }

    /**
     * 결과 화면의 주 버튼.
     *
     * @param phase           이어서 할 페이즈. 끝났거나 실패면 {@code null}
     * @param remainingPhases 선명까지 남은 복구 순서. 끝났거나 실패면 {@code null}
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record NextStep(NextAction action, Phase phase, List<Phase> remainingPhases) {

        public static NextStep of(NextAction action) {
            return new NextStep(action, null, null);
        }
    }
}
