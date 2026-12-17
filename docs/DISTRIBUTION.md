# MoaView 0.7.0 배포 조건 검토

2026년 12월 17일에 Windows x64 시험판과 `v0.7.0` 소스를 대조했다. 이 문서는 파일 구성과 공개 범위를 기록한다. 특정 국가의 특허 사용권이나 상용 배포에 대한 법률 의견을 제공하지 않는다.

## 공개하는 파일

- **소스** — `MoaView-0.7.0-source.zip`의 215개 파일은 [원본 태그](https://github.com/hssum9409/MoaView/tree/v0.7.0)와 일치한다. C#·C·C++ 소스, 테스트, 의존성 버전, 빌드 스크립트와 문서가 들어 있다. 빌드할 때 외부 라이브러리와 도구를 받는다. GitHub가 같은 태그에서 생성한 두 압축 파일은 내부 경로와 압축 방식이 다를 수 있다.
- **샘플** — `MoaView-0.7.0-samples.zip`에는 직접 생성한 미디어 41개와 안내서가 있다. [샘플 목록](../tools/sample_archive.py)과 파일별 바이트를 대조하고 CBZ와 EIP 안의 항목도 확인했다. 카메라 원본 61개는 [검증용 출처 목록](../tools/raw_reference_files.txt)에 주소와 해시만 기록했다. 번호 영상의 글자는 프레임에 그렸고 글꼴 파일은 포함하지 않았다. [Microsoft 글꼴 FAQ](https://learn.microsoft.com/en-us/typography/fonts/font-faq)
- **무결성** — `SHA256SUMS.txt`는 직접 첨부한 ZIP 두 개에만 적용된다. 로컬 실행 ZIP, 빌드 캐시, 사용자 설정과 썸네일은 게시하지 않는다.

MoaView 자체 코드와 샘플에는 별도의 오픈소스 라이선스를 부여하지 않았다. GitHub 공개 저장소에서 허용하는 열람·포크와 일반적인 수정·재배포 허가는 범위가 다르다. 외부 구성 요소의 권리는 각 원저작자에게 있으며 해당 라이선스가 적용된다. [GitHub의 저장소 라이선스 안내](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/licensing-a-repository)

## 실행 ZIP을 보류한 이유

시험판에 포함한 영상 재생 라이브러리와 플러그인에 대응하는 소스 묶음이 없다. 일부 빌드 경로도 프레임 처리 DLL 4개와 .NET 어셈블리 5개의 내장 디버그 정보에 남아 있었다. 공개용 소스·샘플에는 해당 파일이 없다. 다음 검토는 [패키징 스크립트](../tools/Package.ps1), [구성 요소 목록](../licenses/COMPONENTS.txt), [고정된 NuGet 의존성](../src/Viewer.App/packages.lock.json)과 로컬 실행 ZIP을 기준으로 한다.

| 구성 요소 | 확인한 파일과 조건 | 실행 파일 배포 전에 남은 일 |
|---|---|---|
| 영상 재생 | [VideoLAN.LibVLC.Windows 3.0.24](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows/3.0.24)의 코어 DLL 2개·플러그인 152개, [LibVLCSharp](https://github.com/videolan/libvlcsharp)와 WPF 바인딩 3.10.2 DLL 2개가 패키지와 바이트 단위로 일치했다. 패키지의 표기는 LGPL-2.1-or-later다. | [VideoLAN의 엔진·플러그인 안내](https://github.com/videolan/vlc/blob/master/doc/standalone/libvlc.md#license)에 따라 각 모듈과 포함된 의존성의 조건을 식별한다. 실제 버전의 원본·패치·빌드 자료와 바인딩 소스를 제공하고, 조건을 충족할 수 없는 모듈은 제외하거나 다시 빌드한다. |
| 프레임 이동 | [FFmpeg 8.1.4](https://ffmpeg.org/legal.html) DLL 4개를 동적으로 사용한다. [빌드 옵션](../tools/build-ffmpeg.sh)과 생성된 설정에서 공유 라이브러리 빌드, GPL·nonfree·네트워크·인코더 비활성화를 확인했다. FFmpeg·dav1d 소스, 설정과 고지문을 동봉했다. | 재배포본의 실제 DLL과 대응 소스를 다시 대조한다. 다운로드 페이지와 앱에 라이선스 및 소스 위치를 안내한다. 프레임 처리용 빌드 결과로 VLC 내부의 FFmpeg까지 판단할 수 없다. |
| HEIC | libheif 1.23.7과 libde265 1.1.3은 교체 가능한 DLL이다. 두 원본 소스, [빌드 설정](../tools/BuildImageLibraries.cmd), LGPLv3 및 GPLv3 전문을 확인했다. | 호환 DLL 교체와 수정 디버깅을 허용하고 설치·교체 절차를 확인한다. HEVC 특허 조건은 별도 검토한다. |
| 카메라 RAW | [LibRaw 0.23](https://www.libraw.org/about)의 LGPL 2.1 선택 경로를 사용한다. [MoaRaw.dll](../tools/raw/CMakeLists.txt) 안에는 LibRaw가 정적으로 링크된다. LibRaw·libjpeg-turbo·zlib·GoPro VC-5 소스 4개, 브리지 소스, 재빌드 자료와 IJG 문구를 확인했다. | DLL 내부 정적 결합에 대한 소스 제공·재링크 권한과 브리지의 배포 조건을 명시하고, 재빌드한 DLL을 교체해 검증한다. |
| 이미지 및 관리형 구성 요소 | libwebp, libavif, dav1d, Little CMS, .NET, AngleSharp, Microsoft.Data.Sqlite.Core, SQLitePCLRaw 등의 고지문을 확인했다. | 버전별 MIT·BSD·Apache-2.0·기타 조건과 추가 고지 파일을 최종 구성에 맞춰 유지한다. OpenMP 런타임 `vcomp140.dll`은 [Visual Studio 재배포 조건](https://learn.microsoft.com/en-us/visualstudio/releases/2019/redistribution)과 사용 중인 도구의 계약을 별도로 확인한다. |

## 실행 파일 배포 전 확인 기준

1. 실제 배포 파일별로 제공자, 버전, 해시, 선택한 라이선스, 수정 사항과 소스 경로를 연결한다. 동적 링크를 사용하더라도 함께 배포하는 라이브러리 자체의 소스 제공 조건을 확인한다. [LGPL 2.1 제4·6조](https://spdx.org/licenses/LGPL-2.1-only.html)와 [LGPL 3 제4조](https://spdx.org/licenses/LGPL-3.0-or-later.html)를 참조한다.
2. 다운로드 위치에서 대응 소스와 빌드 자료를 함께 제공한다. 라이브러리의 교체·재링크 및 수정 디버깅과 충돌하는 이용 조건이 없는지 검토한다. 패키지 이름이나 NuGet의 라이선스 표기만으로 모든 플러그인의 조건을 확정할 수 없다.
3. 대상 국가, 유료·무료 여부, 판매 방식과 디코더 구성에 맞게 [AVC](https://via-la.com/wp-content/uploads/2025/09/avcweb.pdf)와 [HEVC](https://accessadvance.com/wp-content/uploads/2025/07/HEVC-Advance-Program-Overview-November-2025-v2.pdf) 등 관련 특허의 적용 여부를 검토한다. 소스 공개만으로 특허 조건까지 해결된다고 가정하지 않는다.
4. 깨끗한 환경에서 다시 빌드하고 바이너리와 내장 디버그 정보의 로컬 경로를 검사한다. 압축 해제, 실행, 파일 무결성, 고지문·소스 접근과 라이브러리 교체를 재검증한다. 현재 [공개 릴리스 절차](RELEASING.md)는 실행 ZIP 업로드를 허용하지 않는다.
