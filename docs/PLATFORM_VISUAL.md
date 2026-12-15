# 지하 플랫폼 비주얼 조사 (2026-12-15)

## 결론
바닐라 지하역(SubwayStation01)에는 승강장 메시가 없다. 유일한 메시는
입구 건물(bounds y -6.3..5)이고, 지하 서브오브젝트는 스폰(y=-19)과
정차 마커(y=-20)뿐이다. 선로 서브넷은 그 입구 메시에 부모 연결
(m_ParentMesh=0)돼 있어, 메시를 지운 클론은 지하에서 아무것도
렌더링되지 않는다. 역 전용 선로(Station Middle)로 바꿔도 마찬가지였다
(로그로 적용 확인, 그래도 안 보임).

플랫폼 비주얼은 건물 메시에서 온다:
- SubwayStationElevated01: 메시 151.6x7.6이 플랫폼 본체, Station Middle
  선로 local y=10, 정차/스폰/액세스 y=11, NetObject가
  MiddlePlatform 컴포지션 상태를 설정.
- SubwayStation03/02: 지상역 메시가 플랫폼, 선로는 일반 Double Subway Track.

## 수정
플랫폼 클론 원본을 SubwayStationElevated01로 교체해 지하로 가라앉힌다.
- 메시 0(플랫폼)만 유지, 메시 1(기둥/다리) 제거
- local y>=10 서브오브젝트만 유지 (정차·스폰·액세스·울타리·조명)
- 지상 부품(입구 스폰·바위·가상 기둥·포장) 제거, 로트 1x1, 테라폼 금지
- 건설 원점 오프셋: 깊이 - 10 (선로 local y=+10)
- 보행 지점: 액세스 local (-9.26, 11, -2.65)

## 참고 모드 분석
- Placemaker: 넷은 NetCourse + Upgraded(CompositionFlags) 정의로 발행,
  고가 구간은 CoursePos m_Elevation + ForceElevatedNode/Edge 플래그.
  오브젝트는 ObjectDefinition(m_Elevation 포함).
- ApartmentPlan: 건물 자식 넷/에어리어를 ObjectDefinition과 별도로
  직접 발행(SubmitBuildingChildren). 서브넷 끝점이 메시에 고정
  (m_ParentMesh>=0)이면 지형 재조정(AdjustPosition)을 건너뛰고,
  아니면 지형에 맞춰 다시 깔아버린다. 즉 메시 부모 연결이
  서브넷 높이 유지의 핵심이다.
- 우리 보행 경로는 이미 Tunnel 업그레이드로 발행 중이며 진단 통과.

## 리스크
- Elevated 업그레이드 선로 컴포지션이 지하 뷰에서 렌더링되는지,
  NetObject(MiddlePlatform) 유지가 부작용 없는지 인게임 확인 필요.
- 안 보이면 다음 후보: 서브넷 업그레이드를 Tunnel로 교체,
  또는 플랫폼 메시만 별도 오브젝트로 발행.
