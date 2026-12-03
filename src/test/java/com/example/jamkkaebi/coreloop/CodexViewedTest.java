package com.example.jamkkaebi.coreloop;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.test.web.servlet.ResultActions;

import static org.assertj.core.api.Assertions.assertThat;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 도감의 "새로 등록, 아직 안 봄" 표시 — 최초 정화를 마쳐 등록되는 순간 켜지고, 카드를 열어 봤다는 요청으로 꺼진다.
 *
 * <p>도깨비 번호는 시대 순서대로 1~3 삼국, 4~6 고려, 7~9 조선이다.
 */
class CodexViewedTest extends CoreLoopApiTestSupport {

    private ResultActions markViewed(Player player, int relicId) throws Exception {
        return put(player, "/api/codex/relics/{relicId}/viewed", "", relicId);
    }

    @Test
    @DisplayName("최초 정화를 끝까지 마치면 안 본 카드로 등록되고, 작업대·도감 응답이 같은 값을 준다")
    void 등록되면_안_본_카드() throws Exception {
        Player player = player("발굴꾼");
        give(player, 1);
        clearPhase(player, 1, null);
        clearPhase(player, 1, null);

        // 완료 전에는 카드에 그 표시가 없다.
        get(player, "/api/codex/relics/{relicId}", 1)
                .andExpect(jsonPath("$.data.cardState").value("SILHOUETTE"))
                .andExpect(jsonPath("$.data.codexUnread").doesNotExist());

        clearPhase(player, 1, null).andExpect(status().isOk());

        get(player, "/api/workbench")
                .andExpect(jsonPath("$.data.spirits[0].relicId").value(1))
                .andExpect(jsonPath("$.data.spirits[0].codexUnread").value(true));
        get(player, "/api/codex/eras/{era}", "THREE_KINGDOMS")
                .andExpect(jsonPath("$.data.cards[0].codexUnread").value(true))
                .andExpect(jsonPath("$.data.cards[1].codexUnread").doesNotExist());
        // 조회로는 꺼지지 않는다.
        get(player, "/api/codex/relics/{relicId}", 1)
                .andExpect(jsonPath("$.data.codexUnread").value(true));
        get(player, "/api/codex/relics/{relicId}", 1)
                .andExpect(jsonPath("$.data.codexUnread").value(true));
    }

    @Test
    @DisplayName("카드를 봤다고 알리면 꺼지고, 다시 알려도 결과가 같다")
    void 본_것으로_적기() throws Exception {
        Player player = player("발굴꾼");
        giveCompleted(player, 1);
        giveCompleted(player, 2);

        markViewed(player, 1)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.code").value("OK"))
                .andExpect(jsonPath("$.data.relicId").value(1))
                .andExpect(jsonPath("$.data.cardState").value("FULL_COLOR"))
                .andExpect(jsonPath("$.data.codexUnread").value(false))
                .andExpect(jsonPath("$.data.record").exists());
        markViewed(player, 1)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.codexUnread").value(false));

        get(player, "/api/codex/relics/{relicId}", 1)
                .andExpect(jsonPath("$.data.codexUnread").value(false));
        // 다른 카드는 그대로다.
        get(player, "/api/codex/relics/{relicId}", 2)
                .andExpect(jsonPath("$.data.codexUnread").value(true));
        assertThat(userRelicRepository.findByUserIdAndRelicId(player.id(), 1).orElseThrow().isCodexUnread()).isFalse();
    }

    @Test
    @DisplayName("관리 플레이로 다시 정화해도 본 카드가 다시 안 본 카드가 되지 않는다")
    void 관리_플레이는_건드리지_않음() throws Exception {
        Player player = player("관리인");
        giveCompleted(player, 1);
        markViewed(player, 1).andExpect(status().isOk());

        clearPhase(player, 1, com.example.jamkkaebi.relic.domain.Difficulty.NORMAL).andExpect(status().isOk());

        get(player, "/api/codex/relics/{relicId}", 1)
                .andExpect(jsonPath("$.data.codexUnread").value(false));
    }

    @Test
    @DisplayName("다른 사용자의 표시는 건드리지 않는다")
    void 사용자별() throws Exception {
        Player mine = player("발굴꾼");
        Player other = player("이웃");
        giveCompleted(mine, 1);
        giveCompleted(other, 1);

        markViewed(mine, 1).andExpect(status().isOk());

        get(other, "/api/codex/relics/{relicId}", 1)
                .andExpect(jsonPath("$.data.codexUnread").value(true));
    }

    @Test
    @DisplayName("없는 유물 번호·보유하지 않은 유물·완료하지 않은 유물은 거절한다")
    void 거절() throws Exception {
        Player player = player("발굴꾼");
        give(player, 2);

        markViewed(player, 999)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"));
        markViewed(player, 1)
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("W001"));
        markViewed(player, 2)
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("W002"));
    }

    @Test
    @DisplayName("로그인하지 않으면 거절한다")
    void 인증_필요() throws Exception {
        mockMvc.perform(org.springframework.test.web.servlet.request.MockMvcRequestBuilders
                        .put("/api/codex/relics/{relicId}/viewed", 1))
                .andExpect(status().isUnauthorized());
    }
}
