using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PaperTodo;

internal sealed class OrderAiDigestResult
{
    public string Briefing { get; set; } = "";
    public List<OrderAiUpdate> Updates { get; set; } = new();
    public List<OrderAiDiscovery> DiscoveredOrders { get; set; } = new();
}

internal sealed class OrderAiUpdate
{
    public string Title { get; set; } = "";
    public string ChatName { get; set; } = "";
    public string ChatSource { get; set; } = "";
    public string LatestProgress { get; set; } = "";
    public decimal? SuggestedQuote { get; set; }
    public decimal? SuggestedReceived { get; set; }
}

internal sealed class OrderAiDiscovery
{
    public string Title { get; set; } = "";
    public string ChatName { get; set; } = "";
    public string ChatSource { get; set; } = "";
    public decimal? Quote { get; set; }
    public string Note { get; set; } = "";
}

internal sealed class OrderAiService
{
    private readonly OrderConfig _config;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public string LastRunStatus { get; private set; } = "AI 待运行";
    public string LastBriefing { get; private set; } = "";

    public OrderAiService(OrderConfig config)
    {
        _config = config;
    }

    public async Task<OrderAiDigestResult?> AnalyzeAsync(
        List<OrderFileData> existingOrders,
        List<ChatMessageSummary> chats,
        CancellationToken ct = default)
    {
        var ai = _config.Ai;
        if (!ai.Enabled)
        {
            LastRunStatus = "AI 整理已禁用";
            return null;
        }

        var apiKey = ai.ResolveApiKey();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            LastRunStatus = "未配置 API Key（请在 paper-order.json 的 ai.apiKey 或环境变量 PAPER_ORDER_API_KEY 填写）";
            return null;
        }

        if (string.IsNullOrWhiteSpace(ai.BaseUrl) || chats.Count == 0)
        {
            LastRunStatus = chats.Count == 0 ? "暂无可读聊天导出" : "未配置 ai.baseUrl";
            return null;
        }

        var prioritizedChats = chats
            .OrderByDescending(c => c.IsGroupOrPinned)
            .ThenByDescending(c => c.LastTimestamp, StringComparer.Ordinal)
            .Take(10)
            .ToList();

        var prompt = BuildPrompt(existingOrders, prioritizedChats);
        var endpoint = ai.BaseUrl.TrimEnd('/') + "/chat/completions";

        using var handler = new HttpClientHandler();
        if (ai.AllowInsecureTls)
        {
            handler.ServerCertificateCustomValidationCallback = (_, _, _, _) => true;
        }

        using var http = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(75)
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var bodyObj = new
        {
            model = ai.Model,
            temperature = 0.2,
            messages = new object[]
            {
                new
                {
                    role = "system",
                    content = "你是用户的桌面订单与账本整理助手。只输出严格合法的 JSON（不要 markdown 代码块围栏）。规则：1) 绝对不要擅自改变用户已有的订单分类（已完成/未完成/free 由用户决定）；2) 重点扫描客户群聊与置顶老板/关键联系人的聊天，发现遗漏的新订单（如海报、定制、新需求）放到 discoveredOrders；3) 为已有订单提炼一句最新进展与聊天里提到的报价/收款线索放到 updates；4) 用 2-4 句简明中文写 briefing 总结。"
                },
                new
                {
                    role = "user",
                    content = prompt
                }
            }
        };

        var payload = JsonSerializer.Serialize(bodyObj);
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };

        try
        {
            using var resp = await http.SendAsync(req, ct);
            var respText = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                LastRunStatus = $"AI 接口错误 HTTP {(int)resp.StatusCode}";
                Trace.TraceWarning("OrderAiService HTTP {0}: {1}", (int)resp.StatusCode, respText);
                return null;
            }

            using var doc = JsonDocument.Parse(respText);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? "";

            var cleaned = StripCodeFence(content);
            var parsed = JsonSerializer.Deserialize<OrderAiDigestResult>(cleaned, JsonOptions);
            if (parsed == null)
            {
                LastRunStatus = "AI 返回解析为空";
                return null;
            }

            LastBriefing = parsed.Briefing?.Trim() ?? "";
            LastRunStatus = $"AI 整理完成 ({DateTime.Now:HH:mm}) · 更新 {parsed.Updates.Count} / 新发现 {parsed.DiscoveredOrders.Count}";
            return parsed;
        }
        catch (Exception ex)
        {
            LastRunStatus = $"AI 请求失败：{ex.Message}";
            Trace.TraceWarning("OrderAiService exception: {0}", ex);
            return null;
        }
    }

    private static string BuildPrompt(List<OrderFileData> orders, List<ChatMessageSummary> chats)
    {
        var sb = new StringBuilder();
        sb.AppendLine("【当前已有订单清单】");
        foreach (var o in orders)
        {
            sb.AppendLine($"- {o.Title} | 分组:{OrderGroups.DisplayLabel(o.Group)} | 月份:{o.Month} | 报价:{o.Quote?.ToString("0.##") ?? "无"} | 已收:{o.Received?.ToString("0.##") ?? "0"} | 备注:{o.Note}");
        }

        sb.AppendLine();
        sb.AppendLine("【最近微信/企微群聊与置顶老板对话节选】");
        foreach (var c in chats)
        {
            var src = c.Source == "wecom" ? "企微" : "微信";
            var tail = c.SearchableText.Length > 2600 ? c.SearchableText[^2600..] : c.SearchableText;
            sb.AppendLine($"=== [{src}] {c.DisplayName} (最新:{c.LastTimestamp}) ===");
            sb.AppendLine(tail);
            sb.AppendLine();
        }

        sb.AppendLine("""
请输出严格 JSON，结构如下：
{
  "briefing": "2-4句总结当前待跟进重点与收款提醒",
  "updates": [
    {
      "title": "与上面已有订单完全一致的标题",
      "chatName": "来源群名或老板名",
      "chatSource": "wechat 或 wecom",
      "latestProgress": "不超过30字的最新进度",
      "suggestedQuote": null,
      "suggestedReceived": null
    }
  ],
  "discoveredOrders": [
    {
      "title": "聊天里出现但上面清单里漏记的新单名（如海报/新项目）",
      "chatName": "来源群名或老板名",
      "chatSource": "wechat 或 wecom",
      "quote": null,
      "note": "简短说明"
    }
  ]
}
""");
        return sb.ToString();
    }

    private static string StripCodeFence(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNl = s.IndexOf('\n');
            if (firstNl >= 0) s = s[(firstNl + 1)..];
            var lastFence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) s = s[..lastFence];
        }
        return s.Trim();
    }
}
