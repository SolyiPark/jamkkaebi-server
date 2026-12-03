package com.example.jamkkaebi.relic.dto.response;

import com.example.jamkkaebi.relic.domain.BuildingMaster;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;

/**
 * 보유한 건물 한 채. 건물은 플레이 대상이 아니라 시대의 결정으로 키우는 대상이라 진행도가 없고
 * 레벨만 있다.
 */
public record BuildingView(Integer buildingId, Era era, String name, int level, int maxLevel) {

    public static BuildingView of(BuildingMaster master, UserBuilding owned) {
        return of(master, owned.getLevel());
    }

    // 지금 레벨이 아니라 남겨 둔 레벨로 만든다 (정산 재보고가 지급 때의 레벨을 싣는다)
    public static BuildingView of(BuildingMaster master, int level) {
        return new BuildingView(master.getId(), master.getEra(), master.getName(), level, BuildingMaster.MAX_LEVEL);
    }
}
