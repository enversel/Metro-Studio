# Metro Studio 로컬라이제이션 용어집

10개 언어(en-US, de-DE, es-ES, fr-FR, ja-JP, ko-KR, pl-PL, pt-BR, ru-RU, zh-HANS)
번역 준비용 지하철 용어 분석. 2026-12-15 웹 검색으로 현지 운영기관·안내 표기를
확인했다. **[확인]** = 검색으로 직접 확인, **[제안/추측]** = 현지 용법을 UI에
응용한 제안으로 출시 전 대조 필요. CS2 본편 공식 번역 문자열은 확인하지 못했으므로
본편 용어와 맞출 때는 게임 내 표기를 따로 대조할 것.

## 0.1.0 적용 범위

`Lang/`의 10개 파일을 게임 언어에 맞춰 불러온다. 툴바, 건설 오버레이,
검증·안내 문구와 모드 옵션이 대상이며, 선택 에셋의 간판 텍스처는 대상이
아니다. 번역이 누락되면 영어를 사용한다. 고도는 지표면 기준 음수로
표시하고, 회전 각도는 게임 로케일로 포맷한다. 폴란드어/러시아어의
승강장·출구 카운터에는 단수·소수 복수·기타 복수를 적용한다.

번역을 수정한 뒤 `npm --prefix UI ci`와
`node Tests/verify_localization.cjs`로 키·자리표시자·수량 표기를 확인한다.
자동 검증과 별도로, 실제 게임에서 언어를 바꿔 UI의 줄바꿈과 폰트를 확인한다.

## 공통 원칙

- 지하철을 부르는 말은 언어마다 고유 표현이 따로 있다. "지하+철도" 직역 금지.
  (Monday를 Moon day로 옮기면 안 되는 것과 같다)
- 번호 출구는 한국·프랑스·러시아·일본·중국에서 현지 관행과 맞지만,
  미국·독일·스페인·브라질은 거리명/접근구명으로 구분하는 게 관행이라
  번호 라벨은 모드 고유 시스템으로 읽힌다. 설명문에 의도를 밝히면 어색함이 준다.
- 깊이는 부호 방식(고도 -20m)과 양수 방식(깊이 20m) 중 하나로 통일.
  "-20m 깊이"식 혼합 금지. 유럽 언어는 깊이를 양수로, 층수를 음수로 쓴다.
- 숫자 포맷은 하드코딩하지 말고 로케일 포매터로 처리.
  소수점·천 단위·단위 띄어쓰기가 언어마다 다르다.
- pl-PL, ru-RU는 숫자 뒤 명사 형태가 바뀌므로 수량별 복수형 분기 필요.

## 핵심 용어 대조표

| 한국어 | en-US | de-DE | es-ES | fr-FR | ja-JP | ko-KR | pl-PL | pt-BR | ru-RU | zh-HANS |
|---|---|---|---|---|---|---|---|---|---|---|
| 지하철 | Subway | U-Bahn | metro | métro | 地下鉄 | 지하철 | metro | metrô | метро | 地铁 |
| 역 | station | U-Bahn-Station | estación | station de métro | 駅 | 역 | stacja metra | estação | станция метро | 地铁站 |
| 승강장 | platform | Bahnsteig | andén | quai | ホーム | 승강장 | peron | plataforma | платформа | 站台 |
| 섬식 | island platform | Mittelbahnsteig | andén central | quai central | 島式ホーム | 섬식 승강장 | peron wyspowy | plataforma central | островная платформа | 岛式站台 |
| 상대식 | side platforms | Seitenbahnsteige | andenes laterales | quais latéraux | 相対式ホーム | 상대식 승강장 | perony boczne | plataformas laterais | боковые платформы | 侧式站台 |
| 출구 | exit | Ausgang | salida | sortie | 出口 | 출구 | wyjście | saída | выход | 出口 |
| 3번 출구 | Exit 3 | Ausgang 3 | Salida 3 | Sortie 3 | 3番出口 | 3번 출구 | Wyjście nr 3 | Saída 3 | Выход № 3 | 3号出口 / A出口 |
| 환승 | transfer | Umstieg | transbordo / correspondencia | correspondance | 乗り換え | 환승 | przesiadka | integração / transferência | пересадка | 换乘 |
| 노선 | line | Linie (U1) | línea | ligne | 路線 / ~線 | 노선 / ~호선 | linia (M1) | linha | линия | 线路 / ~号线 |
| 개찰구 | fare gate | Bahnsteigsperre | tornos | portillon | 改札 | 개찰구 | bramki biletowe | bloqueios / catraca | турникет | 闸机 |
| 대합실 | mezzanine / concourse | Verteilerebene | vestíbulo | salle des billets | コンコース | 대합실 | hala odpraw | mezanino de distribuição | вестибюль | 站厅 |
| 확정/건설/취소 | Confirm/Build/Cancel | Bestätigen/Bauen/Abbrechen | Confirmar/Construir/Cancelar | Confirmer/Construire/Annuler | 確定/建設/キャンセル | 확정/건설/취소 | Potwierdź/Zbuduj/Anuluj | Confirmar/Construir/Cancelar | Подтвердить/Построить/Отмена | 确定/建造/取消 |

