using DigitalBrain.Capabilities.Compute;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Pricing;

internal sealed class ModelPriceList(ModelsDevRegistry? modelsDev = null) : IPriceList
{
    public const string ConfidentialCiphertextStorageItem = "confidential-mesh-shard-gib";

    private const decimal MillionTokens = 1_000_000m;
    private static readonly Lazy<Dictionary<string, long>> MicrosPerMillion = new(Load);

    public long? MicrosPerUnit(CostKind kind, string item)
    {
        if (string.IsNullOrWhiteSpace(item)) { return null; }
        if (kind == CostKind.Storage && string.Equals(item, ConfidentialCiphertextStorageItem, StringComparison.Ordinal))
        {
            return ToMicros(0.08m);
        }
        if (kind != CostKind.Model) { return null; }
        if (MicrosPerMillion.Value.TryGetValue(item, out var micros)) { return micros; }

        if (modelsDev is not null)
        {
            var sep = item.LastIndexOf(':');
            if (sep > 0 && modelsDev.TryGetPrice(item[..sep], out var price))
            {
                return PriceForClass(price, item[(sep + 1)..]);
            }
        }
        return null;
    }

    private static long? PriceForClass(ModelPrice price, string tokenClass) => tokenClass switch
    {
        "input" => ToMicros(price.InputPerMTok),
        "cached" => ToMicros(price.CachedInputPerMTok ?? 0m),
        "reasoning" => ToMicros(price.ReasoningPerMTok ?? 0m),
        "output" => ToMicros(price.OutputPerMTok),
        _ => null,
    };

    private static Dictionary<string, long> Load()
    {
        var prices = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var card in KnownModels.All)
        {
            if (card.Price is not { } price) { continue; }
            RegisterSku(prices, card.Id.Value, price.InputPerMTok, price.OutputPerMTok, price.CachedInputPerMTok ?? 0m, price.ReasoningPerMTok ?? 0m);
        }

        RegisterConfidentialSku(prices, "confidential-llama-3.3-70b-h200", 0.40m, 1.20m);
        RegisterConfidentialSku(prices, "confidential-qwen3-coder-b200", 0.60m, 2.00m);
        RegisterConfidentialSku(prices, "confidential-whisper-kokoro-voice", 0.25m, 0.50m);
        return prices;
    }

    private static void RegisterConfidentialSku(Dictionary<string, long> prices, string sku, decimal inputUsd, decimal outputUsd)
        => RegisterSku(prices, sku, inputUsd, outputUsd, inputUsd * 0.5m, outputUsd);

    private static void RegisterSku(Dictionary<string, long> prices, string sku, decimal inputUsd, decimal outputUsd, decimal cachedUsd, decimal reasoningUsd)
    {
        prices[$"{sku}:input"] = ToMicros(inputUsd);
        prices[$"{sku}:cached"] = ToMicros(cachedUsd);
        prices[$"{sku}:reasoning"] = ToMicros(reasoningUsd);
        prices[$"{sku}:output"] = ToMicros(outputUsd);
    }

    private static long ToMicros(decimal usdPerUnit) => (long)(usdPerUnit * MillionTokens);
}
