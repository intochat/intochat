using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Serialization.Activators;
using Orleans.Serialization.Buffers;
using Orleans.Serialization.Cloning;
using Orleans.Serialization.Codecs;
using Orleans.Serialization.Invocation;
using Orleans.Serialization.Serializers;
using Orleans.Serialization.WireProtocol;

namespace IntoChat.OS.Kernel.AspireServer;

internal static partial class OrleansAotResponses
{
    private static void Add<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult>(IServiceCollection services)
    {
        _ = ResponsePool.Get<TResult>();
        _ = services.AddSingleton<IDeepCopier<TResult>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TResult>());
        _ = services.AddSingleton<IFieldCodec<TResult>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TResult>());
        _ = services.AddSingleton<IDeepCopier<Response<TResult>>, OsResponseCopier<TResult>>();
        _ = services.AddSingleton<IFieldCodec<Response<TResult>>, OsResponseCodec<TResult>>();
        _ = services.AddSingleton<IActivator<Response<TResult>>, OsResponseActivator<TResult>>();
    }

    private static void AddEnum<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TEnum>(IServiceCollection services)
        where TEnum : struct, Enum
    {
        _ = services.AddSingleton<IFieldCodec<TEnum>, OsEnumCodec<TEnum>>();
        _ = services.AddSingleton<ShallowCopier<TEnum>>();
        _ = services.AddSingleton<IDeepCopier<TEnum>>(static sp => sp.GetRequiredService<ShallowCopier<TEnum>>());
        _ = services.AddSingleton<IActivator<TEnum>, OsStructActivator<TEnum>>();
        AddNullableValue<TEnum>(services);
    }

    private static void AddValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue>(IServiceCollection services)
        where TValue : struct
    {
        _ = services.AddSingleton<IFieldCodec<TValue>>(static sp => sp.GetRequiredService<ICodecProvider>().GetCodec<TValue>());
        _ = services.AddSingleton<IDeepCopier<TValue>>(static sp => sp.GetRequiredService<ICodecProvider>().GetDeepCopier<TValue>());
        _ = services.AddSingleton<IActivator<TValue>, OsStructActivator<TValue>>();
    }

    private static void AddNullableValue<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TValue>(IServiceCollection services)
        where TValue : struct
    {
        _ = services.AddSingleton<IFieldCodec<TValue?>>(static sp => new NullableCodec<TValue>(sp.GetRequiredService<IFieldCodec<TValue>>()));
        _ = services.AddSingleton<IDeepCopier<TValue?>>(static sp => new NullableCopier<TValue>(sp.GetRequiredService<IDeepCopier<TValue>>()));
        _ = services.AddSingleton<IActivator<TValue?>, OsStructActivator<TValue?>>();
    }

    internal sealed class OsStructActivator<T> : IActivator<T>
    {
        public T Create() => default!;
    }

    internal sealed class OsEnumCodec<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TEnum> : IFieldCodec<TEnum>
        where TEnum : struct, Enum
    {
        private readonly Type _codecFieldType = typeof(TEnum);

        public void WriteField<TBufferWriter>(
            ref Writer<TBufferWriter> writer,
            uint fieldIdDelta,
            Type? expectedType,
            TEnum value)
            where TBufferWriter : System.Buffers.IBufferWriter<byte>
        {
            if (Unsafe.SizeOf<TEnum>() == 1)
            {
                ByteCodec.WriteField(ref writer, fieldIdDelta, expectedType!, Unsafe.As<TEnum, byte>(ref value), _codecFieldType);
            }
            else
            {
                Int32Codec.WriteField(ref writer, fieldIdDelta, expectedType!, Unsafe.As<TEnum, int>(ref value), _codecFieldType);
            }
        }

        public TEnum ReadValue<TInput>(ref Reader<TInput> reader, Field field)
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

    internal sealed class OsResponseCopier<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult>(ICodecProvider codecProvider) : IDeepCopier<Response<TResult>>
    {
        private IDeepCopier<TResult>? _copier;

        public Response<TResult>? DeepCopy(Response<TResult>? input, CopyContext context)
        {
            if (input is null) { return null!; }
            var result = ResponsePool.Get<TResult>();
            var copier = _copier ??= codecProvider.GetDeepCopier<TResult>();
            result.TypedResult = copier.DeepCopy(input.TypedResult, context);
            return result;
        }
    }

    internal sealed class OsResponseCodec<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult>(ICodecProvider codecProvider)
        : ResponseCodec, IFieldCodec<Response<TResult>>
    {
        private readonly Type _codecFieldType = typeof(Response<TResult>);
        private readonly Type _resultType = typeof(TResult);
        private IFieldCodec<TResult>? _codec;

        private IFieldCodec<TResult> Codec => _codec ??= codecProvider.GetCodec<TResult>();

        public void WriteField<TBufferWriter>(
            ref Writer<TBufferWriter> writer,
            uint fieldIdDelta,
            Type? expectedType,
            Response<TResult>? value)
            where TBufferWriter : System.Buffers.IBufferWriter<byte>
        {
            if (value is null)
            {
                ReferenceCodec.WriteNullReference(ref writer, fieldIdDelta);
                return;
            }

            ReferenceCodec.MarkValueField(writer.Session);
            writer.WriteStartObject(fieldIdDelta, expectedType!, _codecFieldType);
            if (value.TypedResult is not null)
            {
                Codec.WriteField(ref writer, 0, _resultType, value.TypedResult);
            }

            writer.WriteEndObject();
        }

        public Response<TResult> ReadValue<TInput>(ref Reader<TInput> reader, Field field)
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

        public override void WriteRaw<TBufferWriter>(ref Writer<TBufferWriter> writer, object value)
        {
            writer.WriteStartObject(0, null!, _resultType);
            var holder = (Response<TResult>)value;
            if (holder.TypedResult is not null)
            {
                Codec.WriteField(ref writer, 0, _resultType, holder.TypedResult);
            }

            writer.WriteEndObject();
        }

        public override object ReadRaw<TInput>(ref Reader<TInput> reader, scoped ref Field field)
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

    internal sealed class OsResponseActivator<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TResult> : IActivator<Response<TResult>>
    {
        public Response<TResult> Create() => ResponsePool.Get<TResult>();
    }

    private static void PreserveHttpAwaitableTypes()
    {
        PreserveHttpTypes();
        PreserveOrleansAndValueTupleTypes();
        PreserveTupleAndCollectionTypes();
        PreserveImmutableAndPrimitiveTypes();
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Preserves ASP.NET Core awaitable types for Native AOT.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Preserves ASP.NET Core awaitable types for Native AOT.")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Microsoft.Extensions.Primitives.StringValues))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, "Microsoft.AspNetCore.Http.RequestDelegateFactory", "Microsoft.AspNetCore.Http.Extensions")]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Task))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TaskAwaiter))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ValueTask))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ValueTaskAwaiter))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Task<Microsoft.AspNetCore.Http.IResult>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TaskAwaiter<Microsoft.AspNetCore.Http.IResult>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ValueTask<Microsoft.AspNetCore.Http.IResult>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ValueTaskAwaiter<Microsoft.AspNetCore.Http.IResult>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Task<object>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(TaskAwaiter<object>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ValueTask<object>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ValueTaskAwaiter<object>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties, typeof(IntoChat.OS.UI.ScreenAttribute))]
    private static void PreserveHttpTypes() { }

#if INTOCHAT_OS_AZURE_STORAGE
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Orleans.Clustering.AzureStorage.AzureStorageClusteringOptions))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Orleans.Storage.AzureBlobGrainStorage))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Orleans.Reminders.AzureStorage.AzureTableReminderStorageOptions))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Orleans.Journaling.AzureBlobJournalStorageOptions))]
#endif
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Orleans.Storage.MemoryGrainStorage))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Orleans.BroadcastChannel.IBroadcastChannelProvider))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,,,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,,,,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,,,,,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,,,,,,>))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.Interfaces, typeof(ValueTuple<,,,,,,,>))]
    private static void PreserveOrleansAndValueTupleTypes() { }
}
