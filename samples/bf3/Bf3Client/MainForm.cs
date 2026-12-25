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

    private readonly Label _count = new()
    {
        Name = "lblCount",
        Text = "0",
        Left = 120,
        Top = 180,
        Width = 80,
        AutoSize = true
    };

    private readonly ListBox _history = new()
    {
        Name = "lstHistory",
        Left = 24,
        Top = 208,
        Width = 350,
        Height = 90
    };

    private int _savedCount;

    public MainForm()
    {
        Text = "BF-3 Entry Client";
        Width = 420;
        Height = 360;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        Controls.Add(new Label { Text = "Name", Left = 24, Top = 28, AutoSize = true });
        Controls.Add(new Label { Text = "Amount", Left = 24, Top = 68, AutoSize = true });
        Controls.Add(new Label { Text = "Saved", Left = 24, Top = 180, AutoSize = true });
        Controls.Add(_name);
        Controls.Add(_amount);
        Controls.Add(_submit);
        Controls.Add(_result);
        Controls.Add(_count);
        Controls.Add(_history);

        _submit.Click += (_, _) =>
        {
            var name = _name.Text.Trim();
            var amount = _amount.Text.Trim();
            _result.Text = $"Saved: {name} {amount}";
            _savedCount++;
            _count.Text = _savedCount.ToString();
            _history.Items.Add($"{name} {amount}");
        };
    }
}
