using DigitalBrain.Capabilities.Compute;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI.Pricing;

// The AI module's own list prices: per concrete model, four token classes priced per million tokens.
// Local models are priced at zero. Micros per million tokens = usd_per_million_tokens * 1_000_000.
internal sealed class ModelPriceList : IPriceList
{
    public const string ConfidentialCiphertextStorageItem = "confidential-mesh-shard-gib";

    private const decimal MillionTokens = 1_000_000m;
    private static readonly Lazy<Dictionary<string, long>> MicrosPerMillion = new(Load);
    private readonly ModelsDevRegistry? _modelsDev;

    public ModelPriceList(ModelsDevRegistry? modelsDev = null)
    {
        _modelsDev = modelsDev;
    }

    public long? MicrosPerUnit(CostKind kind, string item)
    {
        if (string.IsNullOrWhiteSpace(item)) { return null; }
        if (kind == CostKind.Storage && string.Equals(item, ConfidentialCiphertextStorageItem, StringComparison.Ordinal))
        {
            return ToMicros(0.08m); // $0.08 / GiB zero-knowledge encrypted shard storage
        }

        if (kind != CostKind.Model) { return null; }
        if (MicrosPerMillion.Value.TryGetValue(item, out var micros))
        {
            return micros;
        }

        // Fallback to live cached models.dev registry for any newly released model.
        if (_modelsDev is not null)
        {
            var sep = item.LastIndexOf(':');
            if (sep > 0 && _modelsDev.TryGetPrice(item[..sep], out var price))
            {
                return item[(sep + 1)..] switch
                {
                    "input" => ToMicros(price.InputPerMTok),
                    "cached" => ToMicros(price.CachedInputPerMTok ?? 0m),
                    "reasoning" => ToMicros(price.ReasoningPerMTok ?? 0m),
                    "output" => ToMicros(price.OutputPerMTok),
                    _ => null,
                };
            }
        }

        return null;
    }

    private static Dictionary<string, long> Load()
    {
        var prices = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var card in KnownModels.All)
        {
            if (card.Price is not { } price) { continue; }
            var id = card.Id.Value;
            prices[$"{id}:input"] = ToMicros(price.InputPerMTok);
            prices[$"{id}:cached"] = ToMicros(price.CachedInputPerMTok ?? 0m);
            prices[$"{id}:reasoning"] = ToMicros(price.ReasoningPerMTok ?? 0m);
            prices[$"{id}:output"] = ToMicros(price.OutputPerMTok);
        }

        // Operator-Blind Confidential Cloud TEE GPU SKUs (AMD SEV-SNP / Intel TDX + NVIDIA H200/B200 CC) (#979)
        RegisterConfidentialSku(prices, "confidential-llama-3.3-70b-h200", inputUsd: 0.40m, outputUsd: 1.20m);
        RegisterConfidentialSku(prices, "confidential-qwen3-coder-b200", inputUsd: 0.60m, outputUsd: 2.00m);
        RegisterConfidentialSku(prices, "confidential-whisper-kokoro-voice", inputUsd: 0.25m, outputUsd: 0.50m);

        return prices;
    }

    private static void RegisterConfidentialSku(Dictionary<string, long> prices, string sku, decimal inputUsd, decimal outputUsd)
    {
        prices[$"{sku}:input"] = ToMicros(inputUsd);
        prices[$"{sku}:cached"] = ToMicros(inputUsd * 0.5m);
        prices[$"{sku}:reasoning"] = ToMicros(outputUsd);
        prices[$"{sku}:output"] = ToMicros(outputUsd);
    }

    private static long ToMicros(decimal usdPerUnit) => (long)(usdPerUnit * MillionTokens);
}
