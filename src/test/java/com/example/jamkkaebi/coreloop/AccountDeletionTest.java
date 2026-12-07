package com.example.jamkkaebi.coreloop;

import com.example.jamkkaebi.auth.domain.AuthHandoff;
import com.example.jamkkaebi.auth.repository.AuthHandoffRepository;
import com.example.jamkkaebi.auth.repository.RefreshTokenRepository;
import com.example.jamkkaebi.auth.service.AuthService;
import com.example.jamkkaebi.auth.service.HandoffService;
import com.example.jamkkaebi.auth.service.RefreshTokenService;
import com.example.jamkkaebi.common.policy.TokenHasher;
import com.example.jamkkaebi.exhibition.repository.ExhibitionVisitRepository;
import com.example.jamkkaebi.friend.domain.Block;
import com.example.jamkkaebi.friend.domain.FriendRecommendation;
import com.example.jamkkaebi.friend.domain.FriendRequest;
import com.example.jamkkaebi.friend.domain.Friendship;
import com.example.jamkkaebi.friend.repository.BlockRepository;
import com.example.jamkkaebi.friend.repository.FriendRecommendationRepository;
import com.example.jamkkaebi.friend.repository.FriendRequestRepository;
import com.example.jamkkaebi.friend.repository.FriendshipRepository;
import com.example.jamkkaebi.friend.repository.VisitLogRepository;
import com.example.jamkkaebi.friend.dto.response.RecommendationsResponse;
import com.example.jamkkaebi.friend.service.FriendRecommendationService;
import com.example.jamkkaebi.friend.service.FriendUsers;
import com.example.jamkkaebi.global.exception.BusinessException;
import com.example.jamkkaebi.global.exception.ErrorCode;
import com.example.jamkkaebi.relic.domain.Difficulty;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import com.example.jamkkaebi.user.domain.UserActivityRecordedEvent;
import com.example.jamkkaebi.user.service.AccountDeletionService;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.context.ApplicationEventPublisher;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.TransactionDefinition;
import org.springframework.transaction.support.TransactionTemplate;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.util.UUID;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.Future;
import java.util.concurrent.TimeoutException;

import static org.assertj.core.api.Assertions.assertThat;
import static java.util.concurrent.TimeUnit.MILLISECONDS;
import static java.util.concurrent.TimeUnit.SECONDS;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 회원 탈퇴 — {@code DELETE /api/users/me}.
 *
 * <p>계정에 딸린 기록은 지우고, 다른 사용자의 오늘 한도를 이루는 기록(선물, 상대가 나를 방문한 기록)은 남긴다.
 */
class AccountDeletionTest extends CoreLoopApiTestSupport {

    @Autowired
    private FriendshipRepository friendshipRepository;
    @Autowired
    private FriendRequestRepository friendRequestRepository;
    @Autowired
    private BlockRepository blockRepository;
    @Autowired
    private FriendRecommendationRepository recommendationRepository;
    @Autowired
    private VisitLogRepository visitLogRepository;
    @Autowired
    private ExhibitionVisitRepository exhibitionVisitRepository;
    @Autowired
    private RefreshTokenRepository refreshTokenRepository;
    @Autowired
    private AuthHandoffRepository authHandoffRepository;
    @Autowired
    private RefreshTokenService refreshTokenService;
    @Autowired
    private HandoffService handoffService;
    @Autowired
    private ApplicationEventPublisher eventPublisher;
    @Autowired
    private AuthService authService;
    @Autowired
    private FriendUsers friendUsers;
    @Autowired
    private PlatformTransactionManager transactionManager;
    @Autowired
    private AccountDeletionService accountDeletionService;
    @Autowired
    private FriendRecommendationService recommendationService;

    @AfterEach
    void clearOtherTables() {
        friendshipRepository.deleteAll();
        friendRequestRepository.deleteAll();
        blockRepository.deleteAll();
        recommendationRepository.deleteAll();
        visitLogRepository.deleteAll();
        exhibitionVisitRepository.deleteAll();
        refreshTokenRepository.deleteAll();
        authHandoffRepository.deleteAll();
    }

