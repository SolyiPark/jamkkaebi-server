package com.example.jamkkaebi.workbench.service;

import com.example.jamkkaebi.global.exception.BusinessException;
import com.example.jamkkaebi.global.exception.ErrorCode;
import com.example.jamkkaebi.relic.config.BuildingProperties;
import com.example.jamkkaebi.relic.domain.BuildingEffects;
import com.example.jamkkaebi.relic.domain.BuildingMaster;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import com.example.jamkkaebi.relic.repository.UserBuildingRepository;
import com.example.jamkkaebi.relic.service.RelicCatalog;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.UserRepository;
import com.example.jamkkaebi.user.service.UserProfileService;
import com.example.jamkkaebi.workbench.dto.response.BuildingDetailResponse;
import com.example.jamkkaebi.workbench.dto.response.BuildingEffectView;
import com.example.jamkkaebi.workbench.dto.response.BuildingLevelUpResponse;
import com.example.jamkkaebi.workbench.dto.response.NextLevelView;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

/**
 * 작업대 — 건물 상세 조회와 강화.
 *
 * <p>건물은 뽑기·플레이 대상이 아니라 시대 완성 보상으로 받는다. 받은 뒤에는 계정의 <b>정성</b>으로
 * 강화한다 — 상자 구매와 같은 재화라, 모은 정성으로 상자를 더 열지 건물을 올릴지 고른다.
 */
@Service
public class BuildingService {

    private final UserProfileService userProfileService;
    private final UserRepository userRepository;
    private final UserBuildingRepository userBuildingRepository;
    private final RelicCatalog catalog;
    private final BuildingProperties properties;

    public BuildingService(UserProfileService userProfileService,
                           UserRepository userRepository,
                           UserBuildingRepository userBuildingRepository,
                           RelicCatalog catalog,
                           BuildingProperties properties) {
        this.userProfileService = userProfileService;
        this.userRepository = userRepository;
        this.userBuildingRepository = userBuildingRepository;
        this.catalog = catalog;
        this.properties = properties;
    }

    @Transactional(readOnly = true)
    public BuildingDetailResponse detail(String friendCode, Integer buildingId) {
        User user = userProfileService.getByFriendCode(friendCode);
        UserBuilding owned = userBuildingRepository.findByUserIdAndBuildingId(user.getId(), buildingId)
                .orElseThrow(() -> new BusinessException(ErrorCode.BUILDING_NOT_OWNED));
        BuildingMaster master = catalog.building(buildingId);
        int balance = user.getJeongseong();

        return new BuildingDetailResponse(
                master.getId(),
                master.getEra(),
                master.getName(),
                owned.getLevel(),
                BuildingMaster.MAX_LEVEL,
                master.getRealStory(),
                owned.getAcquiredAt(),
                owned.isDisplayed(),
                BuildingEffectView.of(BuildingEffects.ofLevel(owned.getLevel())),
                balance,
                nextLevelOf(owned, balance));
    }

    /**
     * 강화
     *
     * <p>사용자 행을 잠그고 시작해 같은 사용자의 강화·상자 구매·정화 정산을 줄 세운다. 그래서 잠근 행의 잔액으로
     * 판단해도 되고, 차감은 UPDATE 한 문장이라 잠그지 않는 적립(방문 보상 등)이 동시에 들어와도 덮어쓰지 않는다.
     */
    @Transactional
    public BuildingLevelUpResponse levelUp(String friendCode, Integer buildingId, int targetLevel) {
        User user = userRepository.findByFriendCodeForUpdate(friendCode)
                .orElseThrow(() -> new BusinessException(ErrorCode.USER_NOT_FOUND));
        UserBuilding owned = userBuildingRepository.findByUserIdAndBuildingId(user.getId(), buildingId)
                .orElseThrow(() -> new BusinessException(ErrorCode.BUILDING_NOT_OWNED));
        int current = owned.getLevel();

        if (targetLevel == current) {
            // 응답을 못 받고 다시 누른 경우. (멱등)
            int balance = user.getJeongseong();
            return new BuildingLevelUpResponse(current, 0, balance, nextLevelOf(owned, balance));
        }
        if (targetLevel != current + 1) {
            throw new BusinessException(ErrorCode.BUILDING_LEVEL_MISMATCH);
        }

        // 비용이 정해지지 않은 레벨은 정성이 아무리 많아도 올릴 수 없다. 클라이언트에는 모자란 것과 같게 보인다.
        Integer cost = properties.costFor(targetLevel);
        if (cost == null || user.getJeongseong() < cost) {
            throw new BusinessException(ErrorCode.NOT_ENOUGH_JEONGSEONG);
        }
        userRepository.addJeongseong(user.getId(), -cost);
        owned.levelUp();

        // 벌크 UPDATE 는 잠근 엔티티 값을 바꾸지 않는다. 뺀 만큼을 직접 뺀다.
        int balance = user.getJeongseong() - cost;
        return new BuildingLevelUpResponse(owned.getLevel(), cost, balance, nextLevelOf(owned, balance));
    }

    private NextLevelView nextLevelOf(UserBuilding owned, int balance) {
        if (owned.getLevel() >= BuildingMaster.MAX_LEVEL) {
            return null;
        }
        int next = owned.getLevel() + 1;
        return NextLevelView.of(next, properties.costFor(next), balance);
    }
}
