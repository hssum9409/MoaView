# Windows에서 공개 릴리스 만들기

[hssum9409/MoaView](https://github.com/hssum9409/MoaView)는 GitHub Actions나 Git 훅 없이 로컬 PC에서 수동으로 게시한다. 공개 릴리스에는 **소스 ZIP, 샘플 ZIP, 두 ZIP의 SHA256SUMS.txt**만 첨부한다. GitHub가 태그로 만든 Source code 압축 파일 두 개는 별도로 표시된다.

실행용 ZIP과 개발 도구는 로컬 검증용이다. [배포 조건 검토](DISTRIBUTION.md)에서 실행 파일을 보류한 이유와 재검토 항목을 확인한다. `artifacts/releases/`와 이전 버전의 이동용 ZIP에는 로컬 실행 파일이 포함될 수 있다. 공개 첨부 파일은 항상 `artifacts/public-releases/`에서 고른다.

## 새 버전 준비

Windows x64에서 PowerShell 7, Git for Windows, Python 3.12를 사용한다. 명령은 프로젝트 루트에서 실행한다. `python tools/test_public_release.py`로 공개용 파일 검사 규칙을 오프라인에서 테스트할 수 있다. 스크립트로 게시할 때는 GitHub CLI 인증이 필요하다. 브라우저에서도 직접 게시할 수 있다.

1. `Directory.Build.props`의 버전을 바꾸고 README와 `docs/RELEASE-버전.md`의 링크·본문을 갱신한다. [빌드와 테스트](../README.md#소스에서-빌드하기)를 진행하고 `tools/PrepareSamples.ps1 -Large`로 만든 자료에서 `python tools/sample_archive.py`를 한 번 실행한다.
2. 소스·문서·샘플과 커밋 이력에 비밀 정보, 개인 경로, 사용자 설정, 외부 카메라 원본 또는 배포가 확인되지 않은 파일이 없는지 검토한다. 공개 커밋 이메일도 확인한다. 변경 사항을 `main`에 커밋하고 깨끗한 작업 폴더에서 **새 버전에만** 아래 명령을 실행한다.

```powershell
$version = ([xml](Get-Content Directory.Build.props -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
git tag -a "v$version" -m "MoaView $version"
.\tools\SourceArchive.ps1
.\tools\PublishRelease.ps1 -Tag "v$version" -Public
```

`-Public`은 소스 ZIP과 태그를 파일별로 대조한다. 샘플 목록과 각 항목을 생성 원본과 대조하고 공개용 체크섬을 새로 만든다. 공개 준비 폴더에 추가 파일이 있거나 이전 준비본과 내용이 다르면 중단한다. 기존 태그와 게시된 릴리스를 덮어쓰지 않는다.

## 수동 게시

이미 게시된 `v0.7.0`의 두 ZIP과 생성 원본이 로컬에 있다면 아래 명령으로 재검사만 할 수 있다. 이 버전의 소스 ZIP은 최초 태그를 그대로 보존하므로 공개용 게시 스크립트는 현재 `main`에서 실행한다.

```powershell
.\tools\PublishRelease.ps1 -Tag v0.7.0 -Public
```

새 버전을 올릴 때는 `gh api user --jq .login`으로 계정을 확인하고 아래 명령을 실행한다.

```powershell
.\tools\PublishRelease.ps1 -Tag "v$version" -Public -Publish
```

- 스크립트가 `main`, 태그, 계정, 공개 여부와 푸시 주소를 확인한다. 공개 저장소에서 `-Public`을 생략하면 게시가 거부된다. `-CreateRepository`는 비공개 저장소를 만들던 기존 옵션이며 공개 모드와 함께 사용할 수 없다.
- 브랜치와 태그를 한 번에 푸시하고 릴리스 초안을 만든다. 대상 파일이 정확히 세 개일 때만 업로드한다. 초안에서 파일을 다시 받아 SHA-256과 태그를 확인한 후 게시한다. 전송이 중단되면 같은 명령을 다시 실행할 수 있다. 초안의 본문이 다르거나 예상 밖의 첨부 파일이 있으면 중단한다.
- 브라우저에서 게시할 때는 `git push --atomic -u origin refs/heads/main "refs/tags/v$version"`으로 두 참조를 보낸다. GitHub Releases에서 해당 태그를 선택하고 버전별 릴리스 노트와 `artifacts/public-releases/v버전/`의 세 파일만 사용한다.

## 게시 확인

로그아웃 상태에서 [최신 릴리스](https://github.com/hssum9409/MoaView/releases/latest)와 첨부 파일을 열어 본다. 세 파일만 받은 폴더에서 `Get-FileHash .\MoaView-*-*.zip`의 결과를 `SHA256SUMS.txt`와 비교한다. 게시 PC에서 아래처럼 내려받은 폴더를 지정하면 원래 준비본과도 대조할 수 있다.

```powershell
python tools/prepare_release.py "v$version" --public --verify ".\artifacts\checks\download-v$version"
```

별도로 `git ls-remote origin refs/heads/main "refs/tags/v$version" "refs/tags/v$version^{}"`으로 브랜치, 태그 객체와 태그가 가리키는 커밋을 확인한다.
