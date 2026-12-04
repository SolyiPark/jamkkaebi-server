package com.example.jamkkaebi.user.dto.response;

import com.example.jamkkaebi.user.domain.User;

import java.time.LocalDate;

/**
 * 내 프로필 응답.
 *
 * <p>{@code userId} 와 {@code providerUserId} 는 담지 않는다 — 밖으로 나가는 식별자는 친구 코드
 * 하나뿐이다.
 *
 * @param friendCode 친구 코드
 * @param nickname   닉네임
 * @param spiritId      프로필 아바타 식별자 ({@code null} 이면 기본 사람 모양)
 * @param successStreak 연속 정화 성공 기록
 * @param jeongseong    정성 잔액. 정화 정산·친구 방문·선물·중복 환전으로 늘고 상자 구매로 준다
 */
public record MyProfileResponse(
        String friendCode,
        String nickname,
        Long spiritId,
        SuccessStreakView successStreak,
        int jeongseong
) {

    /**
     * @param today 게임 일자. 연속 기록이 끊겼는지와 오늘 성공했는지를 이 날짜로 판단한다
     */
    public static MyProfileResponse from(User user, LocalDate today) {
        return new MyProfileResponse(user.getFriendCode(), user.getNickname(), user.getSpiritId(),
                SuccessStreakView.of(user, today), user.getJeongseong());
    }
}
