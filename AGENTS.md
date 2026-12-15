# arknights-ep-downloader (`AGENTS.md`)

**명일방주(Arknights) Monster Siren Records(塞壬唱片)** 공식 음원 API를 이용해 EP/OST를 검색하고 **Vorbis `.ogg`**로 변환·저장하는 독립 Avalonia 데스크톱 앱(`.NET 10.0` + `Avalonia 12.2.1`).

- **공식 API 엔드포인트:**
  - `GET https://monster-siren.hypergryph.com/api/albums` (앨범 목록, `coverUrl`, `artistes`)
  - `GET https://monster-siren.hypergryph.com/api/songs` (전체 곡 목록, `cid`, `name`, `albumCid`, `artists`)
  - `GET https://monster-siren.hypergryph.com/api/song/{cid}` (원본 무손실 `.wav` 등 `sourceUrl`, 공식 가사 `lyricUrl`)
- **아이콘:** Monster Siren Records 공식 512×512 아이콘(`https://web.hycdn.cn/siren/site/manifest/icon_512.png`)을 멀티사이즈 `Assets\app.ico`(256~16px)로 변환해 EXE 및 윈도우 아이콘에 적용.
- **OGG 변환 파이프라인 (`Services/OggDownloadService.cs`):**
  - `ffmpeg.exe` 자동 탐색(`AppContext.BaseDirectory` → `C:\ffmpeg\bin\ffmpeg.exe` → `PATH`).
  - 원본 오디오를 `%TEMP%`로 내려받은 뒤 `ffmpeg -y -i <src> -vn -c:a libvorbis -q:a <4|6|8|10>` + `title`/`artist`/`album` 메타데이터로 `.ogg` 저장 후 임시 파일 자동 삭제.
  - 선택적으로 앨범 커버(`cover.*`), 공식 가사(`.lrc`), **한국어 이중언어 번역 가사(`.ko.lrc`, `Services/LyricsTranslatorService.cs`)** 동시 저장 및 UI 탭 미리보기 지원.
- **EP 영상(`.mp4`) 다운로드 파이프라인 (`DownloadEpVideoAsync`):**
  - Monster Siren `detail.MvUrl` 직링크 우선, 비어 있으면 `yt-dlp.exe` 자동 탐색 후 `명일방주 공식 채널`(`[자막] 명일방주 EP`) 한국어 자막 영상을 최우선 검색(없으면 글로벌 `Arknights Official - Yostar` 폴백)해 최고 화질 `.mp4` 병합 저장.
  - CLI 검증: `dotnet "bin\Release\net10.0\ArknightsEpDownloader.dll" --verify-video <출력폴더> "<곡명>"`
- **빌드 / 패키징 / 검증:**
```powershell
dotnet build "H:\source\repos\arknights-ep-downloader\ArknightsEpDownloader.csproj" -c Release
.\publish.bat
dotnet "H:\source\repos\arknights-ep-downloader\bin\Release\net10.0\ArknightsEpDownloader.dll" --verify
```
- **패키징 출력:** `H:\source\repos\arknights-ep-downloader\publish\ArknightsEpDownloader.exe` (`win-x64`, `PublishSingleFile=true`, `IncludeNativeLibrariesForSelfExtract=true`, `.pdb` 제거).
