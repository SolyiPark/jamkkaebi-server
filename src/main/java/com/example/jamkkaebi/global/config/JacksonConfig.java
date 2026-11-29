package com.example.jamkkaebi.global.config;

import org.springframework.boot.jackson.autoconfigure.JsonMapperBuilderCustomizer;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import tools.jackson.databind.ext.javatime.ser.LocalDateTimeSerializer;
import tools.jackson.databind.module.SimpleModule;

import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;

/**
 * JSON 의 날짜·시간을 초 단위로 맞춘다 (API_SPEC §1.5 — {@code 2026-09-11T14:30:00}).
 *
 * <p>{@code LocalDateTime.now()} 는 나노초까지 담는다. 필드마다 자르면 새 응답 필드가 생길 때마다
 * 빠뜨리기 쉬워서, 직렬화 한 곳에서 자른다. 반올림이 아니라 버림이다.
 *
 * <p><b>쓰기만 바꾸고 읽기는 그대로 둔다.</b> 같은 {@code ObjectMapper} 로 DB 에 저장해 둔
 * 전시관 스냅샷 JSON 에는 소수점 초가 붙은 예전 값이 남아 있을 수 있어, 읽기까지 이 형식으로
 * 묶으면 그 데이터를 읽지 못한다.
 */
@Configuration
public class JacksonConfig {

    static final DateTimeFormatter SECONDS = DateTimeFormatter.ofPattern("uuuu-MM-dd'T'HH:mm:ss");

    @Bean
    public JsonMapperBuilderCustomizer secondPrecisionDateTime() {
        SimpleModule module = new SimpleModule("second-precision-date-time");
        module.addSerializer(LocalDateTime.class, new LocalDateTimeSerializer(SECONDS));
        return builder -> builder.addModule(module);
    }
}
