# ASH — AGV Simul Helper

ZWCAD 플러그인과 실행기로 AutoMod AGV 수량 산출 업무를 자동화한다.

- 설계서: docs/superpowers/specs/2026-10-20-ash-plugin-design.md
- 1차 구현 계획: docs/superpowers/plans/2026-10-20-ash-core-and-layout.md

## 설치

1. `ASH-Setup-x.y.z.exe`를 받는다(빌드: `scripts/build-release.ps1` → `dist/`).
2. 실행한다(관리자 권한을 요청한다). 찾은 ZWCAD가 모두 선택된 상태로 나온다. 못 찾으면 "직접 지정…"으로 `ZWCAD.exe`가 있는 폴더를 고른다. "설치"를 누른다.
3. ZWCAD를 완전히 종료한 뒤 다시 시작하세요. 리본에 `ASH` 탭이 생기고 `AGV*` 명령을 쓸 수 있다.
4. 탭이 안 보이면 명령줄에 AGVRIBBON 또는 AGVPALETTE.
5. 첫 사용: 도면 저장 → AGVINIT. mm 도면이면 ash.settings.tsv의 Scale을 0.001로.

- 지원 버전: ZWCAD 2026만(`Directory.Build.props`의 `AshZwcadVersion`). 다른 버전은 목록에 "(미지원: ASH는 ZWCAD 2026용)"으로 선택 해제된 채 나오고, 선택해도 건너뛴다(`/silent`는 종료 코드 2).
- ZWCAD가 실행 중이면 설치·제거를 하지 않는다("ZWCAD를 닫고 다시 실행하세요.", `/silent`는 종료 코드 1).
- exe는 서명되지 않았다. Windows SmartScreen이 막으면 "추가 정보 → 실행".
- 제거에도 이 exe가 필요하다(아직 "프로그램 추가/제거" 항목 없음). exe를 지우지 말고 보관한다.
- 최신 버전: 창이 열리면 백그라운드로(10초 제한) `https://github.com/Leepy0/ASH/releases/latest/download/ASH.json`을 읽어 "설치 파일 버전 x / GitHub 최신 y"를 보인다("최신 버전 확인"으로 다시). y가 더 새 버전이면 "최신 설치 파일 받아 설치"가 `ASH-Setup-y.exe`를 `%TEMP%\ASH-update\<임의 폴더>\`에 받아(진행 표시, "취소" 가능) 매니페스트의 SHA-256·크기를 확인한 뒤 같은 인자 + `/noupdatecheck`로 실행하고 이 창을 닫는다. ZWCAD를 켤 필요가 없고 사내 서버도 쓰지 않는다(api.github.com 불필요, github.com HTTPS가 신뢰 기준, PC의 프록시 설정 사용). 확인·다운로드가 실패하면(오프라인, 프록시, 사내 인증서) 한 줄만 보이고 이 exe의 버전을 그대로 설치할 수 있다. `/silent`와 `/noupdatecheck`는 확인하지 않는다.

제거: `ASH-Setup-x.y.z.exe /uninstall` (창에서 "제거"). 무인 설치: `/silent`, 폴더 추가: `/dir:"D:\CAD\ZWCAD 2026"`. 로그: `%TEMP%\ASH-install.log`. 종료 코드: 0 성공, 1 실패(ZWCAD 실행 중 포함), 2 경고(자동 로드 등록 못 함 — ZWCAD를 한 번 실행한 뒤 다시 설치, 미지원 버전 건너뜀, SYSTEM 계정 등 사용자 하이브를 알 수 없음).
DLL은 `<ZWCAD 폴더>\ASH\`에 들어가고(쓰기 실패 시 `%ProgramData%\ASH\<버전>\`), 자동 로드는 `HKCU`·`HKLM\Software\ZWSoft\ZWCAD\<버전>\<언어>\Applications\ASH`에 등록된다.

서버 설치·릴리스 절차: [docs/server-install.md](docs/server-install.md). 지금 되는 기능 목록: [docs/features.md](docs/features.md). 웹 화면 사용법은 아래 "사용 흐름".

업데이트: 플러그인은 시작할 때(3초 제한, 백그라운드) 사내 서버(`ASH.Server`)에 새 버전이 있는지 확인해 명령줄에 한 줄만 알린다. 서버 주소는 PC별 `%APPDATA%\ASH\ash.user.tsv`의 `ServerUrl`(비어 있으면 PC 공용 `%ProgramData%\ASH\ash.machine.tsv`, 둘 다 없으면 확인하지 않음)이며 `AGVSERVER`로 바꾸고, 설치할 때 `/server:http://server:8082`으로 미리 넣을 수 있다. `AGVUPDATE`는 서버에서 받은 `ASH.json`을 `https://github.com/Leepy0/ASH/releases/download/v<버전>/ASH.json`과 바이트 단위로 비교하고, 같을 때만 설치 파일을 `%TEMP%\ASH-update\`에 받아(매니페스트의 SHA-256·크기 확인) 폴더를 열어 준다. ZWCAD를 완전히 종료한 뒤 그 파일을 실행한다. 시작할 때의 새 버전 알림은 대조하지 않는다(알림만, 설치는 `AGVUPDATE`에서 대조). github.com은 HTTPS라 사내망에서 바꿔치기할 수 없다. PC는 github.com(및 리디렉션되는 release-assets.githubusercontent.com / objects.githubusercontent.com)에 HTTPS로 접속할 수 있어야 하고, PC의 프록시 설정(로그인 계정 자격 증명)을 쓴다. 접속할 수 없거나 내용이 다르면 "업데이트 중단(github.com에 접속할 수 없어 배포 정보를 대조하지 못했습니다)" 같은 줄을 출력하고 설치하지 않는다. 0.15.0부터 이 방식이다. 0.14.x 이하(옛 서명 키 내장) PC는 자동 업데이트로 넘어오지 못하므로 0.15.0의 `ASH-Setup`을 한 번 직접 실행한다.

