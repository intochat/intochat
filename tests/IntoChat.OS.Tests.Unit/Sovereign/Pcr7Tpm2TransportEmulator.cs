using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DigitalBrain.Cryptography;
using IntoChat.OS.Host.Custody.Tpm2;

namespace IntoChat.OS.Tests.Unit.Sovereign;

public sealed class Pcr7Tpm2TransportEmulator
{
    private readonly byte[] _storageRootSeed = RandomNumberGenerator.GetBytes(32);
    private readonly byte[][] _pcrs = Enumerable.Range(0, 24).Select(static _ => new byte[32]).ToArray();
    private readonly Dictionary<uint, (bool IsPrimary, byte[] Secret, byte[] AuthPolicy)> _objects = [];
    private readonly Dictionary<uint, byte[]> _sessions = [];
    private uint _nextHandle = 0x80000001;
    private uint _nextSession = 0x03000001;

    public Pcr7Tpm2TransportEmulator()
    {
        Array.Fill(_pcrs[7], (byte)0x7A);
    }

    public void TamperPcr7() => _pcrs[7][0] ^= 0xFF;

    public ITpm2Transport OpenTransport() => new Handle(this);

    private ReadOnlySpan<byte> Process(ReadOnlySpan<byte> cmd, Span<byte> resp)
    {
        var cc = BinaryPrimitives.ReadUInt32BigEndian(cmd[6..10]);
        return cc switch
        {
            Tpm2DeviceClient.CcCreatePrimary => OnCreatePrimary(cmd[10..], resp),
            Tpm2DeviceClient.CcFlushContext => OnFlush(cmd[10..], resp),
            Tpm2DeviceClient.CcPcrRead => OnPcrRead(cmd[10..], resp),
            Tpm2DeviceClient.CcCreate => OnCreate(cmd[10..], resp),
            Tpm2DeviceClient.CcLoad => OnLoad(cmd[10..], resp),
            Tpm2DeviceClient.CcStartAuthSession => OnStartSession(resp),
            Tpm2DeviceClient.CcPolicyPcr => OnPolicyPcr(cmd[10..], resp),
            Tpm2DeviceClient.CcUnseal => OnUnseal(cmd[10..], resp),
            _ => WriteHeaderOnly(resp, 0x00000143),
        };
    }

    private ReadOnlySpan<byte> OnCreatePrimary(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var c = 4;
        SkipAuth(b, ref c);
        _ = Read2B(b, ref c);
        var pub = Read2B(b, ref c).ToArray();
        var h = _nextHandle++;
        _objects[h] = (true, SHA256.HashData([.. _storageRootSeed, .. pub]), []);
        var p = new List<byte>();
        AddU32(p, h);
        AddU32(p, (uint)(2 + pub.Length));
        Add2B(p, pub);
        AddEmptyAuth(p);
        return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
    }

    private ReadOnlySpan<byte> OnFlush(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var h = BinaryPrimitives.ReadUInt32BigEndian(b[..4]);
        _objects.Remove(h);
        _sessions.Remove(h);
        return WriteHeaderOnly(resp, 0);
    }

    private ReadOnlySpan<byte> OnPcrRead(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var c = 0;
        var sel = ParseSel(b, ref c);
        var rawSel = b[..c].ToArray();
        var p = new List<byte>();
        AddU32(p, 1);
        p.AddRange(rawSel);
        AddU32(p, (uint)sel.Count);
        foreach (var idx in sel)
        {
            Add2B(p, _pcrs[idx]);
        }

        return WriteResp(resp, Tpm2DeviceClient.TagNoSessions, p);
    }

    private ReadOnlySpan<byte> OnCreate(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var c = 0;
        var parent = ReadU32(b, ref c);
        SkipAuth(b, ref c);
        var sens = Read2B(b, ref c);
        var sc = 0;
        _ = Read2B(sens, ref sc);
        var secret = Read2B(sens, ref sc).ToArray();
        var pub = Read2B(b, ref c).ToArray();

        var nonce = RandomNumberGenerator.GetBytes(Aead.NonceSize);
        var tag = new byte[Aead.TagSize];
        var cipher = new byte[secret.Length];
        Aead.Encrypt(_objects[parent].Secret, nonce, secret, cipher, tag, pub);
        byte[] priv = [.. nonce, .. tag, .. cipher];

        var inner = new List<byte>();
        Add2B(inner, priv);
        Add2B(inner, pub);
        var p = new List<byte>();
        AddU32(p, (uint)inner.Count);
        p.AddRange(inner);
        AddEmptyAuth(p);
        return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
    }

    private ReadOnlySpan<byte> OnLoad(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var c = 0;
        var parent = ReadU32(b, ref c);
        SkipAuth(b, ref c);
        var priv = Read2B(b, ref c);
        var pub = Read2B(b, ref c).ToArray();
        var plain = new byte[priv.Length - Aead.NonceSize - Aead.TagSize];
        Aead.Decrypt(
            _objects[parent].Secret,
            priv[..Aead.NonceSize],
            priv[(Aead.NonceSize + Aead.TagSize)..],
            priv.Slice(Aead.NonceSize, Aead.TagSize),
            plain,
            pub);

        var pc = 8;
        var policy = Read2B(pub, ref pc).ToArray();
        var h = _nextHandle++;
        _objects[h] = (false, plain, policy);

        byte[] name = [0x00, 0x0B, .. SHA256.HashData(pub)];
        var inner = new List<byte>();
        Add2B(inner, name);
        var p = new List<byte>();
        AddU32(p, h);
        AddU32(p, (uint)inner.Count);
        p.AddRange(inner);
        AddEmptyAuth(p);
        return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
    }

