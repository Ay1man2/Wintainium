using Wintainium.Core.SelfInstall;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.SelfInstall;

/// <summary>X-44: which of Wintainium's own shortcuts an update puts right, and which it leaves alone.</summary>
public sealed class ShortcutRefreshTests
{
    private const string Id = "Ay1man2.Wintainium";
    private const string Exe = @"C:\Users\me\AppData\Local\Programs\Wintainium\Wintainium.exe";
    private const string InstalledScript = @"C:\Users\me\AppData\Local\Programs\Wintainium\Wintainium.ps1";
    private const string PowerShell = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";

    private static ShortcutState Good => new(Exe, "", Exe, Id);

    private static string Runs(string script, string rest = " gui") =>
        $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"{rest}";

    private static ShortcutFix? Plan(ShortcutState now, params string[] gone) =>
        ShortcutRefresh.Plan(now, Exe, Id, f => gone.Contains(f, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void A_good_shortcut_is_left_alone()
    {
        Assert.Null(Plan(Good));
        Assert.Null(Plan(Good with { Target = Exe.ToUpperInvariant() }));
        Assert.Null(Plan(Good with { IconFile = "" }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Some.Other.Id")]
    public void A_missing_or_wrong_taskbar_id_is_the_only_thing_changed(string id) =>
        Assert.Equal(new ShortcutFix(false, false, true), Plan(Good with { AppId = id }));

    [Fact]
    public void Options_added_to_a_shortcut_to_the_installed_copy_stay() =>
        Assert.Equal(new ShortcutFix(false, false, true), Plan(Good with { AppId = "", Arguments = "--setup" }));

    [Fact]
    public void A_missing_icon_is_replaced_and_a_picked_one_stays()
    {
        const string icon = @"C:\Users\me\AppData\Local\Programs\Wintainium\assets\icon.ico";
        Assert.Equal(new ShortcutFix(false, true, false), Plan(Good with { IconFile = icon }, icon));
        Assert.Null(Plan(Good with { IconFile = icon }));
    }

    [Fact]
    public void A_shortcut_to_a_deleted_copy_opens_the_installed_one()
    {
        const string old = @"C:\Temp\test\Wintainium.exe";
        Assert.Equal(new ShortcutFix(true, true, false), Plan(new(old, "", old, Id), old));
    }

    [Fact]
    public void A_shortcut_to_another_copy_that_exists_is_left_alone()
    {
        const string portable = @"D:\Tools\Wintainium\Wintainium.exe";
        Assert.Null(Plan(new(portable, "", portable, "")));
    }

    [Fact]
    public void A_deleted_copy_started_with_options_is_left_alone()
    {
        const string old = @"C:\Temp\test\Wintainium.exe";
        Assert.Null(Plan(new(old, @"--data C:\Lists\other", old, Id), old));
        const string script = @"C:\Old\Wintainium.ps1";
        Assert.Null(Plan(new(PowerShell, Runs(script, " gui -Config \"C:\\Lists\\other.json\""), "", ""), script));
    }

    [Fact]
    public void An_old_PowerShell_shortcut_is_replaced_when_its_script_is_gone_or_the_stub()
    {
        const string script = @"C:\Old\Wintainium.ps1";
        Assert.Equal(new ShortcutFix(true, false, true), Plan(new(PowerShell, Runs(script), "", ""), script));
        Assert.Equal(new ShortcutFix(true, false, true), Plan(new(PowerShell, Runs(InstalledScript), "", "")));
        Assert.Null(Plan(new(PowerShell, Runs(script), "", "")));
    }

    [Fact]
    public void The_stand_in_icon_of_an_old_PowerShell_shortcut_is_replaced()
    {
        const string standIn = @"C:\Windows\System32\shell32.dll";
        Assert.Equal(new ShortcutFix(true, true, true), Plan(new(PowerShell, Runs(InstalledScript), standIn, "")));
        Assert.Null(Plan(Good with { IconFile = standIn }));
        Assert.Equal(new ShortcutFix(true, false, true), Plan(new(PowerShell, Runs(InstalledScript), @"C:\Pictures\mine.ico", "")));
    }

    [Fact]
    public void A_shortcut_to_something_else_is_left_alone()
    {
        const string other = @"C:\Games\Other.exe";
        Assert.Null(Plan(new(other, "", other, ""), other));
        Assert.Null(Plan(new("", "", "", "")));
        const string script = @"C:\Old\Other.ps1";
        Assert.Null(Plan(new(PowerShell, Runs(script), "", ""), script));
        Assert.Null(Plan(new(PowerShell, "", "", "")));
    }

    [Theory]
    [InlineData(@"\\server\share\Wintainium.exe")]
    [InlineData("Wintainium.exe")]
    [InlineData("")]
    public void Only_a_file_on_this_PC_can_be_called_gone(string file) => Assert.False(ShortcutRefresh.IsGone(file));

    [WindowsFact]
    public void A_missing_file_is_gone_only_when_its_drive_is_there()
    {
        using var dir = new TempDir();
        Assert.False(ShortcutRefresh.IsGone(dir.Write("here.exe", "x")));
        Assert.True(ShortcutRefresh.IsGone(dir.File("deleted.exe")));
        char free = Enumerable.Range('D', 'Z' - 'D' + 1).Select(c => (char)c).Last(c => DriveInfo.GetDrives().All(d => char.ToUpperInvariant(d.Name[0]) != c));
        Assert.False(ShortcutRefresh.IsGone(free + @":\Wintainium.exe"));
    }

    [Theory]
    [InlineData("Wintainium.lnk", true)]
    [InlineData("wintainium (2).lnk", true)]
    [InlineData("Wintainium Helper.lnk", false)]
    [InlineData("Firefox.lnk", false)]
    public void Pins_are_found_by_name(string name, bool ours) => Assert.Equal(ours, ShortcutRefresh.IsPinName(name));
}
