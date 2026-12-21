using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PaperTodo;

internal static class OrderGroups
{
    public const string Active = "active";
    public const string Done = "done";
    public const string Free = "free";

    public const string ActivePaperTitle = "未完成";
    public const string DonePaperTitle = "已完成";
    public const string FreePaperTitle = "free";
    public const string LedgerPaperTitle = "账本汇总";

    public static readonly string[] DisplayChoices = { "未完成", "已完成", "free" };

    public static string Normalize(string? group) => group?.Trim().ToLowerInvariant() switch
    {
        Done or "已完成" or "completed" => Done,
        Free or "免费" or "不做了" => Free,
        _ => Active
    };

    public static string DisplayLabel(string? group) => Normalize(group) switch
    {
        Done => "已完成",
        Free => "free",
        _ => "未完成"
    };

    public static string PaperTitleFor(string group) => Normalize(group) switch
    {
        Done => DonePaperTitle,
        Free => FreePaperTitle,
        _ => ActivePaperTitle
    };

    public static int PriorityRank(string? group) => Normalize(group) switch
    {
        Done => 0,
        Active => 1,
        _ => 2
    };
}

internal static class OrderPaymentStatuses
{
    public const string Unpaid = "unpaid";
    public const string Partial = "partial";
    public const string Paid = "paid";
    public const string Free = "free";

    public static string Label(string? status) => status?.Trim().ToLowerInvariant() switch
    {
        Paid => "已结清",
        Partial => "部分已收",
        Free => "free",
        _ => "待收"
    };
}

internal sealed class OrderAiConfig
{
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = "";
    public string Model { get; set; } = "gemini-2.5-flash";
    public string ApiKey { get; set; } = "";
    public string ApiKeyEnv { get; set; } = "PAPER_ORDER_API_KEY";
    public int IntervalMinutes { get; set; } = 30;
    public bool AllowInsecureTls { get; set; } = true;
    public bool AutoAddDiscoveredOrders { get; set; } = true;
    public List<string> PinnedBossChats { get; set; } = new();

    public string ResolveApiKey()
    {
        if (!string.IsNullOrWhiteSpace(ApiKey))
        {
            return ApiKey.Trim();
        }
        if (!string.IsNullOrWhiteSpace(ApiKeyEnv))
        {
            var envVal = Environment.GetEnvironmentVariable(ApiKeyEnv.Trim());
            if (!string.IsNullOrWhiteSpace(envVal))
            {
                return envVal.Trim();
            }
        }
        return "";
    }
}

internal sealed class OrderConfig
{
    public bool Enabled { get; set; } = true;
    public string WorkRoot { get; set; } = "";
    public string SiwxExportsRoot { get; set; } = "";
    public string WecomExportsRoot { get; set; } = "";
    public int SyncIntervalSeconds { get; set; } = 30;
    public bool AutoCreateOrderFiles { get; set; } = true;
    public List<string> IgnoredRootFolders { get; set; } = new() { "已完成", "free", "user", "通话录音" };
    public OrderAiConfig Ai { get; set; } = new();

    public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "paper-order.json");
    public static string ExtraOrdersPath => Path.Combine(AppContext.BaseDirectory, "orders-extra.json");

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static OrderConfig LoadOrCreate()
    {
        try
        {
            var path = ConfigPath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<OrderConfig>(json, JsonOptions);
                if (loaded != null)
                {
                    loaded.SyncIntervalSeconds = Math.Clamp(loaded.SyncIntervalSeconds, 10, 3600);
                    loaded.IgnoredRootFolders ??= new() { "已完成", "free", "user", "通话录音" };
                    loaded.Ai ??= new OrderAiConfig();
                    loaded.Ai.PinnedBossChats ??= new();
                    loaded.Ai.IntervalMinutes = Math.Clamp(loaded.Ai.IntervalMinutes, 5, 1440);
                    return loaded;
                }
            }

            var defaults = new OrderConfig();
            Save(defaults);
            return defaults;
        }
        catch
        {
            return new OrderConfig();
        }
    }

    public static void Save(OrderConfig config)
    {
        try
        {
            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(config, JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, ConfigPath, overwrite: true);
        }
        catch
        {
        }
    }
}

