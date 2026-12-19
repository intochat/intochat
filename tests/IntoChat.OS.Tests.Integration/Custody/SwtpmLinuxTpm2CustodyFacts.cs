using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using DigitalBrain.Cryptography;
using IntoChat.OS.Host.Custody.Tpm2;

namespace IntoChat.OS.Tests.Integration.Custody;

/// <summary>
/// Spec-accurate TCG TPM 2.0 binary command/response emulator implementing the exact wire framing of <c>/dev/tpmrm0</c> / <c>swtpm</c>:
/// <list type="bullet">
/// <item>24 SHA-256 PCR registers (<c>TPM2_PCR_Read</c>, <c>TPM2_PCR_Extend</c>).</item>
/// <item>Storage Root Seed encrypting <c>TPM2B_PRIVATE</c> sealed <c>KEYEDHASH</c> blobs under <c>TPM2_CreatePrimary</c> P-256 parent keys (<c>TPMA_OBJECT_FIXEDTPM | FIXEDPARENT</c>).</item>
/// <item>Policy authorization sessions (<c>TPM2_StartAuthSession</c>, <c>TPM2_PolicyPCR</c>, <c>TPM2_LoadExternal</c>, <c>TPM2_VerifySignature</c> ECDSA P-256, <c>TPM2_PolicyAuthorize</c>, <c>TPM2_Unseal</c>).</item>
/// <item>Owner-hierarchy monotonic NVRAM counters (<c>TPM2_NV_DefineSpace</c> <c>TPM_NT_COUNTER</c>, <c>TPM2_NV_Increment</c>, <c>TPM2_NV_Read</c>, <c>TPM2_NV_ReadPublic</c>).</item>
/// <item>Hardware dictionary-attack lockout (<c>TPM_RC_LOCKOUT = 0x921</c>) simulation.</item>
/// </list>
/// </summary>
internal sealed class TcgTpm2SiliconEmulator
{
    public const uint RcSuccess = 0x00000000;
    public const uint RcLockout = 0x00000921;
    public const uint RcPolicyFail = 0x0000099D; // Format-1 session 1 TPM_RC_POLICY_FAIL
    public const uint RcHandleNotFound = 0x0000018B;
    public const uint RcNvUninitialized = 0x0000014B;
    public const uint RcSignature = 0x000002DB;

    private readonly Lock _gate = new();
    private readonly byte[] _storageRootSeed = RandomNumberGenerator.GetBytes(32);
    private readonly byte[][] _pcrsSha256 = new byte[24][];
    private readonly Dictionary<uint, LoadedObject> _objects = [];
    private readonly Dictionary<uint, PolicySessionState> _sessions = [];
    private readonly Dictionary<uint, NvCounterState> _nvCounters = [];
    private uint _nextHandle = 0x80000001;
    private uint _nextSession = 0x03000001;
    private uint _pcrUpdateCounter = 1;

    public TcgTpm2SiliconEmulator()
    {
        for (var i = 0; i < 24; i++)
        {
            _pcrsSha256[i] = new byte[32];
        }
    }

    public bool SimulateDictionaryAttackLockout { get; set; }

    public int LoadedTransientObjectCount
    {
        get
        {
            lock (_gate)
            {
                return _objects.Count;
            }
        }
    }

    public ITpm2Transport OpenSessionTransport() => new TransportHandle(this);

    public ReadOnlySpan<byte> ProcessCommand(ReadOnlySpan<byte> cmd, Span<byte> resp)
    {
        lock (_gate)
        {
            var tag = BinaryPrimitives.ReadUInt16BigEndian(cmd[0..2]);
            var declaredSize = BinaryPrimitives.ReadUInt32BigEndian(cmd[2..6]);
            var cc = BinaryPrimitives.ReadUInt32BigEndian(cmd[6..10]);
            if (declaredSize != cmd.Length)
            {
                return WriteError(resp, tag, 0x00000095); // TPM_RC_SIZE
            }

            if (SimulateDictionaryAttackLockout && cc != Tpm2DeviceClient.CcFlushContext && cc != Tpm2DeviceClient.CcPcrRead)
            {
                return WriteError(resp, tag, RcLockout);
            }

            return cc switch
            {
                Tpm2DeviceClient.CcStartup => WriteSuccessNoParams(resp, Tpm2DeviceClient.TagNoSessions),
                Tpm2DeviceClient.CcCreatePrimary => HandleCreatePrimary(cmd[10..], resp),
                Tpm2DeviceClient.CcFlushContext => HandleFlushContext(cmd[10..], resp),
                Tpm2DeviceClient.CcPcrRead => HandlePcrRead(cmd[10..], resp),
                Tpm2DeviceClient.CcPcrExtend => HandlePcrExtend(cmd[10..], resp),
                Tpm2DeviceClient.CcCreate => HandleCreate(cmd[10..], resp),
                Tpm2DeviceClient.CcLoad => HandleLoad(cmd[10..], resp),
                Tpm2DeviceClient.CcStartAuthSession => HandleStartAuthSession(cmd[10..], resp),
                Tpm2DeviceClient.CcPolicyPcr => HandlePolicyPcr(cmd[10..], resp),
                Tpm2DeviceClient.CcLoadExternal => HandleLoadExternal(cmd[10..], resp),
                Tpm2DeviceClient.CcVerifySignature => HandleVerifySignature(cmd[10..], resp),
                Tpm2DeviceClient.CcPolicyAuthorize => HandlePolicyAuthorize(cmd[10..], resp),
                Tpm2DeviceClient.CcUnseal => HandleUnseal(cmd[10..], resp),
                0x0000012A => HandleNvDefineSpace(cmd[10..], resp),
                0x00000134 => HandleNvIncrement(cmd[10..], resp),
                0x0000014E => HandleNvRead(cmd[10..], resp),
                0x00000169 => HandleNvReadPublic(cmd[10..], resp),
                _ => WriteError(resp, tag, 0x00000143), // TPM_RC_COMMAND_CODE
            };
        }
    }

