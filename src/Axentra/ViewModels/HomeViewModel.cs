using System.Runtime.InteropServices;
using Avalonia.Threading;
using Axentra.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Axentra.ViewModels;

public partial class HomeViewModel(Action<string> go) : PageViewModel
{
    public override string Title => "Inicio";
    public override string Subtitle => "Cómo está tu PC ahora y qué puedes revisar.";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private SystemMonitor? _monitor;

    [ObservableProperty] public partial string Cpu { get; set; } = "—";
    [ObservableProperty] public partial double CpuValue { get; set; }
    [ObservableProperty] public partial string Memory { get; set; } = "—";
    [ObservableProperty] public partial string MemoryDetail { get; set; } = "";
    [ObservableProperty] public partial double MemoryValue { get; set; }
    [ObservableProperty] public partial string Disk { get; set; } = "—";
    [ObservableProperty] public partial string DiskDetail { get; set; } = "";
    [ObservableProperty] public partial double DiskValue { get; set; }
    [ObservableProperty] public partial string SystemInfo { get; set; } = "";
    [ObservableProperty] public partial string CleanSummary { get; set; } = "Calculando…";
    [ObservableProperty] public partial string StartupSummary { get; set; } = "Calculando…";
    [ObservableProperty] public partial string PrivacySummary { get; set; } = "Calculando…";

    public override async Task ShowAsync()
    {
        _monitor ??= CreateMonitor();
        Update();
        _timer.Start();
        await RunAsync("", LoadSummaries);
    }

    public override void Hide() => _timer.Stop();

    private SystemMonitor CreateMonitor()
    {
        _timer.Tick += (_, _) => Update();
        return new SystemMonitor();
    }

    private void Update()
    {
        CpuValue = _monitor!.CpuPercent();
        Cpu = $"{CpuValue:0} %";
        var memory = SystemMonitor.Memory();
        MemoryValue = memory.Percent;
        Memory = $"{memory.Percent:0} %";
        MemoryDetail = $"{Format.Bytes(memory.UsedBytes)} de {Format.Bytes(memory.TotalBytes)}";
        var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
        if (drive.IsReady && drive.TotalSize > 0)
        {
            DiskValue = 100.0 * (drive.TotalSize - drive.TotalFreeSpace) / drive.TotalSize;
            Disk = $"{DiskValue:0} %";
            DiskDetail = $"{Format.Bytes(drive.AvailableFreeSpace)} libres en {drive.Name.TrimEnd('\\')}";
        }
        var up = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var upText = up.TotalDays >= 1 ? $"{(int)up.TotalDays} d {up.Hours} h" : $"{up.Hours} h {up.Minutes} min";
        SystemInfo = $"{WindowsName()}  ·  {Environment.MachineName}  ·  Encendido desde hace {upText}";
    }

    private static string WindowsName()
    {
        var build = Environment.OSVersion.Version.Build;
        var version = Services.Registry.Get(Hive.Machine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion") as string;
        return $"Windows {(build >= 22000 ? "11" : "10")} {version} (compilación {build}, {RuntimeInformation.OSArchitecture})".Replace("  ", " ");
    }

    private async Task LoadSummaries()
    {
        var bytes = await Task.Run(() => CleanCatalog.All
            .Where(t => t.SelectedByDefault && (IsAdmin || !t.NeedsAdmin)).Sum(t => Cleaner.Scan(t).Bytes));
        CleanSummary = bytes < 50 * 1024 * 1024 ? "Hay muy poco que limpiar." : $"Puedes liberar unos {Format.Bytes(bytes)}.";

        var startup = await Task.Run(() => Services.Startup.List().Count(e => e.Enabled));
        StartupSummary = startup switch
        {
            0 => "Ningún programa se abre con Windows.",
            1 => "1 programa se abre con Windows.",
            _ => $"{startup} programas se abren con Windows.",
        };

        var on = TweakCatalog.Privacy.Count(Services.Tweaks.IsApplied);
        PrivacySummary = $"{on} de {TweakCatalog.Privacy.Count} protecciones activadas.";
    }

    [RelayCommand] private void Open(string key) => go(key);
}
