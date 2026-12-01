package com.example.jamkkaebi.exhibition.dto.response;

import com.example.jamkkaebi.friend.spi.ExhibitionView;
import com.example.jamkkaebi.relic.domain.Clarity;
import com.example.jamkkaebi.relic.domain.Era;
import com.example.jamkkaebi.relic.domain.RelicMaster;
import com.example.jamkkaebi.relic.domain.RevealLevel;
import com.example.jamkkaebi.relic.domain.UserRelic;
import com.example.jamkkaebi.relic.dto.response.RelicCard;
import com.fasterxml.jackson.annotation.JsonInclude;

import java.time.LocalDateTime;

/**
 * 내 전시관의 도깨비 한 마리.
 *
 * <p>친구에게 보이는 모습({@link ExhibitionView.SpiritView})과 달리 <b>선명도·마지막 정화 시각·배치 여부·숨김</b>이
 * 실린다.
 *
 * @param spiritDefaultName 기본 이름 ({@link RelicCard#spiritDefaultName()}). 친구에게 보이는 모습에는 싣지 않는다
 * @param clarity        밝기 연출
 * @param lastPurifiedAt 마지막으로 정화(관리 플레이 포함)에 성공한 시각. 도깨비 대사의 "며칠 전에 닦아 줬다" 같은 이력에 쓴다
 * @param position       배치 좌표. 배치하지 않았으면 생략
 */

@JsonInclude(JsonInclude.Include.NON_NULL)
public record ExhibitSpiritView(
        Integer relicId,
        Era era,
        RevealLevel revealLevel,
        String poeticAlias,
        String realName,
        String spiritName,
        String spiritDefaultName,
        Clarity clarity,
        LocalDateTime lastPurifiedAt,
        boolean displayed,
        boolean hidden,
        ExhibitionView.Position position
) {

    public static ExhibitSpiritView of(RelicMaster master, UserRelic owned, Clarity clarity) {
        RelicCard card = RelicCard.of(master, owned);
        return new ExhibitSpiritView(card.relicId(), card.era(), card.revealLevel(),
                card.poeticAlias(), card.realName(), card.spiritName(), card.spiritDefaultName(),
                clarity, owned.getLastPurifiedAt(),
                owned.isDisplayed(), owned.isHidden(),
                owned.isDisplayed() ? new ExhibitionView.Position(owned.getPosX(), owned.getPosY()) : null);
    }
}
