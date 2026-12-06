package com.example.jamkkaebi.coreloop;

import com.example.jamkkaebi.exhibition.service.ExhibitionViewProvider;
import com.example.jamkkaebi.friend.domain.Friendship;
import com.example.jamkkaebi.friend.repository.ExhibitionSnapshotRepository;
import com.example.jamkkaebi.friend.repository.FriendshipRepository;
import com.example.jamkkaebi.friend.service.ExhibitionSnapshotService;
import com.example.jamkkaebi.friend.spi.ExhibitionView;
import com.example.jamkkaebi.relic.domain.Difficulty;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.user.domain.UserActivityRecordedEvent;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.request.MockMvcRequestBuilders;

import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.TransactionDefinition;
import org.springframework.transaction.support.TransactionTemplate;

import java.time.Duration;
import java.time.LocalDateTime;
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
import static org.hamcrest.Matchers.startsWith;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 내 전시관 — 조회, 배치 저장, 도깨비 숨기기, 그리고 친구에게 보이는 모습.
 *
 * <p>도깨비 번호는 시대 순서대로 1~3 삼국, 4~6 고려, 7~9 조선이다.
 */
class ExhibitionTest extends CoreLoopApiTestSupport {

    private static final int INCENSE_BURNER = 2;  // 금동대향로 — 삼국
    private static final int FROG_FIGURINE = 3;   // 개구리 모양 토우 — 삼국
    private static final int MAPAE = 8;           // 마패 — 조선

    @Autowired
    private FriendshipRepository friendshipRepository;
    @Autowired
    private ExhibitionSnapshotService snapshotService;
    @Autowired
    private ExhibitionSnapshotRepository snapshotRepository;
    @Autowired
    private ExhibitionViewProvider viewProvider;
    @Autowired
    private PlatformTransactionManager transactionManager;

    @AfterEach
    void clearFriendships() {
        friendshipRepository.deleteAll();
    }

    @Test
    @DisplayName("아무것도 없는 사용자의 전시관은 그리드만 있고 비어 있다")
    void 빈_전시관() throws Exception {
        Player player = player("신입");

        get(player, "/api/exhibition")
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.code").value("OK"))
                .andExpect(jsonPath("$.data.grid.width").value(7))
                .andExpect(jsonPath("$.data.grid.height").value(7))
                .andExpect(jsonPath("$.data.spirits").isEmpty())
                .andExpect(jsonPath("$.data.buildings").isEmpty())
                .andExpect(jsonPath("$.data.today").value("2026-09-12"));
    }

    @Test
    @DisplayName("오늘 날짜(today)는 게임 시계를 따라 KST 자정에 바뀐다")
    void 오늘_날짜() throws Exception {
        Player player = player("신입");

        clock.set(LocalDateTime.of(2026, 9, 12, 23, 59));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.today").value("2026-09-12"));

        clock.advance(Duration.ofMinutes(1));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.today").value("2026-09-13"));
    }

    @Test
    @DisplayName("서버 시각(now)과 내 닉네임을 함께 내린다 — 도깨비가 탭 인사에서 시간대를 말하고 나를 부르는 데 쓴다")
    void 서버_시각과_닉네임() throws Exception {
        Player player = player("신입");

        clock.set(LocalDateTime.of(2026, 9, 12, 21, 30));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.now").value(org.hamcrest.Matchers.startsWith("2026-09-12T21:30")))
                .andExpect(jsonPath("$.data.nickname").value("신입"));
    }

    @Test
    @DisplayName("내 전시관을 연 날을 남기고 최근 30일 방문한 날들을 가까운 날부터 내린다 — 같은 날은 하루, 30일 밖은 뺀다")
    void 내_방문_기록() throws Exception {
        Player player = player("신입");

        // 처음 연 날에도 오늘 하나가 들어 있다
        clock.set(LocalDateTime.of(2026, 9, 1, 10, 0));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.recentVisitDates.length()").value(1))
                .andExpect(jsonPath("$.data.recentVisitDates[0]").value("2026-09-01"));

        clock.set(LocalDateTime.of(2026, 9, 5, 9, 0));
        get(player, "/api/exhibition");

        // 같은 날 여러 번 열어도 하루
        clock.set(LocalDateTime.of(2026, 9, 12, 8, 0));
        get(player, "/api/exhibition");
        clock.set(LocalDateTime.of(2026, 9, 12, 21, 30));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.recentVisitDates.length()").value(3))
                .andExpect(jsonPath("$.data.recentVisitDates[0]").value("2026-09-12"))
                .andExpect(jsonPath("$.data.recentVisitDates[1]").value("2026-09-05"))
                .andExpect(jsonPath("$.data.recentVisitDates[2]").value("2026-09-01"));

        // 오늘 포함 30일이 지난 날(9월 1일·5일)은 빠진다: 10월 5일 기준 창은 9월 6일부터
        clock.set(LocalDateTime.of(2026, 10, 5, 12, 0));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.recentVisitDates.length()").value(2))
                .andExpect(jsonPath("$.data.recentVisitDates[0]").value("2026-10-05"))
                .andExpect(jsonPath("$.data.recentVisitDates[1]").value("2026-09-12"));
    }

