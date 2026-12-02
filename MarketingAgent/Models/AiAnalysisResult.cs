namespace MarketingAgent.Models;

public sealed class AiAnalysisResult
{
    public required string ConcernSummary { get; init; }
    public required string CommentDraft { get; init; }
    public required bool IsRelevant { get; init; }
    public required string AnalysisBasis { get; init; }
}
