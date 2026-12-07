package com.example.jamkkaebi.relic.service;

import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.BuildingMaster;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.repository.UserBuildingRepository;
import org.springframework.stereotype.Component;

import java.util.EnumMap;
import java.util.List;
import java.util.Map;

/**
 * 주인이 가진 그 시대 건물의 레벨로 효과를 정한다. 건물 효과는 시대 유물 3종에 똑같이 붙는다.
 */
@Component
public class OwnedBuildingEffectReader implements BuildingEffectReader {

    private final RelicCatalog catalog;
    private final UserBuildingRepository userBuildingRepository;

    public OwnedBuildingEffectReader(RelicCatalog catalog, UserBuildingRepository userBuildingRepository) {
        this.catalog = catalog;
        this.userBuildingRepository = userBuildingRepository;
    }

    @Override
    public BuildingEffects effectsFor(UserRelic userRelic) {
        return catalog.findRelic(userRelic.getRelicId())
                .flatMap(relic -> userBuildingRepository.findLevelByUserIdAndEra(userRelic.getUserId(), relic.getEra()))
                .map(BuildingEffects::ofLevel)
                .orElse(BuildingEffects.NONE);
    }

    // 주인의 건물을 한 번 읽어 시대별 효과로 들고 있다. 다른 주인의 유물이 오면 그때만 따로 조회한다
    @Override
    public BuildingEffectReader preloadedFor(Long userId) {
        List<UserBuilding> owned = userBuildingRepository.findAllByUserId(userId);
        Map<Integer, BuildingMaster> masters = catalog.buildings(owned.stream().map(UserBuilding::getBuildingId).toList());
        Map<Era, BuildingEffects> byEra = new EnumMap<>(Era.class);
        for (UserBuilding building : owned) {
            BuildingMaster master = masters.get(building.getBuildingId());
            if (master != null) {
                byEra.put(master.getEra(), BuildingEffects.ofLevel(building.getLevel()));
            }
        }
        return userRelic -> {
            if (!userId.equals(userRelic.getUserId())) {
                return effectsFor(userRelic);
            }
            return catalog.findRelic(userRelic.getRelicId())
                    .map(relic -> byEra.getOrDefault(relic.getEra(), BuildingEffects.NONE))
                    .orElse(BuildingEffects.NONE);
        };
    }
}
