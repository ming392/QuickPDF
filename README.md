# QuickPDF 0.2.0

> 이 프로젝트의 코드는 AI(OpenAI Codex)를 사용하여 생성했습니다.

**여기는 사람이 썼습니다**

pdf를 보는 데에 방해가 되지 않도록 최대한 UI를 단순하게 제작한 간이 pdf reader 프로그램입니다.

Adobe PDF reader : 무겁습니다. 창의 상하좌우에 뜨는 UI들이 pdf를 가리는 경우가 발생했었습니다. 
                   실수로 유료 결제 기능을 클릭할 때 걸리는 버퍼링도 불편 요소입니다.
                   
Sumatra PDF : PDF 위에 쓰기 기능이 빈약하고, 앱 아이콘 디자인이 별로였습니다

PDFgear : pdf가 바로 열리지 않습니다(아주 잠깐 초기 화면을 거쳤다가 pdf가 열림). 
          리본 메뉴가 화면의 일부를 차지합니다. (화살표를 눌러 닫을 수 있긴 하지만, 처음 열릴 때부터 리본 메뉴가 닫혀 있다면 더 좋을 것입니다.)

그래서 
1. 적당히 가볍고,
2. UI가 pdf 화면을 가리지 않으며
3. pdf 자료 위에 펜 작성 등의 수정이 가능한
  
PDF reader를 바이브 코딩으로 제작중입니다.

버전별 수정 내용은 여기에 남겨두겠습니다.

- v0.1.0 한 탭의 PDF 열람 기능만을 제공하는 BASE Program
- v0.1.1 좌우 방향키로 이전·다음 페이지 이동 추가
- v0.2.0 여러 문서 탭, 검색, 텍스트 복사, 열람 위치 기억, 다크 모드, 인쇄 추가


**여기부터는 AI가 작성한 README입니다**

Windows 11 x64용 PDF 리더입니다. Windows용 ZIP을 원하는 위치에 풀고 **QuickPDF.exe**를 실행하세요. 실행본에 .NET 데스크톱 런타임이 포함되어 있습니다. 압축을 푼 폴더의 파일들을 함께 보관하세요.

PDF 여러 개를 창에 놓거나 **파일 열기**에서 선택하면 각각 탭으로 열립니다. 이미 열린 PDF를 다시 열면 해당 탭으로 이동합니다. 명령줄에서도 PDF를 바로 열 수 있습니다.

```powershell
.\QuickPDF.exe "C:\PDF\문서.pdf"
```

| 동작 | 조작 |
| --- | --- |
| 열기 | Ctrl+O 또는 PDF 여러 개 끌어놓기 |
| 다음 / 이전 탭 | Ctrl+Tab / Ctrl+Shift+Tab |
| 현재 탭 닫기 | Ctrl+W |
| 문서 검색 | Ctrl+F → 검색어 입력 → Enter |
| 다음 / 이전 검색 결과 | Enter 또는 F3 / Shift+Enter 또는 Shift+F3 |
| 선택한 텍스트 복사 | 페이지 안에서 텍스트를 드래그 → Ctrl+C |
| 인쇄 | Ctrl+P |
| 연속 스크롤 | 휠, ↑ / ↓, Page Up / Page Down |
| 이전 / 다음 페이지 | ← / → |
| 확대 상태에서 가로 스크롤 | Shift+← / Shift+→ |
| 화면 단위 스크롤 | Space / Shift+Space |
| 처음과 마지막 페이지 | Home / End |
| 페이지 번호로 이동 | Ctrl+G → 번호 입력 → Enter |
| 커서 기준 확대·축소 | Ctrl+휠 |
| 화면 중앙 기준 확대·축소 | Ctrl++ / Ctrl+- |
| 너비 맞춤 / 페이지 맞춤 | Ctrl+1 / Ctrl+2 |

탭마다 페이지와 확대율을 유지합니다. PDF를 닫고 다시 열면 마지막 페이지와 해당 페이지 안에서의 위치로 복귀합니다. 다크 모드는 앱의 배경과 도구 화면에 적용되며 PDF 페이지 색상은 원본대로 표시됩니다.

검색과 복사는 PDF 안에 텍스트가 있는 문서에서 사용할 수 있습니다. 암호로 잠긴 PDF에는 열기 오류를 표시합니다. 큰 페이지는 렌더링 상한을 적용하므로 최대 확대 시 세부가 흐려질 수 있습니다.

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

문서를 연 뒤 첫 페이지 크기로 화면을 구성하고, 보이는 페이지를 그립니다. 첫 렌더링 이후 나머지 페이지 크기를 작은 묶음으로 확인하면서 열람 위치를 유지합니다. 화면에 보이는 페이지에 대해서만 렌더링을 요청합니다. 비트맵 캐시는 페이지마다 최근 해상도의 결과 한 장을 보관하며, 96 MiB 예산 안에서 최근 사용 순서로 관리합니다. 다른 탭으로 전환하면 이전 탭의 비트맵을 해제합니다. 이 수치는 캐시 예산이며 앱 전체 메모리는 별도로 사용됩니다.

`IPdfDocument`는 PDF 페이지 크기 조회와 렌더링의 경계이고, `PdfViewport`는 페이지 좌표와 화면 좌표를 관리합니다. 현재는 읽기 전용입니다. 이후 주석 도구는 페이지 좌표 기반 오버레이를, 저장과 내보내기는 문서 세션을 이용하는 별도 서비스를 추가할 수 있습니다.

## MuPDF 라이선스

This software is based on MuPDF, developed by Artifex Software, Inc. and licensed under the Artifex Community License.

This software is based on MuPDF.NET, developed by Artifex Software, Inc. and licensed under the Artifex Community License.

QuickPDF 0.2는 MuPDF.NET 4.1.1을 사용합니다. 동봉된 Artifex Community License의 비상업적 사용 조건이 적용됩니다. 상업적 이용에는 Artifex의 상업용 라이선스가 필요합니다. [공식 패키지](https://www.nuget.org/packages/MuPDF.NET/4.1.1)

