# Sturgeon 맵 검증 게임

ai_sturgeon 맵 생성기가 만든 맵을 Unity에 그대로 배치하고, **생성기와 같은 이동 규칙**으로 사람과 봇이 플레이해 검증하는 테스트용 플랫포머입니다.

- 사람 조작은 기본으로 **Mario AI 조작**입니다. Mario AI Framework 사람 플레이 버전(MarioHuman)의 `Mario.java`, `Enemy.java`, `BulletBill.java` 움직임을 그대로 옮긴 연속 물리(`Runtime/Core/ArcadeSim.cs`, 한 칸 16픽셀, 초당 30틱, 화면은 틱 사이를 보간)입니다.
- **M** 키로 **칸 단위 규칙 조작**으로 바꿀 수 있습니다. 모든 움직임이 `ai_sturgeon/sturgeon_core/moves.py`의 플랫포머 이동(Sturgeon 논문·원본 `util_reach.py`와 같음) 25가지 중 하나로 끝나서 "생성기가 갈 수 있다고 한 맵"과 "게임에서 갈 수 있는 맵"이 같은 규칙 위에 있습니다. 봇과 분석은 늘 이 규칙을 씁니다.
- 맵 JSON에 `images`·`tileset`이 있으면 칸마다 생성기가 고른 그림을 그대로 놓아 웹 편집기 결과와 같은 그림이 나옵니다. 없으면 웹 편집기와 같은 색의 단색 블록으로 그립니다.

## 처음 실행

1. `Assets/SturgeonGame/Scenes/SturgeonValidation.unity` 씬을 엽니다(빌드 목록 맨 앞에 들어 있습니다).
2. **Play**. `Assets/StreamingAssets/SturgeonMaps`의 예시 맵(생성기로 만든 글자 맵 6개)부터 불러옵니다.

## 조작

**Mario AI 조작**(기본, MarioHuman과 같은 키):

| 키 | 동작 |
|---|---|
| ← → | 이동. 가속과 관성이 있습니다(걷기 초당 약 10칸, 달리기 약 20칸) |
| S (Space, Z, ↑) | 점프. 누르고 있는 만큼 높이 뜁니다(톡 치면 약 1.6칸, 끝까지 누르면 약 4.2칸). 내려앉기 직전에 누르거나(4틱) 발판에서 걸어 나간 직후에 눌러도(3틱) 뜁니다 |
| A (Shift, X) | 누르고 있으면 달리기(약 2배 빠르고 멀리 뜀) |

플레이어 그림은 `Assets/StreamingAssets/LocalArt/smallmariosheet.png`(Mario AI의 16×16 시트)가 있으면 그것으로 걷기·달리기·점프 그림을 바꿔 가며 그립니다. 저작권 그림이라 이 폴더는 깃에 올리지 않으니, 다른 PC에서는 MarioHuman의 `img/smallmariosheet.png`를 그 자리에 복사하세요. 없으면 기본 그림을 씁니다. 경로는 GameController의 `playerSheet`에서 바꿀 수 있습니다.

적이 해로우면 `E` 칸의 적은 화면에 들어올 때 걷기 시작합니다(벽에 닿으면 돌아서고 구멍에 떨어짐). 위에서 밟으면 없어지며 튀어 오르고, 옆에서 닿으면 집니다. 머리로 친 블록 위의 적도 없어집니다. `B`/`b` 칸이 있으면 대포로 보고 100틱마다 플레이어 쪽으로 총알을 쏩니다(밟을 수 있음). 버섯·꽃·등껍질은 Sturgeon 맵 글자에 없어서 넣지 않았습니다. 이 물리는 달리기 점프로 10칸 넘게 날 수 있어서 Sturgeon 규칙(멀리 점프 옆으로 4칸)보다 너그럽습니다. 생성기 규칙 그대로의 검증은 칸 단위 조작이나 봇으로 하세요.

**칸 단위 규칙 조작**(M 키):

| 키 | 동작 |
|---|---|
| ← → (A D) | 서 있으면 1칸 걷기. 공중이면 그쪽 대각선 아래로 떨어지기 |
| Space (Z, ↑, W) | 점프. 방향 키 없이 누르면 **높이 점프**(위로 4칸, 맨 위에서 방향 키를 누르고 있으면 옆으로 1칸 더), 방향 키와 같이 누르면 **멀리 점프**(4칸 오르며 옆으로 4칸). 길게 누를수록 궤적 끝까지 가고, 떼면 거기서 멈춥니다 |

