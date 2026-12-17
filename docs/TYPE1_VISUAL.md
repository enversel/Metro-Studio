# 4 m 1형 출입구 연결 (선택 에셋)

이 모드는 원본 FBX를 직접 읽지 않는다. [공식 Asset Importer 안내](https://www.paradoxinteractive.com/games/cities-skylines-ii/news/adding-custom-assets)에 따라 **로컬에서 한 번** 등록한다. 에셋 파일은 저장소에 포함하지 않는다.

1. 라이언 → Metro Studio - 4m 출입구 모델 → Type1에서 `MetroExitType1_4m.fbx`와 같은 이름의 BaseColor, Normal, MaskMap, Emissive PNG를 빈 전용 폴더에 둔다. GLB·blend는 가져오지 않는다.
2. 에디터 → Asset Importer에서 Project Root는 상위 폴더, Assets Folder는 전용 폴더, Prefab Preset은 Building으로 설정한다. 장식이나 개별 프롭이 아니라 기둥 간판과 유리를 포함한 **본체 메시**로 가져온다. 유리·야간 발광·마스크 채널과 LOD를 확인한다.
3. 에셋 내부 BuildingPrefab 이름을 정확히 `MetroExitType1_4m`으로 저장한다. 표시명 변경만으로는 부족하다. 지면은 Blender Z=0, 정면은 −Y, 폭은 X축 4 m다. 중심 피벗과 계단 입구 위치를 검토하고 일반 상태에서 보이는 기본 메시를 둔다. 로컬 에셋을 활성화하고 게임을 완전히 재시작한다. 도시에 별도 건물을 배치할 필요는 없다.
4. MetroStudio.Mod.log의 `[exit visual] Type1`은 등록 시 메시 선택 성공, `not loaded`는 이름 또는 로드 순서 문제, `incompatible mesh slots`는 비어 있는 메시·상태 제약·부모 슬롯 불일치를 뜻한다. 실패하면 기존 외형을 사용한다. 실행 중 재교체하지 않는다.
5. 복사한 저장본에서 기존 출입구와 신설 출입구의 선택·회전·확대/축소·주야간·간판·계단과 보행 시작점의 정렬을 확인한다. 평행/수직 양방향 통행, 환승, 저장 후 재시작도 대조한다. 기존 장식과의 겹침, 지면 가림, 선택 범위는 게임 검증이 필요하다.

기존 출입구의 저장용 ID·기능·부지·하위 오브젝트·보행 연결은 유지한다. 4 m는 외형 폭이지 게임 내 부지 폭의 변경이 아니다. 기본 플랫폼과 비교용 B1 역 본체에는 적용하지 않는다.
