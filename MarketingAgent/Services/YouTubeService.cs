using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using MarketingAgent.Models;

namespace MarketingAgent.Services;

internal sealed class YouTubeService
{
    private static readonly HttpClient SharedClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        BaseAddress = new Uri("https://www.googleapis.com/youtube/v3/"),
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly Regex VideoIdPattern = new(@"\A[A-Za-z0-9_-]{11}\z");
    private readonly HttpClient _client;

    internal YouTubeService(HttpClient? client = null) => _client = client ?? SharedClient;

    public async Task<IReadOnlyList<VideoItem>> SearchAsync(string keyword)
    {
        var response = await GetAsync<SearchResult>(
            $"search?part=snippet&type=video&maxResults=10&q={Uri.EscapeDataString(keyword)}",
            "영상 검색에 실패했습니다. 잠시 후 다시 시도해 주세요.").ConfigureAwait(false);

        return response
            .Where(item => item.Id?.VideoId is { } id && VideoIdPattern.IsMatch(id) && item.Snippet is not null)
            .Select(item => ToVideo(item.Id!.VideoId!, item.Snippet!, decodeSearchText: true))
            .ToArray();
    }

    public async Task<VideoItem?> GetVideoAsync(string videoId)
    {
        if (!VideoIdPattern.IsMatch(videoId))
        {
            throw new YouTubeServiceException("올바른 YouTube 영상 URL을 입력해 주세요.");
        }

        var response = await GetAsync<VideoResult>(
            $"videos?part=snippet,status&id={videoId}",
            "영상 조회에 실패했습니다. 잠시 후 다시 시도해 주세요.").ConfigureAwait(false);

        var video = response.FirstOrDefault(item => item.Id == videoId && item.Status?.PrivacyStatus == "public");
        return video?.Snippet is { } snippet ? ToVideo(videoId, snippet) : null;
    }

    public static string? GetVideoId(string url)
    {
        var value = url.Trim();
        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort || uri.UserInfo.Length != 0)
        {
            return null;
        }

        // 고정된 YouTube 호스트와 경로에서만 영상 ID를 추출합니다.
        var path = uri.AbsolutePath.TrimEnd('/');
        string? id = null;
        if (uri.Host == "youtu.be" && path.Length > 1)
        {
            id = path[1..];
        }
        else if (uri.Host is "youtube.com" or "www.youtube.com" or "m.youtube.com")
        {
            if (path == "/watch")
            {
                var videoParameters = uri.Query.TrimStart('?').Split('&')
                    .Where(parameter => parameter.StartsWith("v=", StringComparison.Ordinal)).ToArray();
                if (videoParameters.Length == 1)
                {
                    id = Uri.UnescapeDataString(videoParameters[0][2..]);
                }
            }
            else if (path.StartsWith("/shorts/", StringComparison.Ordinal))
            {
                id = path["/shorts/".Length..];
            }
        }

