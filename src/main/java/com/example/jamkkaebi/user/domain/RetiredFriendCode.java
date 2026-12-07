package com.example.jamkkaebi.user.domain;

import com.example.jamkkaebi.global.common.BaseTimeEntity;
import jakarta.persistence.Column;
import jakarta.persistence.Entity;
import jakarta.persistence.Id;
import jakarta.persistence.Table;
import lombok.AccessLevel;
import lombok.Getter;
import lombok.NoArgsConstructor;

import java.util.Objects;

/**
 * 탈퇴한 계정이 쓰던 친구 코드. 이 코드는 새 계정에 다시 발급하지 않는다.
 *
 * <p><b>Access Token 은 친구 코드만 담는다</b>({@code sub}). 탈퇴 뒤에도 이미 나간 토큰은 만료(30분)까지 서명이 유효해서,
 * 같은 코드가 새 계정에 발급되면 그 토큰이 새 계정으로 인증된다. 친구들이 저장해 둔 코드가 모르는 사람을 가리키게 되는 것도 막는다.
 *
 * <p>코드는 무작위 값이라, 사용자 행이 없어지면 누구의 코드였는지 이어 볼 수 없다. 기한 없이 남긴다.
 */
@Entity
@Table(name = "retired_friend_codes")
@Getter
@NoArgsConstructor(access = AccessLevel.PROTECTED)
public class RetiredFriendCode extends BaseTimeEntity {

    @Id
    @Column(name = "friend_code", nullable = false, columnDefinition = "CHAR(8)")
    private String friendCode;

    public RetiredFriendCode(String friendCode) {
        this.friendCode = Objects.requireNonNull(friendCode, "friendCode");
    }
}
