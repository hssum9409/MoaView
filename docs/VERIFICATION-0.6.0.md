# 모아뷰 0.6.0 검증 기록

2026년 12월 16일 · Windows 11 x64 · .NET SDK 10.0.405

[사용 안내](사용안내.txt)와 [표본 사용법](기능확인.txt)에 화면별 조작 순서를 기록했다. 이번 산출물은 로컬에서 시험한 Windows x64 포터블 버전이다. 실제 사용자의 기본 앱 등록, 설치, 서명, 공개 배포는 진행하지 않았다.

## 분할 화면과 창 크기

- **경계 조작**. 2×2의 오른쪽 가로 경계 위에서 가운데 병합 버튼이 나타나고, 버튼을 벗어난 선을 끌면 열 또는 행의 크기만 바뀌는지 검사했다. 오른쪽 아래를 선택하고 위와 합쳐서 한 칸으로 만든 뒤, 합친 칸을 우클릭해 **분리**를 선택했다. 원래 칸의 파일과 드래그로 정한 비율이 돌아왔다. 가려진 영상은 확인 구간에서 905ms의 재생 위치를 유지했고 음성 신호가 멈췄다. 왼쪽·오른쪽 두 쌍을 각각 합치기, 한 쌍만 되돌리기, 3열에서 두 열을 합치기, 가려진 동영상의 일시 정지와 복원도 검사했다.
- **조작부 숨김**. 커서가 올라간 칸에만 조작부가 표시되며 사진의 위치가 바뀌지 않는지 확인했다. 일반 하단 막대, 왼쪽 아래 작은 조작부, 전체 화면에서 아래쪽 가장자리로 접근할 때만 표시하는 설정을 함께 검사했다. 작은 창에서 음표 버튼을 추가했을 때 파일 이름이 잘리는 경우를 찾아 제목 영역을 조정했다.
- **최대화와 맞춤**. 수정 전 최대화한 창의 내용이 높이 1,032픽셀인 작업 영역 아래로 내려갔다. [창 크기 제한 처리](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-getminmaxinfo)와 [모니터별 작업 영역](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-monitorinfo)을 적용했다. 최대화 시 실제 내용의 하단과 작업 영역의 하단이 일치했고 F11에서는 1,920×1,080 전체를 사용했다. 작은 사진도 비율을 유지하며 한쪽 축이 창 크기에 닿는다. 수동 확대와 원본 표시도 확인했다.
- **두 모니터**. 두 대 모두 1,920×1,080, 96 DPI, 8비트 SDR였다. 모니터 간 이동, 창 위치 복원, 영상과 음성 진행, 별도 발표 창, 디스플레이가 사라지는 상황을 모의한 복귀 경로를 확인했다. Windows 디스플레이 설정은 그대로 두었다. HDR·ICC는 디코딩 수치와 가상 출력 조건으로 검사했다. 실제 HDR 패널의 밝기나 서로 다른 배율의 두 화면은 측정하지 않았다.

- **추가 확인**. 포터블 검사 이후 개발 빌드의 분할 화면 검사를 보강해 45건을 통과했다. 65ms마다 포인터 위치를 다시 확인하는 동안에도 병합 버튼이 유지되고, 다른 칸에 진입하면 사라졌다. 세 열 가운데 오른쪽 세로선에서 오른쪽 두 칸을 합쳤다. 영상이 보이는 칸의 입력 영역을 우클릭해 분리한 뒤에도 동일한 재생 세션이 남았다.

## 배경음악

