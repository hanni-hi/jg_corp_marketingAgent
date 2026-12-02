using MarketingAgent.Models;

namespace MarketingAgent.Services;

/// <summary>로컬 데모에 사용할 영상 메타데이터와 분석 예시를 제공합니다.</summary>
internal static class SampleVideos
{
    public static IReadOnlyList<VideoItem> Items { get; } = new[]
    {
        Create("sample-1", "퇴근 후에도 일 생각이 멈추지 않는다면", "일상의 균형", 24),
        Create("sample-2", "소규모 브랜드가 첫 고객을 만나는 방법", "브랜드 노트", 21),
        Create("sample-3", "매주 콘텐츠를 꾸준히 올리는 루틴", "크리에이터 작업실", 18),
        Create("sample-4", "조회수는 늘었는데 전환이 없는 이유", "마케팅 실험실", 15),
        Create("sample-5", "혼자 일할 때 집중력을 지키는 법", "워크 앤 라이프", 12)
    };

    /// <summary>영상 주제에 맞는 한 줄 요약과 검토용 댓글 예시를 반환합니다.</summary>
    public static (string Summary, string Comment) Analyze(string videoId) => videoId switch
    {
        "sample-1" => ("퇴근 후에도 업무 생각에서 벗어나기 어려워합니다.", "마지막 할 일을 메모하고 업무를 닫는 방법이 기억에 남았어요. 오늘 퇴근할 때 한번 해봐야겠네요."),
        "sample-2" => ("제한된 예산으로 첫 고객에게 다가갈 채널을 고민합니다.", "고객이 이미 모여 있는 곳부터 찾아보라는 조언이 구체적이라 좋았어요."),
        "sample-3" => ("아이디어 발굴과 제작을 병행하면서 게시 주기를 유지하기 어렵습니다.", "기획과 촬영 시간을 나누는 방식이 현실적이네요. 이번 주 일정에 적용해 보고 싶어요."),
        "sample-4" => ("조회 대비 전환율이 낮아 어느 단계에서 이탈하는지 알고 싶어 합니다.", "조회수와 전환 사이에서 이탈 지점을 확인하는 예시가 이해에 도움이 됐어요."),
        "sample-5" => ("혼자 일하는 환경에서 집중 시간을 유지하기 어렵습니다.", "메신저 확인 시간을 따로 잡는 팁이 좋았어요. 오전 집중 시간부터 만들어 보려고요."),
        _ => ("영상의 핵심 주제를 파악하고자 합니다.", "사례를 통해 내용을 쉽게 이해할 수 있었어요. 다음 영상도 기대됩니다.")
    };

    private static VideoItem Create(string id, string title, string channel, int day) => new()
    {
        VideoId = id,
        IsSample = true,
        Title = title,
        ChannelName = channel,
        PublishedAt = new DateTimeOffset(2026, 11, day, 9, 0, 0, TimeSpan.FromHours(9))
    };
}
