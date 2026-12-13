using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.StrongBox;

/// <summary>
/// Hardware-signed Android/Halium <c>HardwareAuthToken</c> (<c>android.hardware.security.keymint.HardwareAuthToken</c>)
/// emitted by the dedicated fingerprint TEE/StrongBox sensor after matching an enrolled biometric template.
/// </summary>
public sealed record HardwareBiometricAuthToken(
    ulong Challenge,
    ulong UserId,
    ulong AuthenticatorId,
    uint AuthenticatorType,
    ulong TimestampMillis,
    byte[] HmacSha256Tag);

public enum BiometricGateDecision
{
    Unlocked = 0,
    RefusedBeforeFirstPinUnlockBfu = 1,
    RefusedLockdownActive = 2,
    RefusedPinReauthIntervalExpired48Hours = 3,
    RefusedTooManyFailedBiometricAttempts = 4,
    RefusedInvalidHardwareAuthToken = 5,
}

/// <summary>
/// GrapheneOS-grade BFU/AFU hardware biometric unlock gate (#991):
/// <list type="bullet">
/// <item><b>Before First Unlock (<c>BFU</c>, cold boot)</b>: ALWAYS refuses fingerprint unlock — primary state decryption requires the Weaver-throttled Owner PIN/Passphrase via <see cref="StrongBoxMasterKeyCustody"/>.</item>
/// <item><b>After First Unlock (<c>AFU</c>)</b>: Admits StrongBox-verified <see cref="HardwareBiometricAuthToken"/> strictly within 48 hours of the last full PIN entry and fewer than 3 consecutive failed touches.</item>
/// <item><b>1-Tap Lockdown</b>: Owner can trigger <see cref="EngageLockdown"/> from the power sheet / Control Center to immediately revoke AFU biometric convenience and require the Weaver PIN.</item>
/// </list>
/// </summary>
public sealed class StrongBoxBiometricGate
{
    public const uint FingerprintAuthenticatorType = 2; // HW_AUTH_FINGERPRINT
    public const int MaxFailedBiometricTouches = 3;
    public static readonly TimeSpan MandatoryPinReauthInterval = TimeSpan.FromHours(48);

    private readonly StrongBoxMasterKeyCustody _custody;
    private readonly byte[] _sharedTokenHmacKey32;
    private readonly ulong _expectedUserId;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();

    private bool _firstBootWeaverPinCompleted;
    private bool _lockdownActive;
    private int _consecutiveFailedBiometrics;
    private DateTimeOffset _lastVerifiedPinUtc;

    public StrongBoxBiometricGate(
        StrongBoxMasterKeyCustody custody,
        ReadOnlySpan<byte> sharedHardwareAuthTokenHmacKey32,
        ulong expectedUserId = 1,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(custody);
        if (sharedHardwareAuthTokenHmacKey32.Length != 32)
        {
            throw new ArgumentException("StrongBox HardwareAuthToken verification key must be 32 bytes.", nameof(sharedHardwareAuthTokenHmacKey32));
        }

        _custody = custody;
        _sharedTokenHmacKey32 = sharedHardwareAuthTokenHmacKey32.ToArray();
        _expectedUserId = expectedUserId;
        _clock = clock ?? TimeProvider.System;
    }

    public bool IsAfterFirstUnlockAfu
    {
        get
        {
            lock (_gate) { return _firstBootWeaverPinCompleted; }
        }
    }

    public bool IsLockdownActive
    {
        get
        {
            lock (_gate) { return _lockdownActive; }
        }
    }

    public int ConsecutiveFailedBiometricAttempts
    {
        get
        {
            lock (_gate) { return _consecutiveFailedBiometrics; }
        }
    }

    public bool CanAttemptBiometricUnlock
    {
        get
        {
            lock (_gate)
            {
                if (!_firstBootWeaverPinCompleted || _lockdownActive || _consecutiveFailedBiometrics >= MaxFailedBiometricTouches)
                {
                    return false;
                }

                return _clock.GetUtcNow() - _lastVerifiedPinUtc < MandatoryPinReauthInterval;
            }
        }
    }