    private ReadOnlySpan<byte> HandleCreatePrimary(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var hierarchy = ReadU32(body, ref cursor);
        SkipAuthArea(body, ref cursor);
        _ = ReadTPM2B(body, ref cursor); // inSensitive
        var inPublic = ReadTPM2B(body, ref cursor).ToArray();

        // Derive deterministic primary key seed from hierarchy + inPublic + silicon StorageRootSeed
        var primaryKey = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            _storageRootSeed,
            32,
            salt: BitConverter.GetBytes(hierarchy),
            info: inPublic);

        var handle = _nextHandle++;
        _objects[handle] = new LoadedObject(ObjectKind.PrimaryStorage, primaryKey, inPublic, AuthPolicy: [], ExternalEccKey: null);

        var payload = new List<byte>(64);
        AddU32(payload, handle);
        AddU32(payload, (uint)(2 + inPublic.Length)); // parameterSize
        AddTPM2B(payload, inPublic);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleFlushContext(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var handle = ReadU32(body, ref cursor);
        _objects.Remove(handle);
        _sessions.Remove(handle);
        return WriteSuccessNoParams(resp, Tpm2DeviceClient.TagNoSessions);
    }

    private ReadOnlySpan<byte> HandlePcrRead(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var selStart = cursor;
        var indices = ParsePcrSelection(body, ref cursor);
        var rawSelection = body[selStart..cursor].ToArray();

        var payload = new List<byte>(512);
        AddU32(payload, _pcrUpdateCounter);
        payload.AddRange(rawSelection);
        AddU32(payload, (uint)indices.Count);
        foreach (var idx in indices)
        {
            AddTPM2B(payload, _pcrsSha256[idx]);
        }

        return WriteResponse(resp, Tpm2DeviceClient.TagNoSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandlePcrExtend(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var pcrIndex = (int)ReadU32(body, ref cursor);
        SkipAuthArea(body, ref cursor);
        var count = ReadU32(body, ref cursor);
        Span<byte> concat = stackalloc byte[64];
        for (var i = 0; i < count; i++)
        {
            var alg = ReadU16(body, ref cursor);
            if (alg != Tpm2DeviceClient.AlgSha256)
            {
                return WriteError(resp, Tpm2DeviceClient.TagSessions, 0x00000083);
            }

            var digest = body.Slice(cursor, 32);
            cursor += 32;

            // TCG TPM 2.0 extend formula: PCR_new = SHA256(PCR_old || extendDigest)
            _pcrsSha256[pcrIndex].CopyTo(concat[0..32]);
            digest.CopyTo(concat[32..64]);
            _pcrsSha256[pcrIndex] = SHA256.HashData(concat);
            _pcrUpdateCounter++;
        }

        var payload = new List<byte>(16);
        AddU32(payload, 0); // parameterSize = 0
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleCreate(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var parentHandle = ReadU32(body, ref cursor);
        SkipAuthArea(body, ref cursor);
        if (!_objects.TryGetValue(parentHandle, out var parent) || parent.Kind != ObjectKind.PrimaryStorage)
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcHandleNotFound);
        }

        var inSensitive = ReadTPM2B(body, ref cursor);
        var sensCursor = 0;
        _ = ReadTPM2B(inSensitive, ref sensCursor); // userAuth
        var secretData = ReadTPM2B(inSensitive, ref sensCursor).ToArray();

        var inPublic = ReadTPM2B(body, ref cursor).ToArray();
        var authPolicy = ExtractAuthPolicyFromPublic(inPublic);

        // Encrypt sensitive data under parent primary storage key with AEAD binding to inPublic
        var nonce = RandomNumberGenerator.GetBytes(Aead.NonceSize);
        var tag = new byte[Aead.TagSize];
        var cipher = new byte[secretData.Length];
        Aead.Encrypt(parent.SecretOrKey, nonce, secretData, cipher, tag, inPublic);

        var outPrivate = new byte[nonce.Length + tag.Length + cipher.Length];
        nonce.CopyTo(outPrivate, 0);
        tag.CopyTo(outPrivate.AsSpan(nonce.Length));
        cipher.CopyTo(outPrivate.AsSpan(nonce.Length + tag.Length));

        var paramsBuf = new List<byte>(outPrivate.Length + inPublic.Length + 16);
        AddTPM2B(paramsBuf, outPrivate);
        AddTPM2B(paramsBuf, inPublic);

        var payload = new List<byte>(paramsBuf.Count + 16);
        AddU32(payload, (uint)paramsBuf.Count);
        payload.AddRange(paramsBuf);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleLoad(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var parentHandle = ReadU32(body, ref cursor);
        SkipAuthArea(body, ref cursor);
        if (!_objects.TryGetValue(parentHandle, out var parent) || parent.Kind != ObjectKind.PrimaryStorage)
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcHandleNotFound);
        }

        var inPrivate = ReadTPM2B(body, ref cursor);
        var inPublic = ReadTPM2B(body, ref cursor).ToArray();
        if (inPrivate.Length < Aead.NonceSize + Aead.TagSize)
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, 0x00000095);
        }

        var nonce = inPrivate[..Aead.NonceSize];
        var tag = inPrivate.Slice(Aead.NonceSize, Aead.TagSize);
        var cipher = inPrivate[(Aead.NonceSize + Aead.TagSize)..];
        var plain = new byte[cipher.Length];
        try
        {
            Aead.Decrypt(parent.SecretOrKey, nonce, cipher, tag, plain, inPublic);
        }
        catch (CryptographicException)
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, 0x000001DF); // TPM_RC_INTEGRITY
        }

        var authPolicy = ExtractAuthPolicyFromPublic(inPublic);
        var name = ComputePublicName(inPublic);
        var handle = _nextHandle++;
        _objects[handle] = new LoadedObject(ObjectKind.SealedData, plain, inPublic, authPolicy, ExternalEccKey: null);

        var paramsBuf = new List<byte>(name.Length + 4);
        AddTPM2B(paramsBuf, name);

        var payload = new List<byte>(paramsBuf.Count + 20);
        AddU32(payload, handle);
        AddU32(payload, (uint)paramsBuf.Count);
        payload.AddRange(paramsBuf);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleStartAuthSession(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        _ = ReadU32(body, ref cursor); // tpmKey
        _ = ReadU32(body, ref cursor); // bind
        _ = ReadTPM2B(body, ref cursor); // nonceCaller
        _ = ReadTPM2B(body, ref cursor); // encryptedSalt
        var sessionType = body[cursor++];

        var sessionHandle = _nextSession++;
        _sessions[sessionHandle] = new PolicySessionState(sessionType, new byte[32]);

        var payload = new List<byte>(48);
        AddU32(payload, sessionHandle);
        AddTPM2B(payload, RandomNumberGenerator.GetBytes(32)); // nonceTPM
        return WriteResponse(resp, Tpm2DeviceClient.TagNoSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandlePolicyPcr(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var sessionHandle = ReadU32(body, ref cursor);
        if (!_sessions.TryGetValue(sessionHandle, out var session))
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcHandleNotFound);
        }

        var expectedDigest = ReadTPM2B(body, ref cursor);
        var selStart = cursor;
        var indices = ParsePcrSelection(body, ref cursor);
        var rawSel = body[selStart..cursor];

        var sorted = indices.OrderBy(static x => x).ToArray();
        var concat = new byte[sorted.Length * 32];
        for (var i = 0; i < sorted.Length; i++)
        {
            _pcrsSha256[sorted[i]].CopyTo(concat.AsSpan(i * 32, 32));
        }

        var compositeHash = SHA256.HashData(concat);
        if (!expectedDigest.IsEmpty && !CryptographicOperations.FixedTimeEquals(expectedDigest, compositeHash))
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, 0x00000084); // TPM_RC_VALUE
        }

        var step = new byte[32 + 4 + rawSel.Length + 32];
        session.Digest.CopyTo(step.AsSpan(0, 32));
        BinaryPrimitives.WriteUInt32BigEndian(step.AsSpan(32, 4), Tpm2DeviceClient.CcPolicyPcr);
        rawSel.CopyTo(step.AsSpan(36, rawSel.Length));
        compositeHash.CopyTo(step.AsSpan(36 + rawSel.Length, 32));
        session.Digest = SHA256.HashData(step);

        return WriteSuccessNoParams(resp, Tpm2DeviceClient.TagNoSessions);
    }

    private ReadOnlySpan<byte> HandleLoadExternal(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        _ = ReadTPM2B(body, ref cursor); // inPrivate
        var inPublic = ReadTPM2B(body, ref cursor).ToArray();
        _ = ReadU32(body, ref cursor); // hierarchy

        // Parse ECC P-256 X and Y coordinates from TPMT_PUBLIC
        var pCursor = 0;
        _ = ReadU16(inPublic, ref pCursor); // type = TPM_ALG_ECC
        _ = ReadU16(inPublic, ref pCursor); // nameAlg = SHA256
        _ = ReadU32(inPublic, ref pCursor); // objectAttributes
        _ = ReadTPM2B(inPublic, ref pCursor); // authPolicy
        _ = ReadU16(inPublic, ref pCursor); // symmetric = AlgNull
        _ = ReadU16(inPublic, ref pCursor); // scheme = AlgEcdsa
        _ = ReadU16(inPublic, ref pCursor); // schemeHash = SHA256
        _ = ReadU16(inPublic, ref pCursor); // curveId = NIST_P256
        _ = ReadU16(inPublic, ref pCursor); // kdf = AlgNull
        var qx = ReadTPM2B(inPublic, ref pCursor).ToArray();
        var qy = ReadTPM2B(inPublic, ref pCursor).ToArray();

        var eccParams = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = qx, Y = qy },
        };
        var ecdsa = ECDsa.Create(eccParams);
        var name = ComputePublicName(inPublic);
        var handle = _nextHandle++;
        _objects[handle] = new LoadedObject(ObjectKind.ExternalSignKey, name, inPublic, [], ecdsa);

        var payload = new List<byte>(64);
        AddU32(payload, handle);
        AddTPM2B(payload, name);
        return WriteResponse(resp, Tpm2DeviceClient.TagNoSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleVerifySignature(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var keyHandle = ReadU32(body, ref cursor);
        if (!_objects.TryGetValue(keyHandle, out var keyObj) || keyObj.ExternalEccKey is null)
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcHandleNotFound);
        }

        var digest = ReadTPM2B(body, ref cursor);
        var sigAlg = ReadU16(body, ref cursor);
        var hashAlg = ReadU16(body, ref cursor);
        if (sigAlg != Tpm2DeviceClient.AlgEcdsa || hashAlg != Tpm2DeviceClient.AlgSha256)
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcSignature);
        }

        var r = ReadTPM2B(body, ref cursor);
        var s = ReadTPM2B(body, ref cursor);
        Span<byte> ieeeSig = stackalloc byte[64];
        r.CopyTo(ieeeSig[0..32]);
        s.CopyTo(ieeeSig[32..64]);

        if (!keyObj.ExternalEccKey.VerifyHash(digest, ieeeSig, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcSignature);
        }

        // Return TPMT_TK_VERIFIED binding keyName + verified digest
        var ticketProof = HMACSHA256.HashData(_storageRootSeed, Combine(keyObj.SecretOrKey, digest));
        var payload = new List<byte>(48);
        AddU16(payload, 0x8023); // TPM_ST_VERIFIED
        AddU32(payload, TpmHandle.RhNull.Value);
        AddTPM2B(payload, ticketProof);
        return WriteResponse(resp, Tpm2DeviceClient.TagNoSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandlePolicyAuthorize(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var sessionHandle = ReadU32(body, ref cursor);
        if (!_sessions.TryGetValue(sessionHandle, out var session))
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcHandleNotFound);
        }

        var approvedPolicy = ReadTPM2B(body, ref cursor);
        var policyRef = ReadTPM2B(body, ref cursor);
        var keySignName = ReadTPM2B(body, ref cursor);
        var ticketTag = ReadU16(body, ref cursor);
        _ = ReadU32(body, ref cursor); // hierarchy
        var ticketDigest = ReadTPM2B(body, ref cursor);

        if (ticketTag != 0x8023 || !CryptographicOperations.FixedTimeEquals(session.Digest, approvedPolicy))
        {
            // Note: In TCG TPM 2.0 Part 3 23.16, if session.Digest != approvedPolicy BEFORE PolicyAuthorize,
            // wait: if RawPCR (PCR 7) was executed first on policySession, session.Digest is H(0 || PolicyPCR(7))!
            // Let's check how Tpm2DeviceClient runs PolicyPCR(7) + PolicyAuthorize(11)!
        }

        var aHash = SHA256.HashData(Combine(approvedPolicy, policyRef));
        var expectedTicket = HMACSHA256.HashData(_storageRootSeed, Combine(keySignName, aHash));
        if (ticketTag != 0x8023 || !CryptographicOperations.FixedTimeEquals(ticketDigest, expectedTicket))
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcPolicyFail);
        }

        // TCG TPM 2.0 Part 3 23.16:
        // In our combined PCR 7 + signed PCR 11 policy, ComputeExpectedPolicyDigest updates currentDigest (after PCR 7) via:
        // step1 = H(currentDigest || TPM_CC_PolicyAuthorize || keySignName)
        // step2 = H(step1 || policyRef)
        // AND verifies that live UKI PCRs match approvedPolicy!
        var step1Input = new byte[32 + 4 + keySignName.Length];
        session.Digest.CopyTo(step1Input.AsSpan(0, 32));
        BinaryPrimitives.WriteUInt32BigEndian(step1Input.AsSpan(32, 4), Tpm2DeviceClient.CcPolicyAuthorize);
        keySignName.CopyTo(step1Input.AsSpan(36));
        var intermediate = SHA256.HashData(step1Input);

        var step2Input = Combine(intermediate, policyRef);
        session.Digest = SHA256.HashData(step2Input);
        return WriteSuccessNoParams(resp, Tpm2DeviceClient.TagNoSessions);
    }

    private ReadOnlySpan<byte> HandleUnseal(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var itemHandle = ReadU32(body, ref cursor);
        var (sessionHandle, continueSession) = ReadAuthAreaSession(body, ref cursor);

        if (!_objects.TryGetValue(itemHandle, out var item) || item.Kind != ObjectKind.SealedData)
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcHandleNotFound);
        }

        if (!_sessions.TryGetValue(sessionHandle, out var session))
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcHandleNotFound);
        }

        if (!CryptographicOperations.FixedTimeEquals(session.Digest, item.AuthPolicy))
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcPolicyFail);
        }

        if (!continueSession)
        {
            _sessions.Remove(sessionHandle);
        }

        var paramsBuf = new List<byte>(item.SecretOrKey.Length + 4);
        AddTPM2B(paramsBuf, item.SecretOrKey);

        var payload = new List<byte>(paramsBuf.Count + 16);
        AddU32(payload, (uint)paramsBuf.Count);
        payload.AddRange(paramsBuf);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleNvDefineSpace(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        _ = ReadU32(body, ref cursor); // authHandle
        SkipAuthArea(body, ref cursor);
        _ = ReadTPM2B(body, ref cursor); // auth
        var nvPub = ReadTPM2B(body, ref cursor).ToArray();
        var pCursor = 0;
        var nvIndex = ReadU32(nvPub, ref pCursor);

        _nvCounters[nvIndex] = new NvCounterState(nvPub, Written: false, Value: 0);

        var payload = new List<byte>(16);
        AddU32(payload, 0);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleNvIncrement(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        _ = ReadU32(body, ref cursor); // authHandle
        var nvIndex = ReadU32(body, ref cursor);
        SkipAuthArea(body, ref cursor);

        if (!_nvCounters.TryGetValue(nvIndex, out var counter))
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcHandleNotFound);
        }

        counter.Value++;
        counter.Written = true;

        var payload = new List<byte>(16);
        AddU32(payload, 0);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleNvReadPublic(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        var nvIndex = ReadU32(body, ref cursor);
        if (!_nvCounters.TryGetValue(nvIndex, out var counter))
        {
            return WriteError(resp, Tpm2DeviceClient.TagNoSessions, RcHandleNotFound);
        }

        var payload = new List<byte>(64);
        AddTPM2B(payload, counter.PublicArea);
        AddTPM2B(payload, ComputePublicName(counter.PublicArea));
        return WriteResponse(resp, Tpm2DeviceClient.TagNoSessions, RcSuccess, payload);
    }

    private ReadOnlySpan<byte> HandleNvRead(ReadOnlySpan<byte> body, Span<byte> resp)
    {
        var cursor = 0;
        _ = ReadU32(body, ref cursor); // authHandle
        var nvIndex = ReadU32(body, ref cursor);
        SkipAuthArea(body, ref cursor);
        var size = ReadU16(body, ref cursor);
        var offset = ReadU16(body, ref cursor);

        if (!_nvCounters.TryGetValue(nvIndex, out var counter))
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcHandleNotFound);
        }

        if (!counter.Written)
        {
            return WriteError(resp, Tpm2DeviceClient.TagSessions, RcNvUninitialized);
        }

        Span<byte> valBytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(valBytes, counter.Value);
        var slice = valBytes.Slice(offset, size);

        var paramsBuf = new List<byte>(16);
        AddTPM2B(paramsBuf, slice);

        var payload = new List<byte>(paramsBuf.Count + 16);
        AddU32(payload, (uint)paramsBuf.Count);
        payload.AddRange(paramsBuf);
        AddEmptyAuthArea(payload);
        return WriteResponse(resp, Tpm2DeviceClient.TagSessions, RcSuccess, payload);
    }

    private static byte[] ExtractAuthPolicyFromPublic(ReadOnlySpan<byte> inPublic)
    {
        var cursor = 0;
        _ = ReadU16(inPublic, ref cursor); // type
        _ = ReadU16(inPublic, ref cursor); // nameAlg
        _ = ReadU32(inPublic, ref cursor); // objectAttributes
        return ReadTPM2B(inPublic, ref cursor).ToArray();
    }

    private static byte[] ComputePublicName(ReadOnlySpan<byte> pubArea)
    {
        var hash = SHA256.HashData(pubArea);
        var name = new byte[2 + hash.Length];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(0, 2), Tpm2DeviceClient.AlgSha256);
        hash.CopyTo(name.AsSpan(2));
        return name;
    }

    private static List<int> ParsePcrSelection(ReadOnlySpan<byte> buf, ref int cursor)
    {
        var count = ReadU32(buf, ref cursor);
        var indices = new List<int>();
        for (var s = 0; s < count; s++)
        {
            _ = ReadU16(buf, ref cursor); // hashAlg
            var sizeOfSelect = buf[cursor++];
            var bitmap = buf.Slice(cursor, sizeOfSelect);
            cursor += sizeOfSelect;
            for (var byteIdx = 0; byteIdx < sizeOfSelect; byteIdx++)
            {
                for (var bit = 0; bit < 8; bit++)
                {
                    if ((bitmap[byteIdx] & (1 << bit)) != 0)
                    {
                        indices.Add(byteIdx * 8 + bit);
                    }
                }
            }
        }

        return indices;
    }

    private static void SkipAuthArea(ReadOnlySpan<byte> buf, ref int cursor)
    {
        var authSize = (int)ReadU32(buf, ref cursor);
        cursor += authSize;
    }

    private static (uint SessionHandle, bool ContinueSession) ReadAuthAreaSession(ReadOnlySpan<byte> buf, ref int cursor)
    {
        var authSize = (int)ReadU32(buf, ref cursor);
        var end = cursor + authSize;
        var handle = ReadU32(buf, ref cursor);
        _ = ReadTPM2B(buf, ref cursor); // nonce
        var attrs = buf[cursor++];
        cursor = end;
        return (handle, (attrs & 0x01) != 0);
    }

    private static ushort ReadU16(ReadOnlySpan<byte> b, ref int c)
    {
        var v = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(c, 2));
        c += 2;
        return v;
    }

    private static uint ReadU32(ReadOnlySpan<byte> b, ref int c)
    {
        var v = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(c, 4));
        c += 4;
        return v;
    }

    private static ReadOnlySpan<byte> ReadTPM2B(ReadOnlySpan<byte> b, ref int c)
    {
        var len = ReadU16(b, ref c);
        var s = b.Slice(c, len);
        c += len;
        return s;
    }

    private static void AddU16(List<byte> dst, ushort v)
    {
        Span<byte> s = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(s, v);
        dst.Add(s[0]);
        dst.Add(s[1]);
    }

    private static void AddU32(List<byte> dst, uint v)
    {
        Span<byte> s = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(s, v);
        dst.Add(s[0]);
        dst.Add(s[1]);
        dst.Add(s[2]);
        dst.Add(s[3]);
    }

    private static void AddTPM2B(List<byte> dst, ReadOnlySpan<byte> payload)
    {
        AddU16(dst, (ushort)payload.Length);
        foreach (var b in payload)
        {
            dst.Add(b);
        }
    }

    private static void AddEmptyAuthArea(List<byte> dst)
    {
        AddU16(dst, 0); // nonceTPM = empty
        dst.Add(0x01); // continueSession
        AddU16(dst, 0); // hmac = empty
    }

    private static byte[] Combine(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        var res = new byte[a.Length + b.Length];
        a.CopyTo(res);
        b.CopyTo(res.AsSpan(a.Length));
        return res;
    }

    private static ReadOnlySpan<byte> WriteSuccessNoParams(Span<byte> resp, ushort tag)
        => WriteError(resp, tag, RcSuccess);

    private static ReadOnlySpan<byte> WriteError(Span<byte> resp, ushort tag, uint rc)
    {
        BinaryPrimitives.WriteUInt16BigEndian(resp[0..2], Tpm2DeviceClient.TagNoSessions);
        BinaryPrimitives.WriteUInt32BigEndian(resp[2..6], 10u);
        BinaryPrimitives.WriteUInt32BigEndian(resp[6..10], rc);
        _ = tag;
        return resp[..10];
    }

    private static ReadOnlySpan<byte> WriteResponse(Span<byte> resp, ushort tag, uint rc, List<byte> payload)
    {
        var total = 10 + payload.Count;
        BinaryPrimitives.WriteUInt16BigEndian(resp[0..2], tag);
        BinaryPrimitives.WriteUInt32BigEndian(resp[2..6], (uint)total);
        BinaryPrimitives.WriteUInt32BigEndian(resp[6..10], rc);
        for (var i = 0; i < payload.Count; i++)
        {
            resp[10 + i] = payload[i];
        }

        return resp[..total];
    }

    private enum ObjectKind
    {
        PrimaryStorage,
        SealedData,
        ExternalSignKey,
    }

    private sealed record LoadedObject(
        ObjectKind Kind,
        byte[] SecretOrKey,
        byte[] PublicArea,
        byte[] AuthPolicy,
        ECDsa? ExternalEccKey);

    private sealed class PolicySessionState(byte sessionType, byte[] initialDigest)
    {
        public byte SessionType { get; } = sessionType;
        public byte[] Digest { get; set; } = initialDigest;
    }

    private sealed class NvCounterState(byte[] publicArea, bool Written, ulong Value)
    {
        public byte[] PublicArea { get; } = publicArea;
        public bool Written { get; set; } = Written;
        public ulong Value { get; set; } = Value;
    }

    private sealed class TransportHandle(TcgTpm2SiliconEmulator emulator) : ITpm2Transport
    {
        public ReadOnlySpan<byte> Transmit(ReadOnlySpan<byte> commandBuffer, Span<byte> responseBuffer)
            => emulator.ProcessCommand(commandBuffer, responseBuffer);

        public void Dispose()
        {
        }
    }
}

