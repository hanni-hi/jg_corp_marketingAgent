namespace MarketingAgent.Models;

/// <summary>활동의 실행 시각, 대상 영상, 사용 프로필 및 처리 결과를 담습니다.</summary>
public sealed class ActivityLog
{
    public const string LocalTestCompleted = "로컬 테스트 완료";
    public const string CommentCopied = "댓글 복사 완료";
    public const string UserPostConfirmed = "사용자 게시 확인";

    public DateTimeOffset ExecutedAt { get; init; }
    public string VideoId { get; init; } = string.Empty;
    public string VideoTitle { get; init; } = string.Empty;
    public string ProfileName { get; init; } = string.Empty;
    public string CommentText { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }
}
