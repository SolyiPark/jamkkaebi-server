package com.example.jamkkaebi.exhibition.service;

import com.example.jamkkaebi.exhibition.config.ExhibitionProperties;
import com.example.jamkkaebi.exhibition.domain.ExhibitItemType;
import com.example.jamkkaebi.exhibition.domain.ExhibitionChangedEvent;
import com.example.jamkkaebi.exhibition.domain.ExhibitionVisit;
import com.example.jamkkaebi.exhibition.dto.request.ExhibitionLayoutRequest;
import com.example.jamkkaebi.exhibition.dto.response.ExhibitBuildingView;
import com.example.jamkkaebi.exhibition.dto.response.ExhibitRelicView;
import com.example.jamkkaebi.exhibition.dto.response.ExhibitSpiritView;
import com.example.jamkkaebi.exhibition.dto.response.ExhibitionResponse;
import com.example.jamkkaebi.exhibition.dto.response.SpiritVisibilityResponse;
import com.example.jamkkaebi.exhibition.repository.ExhibitionVisitRepository;
import com.example.jamkkaebi.global.exception.BusinessException;
import com.example.jamkkaebi.global.exception.ErrorCode;
import com.example.jamkkaebi.global.response.FieldError;
import com.example.jamkkaebi.global.time.GameClock;
import com.example.jamkkaebi.relic.domain.BuildingMaster;
import com.example.jamkkaebi.relic.domain.RelicMaster;
import com.example.jamkkaebi.relic.domain.UserBuilding;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.repository.UserBuildingRepository;
import com.example.jamkkaebi.relic.repository.UserRelicRepository;
import com.example.jamkkaebi.relic.service.ClarityPolicy;
import com.example.jamkkaebi.relic.service.RelicCatalog;
import com.example.jamkkaebi.relic.service.RelicOwnership;
import com.example.jamkkaebi.user.domain.User;
import com.example.jamkkaebi.user.repository.UserRepository;
import org.springframework.context.ApplicationEventPublisher;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.time.LocalDate;
import java.time.LocalDateTime;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.EnumMap;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/**
 * 내 전시관 — 조회, 배치 저장, 도깨비 숨기기.
 *
 * <p>배치 상태는 유물·건물 행({@code user_relics} · {@code user_buildings})에 좌표와 함께 들어 있다. 유물 행에는
 * 도깨비 배치와 유물 받침대 배치가 따로 있다.
 */
@Service
public class ExhibitionService {

    /** 방문 기록·친밀도에 쓰는 기간. 오늘을 포함한 최근 30일. */
    public static final int RECENT_VISIT_DAYS = 30;

    private final UserRepository userRepository;
    private final ExhibitionVisitRepository exhibitionVisitRepository;
    private final UserRelicRepository userRelicRepository;
    private final UserBuildingRepository userBuildingRepository;
    private final RelicCatalog catalog;
    private final RelicOwnership ownership;
    private final ClarityPolicy clarityPolicy;
    private final ExhibitionProperties properties;
    private final GameClock gameClock;
    private final ApplicationEventPublisher eventPublisher;

    public ExhibitionService(UserRepository userRepository,
                             ExhibitionVisitRepository exhibitionVisitRepository,
                             UserRelicRepository userRelicRepository,
                             UserBuildingRepository userBuildingRepository,
                             RelicCatalog catalog,
                             RelicOwnership ownership,
                             ClarityPolicy clarityPolicy,
                             ExhibitionProperties properties,
                             GameClock gameClock,
                             ApplicationEventPublisher eventPublisher) {
        this.userRepository = userRepository;
        this.exhibitionVisitRepository = exhibitionVisitRepository;
        this.userRelicRepository = userRelicRepository;
        this.userBuildingRepository = userBuildingRepository;
        this.catalog = catalog;
        this.ownership = ownership;
        this.clarityPolicy = clarityPolicy;
        this.properties = properties;
        this.gameClock = gameClock;
        this.eventPublisher = eventPublisher;
    }