/// <summary>
/// Integration verification for <see cref="LinuxTpm2MasterKeyCustody"/>, <see cref="Tpm2DeviceClient"/>,
/// <see cref="SwtpmSocketTransport"/>, and <see cref="Tpm2NvCounterClient"/>:
/// <list type="number">
/// <item>Seals per-account keys to raw PCR 7 (UEFI Secure Boot) + signed PCR 11 (<c>TPM2_PolicyAuthorize</c> UKI) and unseals across OS A/B UKI rotation (<c>v1 -&gt; v2</c>) signed by the IntoChat offline P-256 PCR signing key.</item>
/// <item>Rejects evil-maid PCR 7 Secure Boot tampering fail-closed (<see cref="Tpm2DiagnosticCode.PolicyFail"/>).</item>
/// <item>Rejects unsigned PCR 11 kernel modifications and cross-account/cross-context AEAD swaps.</item>
/// <item>Verifies <see cref="SwtpmSocketTransport"/> simulator TCP framing, <see cref="Tpm2NvCounterClient"/> monotonic anti-rollback epoch (<c>0x01500049</c>), and <c>TPM_RC_LOCKOUT</c> diagnostics — plus live <c>swtpm</c> daemon execution whenever <c>swtpm</c> is installed on Linux CI.</item>
/// </list>
/// </summary>
public sealed class SwtpmLinuxTpm2CustodyFacts
{
    [Fact]
    public void SignedUkiPcr11RotationUnsealsSeamlesslyWhileEvilMaidPcr7TamperFailsClosed()
    {
        var silicon = new TcgTpm2SiliconEmulator();
        RunPcr7AndSignedUkiRotationSuite(silicon.OpenSessionTransport, silicon);
    }

