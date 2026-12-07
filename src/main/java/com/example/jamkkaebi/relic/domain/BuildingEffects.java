package com.example.jamkkaebi.relic.domain;

/**
 * 건물 레벨이 그 시대 유물(도깨비) 3종에 주는 상시 효과. 레벨이 오르면 아래 레벨의 효과도 그대로 갖는다.
 *
 * <ul>
 *   <li>Lv.1 — 위협 타일 하나의 손상도를 1/3 에서 1/4 로 줄인다(허용 위협 수 +1). 최초·관리 모든 플레이</li>
 *   <li>Lv.2 — 관리 플레이 돋보기(정찰) +1</li>
 *   <li>Lv.3 — 선명 유지 +1일(선명 → 흐려짐 7일 → 8일). 흐려짐 구간은 그대로라 재봉인도 하루 늦게 온다</li>
 * </ul>
 *
 * @param extraThreatHits 허용 위협 수에 더하는 값
 * @param extraCareScouts 관리 플레이 정찰 횟수에 더하는 값
 * @param extraClearDays  선명 유지 기간에 더하는 일수
 */
public record BuildingEffects(int extraThreatHits, int extraCareScouts, int extraClearDays) {

    // 그 시대 건물이 없을 때
    public static final BuildingEffects NONE = new BuildingEffects(0, 0, 0);

    // 건물 레벨의 효과. 0 이하는 건물이 없는 것과 같다
    public static BuildingEffects ofLevel(int level) {
        return new BuildingEffects(level >= 1 ? 1 : 0, level >= 2 ? 1 : 0, level >= 3 ? 1 : 0);
    }
}
