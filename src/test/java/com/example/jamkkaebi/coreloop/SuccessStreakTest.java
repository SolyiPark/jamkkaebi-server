package com.example.jamkkaebi.coreloop;

import com.example.jamkkaebi.relic.domain.Difficulty;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.test.web.servlet.ResultActions;

import java.time.Duration;
import java.time.LocalDateTime;

import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 연속 정화 성공 일수 — 접속이 아니라 "정화 한 판을 성공으로 정산한 날"이 연달아 며칠인가.
 *
 * <p>날짜는 게임 일자(KST 자정)로 세고, 끊김은 따로 처리하지 않고 읽을 때 판단한다. 시계를 옮겨 가며 확인한다.
 */
class SuccessStreakTest extends CoreLoopApiTestSupport {

    private static final String SUCCESS_BODY = """
            {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":0,
             "bonusTiles":{"jeongseong":0}}
            """;

    private ResultActions expectStreak(ResultActions result, int days, int bestDays, boolean today) throws Exception {
        return result
                .andExpect(jsonPath("$.data.successStreak.days").value(days))
                .andExpect(jsonPath("$.data.successStreak.bestDays").value(bestDays))
                .andExpect(jsonPath("$.data.successStreak.succeededToday").value(today));
    }

    private ResultActions profile(Player player) throws Exception {
        return get(player, "/api/users/me").andExpect(status().isOk());
    }

    private void nextDayMorning() {
        clock.set(LocalDateTime.now(clock).toLocalDate().plusDays(1).atTime(9, 0));
    }

    @Test
    @DisplayName("한 번도 성공하지 않은 계정은 0일이고, 접속만으로는 오르지 않는다")
    void 처음에는_0일() throws Exception {
        Player player = player("새내기");

        expectStreak(profile(player), 0, 0, false);
        nextDayMorning();
        expectStreak(profile(player), 0, 0, false);
    }

    @Test
    @DisplayName("성공 정산이 그날을 채우고, 정산 응답과 프로필이 같은 값을 준다")
    void 첫_성공() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);

        expectStreak(clearPhase(player, 1, null).andExpect(status().isOk()), 1, 1, true);
        expectStreak(profile(player), 1, 1, true);
    }

    @Test
    @DisplayName("같은 날 여러 판을 성공해도 하루로 센다")
    void 같은_날_여러_판() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);

        clearPhase(player, 1, null);
        expectStreak(clearPhase(player, 1, null), 1, 1, true);
        expectStreak(clearPhase(player, 1, null), 1, 1, true);
    }

    @Test
    @DisplayName("다음 날 성공하면 이어지고, 그 전에는 어제까지의 일수에 '오늘은 아직'으로 나온다")
    void 다음_날_이어짐() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);
        clearPhase(player, 1, null);

        nextDayMorning();
        expectStreak(profile(player), 1, 1, false);
        expectStreak(clearPhase(player, 1, null), 2, 2, true);

        nextDayMorning();
        expectStreak(clearPhase(player, 1, null), 3, 3, true);
    }

    @Test
    @DisplayName("자정을 넘겨 정산하면 정산한 날을 채운다")
    void 자정_경계() throws Exception {
        Player player = player("올빼미");
        give(player, 1);
        clock.set(START.toLocalDate().atTime(23, 58));
        clearPhase(player, 1, null);

        // 23:59 에 시작해 자정을 넘겨 보고한다. 어제에 이어 오늘이 채워진다.
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(3));
        expectStreak(post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isOk()), 2, 2, true);
    }

    @Test
    @DisplayName("하루를 거르면 읽을 때 0일이고, 다시 성공하면 1일부터다. 최고 기록은 남는다")
    void 끊김() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);
        give(player, 2);
        clearPhase(player, 1, null);
        nextDayMorning();
        clearPhase(player, 1, null);

        nextDayMorning();
        nextDayMorning();
        expectStreak(profile(player), 0, 2, false);
        expectStreak(clearPhase(player, 2, null), 1, 2, true);
    }

    @Test
    @DisplayName("실패한 판은 그날을 채우지 않는다")
    void 실패는_세지_않음() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);

        String token = startPurification(player, 1, null);
        expectStreak(post(player, "/api/purifications/{token}/result", """
                {"result":"FAILURE","failReason":"GAVE_UP","tapsUsed":0,"scoutsUsed":0,"damage":0,
                 "bonusTiles":{"jeongseong":0}}
                """, token).andExpect(status().isOk()), 0, 0, false);
        expectStreak(profile(player), 0, 0, false);
    }

    @Test
    @DisplayName("이미 복원한 유물을 다시 정화한 관리 플레이의 성공도 센다")
    void 관리_플레이도_셈() throws Exception {
        Player player = player("관리인");
        giveCompleted(player, 1);

        expectStreak(clearPhase(player, 1, Difficulty.NORMAL).andExpect(status().isOk()), 1, 1, true);
    }

    @Test
    @DisplayName("같은 결과를 다시 보고해도 다시 세지 않는다")
    void 재보고는_세지_않음() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));
        expectStreak(post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token), 1, 1, true);

        // 다음 날에 어제 판의 결과를 다시 보낸다. 정산은 되풀이되지 않고, 응답은 지금 기준의 기록이다.
        nextDayMorning();
        expectStreak(post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isOk()), 1, 1, false);
        expectStreak(profile(player), 1, 1, false);
    }

    @Test
    @DisplayName("닉네임을 바꾼 응답에도 연속 기록이 실린다")
    void 프로필_수정_응답() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);
        clearPhase(player, 1, null);

        expectStreak(patch(player, "/api/users/me/nickname", "{\"nickname\":\"새이름\"}")
                .andExpect(status().isOk()), 1, 1, true);
    }

    @Test
    @DisplayName("자정 직전에 정산한 성공은 응답에도 그날의 성공으로 나온다")
    void 자정_직전_성공() throws Exception {
        Player player = player("밤샘");
        give(player, 1);
        clock.set(START.toLocalDate().atTime(23, 58));
        String token = startPurification(player, 1, null);

        // 서비스가 시각을 읽을 때마다 1ms 씩 흐른다 — 정산과 응답이 시각을 따로 읽으면 응답은 다음 날이다
        clock.set(START.toLocalDate().atTime(23, 59, 59, 999_000_000));
        clock.tickEachRead(Duration.ofMillis(1));
        ResultActions reported = post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token);
        clock.tickEachRead(Duration.ZERO);

        expectStreak(reported.andExpect(status().isOk()), 1, 1, true);
    }
}
