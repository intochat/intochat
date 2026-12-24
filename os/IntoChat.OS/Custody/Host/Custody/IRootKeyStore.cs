namespace IntoChat.Host.Custody;

public interface IRootKeyStore
{
    byte[] GetOrCreateRootKey();
}
