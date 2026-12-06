package com.example.jamkkaebi.relic.service;

import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.repository.UserBuildingRepository;
import org.springframework.stereotype.Component;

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
}