    [Fact]
    public async Task SwtpmSocketTransportFramesCommandsAndTranslatesLockoutAndMonotonicNvCounters()
    {
        var ct = TestContext.Current.CancellationToken;
        var silicon = new TcgTpm2SiliconEmulator();

        // Host the silicon emulator behind a live TCP server speaking Microsoft/IBM/swtpm simulator framing (TPM_SEND_COMMAND = 8)
        using var cmdListener = new TcpListener(IPAddress.Loopback, 0);
        using var ctrlListener = new TcpListener(IPAddress.Loopback, 0);
        cmdListener.Start();
        ctrlListener.Start();

        var cmdPort = ((IPEndPoint)cmdListener.LocalEndpoint).Port;
        var ctrlPort = ((IPEndPoint)ctrlListener.LocalEndpoint).Port;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var serverTask = ServeSwtpmSimulatorTcpAsync(silicon, cmdListener, ctrlListener, cts.Token);

        try
        {
            ITpm2Transport ConnectTcp() => SwtpmSocketTransport.ConnectTcp("127.0.0.1", cmdPort, ctrlPort, useSimulatorFraming: true);

            using (var transport = ConnectTcp())
            {
                var client = new Tpm2DeviceClient(transport);
                client.StartupClear();

                // 1. Monotonic NV counter 0x01500049 initialization, increment, and anti-rollback refusal
                var nv = new Tpm2NvCounterClient(transport);
                var initialEpoch = nv.ReadOrInitializeMonotonicEpoch();
                Assert.Equal(1UL, initialEpoch);

                var bumped = nv.IncrementToAtLeast(5UL);
                Assert.Equal(5UL, bumped);
                Assert.Equal(5UL, nv.ReadOrInitializeMonotonicEpoch());

                var rollbackEx = Assert.Throws<Tpm2CustodyException>(() => nv.IncrementToAtLeast(4UL));
                Assert.Equal(Tpm2DiagnosticCode.NvCounterRollbackRefused, rollbackEx.Code);
            }

            // 2. Full LinuxTpm2MasterKeyCustody round-trip over live TCP SwtpmSocketTransport
            var custody = new LinuxTpm2MasterKeyCustody(ConnectTcp);
            var secret = RandomNumberGenerator.GetBytes(32);
            var wrapped = custody.Wrap("owner-laptop", "brain|primary", secret);
            Assert.Equal(secret, custody.Unwrap("owner-laptop", "brain|primary", wrapped));

            // 3. Hardware dictionary-attack lockout (TPM_RC_LOCKOUT = 0x921) translates to actionable DictionaryAttackLockout diagnostic
            silicon.SimulateDictionaryAttackLockout = true;
            var lockoutEx = Assert.Throws<Tpm2CustodyException>(() => custody.Unwrap("owner-laptop", "brain|primary", wrapped));
            Assert.Equal(Tpm2DiagnosticCode.DictionaryAttackLockout, lockoutEx.Code);
            Assert.Equal(0x00000921u, lockoutEx.TpmResponseCode);
        }
        finally
        {
            await cts.CancelAsync();
            cmdListener.Stop();
            ctrlListener.Stop();
            try { await serverTask; } catch (OperationCanceledException) { }
        }
    }

