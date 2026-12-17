# 모아뷰 0.7.0 검증 기록

2026년 12월 16일 · Windows 11 x64 · .NET SDK 10.0.405 · 포터블 시험판

[사용 안내](사용안내.txt)와 [예제 사용법](기능확인.txt)을 함께 제공한다. 아래 결과는 이 작업 폴더에서 빌드한 0.7.0에 해당한다.

## 파일 연결

기존 화면은 연결 프로그램에 등록한 확장자만 보여 줬다. 이 때문에 체크 표시를 보고 곧바로 기본 앱이 바뀐 것으로 이해하기 쉬웠다. 서로 다른 폴더에 압축을 푼 버전 사이에서 열기 명령이 이전 실행 파일을 계속 가리키는 문제도 확인했다.

- 이번 버전은 체크로 등록할 확장자를 표시한다. 노란 점은 [Windows가 결정한 연결 정보](https://learn.microsoft.com/en-us/windows/win32/api/shlwapi/nf-shlwapi-assocquerystringw)에서 모아뷰로 확인된 항목에만 표시한다. Windows 설정에서 돌아와도 편집 중인 체크는 유지된다.
- **등록 후 Windows 기본 앱 설정 열기**는 등록을 마친 뒤 [모아뷰의 기본 앱 설정](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-default-apps-settings)을 연다. [기본 앱 선택](https://learn.microsoft.com/en-us/windows/apps/develop/windows-integration/default-apps-platform)은 사용자가 Windows에서 한다. 프로그램에서 사용자의 선택 값을 직접 수정하지 않는다.
- **기존 연결을 이 버전으로 이전**은 기존 확장자 목록과 `MoaView.<확장자>` 식별자를 유지한 채 열기 명령과 아이콘의 경로를 갱신한다. **새 버전 첫 실행 시 연결 경로 자동 갱신**은 사용자가 켜고 적용한 이후에만 작동한다. 새 ZIP을 풀고 그 안의 프로그램을 한 번 실행해야 한다. 새 버전 다운로드나 개인 설정 복사는 포함하지 않는다.
- [연결 검사](../tests/Viewer.Smoke/AssociationChecks.cs)는 별도 임시 키에서 85개 형식의 일괄 등록, 선택 해제, 경로에 공백이 있을 때의 인용부호, 설정 호출 대상, 이전 폴더 삭제, 동의 여부, 같은 버전과 하위 버전 실행, 타 프로그램 값 충돌과 등록 해제를 검사했다. Windows 설정을 여는 부분은 테스트 대역으로 확인했다.
- 실제 사용자의 연결은 읽기 전용으로만 확인했다. 16개 사진 형식의 후보 등록과 열기 명령이 일치했고 실제 기본 형식은 JPG와 PNG 2개였다. 두 경로 모두 0.5.0 실행본이었다. 검사 전후 기존 27개 확장자 상태와 열기 경로를 담은 조회 결과의 SHA-256도 일치했다. 실제 기본값 선택이나 탐색기 등록을 변경하는 검사는 수행하지 않았다.

## 카메라 RAW

- [탐색 목록과 방식별 제약](CAMERA-RAW.md)을 확인한다. 폴더·파일 선택·비교·분할 화면·Windows 등록에서 같은 58개 확장자를 사용한다. 실제 원본이 있었던 RAW 확장자는 35종이다. EIP는 자체 DNG 묶음으로 확인했고 나머지 22종의 실물 파일은 미검증이다. 파일 연결 등록은 디코딩 보증과 별개다.
- [공개 표본 목록](../tools/raw_reference_files.txt)에 카메라·스캐너 표본 61개의 출처, 바이트 수와 SHA-256을 기록했다. [raw.pixls.us](https://raw.pixls.us/)에서 CC0로 표시된 카메라 파일 59개와 ImageIO에 공개된 Lytro 표본 2개로 검사했다. 실제 사진은 실행본과 예제·소스 ZIP에 넣지 않았다. [원본 대조 도구](../tools/verify_raw_references.py)로 총 1,907,340,406바이트의 크기와 해시를 다시 검사하고 ZIP에서 실행한 61개의 파일명과 표시 방식을 대조했다. 기존 TIFF 확장자로 저장된 Kodak 센서 사진 1개도 이 표본에 포함된다.
- [카메라 검사](../tests/Viewer.Smoke/RawChecks.cs)에서 실제 사진 처리기와 같은 메모리·시간 제한을 적용했다. 화면 맞춤 시 45개에서 내장 미리보기를 사용했고 16개를 직접 디코딩했다. 원본 요청에서는 58개가 기본 해상도로 열렸다. 1억 화소가 넘는 Fujifilm GFX100 II, Hasselblad X2D 100C, Phase One IQ4는 각각 5831 × 4373, 5832 × 4375, 7102 × 5326으로 현상했다. 프레임 크기와 픽셀 분포, 현상 모드를 검사했다. 제조사 현상 프로그램과의 정밀한 색 일치 검사는 수행하지 않았다.
- 메모리 1.5 GiB 한도는 Windows 작업 개체의 [프로세스 커밋 한도](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-jobobject_basic_limit_information)다. 파일 매핑 페이지를 포함한 [작업 집합](https://learn.microsoft.com/en-us/windows/win32/memory/working-set)은 이 값과 다르다. 이번 실행본 검사 도중 사진 처리기의 최대 작업 집합이 약 1,621 MiB로 관찰됐다. 분할 화면의 여러 칸에서 동시에 현상하면 프로세스별로 메모리를 사용한다.
- GoPro HERO5부터 HERO11까지의 Black 기종과 FUSION 표본에서 VC-5 압축을 풀었다. Apple iPhone 12 Pro, Samsung Galaxy S23 Ultra, Ricoh GR IIIx, DJI의 DNG도 읽었다. [LibRaw의 카메라 목록](https://www.libraw.org/supported-cameras)은 참고용이며 각 모델의 모든 모드에 대한 시험 목록은 아니다.
- [직접 만든 색상표](../tools/raw_samples.py)로 내장 미리보기와 센서 원본의 차이, 색 채널과 미세 줄무늬, 미리보기 유무에 따른 세로 방향, ZIP 및 EIP 읽기와 손상 파일을 검사했다. 창에서는 폴더 이동과 썸네일, 100% 확대, 현상 중 파일 전환, 분할 화면 양쪽 확대, 파일 해시 보존을 확인했다.
- 곧바로 같은 DNG를 재사용할 때 축소 현상으로 해제한 디코더를 다시 열도록 수정했다. Windows 메모리 매핑의 끝이 실제 파일 길이보다 길었던 문제도 고쳐 CRW, X3F와 Raspberry Pi 파일을 다시 읽었다. 일부 카메라의 JPEG 처리 중 여분 바이트 경고가 있었으나 해당 표본도 화면 맞춤과 현상을 완료했다.
- [LibRaw](https://github.com/LibRaw/LibRaw/tree/81b02b2d1a20fccdf6cc957fe4a689671be37554)와 [GoPro VC-5](https://github.com/gopro/gpr/tree/446c736a38fb14f51343605c0780d347dc602f89) 등은 별도 DLL로 구성했다. LRI는 [Light 형식 설명](https://github.com/gennyble/lri-rs/blob/main/LRI.md), LFP와 LFR은 [Lytro 형식 설명](https://optics.miloush.net/lytro/TheFileFormat.aspx)과 공개 표본을 참조했다. [ARRIRAW](https://www.arri.com/en/learn/camera-systems/pre-postproduction/file-formats-data-handling/arriraw-faq)는 12비트 단일 프레임만 시험했다. 전용 색보정, 여러 렌즈의 합성, 재초점은 적용하지 않는다.

## 붙여넣기와 반복

- [붙여넣기 검사](../tests/Viewer.Smoke/WebChecks.cs)에서 일반 화면의 웹페이지 주소와 분할 화면의 이미지 주소가 사진을 바꾸지 않고 전송 요청을 만들지 않는지 확인했다. 로컬 비트맵과 파일 목록을 여는 동작은 유지됐다. 실제 클립보드 대신 WPF 데이터 객체를 사용했다.
- [반복 검사](../tests/Viewer.Smoke/RepeatChecks.cs)에서 기본 상태의 짧은 동영상과 원본에 반복 지정이 없는 GIF가 다시 시작했다. `L`은 현재 항목에만 적용됐다. GIF를 마지막 장에 멈춘 뒤 `Space`로 다시 볼 수 있었다. 분할 화면에서는 선택한 칸만 바뀌었다. 두 기본값의 저장과 다시 읽기를 확인했다.
- 슬라이드쇼에서는 동영상의 전체 반복보다 전환 타이머와 영상 종료가 우선한다. 슬라이드쇼를 중지할 때 기존 반복 설정이 복원됐다. APNG의 원래 유한 반복 횟수도 확인했다.

## 영상 프레임 이동

처음에는 일시 정지한 영상의 시간을 읽어도 화면에 표시된 장면과 일치하지 않는 경우가 있었다. 11번 장면에서 쉼표를 눌러도 10번으로 이동하지 않는 것을 픽셀로 재현했다. 현재는 첫 이동 때 화면 표본과 가까운 장면을 찾고 이후에는 [프레임 처리기](../src/Native/FrameReader.cpp)가 디코딩한 표시 순서와 시각을 사용한다.

- [영상 표본](../tools/frame_samples.py)은 장면마다 픽셀로 읽을 수 있는 고유 번호를 넣었다. H.264 24 fps, 30000/1001 fps 및 가변 프레임률, MKV 60 fps, WebM VP9, AV1, HEVC, MPEG-4, MJPEG, WMV, MPEG-2 프로그램 스트림, TS를 확인했다.
- [처리기 검사](../tools/verify_video_frames.py)는 96장짜리 영상 12개에서 첫 장부터 끝까지 왕복하고 여러 장씩 건너뛰었다. 처음과 끝에서 범위를 벗어나는 명령도 확인했다. 한 편당 215회, 총 2,580회 실제 픽셀에서 읽은 번호가 예상과 일치했다. 별도 장시간 표본에서도 23.976 fps, TS, 120 fps, 가변 프레임률의 장거리 이동과 3840 × 2160 영상의 연속 장면을 포함해 482회 추가 검사를 통과했다.
- [WPF 검사](../tests/Viewer.Smoke/VideoFrameChecks.cs)는 멈춘 화면에서 식별한 장면과 쉼표·마침표 키로 이동한 뒤 실제 그려진 화면, PNG 저장 결과를 대조했다. 5회 빠른 전진과 7회 후진, 재생 중 이동, 회전 영상, 탐색 막대 이동 직후, 분할 화면에서 활성 칸만 정지, 파일 전환 시 취소도 검사했다.
- 예제의 번호 영상은 24 fps로 4초간 96장을 보여 준다. 정확히 2초에서 49번이 표시되며 `Space`로 재생하면 해당 장면부터 이어진다. 시험용 제한 시간을 1 ms로 낮춰 시간 초과 안내와 다음 이동의 정상 작동을 확인했다.
- 처리기는 매번 로컬 파일 하나를 연다. [FFmpeg](https://ffmpeg.org/download.html) 8.1.4 소스의 서명과 SHA-256을 확인했다. [빌드 설정](../tools/build-ffmpeg.sh)은 네트워크와 인코더를 제외한다. 실행 ZIP에는 DLL, 소스 압축 파일, 빌드 자료와 고지문이 들어 있다.

## 빌드와 실행본 검사

- 잠금 파일로 의존성을 복원한 뒤 Release 빌드에서 경고와 오류가 없었다. 단위 검사 193개와 공백 형식 검사가 통과했다.
- 포터블 ZIP에서 파일 493개의 SHA-256을 대조했다. 한글 경로에 새로 푼 뒤 외부 SDK와 VLC 검색 경로를 제외하고 JPG·WebP·AVIF·HEIC·DNG·EIP·동영상·복수 폴더·CBZ를 열어 동봉한 런타임과 모듈을 확인했다.
- [포터블 검사 로그](portable-checks-0.7.0.txt)에 `PASS` 766줄을 기록했다. 반복되는 검사와 여러 영상의 같은 조작을 포함한 수치다. 사진과 영상을 섞어 100회 왕복할 때 음성 출력 중지와 파일 잠금 해제를 검사했다. 1920×1080, 96 DPI의 SDR 모니터 두 대에서 창 이동과 최대화, 전체 화면, 발표자 보기를 확인했다. 모니터 설정은 바꾸지 않았다. HDR 실제 출력은 이 장비에서 확인하지 못했다. 로그의 로컬 임시 경로와 메모리 주소는 가렸다.
- 예제의 일반 사진 33개와 RAW 예제 3개를 디코딩하고 CBZ 7페이지, 동영상 2개, WAV, MP3와 사용 안내를 대조했다. 독립적인 HEIC 확인용 사진은 1280×854였다. FFmpeg 참조와 비교한 RGB 평균 절대 오차는 1.617이었다.

작업 폴더에서 사용한 주요 명령은 다음과 같다. 전체 빌드의 준비 순서는 [개발 안내](../README.md)에 있다. 같은 이름의 ZIP은 덮어쓰지 않는다.

```powershell
. .\tools\Environment.ps1
.\tools\BuildRaw.ps1
.\.tools\python\Scripts\python.exe -X utf8 tools/raw_samples.py
dotnet restore Viewer.slnx --configfile NuGet.Config --locked-mode
dotnet build Viewer.slnx -c Release --no-restore -v:q
dotnet test tests/Viewer.Tests -c Release --no-build --no-restore
dotnet format Viewer.slnx whitespace --no-restore --verify-no-changes
$smoke = 'tests/Viewer.Smoke/bin/Release/net10.0-windows/win-x64/Viewer.Smoke.dll'
dotnet $smoke --association-audit
dotnet $smoke --associations
dotnet $smoke --raw
# 다음 명령은 공개 원본을 준비한 경우에만 실행한다.
.\.tools\python\Scripts\python.exe -X utf8 tools/verify_raw_references.py --log docs/portable-checks-0.7.0.txt
dotnet $smoke --web
dotnet $smoke --repeat-defaults
dotnet $smoke --video-frames
.\.tools\python\Scripts\python.exe -X utf8 tools/sample_archive.py
.\tools\Package.ps1
# 공개 표본을 준비한 경우만 -ReferenceRaw 추가
.\tools\VerifyPortable.ps1 -Artifact .\artifacts\MoaView-0.7.0-win-x64.zip -Cycles 100 -MultipleDisplays -ReferenceRaw
.\.tools\python\Scripts\python.exe -X utf8 tools/verify_heic.py
.\.tools\python\Scripts\python.exe -X utf8 tools/verify_samples.py
.\.tools\python\Scripts\python.exe -X utf8 tools/verify_video_frames.py --reader .\artifacts\MoaView-0.7.0-win-x64\frames\MoaView.FrameReader.exe --all
```

## 범위와 한계

영상의 첫 이동은 재생기의 시간과 정지 화면을 함께 사용한다. 동일한 화면이 길게 반복되거나 표시 시각이 불규칙한 영상에서는 처음 기준을 잡을 때 차이가 날 수 있다. 키프레임 간격이 크면 탐색이 느려질 수 있다. 처리기 제한 시간은 요청당 12초다. 기본 재생과 수동 프레임 처리가 지원하는 코덱 범위에는 차이가 있다.

영상 전환을 포함한 검사 중 H.264·VP9·MJPEG·MPEG-2의 재생기에서 `get_buffer() failed` 진단과 H.264의 `no frame!` 메시지가 일부 기록됐다. [0.6.0 검사](portable-checks-0.6.0.txt)에서도 같은 유형의 진단이 있었다. 해당 검사에서 표시 프레임, 재생 복귀와 종료를 확인했다. 모든 실제 영상, 특수 코덱과 모든 Windows 설정 조합을 보장하지 않는다. 이 빌드는 서명 및 공개 배포 전의 로컬 시험판이다.
