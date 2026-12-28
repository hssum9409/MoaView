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
. .\tools\Environment.ps1
dotnet restore Viewer.slnx --configfile NuGet.Config --locked-mode
dotnet build Viewer.slnx -c Release --no-restore
dotnet test tests/Viewer.Tests -c Release --no-restore --no-build
.\tests\Viewer.Smoke\bin\Release\net10.0-windows\win-x64\Viewer.Smoke.exe --ebook-samples ".\artifacts\checks\$version\reading-samples"
& $python -X utf8 tools/sample_archive.py
& $python -X utf8 tools/test_public_release.py
```

## 2. 공개용 포터블 ZIP과 설치 파일 검사

```powershell
$trial = "check-$version-$(Get-Date -Format yyyyMMddHHmmss)"
.\tools\Package.ps1 -Public -Name $trial
$zip = ".\artifacts\public-builds\$trial.zip"
& $python -X utf8 tools/verify_public_binary.py $zip --local-build
.\tools\VerifyPortable.ps1 -Artifact $zip -Public -InstallPlayback
.\tools\BuildInstaller.ps1 -Name $trial
.\tools\VerifyInstaller.ps1 -Name $trial -InstallPlayback
```

- `Package.ps1 -Public`은 `artifacts/public-builds`에만 출력한다. 기본 `Package.ps1`과 `artifacts/releases`는 영상 라이브러리를 함께 넣는 로컬 개발용이다. 파일명이 같아도 공개용으로 쓰면 안 된다.
- `-InstallPlayback`은 검사용으로 푼 임시 폴더에 약 227 MB를 직접 다운로드한다. 설치, 프레임 이동, 변조 시 기본 재생 복귀와 재활성화를 검사한다. 이 옵션을 빼면 기본 경로를 오프라인으로 확인한다. 해당 PC에 Windows HEIF·HEVC 확장이 있으면 `-WindowsHeic`를 추가할 수 있다. 61개 원본이 이미 준비되어 있으면 `-ReferenceRaw`로 추가 확인한다.
- `BuildInstaller.ps1`은 공식 Inno Setup 7.1.1 x64 설치 도구의 서명과 SHA-256을 확인하고 `.tools`에만 준비한다. 방금 검증한 ZIP을 새 폴더에 푼 뒤 설치 표식만 추가하고 제거 목록을 생성한다. 같은 마법사와 확장자 목록을 쓰는 독립 시험으로 포터블 자동 탐색, 기존 연결 표시, 추가 선택과 이전 화면 복귀를 검사한다. 전용 업데이트 창(`UpdateWizard.iss`)도 별도로 실행해 두 버전의 표시, 진행률, 완료 버튼과 설치 옵션 생략을 검사한다. 이 시험에는 설치할 파일이나 등록 명령이 없다. 개인 경로와 버전 검사를 통과한 파일 옆에 `.built.json`을 기록한다.
- `VerifyInstaller.ps1`은 **기존 설치판, 사용자 데이터 폴더, 바로 가기가 없는 테스트 계정**에서 실행한다. 현재 사용자의 설치된 앱 목록에 시험 경로를 일시 등록한다. 바로 가기와 연결 옵션을 끈 상태로 설치하고, ZIP과 설치 파일의 전체 내용 일치, 설치판 화면과 AVIF 열기, 실행 중 차단, 잠금 오류 복구, 재설치, 제거와 기존 연결 유지 여부를 검사한다. 사용자 데이터 이전과 등록 변경은 별도 테스트 폴더와 임시 레지스트리 키를 사용한다. 격리된 포터블에서 시험용 릴리스 응답과 실제 설치 파일로 업데이트 알림, 다운로드와 취소, 재시작·종료 인수를 확인한다.
- 모아뷰가 이미 설치된 개발 PC에서는 `VerifyInstaller.ps1 -Isolated -InstallPlayback`을 사용한다. 같은 설치 파일로 위 검사를 실행하되, 이번 실행의 `setup-<GUID>\설치 테스트` 경로, 옆의 `MoaView` 데이터 폴더와 `MoaView.Verify_is1` 제거 항목을 사용한다. 새 시험 경로와 전용 인수를 모두 확인하며, 기존 설치판의 버전·경로·바로 가기·설정·실행 파일과 연결 명령·아이콘이 바뀌면 실패한다. 실제 계정에서 일반 설치판을 제거하지 않는다. 게시 후 다운로드 검사에서도 `-Isolated`를 함께 쓸 수 있다.
- `VerifyInstaller.ps1 -InstallPlayback`은 마법사의 실제 미디어 설치도 검사한다. 진행 중인 다운로드를 백그라운드로 전환하고, 설치 창이 끝난 뒤 뷰어 알림과 163개 파일의 해시를 확인한다. 파일이 잠긴 경우에도 앱을 설치할 수 있고, 정상 구성은 재사용하며, 제거 후에도 미디어가 유지되는지 확인한다. 시험 중에 만든 `%LOCALAPPDATA%\MoaView`가 검증한 미디어 파일만 포함하는 경우에만 해당 시험 폴더의 `verified-profile`로 옮긴다. 기존 사용자 데이터가 있으면 검사를 시작하지 않는다.
- 버전을 올릴 때는 이전 공개 설치판을 깨끗한 시험 계정에 설치한 뒤 새 설치 파일을 인수 없이 열어 전용 창에서 버전을 확인한다. **나중에**로 취소하면 이전 파일이 남아 있어야 한다. 다시 열고 **업데이트**를 선택해 완료 상태, 파일 해시와 설정을 확인한다. 설치판과 포터블 각각에서 **지금 업데이트** 시 한 번만 다시 실행되는지, **종료할 때 자동 업데이트** 시 창이 열리지 않는지도 확인한다. 실제 사용자 폴더를 시험에 사용하지 않는다.
- 미디어 검증까지 통과하면 `.verified.json`에 설치 파일, ZIP, 빌드 및 검증 스크립트의 해시가 남는다. 이 두 JSON 파일은 게시하지 않는다. 설치 파일이나 포터블 ZIP, 입력 스크립트가 바뀌면 새 이름으로 빌드하고 다시 검증한다.
- 새 의존성은 원본과 경로별 SHA-256을 먼저 대조한다. 라이선스, 소스, 교체 시험이 끝나면 `verify_public_binary.py`의 승인 목록을 갱신한다. 검사 실패를 숨기기 위해 기존 파일의 이름만 바꾸거나 새 해시로 덮어쓰지 않는다. 관리형·네이티브 라이브러리 변경 시 ZIP의 소스로 재빌드해 실제 교체를 검사한다.
- 게시할 때는 소스·문서·샘플과 커밋 이력도 검토한다. 개인 경로, 서명 키, 사용자 설정과 카메라 원본은 제외한다. 그 후 변경 사항을 `main`에 커밋한다.

## 3. 소스와 샘플 결합

커밋이 끝나면 공개용 ZIP을 다시 빌드한다. 실행 파일에 기록되는 Git 리비전을 최종 커밋과 일치시키기 위해 필요하다. 게시할 때 앱·디코더와 관리형 구성 요소 7개의 리비전을 태그와 대조하고 LibVLCSharp 바인딩 두 개는 해당 라이브러리의 소스 리비전과 비교한다.

```powershell
.\tools\Package.ps1 -Public
.\tools\VerifyPortable.ps1 -Public -Artifact ".\artifacts\public-builds\MoaView-$version-win-x64.zip" -InstallPlayback
.\tools\BuildInstaller.ps1
.\tools\VerifyInstaller.ps1 -InstallPlayback
.\tools\SourceArchive.ps1
# 태그를 만들기 전 로컬에서 작업 트리와 비교하는 선택 단계
& $python -X utf8 tools/prepare_release.py "v$version" --public --include-executable --include-installer --candidate
```

`artifacts/candidates`는 현재 작업 파일과 대조한 로컬 후보용이다. 게시 도구는 이 폴더를 업로드하지 않는다. 실제 게시 전에는 깨끗한 `main`에서 새 버전에만 태그를 만들고 태그에 맞는 소스 ZIP을 검증한다.

```powershell
git tag -a "v$version" -m "MoaView $version"
.\tools\PublishRelease.ps1 -Tag "v$version" -Public -IncludeExecutable -IncludeInstaller
```

위 준비 명령은 원격을 변경하지 않는다. `artifacts/public-releases/v버전`에 설치 EXE, 포터블·소스·샘플 ZIP과 `SHA256SUMS.txt` 다섯 개만 준비한다. 태그와 소스가 다르거나 샘플이 바뀌거나 기존 준비본과 다르면 중단한다. 포터블만 배포할 때는 `-IncludeInstaller`를 생략한다. 소스·샘플만 제공하는 경우에는 `-IncludeExecutable`과 `-IncludeInstaller`를 모두 생략한다. 예전 버전인 `v0.7.0`은 소스·샘플과 체크섬만 유지한다.

## 4. 명시적인 수동 게시와 확인

GitHub CLI의 해당 소유자 계정으로 인증한 PC에서 게시할 때만 다음 명령을 실행한다.

```powershell
.\tools\PublishRelease.ps1 -Tag "v$version" -Public -IncludeExecutable -IncludeInstaller -Publish
```

스크립트는 공개 저장소, 푸시 주소, 태그, 현재 커밋과 릴리스 노트를 확인한다. 브랜치와 태그를 함께 푸시하고 초안을 만든 뒤 첨부 파일을 내려받아 다시 검사한다. 기존 게시물을 덮어쓰지 않는다. 브라우저에서 직접 올릴 경우에도 검증한 태그의 초안에 `docs/RELEASE-버전.md`와 `artifacts/public-releases/v버전`의 파일만 사용한다.

게시 후 로그아웃 상태에서 [최신 릴리스](https://github.com/hssum9409/MoaView/releases/latest)를 열고 첨부 파일을 빈 폴더에 받는다. 해당 폴더에 내려받은 설치 파일, ZIP과 체크섬만 있는 상태에서 게시 PC의 준비본과 비교한다.

```powershell
& $python -X utf8 tools/prepare_release.py "v$version" --public --include-executable --include-installer --verify ".\artifacts\checks\download-v$version"
.\tools\VerifyInstaller.ps1 -Directory ".\artifacts\checks\download-v$version"
.\tests\Viewer.Smoke\bin\Release\net10.0-windows\win-x64\Viewer.Smoke.exe --update-feed
git ls-remote origin refs/heads/main "refs/tags/v$version" "refs/tags/v$version^{}"
```
