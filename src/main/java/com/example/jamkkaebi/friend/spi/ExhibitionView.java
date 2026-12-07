package com.example.jamkkaebi.friend.spi;

import com.example.jamkkaebi.relic.domain.Era;
import com.fasterxml.jackson.annotation.JsonIgnoreProperties;
import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.annotation.JsonProperty;

import java.util.List;

/**
 * 친구에게 공개되는 전시관 한 장면. 스냅샷으로 저장되는 형태이자 친구 전시관 응답의 본문이다.
 *
 * @param grid      배치 좌표 범위
 * @param spirits   배치되고 숨기지 않은 도깨비
 * @param buildings 배치된 건물
 * @param relics    배치된 유물 받침대. 이 값이 생기기 전에 남긴 스냅샷에는 없으므로 없으면 빈 목록으로 읽는다
 */
public record ExhibitionView(Grid grid, List<SpiritView> spirits, List<BuildingView> buildings,
                             List<RelicView> relics) {

    public ExhibitionView {
        spirits = spirits == null ? List.of() : List.copyOf(spirits);
        buildings = buildings == null ? List.of() : List.copyOf(buildings);
        relics = relics == null ? List.of() : List.copyOf(relics);
    }

    public record Grid(int width, int height) {
    }

    public record Position(int x, int y) {
    }

    /**
     * 전시관의 도깨비. 친구 전시관에 나오는 도깨비는 전부 이름이 공개된(오염 관리 완료) 도깨비다.
     *
     * @param spiritName 주인이 지어 준 이름. 짓지 않았으면 기본 이름
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    @JsonIgnoreProperties(ignoreUnknown = true)
    public record SpiritView(
            Integer relicId,
            Era era,
            String poeticAlias,
            String realName,
            String spiritName,
            Position position
    ) {

        @JsonProperty("revealLevel")
        public String revealLevel() {
            return "NAMED";
        }
    }

    /**
     * 전시관의 건물.
     *
     * @param flipped 좌우로 뒤집어 놓았는지. 이 값이 생기기 전에 남긴 스냅샷에는 없으므로 없으면 {@code false} 로 읽는다
     */
    public record BuildingView(Integer buildingId, Era era, String name, int level, Position position,
                               Boolean flipped) {

        public BuildingView {
            flipped = Boolean.TRUE.equals(flipped);
        }
    }

    /**
     * 전시관의 유물 받침대. 복원을 마친(이름이 공개된) 유물만 놓인다. 도깨비 숨기기와 관계없이 보인다.
     *
     * @param flipped 좌우로 뒤집어 놓았는지
     */
    @JsonIgnoreProperties(ignoreUnknown = true)
    public record RelicView(Integer relicId, Era era, String realName, Position position, Boolean flipped) {

        public RelicView {
            flipped = Boolean.TRUE.equals(flipped);
        }
    }
}
