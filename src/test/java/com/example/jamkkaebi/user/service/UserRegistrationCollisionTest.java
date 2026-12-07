package com.example.jamkkaebi.user.service;

import com.example.jamkkaebi.auth.domain.AuthProvider;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.RetiredFriendCodeRepository;
import com.example.jamkkaebi.user.repository.UserRepository;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Import;
import org.springframework.context.annotation.Primary;

import java.util.ArrayDeque;
import java.util.Deque;

import static org.assertj.core.api.Assertions.assertThat;

/**
 * 친구 코드가 이미 있는 코드와 겹쳤을 때 다시 뽑아 가입을 마치는지 본다.
 *
 * <p>겹치는 일은 31^8 중 한 번꼴이라 무작위로는 재현되지 않는다. 그래서 발급기를 갈아 끼워 첫 코드를 일부러 겹친다.
 */
@SpringBootTest
@Import(UserRegistrationCollisionTest.ScriptedCodes.class)
class UserRegistrationCollisionTest {

    @Autowired
    private UserRegistrationService userRegistrationService;

    @Autowired
    private UserRepository userRepository;

    @Autowired
    private ScriptedFriendCodeGenerator codes;

    @Autowired
    private AccountDeletionService accountDeletionService;

    @Autowired
    private RetiredFriendCodeRepository retiredFriendCodeRepository;

    @AfterEach
    void clear() {
        codes.script.clear();
        userRepository.deleteAll();
        retiredFriendCodeRepository.deleteAll();
    }

    @Test
    @DisplayName("친구 코드가 겹치면 새 코드로 다시 뽑아 가입을 마친다")
    void retriesOnFriendCodeCollision() {
        User first = userRegistrationService.findOrRegister(AuthProvider.GOOGLE, "g-collide-1", "첫째").user();
        codes.script.add(first.getFriendCode());   // 다음 가입의 첫 코드는 이미 쓰인 코드

        User second = userRegistrationService.findOrRegister(AuthProvider.GOOGLE, "g-collide-2", "둘째").user();

        assertThat(second.getId()).isNotNull();
        assertThat(second.getFriendCode()).isNotEqualTo(first.getFriendCode());
        assertThat(userRepository.findByFriendCode(second.getFriendCode())).isPresent();
        assertThat(userRepository.count()).isEqualTo(2);
    }

    @Test
    @DisplayName("탈퇴한 계정의 친구 코드는 새 계정에 다시 발급하지 않는다 — 남은 Access Token 이 새 계정으로 인증되지 않게")
    void doesNotReissueRetiredFriendCode() {
        User leaving = userRegistrationService.findOrRegister(AuthProvider.GOOGLE, "g-retire-1", "떠남").user();
        String code = leaving.getFriendCode();
        accountDeletionService.withdraw(code);
        assertThat(userRepository.findByFriendCode(code)).isEmpty();
        assertThat(retiredFriendCodeRepository.existsById(code)).isTrue();
        codes.script.add(code);   // 다음 가입의 첫 코드는 탈퇴한 계정의 코드

        User next = userRegistrationService.findOrRegister(AuthProvider.GOOGLE, "g-retire-2", "새로").user();

        assertThat(next.getFriendCode()).isNotEqualTo(code);
        assertThat(userRepository.findByFriendCode(code)).isEmpty();
        assertThat(userRepository.count()).isEqualTo(1);
    }

    @TestConfiguration
    static class ScriptedCodes {

        @Bean
        @Primary
        ScriptedFriendCodeGenerator scriptedFriendCodeGenerator() {
            return new ScriptedFriendCodeGenerator();
        }
    }

    /** 적어 둔 코드를 먼저 내고, 다 쓰면 진짜 무작위 코드를 낸다. */
    static class ScriptedFriendCodeGenerator extends FriendCodeGenerator {

        final Deque<String> script = new ArrayDeque<>();

        @Override
        public String generate() {
            String next = script.poll();
            return next != null ? next : super.generate();
        }
    }
}