    @Test
    @DisplayName("탈퇴하면 계정과 유물·건물·정화·상자·친구 관계·차단·추천·스냅샷·내 방문 기록·로그인 토큰이 지워진다")
    void 딸린_기록_삭제() throws Exception {
        Player me = player("떠나는이");
        Player friend = player("남는이");
        Player stranger = player("낯선이");
        LocalDateTime now = LocalDateTime.now(clock);
        LocalDate today = now.toLocalDate();

        friendshipRepository.save(Friendship.between(me.id(), friend.id()));
        friendRequestRepository.save(FriendRequest.builder()
                .fromUserId(me.id()).toUserId(stranger.id())
                .requestedAt(now).expiresAt(now.plusDays(7))
                .build());
        blockRepository.save(Block.of(stranger.id(), me.id()));
        recommendationRepository.save(FriendRecommendation.of(stranger.id(), me.id(), today));
        recommendationRepository.save(FriendRecommendation.of(me.id(), stranger.id(), today));

        // 작업대·전시관
        int relicId = relicIdsOf(Era.GORYEO).get(0);
        giveCompleted(me, relicId);
        int buildingId = catalog.buildingOf(Era.GORYEO).orElseThrow().getId();
        userBuildingRepository.save(UserBuilding.awarded(me.id(), buildingId, now));
        post(me, "/api/box/open", """
                {"source":"FREE","requestId":"%s"}""".formatted(UUID.randomUUID()))
                .andExpect(status().isOk());
        startPurification(me, relicId, Difficulty.NORMAL);
        get(me, "/api/exhibition").andExpect(status().isOk());

        // 친구: 내가 친구를 방문하고, 친구가 나를 방문해 보상을 받고, 서로 선물한다
        get(me, "/api/friends/{code}/exhibition", friend.code()).andExpect(status().isOk());
        post(friend, "/api/friends/{code}/visit-reward", "", me.code()).andExpect(status().isOk());
        post(friend, "/api/friends/{code}/gift", "", me.code()).andExpect(status().isOk());
        post(me, "/api/friends/{code}/gift", "", friend.code()).andExpect(status().isOk());

        // 로그인
        refreshTokenService.save(me.id(), "refresh-" + UUID.randomUUID(), 60_000L, "test");
        handoffService.issue(me.id(), "h".repeat(43), false);

        assertThat(snapshotRepository.findById(me.id())).isPresent();
        assertThat(gachaPityRepository.findAllByUserId(me.id())).isNotEmpty();

        delete(me, "/api/users/me")
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.code").value("USER_DELETED"));

        assertThat(userRepository.findById(me.id())).isEmpty();
        assertThat(userRelicRepository.findAllByUserId(me.id())).isEmpty();
        assertThat(userBuildingRepository.findAllByUserId(me.id())).isEmpty();
        assertThat(gachaPityRepository.findAllByUserId(me.id())).isEmpty();
        assertThat(boxOpenLogRepository.findAll()).noneMatch(log -> log.getUserId().equals(me.id()));
        assertThat(playSessionRepository.findAll()).noneMatch(session -> session.getUserId().equals(me.id()));
        assertThat(exhibitionVisitRepository.findAll()).noneMatch(visit -> visit.getUserId().equals(me.id()));
        assertThat(friendshipRepository.countOf(friend.id())).isZero();
        assertThat(friendRequestRepository.findAll()).isEmpty();
        assertThat(blockRepository.findAll()).isEmpty();
        assertThat(recommendationRepository.findAll()).isEmpty();
        assertThat(snapshotRepository.findById(me.id())).isEmpty();
        assertThat(visitLogRepository.findAll()).noneMatch(visit -> visit.getVisitorId().equals(me.id()));
        assertThat(refreshTokenRepository.findAll()).noneMatch(token -> token.getUserId().equals(me.id()));
        assertThat(authHandoffRepository.findAll()).noneMatch(handoff -> handoff.getUserId().equals(me.id()));

        // 상대의 오늘 한도를 이루는 기록은 남는다
        assertThat(visitLogRepository.findAll()).anyMatch(visit ->
                visit.getVisitorId().equals(friend.id()) && visit.getHostId().equals(me.id()));
        assertThat(giftLogRepository.findAll()).hasSize(2);

        // 다른 사용자는 그대로다
        assertThat(userRepository.findById(friend.id())).isPresent();
        assertThat(snapshotRepository.findById(friend.id())).isPresent();
    }

