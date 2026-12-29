using ActionSdk;

namespace FlowDesigner;

public sealed class StudioCredentialService
{
    private readonly ICredentialStore _store;

    public StudioCredentialService(ICredentialStore store)
    {
        _store = store;
    }

    public void Save(string target, string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new ArgumentException("Credential target is required.", nameof(target));
        }

        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new ArgumentException("Credential username is required.", nameof(userName));
        }

        if (string.IsNullOrEmpty(password))
        {
            throw new ArgumentException("Credential password is required.", nameof(password));
        }

        _store.Set(target.Trim(), userName, password);
    }

    public CredentialEntry TestRead(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new ArgumentException("Credential target is required.", nameof(target));
        }

        return _store.Get(target.Trim());
    }
}
