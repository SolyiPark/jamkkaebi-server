package com.example.jamkkaebi.common.policy;

import org.springframework.stereotype.Component;
import tools.jackson.databind.DeserializationFeature;
import tools.jackson.databind.json.JsonMapper;

import java.io.IOException;
import java.io.InputStream;
import java.text.Normalizer;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.regex.Pattern;

/**
 * 금칙어 필터. 닉네임과 도깨비 이름이 <b>함께</b> 쓴다 — 둘 다 친구 목록·요청함·전시관에 노출되므로
 * 기준이 갈리면 한쪽으로 빠져나간다.
 *
 * <p>두 가지를 본다.
 * <ul>
 *   <li><b>운영자 사칭</b> ({@link #FORBIDDEN_WORDS}) — 서버만의 목록.</li>
 *   <li><b>공통 금칙어의 해로운 묶음</b> ({@link #nameGroups()}) — 도깨비 대사를 거르는 공통 금칙어
 *   ({@code tools/unity-npc-generator/Runtime/Resources/Npc/forbidden.json}) 가운데 {@code blocksNames: true} 인 묶음
 *   (욕설·비하·밀어내기·퉁명스러움·위협·낮춰 부르기). 도깨비 쪽(NpcNaming.Usable)도 같은 표시를 읽어, 여기서 저장한 이름은 도깨비가 부른다.
 *   빌드가 그 파일을 그대로 {@value #CATALOG} 로 싣는다(build.gradle) — 사본을 따로 두지 않아 목록이 갈리지 않는다.
 *   이 묶음에 걸리는 이름은 도깨비가 입에 올리지 못하므로(도깨비 이름 짓기 반응) 저장하지 않는다.
 *   날씨·작별 인사·설명문 같은 대사 품질용 묶음은 이름으로는 해롭지 않아 보지 않는다('소나기'는 이름이 된다).</li>
 * </ul>
 */
@Component
public class ForbiddenWordFilter {

    /** 빌드가 싣는 공통 금칙어 파일의 클래스패스 위치. */
    public static final String CATALOG = "policy/forbidden.json";

    private static final Set<String> FORBIDDEN_WORDS = Set.of(
            "관리자", "운영자", "운영팀", "고객센터", "잠깨비운영",
            "admin", "administrator", "gm", "system", "operator"
    );

    // 공통 금칙어 묶음에서 읽은 낱말(공백을 지운 꼴)과 정규식
    private final List<String> commonWords = new ArrayList<>();
    private final List<Pattern> commonPatterns = new ArrayList<>();
    private final Set<String> nameGroups = new LinkedHashSet<>();
    private final String catalogVersion;

    public ForbiddenWordFilter() {
        Catalog catalog = readCatalog();
        for (Group group : catalog.groups() == null ? List.<Group>of() : catalog.groups()) {
            if (group == null || !Boolean.TRUE.equals(group.blocksNames())) {
                continue;
            }
            nameGroups.add(group.id());
            for (String word : group.words() == null ? List.<String>of() : group.words()) {
                String core = removeWhitespace(word);
                if (!core.isEmpty()) {
                    commonWords.add(core);
                }
            }
            for (String pattern : group.patterns() == null ? List.<String>of() : group.patterns()) {
                if (pattern != null && !pattern.isEmpty()) {
                    commonPatterns.add(Pattern.compile(pattern));
                }
            }
        }
        // 표시가 하나도 없으면 시작하지 않는다 — 키 이름이 바뀌어 이름 검사가 조용히 꺼지지 않게
        if (nameGroups.isEmpty() || commonWords.isEmpty()) {
            throw new IllegalStateException("공통 금칙어 " + CATALOG + " 에 이름에 쓰는 묶음(blocksNames: true)이 없다");
        }
        catalogVersion = catalog.contentVersion();
    }

