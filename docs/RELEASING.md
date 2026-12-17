# Windows에서 수동 릴리스 만들기

빌드, 검사, 게시는 로컬 PC에서 진행한다. GitHub Actions 워크플로나 Git 훅은 사용하지 않는다. 커밋과 태그만으로 릴리스가 게시되지 않는다.

## 준비된 0.7.0 올리기

PowerShell 7에서 프로젝트 루트를 연다. Git for Windows, Python 3.12, GitHub CLI가 필요하다. 작업 폴더에 빌드용 Python이 있으면 그 버전을 먼저 사용한다.

아래 명령으로 파일만 검사한다. 이 단계는 오프라인에서 실행할 수 있다.

```powershell
.\tools\PublishRelease.ps1 -Tag v0.7.0
```

검사를 통과하면 `artifacts/releases/v0.7.0/`에 실행용, 샘플, 소스 ZIP과 `SHA256SUMS.txt`가 모인다. Git 태그와 소스가 일치하고 실행 ZIP에 사용자 데이터가 없으며 앱 버전과 내부 해시가 맞는지 확인한다. 원본 ZIP 또는 기존 준비 폴더의 내용이 달라지면 덮어쓰지 않고 멈춘다.

GitHub CLI 로그인 계정을 확인한다. 로그인이 필요한 경우에만 아래 두 번째 명령을 실행한다. 이미 등록한 SSH 키를 계속 사용한다.

```powershell
gh api user --jq .login
gh auth login --hostname github.com --git-protocol ssh --skip-ssh-key --web
```

**최초 한 번** `hssum9409/MoaView`가 아직 없고 로컬에 `origin`도 없을 때만 저장소 생성 옵션을 사용한다.

```powershell
.\tools\PublishRelease.ps1 -Tag v0.7.0 -Publish -CreateRepository
```

**이미 비공개 저장소를 만든 경우** 또는 업로드 중에 중단된 경우 아래 명령을 사용한다.

```powershell
.\tools\PublishRelease.ps1 -Tag v0.7.0 -Publish
```

게시 명령은 다음 순서로 동작한다.

1. 깨끗한 `main` 브랜치와 태그, 현재 버전, GitHub 계정, 비공개 여부와 푸시 주소를 확인한다. 새 저장소에는 SSH 주소로 `origin`을 연결한다.
2. `main`과 지정한 태그를 한 번에 푸시하고 `docs/RELEASE-0.7.0.md`를 본문으로 초안을 만든다. 이전 릴리스나 원격 태그를 강제로 바꾸지 않는다.
3. 네 파일을 첨부하고 초안에서 다시 내려받아 로컬 파일의 해시와 비교한다. 초안의 본문이나 파일이 다르면 멈춘다. 검증에 실패할 때는 초안을 확인한 뒤 재시도한다.
4. 검증을 통과한 초안을 최신 릴리스로 게시하고 주소를 출력한다. [최신 릴리스](https://github.com/hssum9409/MoaView/releases/latest)에서 실행용 ZIP을 확인한다.

직접 게시하려면 `main`과 태그를 푸시한 뒤 GitHub의 Releases에서 해당 태그를 선택하고, 버전별 릴리스 노트와 준비 폴더의 네 파일만 첨부한다. 저장소 접근 권한이 있는 사람만 다운로드할 수 있다. 공개 배포에 앞서 [구성 요소별 재배포 조건](../licenses/COMPONENTS.txt)을 확인한다.

## 다음 버전 준비하기

1. `Directory.Build.props`의 `Version`을 새 버전으로 바꾼다. README의 버전과 링크를 갱신하고 `docs/RELEASE-버전.md`를 작성한다.
2. [소스 빌드와 테스트](../README.md#소스에서-빌드하기)를 마친다. `python tools/sample_archive.py`는 이 과정에서 한 번만 실행한다.
3. 소스와 문서를 커밋하고 `main`의 새 커밋에 버전 태그를 붙인다. 아래 명령은 프로젝트 버전을 읽어 파일 이름을 정한다.

```powershell
$version = ([xml](Get-Content Directory.Build.props -Raw)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
git tag -a "v$version" -m "MoaView $version"
.\tools\Package.ps1
.\tools\SourceArchive.ps1
.\tools\VerifyPortable.ps1 -Artifact ".\artifacts\MoaView-$version-win-x64.zip" -Cycles 100
.\tools\PublishRelease.ps1 -Tag "v$version"
```

각 단계의 성공 여부와 변경 내용을 검토한 뒤 `-Publish`를 붙여 직접 게시한다. 이미 사용 중인 버전 이름으로 패키지를 다시 만들면 빌드가 중단된다.
