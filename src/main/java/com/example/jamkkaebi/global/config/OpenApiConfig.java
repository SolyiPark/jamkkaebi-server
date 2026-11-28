package com.example.jamkkaebi.global.config;

import com.example.jamkkaebi.global.security.SecurityConfig;
import io.swagger.v3.oas.annotations.OpenAPIDefinition;
import io.swagger.v3.oas.annotations.enums.SecuritySchemeType;
import io.swagger.v3.oas.annotations.info.Info;
import io.swagger.v3.oas.annotations.security.SecurityRequirement;
import io.swagger.v3.oas.annotations.security.SecurityScheme;
import org.springdoc.core.customizers.OpenApiCustomizer;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.http.server.PathContainer;
import org.springframework.web.util.pattern.PathPattern;
import org.springframework.web.util.pattern.PathPatternParser;

import java.util.ArrayList;
import java.util.List;

/**
 * Swagger(OpenAPI) 문서 설정.
 *
 * <p>모든 API 에 bearer 토큰을 요구하는 것으로 두고, {@link SecurityConfig#PUBLIC_API_ENDPOINTS}
 * 에 있는 경로만 요구를 지운다. 연산에 빈 {@code security: []} 를 두면 전역 요구를 덮어써
 * "인증 불필요"가 된다 (OpenAPI 3 명세).
 */
@Configuration
@OpenAPIDefinition(
        info = @Info(title = "잠깨비 API", version = "v0.5.0"),
        security = @SecurityRequirement(name = "bearerAuth"))
@SecurityScheme(name = "bearerAuth", type = SecuritySchemeType.HTTP,
        scheme = "bearer", bearerFormat = "JWT")
public class OpenApiConfig {

    @Bean
    public OpenApiCustomizer publicEndpointsWithoutBearer() {
        List<PathPattern> publicPatterns = SecurityConfig.PUBLIC_API_ENDPOINTS.stream()
                .map(PathPatternParser.defaultInstance::parse)
                .toList();

        return openApi -> {
            if (openApi.getPaths() == null) {
                return;
            }
            openApi.getPaths().forEach((path, item) -> {
                PathContainer container = PathContainer.parsePath(path);
                if (publicPatterns.stream().anyMatch(p -> p.matches(container))) {
                    item.readOperations().forEach(op -> op.setSecurity(new ArrayList<>()));
                }
            });
        };
    }
}
