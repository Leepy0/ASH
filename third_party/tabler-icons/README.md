# Tabler Icons

- 출처: `@tabler/icons` 3.55.0 (npm), `icons/outline/*.svg`
- 라이선스: MIT, `LICENSE` (패키지 원문)
- 쓰는 파일만 `icons/`에 둠. 빌드 때 `ASH.Plugin`에 리소스로 들어감(`tabler.<이름>.svg`), 외부 접속 없음
- 그리기: `src/ASH.Plugin/Ui/Glyphs.cs` — path 를 WPF Geometry 로 읽어 선 2/24, 둥근 끝, 회색 `#4B5563`
- 팔레트·리본 같은 아이콘. 리본은 화면 배율대로 그려 125\~150 %에서도 선명
- 추가: SVG 복사 → `GlyphKind` 값과 `Glyphs` 대응표에 한 줄 → `PaletteHost.exe <out.txt> --ribbon` 의 아이콘 줄 `같음` 확인

## 명령 → 아이콘 (53개 파일, GlyphKind 54개)

| 단계 | 명령 | GlyphKind | Tabler |
|---|---|---|---|
| 준비 | 양식 초기화 `AGVINIT` | Template | `template` |
| 준비 | 설정 `AGVSETTINGS` | Settings | `settings` |
| 준비 | 서버 설정 `AGVSERVER` | Server | `server-cog` |
| 준비 | 도면 경량화 `AGVLITE` | Lite | `feather` |
| 준비 | 경량화 조정 `AGVLITEX` | LiteAdjust | `adjustments-horizontal` |
| 준비 | 레이어 색상 `AGVLAYERCOLOR` | LayerColor | `palette` |
| 준비 | 리본 탭 `AGVRIBBON` | Ribbon | `layout-navbar` |
| 경로 | 경로 그리기 `AGVPATH` | Path | `route` |
| 경로 | 경로 정리 `AGVTIDY` | Tidy | `wand` |
| 경로 | 방향 반전 `AGVREVERSE` | Reverse | `arrows-exchange` |
| 경로 | 평행 복제 `AGVOFFSET` | Offset | `equal` |
| 경로 | 흐름 보기 `AGVFLOW` | Flow | `arrows-right` |
| 경로 | 끝 연결 `AGVCONNECT` | Connect | `plug-connected` |
| 경로 | 경로 잇기 `AGVJOIN` | Join | `link` |
| 경로 | 필렛 `AGVFILLET` | Fillet | `border-corner-rounded` |
| 경로 | 교차 분할 `AGVSPLIT` | Split | `scissors` |
| 경로 | 선→경로 변환 `AGVCONVERT` | Convert | `transform` |
| 경로 | 배열 복제 `AGVARRAY` | Array | `layout-distribute-horizontal` |
| 경로 | 방향표 크기 `AGVARROW` | ArrowSize | `arrow-autofit-width` |
| 경로 | 종류 변경 `AGVPTYPE` | PathType | `switch-horizontal` |
| 경로 | 붓 4종 `AGVPBRUSH` | Brush | `brush` |
| CP | CP 배치 `AGVCP`, 종류 칸 | Cp | `map-pin` |
| CP | 순서 배치 `AGVCPROUTE` | CpRoute | `map-pins` |
| CP | 선택 CP 편집 `AGVCPEDIT` | CpEdit | `pencil` |
| CP | 번호 다시 매기기 `AGVCPRENUM` | Renumber | `sort-ascending-numbers` |
| CP | 경로 따라 이동 `AGVCPMOVE` | CpMove | `arrow-move-right` |
| CP | 상세 모드 | Detail | `list-details` |
| 교통제어 | 교통제어 자동 생성 `AGVTRAFFIC` | Traffic | `traffic-lights` |
| 교통제어 | block 자동 생성 `AGVBLOCKAUTO` | Block | `square-dashed` |
| 교통제어 | block 그리기 `AGVBLOCKDRAW` | BlockDraw | `square-plus` |
| 교통제어 | 교통 CP 생성 `AGVCPAUTO` | TrafficCp | `map-pin-plus` |
| 교통제어 | block 채번 `AGVBLOCKNUM` | BlockNum | `hash` |
| 검증 | 검증 `AGVCHECK` | Check | `list-check` |
| 입력 | 엑셀 양식 `AGVEXCEL` | Excel | `file-spreadsheet` |
| 입력 | 공급 설정 `AGVINPUT` | Input | `table-options` |
| 입력 | 엑셀·도면 비교 `AGVEXCELDIFF` | ExcelDiff | `file-diff` |
| 실행 | 서버로 보내기 `AGVSEND` | Send | `cloud-upload` |
| 실행 | 작업 화면 `AGVJOBOPEN` | Job | `external-link` |
| 실행 | 모델 생성 `AGVMODEL` | Model | `building-factory-2` |
| 실행 | 빌드·실행 `AGVRUN` | Run | `player-play` |
| 실행 | 결과 올리기 `AGVRESULTUP` | ResultUp | `file-upload` |
| 실행 | 원인 표시 `AGVCAUSE` | Cause | `zoom-question` |
| 실행 | 작업 고르기 `AGVCAUSEJOB` | CauseJob | `list-search` |
| 실행 | 원인 지우기 `AGVCAUSECLEAR`, 루트 지우기 | Erase | `eraser` |
| 3D | 3D 배치 `AGV3D` | Cube | `cube-3d-sphere` |
| 3D | 벽·펜스·컨베이어·컨베이어 그림 `AGV3DLINE` | Wall | `wall` |
| 3D | 컨베이어 이름 `AGVCONV` | ConvName | `tag` |
| 3D | 소비 지점 `AGVCONVUSE` | ConvUse | `target-arrow` |
| ASH | 팔레트 `AGVPALETTE` | Palette | `layout-sidebar` |
| ASH | 목록(문제·찾기·그룹·루트·원인) | List | `list` |
| ASH | 공지 `AGVNOTICE` | Notice, NoticeNew(빨간 점) | `bell` |
| ASH | 업데이트 `AGVUPDATE` | Update | `refresh` |
| ASH | 이슈 보내기 `AGVISSUE` | Issue | `bug` |
