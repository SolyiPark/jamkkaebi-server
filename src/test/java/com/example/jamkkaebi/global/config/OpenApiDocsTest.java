package com.example.jamkkaebi.global.config;

import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.webmvc.test.autoconfigure.AutoConfigureMockMvc;
import org.springframework.test.web.servlet.MockMvc;

import static org.hamcrest.Matchers.empty;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * Swagger 문서가 실제 보안 설정과 같은 말을 하는지 확인한다.
 *
 * <p>문서가 틀리면 Swagger UI 가 토큰이 필요 없는 API 에도 토큰을 요구하는 것처럼 보이고,
 * 문서를 받아 가는 도구(클라이언트 코드 생성기 등)도 같은 오해를 그대로 옮긴다.
 */
@SpringBootTest(properties = {
        "springdoc.api-docs.enabled=true",
        "springdoc.swagger-ui.enabled=true",
})
@AutoConfigureMockMvc
class OpenApiDocsTest {

    @Autowired
    private MockMvc mockMvc;

    @Test
    @DisplayName("YAML 문서도 토큰 없이 받을 수 있다")
    void yamlDocsArePublic() throws Exception {
        mockMvc.perform(get("/v3/api-docs.yaml"))
                .andExpect(status().isOk());
    }

    @Test
    @DisplayName("토큰 없이 부르는 인증 API 는 문서에서도 bearer 를 요구하지 않는다")
    void publicAuthEndpointsDoNotRequireBearer() throws Exception {
        mockMvc.perform(get("/v3/api-docs"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.paths['/api/auth/login/start'].post.security").value(empty()))
                .andExpect(jsonPath("$.paths['/api/auth/exchange'].post.security").value(empty()))
                .andExpect(jsonPath("$.paths['/api/auth/reissue'].post.security").value(empty()));
    }

    @Test
    @DisplayName("보호된 API 는 전역 bearer 요구를 그대로 물려받는다")
    void protectedEndpointsKeepBearer() throws Exception {
        mockMvc.perform(get("/v3/api-docs"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.security[0].bearerAuth").exists())
                .andExpect(jsonPath("$.paths['/api/auth/logout'].post.security").doesNotExist())
                .andExpect(jsonPath("$.paths['/api/users/me'].get.security").doesNotExist());
    }
}
