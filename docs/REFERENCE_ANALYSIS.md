# CS2 코드 모드 구조 분석: Parking Lot Tool & Placemaker

분석일: 2026-12-15. 두 레포 모두 GPL-3.0, shallow clone 기준 읽기 전용 분석.
- Parking Lot Tool: https://github.com/KruemelGames/ParkingLotTool (v1.1.4)
- Placemaker: https://github.com/jackwrichards/placemaker (v0.1.0, 미게시 초기 버전)

둘 다 "영역을 그리면 안에 오브젝트를 자동 생성"하는 모드이고, 규모가 크다.
Parking Lot Tool 본체 C# 417파일 약 13만 줄, Placemaker 배포 코드 약 15만 줄.
작은 모드의 참고자료가 아니라 "이 장르의 완성형이 어떤 구조인가"를 보는 자료로 적합하다.

---

## 1. Parking Lot Tool

### 구조
| 위치 | 역할 |
|---|---|
| `Mod.cs`, `Setting.cs` | IMod 진입점, 옵션 (ModSetting) |
| `Geometry/` (136파일) | 레이아웃 계산 코어. `Game.*` 미사용, System+Unity.Mathematics만 → 헤드리스 테스트 가능 |
| `Geometry/Zellen/` (41파일) | 현행 셀 엔진: 볼록 분해, 행 프레임, 셀 기반 배치 |
| `Tools/` (279파일) | ECS 시스템, 도구, 프리팹 생성, 스냅, 진단. 메인 시스템이 partial 127파일 약 5.2만 줄 모놀리스 |
| `UI/` | React 18 + TS + SCSS, webpack. `UI/src/mods/bindings.ts`에 바인딩 245개 집약 |
| `Lang/` | JSON 10개 언어(ko-KR 포함), DLL 옆 느슨한 파일로 배포 |
| `Library/Harmony/` | Harmony 2.2.2 DLL 동봉 (유일한 외부 라이브러리) |
| `Tests/` | 계측 하네스 383파일, 본 빌드에서 제외 |

의존성: NuGet 없음. 공식 툴체인 `Mod.props/Mod.targets` Import + 게임 Managed DLL 직접 참조.
런타임 의존 모드는 아이콘용 Unified Icon Library, Asset Icon Library(+Find It)뿐.

### 진입점과 시스템 등록
`Mod.OnLoad`에서 시스템 약 67개를 단계별로 등록한다.
- ToolUpdate: 메인 도구 + 보조 도구 4종(철거, 차로 교체, 골목 사전건축, 건물 교체)
- UIUpdate: UISystem 4종 + 선택 정보 섹션 3종
- PrefabUpdate: 런타임 프리팹 클론 시스템들 (PrefabInitializeSystem 이전에 삽입)
- Modification/PreTool/PostTool: 생성·정리·지형 보정
- GameSimulation: 경제, 직원, 마이그레이션
Harmony PatchAll은 try/catch로 격리 — 실패해도 핵심 기능은 돈다.

### UI
React 패널 + `UISystemBase` 4개. 그룹명 "ParkingLotTool" 아래 ValueBinding/TriggerBinding 수백 개.
복잡한 상태는 JSON 문자열 바인딩으로 전달. 선택 정보 패널 섹션 override로 요금/직원/편집 섹션 삽입.
csproj가 dotnet build 시 npm build를 함께 돌리고 webpack 실패를 빌드 에러로 승격.

### 핵심 흐름
1. **입력**: `ParkingLotToolSystem : ToolBaseSystem`. 클릭으로 다각형 꼭짓점, 닫으면 진입로 모드.
   이후 꼭짓점/변 드래그, Alt+변 돌출, 점 삽입. 스냅, 곡선 도로 추종.
   모디파이어 키에서 ProxyAction이 마스킹되는 문제를 Mouse.current 원시 입력 병행으로 우회.
2. **레이아웃 계산**: `ParkingGeometry.Build(site, settings)` 순수 기하 함수.
   다각형 → 볼록 셀 분해 → 주차 행/통로/외곽 도로/진입로/표면 링/조닝/가로등 위치 계산.
   백그라운드 스레드(Task.Run)에서 계산, 오버레이+Temp 엔티티로 프리뷰, undo/redo 스냅샷.
3. **엔티티 생성**: 직접 스폰하지 않고 게임 도구 파이프라인 사용.
   `CreationDefinition` + `ObjectDefinition`/NetCourse/AreaDefinition을 Temp로 만들고 Apply로 확정.
   - 주차면: 바닐라 데칼 프리팹 `ParkingLotDecal01` 배치 (데칼이 ParkingLane을 품어 실제 주차 동작)
   - 도로/통로: 보이지 않는 경로 프리팹을 런타임 클론한 자체 프리팹으로 Net 생성
   - 자체 프리팹 클론 패턴: PrefabUpdate 단계에서 바닐라 프리팹 복제·수정 후 `PrefabSystem.AddPrefab` 등록
   - 건축은 단계/포션 단위로 나눠 진행, 중간 저장해도 재개 가능
