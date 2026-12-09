namespace NetOps.Server.Services;

/// <summary>
/// Cấu hình cho bộ theo dõi và phát cảnh báo tự động (CK06).
/// </summary>
public sealed class AlertingOptions
{
    public const string SectionName = "Alerting";

    public bool Enabled { get; set; } = true;
    public int EvaluationIntervalSeconds { get; set; } = 10;
    public int StaleAfterSeconds { get; set; } = 30;
    public int StartupGraceSeconds { get; set; } = 35;
    public int RepeatCooldownSeconds { get; set; } = 300;
    public bool SeedDefaultRules { get; set; } = true;

    public TelegramAlertOptions Telegram { get; set; } = new();
    public DiscordAlertOptions Discord { get; set; } = new();

    public bool IsTelegramConfigured =>
        !string.IsNullOrWhiteSpace(Telegram.BotToken)
        && !string.IsNullOrWhiteSpace(Telegram.ChatId);

    public bool IsDiscordConfigured =>
        Uri.TryCreate(Discord.WebhookUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;
}

public sealed class TelegramAlertOptions
{
    public string BotToken { get; set; } = string.Empty;
    public string ChatId { get; set; } = string.Empty;
}

public sealed class DiscordAlertOptions
{
    public string WebhookUrl { get; set; } = string.Empty;
}

