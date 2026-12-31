# arknights-ep-downloader (`AGENTS.md`)

**명일방주(Arknights) Monster Siren Records(塞壬唱片)** 공식 음원 API를 이용해 EP/OST를 검색하고 **Vorbis `.ogg`**로 변환·저장하는 독립 Avalonia 데스크톱 앱(`.NET 10.0` + `Avalonia 12.2.2`).

- **공식 API 엔드포인트:**
  - `GET https://monster-siren.hypergryph.com/api/albums` (앨범 목록, `coverUrl`, `artistes`)
  - `GET https://monster-siren.hypergryph.com/api/songs` (전체 곡 목록, `cid`, `name`, `albumCid`, `artists`)
  - `GET https://monster-siren.hypergryph.com/api/song/{cid}` (원본 무손실 `.wav` 등 `sourceUrl`, 공식 가사 `lyricUrl`)
- **아이콘:** Monster Siren Records 공식 512×512 아이콘(`https://web.hycdn.cn/siren/site/manifest/icon_512.png`)을 멀티사이즈 `Assets\app.ico`(256~16px)로 변환해 EXE 및 윈도우 아이콘에 적용.
- **기본 저장 폴더:** `%USERPROFILE%\Downloads\Arknights_EP_OGG` (`MainWindow.axaml.cs`).
- **한국어 제목 현지화 & 검색 (`Services/TitleLocalizationService.cs`, `Assets/ko_titles.json`):**
  - 내장 사전(`ko_titles.json`, `EmbeddedResource`) + 사용자 오버라이드(`%LocalAppData%\ArknightsEpDownloader\ko_titles_user.json`) + 자동 번역 캐시(`ko_titles_cache.json`) 순으로 중문/일문 제목을 **`한국어 (원제)`** 형식으로 병기하고, 띄어쓰기 무시 한국어/원제/앨범명/아티스트 통합 검색을 지원.