    /**
     * 금칙어가 섞여 있는지 본다.
     *
     * <p>운영자 사칭은 비교 전에 <b>공백·특수문자를 지우고</b> 소문자로 맞춘다 — 그러지 않으면 {@code 관 리 자},
     * {@code a-d-m-i-n} 처럼 사이를 벌린 값이 그대로 통과한다. 부분 일치까지 막는 이유는
     * {@code 관리자입니다} 같은 형태를 잡기 위해서다.
     *
     * <p>공통 금칙어는 도깨비 쪽 필터(NpcLineFilter)와 같은 꼴(공백만 지움)로 보고, 글자 사이에 끼운 부호를 지운 꼴
     * ({@code ㅅ.ㅂ}, 끝 부호가 있어야 하는 {@code 미.쳤냐!} — 끝 부호는 남는다)과 특수문자까지 지운 꼴({@code 바.보}, 전각 글자)로도 본다.
     * 유니코드로 바꿔 쓴 꼴도 맞춘 꼴로 한 번 더 본다: 전각 부호({@code 미쳤냐！}), 첫소리 글자({@code ᄉᄇ}), 자모로 풀어 쓴 글자({@code ㅂ.ㅏ.ㅂ.ㅗ}).
     * 그래서 도깨비 쪽 필터가 이 묶음으로 거르는 이름은 모두 여기서도 걸린다.
     */
    public boolean containsForbiddenWord(String text) {
        if (text == null || text.isBlank()) {
            return false;
        }
        String normalized = normalize(text);
        if (FORBIDDEN_WORDS.stream().anyMatch(normalized::contains)) {
            return true;
        }
        String compact = removeWhitespace(text);
        for (String form : List.of(compact, joinLetters(compact), letters(text), unified(text))) {
            if (form.isEmpty()) {
                continue;
            }
            for (String word : commonWords) {
                if (form.contains(word)) {
                    return true;
                }
            }
            for (Pattern pattern : commonPatterns) {
                if (pattern.matcher(form).find()) {
                    return true;
                }
            }
        }
        return false;
    }

    private String normalize(String text) {
        String decomposed = Normalizer.normalize(text, Normalizer.Form.NFKC);
        return decomposed.toLowerCase(Locale.ROOT).replaceAll("[^a-z0-9가-힣]", "");
    }

    // 도깨비 쪽 필터(NpcLineFilter.Normalize)와 같다: 공백(줄바꿈 포함)을 모두 지운다
    private static String removeWhitespace(String text) {
        if (text == null) {
            return "";
        }
        StringBuilder kept = new StringBuilder(text.length());
        text.codePoints()
                .filter(c -> !Character.isWhitespace(c) && !Character.isSpaceChar(c))
                .forEach(kept::appendCodePoint);
        return kept.toString();
    }

    // 글자 사이에 끼운 부호만 지운 꼴 ('ㅅ.ㅂ' → 'ㅅㅂ', '미.쳤냐!' → '미쳤냐!'). 정규화하지 않는다 — NFKC 는 자음·모음 글자('ㅅ')를 첫소리 글자로 바꿔
    // 아래 글자만 남긴 꼴에서 지워졌고, 그 꼴은 끝 부호까지 지워 끝 부호가 있어야 하는 꼴('미쳤(냐|니)[?!…]')을 놓쳤다 (CodeRabbit 리뷰)
    private static String joinLetters(String text) {
        return INNER_MARKS.matcher(text).replaceAll("");
    }

    private static final Pattern INNER_MARKS = Pattern.compile("(?<=[\\p{L}\\p{N}])[^\\p{L}\\p{N}]+(?=[\\p{L}\\p{N}])");

    // 유니코드로 바꿔 쓴 꼴을 맞춘 꼴 (Copilot 리뷰): NFKC 로 전각 글자·부호를 맞추고('미쳤냐！' → '미쳤냐!' — 끝 부호는 남긴다), 첫소리·가운뎃소리·끝소리 글자
    // (U+1100~, NFKC 가 자모 글자 'ㅅ'도 이것으로 바꾼다)를 자모 글자로 되돌리고('ᄉᄇ' → 'ㅅㅂ'), 글자 사이 부호를 지운 뒤, 자모로 풀어 쓴 글자를 모아 쓴다('ㅂㅏㅂㅗ' → '바보')
    private static String unified(String text) {
        String nfkc = Normalizer.normalize(text, Normalizer.Form.NFKC).toLowerCase(Locale.ROOT);
        return composeJamo(joinLetters(compatibilityJamo(removeWhitespace(nfkc))));
    }

