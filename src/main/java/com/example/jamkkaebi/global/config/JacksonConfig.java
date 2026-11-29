package com.example.jamkkaebi.global.config;

import org.springframework.boot.jackson.autoconfigure.JsonMapperBuilderCustomizer;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import tools.jackson.databind.DeserializationFeature;

/**
 * 요청 본문을 읽는 JSON 설정.
 *
 * <p>설정 파일이 아니라 코드에 둔다 — 테스트의 {@code application.yml} 이 운영 파일을 가리므로,
 * 파일에 적으면 테스트는 이 설정 없이 돌아 운영과 다르게 동작한다.
 */
@Configuration
public class JacksonConfig {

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
}
