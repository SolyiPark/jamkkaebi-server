package com.example.jamkkaebi.global.config;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.webmvc.test.autoconfigure.AutoConfigureMockMvc;
import org.springframework.test.web.servlet.MockMvc;
import tools.jackson.databind.ObjectMapper;

import java.time.LocalDateTime;

import static org.assertj.core.api.Assertions.assertThat;
import static org.hamcrest.Matchers.matchesPattern;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * 응답의 날짜·시간은 명세(API_SPEC §1.5)대로 초 단위, 오프셋 없는 ISO-8601 이다.
 *
 * <p>{@code LocalDateTime.now()} 는 나노초까지 담고 있어 그대로 내보내면
 * {@code 2026-11-29T13:17:09.125468593} 이 된다. 클라이언트가 명세의 형식으로 고정해 읽으면 실패한다.
 */
@SpringBootTest
@AutoConfigureMockMvc
class DateTimeFormatTest {

    private static final String SECONDS = "^\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}:\\d{2}$";

    @Autowired
    private MockMvc mockMvc;

    @Autowired
    private ObjectMapper objectMapper;

    record Sample(LocalDateTime at) {
    }

    @Test
    @DisplayName("응답 봉투의 timestamp 는 초 단위다")
    void envelopeTimestampHasSeconds() throws Exception {
        mockMvc.perform(get("/api/health"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.timestamp").value(matchesPattern(SECONDS)));
    }

    @Test
    @DisplayName("보안 필터가 직접 쓰는 오류 응답(401)도 같은 형식이다")
    void filterErrorTimestampHasSeconds() throws Exception {
        mockMvc.perform(get("/api/users/me"))
                .andExpect(status().isUnauthorized())
                .andExpect(jsonPath("$.timestamp").value(matchesPattern(SECONDS)));
    }

    @Test
    @DisplayName("data 안의 날짜 필드도 나노초를 잘라 초 단위로 내보낸다")
    void dataFieldsAreTruncatedToSeconds() throws Exception {
        String json = objectMapper.writeValueAsString(
                new Sample(LocalDateTime.of(2026, 11, 29, 13, 17, 9, 125_468_593)));

        assertThat(json).isEqualTo("{\"at\":\"2026-11-29T13:17:09\"}");
    }

    @Test
    @DisplayName("읽을 때는 소수점 초가 붙은 예전 값도 그대로 받는다 (DB 에 저장된 스냅샷 JSON)")
    void readingStillAcceptsFractionalSeconds() throws Exception {
        Sample sample = objectMapper.readValue("{\"at\":\"2026-11-29T13:17:09.125468593\"}", Sample.class);

        assertThat(sample.at()).isEqualTo(LocalDateTime.of(2026, 11, 29, 13, 17, 9, 125_468_593));
    }
}
