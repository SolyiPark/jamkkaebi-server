package com.example.jamkkaebi.coreloop;

import com.example.jamkkaebi.relic.domain.RelicMaster;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.test.context.TestPropertySource;

import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 1일 구매 상한을 설정으로 다시 걸었을 때 — 기본값은 상한 없음(0)이라 이 클래스만 상한을 1로 둔다.
 *
 * <p>설정이 달라 스프링 컨텍스트를 따로 띄운다. 같은 메모리 DB 를 쓰면 이 컨텍스트가 뜨면서 스키마를 지우고 다시 만들어
 * 다른 테스트 컨텍스트의 DB 를 건드리므로, DB 이름을 따로 준다.
 */
@TestPropertySource(properties = {
        "app.box.purchase-daily-limit=1",
        "spring.datasource.url=jdbc:h2:mem:jamkkaebi-purchase-limit;MODE=MySQL;DB_CLOSE_DELAY=-1"
})
class BoxPurchaseLimitTest extends CoreLoopApiTestSupport {

    @Test
    @DisplayName("하루 구매 상한(1번)을 걸면 거기에 닿은 뒤로는 정성이 남아 있어도 더 살 수 없다")
    void 구매_상한() throws Exception {
        Player player = player("큰손");
        // 아홉 종을 이미 가지고 있으면 뽑는 족족 중복이라 작업대가 차지 않는다.
        for (RelicMaster master : catalog.allRelics()) {
            giveCompleted(player, master.getId());
        }
        grantJeongseong(player, 1000);

        post(player, "/api/box/open", """
                {"source":"PURCHASE","requestId":"3f1c9a52-6a1e-4c1b-9d0e-2b7f0c8a4e00"}""")
                .andExpect(status().isOk());

        post(player, "/api/box/open", """
                {"source":"PURCHASE","requestId":"3f1c9a52-6a1e-4c1b-9d0e-2b7f0c8a4e99"}""")
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("B004"));

        get(player, "/api/box")
                .andExpect(jsonPath("$.data.purchase.todayCount").value(1))
                .andExpect(jsonPath("$.data.purchase.dailyLimit").value(1));
    }
}
