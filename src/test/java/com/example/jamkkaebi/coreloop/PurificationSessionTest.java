package com.example.jamkkaebi.coreloop;

import com.example.jamkkaebi.purification.domain.SessionStatus;
import com.example.jamkkaebi.relic.domain.Difficulty;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import com.example.jamkkaebi.relic.domain.UserRelic;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.Callable;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 정화 세션 — 발급 규칙과 결과 검증.
 *
 * <p>서버가 보드를 재현하지 않기로 했으므로(백엔드 계획 결정 ①), 여기서 지키는 것은 "발급한 세션인가,
 * 이미 정산했는가, 상한을 넘지 않았는가, 비상식적으로 빠르지 않은가" 네 가지뿐이다. 그 네 가지가
 * 실제로 걸리는지가 이 파일의 내용이다.
 */
class PurificationSessionTest extends CoreLoopApiTestSupport {

    private static final String SUCCESS_BODY = """
            {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":0,
             "bonusTiles":{"jeongseong":0}}
            """;

    @Test
    @DisplayName("난이도 목록은 세 단계를 수치와 함께 주고, 해금 조건은 없다")
    void 난이도_목록() throws Exception {
        Player player = player("탐색가");

        get(player, "/api/difficulties")
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.difficulties.length()").value(3))
                .andExpect(jsonPath("$.data.difficulties[0].difficulty").value("EASY"))
                .andExpect(jsonPath("$.data.difficulties[1].difficulty").value("NORMAL"))
                .andExpect(jsonPath("$.data.difficulties[1].boardWidth").value(7))
                .andExpect(jsonPath("$.data.difficulties[1].boardHeight").value(8))
                .andExpect(jsonPath("$.data.difficulties[1].tapBudget").value(19))
                .andExpect(jsonPath("$.data.difficulties[2].difficulty").value("HARD"))
                .andExpect(jsonPath("$.data.difficulties[2].unlockStage").doesNotExist());
    }

    @Test
    @DisplayName("난이도마다 목표 형상을 개수와 칸 수 합으로 준다 — 3개/10칸 · 3개/12칸 · 4개/14칸")
    void 난이도별_목표_형상() throws Exception {
        Player player = player("탐색가");

        get(player, "/api/difficulties")
                .andExpect(jsonPath("$.data.difficulties[0].shapeCount").value(3))
                .andExpect(jsonPath("$.data.difficulties[0].shapeCellTotal").value(10))
                .andExpect(jsonPath("$.data.difficulties[1].shapeCount").value(3))
                .andExpect(jsonPath("$.data.difficulties[1].shapeCellTotal").value(12))
                .andExpect(jsonPath("$.data.difficulties[2].shapeCount").value(4))
                .andExpect(jsonPath("$.data.difficulties[2].shapeCellTotal").value(14));
    }

    @Test
    @DisplayName("난이도마다 위협·도움·보너스·강화 타일 수를 준다")
    void 난이도별_특수_타일_수() throws Exception {
        Player player = player("탐색가");

        get(player, "/api/difficulties")
                .andExpect(jsonPath("$.data.difficulties[0].threatCount").value(3))
                .andExpect(jsonPath("$.data.difficulties[0].reinforcedOnShape").value(1))
                .andExpect(jsonPath("$.data.difficulties[0].reinforcedOnField").value(1))
                .andExpect(jsonPath("$.data.difficulties[0].helperCount").value(1))
                .andExpect(jsonPath("$.data.difficulties[0].bonusJeongseongCount").value(1))
                .andExpect(jsonPath("$.data.difficulties[0].bonusCrystalCount").doesNotExist())
                .andExpect(jsonPath("$.data.difficulties[2].threatCount").value(8))
                .andExpect(jsonPath("$.data.difficulties[2].reinforcedOnShape").value(2))
                .andExpect(jsonPath("$.data.difficulties[2].reinforcedOnField").value(2))
                .andExpect(jsonPath("$.data.difficulties[2].helperCount").value(2))
                .andExpect(jsonPath("$.data.difficulties[2].bonusJeongseongCount").value(3))
                .andExpect(jsonPath("$.data.difficulties[2].bonusCrystalCount").doesNotExist());
    }

