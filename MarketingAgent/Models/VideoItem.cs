namespace MarketingAgent.Models;

/// <summary>탐색한 영상의 식별 정보와 게시 정보를 담습니다.</summary>
public sealed class VideoItem
{
    public string VideoId { get; init; } = string.Empty;
    public bool IsSample { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string ChannelName { get; init; } = string.Empty;
    public string ThumbnailUrl { get; init; } = string.Empty;
    public string VideoUrl { get; init; } = string.Empty;
    public DateTimeOffset PublishedAt { get; init; }
}
