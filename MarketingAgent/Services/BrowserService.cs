using System.ComponentModel;
using System.Diagnostics;
using MarketingAgent.Models;

namespace MarketingAgent.Services;

public sealed class BrowserService
{
    public void OpenVideo(VideoItem video)
    {
        var url = GetBrowserUrl(video);
        try
        {
            using var process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new BrowserServiceException("기본 브라우저를 열 수 없습니다. Windows 기본 브라우저 설정을 확인해 주세요.");
        }
    }

    internal static string GetBrowserUrl(VideoItem video)
    {
        if (video.IsSample)
        {
            throw new BrowserServiceException("샘플 영상은 브라우저에서 열 수 없습니다.");
        }

        var videoId = YouTubeService.GetVideoId(video.VideoUrl);
        if (videoId is null || !string.Equals(videoId, video.VideoId, StringComparison.Ordinal))
        {
            throw new BrowserServiceException("영상 ID와 일치하는 올바른 YouTube URL이 필요합니다.");
        }

        // 검증한 ID로 주소를 다시 만들어 원본 URL의 추가 매개변수를 브라우저에 넘기지 않습니다.
        return $"https://www.youtube.com/watch?v={videoId}";
    }
}

public sealed class BrowserServiceException(string message) : Exception(message);