## 숫자·단위 표기

| 언어 | 소수점 | 천 단위 | 단위 띄어쓰기 | 예 |
|---|---|---|---|---|
| en-US | 점 | 쉼표 | 정식은 띄움, 게임 UI는 붙임도 흔함 | 1,250.5 / -20m |
| de-DE | 쉼표 | 점 또는 공백 | 필수 | 1.250,5 / −20 m |
| es-ES | 쉼표 | 점 | 띄움 | 1.234.567,89 / 88,5 m |
| fr-FR | 쉼표 | 공백 | 띄움, 콜론 앞도 공백 | 1 250,5 / Profondeur : 20 m |
| ja-JP | 점 | 쉼표 | 붙임 | 3番出口 / 深さ20m |
| ko-KR | 점 | 쉼표 | 둘 다 허용, UI는 붙임 권장 | 3번 출구 / -20m |
| pl-PL | 쉼표 | 공백 | 띄움 | 31 087 m² / 142,5 m |
| pt-BR | 쉼표 | 점 | 띄움 | 6.045 m² |
| ru-RU | 쉼표 | 공백 | 띄움 | 46,5 м |
| zh-HANS | 점 | 쉼표 | 붙임 | 3号出口 / -20米 |

## 언어별 특징

### en-US
- CS2 영문판은 Metro가 아니라 **Subway** (Subway Yard, Underground Subway Station) [확인].
  모드명 Metro Studio는 브랜드로 유지, 내부 UI는 subway로 통일 제안.
- 대합실 ≠ waiting room(대기실). **mezzanine**(뉴욕식 분배층) 또는 concourse.
- 개찰구: 유리 패널형 **fare gate**, 회전식 turnstile. 한국식은 fare gate.
- 환승역은 transfer station (interchange는 영국식). 번호 노선은 Line 2.
- 출구 번호 관행이 없어 Exit 3은 고속도로 출구처럼 들릴 수 있다 [제안: 설명문에 numbered exits 명시].
- 어순: Exit 3, Platform 2, 2 platforms. "the third exit"는 세 번째로 만나는 출구라 뜻이 다르다.

### de-DE
- **die U-Bahn**. Metro라고 하면 메트로버스/도매업체를 떠올린다. 노선은 U1, U2 붙임.
- 승강장 ≠ Plattform. **Bahnsteig**, 선로 번호는 Gleis 2. "플랫폼 2개" = 2 Bahnsteige.
- 역 위계: 큰 역·환승역 U-Bahnhof / Umsteigebahnhof, 일반 정거장 U-Bahn-Station.
- **개찰구가 독일에 없다** (개방형 시스템, 검표는 차내). 넣으면 외국식 설비로 보인다.
  용어는 Bahnsteigsperre / Zugangskontrolle.
- 대합실 단일 대응어 없음: 분배층 **Verteilerebene**, 중간층 Zwischengeschoss, 매표홀 Schalterhalle.
- 출구는 베를린 기준 문자(A, B, C)+거리명 구분. Ausgang 3은 모드 고유 시스템.
- Ausfahrt는 차량 진출로라 금지. 복합명사가 길어 라벨 폭 30% 여유 필요.
- 깊이: in 20 m Tiefe, 층은 Ebene −2. 서수는 3. Ausgang.

### es-ES (마드리드 기준)
- **el metro**, 지상 출입구는 **boca de metro** ("지하철 입"이라는 고유 표현).
- 승강장 = **andén** (plataforma는 일반 플랫폼). 환승 안내 표지는 **correspondencia**,
  행위 자체는 transbordo. estación de transferencia는 어색하다.