    public WeaverThrottleReply UnlockWithWeaverPin(uint weaverSlotId, string ownerPin)
    {
        var reply = _custody.UnlockColdBootWithWeaverPin(weaverSlotId, ownerPin);
        lock (_gate)
        {
            _firstBootWeaverPinCompleted = true;
            _lockdownActive = false;
            _consecutiveFailedBiometrics = 0;
            _lastVerifiedPinUtc = _clock.GetUtcNow();
        }

        return reply;
    }

    public void EngageLockdown()
    {
        lock (_gate)
        {
            _lockdownActive = true;
        }
    }

    public void RecordFailedBiometricTouch()
    {
        lock (_gate)
        {
            _consecutiveFailedBiometrics++;
        }
    }

    public BiometricGateDecision TryUnlockWithBiometricToken(
        ulong expectedChallenge,
        HardwareBiometricAuthToken? token)
    {
        lock (_gate)
        {
            if (!_firstBootWeaverPinCompleted)
            {
                return BiometricGateDecision.RefusedBeforeFirstPinUnlockBfu;
            }

            if (_lockdownActive)
            {
                return BiometricGateDecision.RefusedLockdownActive;
            }

            if (_consecutiveFailedBiometrics >= MaxFailedBiometricTouches)
            {
                return BiometricGateDecision.RefusedTooManyFailedBiometricAttempts;
            }

            var now = _clock.GetUtcNow();
            if (now - _lastVerifiedPinUtc >= MandatoryPinReauthInterval)
            {
                return BiometricGateDecision.RefusedPinReauthIntervalExpired48Hours;
            }

            if (token is null
                || token.Challenge != expectedChallenge
                || token.UserId != _expectedUserId
                || token.AuthenticatorType != FingerprintAuthenticatorType
                || token.HmacSha256Tag is not { Length: 32 })
            {
                _consecutiveFailedBiometrics++;
                return BiometricGateDecision.RefusedInvalidHardwareAuthToken;
            }

            var expectedTag = ComputeHardwareAuthTokenHmac(_sharedTokenHmacKey32, token);
            if (!CryptographicOperations.FixedTimeEquals(expectedTag, token.HmacSha256Tag))
            {
                _consecutiveFailedBiometrics++;
                return BiometricGateDecision.RefusedInvalidHardwareAuthToken;
            }

            _consecutiveFailedBiometrics = 0;
            return BiometricGateDecision.Unlocked;
        }
    }

    public static HardwareBiometricAuthToken MintSignedToken(
        ReadOnlySpan<byte> sharedHmacKey32,
        ulong challenge,
        ulong userId,
        ulong authenticatorId,
        ulong timestampMillis,
        uint authenticatorType = FingerprintAuthenticatorType)
    {
        var unsigned = new HardwareBiometricAuthToken(challenge, userId, authenticatorId, authenticatorType, timestampMillis, []);
        var tag = ComputeHardwareAuthTokenHmac(sharedHmacKey32, unsigned);
        return unsigned with { HmacSha256Tag = tag };
    }

    private static byte[] ComputeHardwareAuthTokenHmac(ReadOnlySpan<byte> key32, HardwareBiometricAuthToken token)
    {
        Span<byte> payload = stackalloc byte[1 + 8 + 8 + 8 + 4 + 8];
        payload[0] = 0; // version 0
        BinaryPrimitives.WriteUInt64LittleEndian(payload.Slice(1, 8), token.Challenge);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.Slice(9, 8), token.UserId);
        BinaryPrimitives.WriteUInt64LittleEndian(payload.Slice(17, 8), token.AuthenticatorId);
        BinaryPrimitives.WriteUInt32BigEndian(payload.Slice(25, 4), token.AuthenticatorType);
        BinaryPrimitives.WriteUInt64BigEndian(payload.Slice(29, 8), token.TimestampMillis);
        return HMACSHA256.HashData(key32, payload);
    }
}