공통:

| 키 | 동작 |
|---|---|
| M | Mario AI 조작 ↔ 칸 단위 규칙 조작 |
| H | 설명창·메뉴창 접기/펴기(창마다 – 버튼으로도 접힘, 다음 Play에도 기억) |
| R / N / B | 다시 시작 / 다음 맵 / 이전 맵 |
| 1 / 2 / 3 | 경로 재생 봇 / 탐색 봇 / 노이즈 봇 한 판 |
| 4 / 5 | 이 맵 분석 / 그림 비교 |
| E / F / G / T | 적 규칙 바꾸기 / 시작·끝 깃발 / 생성기 경로 / 발자국 |

이동 규칙(칸 기준, 행은 아래로 증가):

- 걷기 (0, ±1): 발밑이 막혀 있어야 함
- 낙하 (1, 0), 대각선 낙하 (1, ±1): 대각선은 바로 아래 칸도 비어 있어야 함
- 점프 궤적 0: (−1,0) (−2,0) (−3,0) (−4,0) (−4,±1)
- 점프 궤적 1: (−1,0) (−1,±1) (−2,±1) (−2,±2) (−3,±2) (−3,±3) (−4,±3) (−4,±4)
- 점프는 서 있을 때만, 궤적의 어느 점에서든 멈출 수 있고, 지나는 칸이 모두 비어 있어야 함
- 열린 칸은 `- E o { }`, 나머지 글자는 모두 막힌 칸(생성기와 같음). 맵 밖으로는 못 나감
- 맨 아래 줄에서 발밑이 없으면 구멍에 빠진 것

적 규칙(E 키): **해로움**(기본)이면 적에게 옆·아래에서 닿으면 죽고 위에서 떨어지면 밟아 없앱니다. **지나감**이면 생성기처럼 적을 빈 칸으로 봅니다. 칸 단위 조작에서는 적이 움직이지 않고, Mario AI 조작에서는 해로울 때만 걷습니다.

## 맵 넣기

읽는 곳(이름순): `Assets/StreamingAssets/SturgeonMaps`, 프로젝트 폴더의 `SturgeonMaps`(에디터만), GameController의 `extraMapsFolder`. 화면의 **맵 파일 열기…**로 아무 파일이나 열 수도 있습니다.

읽는 형식:

- `.lvl`: 한 글자가 한 칸인 글자 맵(웹 편집기 `lvl 저장`, CLI `output/map.lvl`)
- `.json`: CLI `output/map.json`, `/api/generate` 응답, 또는 아래 **sturgeon-map/1**

```
{
  "format": "sturgeon-map/1",
  "width": 32, "height": 14, "seed": 3,
  "tiles":   ["----X---", ...],                // 글자 = 블록 종류
  "legend":  {"X": "ground", "-": "air", ...},  // 글자 → 종류(air ground solid brick item pipe enemy coin start goal)
  "images":  [[0, 0, 5, ...], ...],            // 칸별 그림 번호(생성기 Painter 결과)
  "tileSize": 16,
  "tileset": ["data:image/png;base64,...", ...],// 그림 번호 → PNG
  "path":    [[12, 3], ...],                   // 선택. 생성기 최단 경로
  "params":  {"enemy": 6, "gap": 10, ...},      // 선택. 만들 때 쓴 파라미터
  "difficulty": 4                               // 선택. 난이도 단계
}
```

`path`가 없으면 게임이 같은 규칙으로 최단 경로를 직접 찾습니다(생성기와 칸 단위로 같은 결과, 27장 대조).

### 생성기에서 바로 내보내기

`Tools/sturgeon_export.py`는 ai_sturgeon의 `app.make_map`(웹 편집기와 같은 함수)을 불러 sturgeon-map/1 JSON과 기준 PNG를 프로젝트의 `SturgeonMaps`에 저장합니다. ai_sturgeon 파일은 고치지 않습니다.

```
C:\Myproject\ai_sturgeon\.venv\Scripts\python Tools\sturgeon_export.py --seeds 1-10
C:\Myproject\ai_sturgeon\.venv\Scripts\python Tools\sturgeon_export.py --name hard --cols 48 --count enemy=6 gap=10 item=1 --difficulty 5 --seeds 1-20
```