## 사용 흐름

1. ZWCAD에서 도면을 그리고 `AGVEXCEL`로 입력 양식(`input.xlsx`)을 채운다. `AGVMODEL`로 모델을 만들고 `AGVSEND`("서버로 보내기")로 분석·안을 골라 올린다. 서버가 AutoMod로 그룹별 최소 대수를 탐색한다.
2. 브라우저로 `http://<서버>:8082/`를 연다. 왼쪽 사이드바는 평소 아이콘만 보이고 마우스를 올리면 펼쳐진다. 항목은 홈 · 분석 · 영상 · 보관함 · 관리다. 관리 위의 종 버튼이 알림이다.
3. **홈**(`/`): 네 구획 진행 | 결론 확인 | 영상 | 보고서. 결론 확인 카드에서 "영상 만들기", 보고서 카드에서 "보고서 받기"로 간다. 내 것 | 전체로 바꿔 본다.
4. **분석**(`/analyses`): 왼쪽 목록, 오른쪽에 결론 · 비교 · 영상 · 버전 탭. 결론 첫 화면은 핵심 숫자(권장 대수, 최대 가동률, 자재 품절, 단가가 있으면 투자비), 그룹별 권장 대수(문제 먼저: 판정 실패, 가동률 상한 초과 경고, 나머지 순), 병목 지도(block 평균 대기, 자동 확대와 전체 보기), 안별 결론이다. 가동률 상한 초과는 실패가 아니라 주황 경고다.
5. **영상 만들기**(`/analyses/{id}/cuts`): 도면 위에 구역을 그려 컷을 만든다.
   - 시뮬레이션 길이 × 배속 = 영상 길이. 하나를 고치면 가장 오래전에 고친 다른 값이 다시 계산된다. 배속 자물쇠를 켜면 배속은 두고 시뮬레이션 길이를 다시 계산한다.
   - 시점 조정: 끌기로 방향(Z)·기울기(X), Shift·Ctrl + 끌기로 회전(Y). 시점 복사/붙여넣기(Ctrl+C·Ctrl+V)와 "모든 컷에 적용"이 있다.
   - 병목 → 컷: 분석 결론 병목 지도의 "＋ 컷"을 누르면 그 block을 찍는 컷이 채워진 채 열린다. 확인하고 "리스트에 추가"를 눌러야 저장된다.
   - 컷 미리보기: AutoView로 컷의 첫 장면 1장을 그린다. 작업 대기열에서 차례가 오면 모델을 한 번 돌리므로 몇 분 걸릴 수 있다.
   - "영상 만들기"로 내보내면 `/films/{id}`에서 컷별 진행을 보고 MP4를 받는다.
