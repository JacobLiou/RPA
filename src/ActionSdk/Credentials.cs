namespace ActionSdk;

public sealed record CredentialEntry(string UserName, SecretString Password);

public interface ICredentialStore
{
    CredentialEntry Get(string target);
    void Set(string target, string userName, string password);
    void Delete(string target);
}

public sealed class CredentialStoreException : InvalidOperationException
{
    public CredentialStoreException(string errorCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

public static class CredentialReference
{
    private const string Prefix = "credential:";

    public static bool IsReference(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static string GetTarget(string reference)
    {
        if (!IsReference(reference))
        {
            throw new CredentialStoreException(
                "CREDENTIAL_INVALID_REFERENCE",
                "Credential reference must use 'credential:<target>'.");
        }

        var target = reference[Prefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new CredentialStoreException(
                "CREDENTIAL_INVALID_REFERENCE",
                "Credential reference target cannot be empty.");
        }

        return target;
    }

    public static SecretString ResolvePassword(string reference, ICredentialStore? store)
    {
        if (store is null)
        {
            throw new CredentialStoreException(
                "CREDENTIAL_STORE_NOT_CONFIGURED",
                "No credential store is configured for this execution.");
        }

        return store.Get(GetTarget(reference)).Password;
    }
}
