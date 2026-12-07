package com.example.jamkkaebi.user.repository;

import com.example.jamkkaebi.user.domain.RetiredFriendCode;
import org.springframework.data.jpa.repository.JpaRepository;

/** 탈퇴한 계정의 친구 코드. 가입할 때 새 코드가 여기 있으면 다시 뽑는다. */
public interface RetiredFriendCodeRepository extends JpaRepository<RetiredFriendCode, String> {
}
