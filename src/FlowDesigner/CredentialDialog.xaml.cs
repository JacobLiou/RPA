using System.Windows;

namespace FlowDesigner;

public partial class CredentialDialog : Window
{
    private readonly StudioCredentialService _credentials;

    public CredentialDialog(StudioCredentialService credentials)
    {
        _credentials = credentials;
        InitializeComponent();
    }

    private void SaveCredential_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _credentials.Save(TargetTextBox.Text, UserNameTextBox.Text, CredentialPasswordBox.Password);
            CredentialPasswordBox.Clear();
            CredentialStatusText.Text = "保存成功。密码已从输入框清除，不会回显。";
        }
        catch (Exception ex)
        {
            CredentialStatusText.Text = ex.Message;
        }
    }

    private void TestCredential_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var credential = _credentials.TestRead(TargetTextBox.Text);
            UserNameTextBox.Text = credential.UserName;
            CredentialStatusText.Text = $"测试读取成功。用户名：{credential.UserName}；密码：{credential.Password}";
        }
        catch (Exception ex)
        {
            CredentialStatusText.Text = ex.Message;
        }
    }

    private void CloseDialog_Click(object sender, RoutedEventArgs e) => Close();
}
