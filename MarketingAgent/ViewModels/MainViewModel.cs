using System.Collections.ObjectModel;
using MarketingAgent.Commands;
using MarketingAgent.Models;
using MarketingAgent.Services;

namespace MarketingAgent.ViewModels;

/// <summary>메인 화면의 영상 목록, 댓글 초안, 활동 기록 및 선택 상태를 관리합니다.</summary>
public sealed class MainViewModel : ViewModelBase
{
    private static readonly TimeSpan ResultLifetime = TimeSpan.FromMinutes(2);
    private readonly YouTubeService _youTubeService = new();
    private readonly GeminiService _geminiService = new();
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
    private string _selectedProfile;
    private string _progressStatus = "영상 목록을 불러와 주세요.";

    public const int CommentLimit = 120;

    public MainViewModel()
    {
        _selectedProfile = Profiles[0];
        LoadVideosCommand = new RelayCommand(_ => LoadVideos(), _ => !IsLoading);
        SearchVideosCommand = new RelayCommand(async _ => await SearchVideosAsync(),
            _ => !IsLoading && !string.IsNullOrWhiteSpace(SearchKeyword));
        LoadVideoByUrlCommand = new RelayCommand(async _ => await LoadVideoByUrlAsync(),
            _ => !IsLoading && !string.IsNullOrWhiteSpace(VideoUrl));
        AnalyzeVideoCommand = new RelayCommand(async _ => await AnalyzeVideoAsync(), _ => CanAnalyzeVideo);
        TestCommentCommand = new RelayCommand(_ => TestComment(), _ =>
            SelectedVideo is not null && !string.IsNullOrWhiteSpace(CommentText)
                && !string.IsNullOrWhiteSpace(SelectedProfile));
    }

    public ObservableCollection<VideoItem> Videos { get; } = new();

    public ObservableCollection<CommentDraft> CommentDrafts { get; } = new();

    public ObservableCollection<ActivityLog> ActivityLogs { get; } = new();

    public IReadOnlyList<string> Profiles { get; } =
        Array.AsReadOnly(new[] { "브랜드 운영", "콘텐츠 기획", "커뮤니티 운영" });

    public RelayCommand LoadVideosCommand { get; }
    public RelayCommand SearchVideosCommand { get; }
    public RelayCommand LoadVideoByUrlCommand { get; }
    public RelayCommand AnalyzeVideoCommand { get; }
    public RelayCommand TestCommentCommand { get; }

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
            ProgressStatus = value is null ? "영상을 선택해 주세요." : "선택한 영상을 분석하거나 댓글을 작성해 주세요.";
        }
    }

    public bool HasSelectedVideo => SelectedVideo is not null;

    private bool CanAnalyzeVideo => SelectedVideo is { } video && (video.IsSample || _analysisRequest is null);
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
            }
        }
    }

    public int TodayTestCount => ActivityLogs.Count(log => log.ExecutedAt.LocalDateTime.Date == DateTime.Today);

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
            var previousAnalysis = draft.AiAnalysis;
            draft.AiAnalysis = result;
            draft.ConcernSummary = result.ConcernSummary;
            var generatedComment = result.IsRelevant ? result.CommentDraft : string.Empty;
            var hasGeneratedComment = !string.IsNullOrWhiteSpace(generatedComment);
            // 생성이 보류되면 이전 AI 초안만 비우고 직접 작성하거나 수정한 문구는 남깁니다.
            if (hasGeneratedComment
                || (previousAnalysis is { IsRelevant: true } && previousAnalysis.CommentDraft == draft.DraftText))
            {
                draft.DraftText = hasGeneratedComment ? generatedComment : string.Empty;
            }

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

        ActivityLogs.Insert(0, new ActivityLog
        {
            ExecutedAt = DateTimeOffset.Now,
            VideoTitle = video.Title,
            ProfileName = SelectedProfile,
            CommentText = CommentText,
            Status = "테스트 완료"
        });
        OnPropertyChanged(nameof(TodayTestCount));
        ProgressStatus = "로컬 댓글 테스트를 완료했습니다.";
    }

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
        TestCommentCommand.RaiseCanExecuteChanged();
    }
}
