package com.example.jamkkaebi.global.config;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.webmvc.test.autoconfigure.AutoConfigureMockMvc;
import org.springframework.test.context.ActiveProfiles;
import org.springframework.test.web.servlet.MockMvc;

import static org.hamcrest.Matchers.empty;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * dev 프로파일에서 Swagger 문서가 열리고, 문서가 실제 보안 설정과 같은 말을 하는지 확인한다.
 *
 * <p>springdoc 을 켜는 속성을 여기서 덮어쓰지 않는다 — {@code application-dev.yml} 이 실제로
 * 켜 주는지까지가 검사 대상이다. 꺼진 쪽은 {@link OpenApiDisabledTest} 가 본다.
 *
 * <p>문서가 틀리면 Swagger UI 가 토큰이 필요 없는 API 에도 토큰을 요구하는 것처럼 보이고,
 * 문서를 받아 가는 도구(클라이언트 코드 생성기 등)도 같은 오해를 그대로 옮긴다.
 */
@SpringBootTest
@AutoConfigureMockMvc
@ActiveProfiles("dev")
class OpenApiDocsTest {

    @Autowired
    private MockMvc mockMvc;

    @ParameterizedTest
    @DisplayName("문서와 Swagger 화면(정적 리소스 포함)을 토큰 없이 받을 수 있다")
    @ValueSource(strings = {
            "/v3/api-docs",
            "/v3/api-docs.yaml",
            "/v3/api-docs/swagger-config",
            "/swagger-ui/index.html",
            "/swagger-ui/swagger-ui.css",
            "/swagger-ui/swagger-ui-bundle.js",
    })
    void docsAndUiArePublic(String path) throws Exception {
        mockMvc.perform(get(path))
                .andExpect(status().isOk());
    }

    @Test
    @DisplayName("/swagger-ui.html 은 화면으로 넘겨준다")
    void swaggerUiShortcutRedirects() throws Exception {
        mockMvc.perform(get("/swagger-ui.html"))
                .andExpect(status().is3xxRedirection());
    }

    @Test
    @DisplayName("토큰 없이 부르는 인증 API 는 문서에서도 bearer 를 요구하지 않는다")
    void publicAuthEndpointsDoNotRequireBearer() throws Exception {
        mockMvc.perform(get("/v3/api-docs"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.paths['/api/auth/login/start'].post.security").value(empty()))
                .andExpect(jsonPath("$.paths['/api/auth/exchange'].post.security").value(empty()))
                .andExpect(jsonPath("$.paths['/api/auth/reissue'].post.security").value(empty()))
                // dev 에서만 있는 경로라 이 테스트(dev 프로파일)에서만 확인할 수 있다.
                .andExpect(jsonPath("$.paths['/dev/token'].post.security").value(empty()));
    }

    @Test
    @DisplayName("보호된 API 는 전역 bearer 요구를 그대로 물려받는다")
    void protectedEndpointsKeepBearer() throws Exception {
        mockMvc.perform(get("/v3/api-docs"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.security[0].bearerAuth").exists())
                .andExpect(jsonPath("$.paths['/api/auth/logout'].post").exists())
                .andExpect(jsonPath("$.paths['/api/auth/logout'].post.security").doesNotExist())
                .andExpect(jsonPath("$.paths['/api/users/me'].get").exists())
                .andExpect(jsonPath("$.paths['/api/users/me'].get.security").doesNotExist());
    }
}