6. **보고서**(분석의 "보고서 받기", `/analyses/{id}/report`): 인쇄용 화면을 "PDF로 저장"(A4 가로)으로 저장한다. PPT(파워포인트 차트로 편집 가능)와 Excel도 받는다. 버전은 위쪽 목록에서 고른다.
7. **대수 바꿔 다시 돌리기**: 작업(버전) 화면의 결론 탭에서 그룹 대수를 ±1로 바꾸고 "확인 실행 보내기"를 누르면 탐색 없이 그 대수로 한 번 확인 실행한다. 같은 안의 새 버전으로 쌓인다. 보낸 PC와 관리자만 할 수 있다.
8. **완료·실패 알림**: 내 작업·영상이 끝나거나 실패하면 알린다. http 주소에서는 화면 안 안내와 탭 제목 "(n)"으로, https(신뢰하는 인증서)에서는 브라우저 알림으로 알린다. 자세한 조건은 [docs/server-install.md](docs/server-install.md)의 "완료·실패 알림".

## 도면 경량화

큰 공장 도면을 ZWCAD에서 가벼운 DXF 사본으로 만든다. 원본 도면은 바꾸지 않는다.

- `AGVLITE`: 단계를 자동으로 골라 5 MB 이하 목표로 `lite\<name>_lite.dxf`를 만든다. 창 없이 명령줄에 진행이 나온다. Esc로 취소한다. 팔레트 1 준비의 "도면 경량화" 버튼도 같다.
- `AGVLITEX`(경량화 조정): 단계 고정(0\~4), 제외 레이어, 외곽선 끄기를 정한다. 값은 `lite\<name>_lite.settings.tsv`에 저장한 뒤 `AGVLITE`와 같은 방식으로 DXF를 만든다. 저장된 값은 다음 `AGVLITE`가 그대로 쓴다. 팔레트 1 준비의 "경량화 조정" 버튼도 같다.

| 단계 | 뜻 |
|---|---|
| 0 | 모양 그대로. 평탄화·중복·체인 결합만 |
| 1 | 볼트·모따기 수준의 작은 요소 제거 |
| 2 | 로봇·판넬·소형 설비가 외곽선으로 |
| 3 | 컨베이어 라인·중형 설비가 외곽선으로 |
| 4 | 거의 모든 설비가 외곽선. 벽·기둥·통로만 선으로 |

자동은 0단계부터 올려 가며 목표에 처음 드는 단계를 쓴다. 4단계에서도 5 MB를 넘으면 4단계를 쓰고, 10 MB를 넘으면 경고한다.

보고서 `lite\<name>_lite.report.tsv`는 탭으로 나뉜 표다. `[섹션]` 줄 아래에 그 섹션의 행이 이어진다.

