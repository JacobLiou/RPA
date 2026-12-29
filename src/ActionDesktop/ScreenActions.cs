using ActionSdk;
using FlaUI.Core.Capturing;

namespace ActionDesktop;

[RpaAction("ScreenCapture")]
public sealed class ScreenCaptureAction : IActionHandler
{
    public string Name => "ScreenCapture";

    public ActionMetadata Metadata => new()
    {
        Name = Name,
        DisplayName = "Capture Full Screen",
        Description = "Capture the full Windows virtual screen, including all monitors.",
        Inputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = false }
        ],
        Outputs =
        [
            new ActionParameterDefinition { Name = "path", Type = "string", Required = true },
            new ActionParameterDefinition { Name = "width", Type = "int", Required = true },
            new ActionParameterDefinition { Name = "height", Type = "int", Required = true }
        ]
    };

    public Task<ActionResult> ExecuteAsync(ActionRequest request, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        var path = SecretValue.RevealOrString(request.Inputs.GetValueOrDefault("path"));
        if (string.IsNullOrWhiteSpace(path))
        {
            path = Path.Combine(Path.GetTempPath(), "rpa-screen-captures", $"{request.StepId}-{Guid.NewGuid():N}.png");
        }

        path = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        try
        {
            using var capture = Capture.Screen();
            capture.ToFile(path);
            return Task.FromResult(ActionResult.Ok(new Dictionary<string, object?>
            {
                ["path"] = path,
                ["width"] = capture.Bitmap.Width,
                ["height"] = capture.Bitmap.Height
            }));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionResult.Fail("SCREEN_CAPTURE_FAILED", ex.Message));
        }
    }
}
