namespace CodexTokenOverlay;

/// <summary>人民币元 / 百万 tokens 的单档费率。</summary>
internal readonly record struct TokenRate(
    decimal CacheHitPerMillion,
    decimal CacheMissPerMillion,
    decimal CacheWritePerMillion,
    decimal OutputPerMillion);

internal readonly record struct ModelPricing(
    TokenRate OffPeak,
    TokenRate Peak,
    bool UsesDeepSeekPeakSchedule);

/// <summary>
/// 本地计费目录（2026-12 官方人民币价）。只覆盖已内置单价的模型；
/// 未收录的模型不显示花费，避免给出错误金额。
/// </summary>
internal static class PricingCatalog
{
    private static readonly TokenRate DeepSeekFlashOffPeak = new(0.02m, 1m, 1m, 4m);
    private static readonly TokenRate DeepSeekFlashPeak = new(0.04m, 2m, 2m, 8m);
    private static readonly TokenRate DeepSeekProOffPeak = new(0.15m, 4.5m, 4.5m, 13.5m);
    private static readonly TokenRate DeepSeekProPeak = new(0.30m, 9m, 9m, 27m);
    private static readonly TokenRate KimiK31Pro = new(1.3m, 13m, 13m, 68m);
    private static readonly TokenRate KimiK31ProHighSpeed = new(1.3m, 26m, 26m, 136m);
    private static readonly TokenRate KimiK3 = new(2m, 20m, 20m, 100m);

    private static readonly Dictionary<string, ModelPricing> Models = new(StringComparer.OrdinalIgnoreCase)
    {
        ["deepseek-flash"] = new(DeepSeekFlashOffPeak, DeepSeekFlashPeak, true),
        ["deepseek-v4-flash"] = new(DeepSeekFlashOffPeak, DeepSeekFlashPeak, true),
        ["deepseek-v4.1-flash"] = new(DeepSeekFlashOffPeak, DeepSeekFlashPeak, true),
        ["deepseek-v4-flash-vision-exp"] = new(DeepSeekFlashOffPeak, DeepSeekFlashPeak, true),
        ["deepseek-v4-pro"] = new(DeepSeekProOffPeak, DeepSeekProPeak, true),
        ["kimi-k3.1-pro"] = new(KimiK31Pro, KimiK31Pro, false),
        ["kimi-k3.1-pro-highspeed"] = new(KimiK31ProHighSpeed, KimiK31ProHighSpeed, false),
        ["kimi-k3"] = new(KimiK3, KimiK3, false)
    };

    public static bool TryEstimateCallCost(
        string? model,
        DateTime timestampUtc,
        long inputTokens,
        long cachedInputTokens,
        long cacheWriteInputTokens,
        long outputTokens,
        out decimal cost)
    {
        cost = 0m;
        if (!TryResolve(model, out var pricing))
        {
            return false;
        }

        var rate = pricing.UsesDeepSeekPeakSchedule && IsDeepSeekPeakTime(timestampUtc)
            ? pricing.Peak
            : pricing.OffPeak;
        var uncachedInputTokens = Math.Max(0, inputTokens - cachedInputTokens - cacheWriteInputTokens);
        cost = (cachedInputTokens * rate.CacheHitPerMillion
            + cacheWriteInputTokens * rate.CacheWritePerMillion
            + uncachedInputTokens * rate.CacheMissPerMillion
            + outputTokens * rate.OutputPerMillion) / 1_000_000m;
        return true;
    }

    /// <summary>DeepSeek 高峰：北京时间周一至周五 9:00–12:00、14:00–18:00；其余时段为空闲价。</summary>
    public static bool IsDeepSeekPeakTime(DateTime timestampUtc)
    {
        var beijing = timestampUtc.AddHours(8);
        if (beijing.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            return false;
        }

        var minuteOfDay = (beijing.Hour * 60) + beijing.Minute;
        return (minuteOfDay >= (9 * 60) && minuteOfDay < (12 * 60))
            || (minuteOfDay >= (14 * 60) && minuteOfDay < (18 * 60));
    }

    private static bool TryResolve(string? model, out ModelPricing pricing)
    {
        pricing = default;
        if (string.IsNullOrWhiteSpace(model))
        {
            return false;
        }

        var trimmed = model.Trim();
        if (Models.TryGetValue(trimmed, out pricing))
        {
            return true;
        }

        var separator = trimmed.LastIndexOf('/');
        return separator >= 0
            && separator < trimmed.Length - 1
            && Models.TryGetValue(trimmed[(separator + 1)..], out pricing);
    }
}