- 대합실 **vestíbulo** (sala de espera는 대기실). 개찰구 **tornos**.
- 출구는 번호보다 vestíbulo 이름+acceso 이름+주소로 구분. Salida 3은 UI 단순화.
- 깊이: a 20 metros de profundidad, 층은 nivel -1. "플랫폼 2개" = 2 andenes (복수에서 강세 소멸).

### fr-FR (파리 기준)
- **le métro**. 역은 station de métro (gare는 간선철도역이라 과장).
- 승강장 ≠ plateforme. **quai**, 선로는 voie. 섬식 quai central.
- **출구 번호제가 현지 관행과 정확히 일치**: Sortie 1, 2, 3… 접근 지점은 accès n° 1,
  지상 입구 구조물은 bouche de métro.
- 환승 ≠ transfert(송금/파일 전송). **correspondance**, 환승 통로 couloir de correspondance.
- 개찰구 **portillon**, 검표기 valideur, 승차권은 titre de transport.
- 대합실 salle des billets / salle de distribution.
- 깊이: quai à 20 m de profondeur, niveau −2. 확정 버튼 Confirmer/Valider.

### ja-JP
- **地下鉄**가 일반명사. メトロ는 사업자 브랜드(東京メトロ). 노선은 이름+線 (銀座線, 丸ノ内線).
- 승강장 **ホーム**, 선로 번호 1番線, 타는 곳 1番のりば. 구조는 島式1面2線 / 相対式2面2線.
- 출구 **3番出口** 기본형. 도쿄는 A1, B2식, 오사카 1A, 1B식, 삿포로·나고야는 숫자만.
- 환승 乗り換え, 안내판 축약 乗換 (乗換駅, 乗換改札). 개찰 **改札**, 대합실 **コンコース**
  (待合室은 대기실이라 틀린다).
- 방면(新宿方面)과 행선지(新宿行き), 상·하행 上り/下り 구분. 非常口는 비상구 전용.
- 숫자·단위 붙임: 3番出口, 深さ20m. 층은 地下2階.

### ko-KR
- **지하철** 일상어, 도시철도는 행정 용어, 전철은 지상 포함 광역망. 노선은 번호+**호선** 고유 표현.
- 승강장 공식 표기, 구조는 섬식 승강장 1면 2선. 개수는 "플랫폼 2개"보다 **승강장 2면**.
- 출구 **3번 출구**, 시설은 출입구로 세고 번호는 역 전체에서 이어 붙인다 (홍대입구역 1~9번).
- 대합실/맞이방 병존, 유저에게는 대합실이 익숙. 깊이는 심도(선로 기준), 층은 지하 2층.
- 방면/행 구분, 순환선은 내선/외선순환이라 상·하행으로 바꾸면 틀린다.
- 띄어쓰기: 3번 출구(번 뒤 띄움), 2호선(붙임), -20m 붙임 권장.

### pl-PL (바르샤바 기준)
- **metro**, 격변화: linie metra, stacja metra. kolej podziemna 직역은 안내 용어가 아니다.
- 승강장 **peron**, 섬식 peron wyspowy. 승강장 수와 가장자리(krawędź peronowa) 수를 구분한다.
- 환승 **przesiadka**, 환승역 stacja przesiadkowa, 허브 węzeł przesiadkowy. 노선 linia M1, M2.
- 개찰구 **bramki biletowe**, 대합 홀 **hala odpraw**, 중간층 **antresola** (poczekalnia는 대기실).
- 출구 번호 개념 있음: **Wyjście nr 3**.
- 깊이: peron na głębokości 19 m, 층은 poziom -1.
- **복수형 분기 필수**: 1 peron / 2–4 perony / 5+ peronów, 1 wyjście / 2 wyjścia / 5 wyjść.
- 전치사 뒤 격 변화: do linii M2, na głębokości 12 m.

### pt-BR (상파울루 기준)
- **metrô** (악센트 없는 metro는 pt-PT 표기라 피한다). 지하역 estação enterrada가 현지 공식 문구.
- 승강장은 스페인어와 달리 **plataforma**가 정식 용어. andén 규칙을 가져오면 안 된다.
- 환승 핵심어는 **integração**, 구어 baldeação. 개찰구 공식 **bloqueios**, 기기는 catracas.
- 대합실 **mezanino de distribuição** (sala de espera는 대기실). 유료구역 área paga.
- 출구는 번호보다 acesso A/B, 거리명 구분. 노선은 번호+색상: Linha 1–Azul, Linha 3–Vermelha.
- 깊이: a 20 metros de profundidade [제안: 문장 형식].