    @Test
    @DisplayName("보드에는 목표 형상과 함께 보드 생성기 명세 §5.1 의 특수 타일 수가 실린다")
    void 보드의_특수_타일_수() throws Exception {
        Player player = player("발굴꾼");
        giveCompleted(player, 1);

        post(player, "/api/purifications", """
                {"relicId":1,"difficulty":"NORMAL"}
                """)
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.board.threatCount").value(6))
                .andExpect(jsonPath("$.data.board.reinforcedOnShape").value(2))
                .andExpect(jsonPath("$.data.board.reinforcedOnField").value(1))
                .andExpect(jsonPath("$.data.board.helperCount").value(1))
                .andExpect(jsonPath("$.data.board.bonusJeongseongCount").value(2))
                .andExpect(jsonPath("$.data.board.bonusCrystalCount").doesNotExist())
                .andExpect(jsonPath("$.data.board.shapeCellTotal").value(12));
    }

    @Test
    @DisplayName("보드에는 목표 형상의 개수와 칸 수 합만 실린다 — 모양은 클라이언트가 모양 풀에서 고른다")
    void 보드의_목표_형상() throws Exception {
        Player player = player("발굴꾼");
        giveCompleted(player, 1);

        post(player, "/api/purifications", """
                {"relicId":1,"difficulty":"EASY"}
                """)
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.board.shapeCount").value(3))
                .andExpect(jsonPath("$.data.board.shapeCellTotal").value(10))
                .andExpect(jsonPath("$.data.board.shapeSizes").doesNotExist());
    }

    @Test
    @DisplayName("세션에는 그 유물의 봉인 매개체가 실려 보드 아트 세트를 고를 수 있다")
    void 봉인_매개체() throws Exception {
        Player player = player("수집가");
        give(player, 1);
        give(player, 2);
        give(player, 6);

        post(player, "/api/purifications", "{\"relicId\":1}")
                .andExpect(jsonPath("$.data.sealMedium").value("ROOT"));
        post(player, "/api/purifications", "{\"relicId\":2}")
                .andExpect(jsonPath("$.data.sealMedium").value("SOOT"));
        post(player, "/api/purifications", "{\"relicId\":6}")
                .andExpect(jsonPath("$.data.sealMedium").value("FOG"));
    }

