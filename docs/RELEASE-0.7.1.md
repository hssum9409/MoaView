## 모아뷰 0.7.1 · Windows 11 x64 포터블

사진 한 장을 열고 같은 폴더의 사진과 영상을 넘겨 보세요. 여러 폴더 순차 탐색, 무작위 슬라이드쇼, 최대 4분할 화면, 배경음악, 영상과 GIF의 프레임 이동을 지원합니다.

### 시작하기

1. 첨부 파일에서 **`MoaView-0.7.1-win-x64.zip`**과 `SHA256SUMS.txt`를 받으세요. `Get-FileHash .\MoaView-0.7.1-win-x64.zip -Algorithm SHA256` 결과와 체크섬을 비교할 수 있습니다.
2. 쓰기 가능한 새 폴더에 압축을 모두 풀고 **`MoaView.exe`**를 실행하세요. .NET을 별도로 설치할 필요가 없습니다. 코드 서명이 없어 Windows에서 게시자를 확인할 수 없다는 경고가 나타날 수 있습니다.
3. 파일이나 폴더를 끌어다 놓으세요. `Ctrl+O`로 파일을 열고 `F2`에서 설정을 변경할 수 있습니다.

### 미디어 재생

기본 모드에서 WebP, AVIF, 카메라 RAW를 지원합니다. 영상·음악과 HEIC는 PC에 설치된 Windows 코덱에 따라 지원 범위가 달라집니다. 외부 자막, 구형 영상의 정밀 프레임 이동, HEIC의 투명도·HDR 처리가 필요하면 **F2 → 미디어 구성 요소 → 확장 기능 설치**를 선택하세요.

설치에 동의하면 NuGet.org와 GitHub FFmpeg-Builds에서 약 227 MB를 직접 받습니다. 앱이 파일을 검증한 뒤 `Data\Playback`에 저장합니다. 모든 모아뷰 창을 닫고 다시 열면 적용됩니다. 이 메뉴에서 Windows 기본 재생으로 되돌릴 수 있습니다. 사진과 동영상을 전송하지 않습니다.

### 기존 사용자와 개발자 안내

- 기존 설정과 별점을 유지하려면 모아뷰를 닫고 이전 폴더의 `Data`를 새 폴더로 복사하세요. 이전 DLL과 `libvlc`, `frames` 폴더는 복사하지 마세요. 파일 연결은 `F2 → 파일 연결 및 기본 앱`에서 이전할 수 있습니다.
- `MoaView-0.7.1-samples.zip`에는 직접 만든 미디어 41개와 안내서가 들어 있습니다. `MoaView-0.7.1-source.zip`은 앱 소스와 빌드·검증 도구입니다.
- 실행 ZIP의 `licenses` 폴더에서 라이선스, 교체 가능한 라이브러리의 소스와 빌드 방법을 확인하세요. [배포 파일 구성](https://github.com/hssum9409/MoaView/blob/v0.7.1/docs/DISTRIBUTION.md)과 [검증 범위](https://github.com/hssum9409/MoaView/blob/v0.7.1/docs/VERIFICATION-0.7.1.md)도 참고하세요.
