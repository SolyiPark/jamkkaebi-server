package com.example.jamkkaebi.friend;

import com.example.jamkkaebi.auth.domain.AuthProvider;
import com.example.jamkkaebi.friend.config.FriendProperties;
import com.example.jamkkaebi.friend.domain.FriendRecommendation;
import com.example.jamkkaebi.friend.dto.response.RecommendationsResponse;
import com.example.jamkkaebi.friend.repository.BlockRepository;
import com.example.jamkkaebi.friend.repository.FriendRecommendationRepository;
import com.example.jamkkaebi.friend.repository.FriendRequestRepository;
import com.example.jamkkaebi.friend.repository.FriendshipRepository;
import com.example.jamkkaebi.friend.service.FriendRecommendationService;
import com.example.jamkkaebi.friend.service.FriendUsers;
import com.example.jamkkaebi.friend.service.PlayerCardAssembler;
import com.example.jamkkaebi.global.time.GameClock;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.UserRepository;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.data.domain.Pageable;
import org.springframework.test.util.ReflectionTestUtils;

import java.time.Clock;
import java.time.LocalDateTime;
import java.time.ZoneId;
import java.util.ArrayList;
import java.util.Collection;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.function.Function;
import java.util.stream.Collectors;
import java.util.stream.Stream;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyCollection;
import static org.mockito.ArgumentMatchers.argThat;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.atLeastOnce;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

/**
 * 추천 후보를 쪽(500명)마다 따로 조회하므로, 그 사이 접속해 순서가 바뀐 사람은 두 쪽에 모두 나올 수 있다.
 * 같은 사람이 후보에 두 번 들어가면 한 사람을 두 번 뽑아 두 번째 저장이 하루 유일 제약에 걸린다 (CodeRabbit 리뷰).
 * DB 로는 쪽 사이의 순서 바뀜을 정확히 끼워 넣기 어려워, 조회 결과를 정해 둔 모의 저장소로 그 상황을 만든다.
 */
class FriendRecommendationPagingTest {

    private static final int SCAN_LIMIT = 500;   // FriendRecommendationService.CANDIDATE_SCAN_LIMIT
    private static final LocalDateTime NOW = LocalDateTime.of(2026, 9, 12, 10, 0);

    @Test
    @DisplayName("쪽 경계에서 두 쪽에 모두 나온 사람을 한 번만 후보로 보고 두 번 뽑지 않는다")
    void 겹친_쪽의_사람은_한_번만() {
        User me = user(1L);
        User boundary = user(2L);    // 첫 쪽 끝에 있다가 접속해 둘째 쪽에도 나온다
        User other = user(3L);

        // 첫 쪽: 차단한 사람 499명 + boundary. 둘째 쪽: boundary(다시) + other — 둘째 쪽은 덜 차서 여기서 끝난다
        List<User> firstPage = new ArrayList<>();
        List<Long> blocked = new ArrayList<>();
        for (long id = 1000; id < 1000 + SCAN_LIMIT - 1; id++) {
            firstPage.add(user(id));
            blocked.add(id);
        }
        firstPage.add(boundary);
        List<User> secondPage = List.of(boundary, other);

        FriendUsers friendUsers = mock(FriendUsers.class);
        UserRepository userRepository = mock(UserRepository.class);
        FriendRecommendationRepository recommendationRepository = mock(FriendRecommendationRepository.class);
        BlockRepository blockRepository = mock(BlockRepository.class);
        when(friendUsers.me("ME")).thenReturn(me);
        when(blockRepository.findCounterpartIds(1L)).thenReturn(blocked);
        when(userRepository.findRecentlyActiveFirst(eq(1L), argThat((Pageable page) -> page != null && page.getPageNumber() == 0)))
                .thenReturn(firstPage);
        when(userRepository.findRecentlyActiveFirst(eq(1L), argThat((Pageable page) -> page != null && page.getPageNumber() == 1)))
                .thenReturn(secondPage);
        when(recommendationRepository.save(any(FriendRecommendation.class))).thenAnswer(call -> call.getArgument(0));
        // 뽑은 후보를 잠그면 모두 아직 있다
        when(friendUsers.lockPresent(eq(1L), anyCollection()))
                .thenAnswer(call -> new HashSet<Long>(call.getArgument(1)));
        Map<Long, User> everyone = Stream.concat(firstPage.stream(), Stream.of(other))
                .collect(Collectors.toMap(User::getId, Function.identity(), (first, second) -> first));
        when(friendUsers.findAll(anyCollection())).thenAnswer(call -> {
            Collection<Long> ids = call.getArgument(0);
            return ids.stream().filter(everyone::containsKey).collect(Collectors.toMap(Function.identity(), everyone::get));
        });

        FriendRecommendationService service = new FriendRecommendationService(friendUsers, userRepository,
                recommendationRepository, mock(FriendshipRepository.class), mock(FriendRequestRepository.class),
                blockRepository, mock(PlayerCardAssembler.class),
                new FriendProperties(null, null, null, null, null, null, null, null, null, null, null, null),
                new GameClock(Clock.fixed(NOW.atZone(ZoneId.systemDefault()).toInstant(), ZoneId.systemDefault())));

        RecommendationsResponse response = service.today("ME");

        ArgumentCaptor<FriendRecommendation> saved = ArgumentCaptor.forClass(FriendRecommendation.class);
        verify(recommendationRepository, atLeastOnce()).save(saved.capture());
        List<Long> savedIds = saved.getAllValues().stream().map(FriendRecommendation::getRecommendedUserId).toList();
        assertThat(savedIds).doesNotHaveDuplicates().containsExactlyInAnyOrder(2L, 3L);
        assertThat(response.players()).hasSize(2);
        verify(friendUsers).lockPresent(eq(1L), anyCollection());
    }

    private static User user(long id) {
        User user = User.builder().provider(AuthProvider.KAKAO).providerUserId("p" + id)
                .friendCode("C" + id).nickname("n" + id).build();
        ReflectionTestUtils.setField(user, "id", id);
        ReflectionTestUtils.setField(user, "lastActiveAt", NOW.minusHours(1));
        return user;
    }
}
