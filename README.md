# QuickPDF 0.1.0

> 이 프로젝트의 코드는 AI(OpenAI Codex)를 사용하여 생성했습니다.

Windows 11 x64용 PDF 리더입니다. Windows용 ZIP을 원하는 위치에 풀고 **QuickPDF.exe**를 실행하세요. 실행본에 .NET 데스크톱 런타임이 포함되어 있습니다. 압축을 푼 폴더의 파일들을 함께 보관하세요.

PDF를 창에 놓거나 **파일 열기**를 누르면 됩니다. 명령줄에서 PDF를 바로 열 수도 있습니다.

```powershell
.\QuickPDF.exe "C:\PDF\문서.pdf"
```

| 동작 | 조작 |
| --- | --- |
| 열기 | Ctrl+O 또는 PDF 끌어놓기 |
| 연속 스크롤 | 휠, 방향키, Page Up / Page Down |
| 화면 단위 스크롤 | Space / Shift+Space |
| 처음과 마지막 페이지 | Home / End |
| 페이지 번호로 이동 | Ctrl+G → 번호 입력 → Enter |
| 커서 기준 확대·축소 | Ctrl+휠 |
| 화면 중앙 기준 확대·축소 | Ctrl++ / Ctrl+- |
| 너비 맞춤 / 페이지 맞춤 | Ctrl+1 / Ctrl+2 |

한 창에 문서 하나를 표시합니다. 암호로 잠긴 PDF에는 열기 오류를 표시합니다. 큰 페이지는 한 페이지당 렌더링 상한을 적용하므로 최대 확대 시 세부가 흐려질 수 있습니다.

## Windows 파일 연결

압축을 푼 폴더에서 아래 명령을 실행하면 현재 사용자 계정의 PDF **연결 프로그램**에 QuickPDF가 등록됩니다. Windows 설정의 **앱 → 기본 앱**에서 원할 때 QuickPDF를 PDF 기본 앱으로 지정할 수 있습니다. 폴더를 옮긴 뒤에는 새 위치에서 등록 명령을 다시 실행하세요.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Register-QuickPDF.ps1
```

등록을 제거하려면 같은 명령 뒤에 `-Remove`를 붙이세요.

## 소스 빌드

Windows x64의 .NET 10 SDK와 NuGet 접속이 필요합니다. 소스 ZIP을 푼 뒤 프로젝트 폴더에서 실행하세요.

```powershell
dotnet restore --locked-mode -r win-x64 -p:SelfContained=true
dotnet publish --no-restore -c Release -r win-x64 --self-contained true -o .\publish
```

`publish\QuickPDF.exe`를 실행하세요. 아이콘을 변경한다면 `Assets\make_icon.py`를 Python 3으로 실행해 ICO를 다시 만들 수 있습니다.

## 구현 구조

문서를 연 뒤 첫 페이지 크기로 화면을 구성하고, 보이는 페이지를 그립니다. 첫 렌더링 이후 나머지 페이지 크기를 작은 묶음으로 확인하면서 열람 위치를 유지합니다. 화면에 보이는 페이지에 대해서만 렌더링을 요청합니다. 비트맵 캐시는 페이지마다 최근 해상도의 결과 한 장을 보관하며, 96 MiB 예산 안에서 최근 사용 순서로 관리합니다. 이 수치는 캐시 예산이며 앱 전체 메모리는 별도로 사용됩니다.

`IPdfDocument`는 PDF 페이지 크기 조회와 렌더링의 경계이고, `PdfViewport`는 페이지 좌표와 화면 좌표를 관리합니다. 현재는 읽기 전용입니다. 이후 주석 도구는 페이지 좌표 기반 오버레이를, 저장과 내보내기는 문서 세션을 이용하는 별도 서비스를 추가할 수 있습니다.

## MuPDF 라이선스

This software is based on MuPDF, developed by Artifex Software, Inc. and licensed under the Artifex Community License.

This software is based on MuPDF.NET, developed by Artifex Software, Inc. and licensed under the Artifex Community License.

QuickPDF 0.1은 MuPDF.NET 4.1.1을 사용합니다. 동봉된 Artifex Community License의 비상업적 사용 조건이 적용됩니다. 상업적 이용에는 Artifex의 상업용 라이선스가 필요합니다. [공식 패키지](https://www.nuget.org/packages/MuPDF.NET/4.1.1)

