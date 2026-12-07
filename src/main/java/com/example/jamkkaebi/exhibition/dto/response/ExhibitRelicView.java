package com.example.jamkkaebi.exhibition.dto.response;

import com.example.jamkkaebi.friend.spi.ExhibitionView;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.RelicMaster;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.fasterxml.jackson.annotation.JsonInclude;

/**
 * 내 전시관의 유물 받침대 하나. 복원을 마친 유물마다 하나씩 놓을 수 있고, 같은 유물의 도깨비 배치와는 따로다.
 *
 * @param position 배치 좌표. 배치하지 않았으면 키 생략
 * @param flipped  좌우로 뒤집어 놓았는지. 배치하지 않았으면 {@code false}
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record ExhibitRelicView(
        Integer relicId,
        Era era,
        String realName,
        boolean displayed,
        ExhibitionView.Position position,
        boolean flipped
) {

    public static ExhibitRelicView of(RelicMaster master, UserRelic owned) {
        boolean displayed = owned.isPedestalDisplayed();
        return new ExhibitRelicView(master.getId(), master.getEra(), master.getRealName(),
                displayed,
                displayed ? new ExhibitionView.Position(owned.getPedestalPosX(), owned.getPedestalPosY()) : null,
                displayed && owned.isPedestalFlipped());
    }
}