    @Test
    @DisplayName("탈퇴한 사용자가 나를 방문하거나 선물한 기록이 사라져도, 내 오늘 선물·방문 보상 한도는 그대로다")
    void 상대의_오늘_한도_유지() throws Exception {
        Player me = player("떠나는이");
        Player friend = player("남는이");
        Player newFriend = player("새친구");
        friendshipRepository.save(Friendship.between(me.id(), friend.id()));
        friendshipRepository.save(Friendship.between(friend.id(), newFriend.id()));

        post(friend, "/api/friends/{code}/visit-reward", "", me.code())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.jeongseongGained").value(3));
        post(friend, "/api/friends/{code}/gift", "", me.code())
                .andExpect(status().isOk());

        delete(me, "/api/users/me").andExpect(status().isOk());

        post(friend, "/api/friends/{code}/gift", "", newFriend.code())
                .andExpect(status().isConflict())
                .andExpect(jsonPath("$.code").value("F009"));
        post(friend, "/api/friends/{code}/visit-reward", "", newFriend.code())
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.data.jeongseongGained").value(0));
    }

    @Test
    @DisplayName("응답을 못 받고 다시 보낸 탈퇴도 성공이고, 이후 같은 토큰의 요청은 사용자를 찾지 못한다")
    void 다시_보낸_탈퇴() throws Exception {
        Player me = player("두번누름");

        delete(me, "/api/users/me").andExpect(status().isOk());
        delete(me, "/api/users/me")
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.code").value("USER_DELETED"));

        get(me, "/api/users/me")
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("U001"));