    /**
     * 홈 화면 — 둘 수 있는 도깨비·건물 전부와 배치 상태.
     *
     * <p>연 것을 오늘 방문으로 남기고(같은 날은 한 번) 최근 30일 방문한 날들을 함께 내린다. 사용자 행을 먼저 잠가
     * 같은 사용자의 조회 두 건이 겹쳐도 방문 행이 두 번 만들어지지 않는다.
     */
    @Transactional
    public ExhibitionResponse exhibition(String friendCode) {
        User user = userRepository.findByFriendCodeForUpdate(friendCode)
                .orElseThrow(() -> new BusinessException(ErrorCode.USER_NOT_FOUND));
        return assemble(
                user,
                userRelicRepository.findAllByUserId(user.getId()),
                userBuildingRepository.findAllByUserId(user.getId()));
    }

    /**
     * 배치 저장. <b>전체 배치를 한 번에</b> 받아 목록에 없는 것은 전시관에서 내린다.
     *
     * <p>하나라도 둘 수 없으면 아무것도 바꾸지 않는다. 사용자 행을 먼저 잠가 같은 사용자의 저장 두 건이
     * 줄을 서므로 나중 저장을 따른다.
     */
    @Transactional
    public ExhibitionResponse saveLayout(String friendCode, List<ExhibitionLayoutRequest.Item> items) {
        validate(items);

        User user = userRepository.findByFriendCodeForUpdate(friendCode)
                .orElseThrow(() -> new BusinessException(ErrorCode.USER_NOT_FOUND));
        List<UserRelic> relics = userRelicRepository.findAllByUserId(user.getId());
        List<UserBuilding> buildings = userBuildingRepository.findAllByUserId(user.getId());

        Map<ExhibitItemType, Map<Integer, ExhibitionLayoutRequest.Item>> placements = requirePlaceable(items, relics, buildings);
        Map<Integer, ExhibitionLayoutRequest.Item> spiritPlacements = placements.get(ExhibitItemType.SPIRIT);
        Map<Integer, ExhibitionLayoutRequest.Item> relicPlacements = placements.get(ExhibitItemType.RELIC);
        Map<Integer, ExhibitionLayoutRequest.Item> buildingPlacements = placements.get(ExhibitItemType.BUILDING);

        for (UserRelic relic : relics) {
            ExhibitionLayoutRequest.Item placement = spiritPlacements.get(relic.getRelicId());
            if (placement != null) {
                relic.placeAt(placement.x(), placement.y());
            } else if (relic.isDisplayed()) {
                relic.removeFromExhibition();
            }
            // 받침대도 건물처럼 관리 대상이다 — 목록에서 빠지면 내린다
            ExhibitionLayoutRequest.Item pedestal = relicPlacements.get(relic.getRelicId());
            if (pedestal != null) {
                relic.placePedestalAt(pedestal.x(), pedestal.y(), pedestal.isFlipped());
            } else if (relic.isPedestalDisplayed()) {
                relic.removePedestalFromExhibition();
            }
        }
        for (UserBuilding building : buildings) {
            ExhibitionLayoutRequest.Item placement = buildingPlacements.get(building.getBuildingId());
            if (placement != null) {
                building.placeAt(placement.x(), placement.y(), placement.isFlipped());
            } else if (building.isDisplayed()) {
                building.removeFromExhibition();
            }
        }

        eventPublisher.publishEvent(new ExhibitionChangedEvent(user.getId(), gameClock.now()));
        return assemble(user, relics, buildings);
    }

    /**
     * 도깨비 숨기기 / 보이기. 숨긴 도깨비는 친구 전시관에서 빠진다. 배치 좌표는 그대로 둔다.
     *
     * <p>배치 저장과 같이 <b>사용자 행을 첫 읽기로 잠근다.</b>
     */
    @Transactional
    public SpiritVisibilityResponse changeVisibility(String friendCode, Integer relicId, boolean hidden) {
        User user = userRepository.findByFriendCodeForUpdate(friendCode)
                .orElseThrow(() -> new BusinessException(ErrorCode.USER_NOT_FOUND));
        UserRelic userRelic = ownership.requireCompleted(user.getId(), relicId).userRelic();

        if (userRelic.isHidden() != hidden) {
            userRelic.changeHidden(hidden);
            eventPublisher.publishEvent(new ExhibitionChangedEvent(user.getId(), gameClock.now()));
        }
        return new SpiritVisibilityResponse(relicId, hidden);
    }