| 섹션 | 볼 것 |
|---|---|
| 맨 위 표 | 원본·경량 크기, 판정(목표 충족, 5~10 MB, 10 MB 초과), 소요 시간, 단위 |
| `[단계]` | 쓴 단계, 자동·고정, 예상 크기, 단계별 기준표 |
| `[정리 단계]` | 퇴화·중복·겹침·작은 요소·덩어리 외곽선이 지운 개수와 줄인 바이트 |
| `[덩어리 상위 30]` | 선이 많이 몰린 덩어리의 위치·대각선·선 밀도 |
| `[밀도 히스토그램]` | 1 m 셀의 선 밀도 분포 |
| `[설정]` | 단계 고정, 제외 레이어, 외곽선 끄기 |
| `[원점 이동]` | 좌표를 옮긴 양(`ash.settings.tsv`에 옮겨 적는 값) |
| `[원본 엔티티 (모델 공간 최상위)]` | 원본의 종류별 개수 |
| `[제거한 항목 (정의 단위)]` | 3D 객체, 폭발 실패(상자로 대체), 3D 예산 초과(상자로 대체), MINSERT 셀 상한 초과, 읽지 못한 엔티티 |
| `[경량 도면 엔티티]` | 결과의 종류별 개수 |
| `[레이어]` | 레이어별 제외 여부, 엔티티 수, 예상 크기 |

임시 측정 명령 `AGVLITESTAT`은 밀도 측정표를 채우기 위한 것이며, 측정이 끝나면 지운다.

## ash-run (수량 탐색 실행기)

