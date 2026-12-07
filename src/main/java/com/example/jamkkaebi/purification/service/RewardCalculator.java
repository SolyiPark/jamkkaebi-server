package com.example.jamkkaebi.purification.service;

import com.example.jamkkaebi.purification.config.DifficultyParams;
import com.example.jamkkaebi.purification.config.PurificationProperties;
import org.springframework.stereotype.Component;

import java.math.BigDecimal;
import java.math.RoundingMode;

/**
 * 한 판의 보상을 계산한다.
 *
 * <p>정성 = 난이도별 클리어 정성(완벽이면 × (1 + 완벽 비율), HALF_UP 반올림) + 보너스 타일 수 × 타일 정성.
 * 보통은 5, 완벽이면 8이다.
 */
@Component
public class RewardCalculator {

    private final PurificationProperties properties;

    public RewardCalculator(PurificationProperties properties) {
        this.properties = properties;
    }

    /**
     * @param perfect 손상 0으로 클리어했는가. 경로(최초·관리)와 관계없다
     */
    public Reward calculate(DifficultyParams params, boolean success, boolean perfect,
                            int bonusJeongseongTiles) {
        if (!success) {
            return Reward.NONE;
        }

        BigDecimal perfectFactor = perfect
                ? BigDecimal.ONE.add(properties.perfectBonusRate())
                : BigDecimal.ONE;

        int jeongseong = round(BigDecimal.valueOf(params.clearJeongseong()).multiply(perfectFactor))
                + bonusJeongseongTiles * properties.bonusTileJeongseong();

        return new Reward(jeongseong);
    }

    private static int round(BigDecimal value) {
        return value.setScale(0, RoundingMode.HALF_UP).intValue();
    }

    /**
     * 정산된 보상.
     *
     * @param jeongseong 얻은 정성
     */
    public record Reward(int jeongseong) {

        public static final Reward NONE = new Reward(0);
    }
}