internal sealed class OrderFileData
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Group { get; set; } = OrderGroups.Active;
    /// <summary>When true, automatic folder scans never overwrite Group or Title.</summary>
    public bool GroupLocked { get; set; } = true;
    public string Month { get; set; } = "";
    public string FolderPath { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Quote { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Received { get; set; }
    public string PaymentStatus { get; set; } = OrderPaymentStatuses.Unpaid;
    public string ChatSource { get; set; } = "";
    public string ChatName { get; set; } = "";
    public string LastChatTime { get; set; } = "";
    public string LastChatPreview { get; set; } = "";
    public string AiSummary { get; set; } = "";
    public string Note { get; set; } = "";
    public string UpdatedAt { get; set; } = "";

    [JsonIgnore]
    public bool IsExtraOrder => string.IsNullOrWhiteSpace(FolderPath);

    [JsonIgnore]
    public decimal Outstanding => Group == OrderGroups.Free
        ? 0m
        : Math.Max(0m, (Quote ?? 0m) - (Received ?? 0m));

    public void RecalculatePaymentStatus()
    {
        Group = OrderGroups.Normalize(Group);
        if (string.IsNullOrWhiteSpace(Month))
        {
            Month = DateTime.Now.ToString("yyyy-MM");
        }
        if (Group == OrderGroups.Free)
        {
            PaymentStatus = OrderPaymentStatuses.Free;
            return;
        }

        var quote = Quote ?? 0m;
        var rec = Received ?? 0m;
        if (quote > 0m)
        {
            if (rec >= quote)
                PaymentStatus = OrderPaymentStatuses.Paid;
            else if (rec > 0m)
                PaymentStatus = OrderPaymentStatuses.Partial;
            else
                PaymentStatus = OrderPaymentStatuses.Unpaid;
        }
        else if (rec > 0m)
        {
            PaymentStatus = OrderPaymentStatuses.Paid;
        }
        else if (PaymentStatus == OrderPaymentStatuses.Free)
        {
            PaymentStatus = OrderPaymentStatuses.Unpaid;
        }
    }

    public string FormatTodoText()
    {
        var parts = new List<string> { Title };

        if (Group == OrderGroups.Free)
        {
            parts.Add(Quote is > 0m ? $"free (原¥{Quote.Value:0.##})" : "free");
        }
        else if (Quote is > 0m)
        {
            var rec = Received ?? 0m;
            if (rec >= Quote.Value || PaymentStatus == OrderPaymentStatuses.Paid)
                parts.Add($"¥{Quote.Value:0.##} 已结");
            else if (rec > 0m)
                parts.Add($"¥{rec:0.##}/{Quote.Value:0.##}");
            else
                parts.Add($"¥{Quote.Value:0.##} 待收");
        }
        else if (Received is > 0m)
        {
            parts.Add($"已收¥{Received.Value:0.##}");
        }
        else if (Group == OrderGroups.Done)
        {
            parts.Add("已完成");
        }

        if (!string.IsNullOrWhiteSpace(ChatName))
        {
            var src = ChatSource == "wecom" ? "企微" : "微信";
            parts.Add($"{src}:{ChatName}");
        }
        else if (IsExtraOrder)
        {
            parts.Add("待建档");
        }

        return string.Join(" · ", parts);
    }
}

internal sealed class ChatMessageSummary
{
    public string Source { get; init; } = "";
    public string ChatId { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsGroupOrPinned { get; init; }
    public string LastTimestamp { get; init; } = "";
    public string LastSender { get; init; } = "";
    public string LastPreview { get; init; } = "";
    public string SearchableText { get; init; } = "";
}

internal sealed class OrderSyncSnapshot
{
    public DateTimeOffset SyncedAt { get; init; }
    public List<OrderFileData> Orders { get; init; } = new();
    public int WeChatChatCount { get; init; }
    public int WeComChatCount { get; init; }
    public string AiBriefing { get; init; } = "";
    public string StatusMessage { get; init; } = "";
}