        return id is not null && VideoIdPattern.IsMatch(id) ? id : null;
    }

    private async Task<T[]> GetAsync<T>(string path, string failureMessage)
    {
        var key = Environment.GetEnvironmentVariable("YOUTUBE_API_KEY")?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            throw new YouTubeServiceException("Windows 사용자 환경 변수 YOUTUBE_API_KEY에 API 키를 등록한 뒤 앱을 다시 시작해 주세요.");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            // 요청 URL에 키가 들어가지 않도록 전용 헤더를 사용합니다.
            request.Headers.Add("x-goog-api-key", key);
            using var response = await _client.SendAsync(request).ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new YouTubeServiceException(GetErrorMessage(response.StatusCode, json, failureMessage));
            }

            return JsonSerializer.Deserialize<ItemsResponse<T>>(json, JsonOptions)?.Items
                ?? throw new YouTubeServiceException(failureMessage);
        }
        catch (FormatException)
        {
            throw new YouTubeServiceException("YouTube API 키가 올바르지 않습니다. 키 설정을 확인해 주세요.");
        }
        catch (HttpRequestException)
        {
            throw new YouTubeServiceException("YouTube에 연결할 수 없습니다. 인터넷 연결을 확인해 주세요.");
        }
        catch (IOException)
        {
            throw new YouTubeServiceException("YouTube 연결이 끊겼습니다. 인터넷 연결을 확인해 주세요.");
        }
        catch (OperationCanceledException)
        {
            throw new YouTubeServiceException("YouTube 응답 시간이 초과되었습니다. 인터넷 연결을 확인하고 다시 시도해 주세요.");
        }
        catch (JsonException)
        {
            throw new YouTubeServiceException(failureMessage);
        }
    }

    private static string GetErrorMessage(HttpStatusCode status, string json, string fallback)
    {
        if (status == HttpStatusCode.TooManyRequests)
        {
            return "YouTube API 사용 한도를 초과했습니다. Google Cloud에서 할당량을 확인해 주세요.";
        }

        var error = JsonSerializer.Deserialize<ErrorResponse>(json, JsonOptions)?.Error;
        var reasons = (error?.Errors ?? []).Concat(error?.Details ?? []).Select(item => item.Reason).ToArray();
        if (reasons.Any(reason => reason is "quotaExceeded" or "dailyLimitExceeded" or "dailyLimitExceededUnreg"
            or "rateLimitExceeded" or "userRateLimitExceeded" or "QUOTA_EXCEEDED" or "RATE_LIMIT_EXCEEDED"))
        {
            return "YouTube API 사용 한도를 초과했습니다. Google Cloud에서 할당량을 확인해 주세요.";
        }

        if (status == HttpStatusCode.Unauthorized
            || reasons.Any(reason => reason is "keyInvalid" or "API_KEY_INVALID" or "API_KEY_EXPIRED" or "keyExpired"))
        {
            return "YouTube API 키가 올바르지 않습니다. 키 설정을 확인해 주세요.";
        }

        if (status == HttpStatusCode.Forbidden)
        {
            return "YouTube API 접근이 거부되었습니다. API 활성화 및 키 제한 설정을 확인해 주세요.";
        }

        return fallback;
    }

    private static VideoItem ToVideo(string id, Snippet snippet, bool decodeSearchText = false) => new()
    {
        VideoId = id,
        Title = (decodeSearchText ? WebUtility.HtmlDecode(snippet.Title) : snippet.Title) ?? string.Empty,
        Description = (decodeSearchText ? WebUtility.HtmlDecode(snippet.Description) : snippet.Description) ?? string.Empty,
        ChannelName = (decodeSearchText ? WebUtility.HtmlDecode(snippet.ChannelTitle) : snippet.ChannelTitle) ?? string.Empty,
        ThumbnailUrl = snippet.Thumbnails?.Medium?.Url ?? snippet.Thumbnails?.Default?.Url ?? string.Empty,
        VideoUrl = $"https://www.youtube.com/watch?v={id}",
        PublishedAt = snippet.PublishedAt.ToLocalTime()
    };

    private sealed record ItemsResponse<T>(T[]? Items);
    private sealed record SearchResult(SearchId? Id, Snippet? Snippet);
    private sealed record SearchId(string? VideoId);
    private sealed record VideoResult(string? Id, Snippet? Snippet, VideoStatus? Status);
    private sealed record VideoStatus(string? PrivacyStatus);
    private sealed record Snippet(string? Title, string? Description, string? ChannelTitle,
        DateTimeOffset PublishedAt, Thumbnails? Thumbnails);
    private sealed record Thumbnails(Thumbnail? Medium, Thumbnail? Default);
    private sealed record Thumbnail(string? Url);
    private sealed record ErrorResponse(ApiError? Error);
    private sealed record ApiError(ErrorReason[]? Errors, ErrorReason[]? Details);
    private sealed record ErrorReason(string? Reason);
}

internal sealed class YouTubeServiceException(string message) : Exception(message);
