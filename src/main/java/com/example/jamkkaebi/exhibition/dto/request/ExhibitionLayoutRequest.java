package com.example.jamkkaebi.exhibition.dto.request;

import com.example.jamkkaebi.exhibition.domain.ExhibitItemType;
import jakarta.validation.Valid;
import jakarta.validation.constraints.NotNull;

import java.util.List;

/**
 * 전시관 배치 저장. <b>전체 배치를 한 번에</b> 보낸다 — 목록에 없는 항목은 전시관에서 내려간다.
 *
 * <p>좌표가 그리드 안인지(도깨비 1×1·건물 2×2·유물 1×1 이 차지하는 모든 칸)와 칸 겹침·중복 검사는 그리드 크기를 아는 서비스에서 한다.
 * 좌표는 차지하는 칸의 왼쪽 위 칸 기준이다.
 *
 * @param items 배치할 항목 전체. 빈 배열이면 전부 내린다
 */
public record ExhibitionLayoutRequest(

        @NotNull(message = "필수 값입니다.")
        List<@NotNull(message = "필수 값입니다.") @Valid Item> items
) {

    /**
     * @param type    {@code SPIRIT}·{@code RELIC} 이면 {@code id} 는 {@code relicId}, {@code BUILDING} 이면 {@code buildingId}.
     *                같은 {@code relicId} 를 {@code SPIRIT} 과 {@code RELIC} 으로 함께 놓을 수 있다
     * @param flipped 건물·유물을 좌우로 뒤집어 놓는지. <b>보내지 않으면 뒤집지 않은 것으로 본다</b> (이 값이 생기기
     *                전의 클라이언트). 도깨비에는 방향이 없어 보내도 쓰지 않는다
     */
    public record Item(

            @NotNull(message = "필수 값입니다.")
            ExhibitItemType type,

            @NotNull(message = "필수 값입니다.")
            Integer id,

            @NotNull(message = "필수 값입니다.")
            Integer x,

            @NotNull(message = "필수 값입니다.")
            Integer y,
            Boolean flipped
    ) {

        public Item(ExhibitItemType type, Integer id, Integer x, Integer y) {
            this(type, id, x, y, null);
        }

        public boolean isFlipped() {
            return Boolean.TRUE.equals(flipped);
        }
    }
}
