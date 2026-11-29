package com.example.jamkkaebi.global.config;

import org.springframework.boot.jackson.autoconfigure.JsonMapperBuilderCustomizer;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import tools.jackson.databind.DeserializationFeature;
import tools.jackson.databind.ext.javatime.ser.LocalDateTimeSerializer;
import tools.jackson.databind.module.SimpleModule;

import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;

/**
 * 요청·응답 JSON 설정.
 *
 * <p>설정 파일이 아니라 코드에 둔다 — 테스트의 {@code application.yml} 이 운영 파일을 가리므로,
 * 파일에 적으면 테스트는 이 설정 없이 돌아 운영과 다르게 동작한다.
 */
@Configuration
public class JacksonConfig {

    static final DateTimeFormatter SECONDS = DateTimeFormatter.ofPattern("uuuu-MM-dd'T'HH:mm:ss");

    /**
     * 정수 자리에 온 소수를 잘라서 받지 않는다.
     *
     * <p>기본 설정은 {@code "relicId": 1.5} 를 1 로 받아들인다. 그러면 보낸 쪽이 의도하지 않은 대상에
     * 요청이 그대로 실행된다. 형식이 틀린 값은 다른 형식 오류와 같이 C001 로 거절한다.
     */
    @Bean
    public JsonMapperBuilderCustomizer rejectFractionalIntegers() {
        return builder -> builder.disable(DeserializationFeature.ACCEPT_FLOAT_AS_INT);
    }

    /**
     * 응답의 날짜·시간을 초 단위로 맞춘다 (API_SPEC §1.5 — {@code 2026-09-11T14:30:00}).
     *
     * <p>{@code LocalDateTime.now()} 는 나노초까지 담는다. 필드마다 자르면 새 응답 필드가 생길 때마다
     * 빠뜨리기 쉬워서, 직렬화 한 곳에서 자른다. 반올림이 아니라 버림이다 — 만료 시각(now + 기간)은
     * 실제보다 1초 안쪽으로 이르게 보이고, 자정 리셋처럼 원래 초 단위인 값은 그대로다.
     *
     * <p><b>쓰기만 바꾸고 읽기는 그대로 둔다.</b> 같은 {@code ObjectMapper} 로 DB 에 JSON 을 저장하는
     * 곳이 있어, 읽기까지 이 형식으로 묶으면 소수점 초가 붙은 예전 값을 읽지 못한다.
     */
    @Bean
    public JsonMapperBuilderCustomizer secondPrecisionDateTime() {
        SimpleModule module = new SimpleModule("second-precision-date-time");
        module.addSerializer(LocalDateTime.class, new LocalDateTimeSerializer(SECONDS));
        return builder -> builder.addModule(module);
    }
}
