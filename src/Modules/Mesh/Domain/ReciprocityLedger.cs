using DigitalBrain;

namespace IntoChat.Mesh.Domain;

public enum ReciprocityResourceKind
{
    StorageBytes = 0,
    ComputeTokens = 1,
}

public readonly record struct PeerDeviceKey(BrainId BrainId, string DeviceId);

public sealed record WorkReceipt(
    string ReceiptId,
    BrainId ProviderBrainId,
    string ProviderDeviceId,
    BrainId ConsumerBrainId,
    string ConsumerDeviceId,
    ReciprocityResourceKind ResourceKind,
    long Units,
    DateTimeOffset RecordedAtUtc);

public readonly record struct PeerCreditBalance(long StorageCreditBytes, long ComputeCreditTokens);

public sealed class ReciprocityLedger
{
    private readonly Lock _gate = new();
    private readonly HashSet<string> _seenReceiptIds = new(StringComparer.Ordinal);
    private readonly Dictionary<PeerDeviceKey, PeerCreditBalance> _balances = [];
    private readonly long _maxStorageDebtBytes;
    private readonly long _maxComputeDebtTokens;

    public ReciprocityLedger(long maxStorageDebtBytes = 256L * 1024 * 1024, long maxComputeDebtTokens = 100_000L)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxStorageDebtBytes);
        ArgumentOutOfRangeException.ThrowIfNegative(maxComputeDebtTokens);
        _maxStorageDebtBytes = maxStorageDebtBytes;
        _maxComputeDebtTokens = maxComputeDebtTokens;
    }

    public int RecordedReceiptCount
    {
        get
        {
            lock (_gate)
            {
                return _seenReceiptIds.Count;
            }
        }
    }

    public bool RecordWorkReceipt(WorkReceipt receipt)
    {
        ValidateReceipt(receipt);
        lock (_gate)
        {
            if (!_seenReceiptIds.Add(receipt.ReceiptId))
            {
                return false;
            }

            var providerKey = new PeerDeviceKey(receipt.ProviderBrainId, receipt.ProviderDeviceId);
            var consumerKey = new PeerDeviceKey(receipt.ConsumerBrainId, receipt.ConsumerDeviceId);
            ApplyDelta(providerKey, receipt.ResourceKind, receipt.Units);
            ApplyDelta(consumerKey, receipt.ResourceKind, -receipt.Units);
            return true;
        }
    }

    public PeerCreditBalance GetBalance(BrainId brainId, string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        lock (_gate)
        {
            return _balances.GetValueOrDefault(new PeerDeviceKey(brainId, deviceId));
        }
    }

    public bool IsWithinDebtQuota(
        BrainId brainId,
        string deviceId,
        ReciprocityResourceKind resourceKind,
        long requestedUnits = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        ArgumentOutOfRangeException.ThrowIfNegative(requestedUnits);
        lock (_gate)
        {
            var balance = _balances.GetValueOrDefault(new PeerDeviceKey(brainId, deviceId));
            return resourceKind switch
            {
                ReciprocityResourceKind.StorageBytes => balance.StorageCreditBytes - requestedUnits >= -_maxStorageDebtBytes,
                ReciprocityResourceKind.ComputeTokens => balance.ComputeCreditTokens - requestedUnits >= -_maxComputeDebtTokens,
                _ => throw new ArgumentOutOfRangeException(nameof(resourceKind)),
            };
        }
    }

    private void ApplyDelta(PeerDeviceKey key, ReciprocityResourceKind kind, long delta)
    {
        var current = _balances.GetValueOrDefault(key);
        _balances[key] = kind switch
        {
            ReciprocityResourceKind.StorageBytes => current with { StorageCreditBytes = checked(current.StorageCreditBytes + delta) },
            ReciprocityResourceKind.ComputeTokens => current with { ComputeCreditTokens = checked(current.ComputeCreditTokens + delta) },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static void ValidateReceipt(WorkReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.ReceiptId);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.ProviderDeviceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(receipt.ConsumerDeviceId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(receipt.Units);
    }
}
