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
}
