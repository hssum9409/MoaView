# 모아뷰 · MoaView

Windows 11 x64용 사진·동영상 뷰어다. 현재 버전은 **0.8.1**이다. 파일 하나를 열면 같은 폴더의 사진과 영상을 한 창에서 넘겨 볼 수 있다. 여러 폴더를 차례로 넘기거나 사진·영상을 섞어서 슬라이드쇼로 볼 수 있다.

## Windows에서 실행하기

[최신 릴리스](https://github.com/hssum9409/MoaView/releases/latest)에서 아래 두 파일 중 하나와 `SHA256SUMS.txt`를 받는다. 두 버전 모두 .NET을 포함한다. 코드 서명이 없어 Windows가 발행인을 확인할 수 없다는 경고를 표시할 수 있다. 실행 전 `Get-FileHash .\파일명 -Algorithm SHA256`으로 해당 파일의 체크섬을 비교한다.

| 사용 방식 | 받을 파일 | 실행과 데이터 위치 |
|---|---|---|
| **설치판** | [MoaView-0.8.1-Setup-x64.exe](https://github.com/hssum9409/MoaView/releases/download/v0.8.1/MoaView-0.8.1-Setup-x64.exe) | 현재 사용자에게 설치한다. 시작 메뉴에서 실행하고 설정과 보관함은 `%LOCALAPPDATA%\MoaView`에 저장한다. |
| **포터블** | [MoaView-0.8.1-win-x64.zip](https://github.com/hssum9409/MoaView/releases/download/v0.8.1/MoaView-0.8.1-win-x64.zip) | 쓰기 가능한 새 폴더에 전부 풀고 `MoaView.exe`를 실행한다. 데이터는 실행 파일 옆 `Data`에 저장한다. |

사진이나 폴더를 창에 끌어 놓거나 `Ctrl+O`로 연다. 여러 폴더는 `Ctrl+Shift+O`로 선택한다. `MoaView.DecodeHost.exe`는 앱에서 자동으로 실행하는 사진 처리 도우미다. [소스에서 빌드하기](#소스에서-빌드하기)와 [버전별 변경 사항](docs/RELEASE-0.8.1.md)도 참고한다.

### 설치, 이전, 업데이트와 제거

- 설치판은 관리자 권한을 요구하지 않는다. 기본 실행 경로는 `%LOCALAPPDATA%\Programs\MoaView\MoaView.exe`다. 시작 메뉴와 바탕 화면 바로 가기, 연결 프로그램 등록, 미디어 확장 설치를 선택할 수 있다.
- **기존 포터블 사용자**는 모든 모아뷰 창을 닫고 첫 설치의 **포터블 데이터** 목록에서 기존 폴더를 선택한다. 등록 경로와 설치 파일 주변, 다운로드·바탕 화면·문서, 로컬 드라이브의 주요 폴더를 자동으로 찾는다. 목록에 없으면 **찾아보기**로 프로그램 폴더나 `Data`를 직접 지정한다. 선택하지 않으면 복사하지 않는다. 원본을 그대로 두고 설정, 별점, 즐겨찾기, 보류, 저장한 목록과 영상 북마크를 복사한다. 미디어 확장은 검사 후 재사용한다. 썸네일과 사진·영상 원본은 복사하지 않는다. 설치판 데이터 폴더가 이미 있으면 덮어쓰지 않는다. 폴더를 선택하면 해당 계정의 모아뷰 파일 연결도 함께 이전한다. 다음 화면에는 그룹별 기존 연결이 체크되어 있다. 추가할 그룹이나 개별 확장자만 선택한다.
- **F2 → 모아뷰 업데이트 → 버전 확인**으로 GitHub의 정식 릴리스를 확인한다. 설치 중이나 설치 후 F2에서 **하루 한 번 새 버전 자동 확인**을 켜면 실행 시 최대 하루 한 번 확인한다. 기본은 꺼져 있다. 새 버전 설치를 승인하면 GitHub가 제공하는 해시와 `SHA256SUMS.txt`를 대조한 뒤 설치 마법사를 연다. 다른 창도 닫는다. 설치 도중 파일 교체나 실행 검사에 실패하면 이전 파일을 복구한다. 포터블은 릴리스 페이지에서 새 ZIP을 받아 압축을 풀고, 필요하면 이전 `Data`를 복사한다.
- **F2 → 데이터 폴더 열기**로 설정과 보관함 위치를 확인한다. 설치판은 Windows **설정 → 앱 → 설치된 앱 → MoaView**에서 제거한다. 현재 설치판이 소유한 연결 등록만 정리하고 사용자 데이터와 미디어 확장은 남긴다. 개인 데이터까지 지우려면 필요한 내용을 백업하고 데이터 폴더를 별도로 정리한다.

### 기본 재생과 확장 기능

기본 상태에서는 Windows의 영상·음악 재생 기능을 사용한다. WebP, AVIF, 카메라 RAW는 앱에 포함된 라이브러리로 연다. 기본 HEIC는 Windows의 HEIF·HEVC 코덱 설치 상태에 따라 달라진다.

설치판은 마법사의 **미디어 확장 설치**를 선택하면 다운로드, 파일 검증, 설치까지 마법사 안에서 진행한다. **백그라운드에서 진행 → 마침**으로 설치 창을 닫아도 다운로드가 이어진다. 모아뷰가 실행 중이면 완료 알림과 함께 다시 열어 적용하라는 안내가 뜬다. 실패하면 재시도하거나 기본 재생으로 마친다. 포터블과 설치판 모두 앱에서 **F2 → 미디어 구성 요소 → 확장 기능 설치**로 추가할 수도 있다. 동의하면 NuGet.org의 VideoLAN 패키지와 GitHub FFmpeg-Builds의 공유 라이브러리 패키지를 직접 받는다. 두 파일의 합계는 약 227 MB다. 데이터 폴더에 쓰기 권한이 필요하다. 사진과 동영상을 전송하지 않는다. 확인한 파일은 데이터 폴더의 `Playback`에 저장한다. 앱을 닫고 다시 열면 외부 자막, 추가 코덱, HEIC의 투명도·색상·HDR 처리와 정밀 프레임 이동을 사용할 수 있다. 같은 메뉴에서 Windows 기본 재생으로 되돌릴 수 있다.

인터넷이 없거나 공급자가 파일을 내리면 새로 설치할 수 없다. 기본 재생과 이미 설치되어 검증을 통과한 파일은 오프라인에서 사용할 수 있다. 설치 전에는 마법사 왼쪽 아래 **라이선스 및 오픈소스**, 설치 후에는 **F2 → 라이선스 및 소스 안내**와 `licenses` 폴더에서 확인한다. [포함 항목과 배포 조건](docs/DISTRIBUTION.md)도 참조한다.

선택 사항인 `MoaView-0.8.1-samples.zip`에는 표본 41개와 [기능 확인 안내](docs/기능확인.txt)가 들어 있다. `02 프레임 이동` 폴더의 번호 영상을 열고 쉼표와 마침표를 누르면 한 장씩 바뀌는지 확인할 수 있다. `09 카메라 RAW`에는 미리보기 포함 DNG, 미리보기 없는 세로 DNG, EIP 예제가 있다.

개발 폴더에서는 아래 명령으로 혼합 탐색용 첫 사진을 열 수 있다. 샘플과 개발 도구는 실행용 ZIP에 포함하지 않는다.

```powershell
& .\artifacts\public-builds\MoaView-0.8.1-win-x64\MoaView.exe ".\artifacts\samples\한글 테스트\01.jpg"
```

| 하고 싶은 일 | 기본 조작 |
|---|---|
| 파일 또는 폴더 열기 | Ctrl+O, Ctrl+Shift+O |
| 이전·다음 파일, 전체 목록의 처음·끝 | ←, →, Home, End |
| 폴더 목록과 정렬, 이전·다음 폴더 첫 파일 | Ctrl+G, Ctrl+←, Ctrl+→ |
| 확대·축소 및 이동 | 휠, 마우스 끌기, 더블클릭으로 원본과 화면 맞춤 전환 |
| 화면 맞춤, 원본 크기, 너비 맞춤 | 0, 1, W |
| 회전, 좌우·상하 반전 | R, H, V |
| 썸네일, 정보, 설정 | T, I, F2 |
| 전체 화면, 패널·전체 화면 해제 | F11, Esc |
| 무작위 사진 한 장 보기 | S 또는 하단 교차 화살표 |
| 슬라이드쇼 시작·중지 | F5, 옵션은 F2 |
| 영상·애니메이션 이전·다음 프레임 | 쉼표(,), 마침표(.) |
| 속도 낮추기·높이기 | [ 또는 ], 속도 버튼 우클릭으로 배속 선택 |
| 사진·로컬 파일 붙여넣기, 표시 중인 이미지 복사 | Ctrl+V, Ctrl+C |
| 도구, 2분할, 3열, 2×2 | Ctrl+K, Ctrl+2, Ctrl+3, Ctrl+4 |
| 활성 칸 이동, 앞 칸으로 이동 | Tab, Shift+Tab |
| 사진 2~4장 비교 | Ctrl+B |
| 배경음악 목록, 음악 재생·일시 정지 | Ctrl+M, Ctrl+Shift+M |
| 목록 저장과 이어보기, 별점과 필터, 영상 북마크 | Ctrl+J, Ctrl+I, B |
| 영상·애니메이션 재생과 일시 정지 | Space |
| 영상 5초 이동, 음소거, 현재 영상·GIF 반복 전환 | Shift+← 또는 Shift+→, M, L |
| 외부 자막 열기, PNG 캡처 | Ctrl+L, F12 |
| 다중 TIFF 페이지 이동 | Page Up, Page Down |

### 폴더를 순서대로 넘기기

- 사진을 한 장만 열어도 같은 폴더의 사진과 동영상을 함께 탐색한다. 여러 파일을 함께 전달하면 각 파일의 상위 폴더를 중복 없이 읽는다.
- 여러 폴더를 동시에 선택하면 폴더 이름의 숫자를 인식해 `a1 → a2 → a10` 순으로 연다. 상단 **목록**에서 **폴더 추가**를 누르거나 Ctrl을 누른 채 폴더를 끌어다 놓으면 기존 목록 뒤에 붙는다. **위로·아래로·빼기**로 순서를 편집한다. 폴더를 두 번 누르면 해당 폴더의 첫 파일로 이동한다. 빼기는 디스크의 파일에 영향을 주지 않는다.
- **하위 폴더 포함**을 켜면 상위 폴더를 먼저 보고 하위 폴더를 이름순으로 따라간다. 숨김·시스템 항목과 하위 폴더 연결점은 건너뛴다. 상위 폴더에 미디어가 없고 하위 폴더만 있으면 기존 선택을 유지하고 목록에서 이 옵션을 안내한다.
- **이름순**이 기본이다. 이름 역순, 최신순, 오래된순, 큰 파일순, 작은 파일순을 선택할 수 있다. 날짜는 수정 시각이며 같은 날짜나 크기에는 이름순을 적용한다. 폴더 안에서만 정렬하며 현재 파일과 재생 위치를 유지한다. `Home`을 누르면 첫 폴더의 첫 파일부터 다시 본다.
- 정렬은 자동 저장한다. 직접 저장한 목록은 경로와 순서, 하위 폴더 포함 여부, 정렬과 위치를 기억한다. 단일 폴더에서는 Ctrl+← →로 같은 상위 폴더 안의 형제 폴더를 자연순으로 탐색한다. 빈 폴더는 건너뛴다. 순서대로 보려면 사진 무작위 탐색과 슬라이드쇼의 무작위 순서를 끈다.

### 분할 화면

1. `Ctrl+4`로 네 칸을 열고 각 칸에 폴더를 놓는다. 이미 여러 폴더를 연 상태라면 현재 사진과 다른 폴더의 첫 파일이 각 칸에 표시된다. 클릭이나 Tab으로 고른 칸에 테두리가 생기고, 마우스를 올린 칸에만 조작부가 나타난다.
2. 오른쪽 위와 아래를 합치려면 남길 칸을 선택하고 오른쪽 가로선 가운데 나타나는 **병합**을 누른다. 버튼 밖의 선은 끌어서 비율을 바꾼다. 3열에서는 왼쪽 또는 오른쪽 두 열을 합칠 수 있다.
3. 한 칸만 채워져 있으면 열린 파일이 남는다. 양쪽 모두 채워져 있으면 두 칸 중 선택한 쪽을 남긴다. 둘 다 선택하지 않았으면 왼쪽이나 위쪽이 남는다. **합친 칸 우클릭 → 분리**로 가려졌던 파일과 크기를 복원한다.
4. 영상 칸을 **고정**하고 F5를 누르면 남은 칸에서만 사진을 함께 넘긴다. 영상은 두 번째 칸부터 음소거로 시작한다. Esc로 분할을 닫으면 원래 단일 화면으로 돌아간다.

최대화는 작업표시줄을 제외한 영역을, 전체 화면은 모니터 전체를 사용한다. `0`으로 맞추면 사진 크기와 관계없이 한 축이 화면에 닿을 때까지 비율을 유지하며 확대·축소한다. F2의 **왼쪽 아래에 작은 조작부만 표시**와 **전체 화면 조작부 자동 숨김**을 조합할 수 있다. 마우스를 아래쪽 끝으로 옮기면 숨은 조작부가 보인다.

### 배경음악

상단 음표나 Ctrl+M으로 여러 곡을 추가한다. 확장 재생에서는 MP3, M4A, AAC, WAV, FLAC, OGG, Opus, WMA, AIFF를 지원한다. 음악의 음소거, 음량과 재생 시점은 영상과 독립적이다. 전체 반복이 기본이며 한 곡 반복과 반복 끔을 선택할 수 있다. 음악 창을 닫아도 재생은 계속된다. 음원 경로는 저장하지 않는다.

### 클립보드에서 열기

원하는 칸을 클릭하고 `Ctrl+V`로 복사한 사진이나 로컬 파일을 연다. 웹페이지와 온라인 사진 주소 가져오기는 비활성화했다. 링크를 붙여넣으면 안내만 표시하며 웹에 요청을 보내지 않는다.

### 보관함과 도구

- Ctrl+J에서 폴더 목록을 저장하고 **이어보기**나 **처음부터**를 선택한다. 파일을 찾을 수 없으면 같은 폴더의 가까운 항목을 찾는다. 크기나 수정 시각이 달라진 영상에는 이전 시점을 적용하지 않는다. 빠진 폴더는 위치를 다시 지정할 수 있다.
- Shift+1~5로 별점을 매기고 Shift+0으로 해제한다. F는 즐겨찾기, P는 보류다. Ctrl+I에서 평점·종류·확장자를 조합해 필터링한다. B로 영상의 시점이나 A–B 구간을 저장한다.
- Ctrl+B는 Ctrl로 선택한 썸네일이나 직접 고른 2~4장을 비교하고 확대와 이동을 동기화한다. **중복·유사 사진 찾기**는 동일한 내용과 외형이 비슷한 후보를 구분한다. 자동 삭제하지 않는다.
- **다른 모니터에 발표**는 사진·영상을 다른 모니터에 표시하고 원래 모니터에 조작 창을 둔다. **세로 이어보기**는 사진을 너비에 맞춰 길게 잇는다. 일반 ZIP·CBZ도 한 장씩 또는 연속으로 읽는다. 암호·ZIP64를 제외하며 한 장 128 MiB, 전체 파일·해제 합계 각각 2 GiB, 1만 항목까지 허용한다.
- **사본 일괄 변환**은 새 폴더에 원본 유지, JPEG, PNG 중 하나로 내보낸다. 크기·이름과 JPEG 품질을 정한다. 재인코딩은 첫 프레임을 SDR로 변환하며 위치 등 메타데이터를 제외한다. JPEG의 투명 부분은 흰색 배경으로 합성한다.

### 슬라이드쇼와 재생

**사진 무작위 탐색**은 영상 파일을 건너뛰고 같은 사진이 한 바퀴 안에 다시 나오지 않도록 한다. `S`로 한 장씩 고를 수 있다. `F2`에서 사진 무작위 탐색을 켜면 →로 무작위 순서를 따라가고 ←로 본 사진을 거슬러 올라간다. 뒤로 간 다음 →를 누르면 해당 기록을 다시 따라간다.

**슬라이드쇼**는 `F2`에서 1~120초 사이의 정수 초를 직접 넣거나 −/＋로 조절한다. 기본은 5초다. 무작위 순서, 동영상 건너뛰기, 마지막에서 처음으로 돌아가기 설정을 조합할 수 있다. 일반 탐색의 무작위 설정과 슬라이드쇼 순서는 별개다. 영상을 포함하면 설정한 간격과 재생 종료 중 먼저 도달한 시점에 넘어간다. **동영상은 끝까지 재생**을 켜면 영상 길이만큼 기다린다. 영상 건너뛰기가 우선한다. `F5`로 시작하거나 중지한다.

**움직이는 GIF·WebP·APNG·AVIF**에서 프레임을 이동하면 재생이 멈춘다. 첫 프레임에서 이전으로 가면 마지막 프레임을 보여준다. 재생 막대에서 특정 프레임을 직접 선택할 수도 있다. `Space`로 이어서 본다. 애니메이션은 0.25~4배, 영상은 0.5~2배 사이의 정해진 배속을 제공한다. 파일을 바꾸면 기본 속도로 돌아간다.

**영상과 GIF는 기본으로 반복**한다. `F2 → 동영상과 GIF`에서 두 형식의 기본값을 따로 바꾼다. `L`은 현재 파일이나 활성 칸의 반복을 전환한다. 다음 파일은 설정한 기본값으로 시작한다. 영상 반복보다 슬라이드쇼 진행과 A–B 구간 반복이 우선한다. GIF에서 자동 반복을 끄면 파일에 지정된 반복 횟수와 관계없이 마지막 장에서 멈춘다. WebP·APNG·AVIF는 파일의 반복 정보를 따른다.

**영상에서 이전·다음 프레임**은 쉼표와 마침표로 이동한다. 한 장씩 볼 때 재생이 멈추며 분할 화면에서는 선택한 칸만 멈춘다. 첫 장과 마지막 장을 넘지 않는다. `Space`로 이어서 재생하고 단일 화면에서 `F12`로 고른 장면을 저장할 수 있다. 방향키와 별개로 설정에서 프레임 키를 바꿀 수 있다.

영상은 기본으로 음소거 상태에서 시작한다. `F2 → 동영상과 GIF → 동영상 소리 켜고 시작`에서 기본값을 바꾼다. `M`은 지금 보는 영상에만 적용한다. 앱 음량이 0일 때 기본 소리를 켜면 다음 영상에서 55로 복원한다. 자동 재생과 확장 기능의 하드웨어 가속 우선 여부도 변경할 수 있다. 구간만 반복하려면 재생 바의 A–B 버튼을 시작점과 끝점에서 누른다.

### Windows 파일 연결

1. 설치판이나 포터블판을 실행하고 `F2 → 파일 연결 및 기본 앱`을 연다. 체크는 연결 프로그램에 등록할 항목이고, 노란 점은 현재 Windows가 모아뷰로 여는 항목이다.
2. 개별 확장자, 일반 사진 16종, 동영상 11종, 카메라 RAW 58종 또는 전체 85종을 선택한다. `.ts`, `.raw`, `.cap`, `.cam`, `.rwz`처럼 다른 프로그램에서도 쓰는 이름은 필요한 항목만 선택한다. **등록만 적용**은 탐색기의 연결 프로그램 목록에 후보를 추가한다. 체크를 해제한 항목은 등록에서 빠진다.
3. **등록 후 Windows 기본 앱 설정 열기**를 누르면 등록하고 [앱별 설정](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-default-apps-settings)을 연다. [Windows에서 기본 앱으로 선택](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/default-apps-platform)할 항목을 직접 확인한다. 모아뷰로 돌아오거나 **새로 고침**을 누르면 실제 기본 앱을 다시 확인한다.
4. 설치판은 업데이트 후에도 실행 경로가 같다. 포터블판은 **새 버전 첫 실행 시 연결 경로 자동 갱신**을 켜고 등록을 적용한다. 구버전이 등록된 경우 기존 체크를 유지하고 **기존 연결을 이 버전으로 이전**을 한 번 누른다. 이후 새 버전을 다른 폴더에 풀어 새 `MoaView.exe`를 처음 실행하면 모아뷰의 실행 경로와 아이콘을 갱신한다. 같은 버전이나 구버전을 실행해도 경로를 가져가지 않는다. 같은 버전을 옮겼다면 새 위치에서 직접 이전한다.
5. 등록을 지우려면 필요한 기본 앱을 먼저 변경하고 **선택 해제 → 모든 등록 해제**를 누른다.

등록 범위는 현재 사용자다. `MoaView.jpg`와 같은 식별자와 이전 확장자 목록을 유지하고, Windows가 저장한 기본 앱 선택은 건드리지 않는다. 다른 프로그램이 등록 명령을 수정했다면 자동 이전을 중단한다. 설치판이 소유한 연결은 더 높은 버전의 포터블판을 열어도 자동으로 바뀌지 않는다.

## 지원 범위

- **사진**은 JPEG, PNG, BMP, ICO, TIFF, GIF, WebP, AVIF, HEIC·HEIF를 연다. JPEG의 EXIF 방향과 AVIF의 회전 정보를 적용한다. HEIC의 주 사진은 Windows 코덱이나 선택한 확장 기능으로 읽는다. 움직이는 GIF·WebP·APNG·AVIF와 여러 페이지가 든 TIFF도 지원한다.
- **카메라 RAW**는 [58개 확장자 목록과 확인 범위](docs/CAMERA-RAW.md)를 제공한다. 내장 사진을 먼저 보여 주고 확대하거나 `1`을 누르면 센서 원본을 현상한다. 내장 사진이 없으면 처음부터 현상한다. 정보 패널 `I`에서 모드와 촬영 정보를 본다. 1억 화소를 넘는 지원 센서는 최대 2억 화소까지 가로와 세로를 각각 절반으로 현상한다. 압축 방식에 따라 미리보기만 열리거나 열리지 않을 수도 있다.
- **동영상**은 Windows의 지원 범위와 선택한 재생 방식에 따라 달라진다. 같은 확장자라도 내부 코덱·프로필·손상 여부에 따라 결과가 다르다. [버전별 검증 기록](docs/VERIFICATION-0.8.1.md)을 참고한다.
- **프레임 이동**은 Windows Media Foundation을 사용한다. DVD용 MPEG-2나 구형 MPEG-4 MOV는 확장 기능을 권장한다. 확장 기능에서는 FFmpeg를 사용하며 첫 이동은 현재 보이는 영상을 작은 사진으로 대조하고 다음부터는 표시 시각을 이용한다. 같은 화면이 길게 이어지거나 시간 정보가 부정확한 파일은 처음 위치에 오차가 생길 수 있다. 별도 코덱이 필요한 영상, 손상되거나 비정상적으로 긴 파일, 가로·세로 8,192 또는 35,389,440픽셀을 넘는 영상은 이동이 제한될 수 있다. 프레임 작업은 12초, 1.5GiB로 제한한다. 정지 화면은 SDR로 표시하며 외부 자막을 합성하지 않는다.
- **색상**은 JPEG·PNG·TIFF의 WIC 색상 컨텍스트와 WebP·AVIF·HEIC(확장 기능)의 내장 RGB ICC를 읽어 sRGB로 변환한다. HEIC·AVIF의 Display P3·BT.2020 색역도 처리한다. 일반 화면에서는 해당 모니터의 사용자 지정 ICC를 적용하며 Windows 고급 색상 모드에서는 시스템이 모니터 변환을 맡는다. `I`로 원본과 출력 정보를 확인하고 `F2 → 사진 색상`에서 변경할 수 있다.
- **HDR 사진**은 PQ·HLG가 명시된 HEIC(확장 기능)·AVIF와 cICP가 있는 정지 PNG를 지원한다. SDR 화면에는 톤 매핑한 미리보기를 표시한다. Windows가 HDR로 동작하는 화면에서는 Direct3D 11의 16비트 부동소수점 scRGB 경로를 사용한다. 원본 또는 미리보기의 출력 픽셀이 33,554,432개를 넘거나 HDR 출력이 실패하면 SDR로 표시한다.
- **남은 범위**는 보조 게인 맵 복원, HDR 애니메이션·영상의 정밀 출력, RAW 편집, PDF 탐색과 편집이다. 분할·비교·이어보기·썸네일과 클립보드는 SDR이다. HDR 패널의 발광·색 정확도는 추가 실측이 필요하다.
- **파일 보존**을 위해 회전과 반전은 현재 보기에만 적용한다. 이미지 복사는 현재 디코딩된 해상도를 사용한다. 큰 사진의 원본 화질이 필요하면 1을 누르고 원본이 표시된 뒤 복사한다. 동영상 캡처는 새 파일로만 저장한다.

## 로컬 데이터와 문제 해결

- 기본 열람에는 로그인이나 인터넷이 필요 없다. 버전 확인과 확장 기능 설치는 사용자가 선택한 경우에 외부 공급자에 접속한다. 최근 파일 목록을 자동으로 저장하지 않는다. 직접 만든 목록·별점·즐겨찾기·보류·영상 북마크는 경로를 포함해 데이터 폴더의 `library.sqlite`에 기록한다. 같은 위치의 `settings.json`에 변경한 설정을 기록한다. 폴더에 쓰기 권한이 없으면 해당 실행에만 적용한다.
- 디스크 썸네일은 기본으로 꺼져 있다. 켜면 데이터 폴더의 `thumbs.sqlite`에 파일 식별 정보의 해시와 축소 픽셀을 저장한다. **썸네일에는 사진 내용이 보인다.** 저장을 꺼도 기존 캐시는 유지된다. 이미 저장된 내용은 설정에서 **썸네일 캐시 비우기**를 누르면 지울 수 있다.
- 일반 사진은 최대 256MiB, 단독 RAW는 512MiB, ZIP·CBZ·EIP 안의 사진은 장당 128MiB다. 표시 비트맵은 1억 픽셀, 한 변 64,000픽셀, 12,000프레임으로 제한한다. 각 사진 처리기의 커밋 한도는 1.5GiB다. 파일 매핑을 포함한 실제 작업 집합은 더 클 수 있다. 파일이 한도에 가까우면 내부 디코더의 추가 메모리 때문에 더 일찍 실패할 수 있다.
- 오류 화면에서 다시 시도하거나 다음 파일로 이동할 수 있다. 영상에 문제가 있으면 설정에서 하드웨어 가속 우선을 끄고 다시 열어 본다. 코덱 구성 파일 오류가 나면 실행 파일만 따로 옮기지 않았는지 확인한다.
- 코드 서명이 없어 Windows에서 확인 경고가 뜰 수 있다. Windows 연결 프로그램 등록은 선택 사항이다. 다른 PC에 옮길 때는 개인 설정이나 썸네일이 없는 원본 배포 파일을 사용한다.

## 소스에서 빌드하기

PowerShell 7, x64 C++ 빌드 도구와 Windows SDK, Git for Windows, Python 3.12 x64가 필요하다. 검증 자료 생성에는 FFmpeg가 필요하다. 이 작업 폴더에서는 Visual Studio Build Tools 2019, Python 3.12.4, FFmpeg 9.0.2, PowerShell 7.6.6을 사용했다. 처음 준비할 때는 SDK와 패키지를 내려받으므로 네트워크를 사용한다. 아래 명령은 프로젝트 루트에서 실행한다.

### 실행용 폴더 만들기

소스 ZIP을 푼 폴더에서 다음 명령을 순서대로 실행한다. 실행 폴더와 공개용 ZIP은 `artifacts/public-builds`에 생성한다. 이 명령만으로 GitHub에 게시되지는 않는다.

```powershell
.\tools\Bootstrap.ps1
.\tools\BuildNative.ps1
.\tools\BuildRaw.ps1
.\tools\BuildFrameReader.ps1
.\tools\BuildFrameReader.ps1 -Windows
.\tools\BuildFrameReader.ps1 -PublicHeif
.\tools\Package.ps1 -Public
```

### 개발 및 테스트

아래는 전체 검증용 절차다. 이미 위 단계에서 도구와 라이브러리를 준비했다면 필요한 검사만 골라서 실행할 수 있다. 폴더 정렬, 즐겨찾기 저장, GIF 프레임 이동은 [성능 측정 결과와 재현 절차](docs/PERFORMANCE.md)에서 확인할 수 있다.

```powershell
.\tools\Bootstrap.ps1
.\tools\BuildNative.ps1 -CheckHeif
.\tools\BuildRaw.ps1
.\tools\BuildFrameReader.ps1
. .\tools\Environment.ps1
dotnet restore Viewer.slnx --configfile NuGet.Config --locked-mode
dotnet build Viewer.slnx -c Release --no-restore
.\tools\PrepareSamples.ps1 -Large
.\.tools\python\Scripts\python.exe -X utf8 tools/verify_video_frames.py --all
python tools/sample_archive.py
dotnet test tests/Viewer.Tests -c Release --no-restore
dotnet run --project tests/Viewer.Smoke -c Release --no-restore -- --initial
dotnet run --project tests/Viewer.Smoke -c Release --no-restore -- --initial-broken
dotnet run --project tests/Viewer.Smoke -c Release --no-restore -- --early-close
dotnet run --project tests/Viewer.Smoke -c Release --no-restore -- --library
dotnet run --project tests/Viewer.Smoke -c Release --no-restore -- --media
$smoke = 'tests/Viewer.Smoke/bin/Release/net10.0-windows/win-x64/Viewer.Smoke.dll'
foreach ($case in '--folders','--associations','--timing','--frames','--order','--color','--surface','--split','--organize','--books','--photos','--music','--web','--raw','--video-frames','--repeat-defaults','100') {
    dotnet $smoke $case
    if ($LASTEXITCODE) { throw "Smoke failed $case" }
}
# 모니터를 두 대 이상 연결한 경우
dotnet $smoke --displays
# 현재 사용자의 연결 상태만 읽고 표시한다.
dotnet $smoke --association-audit
# GIF 120초 재생과 이어지는 사진 1,000회 전환
dotnet $smoke --soak-gif 120
```

`Bootstrap.ps1`은 [global.json](global.json)에 지정한 SDK를 작업 폴더의 `.tools`에 설치하고 SHA-512를 검사한다. [BuildNative.ps1](tools/BuildNative.ps1)은 버전과 SHA-256을 고정한 소스를 준비한다. [CompileNative.cmd](tools/CompileNative.cmd)가 네이티브 디코더를 빌드한다. `-CheckHeif`는 [네이티브 예외 처리 검사](tests/Native/HeifFailureChecks.cpp)를 별도로 빌드해 HEIC를 여는 중과 픽셀을 읽는 중 할당 실패가 발생해도 자원을 정리하고 다시 읽을 수 있는지 확인한다. 검증용 Python 패키지는 [PrepareSamples.ps1](tools/PrepareSamples.ps1)이 가상 환경에 설치한다. [fixtures.py](tools/fixtures.py)와 [color_fixtures.py](tools/color_fixtures.py)에서 자체 표본과 해시 목록을 만든다.

[BuildRaw.ps1](tools/BuildRaw.ps1)은 고정한 LibRaw·libjpeg-turbo·zlib·GoPro 소스를 검증하고 `MoaRaw.dll`과 교체 가능한 `LibRaw.dll`을 준비한다. [raw_samples.py](tools/raw_samples.py)는 색상표와 해상도 표식을 사용해 재현 가능한 센서 데이터를 생성한다. `--raw`는 이 자체 표본으로 동작한다. 별도 공개 표본은 배포하지 않는다.

공개 원본을 이용하는 추가 검사는 선택 사항이다. [목록](tools/raw_reference_files.txt)의 표본은 약 1.91GB이며 일반 빌드와 앱 실행에는 필요 없다. 아래 첫 명령의 `--fetch`를 빼면 다운로드 없이 로컬 파일의 크기와 SHA-256만 대조한다. 외부 테스트 파일이 없어도 기본 검사 `--raw`를 실행할 수 있다.

```powershell
.\.tools\python\Scripts\python.exe -X utf8 tools/verify_raw_references.py --fetch
dotnet $smoke --camera-raw
```

포터블의 같은 검사는 [VerifyPortable.ps1](tools/VerifyPortable.ps1)에 `-ReferenceRaw`를 추가한다. 카메라 원본을 앱의 메모리 한도를 적용한 별도 프로세스로 읽는다.

[BuildFrameReader.ps1](tools/BuildFrameReader.ps1)은 FFmpeg 8.1.4와 빌드 도구의 SHA-256을 확인한다. [빌드 옵션](tools/build-ffmpeg.sh)은 동적 링크, 로컬 파일 입력, 영상 디코더와 색 변환을 사용한다. 네트워크와 인코더는 제외했다. 사용자 PC의 FFmpeg 설치는 필요하지 않다.

dav1d 소스 아카이브에는 Git 메타데이터가 없다. Meson이 버전 헤더를 생성할 때 `not a git repository` 메시지를 남길 수 있다. 이 경우 릴리스 버전으로 대체된다. 이번 빌드에서는 `vcs_version.h`에 1.5.5가 기록되고, 빌드 종료 코드 0과 AVIF 디코딩 성공을 확인했다.

기본 개발 실행 명령은 다음과 같다.

```powershell
. .\tools\Environment.ps1
dotnet run --project src/Viewer.App -c Release --no-restore
```

## 설치 파일과 포터블 패키지 만들기

공개 설치 파일은 [Inno Setup](https://jrsoftware.org/inno-setup/) 7.1.1을 사용한다. `BuildInstaller.ps1`이 공식 설치 도구의 해시와 서명을 확인하고 `.tools` 아래에 준비한다. `VerifyInstaller.ps1`은 기존 설치판과 데이터가 없는 테스트 계정에서 실행한다.

```powershell
.\tools\Package.ps1 -Public
.\tools\BuildInstaller.ps1
.\tools\VerifyInstaller.ps1
```

`-Public`을 지정해야 공개용 ZIP을 만든다. [수동 릴리스 절차](docs/RELEASING.md)에 따라 소스·샘플 ZIP과 함께 검증한다. `-Public`이 없는 명령은 기존 영상 플러그인을 포함하는 **로컬 개발 전용** 빌드를 만든다. 아래 예시는 그 개발 빌드의 회귀 검사다.

```powershell
.\tools\Package.ps1 -Name MoaView-local
.\tools\VerifyPortable.ps1 -Artifact .\artifacts\MoaView-local.zip -Cycles 1
python tools/verify_heic.py .\artifacts\MoaView-local
python tools/verify_samples.py .\artifacts\MoaView-local
```

이미 같은 이름이 있으면 기존 결과를 보존하고 중단한다. 새 이름으로 검증할 때는 `-Name`을 지정한다. `VerifyPortable.ps1`은 실행 파일을 구동하므로 직접 빌드해 신뢰하는 패키지에만 사용한다. `-Public`으로 기본 모드를 검사한다. `-InstallPlayback`을 함께 주면 임시 복사본에만 확장 기능을 내려받고 설치·전환·재생·무결성 오류 복구를 확인한다.

[SourceArchive.ps1](tools/SourceArchive.ps1)은 소스·테스트·빌드 스크립트·설계 문서와 의존성 고지문만 별도 ZIP으로 묶고, 원본과 압축 항목의 SHA-256을 비교한다. 실행용 ZIP을 만들려면 소스 압축을 푼 뒤 위 빌드 절차를 실행한다.

## 구조와 다음 단계

[기능별 참고 자료](docs/FEATURE_IDEAS.md)에서 추가한 아홉 가지 기능과 공개 설명서의 관련 항목을 확인할 수 있다.

- [Viewer.Core](src/Viewer.Core)는 정렬·선택·뷰포트·캐시와 디코더 통신을 담당한다.
- [Viewer.Web](src/Viewer.Web)의 가져오기는 중지했다. 모의 전송을 쓰는 개발용 시험에서만 호출할 수 있다.
- [Viewer.Imaging](src/Viewer.Imaging)과 [Native](src/Native)는 WIC, libwebp, libavif, dav1d, libheif, libde265(개발 빌드), LibRaw, GoPro VC-5, Little CMS와 애니메이션 합성을 담당한다. [Viewer.DecodeHost](src/Viewer.DecodeHost)가 사진을 별도 프로세스에서 읽고 매핑된 메모리로 전달한다.
- [Viewer.App](src/Viewer.App)은 WPF 창과 Windows 연동을 제공한다. [영상 재생](src/Viewer.App/Video)은 Windows 또는 선택 설치한 LibVLC를 사용한다. 프레임 이동은 별도 프로세스에서 [Media Foundation](src/Native/WindowsFrameReader.cpp) 또는 [FFmpeg](src/Native/FrameReader.cpp)를 사용한다.
- [구현 계획](IMPLEMENTATION_PLAN.md)에 원래 목표와 남은 출시 조건이 있다. [검증 기록](docs/VERIFICATION-0.8.1.md)은 실제 자료와 미확인 범위를 구분한다. [의존성 기록](licenses/COMPONENTS.txt)과 빌드 결과의 `licenses`에 출처와 고지문을 모았다.

## 권리와 배포 범위

[이용 및 라이브러리 교체 조건](licenses/COMPONENTS.txt)에 따라 앱을 사용하고 본인 사용을 위해 수정·재링크하거나 라이브러리 변경 사항을 디버깅할 수 있다. 자체 코드와 예제에 일반적인 재배포 라이선스를 지정하지 않았다. 외부 구성 요소의 권리는 해당 라이선스를 따른다. [배포 조건 검토](docs/DISTRIBUTION.md)에 공개용 구성과 남은 제약을 정리했다.