- **리듬게임 스타일 자켓 썸네일 리스트 (`Services/CoverThumbnailService.cs`, `MainWindow.axaml`):**
  - 좌측 곡 목록 각 행에 44×44 자켓 썸네일 + 2줄(곡명 / `[EP]`·`[OST]` 배지 + 앨범·아티스트) 표시. `ContainerPrepared` 기반 지연 로딩 + `Bitmap.DecodeToWidth(96)` 메모리 절약 + `%LocalAppData%\ArknightsEpDownloader\thumb_cache\` 디스크 캐시.
- **OGG 변환 파이프라인 (`Services/OggDownloadService.cs`):**
  - `ffmpeg.exe` 자동 탐색(`AppContext.BaseDirectory` → `C:\ffmpeg\bin\ffmpeg.exe` → `PATH`).
  - 원본 오디오를 `%TEMP%`로 내려받은 뒤 `ffmpeg -y -i <src> -vn -c:a libvorbis -q:a <4|6|8|10>` + `title`/`artist`/`album` 메타데이터로 `.ogg` 저장 후 임시 파일 자동 삭제.
  - 선택적으로 앨범 커버(`cover.*`), 공식 가사(`.lrc`), **한국어 이중언어 번역 가사(`.ko.lrc`, `Services/LyricsTranslatorService.cs` — 중복 줄 제거·이분 분할·450ms 요청 간격·429/503 지수 백오프 재시도)** 동시 저장 및 UI 탭 미리보기 지원.
  - **끝까지 만든 파일만 최종 이름을 갖는다**(`.part.ogg`/`.mp4.part` → 이름 바꾸기). 취소로 남은 반쪽 파일을 다음 실행이 "이미 존재"로 건너뛰던 문제를 막는다.
  - **이름이 같은 곡에는 곡 번호를 붙인다**(`MarkDuplicateNames`, 2026-12-27). 같은 앨범의 `意难平` 두 곡 중 뒤엣것이 "이미 존재"로 빠져 받을 수 없었다. 번호가 가장 작은 곡은 원래 이름을 쓴다.
  - **취소하면 `ffmpeg`·`yt-dlp`도 프로세스 트리째 끝낸다**(`RunToolAsync`). 기본 실행 타임아웃(`ffmpeg` 10분, `yt-dlp` 검색 1분)을 두며, `yt-dlp` 다운로드는 전체 시간을 제한하지 않고 응답 없는 연결만 `--socket-timeout 30`으로 끊는다. 종료 대기도 5초로 제한해 좀비 프로세스 고착을 막는다. 한 곡의 네트워크·디스크 오류는 실패로 세고 다음 곡으로 넘어간다.
  - **파일명 정제(`SanitizeFileName`)**는 Windows 예약 장치명(`CON`, `PRN`, `AUX`, `NUL`, `CONIN$`, `CONOUT$`, `COM1..9`, `LPT1..9`)과 끝 점/공백을 처리한다.
- **EP 영상(`.mp4`) 다운로드 파이프라인 (`DownloadEpVideoAsync`):**
  - Monster Siren `detail.MvUrl` 직링크 우선, 비어 있으면 `yt-dlp.exe` 자동 탐색 후 `명일방주 공식 채널`(`[자막] 명일방주 EP`) 한국어 자막 영상을 최우선 검색(없으면 글로벌 `Arknights Official - Yostar` 폴백)해 최고 화질 `.mp4` 병합 저장.
  - CLI 검증: `dotnet "bin\Release\net10.0\ArknightsEpDownloader.dll" --verify-video <출력폴더> "<곡명>"`
- **빌드 / 패키징 / 검증:**
```powershell
dotnet build "H:\source\repos\arknights-ep-downloader\ArknightsEpDownloader.csproj" -c Release
.\publish.bat
dotnet "H:\source\repos\arknights-ep-downloader\bin\Release\net10.0\ArknightsEpDownloader.dll" --verify
```
- **테스트:** `dotnet test "ArknightsEpDownloader.Tests\ArknightsEpDownloader.Tests.csproj" -c Release` (15개)
- **패키징 출력:** `H:\source\repos\arknights-ep-downloader\publish\ArknightsEpDownloader.exe` (`win-x64`, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, `.pdb` 제거).

## 화면 모양 (2026-12-23)

- `Styles/Hwa.axaml`은 도구 31곳이 함께 쓰는 공통 모양이다(버튼·탭 크기, 카드, 순서 번호, 빈 목록 안내). **이 저장소에서만 고치지 말 것.** 이 도구에만 필요한 모양은 `App.axaml`이나 화면 파일에 둔다. 강조색과 바탕색은 `App.axaml`의 `FluentTheme.Palettes`에 있다.
- 빈 목록에는 다음에 할 일을 적는다(`StackPanel Classes="empty"`). 목록 항목 수 바인딩은 `IsVisible="{Binding !#목록이름.ItemCount}"`.
- 화면 확인은 Avalonia.Headless로 실제 앱을 창 없이 띄워 그림으로 뽑아서 했다(어두운 테마). 마우스로 직접 눌러 보는 실기는 하지 않았다.

## 취소와 오류가 겹칠 때 (2026-12-24)

- `RunDownloadBatchAsync`의 바깥 `catch`는 예외 종류가 아니라 `ct.IsCancellationRequested`로 취소를 판단한다. 취소하는 순간 디스크·네트워크 오류가 함께 나면 `async void` 밖으로 새어 앱이 꺼질 수 있었다.

## 성능 (2026-12-30)

- 로그는 `AppendLog`가 모으고 `RefreshLog`가 100 ms마다 한 번 그린다. 화면에는 끝 40,000자만 남는다. 한 줄마다 `TextBox.Text`를 늘리면 줄 수의 제곱으로 느려진다.
- 테스트 프로젝트가 없어 빌드만 확인했다. 실제 창에서 눌러 보지는 않았다.

## 성능 (2026-12-31)

- 검색 입력(`OnSearchTextChanged`)에 150 ms `DispatcherTimer` 디바운스를 추가했다(빈 검색어·콤보/체크 필터는 즉시 반영, 창 종료 시 정지).
- `ApplyFilter()`의 다중 선택 복원에 `SongList.Selection.BeginBatchUpdate()`/`EndBatchUpdate()`를 적용하고, 곡 상세 커버 디코딩을 백그라운드 `Bitmap.DecodeToWidth(ms, 360)`로 옮겨 UI 스레드 차단을 줄였다.
