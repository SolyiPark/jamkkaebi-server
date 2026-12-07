package com.example.jamkkaebi.coreloop;

import com.example.jamkkaebi.relic.domain.Difficulty;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.time.Duration;
import java.time.LocalDateTime;

import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 건물 레벨 효과 — 그 시대 유물 3종에만 붙는 상시 패시브.
 *
 * <p>Lv.1 허용 위협 +1(모든 경로), Lv.2 관리 플레이 돋보기 +1, Lv.3 선명 유지 +1일.
 * 시작은 {@link #START}(2026-09-12 10:00)이고 완료한 유물의 마지막 정화도 그 시각이다.
 */
class BuildingEffectTest extends CoreLoopApiTestSupport {

    @Test
    @DisplayName("건물이 없으면 허용 위협 수는 3 이고 돋보기는 난이도 기본값이다")
    void 건물_없음() throws Exception {
        Player player = player("빈손");
        int relicId = relicIdsOf(Era.GORYEO).get(0);
        giveCompleted(player, relicId);

        post(player, "/api/purifications", "{\"relicId\":%d,\"difficulty\":\"NORMAL\"}".formatted(relicId))
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.board.allowedThreatHits").value(3))
                .andExpect(jsonPath("$.data.board.scoutLimit").value(3));
    }

    @Test
    @DisplayName("Lv.1 건물은 그 시대 유물의 최초 정화에도 허용 위협을 4 로 늘리고, 다른 시대 유물에는 붙지 않는다")
    void 레벨1_손상도_완화() throws Exception {
        Player player = player("석공");
        giveBuilding(player, Era.GORYEO, 1);
        int goryeo = relicIdsOf(Era.GORYEO).get(0);
        int joseon = relicIdsOf(Era.JOSEON).get(0);
        give(player, goryeo);
        give(player, joseon);

        post(player, "/api/purifications", "{\"relicId\":%d}".formatted(goryeo))
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.entryRoute").value("FIRST"))
                .andExpect(jsonPath("$.data.board.allowedThreatHits").value(4))
                .andExpect(jsonPath("$.data.board.scoutLimit").value(3));

        post(player, "/api/purifications", "{\"relicId\":%d}".formatted(joseon))
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.board.allowedThreatHits").value(3));
    }

    @Test
    @DisplayName("Lv.2 건물은 관리 플레이 돋보기를 1 늘리고, 늘린 횟수까지 쓴 보고를 받는다 — 어려움이면 5 + 1 = 6")
    void 레벨2_관리_플레이_돋보기() throws Exception {
        Player player = player("석공");
        giveBuilding(player, Era.GORYEO, 2);
        int relicId = relicIdsOf(Era.GORYEO).get(0);
        giveCompleted(player, relicId);

        String token = startPurification(player, relicId, Difficulty.NORMAL);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":4,"damage":0,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isOk());

        post(player, "/api/purifications", "{\"relicId\":%d,\"difficulty\":\"HARD\"}".formatted(relicId))
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.board.scoutLimit").value(6))
                .andExpect(jsonPath("$.data.board.allowedThreatHits").value(4));
    }

    @Test
    @DisplayName("Lv.2 건물이 없으면 돋보기 상한을 넘긴 보고는 거절된다")
    void 레벨1은_돋보기_그대로() throws Exception {
        Player player = player("석공");
        giveBuilding(player, Era.GORYEO, 1);
        int relicId = relicIdsOf(Era.GORYEO).get(0);
        giveCompleted(player, relicId);

        String token = startPurification(player, relicId, Difficulty.NORMAL);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":4,"damage":0,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("P003"));
    }

    @Test
    @DisplayName("Lv.3 건물은 선명 → 흐려짐을 8일로 늦추고, 다음 변화·재봉인 시각도 같은 규칙을 쓴다")
    void 레벨3_선명_유지() throws Exception {
        Player player = player("석공");
        giveBuilding(player, Era.GORYEO, 3);
        int goryeo = relicIdsOf(Era.GORYEO).get(0);
        int joseon = relicIdsOf(Era.JOSEON).get(0);
        giveCompleted(player, goryeo);
        giveCompleted(player, joseon);

        clock.set(START.plusDays(7));
        get(player, "/api/relics/{id}", goryeo)
                .andExpect(jsonPath("$.data.clarity").value("CLEAR"))
                .andExpect(jsonPath("$.data.clarityChangesAt").value("2026-09-20T10:00:00"))
                .andExpect(jsonPath("$.data.resealAt").value("2026-09-27T10:00:00"));
        // 다른 시대 유물은 7일에 흐려진다.
        get(player, "/api/relics/{id}", joseon)
                .andExpect(jsonPath("$.data.clarity").value("FADED"));

        // 작업대 목록도 같은 규칙을 쓴다 (건물은 한 번만 읽어 둔다)
        get(player, "/api/workbench")
                .andExpect(jsonPath("$.data.spirits[?(@.relicId == %d)].clarity".formatted(goryeo)).value("CLEAR"))
                .andExpect(jsonPath("$.data.spirits[?(@.relicId == %d)].clarity".formatted(joseon)).value("FADED"))
                .andExpect(jsonPath("$.data.spirits[0].relicId").value(joseon));

        clock.set(START.plusDays(8));
        get(player, "/api/relics/{id}", goryeo)
                .andExpect(jsonPath("$.data.clarity").value("FADED"))
                .andExpect(jsonPath("$.data.clarityChangesAt").value("2026-09-27T10:00:00"));

        clock.set(START.plusDays(15));
        get(player, "/api/relics/{id}", goryeo)
                .andExpect(jsonPath("$.data.clarity").value("RESEALED"));
    }

    @Test
    @DisplayName("건물 상세는 지금 레벨의 효과를 싣고, 강화하면 효과가 늘어난다")
    void 건물_상세_효과() throws Exception {
        Player player = player("석공");
        int buildingId = giveBuilding(player, Era.GORYEO, 1);
        grantJeongseong(player, 20);

        get(player, "/api/buildings/{id}", buildingId)
                .andExpect(jsonPath("$.data.effects.extraThreatHits").value(1))
                .andExpect(jsonPath("$.data.effects.extraCareScouts").value(0))
                .andExpect(jsonPath("$.data.effects.extraClearDays").value(0));

        post(player, "/api/buildings/{id}/level-up", "{\"targetLevel\":2}", buildingId)
                .andExpect(status().isOk());

        get(player, "/api/buildings/{id}", buildingId)
                .andExpect(jsonPath("$.data.effects.extraThreatHits").value(1))
                .andExpect(jsonPath("$.data.effects.extraCareScouts").value(1))
                .andExpect(jsonPath("$.data.effects.extraClearDays").value(0));
    }

    /** 시대 유물 3종을 돌리지 않고 그 레벨의 건물을 쥐여 준다. */
    private int giveBuilding(Player player, Era era, int level) {
        int buildingId = catalog.buildingOf(era).orElseThrow().getId();
        UserBuilding building = UserBuilding.awarded(player.id(), buildingId, LocalDateTime.now(clock));
        for (int current = 1; current < level; current++) {
            building.levelUp();
        }
        userBuildingRepository.save(building);
        return buildingId;
    }
}
