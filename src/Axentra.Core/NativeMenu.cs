using System.Runtime.InteropServices;

namespace Axentra.Core;

/// <summary>Una línea de un menú. Sin texto es una raya; sin nada que hacer sale apagada.</summary>
public sealed record MenuEntry(string Text, Action? Do = null, string Keys = "", bool IsChecked = false, Func<IReadOnlyList<MenuEntry>>? More = null)
{
    public static MenuEntry Line { get; } = new("");
    public bool IsLine => Text.Length == 0;

    /// <summary>Sin rayas al principio, al final ni dos seguidas.</summary>
    public static IReadOnlyList<MenuEntry> Tidy(IEnumerable<MenuEntry> entries)
    {
        var tidy = new List<MenuEntry>();
        foreach (var entry in entries)
            if (!entry.IsLine || tidy.Count > 0 && !tidy[^1].IsLine) tidy.Add(entry);
        if (tidy.Count > 0 && tidy[^1].IsLine) tidy.RemoveAt(tidy.Count - 1);
        return tidy;
    }
}

/// <summary>
/// El menú clásico de un programa, el que Windows dibuja bajo su título. Lo tienen los de toda la vida; los modernos dibujan el suyo
/// y Windows no sabe lo que hay dentro.
/// </summary>
public static class NativeMenu
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Item { public int Size; public uint Mask, Type, State, Id; public nint Sub, Checked, Unchecked, Data, Text; public uint Length; public nint Picture; }
    [StructLayout(LayoutKind.Sequential)] private struct Info { public int Size; public uint Mask, Style, Tallest; public nint Back; public uint Help; public nint Data; }

    [DllImport("user32.dll")] private static extern nint GetMenu(nint window);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(nint menu);
    [DllImport("user32.dll")] private static extern bool GetMenuItemInfoW(nint menu, uint at, bool byPosition, ref Item item);
    [DllImport("user32.dll")] private static extern bool GetMenuInfo(nint menu, ref Info info);
    [DllImport("user32.dll")] private static extern nint SendMessageTimeoutW(nint window, uint message, nint w, nint l, uint how, uint wait, out nint result);
    [DllImport("user32.dll")] private static extern bool PostMessageW(nint window, uint message, nint w, nint l);

    private static (string Text, uint Type, uint State, uint Id, nint Sub)? Read(nint menu, int at)
    {
        const uint state = 1, id = 2, sub = 4, text = 0x40, type = 0x100;
        const int most = 256;
        var buffer = Marshal.AllocHGlobal(most * 2);
        try
        {
            Marshal.WriteInt16(buffer, 0);
            var item = new Item { Size = Marshal.SizeOf<Item>(), Mask = state | id | sub | text | type, Text = buffer, Length = most };
            return GetMenuItemInfoW(menu, (uint)at, true, ref item) ? (item.Length > 0 ? Marshal.PtrToStringUni(buffer) ?? "" : "", item.Type, item.State, item.Id, item.Sub) : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>Quita la marca de la letra subrayada y separa el atajo: «&amp;Abrir…\tCtrl+O».</summary>
    public static (string Text, string Keys) Clean(string text)
    {
        var parts = text.Split('\t', 2);
        var name = parts[0].Replace("&&", "\0").Replace("&", "").Replace('\0', '&').Trim();
        // En los que vienen de idiomas sin letras latinas la marca va aparte: «ファイル(F)».
        return (name, parts.Length > 1 ? parts[1].Trim() : "");
    }

    /// <summary>Los títulos de la fila de arriba, con lo que hay dentro de cada uno; vacío si no tiene.</summary>
    public static IReadOnlyList<MenuEntry> Of(nint window)
    {
        var menu = GetMenu(window);
        if (menu == 0) return [];
        var titles = new List<MenuEntry>();
        for (var i = 0; i < Math.Min(GetMenuItemCount(menu), 20); i++)
            if (Read(menu, i) is { Sub: not 0 } item && Clean(item.Text).Text is { Length: > 0 } name)
            {
                var (sub, at) = (item.Sub, i);
                titles.Add(new(name, More: () => Inside(window, sub, at)));
            }
        return titles;
    }

    private static IReadOnlyList<MenuEntry> Inside(nint window, nint menu, int at)
    {
        const uint opening = 0x117, command = 0x111, menuCommand = 0x126, giveUp = 2, wait = 400, byPosition = 0x08000000, styles = 0x10;
        const uint separator = 0x800, disabled = 3, isChecked = 8;
        // El programa apaga y enciende lo suyo justo antes de enseñarlo.
        SendMessageTimeoutW(window, opening, menu, at, giveUp, wait, out _);
        var info = new Info { Size = Marshal.SizeOf<Info>(), Mask = styles };
        var isByPosition = GetMenuInfo(menu, ref info) && (info.Style & byPosition) != 0;
        var entries = new List<MenuEntry>();
        for (var i = 0; i < Math.Min(GetMenuItemCount(menu), 200); i++)
        {
            if (Read(menu, i) is not { } item) continue;
            if ((item.Type & separator) != 0) { entries.Add(MenuEntry.Line); continue; }
            var (text, keys) = Clean(item.Text);
            if (text.Length == 0) continue; // dibujado por el programa: no se sabe qué pone
            var (place, isOff) = (i, (item.State & disabled) != 0);
            if (item.Sub != 0) { entries.Add(new(text, More: isOff ? null : () => Inside(window, item.Sub, place))); continue; }
            entries.Add(new(text, isOff ? null : () =>
            {
                OpenWindows.Activate(window);
                if (isByPosition) PostMessageW(window, menuCommand, place, menu); else PostMessageW(window, command, (nint)item.Id, 0);
            }, keys, (item.State & isChecked) != 0));
        }
        return MenuEntry.Tidy(entries);
    }
}

/// <summary>Qué clase de programa es, para saber qué menús le sirven.</summary>
public enum AppKind { Other, Browser, Explorer, Desktop, Terminal }

public static class AppKinds
{
    private static readonly HashSet<string> Browsers = new(["chrome", "msedge", "firefox", "brave", "opera", "opera_gx", "vivaldi", "chromium"], StringComparer.OrdinalIgnoreCase);
    // Ahí Ctrl + C corta lo que se está ejecutando.
    private static readonly HashSet<string> Terminals = new(["WindowsTerminal", "cmd", "conhost", "OpenConsole", "powershell", "pwsh", "mintty", "putty", "wezterm-gui", "alacritty"], StringComparer.OrdinalIgnoreCase);

    /// <param name="isApp">Es una página instalada como app: no tiene pestañas.</param>
    public static AppKind Of(string path, bool isApp = false)
    {
        var name = path[(path.LastIndexOf('\\') + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return Browsers.Contains(name) ? isApp ? AppKind.Other : AppKind.Browser : Terminals.Contains(name) ? AppKind.Terminal : name.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? AppKind.Explorer : AppKind.Other;
    }
}
