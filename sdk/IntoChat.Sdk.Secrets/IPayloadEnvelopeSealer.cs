namespace IntoChat.Sdk.Secrets;

public interface IPayloadEnvelopeSealer
{
    byte[] Wrap(string accountId, string context, byte[] secret);
    byte[] Unwrap(string accountId, string context, byte[] wrapped);
}
