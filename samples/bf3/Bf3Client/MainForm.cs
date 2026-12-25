namespace Bf3Client;

internal sealed class MainForm : Form
{
    private readonly TextBox _name = new()
    {
        Name = "txtName",
        Left = 120,
        Top = 24,
        Width = 220
    };

    private readonly TextBox _amount = new()
    {
        Name = "txtAmount",
        Left = 120,
        Top = 64,
        Width = 220
    };

    private readonly Button _submit = new()
    {
        Name = "btnSubmit",
        Text = "Submit",
        Left = 120,
        Top = 108,
        Width = 100
    };

    private readonly Label _result = new()
    {
        Name = "lblResult",
        Text = "Ready",
        Left = 120,
        Top = 152,
        Width = 260,
        AutoSize = true
    };

    public MainForm()
    {
        Text = "BF-3 Entry Client";
        Width = 420;
        Height = 240;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        Controls.Add(new Label { Text = "Name", Left = 24, Top = 28, AutoSize = true });
        Controls.Add(new Label { Text = "Amount", Left = 24, Top = 68, AutoSize = true });
        Controls.Add(_name);
        Controls.Add(_amount);
        Controls.Add(_submit);
        Controls.Add(_result);

        _submit.Click += (_, _) =>
        {
            _result.Text = $"Saved: {_name.Text.Trim()} {_amount.Text.Trim()}";
        };
    }
}