    @Test
    @DisplayName("정수 자리에 소수를 보내면 잘라서 받지 않고 C001 로 거절한다")
    void 소수는_정수로_받지_않는다() throws Exception {
        Player player = player("소수점");
        give(player, 1);

        // 1.5 를 1 로 잘라 받으면 보낸 쪽이 의도하지 않은 유물로 정화가 시작된다.
        post(player, "/api/purifications", "{\"relicId\":1.5}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"));
        post(player, "/api/purifications", "{\"relicId\":1.0}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"));
        post(player, "/api/purifications", "{\"relicId\":1}")
                .andExpect(status().isCreated());
    }
    @Test
    @DisplayName("최초 정화는 보통 고정이고, 다른 난이도를 보내면 P001")
    void 최초_정화는_난이도를_고를_수_없다() throws Exception {
        Player player = player("초보");
        give(player, 1);

        post(player, "/api/purifications", """
                {"relicId":1,"difficulty":"EASY"}
                """)
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("P001"));

        post(player, "/api/purifications", """
                {"relicId":1}
                """)
                .andExpect(status().isCreated())
                .andExpect(jsonPath("$.data.entryRoute").value("FIRST"))
                .andExpect(jsonPath("$.data.phase").value("UNSEAL"))
                .andExpect(jsonPath("$.data.difficulty").value("NORMAL"))
                .andExpect(jsonPath("$.data.board.seed").isNumber())
                .andExpect(jsonPath("$.data.board.tapBudget").value(19))
                // 배율 대신 이 판의 클리어 정성이 실린다. 완벽 보너스는 모든 경로에 붙으므로 대상 여부를 싣지 않는다.
                .andExpect(jsonPath("$.data.clearJeongseong").value(5))
                .andExpect(jsonPath("$.data.rewardMultiplier").doesNotExist())
                .andExpect(jsonPath("$.data.perfectBonusEligible").doesNotExist());
    }

    @Test
    @DisplayName("흐려지면 쉬움을 고를 수 없다 — 어려움은 해금 없이 바로 고를 수 있다")
    void 고를_수_없는_난이도() throws Exception {
        Player player = player("욕심쟁이");
        giveCompleted(player, 1);

        post(player, "/api/purifications", """
                {"relicId":1,"difficulty":"HARD"}
                """)
                .andExpect(status().isCreated());

        clock.advance(java.time.Duration.ofDays(4));
        post(player, "/api/purifications", """
                {"relicId":1,"difficulty":"EASY"}
                """)
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("P001"));
    }

    @Test
    @DisplayName("관리 플레이는 난이도를 보내야 한다")
    void 관리_플레이는_난이도가_필수() throws Exception {
        Player player = player("건망증");
        giveCompleted(player, 1);

        post(player, "/api/purifications", """
                {"relicId":1}
                """)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("difficulty"));
    }

    @Test
    @DisplayName("탭 예산을 넘겨 보고하면 거절한다")
    void 탭_예산_초과() throws Exception {
        Player player = player("수상한사람");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":999,"scoutsUsed":1,"damage":0,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("P003"));
    }

    @Test
    @DisplayName("세션을 받자마자 결과를 보내면 거절한다")
    void 너무_빠른_보고() throws Exception {
        Player player = player("자동화");
        give(player, 1);
        String token = startPurification(player, 1, null);

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("P003"));
    }

    @Test
    @DisplayName("시작하자마자 포기해도 실패 보고는 받는다 — 최소 플레이 시간은 성공에만 적용한다")
    void 바로_포기() throws Exception {
        Player player = player("바로포기");
        give(player, 1);
        String token = startPurification(player, 1, null);

        post(player, "/api/purifications/{token}/result", """
                {"result":"FAILURE","failReason":"GAVE_UP","tapsUsed":0,"scoutsUsed":0,"damage":0}
                """, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.result").value("FAILURE"))
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(0))
                .andExpect(jsonPath("$.data.next.action").value("RETRY"));
        assertThat(userRelicRepository.findByUserIdAndRelicId(player.id(), 1)
                .orElseThrow().getCurrentPhase().order()).isEqualTo(1);
    }

    @Test
    @DisplayName("새 세션을 시작하면 보고하지 않은 이전 세션은 무효가 된다")
    void 세션_쌓아두기_방지() throws Exception {
        Player player = player("저장왕");
        give(player, 1);
        String stale = startPurification(player, 1, null);
        startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, stale)
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("P002"));
    }

    @Test
    @DisplayName("만료된 세션에는 보고할 수 없다")
    void 만료된_세션() throws Exception {
        Player player = player("느림보");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofHours(1));

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("P002"));
    }

    @Test
    @DisplayName("남의 세션 토큰으로는 보고할 수 없다")
    void 남의_세션() throws Exception {
        Player owner = player("주인");
        Player stranger = player("나그네");
        give(owner, 1);
        String token = startPurification(owner, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(stranger, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("P002"));
    }

    @Test
    @DisplayName("같은 내용으로 다시 보고하면 처음 정산을 그대로 돌려주고 재화를 두 번 주지 않는다")
    void 정산_멱등() throws Exception {
        Player player = player("재시도");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(8));
        int afterFirst = jeongseongOf(player);

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(8));

        assertThat(jeongseongOf(player)).isEqualTo(afterFirst);
        assertThat(userRelicRepository.findByUserIdAndRelicId(player.id(), 1)
                .orElseThrow().getCurrentPhase().order()).isEqualTo(2);
    }

    @Test
    @DisplayName("다음 페이즈를 진행한 뒤 이전 판을 다시 보고해도 그 판에서 새로 열린 공개 단계를 그대로 준다")
    void 정산_멱등_공개_단계() throws Exception {
        Player player = player("늦은재시도");
        give(player, 1);
        String unseal = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, unseal)
                .andExpect(jsonPath("$.data.revealed").value("FORM"));

        // 기억 회복까지 진행해 지금 공개 단계는 NAMED다.
        clearPhase(player, 1, null).andExpect(jsonPath("$.data.revealed").value("NAMED"));

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, unseal)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.revealed").value("FORM"));
    }

    @Test
    @DisplayName("다음 페이즈를 진행한 뒤 이전 판을 다시 보고해도 그 판의 다음 단계 안내를 그대로 준다")
    void 정산_멱등_다음_단계() throws Exception {
        Player player = player("늦은안내");
        give(player, 1);
        String unseal = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, unseal)
                .andExpect(jsonPath("$.data.next.action").value("NEXT_PHASE"))
                .andExpect(jsonPath("$.data.next.phase").value("RECALL"));

        // 기억 회복까지 진행해 지금 유물의 다음 페이즈는 GUARD 다.
        clearPhase(player, 1, null).andExpect(jsonPath("$.data.next.phase").value("GUARD"));

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, unseal)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.next.action").value("NEXT_PHASE"))
                .andExpect(jsonPath("$.data.next.phase").value("RECALL"))
                .andExpect(jsonPath("$.data.next.remainingPhases[0]").value("RECALL"));
    }

    @Test
    @DisplayName("시대를 완성해 건물을 받은 판을 다시 보고해도 받은 건물을 그대로 준다 — 첫 응답을 놓친 클라이언트도 지급 연출을 띄운다")
    void 정산_멱등_건물_지급() throws Exception {
        Player player = player("건물재시도");
        List<Integer> goryeo = relicIdsOf(Era.GORYEO);
        for (int i = 0; i < 2; i++) {
            give(player, goryeo.get(i));
            completeFirstPurification(player, goryeo.get(i));
        }
        int last = goryeo.get(2);
        give(player, last);
        clearPhase(player, last, null);
        clearPhase(player, last, null);
        String guard = startPurification(player, last, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, guard)
                .andExpect(jsonPath("$.data.buildingAwarded.era").value("GORYEO"));

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, guard)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildingAwarded.era").value("GORYEO"))
                .andExpect(jsonPath("$.data.buildingAwarded.level").value(1));
        assertThat(userBuildingRepository.findAllByUserId(player.id())).hasSize(1);
    }

    @Test
    @DisplayName("건물을 받은 뒤 레벨을 올리고 그 판을 다시 보고해도 받을 때의 레벨(1)을 준다")
    void 정산_멱등_건물_지급_레벨() throws Exception {
        Player player = player("건물레벨");
        List<Integer> goryeo = relicIdsOf(Era.GORYEO);
        for (int i = 0; i < 2; i++) {
            give(player, goryeo.get(i));
            completeFirstPurification(player, goryeo.get(i));
        }
        int last = goryeo.get(2);
        give(player, last);
        clearPhase(player, last, null);
        clearPhase(player, last, null);
        String guard = startPurification(player, last, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, guard)
                .andExpect(jsonPath("$.data.buildingAwarded.level").value(1));

        // 지급받은 건물을 2레벨로 올린다
        UserBuilding owned = userBuildingRepository.findAllByUserId(player.id()).get(0);
        owned.levelUp();
        userBuildingRepository.save(owned);
        assertThat(userBuildingRepository.findAllByUserId(player.id()).get(0).getLevel()).isEqualTo(2);

        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, guard)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildingAwarded.era").value("GORYEO"))
                .andExpect(jsonPath("$.data.buildingAwarded.level").value(1));
    }

    @Test
    @DisplayName("정산한 세션에 다른 내용으로 보고하면 충돌이다")
    void 정산_후_다른_내용() throws Exception {
        Player player = player("변덕");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token).andExpect(status().isOk());

        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":3,"scoutsUsed":0,"damage":0,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("C003"));
    }

    @Test
    @DisplayName("실패해도 잃는 것이 없다 — 진행도와 선명도는 그대로고 다시 도전할 수 있다")
    void 실패는_잃는_것이_없다() throws Exception {
        Player player = player("도전자");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", """
                {"result":"FAILURE","failReason":"DAMAGE_FULL","tapsUsed":15,"scoutsUsed":3,"damage":100,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.next.action").value("RETRY"))
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(0))
                .andExpect(jsonPath("$.data.revealed").doesNotExist());

        UserRelic stored = userRelicRepository
                .findByUserIdAndRelicId(player.id(), 1).orElseThrow();
        assertThat(stored.getCurrentPhase().order()).isEqualTo(1);
        assertThat(jeongseongOf(player)).isZero();

        // 재도전에 비용이 없다.
        clearPhase(player, 1, null).andExpect(status().isOk());
    }

    @Test
    @DisplayName("성공에 실패 사유를 실으면 형식 오류다")
    void 결과와_사유의_조합() throws Exception {
        Player player = player("혼란");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","failReason":"GAVE_UP","tapsUsed":10,"scoutsUsed":1,"damage":0,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("failReason"));

        post(player, "/api/purifications/{token}/result", """
                {"result":"FAILURE","tapsUsed":10,"scoutsUsed":1,"damage":100,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("failReason"));
    }

    @Test
    @DisplayName("관리 플레이의 완벽 정화는 클리어 정성의 1.5배다 — 연속 완벽 수는 싣지 않는다")
    void 완벽_정화_보너스() throws Exception {
        Player player = player("장인");
        giveCompleted(player, 1);

        // 보통 5 에 완벽 보너스 50% → 7.5 를 반올림해 8
        clearPhase(player, 1, Difficulty.NORMAL)
                .andExpect(jsonPath("$.data.perfect").value(true))
                .andExpect(jsonPath("$.data.perfectStreak").doesNotExist())
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(8));

        // 손상이 있으면 보너스가 빠진다 — 5
        String token = startPurification(player, 1, Difficulty.NORMAL);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":40,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(jsonPath("$.data.perfect").value(false))
                .andExpect(jsonPath("$.data.perfectStreak").doesNotExist())
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(5));
    }

    @Test
    @DisplayName("최초 정화도 손상 0 으로 성공하면 완벽 정화다 — 보통 5 가 8 이 된다")
    void 최초_정화의_완벽_정화() throws Exception {
        Player player = player("새내기");
        give(player, 1);

        String perfectToken = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", SUCCESS_BODY, perfectToken)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.perfect").value(true))
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(8));

        // 다음 페이즈를 손상을 입고 마치면 보너스가 없다.
        String damagedToken = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":40,
                 "bonusTiles":{"jeongseong":0}}
                """, damagedToken)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.perfect").value(false))
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(5));

        assertThat(jeongseongOf(player)).isEqualTo(13);
    }

    @Test
    @DisplayName("쉬움 · 어려움의 클리어 정성은 2 · 8 이고 완벽이면 3 · 12 다")
    void 난이도별_클리어_정성() throws Exception {
        Player player = player("장인");
        giveCompleted(player, 1);
        giveCompleted(player, 2);

        clearPhase(player, 1, Difficulty.HARD)
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(12));

        String token = startPurification(player, 2, Difficulty.HARD);
        clock.advance(Duration.ofMinutes(1));
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":40,
                 "bonusTiles":{"jeongseong":0}}
                """, token)
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(8));

        get(player, "/api/difficulties")
                .andExpect(jsonPath("$.data.difficulties[0].clearJeongseong").value(2))
                .andExpect(jsonPath("$.data.difficulties[1].clearJeongseong").value(5))
                .andExpect(jsonPath("$.data.difficulties[2].clearJeongseong").value(8))
                .andExpect(jsonPath("$.data.difficulties[2].tapBudget").value(25))
                .andExpect(jsonPath("$.data.difficulties[2].scoutLimit").value(5))
                .andExpect(jsonPath("$.data.difficulties[0].rewardMultiplier").doesNotExist());
    }

    @Test
    @DisplayName("보너스 타일은 배율 없이 캐낸 만큼 정성만 준다")
    void 보너스_타일은_정성만_준다() throws Exception {
        Player player = player("곡괭이");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        // 손상이 있는 보통 성공 5 에 정성 타일 2개(×1) → 7
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":40,
                 "bonusTiles":{"jeongseong":2}}
                """, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(7))
                .andExpect(jsonPath("$.data.rewards.eraCrystal").doesNotExist());

        assertThat(jeongseongOf(player)).isEqualTo(7);
    }

    @Test
    @DisplayName("완벽 정화에 보너스 타일을 모두 캐내도 정성만 받는다")
    void 완벽_정화의_보너스_타일도_정성만_준다() throws Exception {
        Player player = player("장인");
        giveCompleted(player, 1);
        String token = startPurification(player, 1, Difficulty.NORMAL);
        clock.advance(Duration.ofMinutes(1));

        // 완벽 보통 8 에 정성 타일 2개(×1) → 10. 타일에는 완벽 비율을 곱하지 않는다
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":0,
                 "bonusTiles":{"jeongseong":2}}
                """, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.perfect").value(true))
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(10))
                .andExpect(jsonPath("$.data.rewards.eraCrystal").doesNotExist());

        assertThat(jeongseongOf(player)).isEqualTo(10);
    }

    @Test
    @DisplayName("결과 보고에 eraCrystal 을 보내도 무시한다 — 거절하지 않고 정성만 준다")
    void 결정_타일_보고는_무시한다() throws Exception {
        Player player = player("곡괭이");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":0,
                 "bonusTiles":{"jeongseong":0,"eraCrystal":1}}
                """, token)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.rewards.jeongseong").value(8))
                .andExpect(jsonPath("$.data.rewards.eraCrystal").doesNotExist());

        assertThat(jeongseongOf(player)).isEqualTo(8);
    }

    @Test
    @DisplayName("정성 타일을 보드에 묻힌 수보다 많이 캐냈다고 보고하면 거절한다")
    void 보너스_타일_초과() throws Exception {
        Player player = player("욕심꾼");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        // 보통 보드의 정성 타일은 2개다.
        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":0,
                 "bonusTiles":{"jeongseong":3}}
                """, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("P003"));
    }

    @Test
    @DisplayName("보너스 타일 수를 int 끝값으로 보내도 거절한다")
    void 보너스_타일_넘침() throws Exception {
        Player player = player("넘침");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        post(player, "/api/purifications/{token}/result", """
                {"result":"SUCCESS","tapsUsed":10,"scoutsUsed":1,"damage":0,
                 "bonusTiles":{"jeongseong":2147483647}}
                """, token)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("P003"));
    }

    @Test
    @DisplayName("같은 사용자의 정화 시작이 동시에 몰려도 보고할 수 있는 세션은 마지막 하나뿐이다")
    void 동시_시작() throws Exception {
        Player player = player("연타왕");
        give(player, 1);

        ExecutorService pool = Executors.newFixedThreadPool(4);
        try {
            for (int round = 0; round < 10; round++) {
                List<Future<Integer>> starts = new ArrayList<>();
                for (int i = 0; i < 4; i++) {
                    starts.add(pool.submit(() -> post(player, "/api/purifications", "{\"relicId\":1}")
                            .andReturn().getResponse().getStatus()));
                }
                for (Future<Integer> start : starts) {
                    assertThat(start.get(10, TimeUnit.SECONDS)).as("%d 번째 판의 응답", round).isEqualTo(201);
                }
                assertThat(playSessionRepository.findAllByUserIdAndStatus(player.id(), SessionStatus.ISSUED))
                        .as("%d 번째 판 뒤 보고할 수 있는 세션", round)
                        .hasSize(1);
            }
        } finally {
            pool.shutdownNow();
        }
    }

    @Test
    @DisplayName("정화 시작과 결과 보고는 모두 사용자 행을 먼저 잠근다 — 잠금 순서가 같아 서로 엇갈려 교착되지 않는다")
    void 시작과_보고는_사용자_행을_먼저_잠근다() throws Exception {
        Player player = player("줄서기");
        give(player, 1);
        String token = startPurification(player, 1, null);
        clock.advance(Duration.ofMinutes(1));

        assertWaitsForUserLock(player,
                () -> post(player, "/api/purifications/{token}/result", SUCCESS_BODY, token)
                        .andReturn().getResponse().getStatus(),
                200);
        assertWaitsForUserLock(player,
                () -> post(player, "/api/purifications", "{\"relicId\":1}")
                        .andReturn().getResponse().getStatus(),
                201);
    }

    /**
     * 다른 트랜잭션이 사용자 행을 잡고 있는 동안 {@code request} 가 끝나지 않고 기다렸다가, 잠금이 풀린 뒤에야
     * {@code expectedStatus} 로 끝나는지 본다.
     */
    private void assertWaitsForUserLock(Player player, Callable<Integer> request, int expectedStatus)
            throws Exception {
        CountDownLatch locked = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        ExecutorService pool = Executors.newFixedThreadPool(2);
        try {
            Future<?> holder = pool.submit(() -> transactionTemplate.executeWithoutResult(status -> {
                userRepository.lockAllByIds(List.of(player.id()));
                locked.countDown();
                try {
                    release.await(10, TimeUnit.SECONDS);
                } catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }));
            assertThat(locked.await(10, TimeUnit.SECONDS)).isTrue();

            Future<Integer> waiting = pool.submit(request);
            assertThatThrownBy(() -> waiting.get(600, TimeUnit.MILLISECONDS)).isInstanceOf(TimeoutException.class);

            release.countDown();
            holder.get(10, TimeUnit.SECONDS);
            assertThat(waiting.get(10, TimeUnit.SECONDS)).isEqualTo(expectedStatus);
        } finally {
            release.countDown();
            pool.shutdownNow();
        }
    }
}
