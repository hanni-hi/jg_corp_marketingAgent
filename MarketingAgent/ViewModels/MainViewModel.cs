using System.Collections.ObjectModel;
using MarketingAgent.Commands;
using MarketingAgent.Models;
using MarketingAgent.Services;

namespace MarketingAgent.ViewModels;

/// <summary>메인 화면의 영상 목록, 댓글 초안, 활동 기록 및 선택 상태를 관리합니다.</summary>
public sealed class MainViewModel : ViewModelBase
{
    private VideoItem? _selectedVideo;
    private CommentDraft? _activeDraft;
    private string _videoUrl = string.Empty;
    private string _selectedProfile;
    private string _progressStatus = "영상 목록을 불러와 주세요.";

    public const int CommentLimit = 120;

    public MainViewModel()
    {
        _selectedProfile = Profiles[0];
        LoadVideosCommand = new RelayCommand(_ => LoadVideos());
        AnalyzeVideoCommand = new RelayCommand(_ => AnalyzeVideo(), _ => SelectedVideo is not null);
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
    public RelayCommand AnalyzeVideoCommand { get; }
    public RelayCommand TestCommentCommand { get; }

    public string VideoUrl
    {
        get => _videoUrl;
        set => SetProperty(ref _videoUrl, value);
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

            _activeDraft = value is null ? null : CommentDrafts.FirstOrDefault(draft => draft.VideoId == value.VideoId);
            OnPropertyChanged(nameof(HasSelectedVideo));
            RefreshDraftBindings();
            AnalyzeVideoCommand.RaiseCanExecuteChanged();
            ProgressStatus = value is null ? "영상을 선택해 주세요." : "선택한 영상을 분석하거나 댓글을 작성해 주세요.";
        }
    }

    public bool HasSelectedVideo => SelectedVideo is not null;

    public string ConcernSummary => string.IsNullOrWhiteSpace(_activeDraft?.ConcernSummary)
        ? "AI 분석을 실행하면 한 줄 요약이 표시됩니다."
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
        if (Videos.Count == 0)
        {
            foreach (var video in SampleVideos.Items)
            {
                Videos.Add(video);
            }
        }

        ProgressStatus = $"샘플 영상 {Videos.Count}개를 불러왔습니다.";
    }

    /// <summary>샘플 요약을 표시하고, 빈 댓글 초안에만 예시 문구를 채웁니다.</summary>
    private void AnalyzeVideo()
    {
        if (SelectedVideo is not { } video)
        {
            return;
        }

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
            _activeDraft = new CommentDraft { VideoId = SelectedVideo!.VideoId };
            CommentDrafts.Add(_activeDraft);
        }

        return _activeDraft;
    }

    private void RefreshDraftBindings()
    {
        OnPropertyChanged(nameof(ConcernSummary));
        OnPropertyChanged(nameof(CommentText));
        OnPropertyChanged(nameof(CommentLength));
        TestCommentCommand.RaiseCanExecuteChanged();
    }
}