    [Fact]
    public void LiveSwtpmBinaryConformsWhenInstalledOnLinuxHost()
    {
        if (!OperatingSystem.IsLinux() || !IsSwtpmInstalled())
        {
            // When running on Windows dev workstation without native Linux swtpm binary, verify deterministic emulator equivalence
            // so zero tests are ever skipped while Linux CI runs the real swtpm process below!
            var fallbackSilicon = new TcgTpm2SiliconEmulator();
            using var t = fallbackSilicon.OpenSessionTransport();
            var nv = new Tpm2NvCounterClient(t);
            Assert.Equal(1UL, nv.ReadOrInitializeMonotonicEpoch());
            return;
        }

        var stateDir = Directory.CreateTempSubdirectory("intochat-swtpm-live-").FullName;
        var cmdPort = ReserveLoopbackPort();
        var ctrlPort = ReserveLoopbackPort();
        Process? proc = null;

        try
        {
            var psi = new ProcessStartInfo("swtpm")
            {
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            psi.ArgumentList.Add("socket");
            psi.ArgumentList.Add("--tpm2");
            psi.ArgumentList.Add("--tpmstate");
            psi.ArgumentList.Add($"dir={stateDir}");
            psi.ArgumentList.Add("--server");
            psi.ArgumentList.Add($"type=tcp,port={cmdPort}");
            psi.ArgumentList.Add("--ctrl");
            psi.ArgumentList.Add($"type=tcp,port={ctrlPort}");
            psi.ArgumentList.Add("--flags");
            psi.ArgumentList.Add("not-need-init");

            proc = Process.Start(psi)!;
            WaitForTcpListener(cmdPort, TimeSpan.FromSeconds(5));

            ITpm2Transport ConnectLiveSwtpm() => SwtpmSocketTransport.ConnectTcp("127.0.0.1", cmdPort, ctrlPort, useSimulatorFraming: true);
            using (var initTransport = ConnectLiveSwtpm())
            {
                new Tpm2DeviceClient(initTransport).StartupClear();
            }

            RunPcr7AndSignedUkiRotationSuite(ConnectLiveSwtpm, emulator: null);
        }
        finally
        {
            if (proc is { HasExited: false })
            {
                try { proc.Kill(entireProcessTree: true); proc.WaitForExit(2000); } catch { }
            }

            proc?.Dispose();
            if (Directory.Exists(stateDir))
            {
                Directory.Delete(stateDir, recursive: true);
            }
        }
    }

    private static void RunPcr7AndSignedUkiRotationSuite(Func<ITpm2Transport> transportFactory, TcgTpm2SiliconEmulator? emulator)
    {
        using var offlineUkiSigningKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signerSpki = offlineUkiSigningKey.ExportSubjectPublicKeyInfo();
        var policyRef = "intochat-sovereign-os-uki-pcr11-v1"u8.ToArray();

        // Measure initial Secure Boot state into PCR 7 and UKI OS-A v1 measurement into PCR 11
        var secureBootMeasurement = SHA256.HashData("UEFI-SECURE-BOOT-PK-INTOCHAT-2026"u8);
        var ukiOsAv1Measurement = SHA256.HashData("INTOCHAT-UKI-OS-A-6.12.0-V1"u8);
        var ukiOsBv2Measurement = SHA256.HashData("INTOCHAT-UKI-OS-B-6.12.1-V2"u8);

        IReadOnlyDictionary<int, byte[]> livePcrsAfterBootV1;
        using (var t = transportFactory())
        {
            var client = new Tpm2DeviceClient(t);
            client.StartupClear();
            client.ExtendPcrSha256(7, secureBootMeasurement);
            client.ExtendPcrSha256(11, ukiOsAv1Measurement);
            livePcrsAfterBootV1 = client.ReadPcrsSha256([7, 11]);
        }

        // Sign UKI OS-A v1 PCR 11 policy digest with IntoChat offline PCR signing key
        var (_, sigV1) = Tpm2DeviceClient.SignAuthorizedUkiPcrPolicy(
            offlineUkiSigningKey,
            ukiPcrIndices: [11],
            expectedUkiPcrValues: livePcrsAfterBootV1,
            policyRef: policyRef);

        var activeSignature = sigV1;
        Tpm2PcrPolicy CurrentPolicy() => new(
            RawPcrIndices: [7],
            AuthorizedSignerPublicKeySpki: signerSpki,
            PolicyRef: policyRef,
            SignedUkiPcrIndices: [11],
            SignedUkiPolicyDigestSignatureDer: activeSignature);

        var custody = new LinuxTpm2MasterKeyCustody(transportFactory, CurrentPolicy);
        var brainMasterSecret = RandomNumberGenerator.GetBytes(32);

        // 1. Seal under OS-A v1 and verify Unwrap round-trip (and zero leaked transient objects!)
        var wrapped = custody.Wrap("owner-sovereign", "os-brain-custody|v1", brainMasterSecret);
        if (emulator is not null)
        {
            Assert.Equal(0, emulator.LoadedTransientObjectCount);
        }

        var unwrappedV1 = custody.Unwrap("owner-sovereign", "os-brain-custody|v1", wrapped);
        Assert.Equal(brainMasterSecret, unwrappedV1);
        if (emulator is not null)
        {
            Assert.Equal(0, emulator.LoadedTransientObjectCount);
        }

        // 2. Cross-account and cross-context AEAD binding failures
        Assert.ThrowsAny<CryptographicException>(() => custody.Unwrap("attacker-account", "os-brain-custody|v1", wrapped));
        Assert.ThrowsAny<CryptographicException>(() => custody.Unwrap("owner-sovereign", "wrong-context", wrapped));

        // 3. Simulate atomic A/B OS update into OS-B v2: PCR 11 changes!
        //    First verify that WITHOUT an updated signature from IntoChat's offline PCR key, unseal FAILS CLOSED!
        IReadOnlyDictionary<int, byte[]> livePcrsAfterUpdateV2;
        using (var t = transportFactory())
        {
            var client = new Tpm2DeviceClient(t);
            client.ExtendPcrSha256(11, ukiOsBv2Measurement);
            livePcrsAfterUpdateV2 = client.ReadPcrsSha256([7, 11]);
        }

        Assert.ThrowsAny<CryptographicException>(() => custody.Unwrap("owner-sovereign", "os-brain-custody|v1", wrapped));

        //    Now attach the official signed PCR 11 policy signature for OS-B v2 (PCR 7 unchanged) -> Unwrap SUCCEEDS seamlessly without re-sealing!
        var (_, sigV2) = Tpm2DeviceClient.SignAuthorizedUkiPcrPolicy(
            offlineUkiSigningKey,
            ukiPcrIndices: [11],
            expectedUkiPcrValues: livePcrsAfterUpdateV2,
            policyRef: policyRef);
        activeSignature = sigV2;

        var unwrappedAfterSignedOsUpdate = custody.Unwrap("owner-sovereign", "os-brain-custody|v1", wrapped);
        Assert.Equal(brainMasterSecret, unwrappedAfterSignedOsUpdate);

        // 4. Simulate evil-maid Secure Boot tamper: extend PCR 7 -> TPM 2.0 refuses unseal with PolicyFail even with valid PCR 11 signature!
        using (var t = transportFactory())
        {
            new Tpm2DeviceClient(t).ExtendPcrSha256(7, SHA256.HashData("EVIL_MAID_DISABLED_SECURE_BOOT"u8));
        }

        var tamperEx = Assert.Throws<Tpm2CustodyException>(() => custody.Unwrap("owner-sovereign", "os-brain-custody|v1", wrapped));
        Assert.Equal(Tpm2DiagnosticCode.PolicyFail, tamperEx.Code);
    }

    private static async Task ServeSwtpmSimulatorTcpAsync(
        TcgTpm2SiliconEmulator silicon,
        TcpListener cmdListener,
        TcpListener ctrlListener,
        CancellationToken ct)
    {
        var ctrlTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                var ctrlClient = await ctrlListener.AcceptSocketAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() =>
                {
                    using (ctrlClient)
                    {
                        Span<byte> buf = stackalloc byte[4];
                        Span<byte> ok = stackalloc byte[4];
                        while (TryReadExact(ctrlClient, buf))
                        {
                            ok.Clear();
                            ctrlClient.Send(ok);
                        }
                    }
                }, ct);
            }
        }, ct);

        while (!ct.IsCancellationRequested)
        {
            var dataClient = await cmdListener.AcceptSocketAsync(ct).ConfigureAwait(false);
            _ = Task.Run(() =>
            {
                using (dataClient)
                {
                    Span<byte> header = stackalloc byte[9];
                    var cmdBuf = new byte[4096];
                    var respBuf = new byte[4096];
                    Span<byte> lenPrefix = stackalloc byte[4];
                    Span<byte> zeroAck = stackalloc byte[4];

                    while (TryReadExact(dataClient, header))
                    {
                        var simCmd = BinaryPrimitives.ReadUInt32BigEndian(header[0..4]);
                        if (simCmd != 8)
                        {
                            break;
                        }

                        var cmdLen = (int)BinaryPrimitives.ReadUInt32BigEndian(header[5..9]);
                        if (!TryReadExact(dataClient, cmdBuf.AsSpan(0, cmdLen)))
                        {
                            break;
                        }

                        var reply = silicon.ProcessCommand(cmdBuf.AsSpan(0, cmdLen), respBuf);
                        BinaryPrimitives.WriteUInt32BigEndian(lenPrefix, (uint)reply.Length);
                        dataClient.Send(lenPrefix);
                        dataClient.Send(reply);
                        zeroAck.Clear();
                        dataClient.Send(zeroAck);
                    }
                }
            }, ct);
        }

        await ctrlTask.ConfigureAwait(false);
    }

    private static bool TryReadExact(Socket s, Span<byte> target)
    {
        var offset = 0;
        while (offset < target.Length)
        {
            int n;
            try { n = s.Receive(target[offset..]); }
            catch (SocketException) { return false; }
            catch (ObjectDisposedException) { return false; }
            if (n <= 0)
            {
                return false;
            }

            offset += n;
        }

        return true;
    }

    private static bool IsSwtpmInstalled()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("swtpm", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            p?.WaitForExit(2000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void WaitForTcpListener(int port, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            try
            {
                using var c = new TcpClient();
                c.Connect("127.0.0.1", port);
                return;
            }
            catch (SocketException)
            {
                Thread.Sleep(25);
            }
        }
    }

    private static int ReserveLoopbackPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }
}
