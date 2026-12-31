using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ArknightsEpDownloader.Models;
using ArknightsEpDownloader.Services;

namespace ArknightsEpDownloader;

public partial class MainWindow : Window
{
    private readonly MsrApiClient _api = new();
    private readonly OggDownloadService _downloader;
    private readonly TitleLocalizationService _titleLocalizer;
    private readonly CoverThumbnailService _thumbnails;
    private const int MaxCoverCacheEntries = 48;
    private readonly Dictionary<string, Bitmap> _coverCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _coverCacheOrder = new();

    private List<SongCatalogItem> _allSongs = [];
    private List<SongCatalogItem> _filteredSongs = [];
    private SongCatalogItem? _currentSong;
    private CancellationTokenSource? _downloadCts;
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _titleTranslateCts;
    private readonly CancellationTokenSource _windowCts = new();
    private readonly StringBuilder _logBuilder = new();
    private readonly DispatcherTimer _searchDebounceTimer;
    private bool _isDownloading;
    private bool _suppressSelectionChanged;
    private bool _isClosed;

    public MainWindow()
    {
        InitializeComponent();
        _downloader = new OggDownloadService(_api);
        _titleLocalizer = new TitleLocalizationService(_downloader.Translator);
        _thumbnails = new CoverThumbnailService(_api);
        _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _searchDebounceTimer.Tick += (_, _) =>
        {
            _searchDebounceTimer.Stop();
            if (!_isClosed) ApplyFilter();
        };

        var defaultDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads",
            "Arknights_EP_OGG");
        OutputDirBox.Text = defaultDir;

        var ffmpeg = OggDownloadService.ResolveFfmpegPath();
        AppendLog(ffmpeg is not null
            ? $"ffmpeg 감지됨: {ffmpeg}"
            : "[경고] ffmpeg.exe를 찾지 못했습니다. PATH 또는 C:\\ffmpeg\\bin\\ffmpeg.exe를 확인하세요.");
        var ytDlp = OggDownloadService.ResolveYtDlpPath();
        AppendLog(ytDlp is not null
            ? $"yt-dlp 감지됨: {ytDlp} (EP 영상 .mp4 지원)"
            : "[안내] yt-dlp.exe 미감지 (MSR 공식 mvUrl이 있는 곡만 영상 다운로드 가능)");