    /**
     * 형식 검사
     *
     * <p>좌표는 항목이 차지하는 칸(도깨비 1×1, 건물 2×2, 유물 1×1, {@link ExhibitItemType})이 모두 그리드 안에 들어오는지 본다 —
     * 건물은 왼쪽 위 칸 좌표가 {@code 0 ≤ x ≤ 가로-2} 여야 한다. 그리고 항목끼리 칸이 겹치지 않는지 본다.
     * 사유를 항목마다 모아 한 번에 돌려준다.
     */
    private void validate(List<ExhibitionLayoutRequest.Item> items) {
        List<FieldError> errors = new ArrayList<>();
        Set<Slot> seen = new HashSet<>();
        Map<Cell, Integer> occupied = new HashMap<>();
        for (int i = 0; i < items.size(); i++) {
            ExhibitionLayoutRequest.Item item = items.get(i);
            int width = item.type().width();
            int height = item.type().height();
            // 항목이 차지하는 칸이 모두 그리드 안인지 (왼쪽 위 칸 좌표의 범위는 그리드 - 크기 + 1 미만)
            int xLimit = properties.gridWidth() - width + 1;
            int yLimit = properties.gridHeight() - height + 1;
            boolean inside = true;
            if (xLimit <= 0 || yLimit <= 0) {
                // 그리드가 항목보다 작으면 어떤 좌표도 맞지 않는다 — "0 이상 0 미만" 같은 좌표 사유 대신 놓을 수 없다고 알린다
                errors.add(new FieldError(itemPath(i),
                        String.format(Locale.ROOT, "%d×%d 그리드에는 %d×%d 칸을 차지하는 항목을 놓을 수 없습니다.",
                                properties.gridWidth(), properties.gridHeight(), width, height)));
                inside = false;
            } else if (item.x() < 0 || item.x() >= xLimit) {
                errors.add(new FieldError(itemPath(i, "x"),
                        String.format(Locale.ROOT, "0 이상 %d 미만이어야 합니다.", xLimit)));
                inside = false;
            }
            if (xLimit > 0 && yLimit > 0 && (item.y() < 0 || item.y() >= yLimit)) {
                errors.add(new FieldError(itemPath(i, "y"),
                        String.format(Locale.ROOT, "0 이상 %d 미만이어야 합니다.", yLimit)));
                inside = false;
            }
            // 중복 검사
            if (!seen.add(new Slot(item.type(), item.id()))) {
                errors.add(new FieldError(itemPath(i), "같은 항목이 두 번 들어 있습니다."));
                continue;
            }
            // 칸 겹침 검사
            if (!inside) {
                continue;
            }
            Integer overlapped = null;
            for (int dx = 0; dx < width; dx++) {
                for (int dy = 0; dy < height; dy++) {
                    Integer other = occupied.putIfAbsent(new Cell(item.x() + dx, item.y() + dy), i);
                    if (other != null && overlapped == null) {
                        overlapped = other;
                    }
                }
            }
            if (overlapped != null) {
                errors.add(new FieldError(itemPath(i),
                        itemPath(overlapped) + " 와 칸이 겹칩니다."));
            }
        }
        if (!errors.isEmpty()) {
            throw new BusinessException(ErrorCode.INVALID_INPUT, errors);
        }
    }

    // 요청한 항목이 모두 둘 수 있는 것인지 확인하고, 종류별·번호별 배치로 나눠 돌려준다.
    // 도깨비와 유물 받침대는 최종 복원(오염 관리)까지 마친 유물만, 건물은 받은 것만 둘 수 있다.
    private Map<ExhibitItemType, Map<Integer, ExhibitionLayoutRequest.Item>> requirePlaceable(
            List<ExhibitionLayoutRequest.Item> items, List<UserRelic> relics, List<UserBuilding> buildings) {
        Set<Integer> completedRelics = new HashSet<>();
        relics.stream().filter(UserRelic::isCompleted)
                .forEach(relic -> completedRelics.add(relic.getRelicId()));
        Set<Integer> ownedBuildings = new HashSet<>();
        buildings.forEach(building -> ownedBuildings.add(building.getBuildingId()));

        Map<ExhibitItemType, Map<Integer, ExhibitionLayoutRequest.Item>> placements = new EnumMap<>(ExhibitItemType.class);
        for (ExhibitItemType type : ExhibitItemType.values()) {
            placements.put(type, new HashMap<>());
        }
        List<FieldError> errors = new ArrayList<>();
        for (int i = 0; i < items.size(); i++) {
            ExhibitionLayoutRequest.Item item = items.get(i);
            boolean placeable = switch (item.type()) {
                case SPIRIT, RELIC -> completedRelics.contains(item.id());
                case BUILDING -> ownedBuildings.contains(item.id());
            };
            if (!placeable) {
                errors.add(new FieldError(itemPath(i), switch (item.type()) {
                    case SPIRIT -> "오염 관리까지 마친 도깨비만 둘 수 있습니다.";
                    case RELIC -> "복원을 모두 마친 유물만 둘 수 있습니다.";
                    case BUILDING -> "보유한 건물만 둘 수 있습니다.";
                }));
                continue;
            }
            placements.get(item.type()).put(item.id(), item);
        }
        if (!errors.isEmpty()) {
            throw new BusinessException(ErrorCode.EXHIBIT_ITEM_NOT_PLACEABLE, errors);
        }
        return placements;
    }

