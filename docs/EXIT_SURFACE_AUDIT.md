# 자유 배치 출입구 검증 메모

기준은 [main 714da56](https://github.com/enversel/Metro-Studio/commit/714da56db24ef8bdf507423ca193385bdc8587b3)이다.
이 패치는 새 역의 추가 램프 지상 끝점 고도와 관측만 변경한다.
기존 역 재작성, 세이브 스키마 변경, 도로 스냅, 강제 연결, 소비량·경고 조작은 없다.
C1·C2 정상 세이브는 원본을 보관하고 복사본만 테스트한다.

## 관측과 해석

첨부 MetroStudio.Mod.log 중 group 961786586 기준이다.

| 출입구 | 클릭 중심 XYZ | 회전 | 제출한 램프 지상 끝 XYZ | 지하 끝 Y |
| --- | --- | --- | --- | --- |
| 1 | 1566.396, 280.3051, 365.6432 | 35° | 1567.870, 280.3051, 364.6108 | 274.0051 |
| 2 | 1652.535, 285.2012, 281.2959 | 120° | 1651.635, 285.2012, 279.7370 | 278.9012 |

- 로그 600, 609, 634–642, 660–662행에서 원본 SubwayStation01은 Front, 소비 설정은 전기 5000·물 1000이다.
  이 수치는 실시간 공급량이 아니다. 로컬 램프는 X 약 +1.80, Y 0에서 X −9.20, Y −6.30까지다.
  지상 Pedestrian Access Location과 Y −6.2의 두 Pedestrian Spawn Location은 별개다.
- 1000–1007, 1067–1079, 1110–1113행에서 양쪽 모델 deltaY=0, 건물 도로 없음,
  내부 램프 2개와 지하 구간 19개를 합쳐 21개, exitPaths=2/2, floorPaths=3/3, independentRail=True다.
  별도 자유 경로 0/0은 소유 경로 집계와 다르다. 내부 검사 범위는 램프에서 허브와 승강장까지다.
  1번 이용·환승은 사용자 관측으로 확인됐다. 2번의 경로 선택 이유와 외부 차로 ID는 이 로그에 없다.
- MetroStudioToolSystem.UpdateGhost와 PlaceExit은 실제 히트 XYZ와 각도를 보관한다.
  MakeExitClone은 1번에 역 기능을 남기고 추가 출입구에서 TransportStation을 제거한다.
  선택 창 차이는 의도된 동작이다. PrepareOwnedSubnets는 프리팹 곡선을 각 출입구 기준으로 변환한다.
  StartBuild는 지하 합류를 위해 추가 램프 소유자를 1번으로 바꾸면서 양 끝 고도에 높이 차를 더했다.
  2번은 비고정 지상 끝(parentMesh −1)까지 +4.8961m가 더해진다. 모델 Y와 별도인 네트워크 메타데이터다.
  이번에는 고정 끝만 기존대로 보정한다. 지하 끝 보정 후 약 −1.4039m, 실제 지하 월드 Y는 그대로다.
  이것이 2번 미이용을 설명하는지는 아직 모른다.

## 외부 보행 판정

아래 엔진 근거는 모두 [오래된 공개 미러 5b49a4f](https://github.com/bworthy89/roadmod/tree/5b49a4fc0c572f2b5133df83083ebb4afe2f76a6/New%20folder)에서 확인했다.
현재 설치 버전의 동작이나 API 일치를 보장하지 않는다. 경로와 행 번호는 이 버전에 해당한다.

1. Game.Prefabs/NetInitializeSystem.cs 2063–2091과 NetCompositionHelpers.cs 1687–1718에서
   보행로 고도 한계는 2m이고 2배 이상이면 Elevated 판정이 가능하다. +4.8961m는 4m를 넘는다.
   고도만으로 외부 접속 거부를 확정할 수 없다. Game.Tools/GenerateNodesSystem.cs 901–944에서는
   로컬 연결 탐색에 월드 위치와 높이 범위도 사용한다.
2. Game.Net/ReferencesSystem.cs 342–426, 614–734, 773–785에서 방향, 막다른 끝 여부,
   소유 건물의 접근 방향 등으로 후보를 검증한다. 두 램프가 1번 소유이므로 2번에 대한 방향 필터도 가설이다.
   LaneSystem.cs 637–645, 2178–2184, 3845–3888에서 외부 엣지의 ConnectedNode를 바탕으로
   인도 중간점과 램프 끝에 SideConnection 보행 차로를 만든다.
3. 기존 directlyOnRoad는 전달받은 건물 도로와 마커 차로 소유자의 일치만 셌다.
   도로가 비면 실제 도로 소유 차로를 놓친다. 새 [exit marker]는 실제 소유자를 판별한다.
   [exit surface]는 두 끝 모두 1.25m 이내인 유일한 동일 프리팹 램프를 찾는다.
   지상 노드 ConnectedEdge → 소유자 없는 외부 엣지의 역참조 ConnectedNode →
   램프 지상 차로 끝 PathNode → SideConnection → 외부 보행 차로 중간 키를 검사한다.
   connectedNodeT는 외부 엣지상의 곡선 매개변수다. road=False인 독립 보행로도 검사한다.
   verifiedSideLinks 양수는 해당 구조의 관측이다. 통행 제한, 최종 목적지 도달, 실제 이용은 별도다.
   0 또는 unknown은 미확인이다. 공유 노드, 건물 내부 링크, 다른 소유자의 보행로 등은 누락될 수 있다.
   한 번의 120 UI 프레임 후 관측이므로 도로를 바꾸면 새 역으로 재검사한다.

## 도로와 개별 인입

- Game.Buildings/RoadConnectionSystem.cs 598–637, 1587–1600과
  Game.Prefabs/BuildingInitializeSystem.cs 261–298을 참고한다. m_RoadEdge 및 ConnectedBuilding 역참조,
  도로 경고, 실제 서비스 차량 방문을 각각 기록한다. 전기와 배관이 연결되어도 차량 진입은 별개다.
  현재 역에는 보행망과 선로만 제출한다. 1번은 서비스 소비를 유지하며 별도 인입 노드를 만들지 않는다.
- 전기는 Game.Simulation/ElectricityBuildingGraphSystem.cs 150–176, 206–236, 374–407, 554–580과
  Game.Prefabs/NetInitializeSystem.cs 2385–2410을 참고한다.
  Created 또는 Updated인 일반 Building + ElectricityConsumer + SubNet 또는 InstalledUpgrade가 후보가 된다.
  Temp 및 ServiceUpgrade 자체는 제외된다. 1번 또는 활성 업그레이드의 소유 SubNet에
  ElectricityConnectionData가 있는 저압 노드가 필요하다. 기존 밸브 또는 orphan 판정,
  소비 방향과 용량, 외부 저압망 연결, 노드·밸브·ElectricityBuildingConnection.m_ConsumerEdge까지 확인한다.
  저압 레이어는 프리팹 초기화에서 선택한다. 그래프 쿼리 자체가 저압만 검사하지는 않는다.
- 상하수도는 Game.Simulation/WaterPipeBuildingGraphSystem.cs 129–165, 185–219, 274–322, 462–481에서
  WaterPipeConnectionData의 상수·하수 용량과 밸브 및 외부 관망 연결을 사용한다.
  갱신 쿼리는 취수장, 하수 배출 시설 또는 기존 WaterPipeBuildingConnection을 요구한다.
  평범한 WaterConsumer에 신규 배관 노드만 추가해도 이 진입 조건은 해소되지 않는다.
  현재 게임에서 일반 건물의 최초 연결 생성 경로를 찾기 전까지 구현을 보류한다.
  DispatchWaterSystem.cs 75–131과 AdjustWaterConsumptionSystem.cs 152–166, 226에서
  빈 연결 컴포넌트는 소비 엣지 누락과 도로 공급 경로 제외를 일으킬 수 있다. 임의로 추가하지 않는다.
- [exit intake]는 1번 자체 SubNet 노드만 집계한다. [exit supply]는 120프레임 후부터
  600 UI 프레임마다 최대 31회 기록한다. powerFlow와 freshSewageFlow는 직접 소비 엣지의 흐름이다.
  n/a는 해당 엣지를 못 읽었다는 뜻이다. 도로 공급은 별도로 가능하다. 저장 후 재로드 시 자동 재개하지 않는다.

## 최소 검증

1. 저장소 루트에서 `python3 Tests/verify_core.py`, .NET 8 환경에서 `python3 Tests/verify_exit.py`를 실행한다.
   두 번째는 실제 C# 메서드와 Core를 임시 프로젝트에서 대역으로 검사한다. 게임 ECS를 실행하지 않는다.
   정식 모드 빌드는 게임 도구가 있는 테스트 환경에서 README 순서대로 C# 뒤에 UI를 빌드한다.
   정식 도구는 자동 배포되므로 이 검증에서는 사용자 환경에 배포하지 않았다.
2. 원본과 패치를 같은 빈 테스트 구역, 같은 Anarchy 설정에서 비교한다. B1 비교 옵션은 끈다.
   지하 −20/−30/−40m, 두 지상 끝이 각각 독립적인 인도와 가까운 부지에 배치한다.
   먼저 높이 차 약 +4.9m와 기존 방향을 재현하고 다음에는 평지 또는 출입구 순서를 바꾼다.
   모델 XYZ·각도, 램프 actual·liveElevation·composition, 양쪽 외부 엣지와 보행 차로 ID를 비교한다.
   2번 쪽에만 수요가 있는 보행 구역에서 1번으로 가는 지상 우회로를 분리하고 승차와 하차를 모두 추적한다.
   1번과 독립 보행로 대조군도 확인한다. 1층→3층 지하 환승 및 재로드 뒤 통행을 다시 확인한다.
3. 전기·상수·하수 소비 제한 해제 옵션은 끄고 시뮬레이션을 진행한다. 도로 스냅 비교군과 자유 배치군을 비교한다.
   향후 인입 시험에서는 road=0을 유지하고 수요가 양수일 때 소비 엣지가 유효하며 전력·상수·하수 충족량이
   각각 수요를 여러 공급 주기 동안 충족해야 한다. 대체 공급로를 분리한 뒤 전기, 상수 공급원, 하수 처리원을
   하나씩 끊고 복구해 해당 흐름과 충족량 하락·회복을 확인한다. 공용 배관이면 공급원과 처리원을 따로 제어한다.
   경고 소멸이나 선 모양만으로 합격시키지 않는다. 도로 서비스는 별도로 쓰레기 수거차 방문과 실제 수거를 본다.
4. C1·C2 정상 세이브 복사본에서 로드, 기존 역·출입구·정차·환승, 재저장 후 재시작을 확인한다.
   기존 역은 새 로그 대상이 아니다. 새 역의 기하 변경을 되돌리려면 패치 전 테스트 슬롯을 사용한다.
