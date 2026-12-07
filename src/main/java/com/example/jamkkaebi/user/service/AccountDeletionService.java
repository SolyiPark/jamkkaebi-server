package com.example.jamkkaebi.user.service;

import com.example.jamkkaebi.auth.repository.AuthHandoffRepository;
import com.example.jamkkaebi.auth.repository.RefreshTokenRepository;
import com.example.jamkkaebi.box.repository.BoxOpenLogRepository;
import com.example.jamkkaebi.box.repository.GachaPityRepository;
import com.example.jamkkaebi.exhibition.repository.ExhibitionVisitRepository;
import com.example.jamkkaebi.friend.repository.BlockRepository;
import com.example.jamkkaebi.friend.repository.ExhibitionSnapshotRepository;
import com.example.jamkkaebi.friend.repository.FriendRecommendationRepository;
import com.example.jamkkaebi.friend.repository.FriendRequestRepository;
import com.example.jamkkaebi.friend.repository.FriendshipRepository;
import com.example.jamkkaebi.friend.repository.VisitLogRepository;
import com.example.jamkkaebi.purification.repository.PlaySessionRepository;
import com.example.jamkkaebi.relic.repository.UserBuildingRepository;
import com.example.jamkkaebi.relic.repository.UserRelicRepository;
import com.example.jamkkaebi.user.domain.RetiredFriendCode;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.RetiredFriendCodeRepository;
import com.example.jamkkaebi.user.repository.UserRepository;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.util.Optional;

/**
 * 회원 탈퇴 — 계정과 그 계정에 딸린 기록을 지운다. 스토어 정책상 앱 안에서 계정을 지울 수 있어야 한다.
 *
 * <p><b>사용자 행을 먼저 잠근다.</b> 사용자 번호로 행을 새로 만드는 다른 쓰기(상자·정화·배치, 친구 기능의 {@code FriendUsers.lock},
 * 인계 코드·Refresh Token 발급의 {@code UserRepository.lockById})도 사용자 행을 잠그고 행이 있는지 본 뒤에 저장한다. 그래서 지우는
 * 동안 기다렸다가 사용자가 없는 것을 보고 끝나며, 지운 행을 지워진 번호로 다시 만들지 않는다. 사용자 행은 맨 마지막에 지운다.
 *
 * <p><b>지우는 것</b> — 유물(도깨비·받침대 배치 포함)·건물·정화 세션(진행 중 포함)·상자 기록·천장·전시관 방문,
 * 친구 관계·친구 요청·차단·추천(양쪽 모두)·전시관 스냅샷·이 사용자가 방문한 기록, Refresh Token·인계 코드.
 *
 * <p><b>남기는 것</b> — 다른 사용자의 오늘 한도를 이루는 행이다. 지우면 상대가 같은 날 한 번 더 받거나 보낼 수 있다.
 * <ul>
 *   <li>선물 기록: 보낸 쪽의 하루 1회, 받은 쪽의 하루 받은 수·상자권이 이 행으로 정해진다.</li>
 *   <li>다른 사용자가 이 사용자를 방문한 기록: 방문한 쪽의 하루 1회 보상 여부가 이 행으로 정해진다.</li>
 * </ul>
 * 남는 행에는 내부 번호만 있어, 사용자 행이 없어지면 누구였는지 이어 볼 수 없다. 보관 기간(30일)이 지나면
 * 친구 정리 작업({@code FriendCleanupScheduler})이 지운다.
 *
 * <p><b>친구 코드는 은퇴시킨다</b>({@link RetiredFriendCode}). 이미 나간 Access Token 은 친구 코드만 담고 만료까지 유효해서,
 * 같은 코드가 새 계정에 발급되면 그 토큰으로 새 계정에 인증할 수 있다. 가입이 은퇴한 코드를 다시 뽑지 않는다.
 *
 * <p>소셜(구글·카카오) 연결은 끊지 않는다. 서버가 소셜 토큰을 보관하지 않으므로, 같은 소셜 계정으로 다시
 * 로그인하면 새 계정으로 가입된다.
 */
@Service
public class AccountDeletionService {