    private static final String CHOSEONG = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private static final String JUNGSEONG = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    // 0번은 받침 없음 — 자리만 채운다
    private static final String JONGSEONG = "\u0000ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";

    // 첫소리(U+1100~1112)·가운뎃소리(U+1161~1175)·끝소리(U+11A8~11C2) 글자를 자모 글자(ㄱ·ㅏ·ㄱ)로
    private static String compatibilityJamo(String text) {
        StringBuilder out = new StringBuilder(text.length());
        for (char c : text.toCharArray()) {
            if (c >= 0x1100 && c <= 0x1112) {
                out.append(CHOSEONG.charAt(c - 0x1100));
            } else if (c >= 0x1161 && c <= 0x1175) {
                out.append(JUNGSEONG.charAt(c - 0x1161));
            } else if (c >= 0x11A8 && c <= 0x11C2) {
                out.append(JONGSEONG.charAt(c - 0x11A8 + 1));
            } else {
                out.append(c);
            }
        }
        return out.toString();
    }

    // 자모 글자로 풀어 쓴 것을 한 글자로 모은다: 자음 + 모음 (+ 뒤에 모음이 오지 않는 자음이면 받침). 모을 수 없는 자모('ㅅㅂ')는 그대로 둔다
    private static String composeJamo(String text) {
        StringBuilder out = new StringBuilder(text.length());
        int i = 0;
        while (i < text.length()) {
            int lead = CHOSEONG.indexOf(text.charAt(i));
            int vowel = i + 1 < text.length() ? JUNGSEONG.indexOf(text.charAt(i + 1)) : -1;
            if (lead < 0 || vowel < 0) {
                out.append(text.charAt(i));
                i++;
                continue;
            }
            int tail = 0;
            if (i + 2 < text.length()) {
                int candidate = JONGSEONG.indexOf(text.charAt(i + 2));
                boolean vowelAfter = i + 3 < text.length() && JUNGSEONG.indexOf(text.charAt(i + 3)) >= 0;
                if (candidate > 0 && !vowelAfter) {
                    tail = candidate;
                }
            }
            out.append((char) (0xAC00 + (lead * 21 + vowel) * 28 + tail));
            i += tail > 0 ? 3 : 2;
        }
        return out.toString();
    }

    // 글자만 남긴 꼴: 사이에 끼운 부호로 빠져나가지 못하게 한다. NFKC 로 전각 글자('ｓｙｓｔｅｍ')를 맞춘다
    private static String letters(String text) {
        String decomposed = Normalizer.normalize(text, Normalizer.Form.NFKC);
        return decomposed.toLowerCase(Locale.ROOT).replaceAll("[^a-z0-9가-힣ㄱ-ㅎㅏ-ㅣ]", "");
    }

    /** 설정·테스트에서 현재 목록을 확인할 수 있게 노출한다. */
    public List<String> words() {
        return FORBIDDEN_WORDS.stream().sorted().toList();
    }

    /** 이름에 쓰는 공통 금칙어 묶음 (blocksNames: true). */
    public Set<String> nameGroups() {
        return Set.copyOf(nameGroups);
    }

    /** 읽은 공통 금칙어의 판 (forbidden.json 의 contentVersion). */
    public String catalogVersion() {
        return catalogVersion;
    }

    private static Catalog readCatalog() {
        try (InputStream in = ForbiddenWordFilter.class.getClassLoader().getResourceAsStream(CATALOG)) {
            if (in == null) {
                throw new IllegalStateException("공통 금칙어 " + CATALOG + " 가 없다 (build.gradle 의 processResources 가 싣는다)");
            }
            return JsonMapper.builder()
                    .disable(DeserializationFeature.FAIL_ON_UNKNOWN_PROPERTIES)
                    .build()
                    .readValue(in, Catalog.class);
        } catch (IOException e) {
            throw new IllegalStateException("공통 금칙어 " + CATALOG + " 를 읽지 못했다", e);
        }
    }

    private record Catalog(String contentVersion, List<Group> groups) {
    }

    private record Group(String id, String label, Boolean blocksNames, List<String> words, List<String> patterns) {
    }
}
