package com.example.jamkkaebi.common.policy;

/**
 * 다른 사용자 화면에 그대로 그려지는 이름(닉네임, 도깨비 이름)에 쓸 수 없는 글자.
 *
 * <p>이름은 친구 목록·추천·전시관 방문 화면에 나온다. 줄바꿈 같은 제어 문자는 남의 화면에서 줄을 깨고,
 * 꺾쇠({@code <}, {@code >})는 클라이언트의 글자 서식 태그로 해석돼 굵기·크기·색을 바꾼다.
 * 길이와 금칙어만 보면 둘 다 통과하므로 글자 종류를 따로 막는다.
 *
 * <p>닉네임과 도깨비 이름이 같은 기준을 쓰도록 한곳에 둔다.
 */
public final class NameCharacters {

    private NameCharacters() {
    }

    /** 이름에 쓸 수 없는 글자가 하나라도 있는지. */
    public static boolean containsDisallowed(String text) {
        return text != null && text.codePoints().anyMatch(NameCharacters::isDisallowed);
    }

    /**
     * 쓸 수 없는 글자를 뺀다. 사용자가 고른 값이 아니라 거절할 수 없는 이름(소셜 닉네임)에 쓴다.
     * 제어 문자는 낱말이 붙지 않게 공백으로 바꾸고, 꺾쇠는 지운다.
     */
    public static String strip(String text) {
        StringBuilder kept = new StringBuilder(text.length());
        text.codePoints().forEach(codePoint -> {
            if (isBreakOrControl(codePoint)) {
                kept.append(' ');
            } else if (!isAngleBracket(codePoint)) {
                kept.appendCodePoint(codePoint);
            }
        });
        return kept.toString();
    }

    private static boolean isDisallowed(int codePoint) {
        return isAngleBracket(codePoint) || isBreakOrControl(codePoint);
    }

    private static boolean isAngleBracket(int codePoint) {
        return codePoint == '<' || codePoint == '>';
    }

    /** 탭·줄바꿈 같은 제어 문자와 유니코드 줄·문단 구분자. */
    private static boolean isBreakOrControl(int codePoint) {
        int type = Character.getType(codePoint);
        return type == Character.CONTROL
                || type == Character.LINE_SEPARATOR
                || type == Character.PARAGRAPH_SEPARATOR;
    }
}
