using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;
using Orleans.Serialization.Invocation;
using Orleans.Serialization.Serializers;
using Orleans.Serialization.WireProtocol;

namespace DigitalBrain.Runtime.Orleans.Hosting;

[RegisterCopier]
internal sealed class ClosedResponseCopier<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult> : IDeepCopier<Response<TResult>>
{
    private readonly ICodecProvider _codecProvider;
    private IDeepCopier<TResult>? _copier;

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ClosedResponseCopier<>))]
    public ClosedResponseCopier(ICodecProvider codecProvider)
        => _codecProvider = codecProvider;

    public Response<TResult> DeepCopy(Response<TResult>? input, CopyContext context)
    {
        if (input is null)
        {
            return null!;
        }

        var result = ResponsePool.Get<TResult>();
        var copier = _copier ??= _codecProvider.GetDeepCopier<TResult>();
        result.TypedResult = copier.DeepCopy(input.TypedResult, context)!;
        return result;
    }
}

[RegisterSerializer]
internal sealed class ClosedResponseCodec<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult> : ResponseCodec, IFieldCodec<Response<TResult>>
{
    private readonly ICodecProvider _codecProvider;
    private readonly Type _codecFieldType = typeof(Response<TResult>);
    private readonly Type _resultType = typeof(TResult);
    private IFieldCodec<TResult>? _codec;

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ClosedResponseCodec<>))]
    public ClosedResponseCodec(ICodecProvider codecProvider)
        => _codecProvider = codecProvider;

    private IFieldCodec<TResult> Codec => _codec ??= _codecProvider.GetCodec<TResult>();

    public void WriteField<TBufferWriter>(
        ref global::Orleans.Serialization.Buffers.Writer<TBufferWriter> writer,
        uint fieldIdDelta,
        Type? expectedType,
        Response<TResult>? value)
        where TBufferWriter : IBufferWriter<byte>
    {
        if (value is null)
        {
            ReferenceCodec.WriteNullReference(ref writer, fieldIdDelta);
            return;
        }

        ReferenceCodec.MarkValueField(writer.Session);
        writer.WriteStartObject(fieldIdDelta, expectedType, _codecFieldType);
        if (value.TypedResult is not null)
        {
            Codec.WriteField(ref writer, 0, _resultType, value.TypedResult);
        }

        writer.WriteEndObject();
    }

    public Response<TResult> ReadValue<TInput>(
        ref global::Orleans.Serialization.Buffers.Reader<TInput> reader,
        Field field)
    {
        if (field.IsReference)
        {
            return ReferenceCodec.ReadReference<Response<TResult>, TInput>(ref reader, field)!;
        }

        field.EnsureWireTypeTagDelimited();
        ReferenceCodec.MarkValueField(reader.Session);
        var result = ResponsePool.Get<TResult>();
        reader.ReadFieldHeader(ref field);
        if (!field.IsEndBaseOrEndObject)
        {
            result.TypedResult = Codec.ReadValue(ref reader, field);
            reader.ReadFieldHeader(ref field);
        }

        return result;
    }

    public override void WriteRaw<TBufferWriter>(
        ref global::Orleans.Serialization.Buffers.Writer<TBufferWriter> writer,
        object value)
    {
        writer.WriteStartObject(0, null!, _resultType);
        var holder = (Response<TResult>)value;
        if (holder.TypedResult is not null)
        {
            Codec.WriteField(ref writer, 0, _resultType, holder.TypedResult);
        }

        writer.WriteEndObject();
    }

    public override object ReadRaw<TInput>(
        ref global::Orleans.Serialization.Buffers.Reader<TInput> reader,
        scoped ref Field field)
    {
        field.EnsureWireTypeTagDelimited();
        var result = ResponsePool.Get<TResult>();
        reader.ReadFieldHeader(ref field);
        if (!field.IsEndBaseOrEndObject)
        {
            result.TypedResult = Codec.ReadValue(ref reader, field);
            reader.ReadFieldHeader(ref field);
        }

        return result;
    }
}

[RegisterActivator]
internal sealed class ClosedResponseActivator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult> : IActivator<Response<TResult>>
{
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ClosedResponseActivator<>))]
    public ClosedResponseActivator()
    {
    }

    public Response<TResult> Create() => ResponsePool.Get<TResult>();
}
