using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;
using Orleans.Serialization.Serializers;
using Orleans.Serialization.WireProtocol;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal sealed class ClosedStructActivator<T> : IActivator<T>
{
    public T Create() => default!;
}

internal sealed class ClosedEnumCodec<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TEnum> : IFieldCodec<TEnum>
    where TEnum : struct, Enum
{
    private readonly Type _codecFieldType = typeof(TEnum);

    public void WriteField<TBufferWriter>(
        ref global::Orleans.Serialization.Buffers.Writer<TBufferWriter> writer,
        uint fieldIdDelta,
        Type? expectedType,
        TEnum value)
        where TBufferWriter : IBufferWriter<byte>
    {
        if (Unsafe.SizeOf<TEnum>() == 1)
        {
            ByteCodec.WriteField(ref writer, fieldIdDelta, expectedType, Unsafe.As<TEnum, byte>(ref value), _codecFieldType);
        }
        else
        {
            Int32Codec.WriteField(ref writer, fieldIdDelta, expectedType, Unsafe.As<TEnum, int>(ref value), _codecFieldType);
        }
    }

    public TEnum ReadValue<TInput>(
        ref global::Orleans.Serialization.Buffers.Reader<TInput> reader,
        Field field)
    {
        if (Unsafe.SizeOf<TEnum>() == 1)
        {
            var byteVal = ByteCodec.ReadValue(ref reader, field);
            return Unsafe.As<byte, TEnum>(ref byteVal);
        }

        var intVal = Int32Codec.ReadValue(ref reader, field);
        return Unsafe.As<int, TEnum>(ref intVal);
    }
}

[RegisterCopier]
internal sealed class ClosedSurrogateCopier<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TField,
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TSurrogate,
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TConverter> : IDeepCopier<TField>
    where TSurrogate : struct
    where TConverter : IConverter<TField, TSurrogate>
{
    private readonly IDeepCopier<TSurrogate> _surrogateCopier;
    private readonly TConverter _converter;

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ClosedSurrogateCopier<,,>))]
    public ClosedSurrogateCopier(IDeepCopier<TSurrogate> surrogateCopier, TConverter converter)
    {
        _surrogateCopier = surrogateCopier;
        _converter = converter;
    }

    public TField DeepCopy(TField? input, CopyContext context)
    {
        if (!typeof(TField).IsValueType)
        {
            if (input is null)
            {
                return default!;
            }

            if (context.TryGetCopy<object>(input, out var existing) && existing is TField typed)
            {
                return typed;
            }
        }

        var surrogate = _converter.ConvertToSurrogate(in input!);
        var copySurrogate = _surrogateCopier.DeepCopy(surrogate, context);
        var result = _converter.ConvertFromSurrogate(in copySurrogate);
        if (!typeof(TField).IsValueType && input is not null && result is not null)
        {
            context.RecordCopy(input, result);
        }

        return result;
    }
}
