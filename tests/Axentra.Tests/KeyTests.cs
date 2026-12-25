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

    private static (PressKind Kind, string? Reading) Read(KeyReader reader, int function, long now, params int[] keys)
    {
        var last = (PressKind.Ignored, (string?)null);
        foreach (var key in keys) { var (_, kind, reading) = reader.Handle(key, true, function, now); last = (kind, reading); }
        foreach (var key in keys) reader.Handle(key, false, function, now);
        return last;
    }

    [Fact]
    public void Each_press_is_recognised_whatever_the_keyboard_sends()
    {
        var reader = new KeyReader();
        Assert.Equal((PressKind.Reading, KeyAction.Original), Read(reader, F5, 0, F5));
        Assert.Equal((PressKind.Reading, "bajar-volumen"), Read(reader, F5, 10, 0xAE));
        Assert.Equal((PressKind.Reading, "proyectar"), Read(reader, F5, 20, Win, 'P'));
        Assert.Equal((PressKind.Reading, "recortar"), Read(reader, F5, 30, Win, 0xA0, 'S'));
        Assert.Equal((PressKind.Reading, "panel-tactil"), Read(reader, F5, 40, 0xA2, Win, 0x87));
        Assert.Equal((PressKind.Reading, "bloquear"), Read(reader, F5, 50, Win, 'L'));
        Assert.Equal((PressKind.Reading, KeyReading.Other), Read(reader, F5, 60, 0x7C));
        Assert.Equal((PressKind.WrongKey, null), Read(reader, F5, 70, F6));
        Assert.Equal((PressKind.WrongKey, null), Read(reader, F5, 80, 'A'));
        Assert.Equal((PressKind.WrongKey, null), Read(reader, F5, 90, 0xA0, 'A'));
        Assert.Equal((PressKind.Ignored, null), Read(reader, F5, 100, 0xFF)); // la propia tecla Fn en algunos portátiles
        Assert.Equal((PressKind.Cancel, null), Read(reader, F5, 110, Esc));
        Assert.False(reader.Handle(0xA4, true, F5, 200).Block);
        Assert.False(reader.Handle(0x09, true, F5, 210).Block); // Alt + Tab sigue cambiando de ventana
    }

    [Fact]
    public void Holding_a_key_counts_once()
    {
        var reader = new KeyReader();
        Assert.Equal(PressKind.Reading, reader.Handle(F5, true, F5, 0).Kind);
        Assert.Equal((true, PressKind.Ignored, null), reader.Handle(F5, true, F5, 500));
        Assert.Equal(PressKind.Ignored, reader.Handle(F5, true, F5, 1300).Kind);
        Assert.Equal(PressKind.Reading, reader.Handle(F5, true, F5, 2300).Kind); // nunca avisó de que se soltaba
        Assert.True(reader.Handle(F5, false, F5, 2400).Block);
    }

    [Fact]
    public void Learned_keys_follow_their_drawing_without_repeating_the_keyboard()
    {
        var file = Path.Combine(Root, "teclado.json");
        SharedFile.Change<KeySettings>(file, s => s.Learn(new Dictionary<int, KeyReading>
        {
            [F4] = new(KeyAction.Original, "silenciar", "silenciar"), // el dibujo va con Fn
            [F5] = new("silenciar", KeyAction.Original, "silenciar"), // el dibujo va sin Fn
            [F6] = new(KeyReading.Silent, KeyReading.Silent, KeyReading.Other),
        }));
        var read = SharedFile.Load<KeySettings>(file);
        Assert.Equal("silenciar", read.Functions[F4].Id);
        Assert.Equal(KeyAction.Original, read.Functions[F5].Id);
        Assert.Equal(KeyAction.Original, read.Functions[F6].Id);
        Assert.True(read.Readings[F5].Arrives);
        Assert.False(read.Readings[F6].Arrives);
        Assert.All(KeyTemplates.All.Where(t => t.Icons.Length > 0), t =>
        {
            Assert.Equal(12, t.Icons.Length);
            Assert.All(t.Icons, i => Assert.True(i == KeyReading.Other || KeyActions.Find(i).Id == i));
        });
    }

    [Fact]
    public void Computer_and_keyboards_are_told_apart()
    {
        Assert.Equal("ASUS", ComputerInfo.BrandOf("ASUSTeK COMPUTER INC."));
        Assert.Equal("", ComputerInfo.BrandOf("To Be Filled By O.E.M."));
        Assert.Equal("asus", KeyTemplates.For(new(true, "ASUS")).Id);
        Assert.Equal("ninguna", KeyTemplates.For(new(false, "ASUS")).Id);
        const string a = @"\\?\HID#VID_258A&PID_010C&MI_00#7&1a#{884b96c3}", b = @"\\?\HID#VID_258A&PID_010C&MI_01&Col05#7&2b#{884b96c3}";
        Assert.Equal(ConnectedKeyboards.Identity(a), ConnectedKeyboards.Identity(b));
        Assert.True(ConnectedKeyboards.IsExternal(a));
        Assert.True(ConnectedKeyboards.IsExternal(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0002046d_PID&b342#8&1#{884b96c3}"));
        Assert.False(ConnectedKeyboards.IsExternal(@"\\?\ACPI#ATK3001#4&1#{884b96c3}"));
        if (!OperatingSystem.IsWindows()) return;
        _ = ComputerInfo.Read(new WindowsRegistryStore());
        _ = ConnectedKeyboards.External();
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

    [Fact]
    public void A_key_with_its_own_function_can_be_changed()
    {
        const int volumeUp = 0xAF, f3 = 0x72;
        var settings = new KeySettings { Enabled = true };
        settings.Others[volumeUp] = new("calculadora");
        settings.Learn(new Dictionary<int, KeyReading> { [f3] = new("subir-volumen", null, "subir-volumen") });
        Assert.True(settings.Readings[f3].Arrives);
        Assert.Equal(volumeUp, settings.Readings[f3].OwnKey);
        Assert.Empty(settings.Others); // reconocer de nuevo empieza de cero

        settings.SetFunction(f3, new("calculadora"));
        Assert.Equal("calculadora", settings.FunctionOf(f3).Id);
        var router = new KeyRouter { Keys = settings };
        Assert.Equal((KeyOutcome.Run, new KeyAction("calculadora")), router.Handle(volumeUp, true, false, false));
        Assert.Equal(KeyOutcome.Block, router.Handle(volumeUp, false, false, false).Outcome);

        settings.Use(KeyTemplates.All.First(t => t.Id == "perilla"));
        Assert.Equal("silenciar", settings.FunctionOf(0x79).Id);
        Assert.Equal(KeyAction.Original, settings.FunctionOf(f3).Id);
        Assert.Equal(KeyOutcome.Pass, router.Handle(volumeUp, true, false, false).Outcome);
        // Una combinación, como Windows + P, no es una tecla suelta.
        Assert.False(new KeyReading("proyectar", null, "proyectar").Arrives);
        Assert.Null(new KeyReading(KeyReading.Silent, null, "recortar").OwnKey);
    }
}