4. **그룹/소유**: 주차장 영역 엔티티 + 기술적 부모 "캐리어" 2층 구조.
   부품은 바닐라 Owner + SubNet/SubObject/SubArea 버퍼로 매달리고,
   커스텀 직렬화 컴포넌트(`ParkingLotPartRelation`, `ParkingLotCarrierReference`)가 역참조를 세이브에 남김.
   → 클릭 한 번 전체 선택, 불도저 한 번 전체 철거.
5. **삭제/편집/복구**: 편집은 저장된 건축 계획서(`ParkingLotBuildReceipt`: 꼭짓점·진입로·설정 전체)에서 복원.
   고아 부품 수리, 백그라운드 재건축, 구버전 마이그레이션, 데이터 버전 가드(신버전 세이브를 구버전이 열면 편집 비활성화).

### Harmony 패치 (4개, 전부 방어적)
- `ToolRaycastSystem.GetRaycastResult` postfix: 부품 클릭 → 주차장 전체 선택으로 리다이렉트
- `BulldozeToolSystem` prefix: 철거 전 확인창
- 유지비 표시 보정, `VehicleUtils.GetParkingData` prefix: 영역→캐리어 교체
각 패치는 HarmonyPrepare로 대상 존재 확인, 없으면 스스로 빠짐.

### 설정/저장/배포
- 설정: ModSetting, SettingsUI 속성 약 59개. 숨김 속성으로 내부 상태도 영속화.
- 세이브: ISerializable 커스텀 컴포넌트 다수. 핵심은 BuildReceipt(계획서 전체).
- PublishConfiguration.xml은 .gitignore로 제외돼 레포에 없음(저자 로컬). 의존성은 UI/mod.json에 표기.
- 주의: 구독 해지 전 "모든 주차장 제거" 필수, 첫 건축 전 세이브 백업 권장.

---

## 2. Placemaker

### 구조: Core/Game 2층 분리
| 위치 | 역할 |
|---|---|
| `Core/` (402파일) | 엔진 비의존 순수 로직. Game/Colossal/Unity.Entities 미사용. Layers/ 297(생성기), Build/ 38, Tool/ 25, Geometry/ 19 |
| `Game/` (105파일) | ECS·프리팹·도구·UI 바인딩 등 게임 접점 |
| `UI/` | React 18 + TS, tsx 25 + ts 52. stages/(Area/Design/Manage/Review) 단계 화면 |
| `Recipes/*.json` | 레시피 57종 기본 제공 |
| `Tests/`, `suite/` | xUnit 테스트 + 인게임 테스트 시나리오 |
| `Library/Harmony/` | Harmony 2.2.2 동봉 |

의존 모드 없음. 빌드 2종 지원: 공식 툴체인 모드와 독립 모드(net48, 게임 DLL 직접 컴파일).
Burst/Entities 소스 제너레이터를 피해 두 모드가 같은 소스를 컴파일.

### 진입점
`Mod.OnLoad`가 빌드/도구/테스트 스위트 3영역을 각각 try/catch 격리 등록.
프리팹 클론 시스템은 PrefabInitializeSystem 이전, 빌드 서비스는 ToolUpdate,
그룹 레지스트리는 ModificationEnd, 삭제는 PreTool 등 단계 배치가 설계의 핵심.

### UI
React 패널 + `PlacemakerUISystem : UISystemBase`.
값 바인딩은 딱 6개의 `ValueBinding<string>`에 JSON을 실어 보내는 방식(버전 스탬프로 변경 시에만 푸시).
명령은 TriggerBinding 약 50개, 전부 예외 격리 래퍼. 계약은 `UI/src/contract.ts`가 기준.

### 핵심 흐름
1. **영역 입력 5종**: 꼭짓점 그리기, 도시 블록 클릭(도로로 둘러싸인 면 추적), 브러시 페인트,
   도로 노드 순서 클릭(최단 경로로 루프 완성), 블록 내 브러시.
   전부 `AreaShape`(CCW 링 + 경계 접합점)로 수렴. 단계 머신 + 스냅샷 undo(깊이 80).
2. **사이트 캡처**: 주변 도로/장애물/지형/존을 `SiteContext` 스냅샷으로 복사. 생성기는 ECS를 직접 안 만짐.
3. **레이아웃 계산**: 레시피(레이어 조합 트리, JSON) × 레이어 생성기(`IAreaGenerator`, 속성으로 리플렉션 발견 115곳).
   Composer가 하위 영역 분할 + ReservedSpace로 겹침 관리하며 합성.
   나무 배치 예: 지터 그리드 + 공간 해시 최소 거리 + 가장자리 확률 + 노이즈 군집 (Scatter.cs).
   결정적 시드 기반. 워커 스레드에서 계획 실행(취소 토큰, 워치독, 리비전 가드).
