package com.example.jamkkaebi.global.config;

import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.boot.webmvc.test.autoconfigure.AutoConfigureMockMvc;
import org.springframework.test.web.servlet.MockMvc;

import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * dev 가 아닌 프로파일에서는 Swagger 문서와 화면이 존재하지 않는다.
 *
 * <p>springdoc 을 켜고 끄는 속성을 여기서 덮어쓰지 않는다 — 운영 기본값(springdoc.yml)이 실제로
 * 적용되는지를 보는 검사라서, 덮어쓰면 기본값이 바뀌어도 통과해 버린다.
 */
@SpringBootTest
@AutoConfigureMockMvc
class OpenApiDisabledTest {

    @Autowired
    private MockMvc mockMvc;

    @ParameterizedTest
    @ValueSource(strings = {
            "/v3/api-docs",
            "/v3/api-docs.yaml",
            "/swagger-ui/index.html",
            "/swagger-ui/swagger-ui.css",
    })
    void docsAndUiDoNotExistOutsideDev(String path) throws Exception {
        mockMvc.perform(get(path))
                .andExpect(status().isNotFound())
                .andExpect(jsonPath("$.code").value("C004"));
    }
}