        // 탈퇴 직전에 끝난 요청의 접속 기록이 늦게 와도 스냅샷을 되살리지 않는다
        eventPublisher.publishEvent(new UserActivityRecordedEvent(me.id(), LocalDateTime.now(clock)));
        assertThat(snapshotRepository.findById(me.id())).isEmpty();
    }

    @Test
    @DisplayName("친구 기능이 잠글 때 탈퇴한 상대는 빠진 것으로 드러나고, 본인이 탈퇴했으면 사용자 없음이다")
    void 친구_잠금은_탈퇴를_확인한다() throws Exception {
        Player me = player("남는이");
        Player gone = player("떠나는이");
        delete(gone, "/api/users/me").andExpect(status().isOk());

        TransactionTemplate readCommitted = new TransactionTemplate(transactionManager);
        readCommitted.setIsolationLevel(TransactionDefinition.ISOLATION_READ_COMMITTED);

        Boolean partnerPresent = readCommitted.execute(status -> friendUsers.lock(me.id(), gone.id()));
        Boolean mePresent = readCommitted.execute(status -> friendUsers.lock(me.id()));
        assertThat(partnerPresent).isFalse();
        assertThat(mePresent).isTrue();
        assertThatThrownBy(() -> readCommitted.executeWithoutResult(status -> friendUsers.lock(gone.id(), me.id())))
                .isInstanceOfSatisfying(BusinessException.class,
                        exception -> assertThat(exception.getErrorCode()).isEqualTo(ErrorCode.USER_NOT_FOUND));
    }

    @Test
    @DisplayName("탈퇴가 끝난 뒤 늦게 온 로그인 처리도 지워진 사용자에게 인계 코드·Refresh Token 을 다시 만들지 않는다")
    void 인증_기록을_다시_만들지_않는다() throws Exception {
        Player me = player("떠나는이");
        delete(me, "/api/users/me").andExpect(status().isOk());

        assertThatThrownBy(() -> handoffService.issue(me.id(), TokenHasher.sha256("verifier"), false))
                .isInstanceOf(BusinessException.class);
        assertThat(refreshTokenService.rotate(me.id(), "old-refresh", "new-refresh", 60_000L, "test"))
                .isEqualTo(RefreshTokenService.RotationResult.NOT_FOUND);

        // 탈퇴 직전에 받아 둔 인계 코드를 교환하는 경우: 사용자를 잠그다 없음을 알고 토큰을 만들지 않는다
        String code = "handoff-" + UUID.randomUUID();
        authHandoffRepository.save(AuthHandoff.builder()
                .code(code)
                .userId(me.id())
                .verifierHash(TokenHasher.sha256("verifier"))
                .expiresAt(LocalDateTime.now(ZoneId.of("Asia/Seoul")).plusMinutes(1))
                .newUser(false)
                .build());
        assertThatThrownBy(() -> authService.exchange(code, "verifier", "test"))
                .isInstanceOfSatisfying(BusinessException.class,
                        exception -> assertThat(exception.getErrorCode()).isEqualTo(ErrorCode.USER_NOT_FOUND));

        assertThat(refreshTokenRepository.findAll()).noneMatch(token -> token.getUserId().equals(me.id()));
        assertThat(authHandoffRepository.findAll()).filteredOn(handoff -> handoff.getUserId().equals(me.id()))
                .hasSize(1);
    }

    @Test
    @DisplayName("로그인 처리가 사용자 행을 잡고 있는 동안 온 탈퇴는 기다렸다가, 그사이 만든 인계 코드·Refresh Token 까지 지운다")
    void 발급_중_탈퇴는_기다린다() throws Exception {
        Player me = player("떠나는이");
        CountDownLatch issued = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        ExecutorService pool = Executors.newFixedThreadPool(2);
        try {
            // 인계 코드 교환처럼 사용자 행을 잠근 뒤 기록을 만들고, 커밋하지 않고 잡아 둔다
            Future<?> login = holdOpen(pool, () -> {
                handoffService.issue(me.id(), TokenHasher.sha256("verifier"), false);
                refreshTokenService.save(me.id(), "refresh-" + UUID.randomUUID(), 60_000L, "test");
            }, issued, release);
            assertThat(issued.await(5, SECONDS)).isTrue();

            Future<?> withdrawal = pool.submit(() -> accountDeletionService.withdraw(me.code()));
            assertThatThrownBy(() -> withdrawal.get(300, MILLISECONDS))
                    .as("로그인 처리가 커밋할 때까지 탈퇴는 사용자 행 잠금을 기다린다")
                    .isInstanceOf(TimeoutException.class);

            release.countDown();
            login.get(5, SECONDS);
            withdrawal.get(5, SECONDS);
        } finally {
            release.countDown();
            pool.shutdownNow();
        }

        assertThat(userRepository.findById(me.id())).isEmpty();
        assertThat(authHandoffRepository.findAll()).noneMatch(handoff -> handoff.getUserId().equals(me.id()));
        assertThat(refreshTokenRepository.findAll()).noneMatch(token -> token.getUserId().equals(me.id()));
    }

    @Test
    @DisplayName("탈퇴가 사용자 행을 잡고 있는 동안 온 인계 코드 발급·토큰 회전은 기다렸다가, 사용자가 없어 아무것도 만들지 않는다")
    void 탈퇴_중_발급은_기다렸다가_거절된다() throws Exception {
        Player me = player("떠나는이");
        String refreshToken = "refresh-" + UUID.randomUUID();
        refreshTokenService.save(me.id(), refreshToken, 60_000L, "test");
        CountDownLatch deleted = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        ExecutorService pool = Executors.newFixedThreadPool(3);
        try {
            Future<?> withdrawal = holdOpen(pool, () -> accountDeletionService.withdraw(me.code()), deleted, release);
            assertThat(deleted.await(5, SECONDS)).isTrue();

            Future<String> issuing = pool.submit(() -> handoffService.issue(me.id(), TokenHasher.sha256("verifier"), false));
            Future<RefreshTokenService.RotationResult> rotating = pool.submit(() ->
                    refreshTokenService.rotate(me.id(), refreshToken, "refresh-" + UUID.randomUUID(), 60_000L, "test"));
            assertThatThrownBy(() -> issuing.get(300, MILLISECONDS))
                    .as("탈퇴가 커밋할 때까지 발급은 사용자 행 잠금을 기다린다")
                    .isInstanceOf(TimeoutException.class);
            assertThat(rotating).as("회전도 기다린다").isNotDone();

            release.countDown();
            withdrawal.get(5, SECONDS);
            assertThatThrownBy(() -> issuing.get(5, SECONDS))
                    .isInstanceOf(ExecutionException.class)
                    .cause()
                    .isInstanceOfSatisfying(BusinessException.class,
                            exception -> assertThat(exception.getErrorCode()).isEqualTo(ErrorCode.USER_NOT_FOUND));
            assertThat(rotating.get(5, SECONDS)).isEqualTo(RefreshTokenService.RotationResult.NOT_FOUND);
        } finally {
            release.countDown();
            pool.shutdownNow();
        }

        assertThat(authHandoffRepository.findAll()).noneMatch(handoff -> handoff.getUserId().equals(me.id()));
        assertThat(refreshTokenRepository.findAll()).noneMatch(token -> token.getUserId().equals(me.id()));
    }

    @Test
    @DisplayName("오늘의 추천을 채우는 동안 뽑힌 후보가 탈퇴하면, 잠금에서 탈퇴를 기다렸다가 그 후보의 추천 행을 만들지 않는다")
    void 추천_후보의_탈퇴를_기다린다() throws Exception {
        Player me = player("남는이");
        Player gone = player("떠나는이");
        CountDownLatch deleted = new CountDownLatch(1);
        CountDownLatch release = new CountDownLatch(1);
        ExecutorService pool = Executors.newFixedThreadPool(2);
        try {
            Future<?> withdrawal = holdOpen(pool, () -> accountDeletionService.withdraw(gone.code()), deleted, release);
            assertThat(deleted.await(5, SECONDS)).isTrue();

            // 탈퇴가 커밋되기 전이라 후보 목록에는 떠나는 사람이 보인다. 뽑은 뒤 잠글 때 탈퇴를 기다린다
            Future<RecommendationsResponse> recommending = pool.submit(() -> recommendationService.today(me.code()));
            assertThatThrownBy(() -> recommending.get(300, MILLISECONDS))
                    .as("탈퇴가 커밋할 때까지 추천 저장은 후보의 사용자 행 잠금을 기다린다")
                    .isInstanceOf(TimeoutException.class);

            release.countDown();
            withdrawal.get(5, SECONDS);
            assertThat(recommending.get(5, SECONDS).players()).isEmpty();
        } finally {
            release.countDown();
            pool.shutdownNow();
        }

        assertThat(recommendationRepository.findAll()).isEmpty();
    }

    /** {@code work} 를 트랜잭션 안에서 하고, {@code release} 가 열릴 때까지 커밋하지 않고 잡아 둔다. */
    private Future<?> holdOpen(ExecutorService pool, Runnable work, CountDownLatch worked, CountDownLatch release) {
        TransactionTemplate transaction = new TransactionTemplate(transactionManager);
        return pool.submit(() -> transaction.executeWithoutResult(status -> {
            work.run();
            worked.countDown();
            try {
                release.await(5, SECONDS);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
        }));
    }
}
