package com.example.jamkkaebi.relic.service;

import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.UserRelic;

/**
 * 유물에 붙는 건물 효과를 읽는다.
 *
 * <p>선명도 계산({@link ClarityPolicy})이 DB 없이 테스트되도록 인터페이스로 둔다.
 */
@FunctionalInterface
public interface BuildingEffectReader {

    // 이 유물과 같은 시대의 건물을 주인이 가졌으면 그 레벨의 효과, 없으면 {@link BuildingEffects#NONE}
    BuildingEffects effectsFor(UserRelic userRelic);

    /**
     * 한 주인의 유물 여럿을 계산할 때 쓰는 리더. 주인의 건물 레벨을 지금 한 번 읽어 두고, 유물마다 다시 조회하지 않는다.
     *
     * <p>읽어 둔 값은 돌려준 리더에만 남는다 — 요청 하나에서 쓰고 버린다. 기본 구현은 이 리더 그대로다(테스트 대역용).
     */
    default BuildingEffectReader preloadedFor(Long userId) {
        return this;
    }
}
