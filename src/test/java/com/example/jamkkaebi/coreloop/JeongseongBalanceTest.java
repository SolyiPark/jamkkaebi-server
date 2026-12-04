package com.example.jamkkaebi.coreloop;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.test.web.servlet.ResultActions;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 프로필의 정성 잔액 — 클라이언트가 잔액을 볼 수 있는 유일한 자리다.
 *
 * <p>다른 응답은 "이번에 얻은 양"만 주므로, 클라이언트는 재화가 바뀐 뒤 프로필을 다시 읽어 잔액을 맞춘다.
 */
class JeongseongBalanceTest extends CoreLoopApiTestSupport {

    private ResultActions profile(Player player) throws Exception {
        return get(player, "/api/users/me").andExpect(status().isOk());
    }

    @Test
    @DisplayName("새 계정의 잔액은 0이다")
    void 처음에는_0() throws Exception {
        Player player = player("새내기");

        profile(player).andExpect(jsonPath("$.data.jeongseong").value(0));
    }

    @Test
    @DisplayName("정화 정산으로 얻은 정성만큼 프로필의 잔액이 는다")
    void 정산_뒤_잔액() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);

        int earned = read(clearPhase(player, 1, null).andExpect(status().isOk()), "$.data.rewards.jeongseong");

        assertThat(earned).isPositive();
        profile(player).andExpect(jsonPath("$.data.jeongseong").value(earned));
        assertThat(jeongseongOf(player)).isEqualTo(earned);
    }

    @Test
    @DisplayName("닉네임을 바꾼 응답에도 지금 잔액이 실린다")
    void 닉네임_변경_응답() throws Exception {
        Player player = player("발굴꾼");
        grantJeongseong(player, 70);

        patch(player, "/api/users/me/nickname", "{\"nickname\":\"새이름\"}")
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.jeongseong").value(70));
    }
}
