package com.example.jamkkaebi.workbench.dto.response;

import com.example.jamkkaebi.relic.domain.BuildingEffects;

/**
 * 건물의 지금 레벨이 그 시대 유물 3종에 주는 효과. 레벨이 오르면 아래 레벨의 효과도 그대로 갖는다.
 *
 * @param extraThreatHits 허용 위협 수에 더하는 값(Lv.1 부터 1). 위협 하나의 손상도가 1/3 에서 1/4 로 준다
 * @param extraCareScouts 관리 플레이 돋보기에 더하는 값(Lv.2 부터 1)
 * @param extraClearDays  선명 유지에 더하는 일수(Lv.3 부터 1). 선명 → 흐려짐이 7일에서 8일로 늦어진다
 */
public record BuildingEffectView(int extraThreatHits, int extraCareScouts, int extraClearDays) {

    public static BuildingEffectView of(BuildingEffects effects) {
        return new BuildingEffectView(effects.extraThreatHits(), effects.extraCareScouts(), effects.extraClearDays());
    }
}
