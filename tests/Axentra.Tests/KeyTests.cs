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
    public void Computer_and_keyboards_are_told_apart()
    {
        Assert.Equal("ASUS", ComputerInfo.BrandOf("ASUSTeK COMPUTER INC."));
        Assert.Equal("", ComputerInfo.BrandOf("To Be Filled By O.E.M."));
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
    public void The_receiver_of_a_mouse_is_not_a_keyboard()
    {
        const string mouse = @"\\?\HID#VID_0DB0&PID_0001&MI_00#7&1#{378de44c}", itsKeys = @"\\?\HID#VID_0DB0&PID_0001&MI_01&Col01#7&2#{884b96c3}";
        const string keyboard = @"\\?\HID#VID_046D&PID_C52B&MI_00#7&3#{884b96c3}", itsMouse = @"\\?\HID#VID_046D&PID_C52B&MI_01&Col01#7&4#{378de44c}";
        string[] keys = [itsKeys, keyboard], mice = [mouse, itsMouse];
        Assert.True(ConnectedKeyboards.IsMouseFirst(ConnectedKeyboards.Identity(itsKeys), keys, mice));
        Assert.False(ConnectedKeyboards.IsMouseFirst(ConnectedKeyboards.Identity(keyboard), keys, mice));
        Assert.False(ConnectedKeyboards.IsMouseFirst(ConnectedKeyboards.Identity(keyboard), keys, []));

        ConnectedKeyboard receiver = new("r", "2.4G 8K HS Receiver") { IsMouse = true }, plain = new("p", "USB Device");
        Assert.True(!new KeySettings().Counts(receiver) && new KeySettings().Counts(plain));
        var said = new KeySettings { IsKeyboard = { ["r"] = true, ["p"] = false } }; // manda lo que diga la persona
        Assert.True(said.Counts(receiver) && !said.Counts(plain));
    }

    [Fact]
    public void Plugging_and_unplugging_a_keyboard_is_told()
    {
        Assert.Equal(["A (2)", "B"], ConnectedKeyboards.Grouped(["A", "B", "A"]));
        Assert.Equal("Teclado conectado: B", ConnectedKeyboards.Change(["A"], ["A", "B"]));
        Assert.Equal("Teclado desconectado: A. Teclado conectado: B", ConnectedKeyboards.Change(["A"], ["B"]));
        Assert.Equal("Teclado desconectado: A", ConnectedKeyboards.Change(["A"], []));
        Assert.Equal("Teclado desconectado: A", ConnectedKeyboards.Change(["A", "A"], ["A"]));
        Assert.Equal("", ConnectedKeyboards.Change(["A"], ["A"]));
        if (OperatingSystem.IsWindows()) Assert.Equal(ConnectedKeyboards.Mark(), ConnectedKeyboards.Mark());
    }

    [Fact]
    public void Shape_is_guessed_from_the_name() =>
        Assert.Equal([Board.Compact, Board.Sixty, Board.Complete, null, null],
            new[] { "AULA F75", "RK61 RGB", "Keyboard 104 keys", "Gaming Keyboard", "USB 2.4G 1080" }.Select(Board.Guess));

    [Fact]
    public void Every_shape_is_drawn()
    {
        if (!OperatingSystem.IsWindows() && !System.Runtime.InteropServices.NativeLibrary.TryLoad("user32.dll", typeof(Board).Assembly, null, out _)) Assert.Skip("Solo Windows");
        Assert.All(Board.Shapes, s => Assert.Equal(s.Id, Board.Make(s.Id).Id));
        Assert.Equal([5, 5, 6, 6, 6, 6], Board.Shapes.Select(s => Board.Make(s.Id).Rows));
        Assert.Equal([61, 68], new[] { Board.Sixty, Board.SixtyFive }.Select(s => Board.Make(s).Keys.Count));
        Assert.Equal([87, 104], new[] { Board.NoNumbers, Board.Complete }.Select(s => Board.Make(s).Keys.Count));
        // Ninguna tecla se monta encima de otra ni se sale.
        Assert.All(Board.Shapes.Select(s => Board.Make(s.Id)), b => Assert.All(b.Keys, k => Assert.True(k.X + k.Width <= b.Columns + 0.001
            && !b.Keys.Any(o => o != k && (o.Row == k.Row || k.Height == KeyHeight.Tall && o.Row == k.Row + 1) && o.X < k.X + k.Width - 0.001 && k.X < o.X + o.Width - 0.001), $"{b.Id} {k.Name}")));
    }

    [Fact]
    public void The_keyboard_just_plugged_is_shown_with_its_shape()
    {
        ConnectedKeyboard own = new("", "El del portátil"), a = new("a", "Gaming Keyboard"), b = new("b", "BT Keyboard");
        var settings = new KeySettings { Keyboard = "a", Shapes = { ["a"] = Board.Sixty } };
        Assert.Equal(b, ConnectedKeyboards.Pick([own, a, b], [own, a], settings));
        Assert.Equal(a, ConnectedKeyboards.Pick([own, a, b], [], settings));
        Assert.Equal(own, ConnectedKeyboards.Pick([own], [own, a], settings));
        Assert.Equal(a, ConnectedKeyboards.Pick([b, a], [], new() { Shapes = { ["a"] = Board.Sixty } }));
        ComputerInfo laptop = new(true, "ASUS"), desktop = new(false, "");
        Assert.Equal([Board.Asus, Board.Sixty, Board.Compact], new[] { own, a, b }.Select(k => settings.ShapeOf(k, laptop)));
        Assert.Equal(Board.Compact, settings.ShapeOf(new("", "Teclado"), desktop));
        Assert.True(ConnectedKeyboards.IsMouse("Gaming Mouse") && !ConnectedKeyboards.IsMouse("Keyboard Mouse Receiver"));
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

    [Fact]
    public void Any_key_can_be_changed_and_put_back()
    {
        const int volumeUp = 0xAF, f3 = 0x72;
        var settings = new KeySettings { Enabled = true };
        var router = new KeyRouter { Keys = settings };
        settings.Set(volumeUp, new("calculadora"), "Subir volumen");
        settings.Set(f3, new("silenciar"), "F3");
        Assert.Equal((KeyOutcome.Run, new KeyAction("calculadora")), router.Handle(volumeUp, true, false, false));
        Assert.Equal(KeyOutcome.Block, router.Handle(volumeUp, false, false, false).Outcome);
        Assert.Equal((KeyOutcome.Run, new KeyAction("silenciar")), router.Handle(f3, true, false, false));
        settings.Set(volumeUp, KeyAction.Keep, "");
        settings.Set(f3, KeyAction.Keep, "");
        Assert.Empty(settings.Others);
        Assert.Empty(settings.Names);
        Assert.Equal(KeyOutcome.Pass, router.Handle(volumeUp, true, false, false).Outcome);
        Assert.Equal(KeyOutcome.Pass, router.Handle(f3, true, false, false).Outcome);
        Assert.All(KeyTemplates.All, t =>
        {
            Assert.Equal(12, t.Icons.Length);
            Assert.All(t.Icons, i => Assert.Equal(i, KeyActions.Find(i).Id));
        });
    }

    [Fact]
    public void Asus_laptop_gets_its_own_drawings_unless_changed_by_hand()
    {
        var (asus, desktop, other) = (new ComputerInfo(true, "ASUS"), new ComputerInfo(false, "ASUS"), new ComputerInfo(true, "HP"));
        var settings = new KeySettings();
        Assert.False(settings.Fit(desktop));
        Assert.False(settings.Fit(other));
        Assert.True(settings.Fit(asus));
        Assert.Equal(("microfono", "camara", "myasus"), (settings.ActionOf(KeySettings.F1 + 8).Id, settings.ActionOf(KeySettings.F1 + 9).Id, settings.ActionOf(KeySettings.F12).Id));
        Assert.False(settings.Fit(asus));
        var mine = new KeySettings();
        mine.Set(KeySettings.F1, new("lanzador"), "F1");
        Assert.False(mine.Fit(asus));

        // Cada equipo ofrece solo lo suyo, y no se queda con los dibujos de otro.
        Assert.Equal((Board.Asus, Board.Compact, null), (KeyTemplates.For(asus)?.Board, KeyTemplates.For(desktop)?.Board, KeyTemplates.For(other)?.Board));
        Assert.False(settings.Fit(other));
        Assert.True(settings.Fit(desktop));
        Assert.Equal("bajar-brillo", settings.ActionOf(KeySettings.F1).Id);
        Assert.False(settings.Fit(desktop));
        Assert.True(settings.Fit(asus));
        Assert.Equal("silenciar", settings.ActionOf(KeySettings.F1).Id);
    }

    [Fact]
    public void Drawn_keyboard_has_every_row_complete()
    {
        if (!OperatingSystem.IsWindows()) Assert.Skip("Solo Windows");
        foreach (var board in new[] { Board.SeventyFive(), Board.AsusLaptop() })
        {
            Assert.All(board.Keys.GroupBy(k => k.Row), row => Assert.Equal(board.Columns, row.Max(k => k.X + k.Width), 3));
            foreach (var key in new[] { F4, F5, (int)'A', (int)'Z', Insert, Esc }) Assert.Single(board.Keys, k => k.Key == key);
            Assert.DoesNotContain(board.Keys, a => board.Keys.Any(b => a != b && a.Row == b.Row && (a.Height == b.Height || a.Height == KeyHeight.Full) && a.X < b.X + b.Width - 0.001 && b.X < a.X + a.Width - 0.001));
        }
        Assert.Equal(Board.Asus, Board.For(new(true, "ASUS")).Id);
        Assert.Equal(Board.Compact, Board.For(new(false, "ASUS")).Id);
        Assert.Equal(Board.Compact, Board.For(new(true, "HP")).Id);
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
