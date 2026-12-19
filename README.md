# 잠깨비 (Jamkkaebi) 서버

**유물에 깃든 도깨비를 돌보는 수집형 힐링 모바일 게임**의 API 서버와 온디바이스 AI NPC 패키지입니다.

| 항목 | 링크 |
| --- | --- |
| 서버 · 온디바이스 AI NPC | 이 저장소 |
| 클라이언트 (Unity) | [SolyiPark/jamkkaebi-client](https://github.com/SolyiPark/jamkkaebi-client) |
| 게임 트레일러 | [Google Drive](https://drive.google.com/file/d/1Lqp20g-SRRA0IZbDEU7Ff9S_ZqsOZAKp/view?usp=drive_link) |
| Android APK | [Google Drive](https://drive.google.com/file/d/15SY-zeKm9p-QLfUkWjFTZetqwgSPXgQ/view?usp=drive_link) |

## 프로젝트 개요

| 항목 | 내용 |
| --- | --- |
| 개발 기간 | 2026.08 ~ 2026.12 |
| 개발 인원 | 3인 |
| 장르 | 수집형 힐링 모바일 게임 |
| 플랫폼 | Android |

## 게임 소개

잠깨비는 삼국·고려·조선 시대의 한국 유물에 깃든 도깨비를 깨우고 돌보는 수집형 힐링 게임입니다.

매일 상자에서 잠든 도깨비를 발견하고, 정화 미니게임으로 깨워 7×7 아이소메트릭 전시관에 배치합니다. 도깨비들은 기기 안에서 도는 AI로 각자의 페르소나와 유저의 플레이 이력에 기반해 말을 걸고, 친구의 전시관을 방문해 서로의 도깨비를 만날 수도 있습니다. 하루 3분의 가벼운 플레이로 유물과 자연스럽게 친해지는 것을 목표로 했습니다.

## 팀 구성 및 역할

| 이름 | 담당 | 주요 수행 내용 |
| --- | --- | --- |
| 박솔이 | 기획 · 아트 · 미니게임 · 클라이언트 UI | 게임 기획, 도깨비·유물·UI 아트 제작, 정화 미니게임 엔진·연출, 작업대·건물 강화, 사운드·진동·튜토리얼, 1~4차 빌드 QA |
| 엄태형 | 클라이언트 아키텍처 · 서버 연동 · 실기기 테스트 | 멀티 씬 셸, 7×7 홈·하우징, 도감, 친구 방문, OAuth 로그인·Keystore, 전체 서버 연동, 실기기 테스트, 최종 보고서 작성 |
| 조은솔 | 백엔드 서버 · 온디바이스 AI NPC | Spring Boot API 서버(14개 컨트롤러)·MySQL·Docker·AWS EC2 배포, 온디바이스 AI NPC 패키지(v0.11.0)와 속도·품질 최적화 |

## 기술 스택

| 영역 | 사용 기술 |
| --- | --- |
| 백엔드 | Java 21, Spring Boot 4.1.1, Spring Security OAuth2 Client(구글·카카오), JJWT 0.12.6, Spring Data JPA, springdoc-openapi(Swagger UI) |
| 데이터베이스 | MySQL 8.4 (테스트는 H2) |
| 온디바이스 AI | `com.jamkkaebi.npc` v0.11.0, LLMUnity 3.0.3, Kanana 1.5 2.1B(Q4_K_M GGUF) |
| 인프라 | AWS EC2(서울), Docker Compose, nginx + Let's Encrypt |

## 저장소 구조

| 경로 | 내용 |
| --- | --- |
| `src/main/java/com/example/jamkkaebi/` | API 서버. 인증(`auth`), 사용자(`user`), 상자(`box`), 작업대·유물·건물(`workbench`·`relic`), 정화(`purification`), 도감(`codex`), 전시관(`exhibition`), 친구·요청·차단(`friend`), 공통 설정(`common`·`global`) |
| `src/test/` | JUnit 5 + Spring Security Test + H2 테스트 |
| `db/` | 운영 기준 스키마(`schema_baseline.txt`)와 수동 마이그레이션 SQL(`manual/`) |
| `tools/unity-npc-generator/` | Unity용 도깨비 대사 생성 패키지 `com.jamkkaebi.npc`. 규칙 기반 생성기, SLM 생성기, 출력 검사기, 페르소나·기본 대사·금칙어 데이터 |
| `tools/npc-prompt-test/` | PC의 LM Studio로 도깨비 프롬프트를 시험하는 Python 스크립트 |
| `tools/server-check/` | 실기기 없이 소셜 로그인 후 배포 서버를 점검하는 PowerShell 스크립트 |

- 컨트롤러는 14개(헬스체크·개발용 토큰 포함)이며, 운영 환경에서는 개발용 토큰(`DevTokenController`)을 뺀 13개가 동작합니다.
- 닉네임·도깨비 이름 금칙어는 빌드할 때 NPC 패키지의 `forbidden.json`을 그대로 실어, AI 대사 금칙어와 같은 원본을 씁니다.
- 클라이언트는 NPC 패키지를 Git 태그로 참조합니다(`...jamkkaebi-server.git?path=/tools/unity-npc-generator#npc-v0.11.0`). 패키지를 고치면 `package.json`의 버전과 태그를 함께 올립니다.

## 실행 방법

1. JDK 21과 MySQL을 준비합니다.
2. `.env.example`을 `.env`로 복사하고 구글·카카오 OAuth 키, `JWT_SECRET`(32바이트 이상), DB 접속 정보를 채웁니다. `.env`는 커밋하지 않습니다.
3. 서버를 띄웁니다. 개발 중에는 `dev` 프로파일을 켜면 Swagger UI와 인증 디버그 로그가 켜집니다.

```bash
./gradlew bootRun --args='--spring.profiles.active=dev'
```

4. 테스트는 H2로 돌며 MySQL이 필요 없습니다.

```bash
./gradlew test
```

### 배포

- `Dockerfile`이 JAR를 빌드해 JRE 이미지로 실행합니다. 운영은 EC2에서 Docker Compose로 API 서버·MySQL·nginx를 띄우고, nginx가 HTTPS를 처리합니다.
- 운영 DB는 `ddl-auto: validate`로 동작하므로 스키마를 바꿀 때는 `db/manual/`의 SQL을 배포 전에 적용합니다. `SchemaMigrationGuardTest`가 엔티티의 표·컬럼이 기준 스키마나 수동 SQL 중 한 곳에서 만들어지는지 검사합니다.
