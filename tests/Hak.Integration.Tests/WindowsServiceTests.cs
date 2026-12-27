using Hak.Api;
using Hak.Application.Security;

namespace Hak.Integration.Tests;

/// <summary>Phần tính toán khi cài dịch vụ Windows. Cài, khởi động lại, gỡ thật chạy ở workflow installer-test.</summary>
public sealed class WindowsServiceTests
{
    [Fact]
    public void ServiceAccountSid_FollowsTheWindowsRule()
        => Assert.Equal("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", ServiceIdentity.SidOf("TrustedInstaller"));   // số Microsoft công bố

    [Fact]
    public void CommandLine_FixesTheDataFolder_AndSurvivesSpacesAndTrailingSlashes()
    {
        var line = WindowsServiceSetup.CommandLine(@"C:\Users\Kế toán\HAK.exe", @"D:\", null);
        Assert.StartsWith(@"""C:\Users\Kế toán\HAK.exe"" ", line);
        Assert.Contains(@"""--Hak:DataRoot=D:\\"" ", line);   // một dấu \ trước dấu nháy sẽ nuốt mất dấu nháy
        Assert.Contains("--Hak:Environment=Production", line);
        Assert.DoesNotContain("PostgresTools", line);
        Assert.Equal(@"""a\""b""", WindowsServiceSetup.Quote("a\"b"));
        Assert.Equal(@"""C:\x y""", WindowsServiceSetup.Quote(@"C:\x y"));
    }

    [Fact]
    public void UserMayStartAndStop_AddedOnce_BeforeTheExistingRules()
    {
        const string now = "D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)S:(AU;FA;CCDC;;;WD)";
        var next = WindowsServiceSetup.AllowControl(now, "S-1-5-21-1-2-3-1001");
        Assert.StartsWith("D:(A;;CCLCSWRPWPDTLOCRRC;;;S-1-5-21-1-2-3-1001)(A;;CCLCSWRPWPDTLOCRRC;;;SY)S:", next);
        Assert.DoesNotContain("DC", next[..next.IndexOf("S:(", StringComparison.Ordinal)]);   // không được sửa cấu hình dịch vụ
        Assert.Equal(next, WindowsServiceSetup.AllowControl(next, "S-1-5-21-1-2-3-1001"));
        Assert.Throws<FormatException>(() => WindowsServiceSetup.AllowControl("", "S-1-1-0"));
    }

    [Fact]
    public void SettingsOnlyThisWindowsUserCanRead_AreNamed()
        => Assert.Equal(["ConnectionStrings__Hak", "HAK_BACKUP_PASSPHRASE", "Hak__Provider"],
            WindowsServiceSetup.UserOnlySettings(["Path", "Hak__Provider", "Hak__DataRoot", "HAK_BACKUP_PASSPHRASE", "ConnectionStrings__Hak", "Hak__Environment"]));
}
