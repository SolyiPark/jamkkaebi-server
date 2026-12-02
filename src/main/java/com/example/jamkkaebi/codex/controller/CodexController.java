package com.example.jamkkaebi.codex.controller;

import com.example.jamkkaebi.codex.dto.response.CodexEraResponse;
import com.example.jamkkaebi.codex.dto.response.CodexRelicResponse;
import com.example.jamkkaebi.codex.dto.response.CodexSummaryResponse;
import com.example.jamkkaebi.codex.service.CodexService;
import com.example.jamkkaebi.global.response.ApiResponse;
import com.example.jamkkaebi.global.security.AuthPrincipal;
import com.example.jamkkaebi.relic.domain.Era;
import org.springframework.http.ResponseEntity;
import org.springframework.security.core.annotation.AuthenticationPrincipal;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PutMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;

/**
 * 도감 — 열람과 "카드를 열어 봤다"는 표시. 성장·강화 확정은 작업대({@code /api/relics}) 담당이다.
 */
@RestController
@RequestMapping("/api/codex")
public class CodexController {

    private final CodexService codexService;

    public CodexController(CodexService codexService) {
        this.codexService = codexService;
    }

    @GetMapping
    public ResponseEntity<ApiResponse<CodexSummaryResponse>> getSummary(
            @AuthenticationPrincipal AuthPrincipal principal
    ) {
        return ResponseEntity.ok(ApiResponse.success(
                "OK", "도감을 조회했습니다.", codexService.summary(principal.friendCode())));
    }

    @GetMapping("/eras/{era}")
    public ResponseEntity<ApiResponse<CodexEraResponse>> getEra(
            @AuthenticationPrincipal AuthPrincipal principal,
            @PathVariable Era era
    ) {
        return ResponseEntity.ok(ApiResponse.success(
                "OK", "시대별 도감을 조회했습니다.", codexService.era(principal.friendCode(), era)));
    }

    @GetMapping("/relics/{relicId}")
    public ResponseEntity<ApiResponse<CodexRelicResponse>> getRelic(
            @AuthenticationPrincipal AuthPrincipal principal,
            @PathVariable Integer relicId
    ) {
        return ResponseEntity.ok(ApiResponse.success(
                "OK", "도감 카드를 조회했습니다.", codexService.relic(principal.friendCode(), relicId)));
    }

    /**
     * 완료한 카드를 열어 봤다고 알린다. 본문은 없고, 여러 번 보내도 결과가 같다.
     */
    @PutMapping("/relics/{relicId}/viewed")
    public ResponseEntity<ApiResponse<CodexRelicResponse>> markViewed(
            @AuthenticationPrincipal AuthPrincipal principal,
            @PathVariable Integer relicId
    ) {
        return ResponseEntity.ok(ApiResponse.success(
                "OK", "도감 카드를 본 것으로 적었습니다.", codexService.markViewed(principal.friendCode(), relicId)));
    }
}
