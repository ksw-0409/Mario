# Sturgeon 맵 검증 게임

ai_sturgeon 맵 생성기가 만든 맵을 Unity에 그대로 배치하고, **생성기와 같은 이동 규칙**으로 사람과 봇이 플레이해 검증하는 테스트용 플랫포머입니다.

- 조작은 칸 단위입니다. 모든 움직임이 `ai_sturgeon/sturgeon_core/moves.py`의 플랫포머 이동(Sturgeon 논문·원본 `util_reach.py`와 같음) 25가지 중 하나로 끝납니다. 물리 엔진을 쓰지 않으므로 "생성기가 갈 수 있다고 한 맵"과 "게임에서 갈 수 있는 맵"이 같은 규칙 위에 있습니다.
- 맵 JSON에 `images`·`tileset`이 있으면 칸마다 생성기가 고른 그림을 그대로 놓아 웹 편집기 결과와 같은 그림이 나옵니다. 없으면 웹 편집기와 같은 색의 단색 블록으로 그립니다.

## 처음 실행

1. Unity 메뉴 **Sturgeon > 검증 씬 만들기**. `Assets/SturgeonGame/Scenes/SturgeonValidation.unity`가 만들어지고 빌드 목록 맨 앞에 들어갑니다.
2. **Play**. `Assets/StreamingAssets/SturgeonMaps`의 예시 맵(생성기로 만든 글자 맵 6개)부터 불러옵니다.

## 조작

| 키 | 동작 |
|---|---|
| ← → (A D) | 서 있으면 1칸 걷기. 공중이면 그쪽 대각선 아래로 떨어지기 |
| Space (Z, ↑, W) | 점프. 방향 키 없이 누르면 **높이 점프**(위로 4칸, 맨 위에서 방향 키를 누르고 있으면 옆으로 1칸 더), 방향 키와 같이 누르면 **멀리 점프**(4칸 오르며 옆으로 4칸). 길게 누를수록 궤적 끝까지 가고, 떼면 거기서 멈춥니다 |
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

적 규칙(E 키): **해로움**(기본)이면 적에게 옆·아래에서 닿으면 죽고 위에서 떨어지면 밟아 없앱니다. **지나감**이면 생성기처럼 적을 빈 칸으로 봅니다. 적은 움직이지 않습니다.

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

## 맵 자동 배치 툴 (생성기 서버에 연결)

Unity 안에서 ai_sturgeon 생성기로 맵을 만들고 바로 씬에 깝니다. 웹 편집기 화면을 Unity 창으로 옮긴 것이고, 같은 서버 주소(`/api/generate`, `/api/chat` 등)를 같은 요청으로 부릅니다. ai_sturgeon은 고칠 필요가 없습니다.

1. `C:\Myproject\ai_sturgeon`에서 `python app.py`를 실행합니다(브라우저가 열려도 닫아도 됩니다. 서버는 `http://127.0.0.1:8765`).
2. Unity 메뉴 **Sturgeon > 맵 자동 배치 툴**. 창이 열리면 서버에 붙어 기본 샘플(`samples` 폴더의 이미지 + lvl)을 불러옵니다. 위쪽 **샘플** 버튼으로 다른 이미지 + lvl을 고를 수 있습니다.
3. 왼쪽 **조건** 탭에서 맵 길이, 난수 번호, 타일 수(아이템·구멍·벽돌·파이프·쌓인 땅·적, "자동"이면 생성기가 정함), 플랫폼 규칙, 시작 안전 구역을 정하고 **맵 만들기**. 조건을 안 바꾸고 다시 누르면 난수 번호가 1 올라가 다른 맵이 나옵니다.
4. 미리보기는 생성기가 칸마다 고른 그림 그대로입니다(웹 편집기와 같음, 시작 S·끝 G 깃발과 경로 점은 표시만).
   - 미리보기를 **끌면** 구역을 고릅니다. 그 상태로 만들면 그 구역만 다시 만듭니다. Esc나 **선택 해제**로 풉니다.
   - **이 구역 잠그기**: 고른 곳을 고정하고, 다음부터는 나머지만 다시 만듭니다(8곳까지, 왼쪽 목록에서 풀기).
   - ◀ ▶ 로 만든 맵을 오가고, **삭제**로 지웁니다.
