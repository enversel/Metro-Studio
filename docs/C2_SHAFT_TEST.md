# C2: 지상 출입구 하나, 두 지하 승강장, 공용 샤프트

실험 브랜치: `luna/c2-shaft-transfer`. `main`의 C1은 변경하지 않았다. 같은 브랜치에서도 -20m 하나와 출구 하나는 기존 C1을 사용한다. 이 시험판은 비교 옵션을 끈 상태에서 지하 -20m, -30m 승강장 두 개와 지정 출구 한 개일 때만 동작한다.

## 빌드

게임을 종료한다. Windows PowerShell에서:

```powershell
cd 'C:\CS2Modding\Metro-Studio'
git fetch origin
git switch --track origin/luna/c2-shaft-transfer
dotnet build
cd UI
npm run build
```

이미 브랜치를 만들었다면 `git switch luna/c2-shaft-transfer`, `git pull --ff-only`를 사용한다. C# 빌드가 실패하면 다음 단계로 가지 않는다. UI 의존성이 없다면 `UI`에서 `npm ci`를 먼저 실행한다.

## 인게임

1. 기존 C1 테스트와 동일한 복제 세이브에서 바닐라 B1 비교 옵션을 둘 다 끈다. 시작 깊이 -20m, 간격 10m, 지상 플랫폼 없음으로 설정한다.
2. 평평한 지면 아래 두 승강장을 **서로 교차**하게 놓는다. 지상 출입구 한 개만 전기·상하수도가 들어오는 직선 도로에 스냅한다. 첫 시험에선 교차 지점을 보도에서 약 40m 이상 떨어뜨려 자동 근접 연결을 구분한다. 계획도 샤프트는 개략도다. 건설 시 실제 접근 마커 위치 및 지형을 기준으로 경사로 방향을 고른다.
3. 건설 후 복선 양 끝의 스냅과 각 층 정차점 선택을 확인한다. 각 층을 서로 다른 노선에 붙이고, 두 노선의 다른 역 사이 연결은 C2 환승만 가능하게 둔다. 예를 들어 수요가 있는 지역 A와 B를 각각 한 노선으로만 연결한다. 지하철은 실제 운행시킨다.
4. 출입구로 승강장 두 곳 모두 접근하는지 확인한다. 그런 다음 **한 시민이 첫 노선에서 내려 지상에 나오지 않고 샤프트를 거쳐 두 번째 노선에 승차하는지** 본다. 두 승강장 탑승객 숫자가 각각 늘어나는 것만으로는 환승 성공이 아니다. 접근 경고와 보도로 직행하는 예외가 있는지도 기록한다.
5. 첫 시도가 통과하면 테스트용으로 저장 후 다시 불러와 노선과 보행을 확인한다. 부분 건설이면 같은 위치에서 재확정하지 말고 시험 전 세이브로 돌아간다.

## 로그

`MetroStudio.Mod.log`의 `[shaft C2]`, `mode=shaft-c2`, `[road probe]`를 보낸다.

- `floor=1/2 owner=True installedUpgrade=True`: 양 층이 동일한 지상 역 본체에 등록됨.
- `entryToUpper / shaft / upperAccess / lowerAccess`: 실제 보행 서브넷 노드로 검사한 구간 도달 여부. 시민 경로 추적의 대체는 아님.
- `independentRail=True`: 두 내장 복선이 서로 노드를 공유하지 않음.
- `lane1/2=street/inside/owned-network/other`: 각 층의 접근 마커가 잡은 차선 종류 확인. `icon ... target=`은 경고가 붙은 실제 대상이다.

샤프트는 엔진이 생성할 수 있는 짧은 **경사 보행 구간과 두 랜딩**으로 시험한다. 수직 엘리베이터 물리나 출입구 메시를 구현한 버전은 아니다. 서로 다른 그룹을 사용해 지상 마커와 각 층 사이의 자동 내부 직결을 막되, 게임의 주변 차선 자동 탐색 자체를 끄지는 않는다. 경고를 삭제하거나 확인 판정을 우회하지 않는다.

### Curb placement and native validation probe

Use a new test copy, not the save used to verify the original C2 build.
On a straight ground road with a sidewalk, the C2 exit frontage targets the
outside of the nearest car lane when a sidewalk is detected between it and
the road's outer edge. Near junctions or without a measurable sidewalk it
falls back to the original road boundary. C1 and the vanilla probe are unchanged.

Try C2 with Anarchy construction disabled first. A refusal is safe: the
native gate still runs, and no objects are committed. Copy the
`[placement check]` and `[shaft C2] preview` lines from that attempt before
retrying with Anarchy. If construction succeeds, check the actual entrance
position, pedestrian path from sidewalk to both floors, and utilities.
