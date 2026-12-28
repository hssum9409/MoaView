# MoaView Windows x64 배포 조건

## 0.11.1 공개용 구성

공개 배포를 위한 기술 검토 기록이다. 공개 ZIP에는 `tools/Package.ps1 -Public`으로 만든 실행 파일을 사용한다. `-Public`을 생략하면 기존 로컬 검증용 패키지가 생성된다. 두 패키지의 파일명은 같을 수 있어 결과 폴더와 승인된 파일 구성을 모두 검사한다. [수동 게시 절차](RELEASING.md)를 참고한다.

| 항목 | 공개용 처리 |
|---|---|
| 사용자별 설치 파일 | [Inno Setup 7.1.1](https://jrsoftware.org/inno-setup/)의 수정하지 않은 설치 엔진을 사용한다. [사용 조건](https://jrsoftware.org/files/is/license.txt)에 따라 원래 저작권과 웹 주소 표시를 유지한다. 설치본은 공개 포터블과 같은 파일, 설치 표식과 제거 프로그램으로 구성된다. 설치 도구 입력과 사용법은 소스 ZIP에 있다. |
| 사용자 경로와 기호 | Release 빌드에서 내장 PDB를 끄고, 개발 PC 경로가 남았던 로컬 FFmpeg DLL을 제외한다. 압축을 풀어 앱·문서의 사용자 경로와 내장 디버그 정보, 원본 소스 압축 파일의 SHA-256을 검사한다. |
| 확장자별 파일 아이콘 | [BuildFileIcons.ps1](../tools/BuildFileIcons.ps1)이 앱의 [Theme.xaml](../src/Viewer.App/Theme.xaml)에 있는 기본 아이콘의 색과 도형을 그대로 사용해 확장자만 다르게 10가지 크기로 그린다. `MoaFileIcons.dll`은 실행 진입점이 없는 Windows 아이콘 리소스 파일이다. 글꼴 파일을 포함하지 않는다. |
| 전자책과 압축 파일 | PDF는 이 프로젝트의 [MoaPdf.cpp](../src/Native/MoaPdf.cpp)로 빌드한 MoaPdf.dll이 Windows에 포함된 Windows.Data.Pdf를 호출한다. EPUB, ZIP·CBZ와 자막은 자체 코드와 .NET으로 읽는다. 샘플 ZIP에는 직접 만든 문서와 기존 테스트용 미디어만 사용한다. |
| 영상과 음악 | 기본 재생은 Windows에 맡긴다. 기존 네이티브 LibVLC 본체와 플러그인 152개는 ZIP에 포함하지 않는다. 모듈별 조건은 [VideoLAN 안내](https://github.com/videolan/vlc/blob/master/doc/standalone/libvlc.md#license)를 따른다. |
| LibVLCSharp 3.10.2 | 관리형 바인딩 두 DLL은 [지정 리비전](https://github.com/videolan/libvlcsharp/tree/3082c09ca955131c705fc4767fde03e9c4a14999)의 데스크톱 소스로 빌드한다. 소스·라이선스·교체용 빌드 프로젝트와 사용법을 `licenses/LibVLCSharp-source.zip`에 넣는다. |
| HEIC | 기본 모드는 [Windows WIC](https://learn.microsoft.com/en-us/windows/win32/wic/heif-codec)를 사용한다. 선택 설치용 `extensions/heif.dll`은 libde265와 인코더를 제외한 libheif 1.23.7이다. 외부 디코더를 사용하는 인터페이스와 라이브러리 소스, 빌드 방법은 `licenses/heif-source` 및 `COMPONENTS.txt`에 있다. |
| 프레임 이동 | [Media Foundation](https://learn.microsoft.com/en-us/windows/win32/medfound/supported-media-formats-in-media-foundation)용 도우미와 선택 설치용 도우미를 분리한다. 후자의 빌드에 사용한 FFmpeg 8.1.4 입력은 `licenses/ffmpeg-source`에 있다. 외부에서 받는 [FFmpeg-Builds](https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/tag/autobuild-2026-11-30-12-45) 8.1 계열 바이너리와는 리비전이 다르며 해당 바이너리는 첨부하지 않는다. |
| 카메라 RAW | [LibRaw](https://www.libraw.org/about)의 LGPL 2.1 선택지를 적용하고 `LibRaw.dll`을 `MoaRaw.dll`에서 분리했다. `licenses/raw-source`에 소스와 빌드 스크립트를 넣었다. DCB·X3F·DNG 관련 고지와 libjpeg-turbo, IJG, zlib, GoPro VC-5 고지를 제공한다. OpenMP와 `vcomp140.dll` 의존성은 제거했다. |
| 나머지 의존성 | .NET 10과 Windows Desktop, AngleSharp, SQLite 계열의 승인된 255개 런타임 파일과 외부 고지문 17개를 경로·SHA-256 목록으로 대조한다. libavif, dav1d, WebP 및 Little CMS의 라이선스와 WebP 추가 특허 고지를 포함한다. |

### 설치판과 포터블 업데이트

설치판은 `%LOCALAPPDATA%\Programs\MoaView`를 기본 실행 위치로 사용한다. 데이터는 `%LOCALAPPDATA%\MoaView`에 별도 저장한다. 포터블판은 기존처럼 실행 파일 옆 `Data`를 사용한다. 제거 시 사용자 데이터는 삭제하지 않는다. 설치 시 가져오기는 새 프로필에만 적용하며 임의 DLL이나 캐시는 복사하지 않는다. 사용자 선택으로 포터블 데이터를 가져오면 현재 Windows 계정의 기존 모아뷰 등록도 함께 이전한다. Windows의 기본 앱 선택은 바꾸지 않는다.

기존 설치판보다 높은 버전의 설치 파일을 직접 열면 전용 업데이트 화면에 두 버전을 표시한다. 0.8.0·0.8.1이 넘겨준 설치 파일도 같은 경로를 사용한다. 처음 설치하거나 같은 버전을 다시 설치할 때는 설치 마법사가 열린다.

두 배포판 모두 F2에서 직접 확인할 수 있다. 새 대화형 설치와 포터블은 시작 시 확인이 기본이다. 기존 설치판의 선택은 유지하고 무인 설치는 지정하지 않으면 새로 켜지 않는다. 실행 중 6시간마다 [GitHub 정식 릴리스 API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)를 조회한다. 최근 15분 내 최신 상태를 확인했으면 자동 요청을 생략한다. 네트워크 오류는 다음 실행 또는 15분 뒤 다시 확인한다. 자동 설치는 별도로 켜야 하며 포터블의 선택을 설치판에 가져오지 않는다.

앱은 정식 버전의 설치 파일과 체크섬 목록을 대상으로 크기, API의 SHA-256, 목록의 단일 체크섬, 설치 파일 버전과 업데이트 지원 표시를 확인한다. 검증된 파일을 읽기 전용으로 열어 교체를 막고 Windows의 다운로드 출처 표시를 유지한 채 실행한다. 이 검사는 파일 손상과 교체를 감지한다. GitHub 게시 계정 자체의 침해를 판별하는 수단은 아니다.

‘지금 업데이트’는 재실행을 요청한다. ‘종료할 때 자동 업데이트’는 준비가 끝난 뒤 마지막 창을 닫을 때 설치하고 종료한다. [Inno Setup 무인 실행](https://jrsoftware.org/ishelp/topic_setupcmdline.htm) 시 기존 폴더, 배포판과 이전 버전을 검사한다. 파일 목록을 대조한 뒤 새 프로그램을 실행 검사하고 실패하면 이전 파일을 복원한다. 포터블은 [제거 프로그램 생성](https://jrsoftware.org/ishelp/topic_setup_uninstallable.htm)과 제거 등록을 건너뛰고 설치판 표시 파일을 만들지 않는다. 두 방식 모두 바로 가기와 연결 설정을 다시 선택하지 않는다.

### 고지 및 열람

설치 전에는 마법사에서 **라이선스 및 오픈소스**를 열어 배포본에 포함된 텍스트 고지와 Inno Setup 라이선스를 선택해 읽을 수 있다. 단순 실행에 고지문 동의를 강제하지 않는다. 설치 후와 포터블판은 F2에서 구성 요소 및 교체 방법을 열 수 있다. 실행 파일 옆 `licenses`에 라이선스 원문과 해당 소스를 함께 보관한다.

### 선택 설치와 이용 범위

설치 마법사에서 미디어 확장을 선택하거나 앱의 F2에서 사용자가 확인하면 [VideoLAN의 NuGet 패키지](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows/3.0.24)와 FFmpeg-Builds의 LGPL 공유 라이브러리를 각 제공자로부터 받는다. 앱은 정해진 원본 두 파일의 크기·해시를 확인하고 [목록](../src/Viewer.Core/PlaybackFiles.txt)에 있는 파일만 풀어 다시 검사한다. 검증되지 않은 파일을 게시하거나 미러링하지 않는다. `Data` 폴더는 재배포 대상에서 제외한다. 외부 패키지·개별 모듈의 권리와 가용성은 공급자에 달려 있다.

[구성 요소 고지](../licenses/COMPONENTS.txt)는 본인 사용을 위한 수정, 라이브러리 교체와 재링크, 해당 변경의 디버깅을 위한 역공학을 허용한다. [LGPL 2.1 제4·6조](https://spdx.org/licenses/LGPL-2.1-only.html), [LGPL 3 제4조](https://spdx.org/licenses/LGPL-3.0-or-later.html), [FFmpeg 배포 안내](https://ffmpeg.org/legal.html)를 참고했다. MoaView 자체 코드와 샘플에 포괄적인 오픈소스 라이선스를 지정하지 않았다. 배포를 허용한 외부 구성 요소의 권리는 그대로 유지된다.

이 검토는 지역별 코덱 특허 사용권, 유료·상용 배포 가능성이나 개별 계약 조건에 대한 법률 의견을 대신하지 않는다. 모아뷰 설치 파일과 ZIP 안의 모아뷰 실행 파일은 코드 서명이 없다. SHA-256은 파일 비교에 쓰며 Windows의 게시자 인증을 제공하지 않는다.

---

## 과거 검토 기록 · v0.7.0

2026년 12월 17일에 Windows x64 시험판과 `v0.7.0` 소스를 대조했다. 이 문서는 파일 구성과 공개 범위를 기록한다. 특정 국가의 특허 사용권이나 상용 배포에 대한 법률 의견을 제공하지 않는다.

### 공개하는 파일

- **소스** — `MoaView-0.7.0-source.zip`의 215개 파일은 [원본 태그](https://github.com/hssum9409/MoaView/tree/v0.7.0)와 일치한다. C#·C·C++ 소스, 테스트, 의존성 버전, 빌드 스크립트와 문서가 들어 있다. 빌드할 때 외부 라이브러리와 도구를 받는다. GitHub가 같은 태그에서 생성한 두 압축 파일은 내부 경로와 압축 방식이 다를 수 있다.
- **샘플** — `MoaView-0.7.0-samples.zip`에는 직접 생성한 미디어 41개와 안내서가 있다. [샘플 목록](../tools/sample_archive.py)과 파일별 바이트를 대조하고 CBZ와 EIP 안의 항목도 확인했다. 카메라 원본 61개는 [검증용 출처 목록](../tools/raw_reference_files.txt)에 주소와 해시만 기록했다. 번호 영상의 글자는 프레임에 그렸고 글꼴 파일은 포함하지 않았다. [Microsoft 글꼴 FAQ](https://learn.microsoft.com/en-us/typography/fonts/font-faq)
- **무결성** — `SHA256SUMS.txt`는 직접 첨부한 ZIP 두 개에만 적용된다. 로컬 실행 ZIP, 빌드 캐시, 사용자 설정과 썸네일은 게시하지 않는다.

MoaView 자체 코드와 샘플에는 별도의 오픈소스 라이선스를 부여하지 않았다. GitHub 공개 저장소에서 허용하는 열람·포크와 일반적인 수정·재배포 허가는 범위가 다르다. 외부 구성 요소의 권리는 각 원저작자에게 있으며 해당 라이선스가 적용된다. [GitHub의 저장소 라이선스 안내](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/licensing-a-repository)

### 실행 ZIP을 보류한 이유

시험판에 포함한 영상 재생 라이브러리와 플러그인에 대응하는 소스 묶음이 없다. 일부 빌드 경로도 프레임 처리 DLL 4개와 .NET 어셈블리 5개의 내장 디버그 정보에 남아 있었다. 공개용 소스·샘플에는 해당 파일이 없다. 다음 검토는 [패키징 스크립트](../tools/Package.ps1), [구성 요소 목록](../licenses/COMPONENTS.txt), [고정된 NuGet 의존성](../src/Viewer.App/packages.lock.json)과 로컬 실행 ZIP을 기준으로 한다.

| 구성 요소 | 확인한 파일과 조건 | 실행 파일 배포 전에 남은 일 |
|---|---|---|
| 영상 재생 | [VideoLAN.LibVLC.Windows 3.0.24](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows/3.0.24)의 코어 DLL 2개·플러그인 152개, [LibVLCSharp](https://github.com/videolan/libvlcsharp)와 WPF 바인딩 3.10.2 DLL 2개가 패키지와 바이트 단위로 일치했다. 패키지의 표기는 LGPL-2.1-or-later다. | [VideoLAN의 엔진·플러그인 안내](https://github.com/videolan/vlc/blob/master/doc/standalone/libvlc.md#license)에 따라 각 모듈과 포함된 의존성의 조건을 식별한다. 실제 버전의 원본·패치·빌드 자료와 바인딩 소스를 제공하고, 조건을 충족할 수 없는 모듈은 제외하거나 다시 빌드한다. |
| 프레임 이동 | [FFmpeg 8.1.4](https://ffmpeg.org/legal.html) DLL 4개를 동적으로 사용한다. [빌드 옵션](../tools/build-ffmpeg.sh)과 생성된 설정에서 공유 라이브러리 빌드, GPL·nonfree·네트워크·인코더 비활성화를 확인했다. FFmpeg·dav1d 소스, 설정과 고지문을 동봉했다. | 재배포본의 실제 DLL과 대응 소스를 다시 대조한다. 다운로드 페이지와 앱에 라이선스 및 소스 위치를 안내한다. 프레임 처리용 빌드 결과로 VLC 내부의 FFmpeg까지 판단할 수 없다. |
| HEIC | libheif 1.23.7과 libde265 1.1.3은 교체 가능한 DLL이다. 두 원본 소스, [빌드 설정](../tools/BuildImageLibraries.cmd), LGPLv3 및 GPLv3 전문을 확인했다. | 호환 DLL 교체와 수정 디버깅을 허용하고 설치·교체 절차를 확인한다. HEVC 특허 조건은 별도 검토한다. |
| 카메라 RAW | [LibRaw 0.23](https://www.libraw.org/about)의 LGPL 2.1 선택 경로를 사용한다. [MoaRaw.dll](../tools/raw/CMakeLists.txt) 안에는 LibRaw가 정적으로 링크된다. LibRaw·libjpeg-turbo·zlib·GoPro VC-5 소스 4개, 브리지 소스, 재빌드 자료와 IJG 문구를 확인했다. | DLL 내부 정적 결합에 대한 소스 제공·재링크 권한과 브리지의 배포 조건을 명시하고, 재빌드한 DLL을 교체해 검증한다. |
| 이미지 및 관리형 구성 요소 | libwebp, libavif, dav1d, Little CMS, .NET, AngleSharp, Microsoft.Data.Sqlite.Core, SQLitePCLRaw 등의 고지문을 확인했다. | 버전별 MIT·BSD·Apache-2.0·기타 조건과 추가 고지 파일을 최종 구성에 맞춰 유지한다. OpenMP 런타임 `vcomp140.dll`은 [Visual Studio 재배포 조건](https://learn.microsoft.com/en-us/visualstudio/releases/2019/redistribution)과 사용 중인 도구의 계약을 별도로 확인한다. |

### 실행 파일 배포 전 확인 기준

1. 실제 배포 파일별로 제공자, 버전, 해시, 선택한 라이선스, 수정 사항과 소스 경로를 연결한다. 동적 링크를 사용하더라도 함께 배포하는 라이브러리 자체의 소스 제공 조건을 확인한다. [LGPL 2.1 제4·6조](https://spdx.org/licenses/LGPL-2.1-only.html)와 [LGPL 3 제4조](https://spdx.org/licenses/LGPL-3.0-or-later.html)를 참조한다.
2. 다운로드 위치에서 대응 소스와 빌드 자료를 함께 제공한다. 라이브러리의 교체·재링크 및 수정 디버깅과 충돌하는 이용 조건이 없는지 검토한다. 패키지 이름이나 NuGet의 라이선스 표기만으로 모든 플러그인의 조건을 확정할 수 없다.
3. 대상 국가, 유료·무료 여부, 판매 방식과 디코더 구성에 맞게 [AVC](https://via-la.com/wp-content/uploads/2025/09/avcweb.pdf)와 [HEVC](https://accessadvance.com/wp-content/uploads/2025/07/HEVC-Advance-Program-Overview-November-2025-v2.pdf) 등 관련 특허의 적용 여부를 검토한다. 소스 공개만으로 특허 조건까지 해결된다고 가정하지 않는다.
4. 깨끗한 환경에서 다시 빌드하고 바이너리와 내장 디버그 정보의 로컬 경로를 검사한다. 압축 해제, 실행, 파일 무결성, 고지문·소스 접근과 라이브러리 교체를 재검증한다. v0.7.0에 사용한 절차는 실행 ZIP 업로드를 허용하지 않았다.