    @Test
    @DisplayName("오염 관리까지 마친 도깨비와 받은 건물만 담기고, 배치 전에는 좌표 키가 없다")
    void 조회() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, MAPAE);
        give(player, FROG_FIGURINE); // 작업 중 — 전시관 대상이 아니다
        int buildingId = giveBuilding(player, Era.GORYEO);

        get(player, "/api/exhibition")
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits.length()").value(2))
                .andExpect(jsonPath("$.data.spirits[0].relicId").value(INCENSE_BURNER))
                .andExpect(jsonPath("$.data.spirits[0].era").value("THREE_KINGDOMS"))
                .andExpect(jsonPath("$.data.spirits[0].revealLevel").value("NAMED"))
                .andExpect(jsonPath("$.data.spirits[0].poeticAlias").value("백제, 향이 스민 산맥"))
                .andExpect(jsonPath("$.data.spirits[0].realName").value("금동대향로"))
                .andExpect(jsonPath("$.data.spirits[0].spiritName").value("향산이"))
                .andExpect(jsonPath("$.data.spirits[0].awakeningStage").doesNotExist())
                .andExpect(jsonPath("$.data.spirits[0].clarity").value("CLEAR"))
                .andExpect(jsonPath("$.data.spirits[0].lastPurifiedAt").value(startsWith("2026-09-12T10:00")))
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(false))
                .andExpect(jsonPath("$.data.spirits[0].hidden").value(false))
                .andExpect(jsonPath("$.data.spirits[0].position").doesNotExist())
                .andExpect(jsonPath("$.data.spirits[1].relicId").value(MAPAE))
                .andExpect(jsonPath("$.data.buildings.length()").value(1))
                .andExpect(jsonPath("$.data.buildings[0].buildingId").value(buildingId))
                .andExpect(jsonPath("$.data.buildings[0].era").value("GORYEO"))
                .andExpect(jsonPath("$.data.buildings[0].level").value(1))
                .andExpect(jsonPath("$.data.buildings[0].displayed").value(false))
                .andExpect(jsonPath("$.data.buildings[0].position").doesNotExist());
    }

    @Test
    @DisplayName("지어 준 이름과 방치로 달라진 선명도가 그대로 실리고, 각성 단계는 없다")
    void 이름_선명도() throws Exception {
        Player player = player("학예사");
        UserRelic relic = giveCompleted(player, INCENSE_BURNER);
        patch(player, "/api/relics/{id}/spirit-name", "{\"name\":\"향로지기\"}", INCENSE_BURNER)
                .andExpect(status().isOk());

        clock.advance(Duration.ofDays(8));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].spiritName").value("향로지기"))
                .andExpect(jsonPath("$.data.spirits[0].spiritDefaultName").value("향산이"))
                .andExpect(jsonPath("$.data.spirits[0].awakeningStage").doesNotExist())
                .andExpect(jsonPath("$.data.spirits[0].clarity").value("FADED"));

        clock.advance(Duration.ofDays(7));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.today").value("2026-09-27"))
                .andExpect(jsonPath("$.data.spirits[0].clarity").value("RESEALED"))
                // 재봉인돼도 공개 단계는 내려가지 않는다 — 실루엣 연출은 클라이언트가 clarity 로 한다.
                .andExpect(jsonPath("$.data.spirits[0].revealLevel").value("NAMED"));
    }

    @Test
    @DisplayName("마지막 정화 시각은 시간이 지나도 그대로이고, 관리 플레이에 성공할 때마다 바뀐다")
    void 마지막_정화_시각() throws Exception {
        Player player = player("돌보미");
        giveCompleted(player, INCENSE_BURNER);

        // 재봉인 — 보통 한 판이면 흐려짐까지 오르고, 마지막 정화 시각은 그 판의 시각이 된다.
        clock.advance(Duration.ofDays(15));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].lastPurifiedAt").value(startsWith("2026-09-12T10:00")));
        clearPhase(player, INCENSE_BURNER, Difficulty.NORMAL).andExpect(status().isOk());
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].clarity").value("FADED"))
                .andExpect(jsonPath("$.data.spirits[0].lastPurifiedAt").value(startsWith("2026-09-27T10:01")));

        clearPhase(player, INCENSE_BURNER, Difficulty.NORMAL).andExpect(status().isOk());
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].clarity").value("CLEAR"))
                .andExpect(jsonPath("$.data.spirits[0].lastPurifiedAt").value(startsWith("2026-09-27T10:02")));
    }

    @Test
    @DisplayName("배치를 저장하면 좌표가 실리고, 다시 조회해도 같다")
    void 배치_저장() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        int buildingId = giveBuilding(player, Era.GORYEO);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 3, 5),
                item("BUILDING", buildingId, 5, 4)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.code").value("EXHIBITION_SAVED"))
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(true))
                .andExpect(jsonPath("$.data.spirits[0].position.x").value(3))
                .andExpect(jsonPath("$.data.spirits[0].position.y").value(5))
                .andExpect(jsonPath("$.data.buildings[0].displayed").value(true))
                .andExpect(jsonPath("$.data.buildings[0].position.x").value(5))
                .andExpect(jsonPath("$.data.buildings[0].position.y").value(4));

        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].position.x").value(3))
                .andExpect(jsonPath("$.data.spirits[0].position.y").value(5))
                .andExpect(jsonPath("$.data.buildings[0].position.x").value(5))
                .andExpect(jsonPath("$.data.buildings[0].position.y").value(4));

        // 작업대의 상세도 배치 여부를 같이 보여 준다.
        get(player, "/api/relics/{id}", INCENSE_BURNER)
                .andExpect(jsonPath("$.data.displayed").value(true));
        get(player, "/api/buildings/{id}", buildingId)
                .andExpect(jsonPath("$.data.displayed").value(true));
    }

    @Test
    @DisplayName("그리드의 끝 칸까지 둘 수 있다")
    void 그리드_경계() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, MAPAE);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 0, 0),
                item("SPIRIT", MAPAE, 6, 6)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits[1].position.x").value(6))
                .andExpect(jsonPath("$.data.spirits[1].position.y").value(6));
    }

    @Test
    @DisplayName("같은 본문을 다시 보내도 결과가 같다")
    void 배치_저장_멱등() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        String body = layout(item("SPIRIT", INCENSE_BURNER, 3, 5));

        put(player, "/api/exhibition/layout", body).andExpect(status().isOk());
        put(player, "/api/exhibition/layout", body)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits.length()").value(1))
                .andExpect(jsonPath("$.data.spirits[0].position.x").value(3))
                .andExpect(jsonPath("$.data.spirits[0].position.y").value(5));
    }

    @Test
    @DisplayName("목록에 없는 항목은 전시관에서 내려가고, 위치만 바꾸면 옮겨진다")
    void 전체_교체() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, MAPAE);
        int buildingId = giveBuilding(player, Era.JOSEON);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 1, 1),
                item("SPIRIT", MAPAE, 2, 2),
                item("BUILDING", buildingId, 3, 3)))
                .andExpect(status().isOk());

        // 마패만 남기고 위치를 옮긴다 — 대향로와 건물은 내려간다.
        put(player, "/api/exhibition/layout", layout(item("SPIRIT", MAPAE, 4, 5)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits[0].relicId").value(INCENSE_BURNER))
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(false))
                .andExpect(jsonPath("$.data.spirits[0].position").doesNotExist())
                .andExpect(jsonPath("$.data.spirits[1].displayed").value(true))
                .andExpect(jsonPath("$.data.spirits[1].position.x").value(4))
                .andExpect(jsonPath("$.data.spirits[1].position.y").value(5))
                .andExpect(jsonPath("$.data.buildings[0].displayed").value(false))
                .andExpect(jsonPath("$.data.buildings[0].position").doesNotExist());

        // 빈 배열은 전부 내리겠다는 뜻이다.
        put(player, "/api/exhibition/layout", layout())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits[1].displayed").value(false));
        assertThat(userRelicRepository.findAllByUserId(player.id()))
                .noneMatch(UserRelic::isDisplayed);
        assertThat(userBuildingRepository.findAllByUserId(player.id()))
                .noneMatch(UserBuilding::isDisplayed);
    }

    @Test
    @DisplayName("둘 수 없는 항목이 하나라도 있으면 E001 이고 아무것도 바뀌지 않는다")
    void 둘_수_없는_항목() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        give(player, FROG_FIGURINE);           // 작업 중
        int unownedBuilding = catalog.buildingOf(Era.JOSEON).orElseThrow().getId();

        // 둘 수 있는 대향로가 앞에 있어도 함께 거절된다.
        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 1, 1),
                item("SPIRIT", FROG_FIGURINE, 2, 2),
                item("SPIRIT", MAPAE, 3, 3),
                item("BUILDING", unownedBuilding, 4, 4)))
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("E001"))
                .andExpect(jsonPath("$.errors.length()").value(3))
                .andExpect(jsonPath("$.errors[0].field").value("items[1]"))
                .andExpect(jsonPath("$.errors[1].field").value("items[2]"))
                .andExpect(jsonPath("$.errors[2].field").value("items[3]"));

        assertThat(userRelicRepository.findByUserIdAndRelicId(player.id(), INCENSE_BURNER)
                .orElseThrow().isDisplayed()).isFalse();
    }

    @Test
    @DisplayName("남의 건물과 도깨비도 내 전시관에는 둘 수 없다")
    void 남의_것() throws Exception {
        Player player = player("학예사");
        Player other = player("이웃");
        giveCompleted(other, INCENSE_BURNER);
        int othersBuilding = giveBuilding(other, Era.GORYEO);

        put(player, "/api/exhibition/layout", layout(item("SPIRIT", INCENSE_BURNER, 1, 1)))
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("E001"));
        put(player, "/api/exhibition/layout", layout(item("BUILDING", othersBuilding, 1, 1)))
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("E001"));

        assertThat(userRelicRepository.findByUserIdAndRelicId(other.id(), INCENSE_BURNER)
                .orElseThrow().isDisplayed()).isFalse();
    }

    @Test
    @DisplayName("좌표가 그리드 밖이면 항목별 사유와 함께 C001 이다")
    void 좌표_범위() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, MAPAE);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 7, 5),
                item("SPIRIT", MAPAE, 5, -1)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors.length()").value(2))
                .andExpect(jsonPath("$.errors[0].field").value("items[0].x"))
                .andExpect(jsonPath("$.errors[0].reason").value("0 이상 7 미만이어야 합니다."))
                .andExpect(jsonPath("$.errors[1].field").value("items[1].y"));

        assertThat(userRelicRepository.findAllByUserId(player.id())).noneMatch(UserRelic::isDisplayed);
    }

    @Test
    @DisplayName("같은 항목이 두 번 들어 있으면 C001 이다")
    void 중복_항목() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 1, 1),
                item("SPIRIT", INCENSE_BURNER, 2, 2)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors[0].field").value("items[1]"));
    }

    @Test
    @DisplayName("건물을 뒤집어 저장하면 내 전시관과 친구 전시관에 뒤집힌 방향으로 실린다")
    void 건물_뒤집어_배치() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        int buildingId = giveBuilding(owner, Era.GORYEO);

        put(owner, "/api/exhibition/layout", layout(flippedBuilding(buildingId, 5, 4, true)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildings[0].position.x").value(5))
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(true));
        get(owner, "/api/exhibition")
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(true));
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(true));

        // 같은 자리에서 방향만 되돌려도 저장된다.
        put(owner, "/api/exhibition/layout", layout(flippedBuilding(buildingId, 5, 4, false)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(false));
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(false));
    }

    @Test
    @DisplayName("방향을 보내지 않으면 뒤집지 않은 것으로 저장한다 (값이 생기기 전의 클라이언트)")
    void 방향을_보내지_않으면_기본_방향() throws Exception {
        Player player = player("학예사");
        int buildingId = giveBuilding(player, Era.GORYEO);
        put(player, "/api/exhibition/layout", layout(flippedBuilding(buildingId, 5, 4, true)))
                .andExpect(status().isOk());

        // 옛 클라이언트가 방향 없이 전체 배치를 다시 보내면 기본 방향으로 돌아간다.
        put(player, "/api/exhibition/layout", layout(item("BUILDING", buildingId, 5, 4)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildings[0].displayed").value(true))
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(false));
    }

    @Test
    @DisplayName("전시관에서 내린 건물은 방향이 기본으로 돌아가고, 도깨비에 보낸 방향은 쓰지 않는다")
    void 내린_건물은_기본_방향() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        int buildingId = giveBuilding(player, Era.GORYEO);
        put(player, "/api/exhibition/layout", layout(flippedBuilding(buildingId, 5, 4, true)))
                .andExpect(status().isOk());

        put(player, "/api/exhibition/layout", layout(
                "{\"type\":\"SPIRIT\",\"id\":%d,\"x\":1,\"y\":1,\"flipped\":true}".formatted(INCENSE_BURNER)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(true))
                .andExpect(jsonPath("$.data.spirits[0].flipped").doesNotExist())
                .andExpect(jsonPath("$.data.buildings[0].displayed").value(false))
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(false));

        UserBuilding saved = userBuildingRepository.findByUserIdAndBuildingId(player.id(), buildingId).orElseThrow();
        assertThat(saved.isFlipped()).isFalse();
    }

    @Test
    @DisplayName("방향이 생기기 전에 남긴 스냅샷도 읽히고 건물은 기본 방향으로 보인다")
    void 방향_없는_옛_스냅샷() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        int buildingId = giveBuilding(owner, Era.GORYEO);
        put(owner, "/api/exhibition/layout", layout(flippedBuilding(buildingId, 5, 4, true)))
                .andExpect(status().isOk());

        // 저장된 스냅샷에서 방향 값을 지워 옛 형식으로 만든다.
        transactionTemplate.executeWithoutResult(status -> {
            var snapshot = snapshotRepository.findById(owner.id()).orElseThrow();
            String payload = snapshot.getPayload();
            assertThat(payload).contains("\"flipped\":true");
            snapshot.overwrite(payload.replace(",\"flipped\":true", ""), snapshot.getCapturedAt());
        });

        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildings[0].buildingId").value(buildingId))
                .andExpect(jsonPath("$.data.buildings[0].flipped").value(false));
    }

    @Test
    @DisplayName("건물은 2×2 칸이라 왼쪽 위 칸이 그리드 끝에 붙으면 C001 이다")
    void 건물은_두_칸을_차지해_그리드_안에_들어와야_한다() throws Exception {
        Player player = player("학예사");
        int buildingId = giveBuilding(player, Era.GORYEO);

        // 7×7 그리드에서 건물의 왼쪽 위 칸은 0~5 (x+1, y+1 도 그리드 안이어야 한다)
        put(player, "/api/exhibition/layout", layout(item("BUILDING", buildingId, 6, 5)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors[0].field").value("items[0].x"))
                .andExpect(jsonPath("$.errors[0].reason").value("0 이상 6 미만이어야 합니다."));
        put(player, "/api/exhibition/layout", layout(item("BUILDING", buildingId, 5, 6)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("items[0].y"));
        put(player, "/api/exhibition/layout", layout(item("BUILDING", buildingId, 5, 5)))
                .andExpect(status().isOk());
    }

    @Test
    @DisplayName("칸이 겹치는 항목이 있으면 C001 이고 아무것도 바뀌지 않는다")
    void 칸이_겹치면_거부() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, MAPAE);
        int buildingId = giveBuilding(player, Era.GORYEO);

        // 건물(2,2)은 (2,2) (3,2) (2,3) (3,3) 을 차지한다 — 도깨비가 그 칸 안에 있으면 겹친다
        put(player, "/api/exhibition/layout", layout(
                item("BUILDING", buildingId, 2, 2),
                item("SPIRIT", INCENSE_BURNER, 3, 3)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors.length()").value(1))
                .andExpect(jsonPath("$.errors[0].field").value("items[1]"))
                .andExpect(jsonPath("$.errors[0].reason").value("items[0] 와 칸이 겹칩니다."));
        // 도깨비끼리도 같은 칸이면 겹친다
        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 1, 1),
                item("SPIRIT", MAPAE, 1, 1)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("items[1]"));

        assertThat(userRelicRepository.findAllByUserId(player.id())).noneMatch(UserRelic::isDisplayed);

        // 맞닿기만 하면(칸이 겹치지 않으면) 둘 수 있다: 건물 (2,2)~(3,3), 도깨비 (4,3), (1,2)
        put(player, "/api/exhibition/layout", layout(
                item("BUILDING", buildingId, 2, 2),
                item("SPIRIT", INCENSE_BURNER, 4, 3),
                item("SPIRIT", MAPAE, 1, 2)))
                .andExpect(status().isOk());
    }

    @Test
    @DisplayName("같은 번호라도 도깨비와 건물은 다른 항목이다")
    void 번호가_같은_도깨비와_건물() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, 1);
        int buildingId = giveBuilding(player, Era.THREE_KINGDOMS);
        assertThat(buildingId).isEqualTo(1);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", 1, 1, 1),
                item("BUILDING", buildingId, 2, 2)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(true))
                .andExpect(jsonPath("$.data.buildings[0].displayed").value(true));
    }

    @Test
    @DisplayName("필드가 빠지거나 값이 틀리면 C001 이다")
    void 입력_검증() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);

        // 좌표가 빠지면 0 이 되어 한 칸에 쌓이지 않고 거절된다.
        put(player, "/api/exhibition/layout", "{\"items\":[{\"type\":\"SPIRIT\",\"id\":2,\"y\":3}]}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors[0].field").value("items[0].x"));
        put(player, "/api/exhibition/layout", "{\"items\":[{\"id\":2,\"x\":1,\"y\":3}]}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("items[0].type"));
        put(player, "/api/exhibition/layout", "{}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("items"));
        put(player, "/api/exhibition/layout", "{\"items\":[{\"type\":\"CASTLE\",\"id\":2,\"x\":1,\"y\":3}]}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"));
    }

    @Test
    @DisplayName("도깨비를 숨기면 목록에는 남고 좌표는 그대로이며, 다시 보이면 돌아온다")
    void 숨기기() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        put(player, "/api/exhibition/layout", layout(item("SPIRIT", INCENSE_BURNER, 3, 5)))
                .andExpect(status().isOk());

        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", INCENSE_BURNER)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.code").value("SPIRIT_VISIBILITY_UPDATED"))
                .andExpect(jsonPath("$.data.relicId").value(INCENSE_BURNER))
                .andExpect(jsonPath("$.data.hidden").value(true));

        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].hidden").value(true))
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(true))
                .andExpect(jsonPath("$.data.spirits[0].position.x").value(3))
                .andExpect(jsonPath("$.data.spirits[0].position.y").value(5));
        get(player, "/api/relics/{id}", INCENSE_BURNER)
                .andExpect(jsonPath("$.data.hidden").value(true));

        // 같은 값으로 다시 보내도 200 이다.
        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", INCENSE_BURNER)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.hidden").value(true));

        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":false}", INCENSE_BURNER)
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.hidden").value(false));
        get(player, "/api/exhibition")
                .andExpect(jsonPath("$.data.spirits[0].hidden").value(false))
                .andExpect(jsonPath("$.data.spirits[0].position.x").value(3));
    }

    @Test
    @DisplayName("배치를 저장해도 숨김은 바뀌지 않는다")
    void 배치는_숨김을_바꾸지_않는다() throws Exception {
        Player player = player("학예사");
        giveCompleted(player, INCENSE_BURNER);
        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", INCENSE_BURNER)
                .andExpect(status().isOk());

        put(player, "/api/exhibition/layout", layout(item("SPIRIT", INCENSE_BURNER, 1, 1)))
                .andExpect(jsonPath("$.data.spirits[0].hidden").value(true));
        put(player, "/api/exhibition/layout", layout())
                .andExpect(jsonPath("$.data.spirits[0].hidden").value(true))
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(false));
    }

    @Test
    @DisplayName("숨기기는 보유하지 않은 유물이면 W001, 오염 관리 전이면 W002 다")
    void 숨기기_실패() throws Exception {
        Player player = player("학예사");
        give(player, FROG_FIGURINE);

        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", MAPAE)
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("W001"));
        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", 999)
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("W001"));
        patch(player, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", FROG_FIGURINE)
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("W002"));
        // 값이 빠지면 숨김이 풀리는 사고가 나지 않게 거절한다.
        patch(player, "/api/exhibition/spirits/{id}/visibility", "{}", INCENSE_BURNER)
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors[0].field").value("hidden"));
    }

    @Test
    @DisplayName("친구에게는 배치하고 숨기지 않은 것만, 선명도 없이 보인다")
    void 친구_전시관() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        giveCompleted(owner, INCENSE_BURNER);
        giveCompleted(owner, FROG_FIGURINE);   // 배치하지 않는다
        giveCompleted(owner, MAPAE);      // 배치하고 숨긴다
        int buildingId = giveBuilding(owner, Era.GORYEO);
        patch(owner, "/api/relics/{id}/spirit-name", "{\"name\":\"향로지기\"}", INCENSE_BURNER)
                .andExpect(status().isOk());

        put(owner, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 3, 5),
                item("SPIRIT", MAPAE, 4, 4),
                item("BUILDING", buildingId, 5, 4)))
                .andExpect(status().isOk());
        patch(owner, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", MAPAE)
                .andExpect(status().isOk());

        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.grid.width").value(7))
                .andExpect(jsonPath("$.data.spirits.length()").value(1))
                .andExpect(jsonPath("$.data.spirits[0].relicId").value(INCENSE_BURNER))
                .andExpect(jsonPath("$.data.spirits[0].revealLevel").value("NAMED"))
                .andExpect(jsonPath("$.data.spirits[0].spiritName").value("향로지기"))
                .andExpect(jsonPath("$.data.spirits[0].realName").value("금동대향로"))
                .andExpect(jsonPath("$.data.spirits[0].awakeningStage").doesNotExist())
                .andExpect(jsonPath("$.data.spirits[0].position.x").value(3))
                .andExpect(jsonPath("$.data.spirits[0].position.y").value(5))
                .andExpect(jsonPath("$.data.spirits[0].clarity").doesNotExist())
                .andExpect(jsonPath("$.data.buildings.length()").value(1))
                .andExpect(jsonPath("$.data.buildings[0].buildingId").value(buildingId))
                .andExpect(jsonPath("$.data.buildings[0].position.x").value(5))
                .andExpect(jsonPath("$.data.capturedAt").exists());
    }

    @Test
    @DisplayName("같은 유물을 도깨비와 받침대로 함께 놓을 수 있고, 받침대는 뒤집은 방향과 함께 저장된다")
    void 유물_받침대_배치() throws Exception {
        Player player = player("수집가");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, FROG_FIGURINE);

        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 0, 0),
                flippedRelic(INCENSE_BURNER, 1, 0, true)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits[0].displayed").value(true))
                .andExpect(jsonPath("$.data.relics.length()").value(2))
                .andExpect(jsonPath("$.data.relics[0].relicId").value(INCENSE_BURNER))
                .andExpect(jsonPath("$.data.relics[0].realName").value("금동대향로"))
                .andExpect(jsonPath("$.data.relics[0].displayed").value(true))
                .andExpect(jsonPath("$.data.relics[0].position.x").value(1))
                .andExpect(jsonPath("$.data.relics[0].position.y").value(0))
                .andExpect(jsonPath("$.data.relics[0].flipped").value(true))
                // 놓지 않은 유물도 고를 수 있게 목록에 있다.
                .andExpect(jsonPath("$.data.relics[1].relicId").value(FROG_FIGURINE))
                .andExpect(jsonPath("$.data.relics[1].displayed").value(false))
                .andExpect(jsonPath("$.data.relics[1].position").doesNotExist());

        UserRelic saved = userRelicRepository.findByUserIdAndRelicId(player.id(), INCENSE_BURNER).orElseThrow();
        assertThat(saved.isDisplayed()).isTrue();
        assertThat(saved.isPedestalDisplayed()).isTrue();
        assertThat(saved.getPedestalPosX()).isEqualTo(1);
    }

    @Test
    @DisplayName("받침대는 최종 복원을 마친 유물만 놓을 수 있다 — 진행 중이면 E001")
    void 진행_중인_유물_받침대() throws Exception {
        Player player = player("성급함");
        give(player, INCENSE_BURNER);

        put(player, "/api/exhibition/layout", layout(item("RELIC", INCENSE_BURNER, 0, 0)))
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("E001"))
                .andExpect(jsonPath("$.errors[0].field").value("items[0]"));
    }

    @Test
    @DisplayName("받침대도 칸 겹침과 중복 검사를 받는다")
    void 받침대_겹침과_중복() throws Exception {
        Player player = player("수집가");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, FROG_FIGURINE);
        int buildingId = giveBuilding(player, Era.GORYEO);

        // 건물 2×2 (5,4)~(6,5) 안에 받침대
        put(player, "/api/exhibition/layout", layout(
                item("BUILDING", buildingId, 5, 4),
                item("RELIC", INCENSE_BURNER, 6, 5)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"))
                .andExpect(jsonPath("$.errors[0].field").value("items[1]"));
        // 도깨비와 같은 칸
        put(player, "/api/exhibition/layout", layout(
                item("SPIRIT", FROG_FIGURINE, 2, 2),
                item("RELIC", INCENSE_BURNER, 2, 2)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"));
        // 같은 유물의 받침대 두 개
        put(player, "/api/exhibition/layout", layout(
                item("RELIC", INCENSE_BURNER, 0, 0),
                item("RELIC", INCENSE_BURNER, 1, 1)))
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.errors[0].field").value("items[1]"));
    }

    @Test
    @DisplayName("전체 배치에서 빠진 받침대는 내려가고, 빈 목록이면 모두 내려간다")
    void 받침대_회수() throws Exception {
        Player player = player("수집가");
        giveCompleted(player, INCENSE_BURNER);
        giveCompleted(player, FROG_FIGURINE);
        put(player, "/api/exhibition/layout", layout(
                flippedRelic(INCENSE_BURNER, 0, 0, true),
                item("RELIC", FROG_FIGURINE, 1, 0)))
                .andExpect(status().isOk());

        put(player, "/api/exhibition/layout", layout(item("RELIC", FROG_FIGURINE, 2, 0)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.relics[0].displayed").value(false))
                .andExpect(jsonPath("$.data.relics[0].flipped").value(false))
                .andExpect(jsonPath("$.data.relics[1].position.x").value(2));

        put(player, "/api/exhibition/layout", layout())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.relics[0].displayed").value(false))
                .andExpect(jsonPath("$.data.relics[1].displayed").value(false));
        assertThat(userRelicRepository.findAllByUserId(player.id()))
                .noneMatch(UserRelic::isPedestalDisplayed);
    }

    @Test
    @DisplayName("친구 전시관에도 받침대가 실리고, 도깨비를 숨겨도 받침대는 보인다")
    void 친구_전시관_받침대() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        giveCompleted(owner, INCENSE_BURNER);
        put(owner, "/api/exhibition/layout", layout(
                item("SPIRIT", INCENSE_BURNER, 3, 5),
                flippedRelic(INCENSE_BURNER, 4, 5, true)))
                .andExpect(status().isOk());
        patch(owner, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", INCENSE_BURNER)
                .andExpect(status().isOk());

        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits").isEmpty())
                .andExpect(jsonPath("$.data.relics.length()").value(1))
                .andExpect(jsonPath("$.data.relics[0].relicId").value(INCENSE_BURNER))
                .andExpect(jsonPath("$.data.relics[0].realName").value("금동대향로"))
                .andExpect(jsonPath("$.data.relics[0].position.x").value(4))
                .andExpect(jsonPath("$.data.relics[0].flipped").value(true));
    }

    @Test
    @DisplayName("받침대가 생기기 전에 남긴 스냅샷도 읽히고 받침대는 빈 목록이다")
    void 받침대_없는_옛_스냅샷() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        giveCompleted(owner, INCENSE_BURNER);
        put(owner, "/api/exhibition/layout", layout(item("SPIRIT", INCENSE_BURNER, 3, 5)))
                .andExpect(status().isOk());

        transactionTemplate.executeWithoutResult(status -> {
            var snapshot = snapshotRepository.findById(owner.id()).orElseThrow();
            String payload = snapshot.getPayload();
            assertThat(payload).contains(",\"relics\":[]");
            snapshot.overwrite(payload.replace(",\"relics\":[]", ""), snapshot.getCapturedAt());
        });

        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.spirits.length()").value(1))
                .andExpect(jsonPath("$.data.relics").isEmpty());
    }

    @Test
    @DisplayName("방금 숨긴 도깨비는 접속 기록(1분)을 기다리지 않고 친구에게서 바로 빠진다")
    void 숨기면_친구에게서_바로_빠진다() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        giveCompleted(owner, INCENSE_BURNER);
        put(owner, "/api/exhibition/layout", layout(item("SPIRIT", INCENSE_BURNER, 3, 5)))
                .andExpect(status().isOk());
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.spirits.length()").value(1));

        // 시계를 옮기지 않았으므로 이 요청의 접속 기록은 1분 간격에 걸려 스냅샷을 찍지 않는다.
        patch(owner, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":true}", INCENSE_BURNER)
                .andExpect(status().isOk());
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.spirits").isEmpty());

        patch(owner, "/api/exhibition/spirits/{id}/visibility", "{\"hidden\":false}", INCENSE_BURNER)
                .andExpect(status().isOk());
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.spirits.length()").value(1));

        put(owner, "/api/exhibition/layout", layout())
                .andExpect(status().isOk());
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.spirits").isEmpty());
    }

    @Test
    @DisplayName("항목 자리에 null 이 들어 있으면 C001 이다")
    void null_항목() throws Exception {
        Player player = player("학예사");

        put(player, "/api/exhibition/layout", "{\"items\":[null]}")
                .andExpect(status().isBadRequest())
                .andExpect(jsonPath("$.code").value("C001"));
    }

    @Test
    @DisplayName("배치를 저장해도 같은 사용자의 건물 강화로 올라간 레벨을 옛 값으로 덮어쓰지 않는다")
    void 배치_저장이_레벨을_덮어쓰지_않는다() {
        Player player = player("학예사");
        int buildingId = giveBuilding(player, Era.GORYEO);
        TransactionTemplate otherTransaction = new TransactionTemplate(transactionManager);
        otherTransaction.setPropagationBehavior(TransactionDefinition.PROPAGATION_REQUIRES_NEW);

        transactionTemplate.executeWithoutResult(status -> {
            // 이 트랜잭션이 레벨 1 로 읽어 둔 사이에
            UserBuilding stale = userBuildingRepository.findByUserIdAndBuildingId(player.id(), buildingId)
                    .orElseThrow();
            assertThat(stale.getLevel()).isEqualTo(1);
            // 다른 트랜잭션이 레벨을 2 로 올려 커밋하고
            otherTransaction.executeWithoutResult(other -> userBuildingRepository
                    .findByUserIdAndBuildingId(player.id(), buildingId).orElseThrow().levelUp());
            // 옛 값을 쥔 쪽이 배치만 바꿔 저장한다.
            stale.placeAt(3, 4, false);
        });

        UserBuilding saved = userBuildingRepository.findByUserIdAndBuildingId(player.id(), buildingId)
                .orElseThrow();
        assertThat(saved.getLevel()).isEqualTo(2);
        assertThat(saved.isDisplayed()).isTrue();
        assertThat(saved.getPosX()).isEqualTo(3);
    }

    @Test
    @DisplayName("강화한 건물의 레벨은 배치를 저장한 뒤에도 그대로이고 친구에게도 그 레벨로 보인다")
    void 강화_후_배치() throws Exception {
        Player owner = player("주인");
        Player visitor = player("방문객");
        friendshipRepository.save(Friendship.between(owner.id(), visitor.id()));
        int buildingId = giveBuilding(owner, Era.GORYEO);
        grantJeongseong(owner, 100);
        post(owner, "/api/buildings/{id}/level-up", "{\"targetLevel\":2}", buildingId)
                .andExpect(status().isOk());

        put(owner, "/api/exhibition/layout", layout(item("BUILDING", buildingId, 5, 4)))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.buildings[0].level").value(2));
        get(visitor, "/api/friends/{code}/exhibition", owner.code())
                .andExpect(jsonPath("$.data.buildings[0].level").value(2));
    }

    @Test
    @DisplayName("스냅샷 갱신은 같은 사용자의 다른 트랜잭션이 사용자 행을 잡고 있는 동안 기다린다")
    void 스냅샷_갱신은_사용자_행_락을_기다린다() throws Exception {
        Player owner = player("주인");
        CountDownLatch locked = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        ExecutorService pool = Executors.newFixedThreadPool(2);
        try {
            // 같은 사용자의 저장(사용자 행을 첫 읽기로 잠그고 진행 중인 트랜잭션)을 흉내 낸다.
            Future<?> holder = pool.submit(() -> transactionTemplate.executeWithoutResult(status -> {
                userRepository.lockAllByIds(List.of(owner.id()));
                locked.countDown();
                try {
                    release.await(10, TimeUnit.SECONDS);
                } catch (InterruptedException interrupted) {
                    Thread.currentThread().interrupt();
                }
            }));
            assertThat(locked.await(10, TimeUnit.SECONDS)).isTrue();

            Future<?> capture = pool.submit(() -> snapshotService.captureOnActivity(
                    new UserActivityRecordedEvent(owner.id(), LocalDateTime.now(clock))));
            // 잠금이 풀리기 전에는 끝나지 않고, 스냅샷도 아직 없다.
            assertThatThrownBy(() -> capture.get(600, TimeUnit.MILLISECONDS)).isInstanceOf(TimeoutException.class);
            assertThat(snapshotService.find(owner.id())).isEmpty();

            release.countDown();
            holder.get(10, TimeUnit.SECONDS);
            capture.get(10, TimeUnit.SECONDS);
            assertThat(snapshotService.find(owner.id())).isPresent();
        } finally {
            release.countDown();
            pool.shutdownNow();
        }
    }

    @Test
    @DisplayName("같은 사용자의 저장·숨기기·접속이 동시에 몰려도 친구에게 보이는 모습은 끝내 실제 배치와 같다")
    void 동시_요청_뒤_스냅샷_일치() throws Exception {
        Player owner = player("주인");
        giveCompleted(owner, INCENSE_BURNER);
        giveCompleted(owner, MAPAE);
        int buildingId = giveBuilding(owner, Era.GORYEO);
        String layoutA = layout(item("SPIRIT", INCENSE_BURNER, 1, 1), item("BUILDING", buildingId, 5, 5));
        String layoutB = layout(item("SPIRIT", MAPAE, 6, 6), item("SPIRIT", INCENSE_BURNER, 2, 3));

        ExecutorService pool = Executors.newFixedThreadPool(4);
        try {
            for (int round = 0; round < 15; round++) {
                // 접속 기록이 1분에 한 번이라, 매 판 시계를 옮겨야 모든 판에서 접속 기록 경로가 스냅샷을 찍는다.
                clock.advance(Duration.ofMinutes(2));
                int shift = round % 5;
                List<Callable<Integer>> operations = List.of(
                        () -> put(owner, "/api/exhibition/layout", layoutA).andReturn().getResponse().getStatus(),
                        () -> put(owner, "/api/exhibition/layout", layoutB).andReturn().getResponse().getStatus(),
                        () -> patch(owner, "/api/exhibition/spirits/{id}/visibility",
                                "{\"hidden\":" + (shift % 2 == 0) + "}", INCENSE_BURNER)
                                .andReturn().getResponse().getStatus(),
                        () -> get(owner, "/api/workbench").andReturn().getResponse().getStatus());

                List<Future<Integer>> results = new ArrayList<>();
                for (Callable<Integer> operation : operations) {
                    results.add(pool.submit(operation));
                }
                for (Future<Integer> result : results) {
                    assertThat(result.get()).as("%d 번째 판의 응답", round).isEqualTo(200);
                }

                ExhibitionView expected = transactionTemplate.execute(
                        status -> viewProvider.readPublicView(owner.id()));
                ExhibitionView shown = snapshotService.find(owner.id()).orElseThrow().view();
                assertThat(shown).as("%d 번째 판 뒤의 스냅샷", round).isEqualTo(expected);
            }
        } finally {
            pool.shutdownNow();
        }
    }

    @Test
    @DisplayName("인증 없이는 전시관을 볼 수도 고칠 수도 없다")
    void 인증_필요() throws Exception {
        mockMvc.perform(MockMvcRequestBuilders.get("/api/exhibition"))
                .andExpect(status().isUnauthorized());
        mockMvc.perform(MockMvcRequestBuilders.put("/api/exhibition/layout")
                        .contentType(MediaType.APPLICATION_JSON)
                        .content(layout()))
                .andExpect(status().isUnauthorized());
    }

    /** 시대 유물 3종을 돌리지 않고 건물을 쥐여 준다. 지급 자체는 {@code CoreLoopFlowTest} 가 본다. */
    private int giveBuilding(Player player, Era era) {
        int buildingId = catalog.buildingOf(era).orElseThrow().getId();
        userBuildingRepository.save(UserBuilding.awarded(player.id(), buildingId, LocalDateTime.now(clock)));
        return buildingId;
    }

    private static String item(String type, int id, int x, int y) {
        return "{\"type\":\"%s\",\"id\":%d,\"x\":%d,\"y\":%d}".formatted(type, id, x, y);
    }

    private static String flippedBuilding(int id, int x, int y, boolean flipped) {
        return "{\"type\":\"BUILDING\",\"id\":%d,\"x\":%d,\"y\":%d,\"flipped\":%s}".formatted(id, x, y, flipped);
    }

    private static String flippedRelic(int relicId, int x, int y, boolean flipped) {
        return "{\"type\":\"RELIC\",\"id\":%d,\"x\":%d,\"y\":%d,\"flipped\":%s}".formatted(relicId, x, y, flipped);
    }

    private static String layout(String... items) {
        return "{\"items\":[" + String.join(",", items) + "]}";
    }
}