    private ExhibitionResponse assemble(User user, List<UserRelic> relics, List<UserBuilding> buildings) {
        LocalDateTime now = gameClock.now();

        List<UserRelic> completed = relics.stream()
                .filter(UserRelic::isCompleted)
                .sorted(Comparator.comparing(UserRelic::getRelicId))
                .toList();
        Map<Integer, RelicMaster> relicMasters = catalog.relics(
                completed.stream().map(UserRelic::getRelicId).toList());
        ClarityPolicy clarity = clarityPolicy.forOwner(user.getId());
        List<ExhibitSpiritView> spirits = completed.stream()
                .map(relic -> ExhibitSpiritView.of(
                        relicMasters.get(relic.getRelicId()),
                        relic,
                        clarity.clarityOf(relic, now)))
                .toList();
        List<ExhibitRelicView> relicViews = completed.stream()
                .map(relic -> ExhibitRelicView.of(relicMasters.get(relic.getRelicId()), relic))
                .toList();

        Map<Integer, BuildingMaster> buildingMasters = catalog.buildings(
                buildings.stream().map(UserBuilding::getBuildingId).toList());
        List<ExhibitBuildingView> buildingViews = buildings.stream()
                .sorted(Comparator.comparing(UserBuilding::getBuildingId))
                .map(building -> ExhibitBuildingView.of(buildingMasters.get(building.getBuildingId()), building))
                .toList();

        // 선명도와 같은 시각에서 날짜를 떼어, 자정 무렵에도 선명도와 날짜가 서로 어긋나지 않게 한다
        // 시각(now)·닉네임·방문 기록도 함께 내린다 — 도깨비가 탭 인사에서 시간대를 말하고, 친밀도(최근 30일 방문한 날 수)에 따라 나를 부른다
        LocalDate today = now.toLocalDate();
        List<LocalDate> visitDates = recordVisitAndRecentDates(user.getId(), today);
        return new ExhibitionResponse(properties.grid(), spirits, buildingViews, relicViews,
                today, now, user.getNickname(), visitDates);
    }

    // 오늘 방문을 남기고(이미 있으면 그대로) 최근 30일 방문한 날들을 가까운 날부터 돌려준다. 사용자 행을 잠근 뒤에 부른다
    private List<LocalDate> recordVisitAndRecentDates(Long userId, LocalDate today) {
        if (!exhibitionVisitRepository.existsByUserIdAndVisitDate(userId, today)) {
            exhibitionVisitRepository.save(ExhibitionVisit.of(userId, today));
        }
        return exhibitionVisitRepository.findVisitDates(userId, today.minusDays(RECENT_VISIT_DAYS - 1));
    }

    /**
     * 요청 항목의 필드 경로 ({@code items[0]}, {@code items[0].x}). 정수 연결은 JVM 로캘과 상관없이 아라비아 숫자로 적힌다
     * ({@code formatted} 는 로캘에 따라 다른 숫자를 쓸 수 있다).
     */
    private static String itemPath(int index) {
        return "items[" + index + "]";
    }

    private static String itemPath(int index, String field) {
        return itemPath(index) + "." + field;
    }

    private record Slot(ExhibitItemType type, Integer id) {
    }

    private record Cell(int x, int y) {
    }
}
