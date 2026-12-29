using ActionSdk;

namespace Runtime;

public sealed class GetCredentialAction : IActionHandler
{
    private readonly ICredentialStore _store;

    public GetCredentialAction(ICredentialStore store)
    {
        _store = store;
    }

    public string Name => "GetCredential";

    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Get Credential",
        Description = "Read a username and password from Windows Credential Manager.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "target", Type = "string", Required = true }
        ],
        Outputs =
        [
            new ActionParameterDefinition { Name = "userName", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "password", Type = "secret", Required = true }
        ]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        if (!request.Inputs.TryGetValue("target", out var targetValue) ||
            string.IsNullOrWhiteSpace(targetValue?.ToString()))
        {
            return Task.FromResult(ActionResult.Fail("ARG_MISSING", "target is required."));
        }

        try
        {
            var credential = _store.Get(targetValue.ToString()!);
            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?>
            {
                ["userName"] = credential.UserName,
                ["password"] = credential.Password
            }));
        }
        catch (CredentialStoreException ex)
        {
            return Task.FromResult(ActionResult.Fail(ex.ErrorCode, ex.Message));
        }
    }
}