4. **계획 산출물** `AreaPlan`: PlannedSurface/PlannedNet/PlannedObject/PlannedArea/테라폼/조닝.
   에셋은 프리팹 이름(AssetRef)으로만 참조.
5. **프리뷰**: 실제 Temp 엔티티 고스트(반투명). Apply는 안 하고 Clear로만 갱신.
6. **엔티티 생성**: BuildService 트랜잭션 상태 기계(준비→테라폼→넷→나머지→검증→소유 로트→Apply→정착→조닝).
   CreationDefinition 계열로 발행, 프레임당 발행 상한 등 프레임 예산 존재.
   핵심 트릭: Apply 직전 Temp에 그룹 태그를 붙이면 영구 엔티티로 승계됨.
   빌드 전용 보이지 않는 도구(BuildToolSystem)가 필요한 이유: 활성 도구의 applyMode만이 Temp 전체의 Apply/Clear를 결정.
7. **그룹/소유**: 빌드 1건 = 그룹 1개. 헤드리스 레코드 엔티티 + 멤버마다 `PlacemakerMember` 태그.
   멤버는 바닐라 최상위 엔티티로 남아 바닐라 도구가 그대로 동작.
   투명 소유 로트 "Placemaker Area" 런타임 프리팹이 선택/삭제 손잡이 역할.
8. **삭제/편집**: 삭제는 PreTool에서 Deleted 표시해 게임의 하위 삭제가 같은 프레임에 따라오게 순서 설계.
   편집은 그룹 영수증(레시피+영역)을 도구로 되돌리고 재빌드 시 기존 그룹 교체.

### Harmony 패치 (2개)
- Raycast postfix: 멤버 클릭 → 그룹으로 끌어올림
- Bulldoze prefix: 그룹 부품 철거 확인
Parking Lot Tool과 사실상 같은 두 패치가 핵심이다.

### 설정/저장/배포
- 설정: ModSetting + ModsData/Placemaker/ 아래 presets.json, defaults.json, 사용자 Recipes/.
- 세이브: 커스텀 컴포넌트 4종 전부 ISerializable 버전-우선 레이아웃.
  그룹 영수증은 바이너리 인코딩(매직 "PMGR", v2)으로 버퍼에 저장, 신버전 세이브를 구버전이 읽어도 추가 바이트 무시.
- PublishConfiguration.xml 있음. ModId 빈 값, AccessLevel Private(미게시), GameVersion 1.6.*, 의존성 없음.
- 크레딧에 ParkingLotTool 등에서 영감/포팅(GPL-3.0) 명시.

---

## 3. 공통 패턴과 차이

### 공통 (이 장르의 정석 골격)
1. **순수 계산 엔진 분리**: 둘 다 게임 타입을 안 쓰는 코어(Geometry/Core)에서 레이아웃을 계산하고,
   게임 층은 계획 산출물을 엔티티로 번역만 한다. 헤드리스 테스트와 백그라운드 스레드 계산이 가능해지는 이유.
2. **도구**: `ToolBaseSystem` 상속, 다각형 꼭짓점 입력, ProxyAction + Mouse.current 병행(모디파이어 마스킹 우회).
3. **생성**: 직접 스폰 금지. `CreationDefinition` + Temp + Apply 파이프라인을 타야 비용 청구, 지형 적응,
   하위 요소 연결 등 게임 규칙이 자동으로 따라온다. 프리뷰도 Temp 고스트.
4. **런타임 프리팹 클론**: PrefabInitializeSystem 이전 단계에서 바닐라 프리팹을 복제·수정해 자체 프리팹 등록.
   세이브가 이름으로 참조하므로 시작 시 무조건 등록.
5. **그룹 소유 + 영수증**: 생성물 전체를 하나의 단위로 묶는 태그/소유 구조와,
   입력(영역+설정)을 세이브에 저장하는 영수증 컴포넌트. 편집·삭제·복구·마이그레이션이 전부 여기서 나온다.
6. **Harmony 최소 사용**: 레이캐스트 리다이렉트 + 불도저 확인, 딱 이 두 부류. 전부 가드+격리.
7. **UI**: React+TS 패널, UISystemBase 바인딩, 선택 정보 섹션 override, JSON 문자열로 복잡한 상태 전달.
8. **방어 설계**: 영역별 try/catch 격리, 데이터 버전 가드, 고아 정리, 구독 해지 전 전체 제거 기능.