플러그인으로 모델을 만든 뒤(`<Project>\<Model>.exe`, `<Model>.arc\`), 콘솔에서 그룹별 최소 AGV 대수를 탐색한다. `input.xlsx`는 프로젝트 폴더에 둔다. 설치: `dist/ASH-Runner-x.y.z-win-x64.zip`을 풀고 `ash-run.exe`를 실행한다(.NET 런타임 설치 불필요, win-x64 자가 포함 단일 파일).

```
ash-run C:\Projects\Plant1 --model plant1 --parallel 2 --dialog-button "Student Version" --timeout-min 30 --initial-reps 1
```

- 옵션: `--parallel`(동시 실행 수, 기본 2), `--initial-reps`(탐색 중 반복 수, 기본 1), `--impact`(영향표 작성, 기본 끔), `--append`(기존 `runs\` 유지), `--debug`(모델 로직 로그 켬).
- `--dialog-button`: 기본은 AutoMod 대화상자를 누르지 않는다(정식 라이선스 서버가 학생판으로 빠지지 않게). **체험판(Student Version) 사용자는 `--dialog-button "Student Version"`을 꼭 준다.** 없으면 Authorization 창에서 실행이 멈춰 시간 초과로 실패한다.
- 결과: `runs\summary.tsv`(실행마다 그룹별 KPI), `runs\impact.tsv`(`--impact`일 때, 그룹 +1일 때 다른 그룹 KPI 변화), `runs\<RunId>\`(원본 결과·보고서). 시작할 때 기존 `runs\`는 `runs.<yyyyMMdd_HHmmss>\`로 옮긴다(`--append`면 그대로 이어 씀). 콘솔에 실행마다 한 줄, 끝에 그룹별 결정 대수와 실행 수·소요 시간을 표로 출력한다. Ctrl+C는 진행 중인 실행을 마치고 새 실행을 시작하지 않는다.
- 겹치는 경로·block을 쓰는 그룹은 `<Model>.arc\agv.asy`·`blocks.tsv`·`traffic.tsv`로 묶어 함께 판정한다(없으면 그룹별 단독 탐색 + 경고).
- 모델을 만들 때 `<Model>.arc\input.sig`(그룹·타입·자재 순서·Routes·대기 CP·SimLength의 지문)를 쓴다. 지금 `input.xlsx`와 다르면 "모델 재생성 필요"로 종료 코드 1. T/T·임계값·재고·Warmup·반복 수 등은 실행마다 `params.txt`로 넘어가므로 바꿔도 다시 만들 필요 없다.
- 판정(대수마다, 반복 평균): 공정 정지 0 → 최소 재고 ≥ 안전재고 → 가동률 ≤ UtilMax → 소비량 ≥ 이론 소비량의 95%(생산 달성; 공급 횟수는 보고용, 초기 재고를 쓰는 동안은 공급이 적어도 된다) → 교착 0. 교착 = 한 구간 이동이 Settings `DeadlockSec`(기본 600초) 초과.
- 가동률은 AutoMod `.report`의 차량 상태 비율에서 계산하며 **warmup 구간을 포함**한다(로직에서 통계를 초기화할 방법이 없음).
- 탐색 실행 수(묶음 하나, 그룹 k개, 범위 R = Max−Min+1, 초기 반복 1): 기준 1 + k·⌈log2 R⌉ + 이후 패스마다 k(한 대씩만 줄여 봄) + 확정 반복 + 확인. 최대 대수에서 실패한 그룹은 1패스 뒤 건너뛴다. `InitStockMode Fixed`는 시드 영향이 없어 반복 1회로 실행한다.
- 종료 코드: 0 성공, 1 오류(인자·모델 없음, 모델 재생성 필요, 기준 실행이 모두 실패 — 이때 최근 `<Model>.message` 앞 5줄을 출력), 2 성공했으나 경고(판정 실패·실행 실패 포함).
- **자동 업데이트:** 작업을 시작하기 전에 서버(`ASH.Server`)에 새 `ash-run`이 있는지 확인하고(3초 제한), 있으면 서버에서 받은 `ASH.Runner.json`을 `https://github.com/Leepy0/ASH/releases/download/v<버전>/ASH.Runner.json`과 바이트 단위로 비교하고, 같을 때만 zip을 받아 매니페스트의 SHA-256·크기를 확인한 뒤 `ash-run.exe`를 새 파일로 바꾸고 같은 인자로 다시 실행한다. 그래서 한 작업이 두 버전에 걸치지 않는다. 이전 파일은 `ash-run.exe.old`로 남고, 새 파일이 시작되지 않으면 이전 파일로 되돌린다. 서버 주소는 `--server <주소>`, 환경 변수 `ASH_SERVER`, 설정 파일(`%APPDATA%\ASH\ash.user.tsv` 또는 `%ProgramData%\ASH\ash.machine.tsv`의 `ServerUrl`) 순서로 찾고, 없으면 업데이트하지 않는다. `--no-update`는 확인을 건너뛰고, `ash-run --update [--server 주소]`는 지금 확인하고 바꾼 뒤 끝낸다. `ash-run --version`은 버전을 출력한다. 서버가 응답하지 않거나 폴더에 쓸 수 없거나 github.com에 접속할 수 없거나 내용이 다르면 `update skipped: ...` 한 줄을 알리고 지금 버전으로 계속한다. 분석 PC는 github.com(및 release-assets.githubusercontent.com / objects.githubusercontent.com)에 HTTPS로 접속할 수 있어야 하고 PC의 프록시 설정(로그인 계정 자격 증명)을 쓴다. 0.14.x 이하 `ash-run`은 자동 업데이트로 넘어오지 못하므로 0.15.0 zip으로 한 번 교체한다. `ash-run`은 시작할 때 자기 파일을 `%TEMP%\.netsh-run\`에 풀어 쓴다(새 버전의 첫 실행만 2~3초, 이후 즉시). 다른 `ash-run`이 실행 중이어도 파일을 안전하게 교체하기 위해서이고, 쓰지 않는 옛 버전 폴더는 지워도 된다. 문제가 있으면 환경 변수 `ASH_RUNNER_DEBUG=1`로 실행해 자세한 오류와 잠금 과정을 본다.
- `--am-home <AutoMod 폴더>`를 주면 모델 실행 프로세스의 PATH 앞에 `<폴더>\bin`이 붙는다(생략하면 PATH 그대로).
- `summary.tsv`의 `ok`/`reason`은 그 실행 하나의 한 그룹만 단일 반복으로 판정한 값이다. 탐색의 최종 판정은 반복 평균이라 다를 수 있다.