- 음악 창을 열기만 했을 때 재생 엔진이 시작되지 않는지 확인했다. 중복 곡을 거르고 사진 탐색, 분할, 병합, 음소거한 영상과의 동시 재생 중 같은 음악 플레이어와 재생 위치 진행을 확인했다.
- 재생·일시 정지, 트랙 탐색, 음소거와 복귀, 곡이 끝났을 때 다음 곡, 한 곡 반복과 반복 끔, 목록을 비운 뒤 원본 파일 보존을 확인했다. WAV, MP3, FLAC, OGG, Opus, M4A, AAC, WMA, AIFF의 디코딩된 음성 샘플을 검사했다. [LibVLCSharp](https://docs.videolan.me/libvlcsharp/docs/getting_started.html)의 콜백에서 신호를 수집했고 PC 음량을 바꾸지 않았다. 실제 스피커와 헤드폰에서의 청취 검사는 포함하지 않았다.
- 시험용 두 곡은 [생성 스크립트](../tools/music_samples.py)로 만든 짧은 음원이다. 앱은 음악 목록의 경로를 재시작 후 자동으로 불러오지 않는다.

## 웹 사진

- 표시 영역에서 Ctrl+V를 눌러야 웹 주소에 접속한다. [AngleSharp 1.11.1](https://www.nuget.org/packages/AngleSharp/1.11.1)로 HTML을 읽고 `img`, `picture`, `srcset`, 일부 지연 로딩 속성과 대표 이미지 메타데이터를 찾는다. 별도 사진 디코더가 열 수 있는 파일만 표시한다. 브라우저 세션이나 쿠키를 가져오거나 스크립트를 실행하지 않는다.
- 주소와 리디렉션을 다시 검증하고 [ConnectCallback](https://learn.microsoft.com/en-us/dotnet/api/system.net.http.socketshttphandler.connectcallback?view=net-10.0)에서 연결할 IP를 확인한다. 주소 범위는 IANA의 [IPv4](https://www.iana.org/assignments/iana-ipv4-special-registry/iana-ipv4-special-registry.xhtml)와 [IPv6](https://www.iana.org/assignments/iana-ipv6-special-registry/iana-ipv6-special-registry.xhtml) 목록을 참고했다. 공개 HTTP·HTTPS 기본 포트로 직접 연결하며 프록시가 필요한 환경에서는 실패할 수 있다. 외부 이미지 서버에도 요청이 전달될 수 있다.
- HTML 2 MiB, 사진 한 장 32 MiB, 전체 128 MiB, 최대 48장, 최대 75초로 제한한다. 순서, 중복 URL과 동일 내용 제거, 손상 파일, 거부된 주소, 서버 오류, 일부 성공한 상태에서 **지금 보기**, Esc 취소, 늦은 응답이 새 파일을 덮지 않는지 검사했다.
- WPF 테스트용 데이터 객체로 Ctrl+V를 전달했다. 이 검사는 시스템 클립보드를 읽거나 바꾸지 않았다. WebP와 AVIF를 넘겨 보고 분할 화면의 선택한 칸에만 직접 PNG 링크를 열었다. **보관**이 새 하위 폴더에 원본과 바이트가 같은 파일을 생성하는지, 다른 칸이 사용하는 임시 사진은 유지하고 목록 전환 후에 해제하는지 확인했다. 일반 비트맵과 로컬 파일 붙여넣기도 검사했다.
- [MDN 공개 반응형 사진 예제](https://mdn.github.io/learning-area/html/multimedia-and-embedding/responsive-images/responsive.html)에 앱의 실제 HTTP 처리 경로로 접속해 사진 두 장을 표시했다. 로컬 사진으로 이동한 뒤 임시 폴더가 사라졌다. 이 검사는 인터넷 연결이 필요해 기본 포터블 검사에서 분리했다. 비정상 종료나 외부 프로그램이 파일을 잠근 경우에는 임시 파일이 남을 수 있다.

## 실행본과 입력 검사

- 포터블 ZIP 파일을 별도 한글 경로에 풀고 최상위 폴더가 하나인지 확인했다. 해시 454개와 목록 파일을 합친 455개가 206,617,622바이트였다. 실행 파일 버전은 0.6.0.0이다. 개발용 SDK 탐색 경로를 제외하고 동봉된 런타임과 사진·영상 처리 모듈을 로드했다.
- 실행 파일에 JPEG, WebP, AVIF, HEIC, MP4를 각각 넘기고 두 폴더를 역순으로 넘겼을 때 자연순으로 첫 사진을 여는지 확인했다. 한글 이름의 CBZ도 실행 인수로 열었다. 일곱 경우 모두 표시한 이름과 창 응답, 정상 종료를 검사했다. 기본 실행은 설정이나 썸네일 폴더를 만들지 않았다.
- 나머지 화면 검사는 ZIP에서 푼 앱 라이브러리와 런타임에 시험용 실행기만 붙여 수행했다. 표시 좌표, 키와 버튼, 드래그, 우클릭은 WPF 이벤트와 자체 창의 상태로 검사했다. 실제 사용 중인 마우스를 이동하거나 탐색기·폴더 대화상자를 직접 클릭하지 않았다.
- 1초로 설정한 슬라이드쇼에서 5초 동영상은 1,030ms에 다음 사진으로 넘어갔다. 영상 끝까지 재생과 건너뛰기 옵션, GIF·애니메이션 프레임 및 배속도 확인했다. 사진↔영상 왕복 100회에서 PNG로 돌아올 때마다 오디오 콜백 중지와 영상 파일의 배타적 열기를 검사했다. 빠른 키 입력 100회 후 마지막 사진이 나타났다.
- 초기 손상 파일 복구와 조기 종료, 같은 폴더 앞뒤 이동, 여러 폴더의 정렬과 순서, 목록 보관·별점·필터, 구간 북마크, 중복·유사 사진, 사본 변환, 압축 사진, 이어보기와 비교를 검사했다. 파일 연결은 격리한 임시 레지스트리 키에서 확인했다. [0.5.0의 별도 셸 검사](VERIFICATION-0.5.0.md)를 이번에 다시 실행하지 않았다.
- 영상 검사 로그에는 손상된 MP4의 `moov atom not found`, MJPEG·H.264·VP9의 `get_buffer() failed`와 일부 H.264의 `no frame!` 메시지가 남았다. 정상 파일에서 검사한 영상 출력·재생 진행·PCM·화면 전환·파일 해제 조건은 모두 충족했다. 로그만으로 전환 중 모든 프레임의 무손실 출력을 단정할 수 없다.
- 표본 ZIP에 담은 사진 33장을 한글 경로에서 디코딩했다. CBZ 내부의 파일 7개는 순서와 내용이 일치했다. MP4, WAV, MP3는 재생 검사에 쓴 파일과 같았다. HEIC 대표 사진은 독립적으로 디코딩한 FFmpeg의 같은 이미지와 RGB 표본 142,581개를 비교해 채널 값 평균 절대 오차 1.617과 p95 3을 확인했다.

첫 실행에서는 통과 항목이 410줄, 반복 실행에서는 411줄이었다. 반복 실행은 짧은 VP9 영상이 끝까지 재생되는지도 검사한다. 1초 슬라이드쇼에서 동영상이 넘어가는 시간은 반복 실행에서 1,024ms였다.

## 반복 검사와 속도

잠금 파일로 복원한 Release 빌드는 경고·오류 없이 끝났다. 단위 테스트 179개가 통과했고 건너뛴 항목은 없었다. 코드 공백 서식 검사도 통과했다. 개발 빌드에서 20개 시나리오의 검사 393건이 통과했다. 같은 포터블 ZIP을 두 번 새로 풀어 시험했고, 첫 실행에서 100회 왕복과 두 모니터를 포함한 [전체 검사](portable-checks-0.6.0.txt)를, 두 번째 실행에서 [반복 검사](portable-repeat-0.6.0.txt)를 수행했다. 테스트의 문자 인코딩을 조정하기 전 첫 로그에 포함된 일부 한글과 기호는 제대로 기록되지 않았다. 이 문서에 연결한 로그에서 임시 경로와 네이티브 메모리 주소는 생략했다.

실행 시간은 밀리초 단위다. 새 프로세스를 띄울 때부터 WPF가 12MP JPEG 미리보기를 그리는 첫 이벤트와 버튼 조작 준비까지 측정했다. 사진을 연 뒤 첫 1080p 영상의 출력과 음성 콜백까지의 시간은 별도다. 각 30개를 정렬해 15·16번째 평균을 중앙값으로, 29번째를 p95로 썼다. 운영체제의 파일 캐시를 비우지 않았으며 재부팅 직후의 화면 녹화나 물리 화면 지연은 측정하지 않았다.

| 측정 | JPEG 중앙값 | JPEG p95 | 조작 준비 p95 | 영상 p95 | 초기 미리보기 |
|---|---:|---:|---:|---:|---:|
| [1차](startup-0.6.0.csv) | 996 | 1148 | 1488 | 726 | 30/30 |
| [2차](startup-repeat-0.6.0.csv) | 997 | 1211 | 1602 | 729 | 30/30 |

첫 사진 p95는 두 차례 모두 설계 목표인 1초를 넘었다. 첫 영상은 두 측정 모두 2초 이내였다.

[같은 창에서의 탐색](metrics-0.6.0.csv)은 1,100×622, 96 DPI, WPF 렌더링 등급 2에서 각 조건을 30회 반복했다. 서로 다른 폴더에 원본을 복사해 앱의 이웃 파일 미리 읽기를 피했다.

| 조건 | 중앙값 | p95 |
|---|---:|---:|
| 캐시에 준비된 12MP 사진 | 3.88 | 4.72 |
| 준비되지 않은 12MP JPEG | 59.765 | 66.95 |
| 준비되지 않은 12MP WebP | 234.345 | 421.79 |
| 준비되지 않은 12MP AVIF | 369.09 | 606.55 |
| 준비되지 않은 12MP HEIC | 322.705 | 556.51 |
| 1만 항목 목록과 현재 사진 준비 | 31.70 | 85.77 |

이 측정에서 WebP p95는 목표 350ms를 71.79ms 초과했다. JPEG와 AVIF, 캐시된 사진과 대량 목록의 p95는 계획의 목표 범위였다.

1만 파일 중 5,000번째만 실제 사진이고 나머지는 확장자를 맞춘 빈 파일이다. 현재 항목 근처의 썸네일이 만들어지고 첫 항목은 가상화된 상태였다. 48MP 사진 미리보기와 원본 전환은 10회 모두 완료했다. 약 60ms 간격으로 조사한 뷰어와 해당 빌드의 디코더를 합친 전용 메모리는 표본에서 최대 719.4 MiB였다.

첫 성능 검사에서 종료 중인 디코더의 모듈 정보 조회가 Windows 오류 299로 중단됐다. 측정 도구가 이 경우와 이미 종료된 프로세스의 누락을 세도록 수정했다. 다시 측정한 디코더 표본은 145건이며 읽지 못한 표본은 0건이다. 디코더 표본이 하나도 없으면 검사에 실패하도록 했다. 순간 최대치는 수집 간격과 프로세스 전환에 따라 더 높을 수 있다.

## 재현 순서

[빌드 절차](../README.md)에 따라 SDK, 네이티브 라이브러리, 대형 표본을 준비한 작업 폴더에서 아래와 같이 실행했다. 같은 이름의 실행 폴더와 ZIP이 이미 있으면 덮어쓰지 않는다. 새로 푼 소스에서 시작하면 기존 결과를 보존할 수 있다. 공개 웹 예제는 별도 요청으로 검사한다.

```powershell
. .\tools\Environment.ps1
dotnet restore Viewer.slnx --configfile NuGet.Config --locked-mode
dotnet build Viewer.slnx -c Release --no-restore -v:q
dotnet test tests/Viewer.Tests -c Release --no-build --no-restore
dotnet format Viewer.slnx whitespace --no-restore --verify-no-changes
.\.tools\python\Scripts\python.exe tools/music_samples.py
.\.tools\python\Scripts\python.exe tools/sample_archive.py
.\tools\Package.ps1
.\tools\VerifyPortable.ps1 -Artifact .\artifacts\MoaView-0.6.0-win-x64.zip -Cycles 100 -StartupRuns 30 -MultipleDisplays
.\.tools\python\Scripts\python.exe tools/verify_heic.py
.\.tools\python\Scripts\python.exe tools/verify_samples.py
dotnet restore Viewer.slnx --configfile NuGet.Config --locked-mode
dotnet build Viewer.slnx -c Release --no-restore -v:q
dotnet test tests/Viewer.Tests -c Release --no-build --no-restore
dotnet format Viewer.slnx whitespace --no-restore --verify-no-changes
$s = 'tests/Viewer.Smoke/bin/Release/net10.0-windows/win-x64/Viewer.Smoke.dll'
dotnet $s --web-live
dotnet $s --bench 30
.\tools\VerifyPortable.ps1 -Artifact .\artifacts\MoaView-0.6.0-win-x64.zip -Cycles 1 -StartupRuns 30 -MultipleDisplays
dotnet $s --split
.\tools\SourceArchive.ps1
```

개별 화면 검사만 반복하려면 위의 `$s`를 사용한다. 두 대가 연결된 환경에서만 마지막 항목을 실행한다.

```powershell
foreach ($case in '--split','--music','--web','--displays') {
    dotnet $s $case
    if ($LASTEXITCODE) { throw "Failed $case" }
}
```

## 보관 파일

| ZIP | 바이트 | SHA-256 |
|---|---:|---|
| MoaView-0.6.0-win-x64.zip | 94,484,428 | B20DEB9720DE956BE8D837EE3564AE670EDDEAD11C36CE09235DD0ECD5515627 |
| MoaView-0.6.0-samples.zip | 1,565,607 | 0E92C8EB4480BCB9638F11A0FD38FD6FE69236D2FF6B4BC837DADB2406B9C2C0 |

소스 ZIP의 해시는 패키지를 만든 뒤 작업 폴더의 `artifacts/SHA256SUMS.txt`에 별도로 기록한다. 공개 배포 전에는 [의존성 기록](../licenses/COMPONENTS.txt)에 정리한 배포 조건 확인과 서명 작업이 남아 있다.
