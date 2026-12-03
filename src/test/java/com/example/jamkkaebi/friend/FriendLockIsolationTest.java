package com.example.jamkkaebi.friend;

import com.example.jamkkaebi.auth.domain.AuthProvider;
import com.example.jamkkaebi.friend.service.FriendUsers;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.UserRepository;
import com.example.jamkkaebi.user.service.UserRegistrationService;
import jakarta.persistence.EntityManager;
import org.hibernate.Session;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.TransactionDefinition;
import org.springframework.transaction.support.TransactionTemplate;

import java.sql.Connection;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

/**
 * 친구 기능의 사용자 행 잠금이 READ COMMITTED 트랜잭션에서만 일어나는지 본다.
 *
 * <p>친구 기능은 상대 코드를 읽은 뒤에 잠근다. MySQL 의 기본 격리 수준(REPEATABLE READ)이면 그 첫 읽기의 스냅샷 때문에 잠금을 얻은
 * 뒤에도 앞선 요청이 커밋한 행을 못 봐, 하루 1회 보상·선물·상한을 동시 요청이 함께 통과한다. 테스트 DB(H2)는 그 스냅샷을 흉내 내지 못해
 * 경합 자체는 여기서 재현되지 않는다 — 대신 잠금이 격리 수준을 지키는지와, 정한 격리 수준이 실제 JDBC 연결에 걸리는지를 본다.
 * 친구 기능의 흐름 테스트(FriendRequestFlowTest · FriendDailyFlowTest …)는 모두 잠금을 거치므로, 어느 메서드에서 격리 수준을 빼면 그 테스트가 실패한다.
 */
@SpringBootTest
class FriendLockIsolationTest {

    @Autowired
    private FriendUsers friendUsers;
    @Autowired
    private UserRegistrationService userRegistrationService;
    @Autowired
    private UserRepository userRepository;
    @Autowired
    private PlatformTransactionManager transactionManager;
    @Autowired
    private EntityManager entityManager;

    @AfterEach
    void clear() {
        userRepository.deleteAll();
    }

    @Test
    @DisplayName("격리 수준을 정하지 않은 트랜잭션에서 잠그면 실패한다 — 잠그기 전 읽기의 스냅샷으로 셈하는 일을 막는다")
    void refusesLockOutsideReadCommitted() {
        User user = userRegistrationService.findOrRegister(AuthProvider.GOOGLE, "lock-1", "잠금").user();

        assertThatThrownBy(() -> new TransactionTemplate(transactionManager)
                .executeWithoutResult(status -> friendUsers.lock(user.getId())))
                .isInstanceOf(IllegalStateException.class)
                .hasMessageContaining("READ COMMITTED");
    }

    @Test
    @DisplayName("READ COMMITTED 트랜잭션에서는 잠그고, 그 격리 수준이 실제 JDBC 연결에 걸린다")
    void locksInReadCommittedOnTheConnection() {
        User user = userRegistrationService.findOrRegister(AuthProvider.GOOGLE, "lock-2", "잠금").user();
        TransactionTemplate readCommitted = new TransactionTemplate(transactionManager);
        readCommitted.setIsolationLevel(TransactionDefinition.ISOLATION_READ_COMMITTED);

        Integer level = readCommitted.execute(status -> {
            friendUsers.lock(user.getId());
            return connectionIsolation();
        });
        assertThat(level).isEqualTo(Connection.TRANSACTION_READ_COMMITTED);

        // 테스트 DB 의 기본값이 READ COMMITTED 라 위 값만으로는 설정이 걸렸는지 모른다 — 다른 수준을 정하면 연결도 그 수준이 되는지 본다
        TransactionTemplate serializable = new TransactionTemplate(transactionManager);
        serializable.setIsolationLevel(TransactionDefinition.ISOLATION_SERIALIZABLE);
        Integer serializableLevel = serializable.execute(status -> connectionIsolation());
        assertThat(serializableLevel).isEqualTo(Connection.TRANSACTION_SERIALIZABLE);
    }

    private int connectionIsolation() {
        return entityManager.unwrap(Session.class).doReturningWork(Connection::getTransactionIsolation);
    }
}
