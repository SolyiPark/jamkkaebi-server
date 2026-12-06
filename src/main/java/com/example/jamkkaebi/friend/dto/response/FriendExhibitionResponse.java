package com.example.jamkkaebi.friend.dto.response;

import com.example.jamkkaebi.friend.domain.GiftState;
import com.example.jamkkaebi.friend.spi.ExhibitionView;
import com.fasterxml.jackson.annotation.JsonInclude;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.util.List;

/**
 * 친구 전시관 — 친구가 마지막으로 접속했을 때의 스냅샷.
 *
 * @param owner                전시관 주인
 * @param grid                 배치 좌표 범위
 * @param spirits              배치되고 숨기지 않은 도깨비
 * @param buildings            배치된 건물
 * @param relics               배치된 유물 받침대
 * @param capturedAt           마지막 접속 시각
 * @param giftState            선물 버튼 상태
 * @param visitRewardAvailable 오늘 방문 보상을 아직 받지 않았는지
 * @param recentVisitDays      최근 30일 동안 내가 이 친구 전시관을 방문한 날 수
 * @param visitorNickname      지금 열람한 나(방문객)의 닉네임. 이 전시관의 도깨비가 나를 부를 때 쓴다
 * @param recentVisitDates     최근 30일(오늘 포함) 동안 내가 이 친구 전시관을 방문한 날들, 가까운 날부터.
 *                             {@code recentVisitDays} 는 이 목록의 길이다. 도깨비가 "며칠 전에 왔다"를 실제 기록대로 말하는 데 쓴다
 * @param visitedEarlierToday  이 열람 전에 오늘 이미 이 친구 전시관을 방문했는지 (같은 날 다시 열면 {@code true}).
 *                             방문은 하루에 한 번만 세어 같은 날 다시 와도 {@code recentVisitDays} 가 그대로라, 이 값이 없으면 도깨비가
 *                             같은 날 두 번째 손님을 "처음 온 친구"로 맞는다. 열람 없이 방문 보상을 먼저 받은 것도 방문이라(§3.9.11) 그 뒤 첫 열람도 {@code true} 다
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record FriendExhibitionResponse(
        PlayerCard owner,
        ExhibitionView.Grid grid,
        List<ExhibitionView.SpiritView> spirits,
        List<ExhibitionView.BuildingView> buildings,
        List<ExhibitionView.RelicView> relics,
        LocalDateTime capturedAt,
        GiftState giftState,
        boolean visitRewardAvailable,
        int recentVisitDays,
        String visitorNickname,
        List<LocalDate> recentVisitDates,
        boolean visitedEarlierToday
) {
}
