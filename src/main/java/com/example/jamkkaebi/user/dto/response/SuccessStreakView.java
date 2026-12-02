package com.example.jamkkaebi.user.dto.response;

import com.example.jamkkaebi.user.domain.User;

import java.time.LocalDate;

/**
 * 연속 정화 성공 기록. 프로필 응답과 정화 정산 응답에 같은 모양으로 실린다.
 *
 * <p>접속이 아니라 <b>정화 한 판을 성공으로 정산한 날</b>이 연달아 며칠인지다. 날짜는 게임 일자(KST 자정 경계)로 센다.
 *
 * @param days           오늘 기준으로 이어지고 있는 일수. 어제도 오늘도 성공하지 않았으면 0
 * @param bestDays       지금까지 가장 길었던 일수
 * @param succeededToday 오늘 이미 성공했는지. {@code false} 이고 {@code days} 가 1 이상이면 오늘 성공해야 이어진다
 */
public record SuccessStreakView(int days, int bestDays, boolean succeededToday) {

    public static SuccessStreakView of(User user, LocalDate today) {
        return new SuccessStreakView(
                user.currentSuccessStreak(today), user.getBestSuccessStreakDays(), user.succeededOn(today));
    }
}
