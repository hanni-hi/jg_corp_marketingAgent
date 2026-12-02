using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using MarketingAgent.Commands;
using MarketingAgent.Models;
using MarketingAgent.Services;
using Microsoft.Data.Sqlite;

namespace MarketingAgent.ViewModels;

/// <summary>메인 화면의 영상 목록, 댓글 초안, 활동 기록 및 선택 상태를 관리합니다.</summary>
public sealed class MainViewModel : ViewModelBase
{
    private static readonly TimeSpan ResultLifetime = TimeSpan.FromMinutes(2);
    private readonly YouTubeService _youTubeService = new();
    private readonly GeminiService _geminiService = new();
    private readonly BrowserService _browserService = new();
    private readonly DatabaseService _database;
    private readonly Action<string> _copyToClipboard;
    private readonly Func<ActivityLog, bool> _confirmManualPost;
    private bool _isConfirmingPost;
    private CancellationTokenSource? _analysisRequest;
    private string _analysisStatus = string.Empty;
    private VideoItem? _selectedVideo;
    private CommentDraft? _activeDraft;
    private string _searchKeyword = string.Empty;
    private string _videoUrl = string.Empty;
    private bool _isLoading;
    private string _videoSource = "영상 목록 · 선택 대기";
    private (string Keyword, IReadOnlyList<VideoItem> Results, DateTimeOffset ExpiresAt)? _lastSearch;
    private (VideoItem Video, DateTimeOffset ExpiresAt)? _lastLookup;
    private string _selectedProfile = string.Empty;
    private string _progressStatus = "영상 목록을 불러와 주세요.";

    public const int CommentLimit = 120;
    private const string DuplicatePostMessage = "이 영상과 프로필의 사용자 게시 확인 기록이 이미 있습니다.";

    public MainViewModel(Action<string> copyToClipboard, Func<ActivityLog, bool> confirmManualPost,
        DatabaseService? database = null)
    {
        _copyToClipboard = copyToClipboard;
        _confirmManualPost = confirmManualPost;
        _database = database ?? new DatabaseService();
        LoadVideosCommand = new RelayCommand(_ => LoadVideos(), _ => !IsLoading);
        SearchVideosCommand = new RelayCommand(async _ => await SearchVideosAsync(),
            _ => !IsLoading && !string.IsNullOrWhiteSpace(SearchKeyword));
        LoadVideoByUrlCommand = new RelayCommand(async _ => await LoadVideoByUrlAsync(),
            _ => !IsLoading && !string.IsNullOrWhiteSpace(VideoUrl));
        AnalyzeVideoCommand = new RelayCommand(async _ => await AnalyzeVideoAsync(), _ => CanAnalyzeVideo);
        TestCommentCommand = new RelayCommand(_ => TestComment(), _ => CanRecordComment);
        OpenVideoCommand = new RelayCommand(_ => OpenVideo(), _ => SelectedVideo is { IsSample: false });
        CopyCommentCommand = new RelayCommand(_ => CopyComment(), _ => CanUseComment);
        ConfirmPostCommand = new RelayCommand(_ => ConfirmPost(), _ => CanConfirmPost);
        LoadActivityHistory();
    }

    public ObservableCollection<VideoItem> Videos { get; } = new();

    public ObservableCollection<CommentDraft> CommentDrafts { get; } = new();

    public ObservableCollection<ActivityLog> ActivityLogs { get; } = new();

    public IReadOnlyList<string> Profiles { get; private set; } = [];
    public string? DatabaseLoadError { get; private set; }

    public RelayCommand LoadVideosCommand { get; }
    public RelayCommand SearchVideosCommand { get; }
    public RelayCommand LoadVideoByUrlCommand { get; }
    public RelayCommand AnalyzeVideoCommand { get; }
    public RelayCommand TestCommentCommand { get; }
    public RelayCommand OpenVideoCommand { get; }
    public RelayCommand CopyCommentCommand { get; }
    public RelayCommand ConfirmPostCommand { get; }

