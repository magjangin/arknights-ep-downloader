# Arknights EP Downloader (`arknights-ep-downloader`)

명일방주(Arknights) 공식 음원 사이트 **Monster Siren Records(塞壬唱片)**에서 EP / OST 음원을 조회하고 **Vorbis `.ogg`**로 변환·저장하는 독립 Avalonia 데스크톱 툴입니다.

## 주요 기능
- Monster Siren Records 공식 API(`/api/albums`, `/api/songs`, `/api/song/{cid}`) 연동 (총 944곡 · 306앨범 실시간 로드)
- `EP만 (OST 제외)` / `OST만` / `전체` 필터 및 `Instrumental 제외` 체크박스
- 곡명·앨범명·아티스트 검색 및 다중 선택 일괄 다운로드 / 앨범 전체 다운로드
- `ffmpeg` (`libvorbis`, 기본 `q=6` ~192kbps) 자동 변환 + 제목/아티스트/앨범 메타데이터 태깅
- 앨범 커버(`cover.jpg`/`.png`) 및 공식 가사(`.lrc`) + **한국어 이중언어 번역 가사(`.ko.lrc`)** 자동 생성·미리보기
- **공식 EP 가사 영상(`.mp4`) 다운로드:** Monster Siren `mvUrl` 우선, 없으면 `yt-dlp`로 **`명일방주 공식 채널`(`[자막] 명일방주 EP`) 한국어 자막 영상을 최우선** 검색(없으면 글로벌 `Arknights Official - Yostar` 폴백) 후 최고 화질 `.mp4` 저장

## 요구 사항
- `.NET 10` 데스크톱 런타임
- `ffmpeg.exe` (`PATH` 또는 `C:\ffmpeg\bin\ffmpeg.exe` 또는 실행 파일과 같은 폴더)
- *(선택)* `yt-dlp.exe` — 공식 EP 영상(`.mp4`) 다운로드 시 사용 (`PATH` / Python `Scripts` / 실행 파일 폴더 자동 감지)

## 실행 및 패키징
```powershell
# 실행 (패키징된 단일 EXE 우선)
.\run.bat

# 단일 EXE 패키징 (publish\ArknightsEpDownloader.exe)
.\publish.bat

# CLI 검증 (EP 1곡 OGG 변환 테스트)
dotnet "bin\Release\net10.0\ArknightsEpDownloader.dll" --verify
```
