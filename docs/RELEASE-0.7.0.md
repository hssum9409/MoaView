## Windows 11 x64 사진·동영상 뷰어

이 릴리스는 **소스와 기능 확인용 샘플**을 제공합니다. 설치 파일과 미리 빌드한 실행 파일은 포함하지 않습니다. Windows에서 직접 실행하려면 소스 ZIP을 풀고 [로컬 빌드 안내](https://github.com/hssum9409/MoaView/blob/main/README.md#소스에서-빌드하기)를 따라 주세요.

### 이번 버전에서 달라진 점

- 카메라 RAW 확장자 58종을 열기, 폴더 탐색, 썸네일, 분할 보기와 파일 연결 목록에 추가했습니다. 내장 미리보기가 있으면 먼저 표시합니다. 확대하거나 `1`을 누르면 센서 데이터를 현상합니다.
- 실제 카메라·스캐너 원본 61개로 35종의 RAW 확장자와 센서 TIFF를 확인했습니다. EIP는 자체 제작 예제로 확인했고 22종은 실제 원본 검증이 남아 있습니다. 지원되는 1억 화소 초과 2억 화소 이하 센서는 가로·세로를 절반으로 현상합니다.
- `F2 → 파일 연결 및 기본 앱`에서 연결 프로그램 등록 상태와 Windows 기본 앱을 구분해 확인할 수 있습니다. 기존 버전에서 옮길 때는 **새 버전 첫 실행 시 연결 경로 자동 갱신**을 켜고 **기존 연결을 이 버전으로 이전**을 한 번 누르세요. 기본 앱은 Windows에서 직접 선택합니다.
- 동영상과 GIF는 기본으로 반복합니다. 쉼표와 마침표로 한 프레임씩 이동하고 `L`로 반복을 전환합니다. 웹페이지 링크 가져오기는 꺼져 있습니다.

### 다운로드

- [소스 ZIP](https://github.com/hssum9409/MoaView/releases/download/v0.7.0/MoaView-0.7.0-source.zip)에는 `v0.7.0` 태그의 소스, 빌드 스크립트, 테스트와 문서가 들어 있습니다.
- [샘플 ZIP](https://github.com/hssum9409/MoaView/releases/download/v0.7.0/MoaView-0.7.0-samples.zip)에는 직접 만든 예제 41개와 안내서가 들어 있습니다.
- [SHA256SUMS.txt](https://github.com/hssum9409/MoaView/releases/download/v0.7.0/SHA256SUMS.txt)에는 위 두 ZIP의 SHA-256 값이 있습니다. PowerShell에서 `Get-FileHash .\MoaView-0.7.0-*.zip`으로 확인할 수 있습니다. GitHub가 자동 생성한 Source code 압축 파일은 체크섬 대상에서 제외됩니다.

[사용 안내](https://github.com/hssum9409/MoaView/blob/v0.7.0/docs/사용안내.txt) · [RAW 지원 범위](https://github.com/hssum9409/MoaView/blob/v0.7.0/docs/CAMERA-RAW.md) · [검증 기록](https://github.com/hssum9409/MoaView/blob/v0.7.0/docs/VERIFICATION-0.7.0.md)

[외부 구성 요소와 배포 조건](https://github.com/hssum9409/MoaView/blob/main/docs/DISTRIBUTION.md)을 확인하세요. MoaView 자체 코드에는 별도의 오픈소스 라이선스를 지정하지 않았습니다.