    private ReadOnlySpan<byte> OnStartSession(Span<byte> resp)
    {
        var sh = _nextSession++;
        _sessions[sh] = new byte[32];
        var p = new List<byte>();
        AddU32(p, sh);
        Add2B(p, new byte[32]);
        return WriteResp(resp, Tpm2DeviceClient.TagNoSessions, p);
    }

    private ReadOnlySpan<byte> OnPolicyPcr(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var c = 0;
        var sh = ReadU32(b, ref c);
        var expected = Read2B(b, ref c);
        var selStart = c;
        var indices = ParseSel(b, ref c);
        var rawSel = b[selStart..c];

        var concat = indices.OrderBy(static x => x).SelectMany(i => _pcrs[i]).ToArray();
        var hash = SHA256.HashData(concat);
        if (!expected.IsEmpty && !CryptographicOperations.FixedTimeEquals(expected, hash))
        {
            return WriteHeaderOnly(resp, 0x00000084);
        }

        var step = new byte[32 + 4 + rawSel.Length + 32];
        _sessions[sh].CopyTo(step.AsSpan(0, 32));
        BinaryPrimitives.WriteUInt32BigEndian(step.AsSpan(32, 4), Tpm2DeviceClient.CcPolicyPcr);
        rawSel.CopyTo(step.AsSpan(36, rawSel.Length));
        hash.CopyTo(step.AsSpan(36 + rawSel.Length, 32));
        _sessions[sh] = SHA256.HashData(step);
        return WriteHeaderOnly(resp, 0);
    }

    private ReadOnlySpan<byte> OnUnseal(ReadOnlySpan<byte> b, Span<byte> resp)
    {
        var c = 0;
        var h = ReadU32(b, ref c);
        _ = ReadU32(b, ref c); // authSize
        var sh = ReadU32(b, ref c);
        var item = _objects[h];
        if (!CryptographicOperations.FixedTimeEquals(_sessions[sh], item.AuthPolicy))
        {
            return WriteHeaderOnly(resp, 0x0000099D);
        }

        var inner = new List<byte>();
        Add2B(inner, item.Secret);
        var p = new List<byte>();
        AddU32(p, (uint)inner.Count);
        p.AddRange(inner);
        AddEmptyAuth(p);
        return WriteResp(resp, Tpm2DeviceClient.TagSessions, p);
    }

    private static List<int> ParseSel(ReadOnlySpan<byte> b, ref int c)
    {
        var cnt = ReadU32(b, ref c);
        var list = new List<int>();
        for (var s = 0; s < cnt; s++)
        {
            c += 2;
            var sz = b[c++];
            for (var bi = 0; bi < sz; bi++)
            {
                for (var bit = 0; bit < 8; bit++)
                {
                    if ((b[c + bi] & (1 << bit)) != 0)
                    {
                        list.Add(bi * 8 + bit);
                    }
                }
            }

            c += sz;
        }

        return list;
    }

    private static void SkipAuth(ReadOnlySpan<byte> b, ref int c)
    {
        var sz = (int)ReadU32(b, ref c);
        c += sz;
    }

    private static uint ReadU32(ReadOnlySpan<byte> b, ref int c)
    {
        var v = BinaryPrimitives.ReadUInt32BigEndian(b.Slice(c, 4));
        c += 4;
        return v;
    }

    private static ReadOnlySpan<byte> Read2B(ReadOnlySpan<byte> b, ref int c)
    {
        var len = BinaryPrimitives.ReadUInt16BigEndian(b.Slice(c, 2));
        c += 2;
        var s = b.Slice(c, len);
        c += len;
        return s;
    }

    private static void AddU32(List<byte> p, uint v)
    {
        Span<byte> s = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(s, v);
        p.AddRange(s);
    }

    private static void Add2B(List<byte> p, ReadOnlySpan<byte> s)
    {
        Span<byte> l = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(l, (ushort)s.Length);
        p.AddRange(l);
        p.AddRange(s);
    }

    private static void AddEmptyAuth(List<byte> p) => p.AddRange([0, 0, 1, 0, 0]);

    private static ReadOnlySpan<byte> WriteHeaderOnly(Span<byte> resp, uint rc)
    {
        BinaryPrimitives.WriteUInt16BigEndian(resp[0..2], Tpm2DeviceClient.TagNoSessions);
        BinaryPrimitives.WriteUInt32BigEndian(resp[2..6], 10u);
        BinaryPrimitives.WriteUInt32BigEndian(resp[6..10], rc);
        return resp[..10];
    }

    private static ReadOnlySpan<byte> WriteResp(Span<byte> resp, ushort tag, List<byte> p)
    {
        var total = 10 + p.Count;
        BinaryPrimitives.WriteUInt16BigEndian(resp[0..2], tag);
        BinaryPrimitives.WriteUInt32BigEndian(resp[2..6], (uint)total);
        BinaryPrimitives.WriteUInt32BigEndian(resp[6..10], 0u);
        CollectionsMarshal.AsSpan(p).CopyTo(resp[10..]);
        return resp[..total];
    }

    private sealed class Handle(Pcr7Tpm2TransportEmulator owner) : ITpm2Transport
    {
        public ReadOnlySpan<byte> Transmit(ReadOnlySpan<byte> cmd, Span<byte> resp) => owner.Process(cmd, resp);
        public void Dispose() { }
    }
}