### ru-RU (모스크바 기준)
- **метро** (격변화 없음: станция метро), 정식 명칭 метрополитен. подземка는 구어라 UI 부적합.
- **출구 번호가 강하게 제도화**: 환승 허브 전체를 관통하는 сквозная нумерация выходов.
  한국식 1~8번 출구와 가장 가깝다. 표기 **Выход № 3**.
- 환승 행위 **пересадка**와 환승 통로 **переход**를 섞으면 안 된다.
- 대합실 **вестибюль** (зал ожидания는 대기실), 중앙홀 центральный зал.
- 깊이 제원 용어는 **глубина заложения** (예: 42 м). 얕은/깊은 역은
  станция мелкого/глубокого заложения. 역명은 «Спортивная»처럼 «» 따옴표.
- **복수형 분기 필수**: 1 платформа / 2–4 платформы / 5+ платформ,
  1 метр / 2 метра / 5 метров / 21 метр.

### zh-HANS (중국 본토 기준)
- **地铁**가 본토 표준어 (국가 표준 GB/T 50833-2012). 地下铁로 풀면 직역투.
  상위 개념은 轨道交通. 노선은 1号线, 일반명사는 线路.
- 승강장 **站台** (月台는 홍콩·대만 용어라 지역이 틀린다). 섬식 岛式站台, 상대식 侧式站台.
- 출구는 영자가 앞: **A出口, A1口** (出口A라고 하면 틀린다). 베이징은 A=북서, B=북동,
  C=남동, D=남서 순. 상하이처럼 숫자 출입구 방식도 있다.
- 환승 **换乘** (转乘은 대만). 개찰 기계 **闸机**, 대합실 **站厅**, 층은 站厅层/站台层,
  운임구역 付费区/非付费区.
- 进站/出站(개찰 통과)와 出入口(지상 시설)를 섞으면 안내가 꼬인다. 安全出口는 비상구 전용.
- 개수는 양사 필요: 2个站台. 층은 地下二层 또는 B2层. 간체 강제 (铁·线·站·换·闸·厅·层·号).

## 번역 적용 결정 포인트

1. en-US 내부 용어는 Metro가 아닌 Subway로 CS2 본게임과 맞추고, 모드명만 Metro Studio 유지.
2. 번호 출구는 fr-FR, ru-RU, ja-JP, zh-HANS, ko-KR에서 현지 관행과 맞고,
   en-US, de-DE, es-ES, pt-BR에서는 한국식 시스템임을 설명문에 명시.
3. 개찰구는 de-DE에서 이질적 설비이므로 기능 중심 표기 (Bahnsteigsperre/Zugangskontrolle).
4. 깊이 슬라이더는 고도 방식(-20m) 또는 양수 깊이 방식 중 하나로 전 언어 통일.
5. pl-PL, ru-RU는 수량별 복수형 문자열 분기, de-DE는 라벨 폭 여유 확보.
6. 기준 언어 ko-KR + en-US를 원본으로 두고 나머지 8개는 번역본으로 생성.
   자리표시자 문장은 어순이 바뀌어도 통째로 번역 가능한 키로 만들 것.

## 주요 출처 (검색 확인분)

- CS2 영문 용어: https://dotesports.com/general/news/how-to-build-an-underground-metro-in-cities-skylines-2
- 독일 Bahnsteig/Verteilerebene/개찰구 폐지: https://de.wikipedia.org/wiki/U-Bahnhof_Rotes_Rathaus , https://de.wikipedia.org/wiki/Bahnsteigsperre
- 파리 Sortie 번호제·portillon: https://www.ratp.fr/visite-paris/francais/guide-voyageur/metro-rer
- 마드리드 안내: https://www.metromadrid.es/es/guia-de-uso-de-metro-en-lectura-facil
- 상파울루 역 설명: https://www.metro.sp.gov.br/sua-viagem/linhas-estacoes/linha-1-azul/estacao-paraiso/
- 바르샤바 환승역 안내: https://um.warszawa.pl/-/nowe-oznaczenia-na-stacji-przesiadkowej-metra-swietokrzyska
- 모스크바 출구 번호: https://www.mos.ru/news/item/156188073/
- 일본 출구번호 체계: http://ja.wikipedia.org/wiki/出口番号
- 중국 국가표준 용어: https://www.yuanlin8.com/guifan/guihua/8c88e017.html
- 베이징 출입구 A~D 규칙: https://www.beijing.gov.cn/gate/big5/www.beijing.gov.cn/gongkai/cbqgjyta/201804/t20180418_1839907.html