`--help`로 전체 옵션을 봅니다. 같은 이름의 `.png`는 웹 편집기 `이미지 저장`과 같은 그림입니다.

## 봇과 지표

| 봇 | 하는 일 | 무엇을 검증하나 |
|---|---|---|
| 경로 재생 | 생성기 `path`(없으면 최단 경로)를 그대로 따라감 | 생성기가 확인한 길이 게임에서도 규칙에 맞고 끝까지 가는가 |
| 탐색 | 경로를 모른 채 매번 최단 이동을 찾아감. 적이 해로우면 적을 피하는 길 먼저 | 적까지 고려해도 깰 수 있는가 |
| 노이즈 | 탐색 봇 + 실수(기본 15%: 점프를 한 점 짧게/길게, 낙하 방향 반대로) | 여러 판의 클리어율을 난이도 지표로 |

**4 이 맵 분석**과 메뉴 **Sturgeon > 폴더 일괄 검증…**은 아래 값을 냅니다(CSV는 프로젝트의 `ValidationResults/`).

- 도달성(적 무시 = 생성기가 보장하는 것 / 적 피해서), 최단 이동·점프 수, 경로 위 적 수
- 위험한 선택지: 최단 경로의 각 칸에서 고르면 끝에 못 가게 되는 다른 이동의 수 합
- 막다른 칸 비율: 시작에서 갈 수 있는 칸 중 끝에 못 가는 칸의 비율
- 생성기 경로: 규칙 준수, 이 게임의 최단 경로와 같은지
- 노이즈 봇 클리어율, 실패 원인(구멍/적/막힘)
- 규칙 위반 수(게임이 규칙 밖 이동을 하면 0이 아님. 늘 0이어야 함)
- 그림 일치(맵 옆에 같은 이름 `.png`가 있으면)

사람 플레이와 봇 재생은 한 판마다 `ValidationResults/plays.jsonl`에 한 줄씩 남습니다(결과, 이동·점프 수, 지나간 칸 목록).

명령줄 일괄 검증(에디터를 닫은 상태에서):

```
Unity.exe -batchmode -quit -projectPath C:\Myproject\Mario -executeMethod SturgeonGame.EditorTools.SturgeonMenu.ValidateFromCommandLine -sturgeonMaps C:\Myproject\Mario\SturgeonMaps -sturgeonOut C:\Myproject\Mario\ValidationResults\all.csv -sturgeonNoise 0.15 -sturgeonTrials 100
```

## 그림 일치 검사 (5)

맵 JSON과 같은 이름의 `.png`(웹 편집기 `이미지 저장` 또는 `sturgeon_export.py`가 만든 것)와 비교합니다.

- **데이터**: `tileset` + `images`만으로 합성한 그림. 100%여야 내보낸 데이터가 웹 결과를 온전히 담은 것입니다.
- **씬**: 씬에 놓인 스프라이트를 1칸 = tileSize 픽셀로 카메라 렌더한 그림. Unity 배치가 웹과 같은지 봅니다.

두 그림은 `ValidationResults/<맵>-composed.png`, `-scene.png`로 저장됩니다.

## 맵 자동 배치 툴 (웹 편집기에서 보낸 맵 받기)

맵은 웹 편집기에서 만들고, Unity는 받아서 씬에 깝니다.

