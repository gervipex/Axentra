using System.Runtime.InteropServices;
using Axentra.Core;
using Xunit;

namespace Axentra.Tests;

public class KeyTests : TempFolder
{
    private const int F5 = 0x74, F6 = 0x75, F4 = 0x73, Win = 0x5B, Esc = 0x1B, Insert = 0x2D;

    private static KeyOutcome Press(KeyRouter router, int key, bool modifier = false, bool ctrlAlt = false) => router.Handle(key, true, modifier, ctrlAlt).Outcome;
    private static KeyOutcome Release(KeyRouter router, int key) => router.Handle(key, false, false, false).Outcome;

    [Fact]
    public void Function_keys_do_their_action_and_repeat_only_when_it_makes_sense()
    {
        var router = new KeyRouter { Keys = new() { Enabled = true } };
        Assert.Equal((KeyOutcome.Run, new KeyAction("silenciar")), router.Handle(F5, true, false, false));
        Assert.Equal(KeyOutcome.Block, Press(router, F5));
        Assert.Equal(KeyOutcome.Block, Release(router, F5));
        Assert.Equal(KeyOutcome.Run, Press(router, F6));
        Assert.Equal(KeyOutcome.Run, Press(router, F6));
        Assert.Equal(KeyOutcome.Pass, Press(router, F4));
        Assert.Equal(KeyOutcome.Pass, Release(router, F4));
    }

    [Fact]
    public void Shortcuts_normal_mode_and_disabled_leave_keys_alone()
    {
        var router = new KeyRouter { Keys = new() { Enabled = true, Others = { [Insert] = new(KeyAction.None) } } };
        Assert.Equal(KeyOutcome.Pass, Press(router, F5, modifier: true));
        router.Keys.ActionsFirst = false;
        Assert.Equal(KeyOutcome.Pass, Press(router, F5));
        Assert.Equal(KeyOutcome.Block, Press(router, Insert));
        Assert.Equal(KeyOutcome.SwitchMode, Press(router, Esc, modifier: true, ctrlAlt: true));
        router.Keys = new();
        Assert.Equal(KeyOutcome.Pass, Press(router, F5));
        Assert.Equal(KeyOutcome.Pass, Press(router, Esc, modifier: true, ctrlAlt: true));
    }

    [Fact]
    public void Windows_key_opens_the_launcher_only_on_its_own()
    {
        var router = new KeyRouter { WindowsKeyOpensLauncher = true };
        Assert.Equal(KeyOutcome.Pass, Press(router, Win));
        Assert.Equal(KeyOutcome.Pass, Press(router, Win, modifier: true)); // repetición al mantenerla
        Assert.Equal(KeyOutcome.OpenLauncher, Release(router, Win));
        Press(router, Win);
        Press(router, 'E', modifier: true);
        Release(router, 'E');
        Assert.Equal(KeyOutcome.Pass, Release(router, Win));
        router.WindowsKeyLocked = true;
        Assert.Equal(KeyOutcome.Block, Press(router, Win));
        Assert.Equal(KeyOutcome.Block, Release(router, Win));
    }

    [Fact]
    public void Keys_needed_to_write_cannot_be_added()
    {
        Assert.All(new[] { 'A', 'Z', '0', 0x0D, 0x20, 0x08, Esc, Win, 0x25, F5, 0x11, 0xC0, 0xFF }.Select(k => (int)k), k => Assert.False(KeySettings.CanAdd(k)));
        Assert.All(new[] { Insert, 0x91, 0x5D, 0xB3, 0x7C }, k => Assert.True(KeySettings.CanAdd(k)));
    }

    [Fact]
    public void Settings_survive_saving()
    {
        var file = Path.Combine(Root, "teclado.json");
        SharedFile.Change<KeySettings>(file, s => { s.Functions.Remove(F4); s.Others[Insert] = new(KeyAction.OpenApp, @"C:\a.lnk"); });
        var read = SharedFile.Load<KeySettings>(file);
        Assert.False(read.Functions.ContainsKey(F4));
        Assert.Equal(new KeyAction(KeyAction.OpenApp, @"C:\a.lnk"), read.Others[Insert]);
    }

    [Fact]
    public void Launcher_keeps_the_chosen_order_and_puts_new_apps_last()
    {
        LaunchItem[] items = [new("A", "a"), new("B", "b"), new("C", "c"), new("D", "d")];
        Assert.Equal(["C", "A", "B", "D"], LauncherSettings.Sort(items, ["C", "no-está", "A"]).Select(i => i.Name));
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    [Fact]
    public async Task Hook_and_store_apps_work_on_windows()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" || !OperatingSystem.IsWindows()) Assert.Skip("Solo en GitHub");
        const byte f13 = 0x7C;
        var seen = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (new KeyHook((key, down, _) => { if (key == f13) seen.TrySetResult(key); return key == f13; }))
        {
            keybd_event(f13, 0x64, 0, 0);
            keybd_event(f13, 0x64, 2, 0);
            Assert.Equal(f13, await seen.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }
        var apps = StoreApps.List();
        Assert.NotEmpty(apps);
        Assert.Contains(apps, a => IconReader.ForShellItem(a.Path, 96) is { } icon && icon.Pixels.Any(b => b != 0));
    }
}

public class WifiTests
{
    private static WifiNetwork N(string name, int signal, string profile = "", bool connected = false, int auth = 7, int cipher = 4) =>
        new(name, profile, signal, WifiSecurity.Password, connected, auth, cipher);

    [Fact]
    public void Networks_appear_once_with_the_connected_one_first()
    {
        var list = Wifi.Order([N("Casa", 40), N("Bar", 90), N("Casa", 40, "Casa", true), N("", 99), N("Bar", 95)]);
        Assert.Equal(["Casa", "Bar"], list.Select(n => n.Name));
        Assert.True(list[0].IsConnected);
        Assert.Equal(95, list[1].Signal);
    }

    [Fact]
    public void Profile_escapes_name_and_password()
    {
        var xml = System.Xml.Linq.XDocument.Parse(Wifi.ProfileXml(N("Peña & <Co>", 50, auth: 9), "a<b&c\"12"));
        System.Xml.Linq.XNamespace ns = "http://www.microsoft.com/networking/WLAN/profile/v1";
        Assert.Equal("Peña & <Co>", xml.Root!.Element(ns + "name")!.Value);
        Assert.Equal("a<b&c\"12", xml.Descendants(ns + "keyMaterial").Single().Value);
        Assert.Equal("WPA3SAE", xml.Descendants(ns + "authentication").Single().Value);
        Assert.False(Wifi.IsValidPassword("corta"));
    }

    [Fact]
    public void Reading_sound_wifi_and_brightness_never_fails()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows");
        using var wifi = Wifi.Open();
        _ = wifi?.IsOn;
        _ = wifi?.List();
        if (Volume.Read() is { } now) Volume.Set(now.Percent);
        _ = Brightness.Read();
        _ = Desktop.BatteryLeft();
    }
}