    private final UserRepository userRepository;
    private final UserRelicRepository userRelicRepository;
    private final UserBuildingRepository userBuildingRepository;
    private final PlaySessionRepository playSessionRepository;
    private final BoxOpenLogRepository boxOpenLogRepository;
    private final GachaPityRepository gachaPityRepository;
    private final ExhibitionVisitRepository exhibitionVisitRepository;
    private final FriendshipRepository friendshipRepository;
    private final FriendRequestRepository friendRequestRepository;
    private final BlockRepository blockRepository;
    private final FriendRecommendationRepository recommendationRepository;
    private final ExhibitionSnapshotRepository snapshotRepository;
    private final VisitLogRepository visitLogRepository;
    private final RefreshTokenRepository refreshTokenRepository;
    private final AuthHandoffRepository authHandoffRepository;
    private final RetiredFriendCodeRepository retiredFriendCodeRepository;

    public AccountDeletionService(UserRepository userRepository,
                                  UserRelicRepository userRelicRepository,
                                  UserBuildingRepository userBuildingRepository,
                                  PlaySessionRepository playSessionRepository,
                                  BoxOpenLogRepository boxOpenLogRepository,
                                  GachaPityRepository gachaPityRepository,
                                  ExhibitionVisitRepository exhibitionVisitRepository,
                                  FriendshipRepository friendshipRepository,
                                  FriendRequestRepository friendRequestRepository,
                                  BlockRepository blockRepository,
                                  FriendRecommendationRepository recommendationRepository,
                                  ExhibitionSnapshotRepository snapshotRepository,
                                  VisitLogRepository visitLogRepository,
                                  RefreshTokenRepository refreshTokenRepository,
                                  AuthHandoffRepository authHandoffRepository,
                                  RetiredFriendCodeRepository retiredFriendCodeRepository) {
        this.userRepository = userRepository;
        this.userRelicRepository = userRelicRepository;
        this.userBuildingRepository = userBuildingRepository;
        this.playSessionRepository = playSessionRepository;
        this.boxOpenLogRepository = boxOpenLogRepository;
        this.gachaPityRepository = gachaPityRepository;
        this.exhibitionVisitRepository = exhibitionVisitRepository;
        this.friendshipRepository = friendshipRepository;
        this.friendRequestRepository = friendRequestRepository;
        this.blockRepository = blockRepository;
        this.recommendationRepository = recommendationRepository;
        this.snapshotRepository = snapshotRepository;
        this.visitLogRepository = visitLogRepository;
        this.refreshTokenRepository = refreshTokenRepository;
        this.authHandoffRepository = authHandoffRepository;
        this.retiredFriendCodeRepository = retiredFriendCodeRepository;
    }

    /**
     * 계정을 지운다.
     *
     * <p>이미 지운 계정이면 아무것도 하지 않고 성공으로 끝난다 — 지운 뒤 응답을 받지 못한 클라이언트가 같은
     * 액세스 토큰으로 다시 보낸 요청이다. 서버가 서명한 토큰이라 처음부터 없던 사용자일 수는 없다.
     */
    @Transactional
    public void withdraw(String friendCode) {
        Optional<User> locked = userRepository.findByFriendCodeForUpdate(friendCode);
        if (locked.isEmpty()) {
            return;
        }
        Long userId = locked.get().getId();

        // 작업대·전시관
        playSessionRepository.deleteAllOwnedBy(userId);
        userRelicRepository.deleteAllOwnedBy(userId);
        userBuildingRepository.deleteAllOwnedBy(userId);
        boxOpenLogRepository.deleteAllOwnedBy(userId);
        gachaPityRepository.deleteAllOwnedBy(userId);
        exhibitionVisitRepository.deleteAllOwnedBy(userId);

        // 친구
        friendshipRepository.deleteAllInvolving(userId);
        friendRequestRepository.deleteAllInvolving(userId);
        blockRepository.deleteAllInvolving(userId);
        recommendationRepository.deleteAllInvolving(userId);
        snapshotRepository.deleteAllOwnedBy(userId);
        visitLogRepository.deleteAllVisitedBy(userId);

        // 로그인
        refreshTokenRepository.deleteAllOwnedBy(userId);
        authHandoffRepository.deleteAllOwnedBy(userId);

        // 사용자 행과 같은 트랜잭션에서 남긴다. 커밋 전에는 사용자 행이 코드를 쥐고 있어 새 가입이 그 코드를 쓰지 못한다.
        retiredFriendCodeRepository.save(new RetiredFriendCode(locked.get().getFriendCode()));
        userRepository.deleteRowById(userId);
    }
}