5. **AI 챗** 탭: "더 어렵게 해줘", "구덩이가 큰 맵" 같은 말을 보내면 AI가 조건을 바꾸고 맵을 만듭니다. 바뀐 값이 목록으로 나오고 **되돌리기**로 되돌릴 수 있습니다. (ai_sturgeon의 `.env` API 키나 PC의 Claude Code 로그인이 필요합니다. 웹 편집기와 같습니다.)
6. **씬에 배치**: 열린 씬에 `Sturgeon Map …` 오브젝트를 만듭니다.
   - `Pictures` Tilemap: 칸마다 생성기가 고른 그림(이웃에 맞춘 연결 그림 포함). 1칸 = 1유닛, lvl의 (행 r, 열 c)는 Tilemap 칸 (c, 행 수 − 1 − r).
   - `Collision` Tilemap + `TilemapCollider2D`: 생성기가 막혔다고 보는 칸(`- E o { }` 밖의 글자).
   - `Start`, `Goal`: 시작·끝 칸 중심.
   - `PlacedMap` 컴포넌트: 맵 데이터(JSON). 스크립트에서 `KindAt(칸)`(땅·벽돌·파이프·적 등), `IsOpen`, `PictureAt`, `TryCellAt(월드 좌표)`로 칸을 물어볼 수 있습니다.
   - 배치하면 바로 **배치 확인**을 해서, 씬의 그림이 생성기 결과와 모든 칸에서 픽셀까지 같은지, 막힌 칸이 lvl과 같은지 상태 줄에 알려 줍니다.
   - 타일 그림은 `Assets/SturgeonGenerated/Tiles/<샘플>-<해시>/`에 PNG + Tile 에셋으로 한 번만 만들고 다시 씁니다(점 필터, 압축 없음).
7. **검증**: 검증 게임과 같은 규칙으로 도달 가능 여부, 최단 경로, 생성기 경로가 규칙에 맞는지, 봇 클리어율(실수 15% 봇 100판)을 계산합니다.
8. **게임에서 해 보기**: 맵을 프로젝트의 `SturgeonMaps/`에 JSON + PNG로 저장하고 검증 씬을 열어 그 맵부터 플레이합니다. **JSON 저장…**은 저장만 합니다(`Tools/sturgeon_export.py`와 같은 sturgeon-map/1 형식).

서버가 꺼져 있으면 상태 줄에 "서버에 연결할 수 없습니다…"가 나옵니다. app.py를 켜고 **다시 연결**을 누르세요.

## 테스트

**Window > General > Test Runner > EditMode**에서 `SturgeonGame.Tests`를 돌립니다(이동 규칙 25개, 생성기 경로와 같은 최단 경로, 점프·낙하·구멍·적 규칙, 파일 읽기).

## 구조

| 폴더 | 내용 |
|---|---|
| `Runtime/Core` | 엔진 의존 없는 C#(`noEngineReferences`): 맵 읽기, 이동 규칙, 최단 경로, 플레이어, 봇, 지표 |
| `Runtime/Game` | Unity: 배치(`LevelView`), 게임(`GameController`), 그림(`TileArt`), 그림 검사, 기록, 배치한 맵(`PlacedMap`) |
| `Editor` | 메뉴: 검증 씬 만들기, 폴더 일괄 검증, 명령줄 |
| `Editor/MapTool` | 맵 자동 배치 툴: 서버 연결(`MapServer`), 요청과 결과(`MapModel`), 씬 배치·확인(`MapPlacer`), 창(`MapToolWindow`) |
| `Tests/Editor` | EditMode 테스트 |

## 주의

ai_sturgeon의 기본 샘플 그림은 닌텐도 그림입니다. 그 그림이 든 JSON·PNG(`SturgeonMaps/`)와 배치 툴이 만든 타일(`Assets/SturgeonGenerated/`)은 제출물이나 공개 저장소에 넣지 말고, 공개용은 직접 그린 타일로 학습한 맵을 쓰세요. `StreamingAssets`의 예시 맵은 그림 없는 글자 맵입니다. 두 폴더는 `.gitignore`에 들어 있습니다.
