package com.example.jamkkaebi.user.domain;

import com.example.jamkkaebi.auth.domain.AuthProvider;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.time.LocalDate;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * 연속 정화 성공 일수의 날짜 규칙.
 */
class UserSuccessStreakTest {

    private static final LocalDate DAY = LocalDate.of(2026, 12, 3);

    private static User user() {
        return User.builder()
                .provider(AuthProvider.GOOGLE).providerUserId("p").friendCode("ABCD2345").nickname("발굴꾼")
                .build();
    }

    @Test
    @DisplayName("마지막 성공일이 오늘이면 그대로, 어제면 +1, 그 밖은 1")
    void 기록_규칙() {
        User user = user();

        user.recordPurificationSuccess(DAY);
        user.recordPurificationSuccess(DAY);
        assertThat(user.getSuccessStreakDays()).isEqualTo(1);

        user.recordPurificationSuccess(DAY.plusDays(1));
        assertThat(user.getSuccessStreakDays()).isEqualTo(2);

        user.recordPurificationSuccess(DAY.plusDays(3));
        assertThat(user.getSuccessStreakDays()).isEqualTo(1);
        assertThat(user.getBestSuccessStreakDays()).isEqualTo(2);
        assertThat(user.getLastSuccessDate()).isEqualTo(DAY.plusDays(3));
    }

    @Test
    @DisplayName("읽을 때 마지막 성공일이 어제보다 전이면 0, 어제나 오늘이면 저장된 값")
    void 읽기_규칙() {
        User user = user();
        assertThat(user.currentSuccessStreak(DAY)).isZero();
        assertThat(user.succeededOn(DAY)).isFalse();

        user.recordPurificationSuccess(DAY);
        assertThat(user.currentSuccessStreak(DAY)).isEqualTo(1);
        assertThat(user.succeededOn(DAY)).isTrue();
        assertThat(user.currentSuccessStreak(DAY.plusDays(1))).isEqualTo(1);
        assertThat(user.succeededOn(DAY.plusDays(1))).isFalse();
        assertThat(user.currentSuccessStreak(DAY.plusDays(2))).isZero();
    }

    @Test
    @DisplayName("마지막 성공일보다 앞선 날짜는 기록을 건드리지 않는다")
    void 시계가_뒤로_가도_유지() {
        User user = user();
        user.recordPurificationSuccess(DAY);
        user.recordPurificationSuccess(DAY.plusDays(1));

        user.recordPurificationSuccess(DAY);

        assertThat(user.getSuccessStreakDays()).isEqualTo(2);
        assertThat(user.getLastSuccessDate()).isEqualTo(DAY.plusDays(1));
    }
}