        Opened += async (_, _) => await LoadCatalogAsync();
        Closed += (_, _) =>
        {
            _isClosed = true;
            _searchDebounceTimer.Stop();
            _downloadCts?.Cancel();
            _previewCts?.Cancel();
            _previewCts?.Dispose();
            _previewCts = null;
            _titleTranslateCts?.Cancel();
            _titleTranslateCts?.Dispose();
            _titleTranslateCts = null;
            _windowCts.Cancel();
            _windowCts.Dispose();
            CoverImage.Source = null;
            foreach (var song in _allSongs) song.Thumbnail = null;
            _thumbnails.Dispose();
            foreach (var bmp in _coverCache.Values) bmp.Dispose();
            _coverCache.Clear();
            _coverCacheOrder.Clear();
            _api.Dispose();
        };
    }

    private async Task LoadCatalogAsync()
    {
        if (_isClosed) return;
        RefreshBtn.IsEnabled = false;
        StatusText.Text = "카탈로그 불러오는 중...";
        try
        {
            var windowCt = _windowCts.Token;
            var songs = await _api.FetchCatalogAsync(windowCt);
            if (_isClosed || windowCt.IsCancellationRequested) return;

            _allSongs = songs;
            _titleLocalizer.ApplyKnownTranslations(_allSongs);
            var epCnt = _allSongs.Count(x => !x.IsOst);
            var ostCnt = _allSongs.Count(x => x.IsOst);
            StatusText.Text = $"총 {_allSongs.Count}곡 로드됨 (EP {epCnt} / OST {ostCnt})";
            AppendLog($"Monster Siren Records 카탈로그 로드 완료: 총 {_allSongs.Count}곡 (EP {epCnt}, OST {ostCnt})");
            ApplyFilter();

            _titleTranslateCts?.Cancel();
            _titleTranslateCts?.Dispose();
            _titleTranslateCts = new CancellationTokenSource();
            var titleCt = _titleTranslateCts.Token;
            _ = TranslateMissingTitlesInBackgroundAsync(_allSongs, titleCt);
        }
        catch (OperationCanceledException) when (_isClosed) { }
        catch (Exception ex)
        {
            if (_isClosed) return;
            StatusText.Text = "카탈로그 로드 실패";
            AppendLog($"[오류] 카탈로그 로드 실패: {ex.Message}");
        }
        finally
        {
            if (!_isClosed)
                RefreshBtn.IsEnabled = true;
        }
    }

    private void ApplyFilter()
    {
        if (SongList is null) return;

        var query = (SearchBox?.Text ?? "").Trim();
        var kindIdx = KindFilterBox?.SelectedIndex ?? 1;
        var hideInst = HideInstCheck?.IsChecked ?? true;

        IEnumerable<SongCatalogItem> seq = _allSongs;
        if (kindIdx == 1) seq = seq.Where(x => !x.IsOst);
        else if (kindIdx == 2) seq = seq.Where(x => x.IsOst);

        if (hideInst) seq = seq.Where(x => !x.IsInstrumental);

        if (!string.IsNullOrEmpty(query))
        {
            var compactQuery = query.Replace(" ", "");
            seq = seq.Where(x => x.MatchesQuery(query, compactQuery));
        }

        var selectedCids = SongList.SelectedItems?
            .OfType<SongCatalogItem>()
            .Select(x => x.Cid)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _filteredSongs = seq.ToList();
        _suppressSelectionChanged = true;
        try
        {
            SongList.ItemsSource = _filteredSongs;

            if (selectedCids is { Count: > 0 } && SongList.SelectedItems is not null)
            {
                SongList.Selection.BeginBatchUpdate();
                try
                {
                    for (var i = 0; i < _filteredSongs.Count; i++)
                    {
                        if (selectedCids.Contains(_filteredSongs[i].Cid))
                            SongList.Selection.Select(i);
                    }
                }
                finally
                {
                    SongList.Selection.EndBatchUpdate();
                }
            }
        }
        finally
        {
            _suppressSelectionChanged = false;
        }

        UpdateSelectionCounts();
    }

    private async Task TranslateMissingTitlesInBackgroundAsync(List<SongCatalogItem> songs, CancellationToken ct)
    {
        try
        {
            var added = await _titleLocalizer.TranslateMissingCjkAsync(
                songs,
                onBatchApplied: () => Dispatcher.UIThread.Post(() =>
                {
                    if (_isClosed || ct.IsCancellationRequested) return;
                    // ItemsSource를 재할당하지 않고 각 항목의 PropertyChanged만 발생시켜 스크롤 위치를 유지
                    _titleLocalizer.ApplyKnownTranslations(songs);
                    if (_currentSong is not null)
                    {
                        SongTitleText.Text = _currentSong.DisplayName;
                        AlbumInfoText.Text = $"[{_currentSong.KindTag}] {_currentSong.DisplayAlbumName}  |  {_currentSong.Artists}";
                    }
                }),
                ct);

            if (added > 0 && !ct.IsCancellationRequested && !_isClosed)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_isClosed && !ct.IsCancellationRequested)
                        AppendLog($"[제목 번역] 미등록 중문/일문 제목 {added}건 한국어 캐시 저장 완료");
                });
            }
        }
        catch (OperationCanceledException) { }
        catch
        {
            // 백그라운드 제목 번역 실패 시 내장 사전 + 기존 캐시로 정상 동작 유지
        }
    }

    private void UpdateSelectionCounts()
    {
        var selectedCount = SongList?.SelectedItems?.Count ?? 0;
        if (ListCountText is not null)
            ListCountText.Text = $"표시: {_filteredSongs.Count}곡 | 선택: {selectedCount}곡";

        if (!_isDownloading)
        {
            if (DownloadSelectedBtn is not null)
                DownloadSelectedBtn.IsEnabled = selectedCount > 0;
            if (DownloadVideoBtn is not null)
                DownloadVideoBtn.IsEnabled = selectedCount > 0;
            if (DownloadAlbumBtn is not null)
                DownloadAlbumBtn.IsEnabled = _currentSong is not null;
        }
    }

    private async void OnRefreshClicked(object? sender, RoutedEventArgs e)
        => await LoadCatalogAsync();

    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_isClosed) return;
        _searchDebounceTimer.Stop();
        if (string.IsNullOrWhiteSpace(SearchBox?.Text))
        {
            ApplyFilter();
            return;
        }
        _searchDebounceTimer.Start();
    }

    private void OnFilterChanged(object? sender, RoutedEventArgs e)
    {
        _searchDebounceTimer.Stop();
        ApplyFilter();
    }

    private void OnSelectAllClicked(object? sender, RoutedEventArgs e)
    {
        SongList.SelectAll();
        UpdateSelectionCounts();
    }

    private void OnClearSelectionClicked(object? sender, RoutedEventArgs e)
    {
        SongList.UnselectAll();
        UpdateSelectionCounts();
    }

    private async void OnPickFolderClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "OGG 저장 폴더 선택",
                AllowMultiple = false
            });
            if (_isClosed) return;
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            {
                OutputDirBox.Text = path;
            }
        }
        catch (Exception ex)
        {
            if (!_isClosed)
                AppendLog($"[오류] 폴더 선택 창을 열 수 없습니다: {ex.Message}");
        }
    }

    private void OnOpenOutputFolderClicked(object? sender, RoutedEventArgs e)
    {
        var dir = (OutputDirBox.Text ?? "").Trim();
        if (string.IsNullOrEmpty(dir)) return;
        try
        {
            Directory.CreateDirectory(dir);
            using var _ = Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppendLog($"[오류] 저장 폴더를 열 수 없습니다: {ex.Message}");
        }
    }

    private void OnSongListContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (_isClosed) return;
        if (e.Container.DataContext is not SongCatalogItem item) return;
        if (item.Thumbnail is not null || string.IsNullOrWhiteSpace(item.CoverUrl)) return;

        if (_thumbnails.TryGetCached(item.CoverUrl, out var cached))
        {
            item.Thumbnail = cached;
            return;
        }

        _ = LoadThumbnailForItemAsync(item, _windowCts.Token);
    }

    private async Task LoadThumbnailForItemAsync(SongCatalogItem item, CancellationToken ct)
    {
        var bmp = await _thumbnails.GetThumbnailAsync(item.CoverUrl, ct);
        if (bmp is null || ct.IsCancellationRequested || _isClosed) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!ct.IsCancellationRequested && !_isClosed)
                item.Thumbnail = bmp;
        });
    }

    private async void OnSongSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChanged) return;

        _currentSong = SongList.SelectedItem as SongCatalogItem;
        UpdateSelectionCounts();

        if (_currentSong is null)
        {
            SongTitleText.Text = "곡을 선택하세요";
            AlbumInfoText.Text = "Monster Siren Records (塞壬唱片) 공식 음원 → Vorbis OGG";
            DetailInfoText.Text = "좌측에서 1곡 이상 선택 후 OGG 다운로드를 누르세요.";
            CoverImage.Source = null;
            NoCoverText.IsVisible = true;
            LyricsBox.Text = "";
            KoreanLyricsBox.Text = "";
            return;
        }

        var item = _currentSong;
        SongTitleText.Text = item.DisplayName;
        AlbumInfoText.Text = $"[{item.KindTag}] {item.DisplayAlbumName}  |  {item.Artists}";
        DetailInfoText.Text = $"CID: {item.Cid}  |  상세 정보 조회 중...";

        _previewCts?.Cancel();
        _previewCts?.Dispose();
        _previewCts = new CancellationTokenSource();
        var ct = _previewCts.Token;

        _ = LoadCoverAsync(item.CoverUrl, ct);

        try
        {
            var detail = await _api.FetchSongDetailAsync(item.Cid, ct);
            if (ct.IsCancellationRequested) return;

            var ext = Uri.TryCreate(detail?.SourceUrl, UriKind.Absolute, out var sourceUri)
                ? Path.GetExtension(sourceUri.AbsolutePath).TrimStart('.').ToUpperInvariant()
                : "없음";
            var hasLyrics = !string.IsNullOrWhiteSpace(detail?.LyricUrl);
            var albumSongCount = _allSongs.Count(x => x.AlbumCid == item.AlbumCid);

            DetailInfoText.Text =
                $"CID: {item.Cid}  |  원본 포맷: {ext} → Vorbis OGG 변환\n" +
                $"앨범 수록곡: {albumSongCount}곡  |  공식 가사(.lrc): {(hasLyrics ? "있음" : "없음")}";

            if (hasLyrics)
            {
                var lrc = await _api.FetchTextAsync(detail!.LyricUrl, ct);
                if (!ct.IsCancellationRequested)
                {
                    LyricsBox.Text = lrc ?? "";
                    if (!string.IsNullOrWhiteSpace(lrc) && (TranslateKoCheck.IsChecked ?? true))
                    {
                        KoreanLyricsBox.Text = "한국어 가사 번역 중...";
                        try
                        {
                            var koLrc = await _downloader.Translator.TranslateLrcToKoreanBilingualAsync(lrc, ct);
                            if (!ct.IsCancellationRequested)
                                KoreanLyricsBox.Text = koLrc;
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception tex)
                        {
                            if (!ct.IsCancellationRequested)
                                KoreanLyricsBox.Text = $"(번역 실패: {tex.Message})";
                        }
                    }
                    else
                    {
                        KoreanLyricsBox.Text = "(한국어 가사 번역 옵션이 꺼져 있습니다.)";
                    }
                }
            }
            else
            {
                LyricsBox.Text = "(이 곡은 공식 가사 파일이 제공되지 않습니다.)";
                KoreanLyricsBox.Text = "(공식 가사가 없어 번역할 수 없습니다.)";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && !_isClosed)
                DetailInfoText.Text = $"상세 정보 조회 실패: {ex.Message}";
        }
    }

    private async Task LoadCoverAsync(string? url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            CoverImage.Source = null;
            NoCoverText.IsVisible = true;
            return;
        }

        if (_coverCache.TryGetValue(url, out var cached))
        {
            CoverImage.Source = cached;
            NoCoverText.IsVisible = false;
            return;
        }

        try
        {
            var bytes = await _api.FetchBytesAsync(url, ct);
            if (_isClosed || ct.IsCancellationRequested || bytes is not { Length: > 0 }) return;
            var bmp = await Task.Run(() =>
            {
                using var ms = new MemoryStream(bytes);
                return Bitmap.DecodeToWidth(ms, 360);
            }, ct);
            if (_isClosed || ct.IsCancellationRequested)
            {
                bmp.Dispose();
                return;
            }
            if (_coverCache.TryGetValue(url, out var existing))
            {
                bmp.Dispose();
                bmp = existing;
            }
            else
            {
                _coverCache[url] = bmp;
                _coverCacheOrder.Enqueue(url);
                EvictCoverCacheIfNeeded(keep: bmp);
            }
            CoverImage.Source = bmp;
            NoCoverText.IsVisible = false;
        }
        catch
        {
            if (!ct.IsCancellationRequested && !_isClosed)
            {
                CoverImage.Source = null;
                NoCoverText.IsVisible = true;
            }
        }
    }

    private void EvictCoverCacheIfNeeded(Bitmap keep)
    {
        var checkedCount = _coverCacheOrder.Count;
        while (_coverCache.Count > MaxCoverCacheEntries && checkedCount-- > 0 && _coverCacheOrder.Count > 0)
        {
            var oldestKey = _coverCacheOrder.Dequeue();
            if (!_coverCache.TryGetValue(oldestKey, out var oldBmp))
                continue;
            if (ReferenceEquals(oldBmp, keep) || ReferenceEquals(oldBmp, CoverImage.Source))
            {
                _coverCacheOrder.Enqueue(oldestKey);
                continue;
            }
            _coverCache.Remove(oldestKey);
            oldBmp.Dispose();
        }
    }

    private async void OnDownloadSelectedClicked(object? sender, RoutedEventArgs e)
    {
        var items = SongList.SelectedItems?.OfType<SongCatalogItem>().ToList() ?? [];
        if (items.Count == 0) return;
        await RunDownloadBatchAsync(items, videoOnly: false);
    }

    private async void OnDownloadVideoClicked(object? sender, RoutedEventArgs e)
    {
        var items = SongList.SelectedItems?.OfType<SongCatalogItem>().ToList() ?? [];
        if (items.Count == 0) return;
        await RunDownloadBatchAsync(items, videoOnly: true);
    }

    private async void OnDownloadAlbumClicked(object? sender, RoutedEventArgs e)
    {
        if (_currentSong is null) return;
        var albumCid = _currentSong.AlbumCid;
        var hideInst = HideInstCheck.IsChecked ?? false;
        var items = _allSongs
            .Where(x => x.AlbumCid == albumCid && (!hideInst || !x.IsInstrumental))
            .ToList();
        if (items.Count == 0)
            items = _allSongs.Where(x => x.AlbumCid == albumCid).ToList();

        await RunDownloadBatchAsync(items, videoOnly: false);
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        _downloadCts?.Cancel();
        AppendLog("[취소 요청됨] 현재 진행 중인 작업을 중단합니다...");
    }

    private DownloadOptions BuildDownloadOptions()
    {
        var qMap = new[] { 4, 6, 8, 10 };
        var idx = Math.Clamp(QualityBox.SelectedIndex, 0, qMap.Length - 1);
        return new DownloadOptions
        {
            OutputDirectory = (OutputDirBox.Text ?? "").Trim(),
            SaveCover = SaveCoverCheck.IsChecked ?? true,
            SaveLyrics = SaveLyricsCheck.IsChecked ?? true,
            TranslateLyricsToKorean = TranslateKoCheck.IsChecked ?? true,
            DownloadVideo = DownloadVideoCheck.IsChecked ?? false,
            PreferKoreanVideo = PreferKrVideoCheck.IsChecked ?? true,
            GroupByAlbumFolder = GroupAlbumCheck.IsChecked ?? true,
            SkipExisting = SkipExistingCheck.IsChecked ?? true,
            OggQuality = qMap[idx]
        };
    }

    private async Task RunDownloadBatchAsync(List<SongCatalogItem> targets, bool videoOnly)
    {
        if (_isDownloading || targets.Count == 0) return;

        var opts = BuildDownloadOptions();
        if (string.IsNullOrWhiteSpace(opts.OutputDirectory))
        {
            AppendLog("[오류] 저장 폴더를 지정하세요.");
            return;
        }

        _isDownloading = true;
        _downloadCts = new CancellationTokenSource();
        var ct = _downloadCts.Token;

        DownloadSelectedBtn.IsEnabled = false;
        DownloadVideoBtn.IsEnabled = false;
        DownloadAlbumBtn.IsEnabled = false;
        RefreshBtn.IsEnabled = false;
        CancelBtn.IsEnabled = true;

        DownloadProgress.Maximum = targets.Count;
        DownloadProgress.Value = 0;
        ProgressText.Text = $"0 / {targets.Count}";
        var modeLabel = videoOnly ? "EP 영상(.mp4)" : (opts.DownloadVideo ? "OGG + EP 영상" : $"OGG (q={opts.OggQuality})");
        StatusText.Text = $"{modeLabel} 다운로드 중 (0/{targets.Count})...";
        AppendLog($"=== 총 {targets.Count}곡 {modeLabel} 다운로드 시작 ===");

        int done = 0, ok = 0, skipped = 0, fail = 0;

        try
        {
            foreach (var item in targets)
            {
                ct.ThrowIfCancellationRequested();
                DownloadResult res;
                try
                {
                    res = videoOnly
                        ? await _downloader.DownloadEpVideoAsync(
                            item,
                            null,
                            opts,
                            msg => Dispatcher.UIThread.Post(() => { if (!_isClosed) AppendLog(msg); }),
                            ct)
                        : await _downloader.DownloadAsOggAsync(
                            item,
                            opts,
                            msg => Dispatcher.UIThread.Post(() => { if (!_isClosed) AppendLog(msg); }),
                            ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // 한 곡의 네트워크·디스크 오류로 나머지 곡이나 앱까지 멈추지 않게 한다.
                    res = new DownloadResult { SongName = item.Name, Success = false, Message = ex.Message };
                }

                done++;
                if (res.Success)
                {
                    if (res.Skipped) skipped++;
                    else ok++;
                }
                else
                {
                    fail++;
                    AppendLog($"[실패] {item.Name}: {res.Message}");
                }

                DownloadProgress.Value = done;
                ProgressText.Text = $"{done} / {targets.Count}";
                StatusText.Text = $"다운로드 중 ({done}/{targets.Count})...";
            }

            StatusText.Text = $"완료: 성공 {ok}, 건너뜀 {skipped}, 실패 {fail}";
            AppendLog($"=== 배치 완료: 성공 {ok} / 건너뜀 {skipped} / 실패 {fail} ===");
        }
        // 취소하는 순간 겹친 디스크·네트워크 오류도 여기서 끝낸다. 취소 예외만 잡으면 앱이 꺼진다.
        catch (Exception) when (ct.IsCancellationRequested)
        {
            if (!_isClosed)
            {
                StatusText.Text = $"취소됨 ({done}/{targets.Count})";
                AppendLog($"=== 사용자 취소 ({done}/{targets.Count}) ===");
            }
        }
        finally
        {
            _isDownloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
            if (!_isClosed)
            {
                CancelBtn.IsEnabled = false;
                RefreshBtn.IsEnabled = true;
                UpdateSelectionCounts();
            }
        }
    }

    // TextBox는 바뀔 때마다 전체를 다시 배치한다. 수백 곡을 받으면 로그가 계속 길어지므로 끝부분만 보여 주고,
    // 한꺼번에 온 줄은 한 번에 그린다.
    private const int MaxLogChars = 40_000;
    private bool _logRefreshPending;

    private void AppendLog(string line)
    {
        var ts = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        if (_logBuilder.Length > 0) _logBuilder.AppendLine();
        _logBuilder.Append($"[{ts}] {line}");
        if (_logRefreshPending) return;
        _logRefreshPending = true;
        DispatcherTimer.RunOnce(RefreshLog, TimeSpan.FromMilliseconds(100));
    }

    private void RefreshLog()
    {
        _logRefreshPending = false;
        if (_isClosed) return;
        if (_logBuilder.Length > MaxLogChars * 2)
            _logBuilder.Remove(0, _logBuilder.Length - MaxLogChars);
        var text = _logBuilder.ToString();
        LogBox.Text = text;
        LogBox.CaretIndex = text.Length;
    }
}
