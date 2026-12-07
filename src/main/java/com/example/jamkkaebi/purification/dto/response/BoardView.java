package com.example.jamkkaebi.purification.dto.response;

/**
 * 이번 판의 보드
 *
 * @param threatCount          숨겨진 위협 타일 수
 * @param reinforcedOnShape    목표 형상 안에 넣을 강화 타일 수
 * @param reinforcedOnField    형상 밖 일반 칸에 넣을 강화 타일 수
 * @param helperCount          숨겨진 도움 타일 수
 * @param bonusJeongseongCount 숨겨진 정성 보너스 타일 수
 * @param shapeCount           목표 형상 수
 * @param shapeCellTotal       목표 형상들이 차지하는 칸 수의 합. 실제 모양은 클라이언트가 모양 풀에서 고른다
 * @param scoutLimit           정찰(돋보기) 횟수. 그 시대 건물이 Lv.2 이상이면 관리 플레이에 1을 더한 값이다
 * @param allowedThreatHits    손상도가 가득 차는 위협 타일 수. 기본 3, 그 시대 건물이 있으면 4(모든 경로).
 *                             클라이언트는 보고하는 damage 를 이 값으로 계산한다
 */
public record BoardView(
        long seed,
        int width,
        int height,
        int threatCount,
        int reinforcedOnShape,
        int reinforcedOnField,
        int helperCount,
        int bonusJeongseongCount,
        int shapeCount,
        int shapeCellTotal,
        int tapBudget,
        int scoutLimit,
        int allowedThreatHits
) {
}
