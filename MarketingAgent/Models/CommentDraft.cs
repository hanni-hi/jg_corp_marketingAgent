namespace MarketingAgent.Models;

/// <summary>영상에서 다룬 고민의 요약과 검토할 댓글 초안을 담습니다.</summary>
public sealed class CommentDraft
{
    public string VideoId { get; init; } = string.Empty;
    public bool IsSample { get; init; }
    public AiAnalysisResult? AiAnalysis { get; set; }
    public string ConcernSummary { get; set; } = string.Empty;
    public string DraftText { get; set; } = string.Empty;
}
