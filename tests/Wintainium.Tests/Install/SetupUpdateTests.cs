using System.ComponentModel;
using System.Net;
using System.Text.Json.Nodes;
using Wintainium.Core;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;
using Wintainium.Core.SelfInstall;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>X-58: updates that open the app's own setup wait for it.</summary>
[Collection("own update")] // both use this process's environment
public sealed class SetupUpdateTests : IDisposable
{
    private const string Dl = "https://github.com/o/r/releases/download/v2/";

    private readonly InstallRig rig = new(new FakeHttp()
        .On(Dl + "Kite-setup.exe", _ => File([1])).On(Dl + "Owl-setup.exe", _ => File([2])).On(Dl + "Page-setup.exe", _ => File([3])).On(Dl + "Own-setup.exe", _ => File([4])));

    public void Dispose() => rig.Dispose();

    private static HttpResponseMessage File(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

    private static string Exe(string name) => $"/apps/{name}.exe";

    private AppRow Row(string name, string method = "installer", string more = "", string latest = "2")
    {
        var e = new AppEntry((JsonObject)JsonNode.Parse($$"""{ "name": "{{name}}", "exe": "{{Exe(name)}}", "update": ["{{method}}"]{{more}} }""")!);
        if (!rig.Probe.Programs.ContainsKey(Exe(name)))
        {
            rig.Probe.Set(Exe(name), "1.0");
        }

        return new AppRow
        {
            Entry = e, Status = Statuses.Update, Installed = "1.0", Latest = "v2", LatestTag = "v2", Released = "", Methods = e.Update, Page = "https://gh/" + name, Exe = Exe(name),
            InstalledCell = new VersionCell("1.0", false, ""), LatestCell = new VersionCell(latest, false, ""),
            Assets = [new ReleaseAsset($"{name}-setup.exe", Dl + $"{name}-setup.exe")],
        };
    }

    [Fact(DisplayName = "X-58: the update counts once the setup replaced the program")]
    public async Task Waits_until_the_program_changed()
    {
        rig.Shell.OnSetup = () => rig.Probe.Set(Exe("Kite"), "2.0", 2);
        await new Updater(rig.Ctx, null).UpdateNowAsync(Row("Kite"));
        SetupQuestion q = Assert.Single(rig.Prompts.SetupsWaitedFor);
        Assert.Equal(("Kite", "1.0", "2", ""), (q.App, q.From, q.To, q.Step));
        Assert.Equal("Kite-setup.exe", Path.GetFileName(Assert.Single(rig.Shell.Setups)));
        Assert.Contains("  Kite is updated.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(rig.Prompts.Asked);
        Assert.Equal("working, no cancel", rig.Progress.Seen[^1]);
    }

    [Fact(DisplayName = "X-58: a cancelled setup is not an update")]
    public async Task A_cancelled_setup_changes_nothing()
    {
        AppRow row = Row("Kite");
        Assert.Equal(UpdateResult.NotDone, await new Updater(rig.Ctx, null).InvokeMethodAsync(row, "installer", yes: false));
        Assert.Contains("Kite wasn't updated yet. If you finish its setup later, click Refresh.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-58: the setup can be opened again, without another download")]
    public async Task Opens_the_setup_again()
    {
        rig.Prompts.Setup = q =>
        {
            if (rig.Prompts.SetupsWaitedFor.Count == 1)
            {
                Assert.False(q.Changed() || q.Changed());
                return SetupAnswer.OpenAgain;
            }

            rig.Probe.Set(Exe("Kite"), "2.0", 2);
            return !q.Changed() && q.Changed() ? SetupAnswer.Updated : SetupAnswer.NotUpdated;
        };
        Assert.Equal(UpdateResult.Done, await new Updater(rig.Ctx, null).InvokeMethodAsync(Row("Kite"), "installer", yes: false));
        Assert.Equal(2, rig.Shell.Setups.Count);
        Assert.Single(rig.Http.Requests);
    }

    [Fact(DisplayName = "X-58: No to Windows' question starts nothing to wait for")]
    public async Task Windows_question_answered_with_no()
    {
        rig.Shell.StartFails = new Win32Exception(1223);
        Assert.Equal(UpdateResult.NotDone, await new Updater(rig.Ctx, null).InvokeMethodAsync(Row("Kite"), "installer", yes: false));
        Assert.Empty(rig.Prompts.SetupsWaitedFor);
    }

    [Fact(DisplayName = "X-58: Update all leaves the setups for last and says which one it is")]
    public async Task Update_all_runs_setups_last()
    {
        rig.Shell.OnSetup = () =>
        {
            if (rig.Shell.Setups.Count == 2)
            {
                Assert.Single(rig.Shell.Opened); // Page went first
                rig.Probe.Set(Exe("Owl"), "2.0", 2);
            }
        };
        rig.Prompts.Ticks.Enqueue([0, 1, 2]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([Row("Kite"), Row("Page", "page"), Row("Owl")]);
        Assert.Equal(["Setup 1 of 2, next is Owl", "Setup 2 of 2, the last one"], rig.Prompts.SetupsWaitedFor.Select(q => q.Step));
        Assert.Contains("Finished: Page, Owl", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Not updated (see above): Kite", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-58: Wintainium's own setup comes after all others in Update all")]
    public async Task Own_setup_runs_last()
    {
        rig.Shell.OnSetup = () => Assert.Empty(rig.Shell.Started);
        rig.Shell.OnStart = () => Assert.False(OwnUpdate.TakeAgreed(Environment.ProcessPath)); // so the new exe asks, and the results stay readable
        rig.Prompts.Ticks.Enqueue([0, 1, 2, 3]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([Row("Own", more: $", \"repo\": \"{AppInfo.Repo}\""), Row("Kite"), Row("Page", "page"), Row("Owl")]);
        Assert.Equal(["Kite", "Owl"], rig.Prompts.SetupsWaitedFor.Select(q => q.App));
        Assert.Single(rig.Prompts.Asked); // the tick list
        Assert.Equal("Own-setup.exe", Path.GetFileName(Assert.Single(rig.Shell.Started)));
    }

    [Fact(DisplayName = "X-58: the box names the version without the note about an earlier check")]
    public async Task No_cached_note_in_the_box()
    {
        AppRow row = Row("Kite", latest: "2" + VersionText.CachedMark);
        await new Updater(rig.Ctx, null).InvokeMethodAsync(row, "installer", yes: false);
        Assert.Equal("2", Assert.Single(rig.Prompts.SetupsWaitedFor).To);
    }

    [Fact(DisplayName = "X-60: UPDATE on Wintainium's own row asks nothing, and the new exe knows it")]
    public async Task Own_setup_is_not_waited_for()
    {
        bool agreed = false;
        rig.Shell.OnStart = () => agreed = OwnUpdate.TakeAgreed(Environment.ProcessPath);
        AppRow row = Row("Kite", more: $", \"repo\": \"{AppInfo.Repo}\"");
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.True(agreed);
        Assert.Empty(rig.Prompts.Asked);
        Assert.Single(rig.Shell.Started);
        Assert.Empty(rig.Prompts.SetupsWaitedFor);
    }

    [Fact(DisplayName = "X-60: No to Windows' question about the new Wintainium.exe is not an update")]
    public async Task Own_setup_refused()
    {
        rig.Shell.StartFails = new Win32Exception(1223);
        AppRow row = Row("Kite", more: $", \"repo\": \"{AppInfo.Repo}\"");
        Assert.Equal(UpdateResult.NotDone, await new Updater(rig.Ctx, null).InvokeMethodAsync(row, "installer", yes: false));
        Assert.False(OwnUpdate.TakeAgreed(Environment.ProcessPath));
    }

    [Fact(DisplayName = "X-58: a program still being copied, or gone, doesn't count yet")]
    public void Watch_waits_for_the_copy_to_settle()
    {
        AppRow row = Row("Kite");
        var watch = new SetupWatch(row.Entry, rig.Ctx);
        Assert.False(watch.Changed());
        rig.Probe.Programs.Remove(Exe("Kite"));
        Assert.False(watch.Changed());
        Assert.False(watch.Changed());
        rig.Probe.Set(Exe("Kite"), "", 2);
        Assert.False(watch.Changed());
        rig.Probe.Set(Exe("Kite"), "2.0", 2);
        Assert.False(watch.Changed());
        Assert.True(watch.Changed());
    }

    [Fact(DisplayName = "X-58: an app that isn't on this PC yet arrives with its setup")]
    public void Watch_notices_a_new_program()
    {
        AppRow row = Row("Kite");
        rig.Probe.Programs.Clear();
        var watch = new SetupWatch(row.Entry, rig.Ctx);
        rig.Probe.Set(Exe("Kite"), "2.0", 2);
        Assert.False(watch.Changed());
        Assert.True(watch.Changed());
    }

    [Fact(DisplayName = "X-58: an app followed by release gets the new one recorded")]
    public async Task Installed_tag_is_saved()
    {
        rig.Dir.Write("apps.json", $$"""[ { "name": "Kite", "exe": "{{Exe("Kite")}}", "installedTag": "v1", "update": ["installer"] } ]""");
        AppList list = AppList.Load(rig.Dir.File("apps.json"), rig.Log);
        rig.Shell.OnSetup = () => rig.Probe.Set(Exe("Kite"), "2.0", 2);
        await new Updater(rig.Ctx, list).InvokeMethodAsync(Row("Kite", more: ", \"installedTag\": \"v1\""), "installer", yes: false);
        Assert.Equal("v2", AppList.Load(rig.Dir.File("apps.json"), rig.Log).Find("Kite")!.InstalledTag);
    }

    [Fact(DisplayName = "X-58: the texts of the box")]
    public void Texts()
    {
        var q = new SetupQuestion("Kite", "1.0", "2.0", Task.CompletedTask, () => false);
        Assert.Equal("Its setup is open in its own window. Click through it to update Kite from 1.0 to 2.0. When it closes, your list updates by itself.", q.Waiting);
        Assert.EndsWith("When it closes, Wintainium goes on by itself.", (q with { Step = "Setup 1 of 2" }).Waiting, StringComparison.Ordinal);
        Assert.StartsWith("Its setup closed, but Kite is still 1.0. If you cancelled it", q.NotUpdated, StringComparison.Ordinal);
        Assert.Equal("Kite is still 1.0. Finish its setup first.", q.NotDone);
        SetupQuestion missing = q with { From = "" };
        Assert.Contains("Click through it to install Kite 2.0.", missing.Waiting, StringComparison.Ordinal);
        Assert.Equal("Kite isn't installed yet. Finish its setup first.", missing.NotDone);
    }
}
