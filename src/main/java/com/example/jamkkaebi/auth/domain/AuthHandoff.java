package com.example.jamkkaebi.auth.domain;

import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Index;
import jakarta.persistence.Table;
import lombok.AccessLevel;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;

import java.time.LocalDateTime;

/**
 * 브라우저에서 게임 앱으로 로그인 결과를 넘기는 <b>일회용 인계 코드</b>.
 *
 * <p>딥링크에 JWT 를 그대로 실으면 브라우저 기록에 남고, 안드로이드에서는 같은 커스텀 스킴을 등록한
 * 다른 앱이 가로챌 수 있다. 그래서 딥링크로는 이 코드만 흘리고, 실제 토큰은 HTTPS 본문으로 받는다.
 * 코드를 가로채도 {@code verifier} 원문이 없으면 교환에 실패한다.
 *
 * <p>수명은 60초이고 한 번 쓰면 끝난다({@code usedAt}).
 *
 * <p>{@code user_id} 인덱스는 탈퇴가 그 계정의 코드만 찾아 지우게 한다. 없으면 MySQL 이 표 전체를 훑으며 잠가,
 * 한 계정의 탈퇴가 다른 사용자의 인계 코드 발급·교환을 기다리게 한다.
 */
@Entity
@Table(name = "auth_handoffs", indexes = @Index(name = "idx_auth_handoffs_user", columnList = "user_id"))
@Getter
@NoArgsConstructor(access = AccessLevel.PROTECTED)
public class AuthHandoff {

    @Id
    @Column(length = 64)
    private String code;

    @Column(name = "user_id", nullable = false)
    private Long userId;

    /** 로그인 세션에서 옮겨 온 {@code SHA-256(verifier)}. 교환 시 제시된 원문과 대조한다. */
    @Column(name = "verifier_hash", nullable = false, length = 64)
    private String verifierHash;

    @Column(name = "expires_at", nullable = false)
    private LocalDateTime expiresAt;

    /** 사용 시각. {@code null} 이 아니면 이미 교환된 코드다. */
    @Column(name = "used_at")
    private LocalDateTime usedAt;

    /**
     * 이 인계를 만든 로그인이 <b>신규 가입</b>이었는지.
     *
     * <p>가입은 브라우저 콜백에서 일어나고 클라이언트는 그 뒤 교환 요청에서만 서버와 만난다. 두
     * 요청을 잇는 것이 이 코드뿐이라, 가입 여부도 여기에 실어 옮긴다.
     */
    @Column(name = "new_user", nullable = false)
    private boolean newUser;

    @Builder
    private AuthHandoff(String code, Long userId, String verifierHash,
                        LocalDateTime expiresAt, boolean newUser) {
        this.code = code;
        this.userId = userId;
        this.verifierHash = verifierHash;
        this.expiresAt = expiresAt;
        this.newUser = newUser;
    }

    public boolean isExpired(LocalDateTime now) {
        return !expiresAt.isAfter(now);
    }
}
