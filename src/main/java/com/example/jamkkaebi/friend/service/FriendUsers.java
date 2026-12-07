package com.example.jamkkaebi.friend.service;

import com.example.jamkkaebi.global.exception.BusinessException;
import com.example.jamkkaebi.global.exception.ErrorCode;
import com.example.jamkkaebi.global.response.FieldError;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.UserRepository;
import com.example.jamkkaebi.user.service.FriendCodeFormat;
import org.springframework.stereotype.Component;
import org.springframework.transaction.support.TransactionSynchronizationManager;

import java.sql.Connection;
import java.util.Arrays;
import java.util.Collection;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.function.Function;
import java.util.stream.Collectors;
import java.util.stream.Stream;

@Component
public class FriendUsers {

    private final UserRepository userRepository;

    public FriendUsers(UserRepository userRepository) {
        this.userRepository = userRepository;
    }

    // 요청한 본인
    public User me(String friendCode) {
        return userRepository.findByFriendCode(friendCode)
                .orElseThrow(() -> new BusinessException(ErrorCode.USER_NOT_FOUND));
    }

    // 입력한 친구 코드의 사용자
    public Optional<User> findByCode(String rawFriendCode) {
        return FriendCodeFormat.normalize(rawFriendCode).flatMap(userRepository::findByFriendCode);
    }

    public Map<Long, User> findAll(Collection<Long> userIds) {
        if (userIds.isEmpty()) {
            return Map.of();
        }
        return userRepository.findAllById(userIds).stream()
                .collect(Collectors.toMap(User::getId, Function.identity()));
    }

    /**
     * 사용자 행을 id 오름차순으로 잠근다. <b>READ COMMITTED 트랜잭션에서만 부를 수 있다.</b>
     *
     * <p>친구 기능은 상대의 친구 코드를 읽어야 누구를 잠글지 알기 때문에 잠그기 전에 읽는다. MySQL 의 기본 격리 수준(REPEATABLE READ)에서는
     * 그 첫 읽기가 스냅샷을 만들어, 잠금을 얻은 뒤의 셈(보낸 요청 수·오늘 보상 받았는지·오늘 보낸 선물…)이 먼저 끝난 요청이 커밋한 행을
     * 보지 못한다({@link UserRepository#findByFriendCodeForUpdate} 참고). 그러면 다른 친구에게 동시에 보낸 두 요청이 둘 다 "오늘 아직
     * 안 받음"을 보고 하루 1회 보상을 두 번 준다. READ COMMITTED 는 문장마다 최신 커밋을 읽으므로 잠금을 얻은 뒤의 셈이 앞선 요청을
     * 본다. 잠금 순서(id 오름차순)는 그대로라 교착도 생기지 않는다.
     *
     * <p><b>잠근 뒤에 행이 실제로 있는지 본다.</b> 잠그기 전에 읽은 사용자가 그사이 탈퇴했으면 잠금은 빈 결과로 끝난다. 확인하지 않고
     * 이어 가면 탈퇴로 지운 친구 요청·차단·선물 기록을 지워진 사용자 번호로 다시 만든다.
     *
     * @param myId     요청한 본인. 그사이 탈퇴했으면 {@link ErrorCode#USER_NOT_FOUND}
     * @param otherIds 함께 잠글 상대
     * @return 상대가 모두 아직 있으면 {@code true}. 하나라도 그사이 탈퇴했으면 {@code false} — 그 상대에 대한 행을 만들지 않는다
     * @throws IllegalStateException 격리 수준을 정하지 않은 트랜잭션에서 불렀다 — 그 메서드에
     *                               {@code @Transactional(isolation = Isolation.READ_COMMITTED)} 를 단다
     */
    public boolean lock(Long myId, Long... otherIds) {
        List<Long> others = Arrays.asList(otherIds);
        Set<Long> present = lockPresent(myId, others);
        return others.stream().allMatch(otherId -> otherId.equals(myId) || present.contains(otherId));
    }

    /**
     * {@link #lock} 처럼 나와 상대를 id 오름차순으로 한 번에 잠그고, 상대 중 <b>아직 있는 사람</b>을 돌려준다.
     * 여러 상대 중 그사이 탈퇴한 사람만 빼고 이어 갈 때 쓴다(오늘의 추천).
     *
     * @return 잠근 상대의 id. 나는 들어 있지 않다
     * @throws BusinessException 본인이 그사이 탈퇴했다 — {@link ErrorCode#USER_NOT_FOUND}
     */
    public Set<Long> lockPresent(Long myId, Collection<Long> otherIds) {
        Integer isolation = TransactionSynchronizationManager.getCurrentTransactionIsolationLevel();
        if (isolation == null || isolation != Connection.TRANSACTION_READ_COMMITTED) {
            throw new IllegalStateException("친구 사용자 행 잠금은 READ COMMITTED 트랜잭션에서만 합니다 — 지금 격리 수준: " + isolation);
        }
        List<Long> ordered = Stream.concat(Stream.of(myId), otherIds.stream()).distinct().sorted().toList();
        Set<Long> locked = userRepository.lockAllByIds(ordered).stream()
                .map(User::getId)
                .collect(Collectors.toCollection(HashSet::new));
        if (!locked.remove(myId)) {
            throw new BusinessException(ErrorCode.USER_NOT_FOUND);
        }
        return locked;
    }

    // 정규화된 친구 코드
    public static String requireFormat(String rawFriendCode) {
        return FriendCodeFormat.normalize(rawFriendCode)
                .orElseThrow(() -> invalidFriendCode("8자리 친구 코드여야 합니다."));
    }

    public static BusinessException invalidFriendCode(String reason) {
        return new BusinessException(ErrorCode.INVALID_INPUT, List.of(new FieldError("friendCode", reason)));
    }
}
