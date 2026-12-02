using System.Globalization;
using System.IO;
using MarketingAgent.Models;
using Microsoft.Data.Sqlite;

namespace MarketingAgent.Services;

public sealed class DatabaseService
{
    private static readonly string[] DefaultProfiles = ["브랜드 운영", "콘텐츠 기획", "커뮤니티 운영"];
    private readonly string _path;

    public DatabaseService(string? path = null)
    {
        _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MarketingAgent", "marketingagent.db");
    }

    public void Initialize()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        using var connection = Open(SqliteOpenMode.ReadWriteCreate);
        using var transaction = connection.BeginTransaction(deferred: false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Profiles (
                Id INTEGER PRIMARY KEY,
                Name TEXT NOT NULL UNIQUE,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS ActivityLogs (
                Id INTEGER PRIMARY KEY,
                ProfileId INTEGER REFERENCES Profiles(Id),
                VideoId TEXT,
                VideoTitle TEXT,
                CommentText TEXT,
                Status TEXT,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_ActivityLogs_CreatedAt ON ActivityLogs(CreatedAt);
            CREATE INDEX IF NOT EXISTS IX_ActivityLogs_Profile_Date ON ActivityLogs(ProfileId, CreatedAt);
            CREATE INDEX IF NOT EXISTS IX_ActivityLogs_Profile_Video_Status ON ActivityLogs(ProfileId, VideoId, Status);
            """;
        command.ExecuteNonQuery();

        command.CommandText = """
            INSERT INTO Profiles (Name, CreatedAt)
            SELECT $name, $createdAt WHERE NOT EXISTS (SELECT 1 FROM Profiles WHERE Name = $name);
            """;
        var name = command.Parameters.Add("$name", SqliteType.Text);
        command.Parameters.AddWithValue("$createdAt", Timestamp(DateTimeOffset.UtcNow));
        foreach (var profile in DefaultProfiles)
        {
            name.Value = profile;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public IReadOnlyList<string> GetProfiles()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name FROM Profiles ORDER BY Id;";
        using var reader = command.ExecuteReader();
        var profiles = new List<string>();
        while (reader.Read())
        {
            profiles.Add(reader.GetString(0));
        }
        return profiles;
    }

    public bool HasPostConfirmation(string profileName, string videoId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1 FROM ActivityLogs AS a JOIN Profiles AS p ON p.Id = a.ProfileId
                WHERE p.Name = $profile AND a.VideoId = $videoId AND a.Status = $confirmed
            );
            """;
        command.Parameters.AddWithValue("$profile", profileName);
        command.Parameters.AddWithValue("$videoId", videoId);
        command.Parameters.AddWithValue("$confirmed", ActivityLog.UserPostConfirmed);
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }

    // 게시 확인의 중복 조회와 삽입을 같은 쓰기 문장에서 처리합니다.
    public bool TrySaveActivity(ActivityLog activity)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ActivityLogs (ProfileId, VideoId, VideoTitle, CommentText, Status, CreatedAt)
            SELECT p.Id, $videoId, $title, $comment, $status, $createdAt
            FROM Profiles AS p
            WHERE p.Name = $profile AND (
                $status <> $confirmed OR NOT EXISTS (
                    SELECT 1 FROM ActivityLogs AS a JOIN Profiles AS existing ON existing.Id = a.ProfileId
                    WHERE existing.Name = p.Name AND a.VideoId = $videoId AND a.Status = $confirmed
                )
            )
            ORDER BY p.Id LIMIT 1;
            """;
        command.Parameters.AddWithValue("$profile", activity.ProfileName);
        command.Parameters.AddWithValue("$videoId", activity.VideoId);
        command.Parameters.AddWithValue("$title", activity.VideoTitle);
        command.Parameters.AddWithValue("$comment", activity.CommentText);
        command.Parameters.AddWithValue("$status", activity.Status);
        command.Parameters.AddWithValue("$confirmed", ActivityLog.UserPostConfirmed);
        command.Parameters.AddWithValue("$createdAt", Timestamp(activity.ExecutedAt));
        if (command.ExecuteNonQuery() == 1)
        {
            return true;
        }

        if (activity.Status == ActivityLog.UserPostConfirmed && HasPostConfirmation(activity.ProfileName, activity.VideoId))
        {
            return false;
        }
        throw new InvalidOperationException("기록할 프로필이 데이터베이스에 없습니다.");
    }

    public IReadOnlyList<ActivityLog> GetActivities(DateOnly? date = null, string? profileName = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT a.CreatedAt, a.VideoId, a.VideoTitle, p.Name, a.CommentText, a.Status
            FROM ActivityLogs AS a LEFT JOIN Profiles AS p ON p.Id = a.ProfileId
            WHERE 1 = 1
            """;
        if (date is { } day)
        {
            command.CommandText += " AND a.CreatedAt >= $start AND a.CreatedAt < $end";
            AddLocalDayParameters(command, day);
        }
        if (profileName is not null)
        {
            command.CommandText += " AND p.Name = $profile";
            command.Parameters.AddWithValue("$profile", profileName);
        }
        command.CommandText += " ORDER BY a.CreatedAt DESC, a.Id DESC;";

        using var reader = command.ExecuteReader();
        var activities = new List<ActivityLog>();
        while (reader.Read())
        {
            activities.Add(new ActivityLog
            {
                ExecutedAt = DateTimeOffset.Parse(reader.GetString(0), CultureInfo.InvariantCulture).ToLocalTime(),
                VideoId = ReadText(reader, 1),
                VideoTitle = ReadText(reader, 2),
                ProfileName = ReadText(reader, 3),
                CommentText = ReadText(reader, 4),
                Status = ReadText(reader, 5)
            });
        }
        return activities;
    }

    public int CountToday(string? status = null)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM ActivityLogs WHERE CreatedAt >= $start AND CreatedAt < $end";
        AddLocalDayParameters(command, DateOnly.FromDateTime(DateTime.Today));
        if (status is not null)
        {
            command.CommandText += " AND Status = $status";
            command.Parameters.AddWithValue("$status", status);
        }
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private SqliteConnection Open(SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = mode,
            ForeignKeys = true,
            Pooling = false,
            DefaultTimeout = 2
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static string ReadText(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? string.Empty : reader.GetString(index);

    private static string Timestamp(DateTimeOffset value) =>
        value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static void AddLocalDayParameters(SqliteCommand command, DateOnly day)
    {
        var start = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
        command.Parameters.AddWithValue("$start", Timestamp(start));
        command.Parameters.AddWithValue("$end", Timestamp(start.AddDays(1)));
    }
}