    public string SearchKeyword
    {
        get => _searchKeyword;
        set
        {
            if (SetProperty(ref _searchKeyword, value))
            {
                SearchVideosCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string VideoUrl
    {
        get => _videoUrl;
        set
        {
            if (SetProperty(ref _videoUrl, value))
            {
                LoadVideoByUrlCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                SearchVideosCommand.RaiseCanExecuteChanged();
                LoadVideoByUrlCommand.RaiseCanExecuteChanged();
                LoadVideosCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string VideoSource
    {
        get => _videoSource;
        private set => SetProperty(ref _videoSource, value);
    }

    public VideoItem? SelectedVideo
    {
        get => _selectedVideo;
        set
        {
            if (!SetProperty(ref _selectedVideo, value))
            {
                return;
            }

            _analysisRequest?.Cancel();
            _activeDraft = value is null ? null : CommentDrafts.FirstOrDefault(draft =>
                draft.VideoId == value.VideoId && draft.IsSample == value.IsSample);
            AnalysisStatus = string.Empty;
            OnPropertyChanged(nameof(HasSelectedVideo));
            OnPropertyChanged(nameof(AnalyzeButtonText));
            OnPropertyChanged(nameof(IsAnalyzingSelectedVideo));
            RefreshDraftBindings();
            AnalyzeVideoCommand.RaiseCanExecuteChanged();
            OpenVideoCommand.RaiseCanExecuteChanged();
            ProgressStatus = value is null ? "영상을 선택해 주세요." : "선택한 영상을 분석하거나 댓글을 작성해 주세요.";
        }
    }

    public bool HasSelectedVideo => SelectedVideo is not null;

    private bool CanAnalyzeVideo => SelectedVideo is { } video && (video.IsSample || _analysisRequest is null);
    private bool CanUseComment => HasSelectedVideo && !IsAnalyzingSelectedVideo
        && !string.IsNullOrWhiteSpace(CommentText) && CommentText.Length <= CommentLimit;
    private bool CanRecordComment => DatabaseLoadError is null && CanUseComment
        && !string.IsNullOrWhiteSpace(SelectedProfile);
    private bool CanConfirmPost => !_isConfirmingPost && SelectedVideo is { IsSample: false } && CanRecordComment;
    public string AnalyzeButtonText => SelectedVideo?.IsSample == true ? "샘플 분석" : "AI 분석";
    public bool IsAnalyzingSelectedVideo => _analysisRequest is { IsCancellationRequested: false };

    public string AnalysisStatus
    {
        get => _analysisStatus;
        private set
        {
            if (SetProperty(ref _analysisStatus, value))
            {
                OnPropertyChanged(nameof(HasAnalysisStatus));
            }
        }
    }

    public bool HasAnalysisStatus => !string.IsNullOrEmpty(AnalysisStatus);

    public string AnalysisBasis => _activeDraft?.AiAnalysis is { } analysis
        ? $"분석 범위 · 영상 제목 및 설명\n판단 근거 · {analysis.AnalysisBasis}"
        : string.Empty;

    public bool HasAnalysisBasis => _activeDraft?.AiAnalysis is not null;

    public string ConcernSummary => string.IsNullOrWhiteSpace(_activeDraft?.ConcernSummary)
        ? "분석을 실행하면 영상 속 고민이 한 줄로 표시됩니다."
        : _activeDraft.ConcernSummary;

    public string CommentText
    {
        get => _activeDraft?.DraftText ?? string.Empty;
        set
        {
            if (SelectedVideo is null || CommentText == value)
            {
                return;
            }

            value = value.Length > CommentLimit ? value[..CommentLimit] : value;
            GetOrCreateDraft().DraftText = value;
            RefreshDraftBindings();
        }
    }

    public int CommentLength => CommentText.Length;
    public int MaxCommentLength => CommentLimit;

    public string SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetProperty(ref _selectedProfile, value))
            {
                TestCommentCommand.RaiseCanExecuteChanged();
                ConfirmPostCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public int? TodayTestCount { get; private set; }
    public int? TodayActivityCount { get; private set; }

    public string ProgressStatus
    {
        get => _progressStatus;
        private set => SetProperty(ref _progressStatus, value);
    }

    /// <summary>네트워크 요청 없이 일관된 샘플 목록을 채웁니다.</summary>
    private void LoadVideos()
    {
        SetVideos(SampleVideos.Items, "영상 목록 · 샘플 데이터 모드");
        ProgressStatus = $"샘플 영상 {Videos.Count}개를 불러왔습니다.";
    }

    private Task SearchVideosAsync()
    {
        var keyword = SearchKeyword.Trim();
        return RunYouTubeRequestAsync("YouTube 영상을 검색하는 중입니다.", async () =>
        {
            // 바로 반복한 검색은 최근 결과를 재사용해 API 호출을 줄입니다.
            IReadOnlyList<VideoItem> results;
            if (_lastSearch is { } cached && cached.Keyword == keyword && cached.ExpiresAt > DateTimeOffset.UtcNow)
            {
                results = cached.Results;
            }
            else
            {
                results = await _youTubeService.SearchAsync(keyword);
                _lastSearch = (keyword, results, DateTimeOffset.UtcNow + ResultLifetime);
            }

            SetVideos(results, "영상 목록 · YouTube API 모드");
            ProgressStatus = results.Count == 0
                ? "검색 결과가 없습니다. 다른 키워드로 검색해 주세요."
                : $"YouTube 영상 {results.Count}개를 찾았습니다.";
        });
    }

    private Task LoadVideoByUrlAsync()
    {
        if (IsLoading)
        {
            return Task.CompletedTask;
        }

        var videoId = YouTubeService.GetVideoId(VideoUrl);
        if (videoId is null)
        {
            ProgressStatus = "올바른 YouTube 영상 URL을 입력해 주세요. 일반 영상, 공유 링크, Shorts를 지원합니다.";
            return Task.CompletedTask;
        }

        return RunYouTubeRequestAsync("YouTube 영상 정보를 불러오는 중입니다.", async () =>
        {
            var video = _lastLookup is { } cached && cached.Video.VideoId == videoId
                && cached.ExpiresAt > DateTimeOffset.UtcNow
                ? cached.Video
                : await _youTubeService.GetVideoAsync(videoId);
            if (video is null)
            {
                ProgressStatus = "영상 조회에 실패했습니다. 링크가 재생 가능한 공개 영상인지 확인해 주세요.";
                return;
            }

            if (!ReferenceEquals(video, _lastLookup?.Video))
            {
                _lastLookup = (video, DateTimeOffset.UtcNow + ResultLifetime);
            }

            SetVideos([video], "영상 목록 · YouTube API 모드");
            SelectedVideo = video;
            ProgressStatus = "YouTube 영상 정보를 불러왔습니다.";
        });
    }

    private async Task RunYouTubeRequestAsync(string loadingMessage, Func<Task> request)
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        ProgressStatus = loadingMessage;
        try
        {
            await request();
        }
        catch (YouTubeServiceException exception)
        {
            ProgressStatus = exception.Message;
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void SetVideos(IReadOnlyList<VideoItem> items, string source)
    {
        VideoSource = source;
        if (Videos.SequenceEqual(items))
        {
            return;
        }

        var selectedId = SelectedVideo?.VideoId;
        Videos.Clear();
        foreach (var video in items)
        {
            Videos.Add(video);
        }

        SelectedVideo = items.FirstOrDefault(video => video.VideoId == selectedId);
    }

    private async Task AnalyzeVideoAsync()
    {
        if (!CanAnalyzeVideo || SelectedVideo is not { } video)
        {
            return;
        }

        if (video.IsSample)
        {
            AnalyzeSample(video);
            return;
        }

        using var request = new CancellationTokenSource();
        _analysisRequest = request;
        RefreshAnalysisCommand();
        AnalysisStatus = "Gemini가 영상 제목과 설명을 분석하는 중입니다.";
        try
        {
            var result = await _geminiService.AnalyzeAsync(video, CommentLimit, request.Token);
            if (request.IsCancellationRequested || !ReferenceEquals(video, SelectedVideo))
            {
                return;
            }

            var draft = GetOrCreateDraft();
            draft.AiAnalysis = result;
            draft.ConcernSummary = result.ConcernSummary;
            var generatedComment = result.IsRelevant ? result.CommentDraft : string.Empty;
            var hasGeneratedComment = !string.IsNullOrWhiteSpace(generatedComment);
            draft.DraftText = hasGeneratedComment ? generatedComment : string.Empty;

            RefreshDraftBindings();
            AnalysisStatus = hasGeneratedComment
                ? "AI 분석을 완료했습니다. 댓글 초안을 검토해 주세요."
                : "AI 분석을 완료했습니다. 댓글 생성을 보류했습니다.";
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (GeminiServiceException exception)
        {
            if (!request.IsCancellationRequested && ReferenceEquals(video, SelectedVideo))
            {
                AnalysisStatus = exception.Message;
            }
        }
        finally
        {
            _analysisRequest = null;
            RefreshAnalysisCommand();
        }
    }

    private void RefreshAnalysisCommand()
    {
        OnPropertyChanged(nameof(IsAnalyzingSelectedVideo));
        AnalyzeVideoCommand.RaiseCanExecuteChanged();
        RefreshCommentCommands();
    }

    /// <summary>샘플 요약을 표시하고, 빈 댓글 초안에만 예시 문구를 채웁니다.</summary>
    private void AnalyzeSample(VideoItem video)
    {
        var (summary, comment) = SampleVideos.Analyze(video.VideoId);
        GetOrCreateDraft().ConcernSummary = summary;
        if (string.IsNullOrWhiteSpace(CommentText))
        {
            CommentText = comment;
        }
        else
        {
            OnPropertyChanged(nameof(ConcernSummary));
        }

        ProgressStatus = "샘플 분석을 완료했습니다. 댓글을 검토해 주세요.";
    }

    /// <summary>테스트 결과를 현재 실행의 활동 기록에 추가합니다.</summary>
    private void TestComment()
    {
        if (!TestCommentCommand.CanExecute(null) || SelectedVideo is not { } video)
        {
            return;
        }

        SaveActivity(CreateActivity(video, ActivityLog.LocalTestCompleted), "로컬 댓글 테스트를 기록했습니다.",
            "로컬 댓글 테스트 기록을 저장하지 못했습니다.");
    }

    private void OpenVideo()
    {
        if (SelectedVideo is not { } video)
        {
            return;
        }

        try
        {
            _browserService.OpenVideo(video);
            ProgressStatus = "기본 브라우저에 YouTube 영상 열기를 요청했습니다.";
        }
        catch (BrowserServiceException exception)
        {
            ProgressStatus = exception.Message;
        }
    }

    private void CopyComment()
    {
        if (!CanUseComment || SelectedVideo is not { } video)
        {
            return;
        }

        var entry = CreateActivity(video, ActivityLog.CommentCopied);
        try
        {
            _copyToClipboard(entry.CommentText);
        }
        catch (ExternalException)
        {
            ProgressStatus = "클립보드에 댓글을 복사하지 못했습니다. 잠시 후 다시 시도해 주세요.";
            return;
        }

        SaveActivity(entry, "댓글을 클립보드에 복사하고 기록했습니다.",
            "댓글은 복사했지만 활동 기록을 저장하지 못했습니다.");
    }

    private void ConfirmPost()
    {
        if (!CanConfirmPost || SelectedVideo is not { } video)
        {
            return;
        }

        var entry = CreateActivity(video, ActivityLog.UserPostConfirmed);
        _isConfirmingPost = true;
        ConfirmPostCommand.RaiseCanExecuteChanged();
        try
        {
            if (_database.HasPostConfirmation(entry.ProfileName, entry.VideoId))
            {
                ProgressStatus = DuplicatePostMessage;
                return;
            }

            if (!_confirmManualPost(entry))
            {
                ProgressStatus = "게시 확인을 취소했습니다.";
                return;
            }

            if (!ReferenceEquals(SelectedVideo, video) || IsAnalyzingSelectedVideo
                || CommentText != entry.CommentText || SelectedProfile != entry.ProfileName)
            {
                ProgressStatus = "영상, 프로필 또는 댓글이 변경되었습니다. 현재 내용을 다시 확인해 주세요.";
                return;
            }

            SaveActivity(entry, "사용자 게시 확인을 기록했습니다. YouTube API 검증은 수행하지 않았습니다.",
                "사용자 게시 확인 기록을 저장하지 못했습니다.");
        }
        catch (SqliteException)
        {
            ProgressStatus = "기존 게시 확인 기록을 조회하지 못했습니다. 잠시 후 다시 시도해 주세요.";
        }
        finally
        {
            _isConfirmingPost = false;
            ConfirmPostCommand.RaiseCanExecuteChanged();
        }
    }

    private void LoadActivityHistory()
    {
        try
        {
            _database.Initialize();
        }
        catch (Exception exception) when (exception is SqliteException or IOException or UnauthorizedAccessException
            or DllNotFoundException or TypeInitializationException)
        {
            DatabaseLoadError = "활동 기록 DB를 초기화하지 못했습니다. 로컬 앱 데이터 폴더에 접근할 수 있는지 확인한 뒤 앱을 다시 시작해 주세요.";
            return;
        }

        try
        {
            Profiles = _database.GetProfiles();
            _selectedProfile = Profiles.FirstOrDefault() ?? string.Empty;
            foreach (var entry in _database.GetActivities())
            {
                ActivityLogs.Add(entry);
            }
            RefreshTodayCounts();
        }
        catch (Exception exception) when (exception is SqliteException or FormatException)
        {
            DatabaseLoadError = "저장된 활동 기록을 불러오지 못했습니다. DB 파일에 접근할 수 있는지 확인해 주세요.";
        }
    }

    private void SaveActivity(ActivityLog entry, string successMessage, string failureMessage)
    {
        try
        {
            if (DatabaseLoadError is not null)
            {
                ProgressStatus = failureMessage;
                return;
            }
            if (!_database.TrySaveActivity(entry))
            {
                ProgressStatus = DuplicatePostMessage;
                return;
            }
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            ProgressStatus = failureMessage;
            return;
        }

        ActivityLogs.Insert(0, entry);
        try
        {
            RefreshTodayCounts();
            ProgressStatus = successMessage;
        }
        catch (SqliteException)
        {
            TodayActivityCount = TodayTestCount = null;
            OnPropertyChanged(nameof(TodayActivityCount));
            OnPropertyChanged(nameof(TodayTestCount));
            ProgressStatus = "활동 기록은 저장했지만 오늘의 작업 횟수를 조회하지 못했습니다.";
        }
    }

    private void RefreshTodayCounts()
    {
        var activities = _database.CountToday();
        TodayTestCount = _database.CountToday(ActivityLog.LocalTestCompleted);
        TodayActivityCount = activities;
        OnPropertyChanged(nameof(TodayActivityCount));
        OnPropertyChanged(nameof(TodayTestCount));
    }

    private ActivityLog CreateActivity(VideoItem video, string status) => new()
    {
        ExecutedAt = DateTimeOffset.Now,
        VideoId = video.VideoId,
        VideoTitle = video.Title,
        ProfileName = SelectedProfile,
        CommentText = CommentText,
        Status = status
    };

    private CommentDraft GetOrCreateDraft()
    {
        if (_activeDraft is null)
        {
            _activeDraft = new CommentDraft { VideoId = SelectedVideo!.VideoId, IsSample = SelectedVideo.IsSample };
            CommentDrafts.Add(_activeDraft);
        }

        return _activeDraft;
    }

    private void RefreshDraftBindings()
    {
        OnPropertyChanged(nameof(ConcernSummary));
        OnPropertyChanged(nameof(AnalysisBasis));
        OnPropertyChanged(nameof(HasAnalysisBasis));
        OnPropertyChanged(nameof(CommentText));
        OnPropertyChanged(nameof(CommentLength));
        RefreshCommentCommands();
    }

    private void RefreshCommentCommands()
    {
        TestCommentCommand.RaiseCanExecuteChanged();
        CopyCommentCommand.RaiseCanExecuteChanged();
        ConfirmPostCommand.RaiseCanExecuteChanged();
    }
}