### 차이
| | Parking Lot Tool | Placemaker |
|---|---|---|
| 목적 | 주차장 하나를 깊게 (경제·직원·요금·유틸리티까지) | 공원/광장/주차 등 약 30종을 레시피로 넓게 |
| 코어 구조 | Geometry 단일 엔진 + 거대 partial 모놀리스(Tools) | Core/Game 엄격 분리, 레이어 생성기 100여 개 플러그인식 |
| 레이아웃 입력 | 설정 수치(통로 폭, 각도 등) | 레시피 JSON + 레이어 파라미터 |
| 소유 모델 | 영역+캐리어 2층, 부품이 Owner로 매달림 | 멤버 태그 + 헤드리스 레코드, 멤버는 바닐라 독립 엔티티 |
| UI 바인딩 | ValueBinding 수백 개 개별 | JSON 문자열 6개에 상태 전체 |
| 성숙도 | v1.1.4 게시·운영 중, 마이그레이션/복구 완비 | v0.1.0 미게시, 설계 문서와 테스트 스위트 중심 |
| 의존 모드 | 아이콘 모드 2종 | 없음 |

---

## 4. 비슷한 모드를 새로 만들 때 최소 구조 제안

두 모드 모두 10만 줄이 넘으니 그대로 따라가면 안 되고, 골격만 가져오는 게 맞다.

### 최소 구성 (파일 단위)
1. `Mod.cs` — IMod, 시스템 등록, Harmony 격리 설치, 설정 로드
2. `Setting.cs` — ModSetting (키 바인딩, 기본 옵션, 전체 제거 버튼)
3. `Core/Planner.cs` — 게임 타입 없는 순수 계산: 다각형 + 설정 → 배치 계획(위치/각도/프리팹 이름 목록)
4. `Tool/MyToolSystem.cs` — ToolBaseSystem: 꼭짓점 입력, 프리뷰 Temp 발행, Apply/Clear
5. `Build/BuildService.cs` — 계획 → CreationDefinition 발행, Apply 직전 그룹 태그 부착
6. `Groups/GroupComponents.cs` — 멤버 태그 + 영수증(입력 저장) ISerializable 컴포넌트
7. `Groups/Patches.cs` — 레이캐스트 리다이렉트 + 불도저 확인 (HarmonyPrepare 가드)
8. `UI/` — React 패널 1개 + UISystemBase 1개. 상태는 JSON 문자열 바인딩 1~2개로 시작하는 Placemaker 방식이
   바인딩 수백 개 방식보다 유지보수가 쉽다.
9. `Properties/PublishConfiguration.xml` — 처음부터 포함, 의존성 표기 정확히.

### 순서
1. 도구로 다각형 그리기 + 오버레이 프리뷰까지 (엔티티 생성 없이)
2. 순수 플래너로 오브젝트 위치 계산 + Temp 고스트 프리뷰
3. Apply로 실제 생성 + 그룹 태그 + 영수증 저장
4. 그룹 선택/삭제(패치 2종), 편집(영수증 복원 후 재빌드)
5. UI 패널, 설정, 로컬라이제이션
6. 전체 제거 기능과 데이터 버전 필드를 처음부터 넣어둘 것 (나중에 넣으면 구세이브를 못 읽는다)

### 주의점
- **세이브 호환이 최대 리스크**: 커스텀 컴포넌트/런타임 프리팹이 세이브에 남으면 모드 제거 시 소유 구조가 깨진다.
  영수증에 버전 필드, 전체 제거 버튼, 신버전 세이브 가드를 초기부터 설계할 것.
- **패치 깨짐**: 게임 패치마다 도구/레이캐스트 내부가 바뀔 수 있다. Harmony는 최소로, 가드와 격리 필수.
  시스템 등록 단계(UpdateAt/After/Before) 순서가 동작을 좌우하므로 공식 위키의 단계 표를 기준으로 잡을 것.
- **의존 모드**: 아이콘 라이브러리 같은 표면 의존도 사용자에겐 설치 장벽이다. 가능하면 무의존으로.
- **라이선스**: 두 레포 모두 GPL-3.0이라 코드를 가져오면 파생물도 GPL로 공개해야 한다.
  구조만 참고해 새로 쓰는 것과 포팅은 구분할 것. Placemaker가 ParkingLotTool 포팅을 크레딧에 명시한 방식이 모범.
- **프레임 예산**: 큰 영역은 발행 엔티티가 수천 개가 된다. 프레임당 상한과 백그라운드 계획 계산을 처음부터 고려.
- **프리뷰와 실제의 일치**: Temp 고스트와 Apply 결과가 다르면 사용자가 바로 알아챈다.
  계획 산출물을 단일 진실 원본으로 삼고 프리뷰/실제가 같은 계획을 쓰게 할 것.
