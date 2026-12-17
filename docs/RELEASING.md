# Windows에서 공개 릴리스 만들기

[hssum9409/MoaView](https://github.com/hssum9409/MoaView)에서는 Windows x64 PC에서 수동으로 빌드하고 게시한다. GitHub Actions나 Git 훅은 사용하지 않는다. [배포 조건](DISTRIBUTION.md)에 버전별 포함 항목과 외부 구성 요소의 출처가 있다.

## 1. 입력 준비

PowerShell 7에서 프로젝트 루트로 이동한다. [빌드 도구와 선행 조건](../README.md#소스에서-빌드하기)을 확인한다. `Directory.Build.props`의 버전, 릴리스 노트, 사용자 안내와 소스 고지문이 같은 버전을 설명해야 한다. 기존 게시물·태그·작업 파일은 유지한다. 예전 빌드와 이름이 겹치면 확인용 빌드에 `-Name`을 사용한다.

```powershell
$version = ([xml](Get-Content Directory.Build.props -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
.\tools\Bootstrap.ps1
.\tools\BuildNative.ps1
.\tools\BuildRaw.ps1
.\tools\BuildFrameReader.ps1
.\tools\BuildFrameReader.ps1 -Windows
.\tools\BuildFrameReader.ps1 -PublicHeif
.\tools\PrepareSamples.ps1 -Large
$python = '.\.tools\python\Scripts\python.exe'
& $python -X utf8 tools/sample_archive.py
& $python -X utf8 tools/test_public_release.py
. .\tools\Environment.ps1
dotnet restore Viewer.slnx --configfile NuGet.Config --locked-mode
dotnet test tests/Viewer.Tests -c Release --no-restore
```

## 2. 공개용 실행 ZIP 검사

```powershell
$trial = "check-$version-$(Get-Date -Format yyyyMMddHHmmss)"
.\tools\Package.ps1 -Public -Name $trial
$zip = ".\artifacts\public-builds\$trial.zip"
& $python -X utf8 tools/verify_public_binary.py $zip --local-build
.\tools\VerifyPortable.ps1 -Artifact $zip -Public -InstallPlayback
```

- `Package.ps1 -Public`은 `artifacts/public-builds`에만 출력한다. 기본 `Package.ps1`과 `artifacts/releases`는 영상 라이브러리를 함께 넣는 로컬 개발용이다. 파일명이 같아도 공개용으로 쓰면 안 된다.
- `-InstallPlayback`은 검사용으로 푼 임시 폴더에 약 227 MB를 직접 다운로드한다. 설치, 프레임 이동, 변조 시 기본 재생 복귀와 재활성화를 검사한다. 이 옵션을 빼면 기본 경로를 오프라인으로 확인한다. 해당 PC에 Windows HEIF·HEVC 확장이 있으면 `-WindowsHeic`를 추가할 수 있다. 61개 원본이 이미 준비되어 있으면 `-ReferenceRaw`로 추가 확인한다.
- 새 의존성은 원본과 경로별 SHA-256을 먼저 대조한다. 라이선스, 소스, 교체 시험이 끝나면 `verify_public_binary.py`의 승인 목록을 갱신한다. 검사 실패를 숨기기 위해 기존 파일의 이름만 바꾸거나 새 해시로 덮어쓰지 않는다. 관리형·네이티브 라이브러리 변경 시 ZIP의 소스로 재빌드해 실제 교체를 검사한다.
- 게시할 때는 소스·문서·샘플과 커밋 이력도 검토한다. 개인 경로, 서명 키, 사용자 설정과 카메라 원본은 제외한다. 그 후 변경 사항을 `main`에 커밋한다.

## 3. 소스와 샘플 결합

커밋이 끝나면 공개용 ZIP을 다시 빌드한다. 실행 파일에 기록되는 Git 리비전을 최종 커밋과 일치시키기 위해 필요하다. 게시할 때 앱·디코더와 관리형 구성 요소 7개의 리비전을 태그와 대조하고 LibVLCSharp 바인딩 두 개는 해당 라이브러리의 소스 리비전과 비교한다.

```powershell
.\tools\Package.ps1 -Public
.\tools\VerifyPortable.ps1 -Public -Artifact ".\artifacts\public-builds\MoaView-$version-win-x64.zip" -InstallPlayback
.\tools\SourceArchive.ps1
# 태그를 만들기 전 로컬에서 작업 트리와 비교하는 선택 단계
& $python -X utf8 tools/prepare_release.py "v$version" --public --include-executable --candidate
```

`artifacts/candidates`는 현재 작업 파일과 대조한 로컬 후보용이다. 게시 도구는 이 폴더를 업로드하지 않는다. 실제 게시 전에는 깨끗한 `main`에서 새 버전에만 태그를 만들고 태그에 맞는 소스 ZIP을 검증한다.

```powershell
git tag -a "v$version" -m "MoaView $version"
.\tools\PublishRelease.ps1 -Tag "v$version" -Public -IncludeExecutable
```

위 준비 명령은 원격을 변경하지 않는다. `artifacts/public-releases/v버전`에 실행·소스·샘플 ZIP과 `SHA256SUMS.txt` 네 개만 준비한다. 태그와 소스가 다르거나 샘플이 바뀌거나 기존 준비본과 다르면 중단한다. 소스·샘플만 제공하는 경우에는 `-IncludeExecutable`을 생략한다. 예전 버전인 `v0.7.0`은 소스·샘플과 체크섬만 유지한다.

## 4. 명시적인 수동 게시와 확인

GitHub CLI의 해당 소유자 계정으로 인증한 PC에서 게시할 때만 다음 명령을 실행한다.

```powershell
.\tools\PublishRelease.ps1 -Tag "v$version" -Public -IncludeExecutable -Publish
```

스크립트는 공개 저장소, 푸시 주소, 태그, 현재 커밋과 릴리스 노트를 확인한다. 브랜치와 태그를 함께 푸시하고 초안을 만든 뒤 첨부 파일을 내려받아 다시 검사한다. 기존 게시물을 덮어쓰지 않는다. 브라우저에서 직접 올릴 경우에도 검증한 태그의 초안에 `docs/RELEASE-버전.md`와 `artifacts/public-releases/v버전`의 파일만 사용한다.

게시 후 로그아웃 상태에서 [최신 릴리스](https://github.com/hssum9409/MoaView/releases/latest)를 열고 첨부 파일을 빈 폴더에 받는다. 해당 폴더에 내려받은 ZIP과 체크섬만 있는 상태에서 게시 PC의 준비본과 비교한다.

```powershell
& $python -X utf8 tools/prepare_release.py "v$version" --public --include-executable --verify ".\artifacts\checks\download-v$version"
git ls-remote origin refs/heads/main "refs/tags/v$version" "refs/tags/v$version^{}"
```