1. `C:\Myproject\ai_sturgeon`에서 `python app.py`를 실행해 웹 편집기를 엽니다.
2. Unity 메뉴 **Sturgeon > 맵 자동 배치 툴**을 엽니다. **자동으로 받기**가 켜져 있으면 창이 열려 있는 동안 1.5초마다 서버에 새 맵이 있는지 묻습니다(끄면 **지금 받기**로 받습니다).
3. 웹 편집기에서 조건, 구역, 잠금, AI 챗으로 맵을 만들고 **유니티로 보내기**를 누릅니다. 툴의 **받은 맵** 목록에 들어오고 미리보기가 나옵니다(생성기가 칸마다 고른 그림 그대로, 시작 S·끝 G 깃발과 경로 점은 표시만).
4. **씬에 배치**: 열린 씬에 `Sturgeon Map …` 오브젝트를 만듭니다. **받으면 바로 배치**를 켜면 받자마자 깝니다.
   - `Pictures` Tilemap: 칸마다 생성기가 고른 그림(이웃에 맞춘 연결 그림 포함). 1칸 = 1유닛, lvl의 (행 r, 열 c)는 Tilemap 칸 (c, 행 수 − 1 − r).
   - `Collision` Tilemap + `TilemapCollider2D`: 생성기가 막혔다고 보는 칸(`- E o { }` 밖의 글자).
   - `Start`, `Goal`: 시작·끝 칸 중심.
   - `PlacedMap` 컴포넌트: 맵 데이터(JSON). 스크립트에서 `KindAt(칸)`(땅·벽돌·파이프·적 등), `IsOpen`, `PictureAt`, `TryCellAt(월드 좌표)`로 칸을 물어볼 수 있습니다.
   - 배치하면 바로 **배치 확인**을 해서, 씬의 그림이 생성기 결과와 모든 칸에서 픽셀까지 같은지, 막힌 칸이 lvl과 같은지 상태 줄에 알려 줍니다.
   - 검증 씬에 맵을 배치해 두면 **Play** 했을 때 그 맵부터(배치한 그림 그대로, 같은 자리에서) 플레이합니다. 플레이하는 동안 배치한 맵은 숨기고 게임이 같은 그림을 다시 그립니다. N/B로 폴더의 맵으로 넘어갈 수 있습니다.
   - **이전 배치 바꾸기**를 끄면 이전 맵 아래에 하나 더 깝니다.
   - 타일 그림은 `Assets/SturgeonGenerated/Tiles/<샘플>-<해시>/`에 PNG + Tile 에셋으로 한 번만 만들고 다시 씁니다(점 필터, 압축 없음).
5. **검증**: 검증 게임과 같은 규칙으로 도달 가능 여부, 최단 경로, 생성기 경로가 규칙에 맞는지, 봇 클리어율(실수 15% 봇 100판)을 계산합니다.
6. **게임에서 해 보기**: 맵을 프로젝트의 `SturgeonMaps/`에 JSON + PNG로 저장하고 검증 씬을 열어 그 맵부터 플레이합니다. **JSON 저장…**은 저장만, **JSON 열기…**는 저장해 둔 sturgeon-map/1 JSON을 목록에 넣습니다.

서버는 보낸 맵을 하나만(마지막 것) 메모리에 들고 있습니다. app.py를 다시 켜면 비어 있습니다. 서버가 꺼져 있으면 툴 오른쪽 위에 "연결 안 됨"이 나옵니다.

## 테스트

**Window > General > Test Runner > EditMode**에서 `SturgeonGame.Tests`를 돌립니다(이동 규칙 25개, 생성기 경로와 같은 최단 경로, 점프·낙하·구멍·적 규칙, 파일 읽기).

## 구조

| 폴더 | 내용 |
|---|---|
| `Runtime/Core` | 엔진 의존 없는 C#(`noEngineReferences`): 맵 읽기, 이동 규칙, 최단 경로, 플레이어(칸 단위 `PlayerSim`, Mario AI 물리 `ArcadeSim`), 봇, 지표 |
| `Runtime/Game` | Unity: 배치(`LevelView`), 게임(`GameController`), 그림(`TileArt`), 그림 검사, 기록, 배치한 맵(`PlacedMap`) |
| `Editor` | 메뉴: 폴더 일괄 검증, 명령줄 |
| `Editor/MapTool` | 맵 자동 배치 툴: 서버 연결(`MapServer`), 받은 맵(`MapModel`), 씬 배치·확인(`MapPlacer`), 창(`MapToolWindow`) |
| `Tests/Editor` | EditMode 테스트 |

## 주의

ai_sturgeon의 기본 샘플 그림은 닌텐도 그림입니다. 그 그림이 든 JSON·PNG(`SturgeonMaps/`)와 배치 툴이 만든 타일(`Assets/SturgeonGenerated/`)은 제출물이나 공개 저장소에 넣지 말고, 공개용은 직접 그린 타일로 학습한 맵을 쓰세요. `StreamingAssets`의 예시 맵은 그림 없는 글자 맵입니다. 두 폴더는 `.gitignore`에 들어 있습니다.
